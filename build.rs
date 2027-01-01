use std::env;
use std::fs;
use std::path::{Path, PathBuf};
use std::process::Command;

fn main() {
    println!("cargo:rerun-if-changed=assets/AppIcon.ico");
    println!("cargo:rerun-if-changed=app.manifest");
    println!("cargo:rerun-if-changed=Cargo.toml");

    let target_os = env::var("CARGO_CFG_TARGET_OS").unwrap_or_default();
    if target_os != "windows" {
        return;
    }

    let target_env = env::var("CARGO_CFG_TARGET_ENV").unwrap_or_default();
    let manifest_dir = PathBuf::from(env::var("CARGO_MANIFEST_DIR").unwrap());
    let icon_path = manifest_dir.join("assets").join("AppIcon.ico");
    let app_manifest_path = manifest_dir.join("app.manifest");
    let out_dir = PathBuf::from(env::var("OUT_DIR").unwrap());

    if target_env == "msvc" {
        let mut res = winresource::WindowsResource::new();
        if icon_path.exists() {
            res.set_icon(icon_path.to_str().unwrap());
        }
        if app_manifest_path.exists() {
            res.set_manifest_file(app_manifest_path.to_str().unwrap());
        }
        res.set("ProductName", "WinDiag Pro");
        res.set("FileDescription", "WinDiag Pro — Native Windows Hardware Diagnostics Suite");
        res.set("LegalCopyright", "MIT License");
        res.set("OriginalFilename", "WinDiagPro.exe");
        if let Err(err) = res.compile() {
            println!("cargo:warning=winresource MSVC embed failed: {err}");
        }
        return;
    }

    // On x86_64-pc-windows-gnu: try windres via winresource first; if missing, locate Windows SDK rc.exe
    // and wrap its compiled .res into a minimal COFF .o file with a .rsrc section for rust-lld.
    if which_in_path("windres.exe").is_some() || which_in_path("x86_64-w64-mingw32-windres.exe").is_some() {
        let mut res = winresource::WindowsResource::new();
        if icon_path.exists() {
            res.set_icon(icon_path.to_str().unwrap());
        }
        if app_manifest_path.exists() {
            res.set_manifest_file(app_manifest_path.to_str().unwrap());
        }
        res.set("ProductName", "WinDiag Pro");
        res.set("FileDescription", "WinDiag Pro — Native Windows Hardware Diagnostics Suite");
        res.set("OriginalFilename", "WinDiagPro.exe");
        if res.compile().is_ok() {
            return;
        }
    }

    if let Some(rc_exe) = find_windows_sdk_rc() {
        let rc_file = out_dir.join("windiag.rc");
        let res_file = out_dir.join("windiag.res");
        let obj_file = out_dir.join("windiag_res.o");

        let icon_escaped = icon_path.to_string_lossy().replace('\\', "\\\\");
        let manifest_escaped = app_manifest_path.to_string_lossy().replace('\\', "\\\\");
        let version = env::var("CARGO_PKG_VERSION").unwrap_or_else(|_| "1.0.0".into());
        let parts: Vec<u16> = version
            .split('-')
            .next()
            .unwrap_or("1.0.0")
            .split('.')
            .filter_map(|p| p.parse().ok())
            .collect();
        let maj = *parts.first().unwrap_or(&1);
        let min = *parts.get(1).unwrap_or(&0);
        let pat = *parts.get(2).unwrap_or(&0);

        let rc_content = format!(
            "1 ICON \"{icon_escaped}\"\r\n\
             1 24 \"{manifest_escaped}\"\r\n\
             1 VERSIONINFO\r\n\
             FILEVERSION {maj},{min},{pat},0\r\n\
             PRODUCTVERSION {maj},{min},{pat},0\r\n\
             FILEOS 0x40004L\r\n\
             FILETYPE 0x1L\r\n\
             BEGIN\r\n\
               BLOCK \"StringFileInfo\"\r\n\
               BEGIN\r\n\
                 BLOCK \"040904B0\"\r\n\
                 BEGIN\r\n\
                   VALUE \"FileDescription\", \"WinDiag Pro - Native Windows Hardware Diagnostics\"\r\n\
                   VALUE \"ProductName\", \"WinDiag Pro\"\r\n\
                   VALUE \"FileVersion\", \"{maj}.{min}.{pat}.0\"\r\n\
                   VALUE \"ProductVersion\", \"{version}\"\r\n\
                   VALUE \"OriginalFilename\", \"WinDiagPro.exe\"\r\n\
                   VALUE \"LegalCopyright\", \"MIT License\"\r\n\
                 END\r\n\
               END\r\n\
               BLOCK \"VarFileInfo\"\r\n\
               BEGIN\r\n\
                 VALUE \"Translation\", 0x0409, 1200\r\n\
               END\r\n\
             END\r\n"
        );
        let _ = fs::write(&rc_file, rc_content);

        let status = Command::new(&rc_exe)
            .args(["/nologo", "/fo"])
            .arg(&res_file)
            .arg(&rc_file)
            .status();

        if matches!(status, Ok(s) if s.success()) && res_file.exists() {
            if let Ok(res_bytes) = fs::read(&res_file) {
                match convert_res_to_coff_x64(&res_bytes) {
                    Ok(coff) => {
                        if fs::write(&obj_file, coff).is_ok() {
                            println!("cargo:rustc-link-arg-bins={}", obj_file.display());
                            return;
                        }
                    }
                    Err(e) => println!("cargo:warning=COFF resource conversion skipped: {e}"),
                }
            }
        } else {
            println!("cargo:warning=rc.exe failed to compile Windows resources.");
        }
    } else {
        println!("cargo:warning=Neither windres nor Windows SDK rc.exe found; skipping EXE icon/manifest embed.");
    }
}

fn which_in_path(name: &str) -> Option<PathBuf> {
    let path_var = env::var_os("PATH")?;
    for dir in env::split_paths(&path_var) {
        let cand = dir.join(name);
        if cand.is_file() {
            return Some(cand);
        }
    }
    None
}

fn find_windows_sdk_rc() -> Option<PathBuf> {
    let kits_bin = Path::new(r"C:\Program Files (x86)\Windows Kits\10\bin");
    if !kits_bin.is_dir() {
        return None;
    }
    let mut candidates: Vec<PathBuf> = fs::read_dir(kits_bin)
        .ok()?
        .filter_map(|e| e.ok())
        .map(|e| e.path().join("x64").join("rc.exe"))
        .filter(|p| p.is_file())
        .collect();
    candidates.sort();
    candidates.pop()
}

// --- Minimal pure-Rust Win32 .res -> AMD64 COFF .rsrc object converter ---
// Supports numeric resource types, IDs, and languages emitted by Microsoft rc.exe.

#[derive(Clone)]
struct ResEntry {
    res_type: u32,
    res_id: u32,
    lang: u16,
    data: Vec<u8>,
}

fn read_u16(b: &[u8], off: usize) -> u16 {
    u16::from_le_bytes([b[off], b[off + 1]])
}

fn read_u32(b: &[u8], off: usize) -> u32 {
    u32::from_le_bytes([b[off], b[off + 1], b[off + 2], b[off + 3]])
}

fn align4(n: usize) -> usize {
    (n + 3) & !3
}

fn read_res_id_or_skip(b: &[u8], mut off: usize) -> Result<(u32, usize), String> {
    if off + 2 > b.len() {
        return Err("truncated resource header".into());
    }
    let first = read_u16(b, off);
    if first == 0xFFFF {
        if off + 4 > b.len() {
            return Err("truncated numeric resource ID".into());
        }
        Ok((read_u16(b, off + 2) as u32, off + 4))
    } else {
        // String ID (not used by our .rc)
        while off + 2 <= b.len() {
            let ch = read_u16(b, off);
            off += 2;
            if ch == 0 {
                break;
            }
        }
        Err("string resource IDs unsupported".into())
    }
}

fn parse_res_file(buf: &[u8]) -> Result<Vec<ResEntry>, String> {
    let mut entries = Vec::new();
    let mut off = 0usize;
    while off + 32 <= buf.len() {
        let data_size = read_u32(buf, off) as usize;
        let header_size = read_u32(buf, off + 4) as usize;
        if off + header_size > buf.len() || off + header_size + data_size > buf.len() {
            break;
        }
        if data_size > 0 {
            let mut h = off + 8;
            let (res_type, next) = read_res_id_or_skip(buf, h)?;
            h = next;
            let (res_id, next) = read_res_id_or_skip(buf, h)?;
            h = align4(next);
            // RESOURCEHEADER tail: DataVersion (4), MemoryFlags (2), LanguageId (2), Version (4), Characteristics (4)
            let lang = if h + 8 <= off + header_size {
                read_u16(buf, h + 6)
            } else {
                0x0409
            };
            let data = buf[off + header_size..off + header_size + data_size].to_vec();
            entries.push(ResEntry {
                res_type,
                res_id,
                lang,
                data,
            });
        }
        off = align4(off + header_size + data_size);
    }
    Ok(entries)
}

fn push_u16(out: &mut Vec<u8>, v: u16) {
    out.extend_from_slice(&v.to_le_bytes());
}

fn push_u32(out: &mut Vec<u8>, v: u32) {
    out.extend_from_slice(&v.to_le_bytes());
}

fn convert_res_to_coff_x64(res_bytes: &[u8]) -> Result<Vec<u8>, String> {
    use std::collections::BTreeMap;

    let parsed = parse_res_file(res_bytes)?;
    if parsed.is_empty() {
        return Err("no resources found in .res".into());
    }

    // Group: type -> id -> lang -> data
    let mut tree: BTreeMap<u32, BTreeMap<u32, BTreeMap<u16, Vec<u8>>>> = BTreeMap::new();
    for e in parsed {
        tree.entry(e.res_type)
            .or_default()
            .entry(e.res_id)
            .or_default()
            .insert(e.lang, e.data);
    }

    // Layout sizes for .rsrc section:
    // Root directory (16 + 8 * num_types)
    // Type dirs (sum of 16 + 8 * num_ids)
    // Lang dirs (sum of 16 + 8 * num_langs)
    // Data entries (16 * total_leaves)
    // Raw resource data blobs (4-byte aligned)
    let dir_size = |n: usize| 16 + 8 * n;

    let mut cur = dir_size(tree.len());
    let mut type_dir_offsets = Vec::with_capacity(tree.len());
    for ids in tree.values() {
        type_dir_offsets.push(cur);
        cur += dir_size(ids.len());
    }

    let mut lang_dir_offsets = Vec::new();
    let mut total_leaves = 0usize;
    for ids in tree.values() {
        for langs in ids.values() {
            lang_dir_offsets.push(cur);
            cur += dir_size(langs.len());
            total_leaves += langs.len();
        }
    }

    let data_entries_offset = cur;
    let raw_offset = align4(cur + total_leaves * 16);

    let mut rsrc = Vec::with_capacity(raw_offset + res_bytes.len());
    let mut relocs: Vec<u32> = Vec::new(); // virtual addresses needing IMAGE_REL_AMD64_ADDR32NB (type 3)

    // Root dir
    rsrc.extend_from_slice(&[0u8; 12]);
    push_u16(&mut rsrc, 0);
    push_u16(&mut rsrc, tree.len() as u16);
    for (idx, &rtype) in tree.keys().enumerate() {
        push_u32(&mut rsrc, rtype);
        push_u32(&mut rsrc, (type_dir_offsets[idx] as u32) | 0x8000_0000);
    }

    // Type dirs
    let mut lang_idx = 0usize;
    for ids in tree.values() {
        rsrc.extend_from_slice(&[0u8; 12]);
        push_u16(&mut rsrc, 0);
        push_u16(&mut rsrc, ids.len() as u16);
        for &rid in ids.keys() {
            push_u32(&mut rsrc, rid);
            push_u32(&mut rsrc, (lang_dir_offsets[lang_idx] as u32) | 0x8000_0000);
            lang_idx += 1;
        }
    }

    // Lang dirs
    let mut leaf_idx = 0usize;
    for ids in tree.values() {
        for langs in ids.values() {
            rsrc.extend_from_slice(&[0u8; 12]);
            push_u16(&mut rsrc, 0);
            push_u16(&mut rsrc, langs.len() as u16);
            for &lang in langs.keys() {
                push_u32(&mut rsrc, lang as u32);
                push_u32(&mut rsrc, (data_entries_offset + leaf_idx * 16) as u32);
                leaf_idx += 1;
            }
        }
    }

    // Data entries + collect raw payloads
    let mut payload = Vec::new();
    for ids in tree.values() {
        for langs in ids.values() {
            for data in langs.values() {
                let reloc_va = rsrc.len() as u32;
                relocs.push(reloc_va);
                let data_rva = (raw_offset + payload.len()) as u32;
                push_u32(&mut rsrc, data_rva);
                push_u32(&mut rsrc, data.len() as u32);
                push_u32(&mut rsrc, 0); // CodePage
                push_u32(&mut rsrc, 0); // Reserved
                payload.extend_from_slice(data);
                while payload.len() % 4 != 0 {
                    payload.push(0);
                }
            }
        }
    }
    while rsrc.len() < raw_offset {
        rsrc.push(0);
    }
    rsrc.extend_from_slice(&payload);

    // Build AMD64 COFF object with 1 section (.rsrc), relocations, and 1 section symbol
    let mut coff = Vec::new();
    let header_size = 20u32;
    let sec_hdr_size = 40u32;
    let raw_data_ptr = header_size + sec_hdr_size;
    let reloc_ptr = raw_data_ptr + rsrc.len() as u32;
    let sym_ptr = reloc_ptr + (relocs.len() as u32) * 10;

    // COFF File Header (20 bytes)
    push_u16(&mut coff, 0x8664); // IMAGE_FILE_MACHINE_AMD64
    push_u16(&mut coff, 1); // NumberOfSections
    push_u32(&mut coff, 0); // TimeDateStamp
    push_u32(&mut coff, sym_ptr); // PointerToSymbolTable
    push_u32(&mut coff, 1); // NumberOfSymbols
    push_u16(&mut coff, 0); // SizeOfOptionalHeader
    push_u16(&mut coff, 0); // Characteristics

    // Section Header ".rsrc" (40 bytes)
    coff.extend_from_slice(b".rsrc\0\0\0");
    push_u32(&mut coff, 0); // VirtualSize
    push_u32(&mut coff, 0); // VirtualAddress
    push_u32(&mut coff, rsrc.len() as u32); // SizeOfRawData
    push_u32(&mut coff, raw_data_ptr); // PointerToRawData
    push_u32(&mut coff, reloc_ptr); // PointerToRelocations
    push_u32(&mut coff, 0); // PointerToLinenumbers
    push_u16(&mut coff, relocs.len() as u16); // NumberOfRelocations
    push_u16(&mut coff, 0); // NumberOfLinenumbers
    push_u32(&mut coff, 0x4000_0040); // IMAGE_SCN_CNT_INITIALIZED_DATA | IMAGE_SCN_MEM_READ

    // Section raw data
    coff.extend_from_slice(&rsrc);

    // Relocations (10 bytes each): VirtualAddress, SymbolTableIndex (0 = .rsrc), Type (3 = IMAGE_REL_AMD64_ADDR32NB)
    for va in relocs {
        push_u32(&mut coff, va);
        push_u32(&mut coff, 0);
        push_u16(&mut coff, 3);
    }

    // Symbol table: 1 symbol ".rsrc" (18 bytes) + empty string table (4 bytes)
    coff.extend_from_slice(b".rsrc\0\0\0");
    push_u32(&mut coff, 0); // Value
    push_u16(&mut coff, 1); // SectionNumber (1-based)
    push_u16(&mut coff, 0); // Type
    coff.push(3); // StorageClass = IMAGE_SYM_CLASS_STATIC
    coff.push(0); // NumberOfAuxSymbols
    push_u32(&mut coff, 4); // String table size

    Ok(coff)
}
