use crate::models::{AudioDeviceInfo, SpeakerChannelMode, TestToneType};
use cpal::traits::{DeviceTrait, HostTrait, StreamTrait};
use cpal::{SampleFormat, Stream, StreamConfig};
use std::f64::consts::TAU;
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, AtomicU8, Ordering};
use std::sync::{Arc, Mutex};

pub struct SharedAudioTelemetry {
    pub left_peak: AtomicU32,  // f32 bits
    pub right_peak: AtomicU32, // f32 bits
    pub active_channel: AtomicU8,
    pub is_playing: AtomicBool,
    pub volume_bits: AtomicU32,
    pub tone_mode: AtomicU8,
    pub channel_mode: AtomicU8,
    pub generation: AtomicU64,
}

impl Default for SharedAudioTelemetry {
    fn default() -> Self {
        Self {
            left_peak: AtomicU32::new(0),
            right_peak: AtomicU32::new(0),
            active_channel: AtomicU8::new(SpeakerChannelMode::Both as u8),
            is_playing: AtomicBool::new(false),
            volume_bits: AtomicU32::new(0.65f32.to_bits()),
            tone_mode: AtomicU8::new(TestToneType::MusicalChime as u8),
            channel_mode: AtomicU8::new(SpeakerChannelMode::Both as u8),
            generation: AtomicU64::new(0),
        }
    }
}

impl SharedAudioTelemetry {
    pub fn levels(&self) -> (f32, f32, SpeakerChannelMode) {
        let l = f32::from_bits(self.left_peak.load(Ordering::Relaxed));
        let r = f32::from_bits(self.right_peak.load(Ordering::Relaxed));
        let ch = u8_to_channel(self.active_channel.load(Ordering::Relaxed));
        (l, r, ch)
    }
}

fn u8_to_channel(v: u8) -> SpeakerChannelMode {
    match v {
        0 => SpeakerChannelMode::Left,
        1 => SpeakerChannelMode::Right,
        3 => SpeakerChannelMode::Alternating,
        _ => SpeakerChannelMode::Both,
    }
}

fn u8_to_tone(v: u8) -> TestToneType {
    match v {
        1 => TestToneType::PureSine440,
        2 => TestToneType::FrequencySweep,
        3 => TestToneType::DeepBass110,
        4 => TestToneType::PinkNoise,
        _ => TestToneType::MusicalChime,
    }
}

pub struct AudioTestService {
    stream: Mutex<Option<Stream>>,
    pub telemetry: Arc<SharedAudioTelemetry>,
}

impl Default for AudioTestService {
    fn default() -> Self {
        Self {
            stream: Mutex::new(None),
            telemetry: Arc::new(SharedAudioTelemetry::default()),
        }
    }
}

impl AudioTestService {
    pub fn get_output_devices() -> Vec<AudioDeviceInfo> {
        let host = cpal::default_host();
        let default_name = host
            .default_output_device()
            .and_then(|d| d.description().ok().map(|desc| desc.name().to_owned()));

        let mut list = Vec::new();
        if let Ok(devices) = host.output_devices() {
            for (idx, d) in devices.enumerate() {
                let name = d
                    .description()
                    .ok()
                    .map(|desc| desc.name().to_owned())
                    .unwrap_or_else(|| format!("Audio Output #{}", idx + 1));
                let is_default = default_name.as_deref() == Some(name.as_str());
                list.push(AudioDeviceInfo {
                    id: name.clone(),
                    friendly_name: name,
                    is_default,
                });
            }
        }
        list.sort_by(|a, b| {
            b.is_default
                .cmp(&a.is_default)
                .then_with(|| a.friendly_name.cmp(&b.friendly_name))
        });
        list
    }

    pub fn start_test(
        &self,
        device_name: Option<&str>,
        channel: SpeakerChannelMode,
        tone: TestToneType,
        volume: f32,
    ) -> Result<(), String> {
        // Increment generation atomically BEFORE replacing stream so any old audio callback
        // never clobbers is_playing / VU meters when switching Left -> Right -> Both!
        let gen = self.telemetry.generation.fetch_add(1, Ordering::SeqCst) + 1;
        self.telemetry.channel_mode.store(channel as u8, Ordering::Relaxed);
        self.telemetry.active_channel.store(channel as u8, Ordering::Relaxed);
        self.telemetry.tone_mode.store(tone as u8, Ordering::Relaxed);
        self.telemetry.volume_bits.store(volume.clamp(0.0, 1.0).to_bits(), Ordering::Relaxed);
        self.telemetry.is_playing.store(true, Ordering::SeqCst);

        // Drop previous stream cleanly
        if let Ok(mut guard) = self.stream.lock() {
            guard.take();
        }

        let host = cpal::default_host();
        let device = device_name
            .and_then(|want| {
                host.output_devices()
                    .ok()?
                    .find(|d| d.description().ok().map(|desc| desc.name().to_owned()).as_deref() == Some(want))
            })
            .or_else(|| host.default_output_device())
            .ok_or_else(|| "No audio output device found".to_owned())?;

        let supported = device
            .default_output_config()
            .map_err(|e| format!("Failed to query output config: {e}"))?;
        let sample_format = supported.sample_format();
        let config: StreamConfig = supported.into();
        let sample_rate = config.sample_rate as f64;
        let channels = config.channels.max(1) as usize;

        let telemetry = Arc::clone(&self.telemetry);
        let mut synth = ToneSynth::new(sample_rate);

        let err_fn = |err| {
            let _ = err;
        };

        let stream = match sample_format {
            SampleFormat::F32 => device.build_output_stream(
                config.clone(),
                move |data: &mut [f32], _| {
                    if telemetry.generation.load(Ordering::Relaxed) != gen {
                        data.fill(0.0);
                        return;
                    }
                    synth.fill_f32(data, channels, &telemetry);
                },
                err_fn,
                None,
            ),
            SampleFormat::I16 => device.build_output_stream(
                config.clone(),
                move |data: &mut [i16], _| {
                    if telemetry.generation.load(Ordering::Relaxed) != gen {
                        data.fill(0);
                        return;
                    }
                    let mut peak_l = 0.0f32;
                    let mut peak_r = 0.0f32;
                    let mut eff_ch = SpeakerChannelMode::Both;
                    for frame in data.chunks_mut(channels) {
                        let (l, r, ch) = synth.next_stereo(&telemetry);
                        eff_ch = ch;
                        peak_l = peak_l.max(l.abs());
                        peak_r = peak_r.max(r.abs());
                        write_stereo_i16(frame, l, r);
                    }
                    telemetry.left_peak.store(peak_l.clamp(0.0, 1.0).to_bits(), Ordering::Relaxed);
                    telemetry.right_peak.store(peak_r.clamp(0.0, 1.0).to_bits(), Ordering::Relaxed);
                    telemetry.active_channel.store(eff_ch as u8, Ordering::Relaxed);
                },
                err_fn,
                None,
            ),
            SampleFormat::U16 => device.build_output_stream(
                config.clone(),
                move |data: &mut [u16], _| {
                    if telemetry.generation.load(Ordering::Relaxed) != gen {
                        data.fill(u16::MAX / 2);
                        return;
                    }
                    let mut peak_l = 0.0f32;
                    let mut peak_r = 0.0f32;
                    let mut eff_ch = SpeakerChannelMode::Both;
                    for frame in data.chunks_mut(channels) {
                        let (l, r, ch) = synth.next_stereo(&telemetry);
                        eff_ch = ch;
                        peak_l = peak_l.max(l.abs());
                        peak_r = peak_r.max(r.abs());
                        let ls = ((l.clamp(-1.0, 1.0) * 0.5 + 0.5) * u16::MAX as f32) as u16;
                        let rs = ((r.clamp(-1.0, 1.0) * 0.5 + 0.5) * u16::MAX as f32) as u16;
                        if let Some(s) = frame.get_mut(0) {
                            *s = ls;
                        }
                        if let Some(s) = frame.get_mut(1) {
                            *s = rs;
                        }
                        for extra in frame.iter_mut().skip(2) {
                            *extra = u16::MAX / 2;
                        }
                    }
                    telemetry.left_peak.store(peak_l.clamp(0.0, 1.0).to_bits(), Ordering::Relaxed);
                    telemetry.right_peak.store(peak_r.clamp(0.0, 1.0).to_bits(), Ordering::Relaxed);
                    telemetry.active_channel.store(eff_ch as u8, Ordering::Relaxed);
                },
                err_fn,
                None,
            ),
            _ => return Err(format!("Unsupported output sample format: {sample_format:?}")),
        }
        .map_err(|e| format!("Failed to build output stream: {e}"))?;

        stream
            .play()
            .map_err(|e| format!("Failed to play output stream: {e}"))?;

        if let Ok(mut guard) = self.stream.lock() {
            *guard = Some(stream);
        }
        Ok(())
    }

    pub fn set_volume(&self, volume: f32) {
        self.telemetry
            .volume_bits
            .store(volume.clamp(0.0, 1.0).to_bits(), Ordering::Relaxed);
    }

    pub fn set_tone(&self, tone: TestToneType) {
        self.telemetry.tone_mode.store(tone as u8, Ordering::Relaxed);
    }

    pub fn stop(&self) {
        self.telemetry.generation.fetch_add(1, Ordering::SeqCst);
        self.telemetry.is_playing.store(false, Ordering::SeqCst);
        self.telemetry.left_peak.store(0, Ordering::Relaxed);
        self.telemetry.right_peak.store(0, Ordering::Relaxed);
        if let Ok(mut guard) = self.stream.lock() {
            guard.take();
        }
    }

    pub fn is_playing(&self) -> bool {
        self.telemetry.is_playing.load(Ordering::Relaxed)
    }
}

impl Drop for AudioTestService {
    fn drop(&mut self) {
        self.stop();
    }
}

fn write_stereo_i16(frame: &mut [i16], l: f32, r: f32) {
    let li = (l.clamp(-1.0, 1.0) * i16::MAX as f32) as i16;
    let ri = (r.clamp(-1.0, 1.0) * i16::MAX as f32) as i16;
    if let Some(s) = frame.get_mut(0) {
        *s = li;
    }
    if let Some(s) = frame.get_mut(1) {
        *s = ri;
    }
    for extra in frame.iter_mut().skip(2) {
        *extra = 0;
    }
}

struct ToneSynth {
    sample_rate: f64,
    phase: f64,
    phase2: f64,
    phase3: f64,
    elapsed: f64,
    rng_state: u64,
    pink_b: [f32; 7],
}

impl ToneSynth {
    fn new(sample_rate: f64) -> Self {
        Self {
            sample_rate: sample_rate.max(8000.0),
            phase: 0.0,
            phase2: 0.0,
            phase3: 0.0,
            elapsed: 0.0,
            rng_state: 0x9E37_79B9_7F4A_7C15,
            pink_b: [0.0; 7],
        }
    }

    fn next_white(&mut self) -> f32 {
        // Fast xorshift64* PRNG
        let mut x = self.rng_state;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        self.rng_state = x;
        let norm = (x.wrapping_mul(0x2545_F491_4F6C_DD1D) >> 40) as f32 / (1u32 << 24) as f32;
        norm * 2.0 - 1.0
    }

    fn next_stereo(&mut self, telemetry: &SharedAudioTelemetry) -> (f32, f32, SpeakerChannelMode) {
        let dt = 1.0 / self.sample_rate;
        self.elapsed += dt;

        let mode = u8_to_channel(telemetry.channel_mode.load(Ordering::Relaxed));
        let eff_ch = if mode == SpeakerChannelMode::Alternating {
            let cyc = self.elapsed % 6.0;
            if cyc < 2.0 {
                SpeakerChannelMode::Left
            } else if cyc < 4.0 {
                SpeakerChannelMode::Right
            } else {
                SpeakerChannelMode::Both
            }
        } else {
            mode
        };

        let tone = u8_to_tone(telemetry.tone_mode.load(Ordering::Relaxed));
        let vol = f32::from_bits(telemetry.volume_bits.load(Ordering::Relaxed)).clamp(0.0, 1.0);

        let mut sample = match tone {
            TestToneType::PureSine440 => {
                self.phase = (self.phase + TAU * 440.0 * dt) % TAU;
                (self.phase.sin() * 0.65) as f32
            }
            TestToneType::DeepBass110 => {
                self.phase = (self.phase + TAU * 110.0 * dt) % TAU;
                self.phase2 = (self.phase2 + TAU * 220.0 * dt) % TAU;
                (self.phase.sin() * 0.65 + self.phase2.sin() * 0.20) as f32
            }
            TestToneType::FrequencySweep => {
                let cyc = (self.elapsed % 4.0) / 4.0;
                let freq = 220.0 * 16.0f64.powf(cyc); // 220 Hz -> 3520 Hz log sweep
                self.phase = (self.phase + TAU * freq * dt) % TAU;
                (self.phase.sin() * 0.55) as f32
            }
            TestToneType::PinkNoise => {
                let white = self.next_white();
                self.pink_b[0] = 0.99886 * self.pink_b[0] + white * 0.0555179;
                self.pink_b[1] = 0.99332 * self.pink_b[1] + white * 0.0750759;
                self.pink_b[2] = 0.96900 * self.pink_b[2] + white * 0.1538520;
                self.pink_b[3] = 0.86650 * self.pink_b[3] + white * 0.3104856;
                self.pink_b[4] = 0.55000 * self.pink_b[4] + white * 0.5329522;
                self.pink_b[5] = -0.7616 * self.pink_b[5] - white * 0.0168980;
                let pink = (self.pink_b.iter().sum::<f32>() + white * 0.5362) * 0.09;
                self.pink_b[6] = white * 0.115926;
                pink.clamp(-0.8, 0.8)
            }
            TestToneType::MusicalChime => {
                let beat = self.elapsed % 1.0;
                let note = (self.elapsed as usize) % 4;
                let base_freq = match note {
                    0 => 523.25,
                    1 => 659.25,
                    2 => 783.99,
                    _ => 1046.50,
                };
                let env = (-beat * 3.8).exp() * (beat / 0.015).min(1.0);
                self.phase = (self.phase + TAU * base_freq * dt) % TAU;
                self.phase2 = (self.phase2 + TAU * (base_freq * 1.5) * dt) % TAU;
                self.phase3 = (self.phase3 + TAU * (base_freq * 0.5) * dt) % TAU;
                let wave = self.phase.sin() * 0.6 + self.phase2.sin() * 0.2 + self.phase3.sin() * 0.25;
                (wave * env * 0.78) as f32
            }
        };

        // Soft 40ms fade-in
        if self.elapsed < 0.04 {
            sample *= (self.elapsed / 0.04) as f32;
        }

        let left = if matches!(eff_ch, SpeakerChannelMode::Left | SpeakerChannelMode::Both) {
            sample * vol
        } else {
            0.0
        };
        let right = if matches!(eff_ch, SpeakerChannelMode::Right | SpeakerChannelMode::Both) {
            sample * vol
        } else {
            0.0
        };

        (left, right, eff_ch)
    }

    fn fill_f32(&mut self, data: &mut [f32], channels: usize, telemetry: &SharedAudioTelemetry) {
        let mut peak_l = 0.0f32;
        let mut peak_r = 0.0f32;
        let mut eff_ch = SpeakerChannelMode::Both;
        for frame in data.chunks_mut(channels) {
            let (l, r, ch) = self.next_stereo(telemetry);
            eff_ch = ch;
            peak_l = peak_l.max(l.abs());
            peak_r = peak_r.max(r.abs());
            if let Some(s) = frame.get_mut(0) {
                *s = l;
            }
            if let Some(s) = frame.get_mut(1) {
                *s = r;
            }
            for extra in frame.iter_mut().skip(2) {
                *extra = 0.0;
            }
        }
        telemetry.left_peak.store(peak_l.clamp(0.0, 1.0).to_bits(), Ordering::Relaxed);
        telemetry.right_peak.store(peak_r.clamp(0.0, 1.0).to_bits(), Ordering::Relaxed);
        telemetry.active_channel.store(eff_ch as u8, Ordering::Relaxed);
    }
}
