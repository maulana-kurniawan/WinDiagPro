use crate::models::{CameraDeviceInfo, CameraFrame, CameraStreamInfo};
use chrono::Local;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::Sender;
use std::sync::{Arc, Mutex};
use std::thread::JoinHandle;
use std::time::Instant;
use windows::core::PWSTR;
use windows::Win32::Media::MediaFoundation::{
    IMFActivate, IMFAttributes, IMFMediaType, IMFSourceReader, MFCreateAttributes,
    MFCreateMediaType, MFCreateSourceReaderFromMediaSource, MFEnumDeviceSources,
    MFMediaType_Video, MFShutdown, MFStartup, MFVideoFormat_RGB32, MF_API_VERSION,
    MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE,
    MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID,
    MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK, MF_MT_FRAME_RATE, MF_MT_FRAME_SIZE,
    MF_MT_MAJOR_TYPE, MF_MT_SUBTYPE, MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING,
    MF_SOURCE_READER_FIRST_VIDEO_STREAM, MFSTARTUP_NOSOCKET,
};
use windows::Win32::System::Com::{CoInitializeEx, CoTaskMemFree, COINIT_MULTITHREADED};

pub enum CameraEvent {
    Started(CameraStreamInfo),
    FrameReady,
    Fps(f64),
    Error(String),
}

pub struct CameraService {
    stop_flag: Arc<AtomicBool>,
    worker: Option<JoinHandle<()>>,
    pub is_running: bool,
    pub latest_frame: Arc<Mutex<Option<CameraFrame>>>,
}

impl Default for CameraService {
    fn default() -> Self {
        Self {
            stop_flag: Arc::new(AtomicBool::new(false)),
            worker: None,
            is_running: false,
            latest_frame: Arc::new(Mutex::new(None)),
        }
    }
}

pub fn enumerate_cameras() -> Vec<CameraDeviceInfo> {
    let mut result = Vec::new();
    unsafe {
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        if MFStartup(MF_API_VERSION, MFSTARTUP_NOSOCKET).is_err() {
            return result;
        }

        let mut attrs: Option<IMFAttributes> = None;
        if MFCreateAttributes(&mut attrs, 1).is_ok() {
            if let Some(a) = attrs {
                let _ = a.SetGUID(
                    &MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE,
                    &MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID,
                );
                let mut pp_devices: *mut Option<IMFActivate> = std::ptr::null_mut();
                let mut count = 0u32;
                if MFEnumDeviceSources(&a, &mut pp_devices, &mut count).is_ok()
                    && !pp_devices.is_null()
                {
                    let slice = std::slice::from_raw_parts(pp_devices, count as usize);
                    for (i, item) in slice.iter().enumerate() {
                        if let Some(act) = item {
                            let name = read_mf_string(act, &MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME)
                                .unwrap_or_else(|| format!("USB / Integrated Camera #{}", i + 1));
                            let id = read_mf_string(
                                act,
                                &MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK,
                            )
                            .unwrap_or_else(|| i.to_string());
                            result.push(CameraDeviceInfo {
                                id,
                                name,
                                location: "Integrated / USB".into(),
                            });
                        }
                    }
                    CoTaskMemFree(Some(pp_devices as *const _));
                }
            }
        }
        let _ = MFShutdown();
    }
    result
}

impl CameraService {
    pub fn start_preview(&mut self, device_index: usize, tx: Sender<CameraEvent>) {
        self.stop_preview();
        self.stop_flag = Arc::new(AtomicBool::new(false));
        let stop = Arc::clone(&self.stop_flag);
        let latest = Arc::clone(&self.latest_frame);
        self.is_running = true;

        self.worker = Some(std::thread::spawn(move || {
            if let Err(err) = run_capture_loop(device_index, stop, latest, &tx) {
                let _ = tx.send(CameraEvent::Error(err));
            }
        }));
    }

    pub fn stop_preview(&mut self) {
        self.stop_flag.store(true, Ordering::SeqCst);
        self.is_running = false;
        if let Some(h) = self.worker.take() {
            let _ = h.join();
        }
    }

    pub fn capture_snapshot(&self) -> Result<PathBuf, String> {
        let frame = self
            .latest_frame
            .lock()
            .map_err(|_| "Lock error".to_owned())?
            .clone()
            .ok_or_else(|| "No camera frame available yet".to_owned())?;

        let pics = std::env::var_os("USERPROFILE")
            .map(|u| PathBuf::from(u).join("Pictures").join("WinDiagPro"))
            .ok_or_else(|| "Pictures directory unavailable".to_owned())?;
        std::fs::create_dir_all(&pics).map_err(|e| e.to_string())?;
        let out_path = pics.join(format!(
            "CameraTest_{}.png",
            Local::now().format("%Y%m%d_%H%M%S")
        ));

        let img = image::RgbaImage::from_raw(frame.width as u32, frame.height as u32, frame.rgba)
            .ok_or_else(|| "Invalid frame buffer size".to_owned())?;
        img.save(&out_path).map_err(|e| e.to_string())?;
        Ok(out_path)
    }
}

impl Drop for CameraService {
    fn drop(&mut self) {
        self.stop_preview();
    }
}

fn run_capture_loop(
    device_index: usize,
    stop: Arc<AtomicBool>,
    latest: Arc<Mutex<Option<CameraFrame>>>,
    tx: &Sender<CameraEvent>,
) -> Result<(), String> {
    unsafe {
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        MFStartup(MF_API_VERSION, MFSTARTUP_NOSOCKET)
            .map_err(|e| format!("Media Foundation startup failed: {e}"))?;

        let res = (|| -> Result<(), String> {
            let mut attrs: Option<IMFAttributes> = None;
            MFCreateAttributes(&mut attrs, 1).map_err(|e| e.to_string())?;
            let attrs = attrs.ok_or_else(|| "Failed to allocate MF attributes".to_owned())?;
            attrs
                .SetGUID(
                    &MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE,
                    &MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID,
                )
                .map_err(|e| e.to_string())?;

            let mut pp_devices: *mut Option<IMFActivate> = std::ptr::null_mut();
            let mut count = 0u32;
            MFEnumDeviceSources(&attrs, &mut pp_devices, &mut count)
                .map_err(|e| format!("Failed to enumerate cameras: {e}"))?;
            if pp_devices.is_null() || count == 0 {
                return Err("No camera detected.".into());
            }

            let slice = std::slice::from_raw_parts(pp_devices, count as usize);
            let idx = device_index.min(count as usize - 1);
            let activate = slice[idx]
                .clone()
                .ok_or_else(|| "Selected camera handle invalid".to_owned())?;
            CoTaskMemFree(Some(pp_devices as *const _));

            let media_source: windows::Win32::Media::MediaFoundation::IMFMediaSource = activate
                .ActivateObject()
                .map_err(|e| format!("Failed to open camera (in use by another app?): {e}"))?;

            let mut reader_attrs: Option<IMFAttributes> = None;
            MFCreateAttributes(&mut reader_attrs, 1).map_err(|e| e.to_string())?;
            let reader_attrs = reader_attrs.unwrap();
            let _ = reader_attrs.SetUINT32(&MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, 1);

            let reader: IMFSourceReader =
                MFCreateSourceReaderFromMediaSource(&media_source, Some(&reader_attrs))
                    .map_err(|e| format!("Failed to create video source reader: {e}"))?;

            // Ask Media Foundation video processor to deliver crisp RGB32 directly
            let out_type: IMFMediaType = MFCreateMediaType().map_err(|e| e.to_string())?;
            let _ = out_type.SetGUID(&MF_MT_MAJOR_TYPE, &MFMediaType_Video);
            let _ = out_type.SetGUID(&MF_MT_SUBTYPE, &MFVideoFormat_RGB32);
            reader
                .SetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM.0 as u32, None, &out_type)
                .map_err(|e| format!("Failed to negotiate RGB32 stream: {e}"))?;

            let cur_type = reader
                .GetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM.0 as u32)
                .map_err(|e| e.to_string())?;
            let frame_size = cur_type.GetUINT64(&MF_MT_FRAME_SIZE).unwrap_or((640 << 32) | 480);
            let width = (frame_size >> 32) as usize;
            let height = (frame_size & 0xFFFF_FFFF) as usize;
            let rate = cur_type.GetUINT64(&MF_MT_FRAME_RATE).unwrap_or((30 << 32) | 1);
            let num = (rate >> 32) as f64;
            let den = (rate & 0xFFFF_FFFF).max(1) as f64;
            let fps = num / den;

            let _ = tx.send(CameraEvent::Started(CameraStreamInfo {
                width: width as u32,
                height: height as u32,
                fps,
                subtype: "RGB32".into(),
            }));

            let mut frame_count = 0u32;
            let mut fps_start = Instant::now();

            while !stop.load(Ordering::Relaxed) {
                let mut stream_idx = 0u32;
                let mut flags = 0u32;
                let mut timestamp = 0i64;
                let mut sample = None;
                let hr = reader.ReadSample(
                    MF_SOURCE_READER_FIRST_VIDEO_STREAM.0 as u32,
                    0,
                    Some(&mut stream_idx),
                    Some(&mut flags),
                    Some(&mut timestamp),
                    Some(&mut sample),
                );
                if hr.is_err() {
                    std::thread::sleep(std::time::Duration::from_millis(16));
                    continue;
                }
                let Some(sample) = sample else {
                    std::thread::sleep(std::time::Duration::from_millis(5));
                    continue;
                };
                let Ok(buf) = sample.ConvertToContiguousBuffer() else {
                    continue;
                };
                let mut ptr = std::ptr::null_mut();
                let mut max_len = 0u32;
                let mut cur_len = 0u32;
                if buf.Lock(&mut ptr, Some(&mut max_len), Some(&mut cur_len)).is_ok() {
                    let expected = width * height * 4;
                    if (cur_len as usize) >= expected && width > 0 && height > 0 {
                        let bgra = std::slice::from_raw_parts(ptr, expected);
                        // Convert BGRA/BGRX -> RGBA (opaque alpha 255)
                        let mut rgba = vec![255u8; expected];
                        for (src, dst) in bgra.chunks_exact(4).zip(rgba.chunks_exact_mut(4)) {
                            dst[0] = src[2];
                            dst[1] = src[1];
                            dst[2] = src[0];
                            dst[3] = 255;
                        }
                        let frame = CameraFrame {
                            width,
                            height,
                            rgba,
                        };
                        if let Ok(mut g) = latest.lock() {
                            *g = Some(frame);
                        }
                        let _ = tx.send(CameraEvent::FrameReady);

                        frame_count += 1;
                        let elapsed = fps_start.elapsed().as_secs_f64();
                        if elapsed >= 1.0 {
                            let _ = tx.send(CameraEvent::Fps(frame_count as f64 / elapsed));
                            frame_count = 0;
                            fps_start = Instant::now();
                        }
                    }
                    let _ = buf.Unlock();
                }
            }

            let _ = media_source.Shutdown();
            Ok(())
        })();

        let _ = MFShutdown();
        res
    }
}

unsafe fn read_mf_string(act: &IMFActivate, key: &windows::core::GUID) -> Option<String> {
    let mut pwstr = PWSTR::null();
    let mut len = 0u32;
    if act.GetAllocatedString(key, &mut pwstr, &mut len).is_ok() && !pwstr.is_null() {
        let s = pwstr.to_string().ok();
        CoTaskMemFree(Some(pwstr.0 as *const _));
        s.map(|x| x.trim().to_owned()).filter(|x| !x.is_empty())
    } else {
        None
    }
}
