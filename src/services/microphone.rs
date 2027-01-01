use crate::models::{AudioDeviceInfo, MicLevelData};
use cpal::traits::{DeviceTrait, HostTrait, StreamTrait};
use cpal::{SampleFormat, Stream, StreamConfig};
use std::collections::VecDeque;
use std::sync::atomic::{AtomicBool, AtomicU64, AtomicUsize, Ordering};
use std::sync::{Arc, Mutex};

pub struct SharedMicState {
    pub level: Mutex<MicLevelData>,
    pub record_buf: Mutex<Vec<f32>>,
    pub record_sample_rate: AtomicUsize,
    pub monitor_ring: Mutex<VecDeque<f32>>,
    pub is_recording: AtomicBool,
    pub is_monitoring: AtomicBool,
    pub is_playing_back: AtomicBool,
    pub playback_gen: AtomicU64,
}

impl Default for SharedMicState {
    fn default() -> Self {
        Self {
            level: Mutex::new(MicLevelData::default()),
            record_buf: Mutex::new(Vec::new()),
            record_sample_rate: AtomicUsize::new(48000),
            monitor_ring: Mutex::new(VecDeque::with_capacity(16384)),
            is_recording: AtomicBool::new(false),
            is_monitoring: AtomicBool::new(false),
            is_playing_back: AtomicBool::new(false),
            playback_gen: AtomicU64::new(0),
        }
    }
}

pub struct MicrophoneService {
    capture_stream: Mutex<Option<Stream>>,
    monitor_stream: Mutex<Option<Stream>>,
    playback_stream: Mutex<Option<Stream>>,
    pub state: Arc<SharedMicState>,
    pub is_capturing: AtomicBool,
    pub active_format: Mutex<String>,
}

impl Default for MicrophoneService {
    fn default() -> Self {
        Self {
            capture_stream: Mutex::new(None),
            monitor_stream: Mutex::new(None),
            playback_stream: Mutex::new(None),
            state: Arc::new(SharedMicState::default()),
            is_capturing: AtomicBool::new(false),
            active_format: Mutex::new("-".into()),
        }
    }
}

impl MicrophoneService {
    pub fn get_input_devices() -> Vec<AudioDeviceInfo> {
        let host = cpal::default_host();
        let default_name = host
            .default_input_device()
            .and_then(|d| d.description().ok().map(|desc| desc.name().to_owned()));

        let mut list = Vec::new();
        if let Ok(devices) = host.input_devices() {
            for (idx, d) in devices.enumerate() {
                let name = d
                    .description()
                    .ok()
                    .map(|desc| desc.name().to_owned())
                    .unwrap_or_else(|| format!("Microphone #{}", idx + 1));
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

    pub fn start_capture(&self, device_name: Option<&str>, live_monitor: bool) -> Result<(), String> {
        self.stop_capture();

        let host = cpal::default_host();
        let device = device_name
            .and_then(|want| {
                host.input_devices()
                    .ok()?
                    .find(|d| d.description().ok().map(|desc| desc.name().to_owned()).as_deref() == Some(want))
            })
            .or_else(|| host.default_input_device())
            .ok_or_else(|| "No microphone detected".to_owned())?;

        let supported = device
            .default_input_config()
            .map_err(|e| format!("Failed to read mic config: {e}"))?;
        let fmt = supported.sample_format();
        let config: StreamConfig = supported.into();
        let channels = config.channels.max(1) as usize;
        let sample_rate = config.sample_rate as usize;
        self.state.record_sample_rate.store(sample_rate, Ordering::Relaxed);

        if let Ok(mut af) = self.active_format.lock() {
            *af = format!("{sample_rate} Hz • {channels} Ch • {fmt:?}");
        }

        let state = Arc::clone(&self.state);
        let max_record_samples = sample_rate * 15; // 15 seconds cap

        let err_fn = |err| {
            let _ = err;
        };

        let process_mono = move |mono: &[f32], state: &SharedMicState| {
            if mono.is_empty() {
                return;
            }
            let mut peak = 0.0f32;
            let mut sum_sq = 0.0f64;
            for &s in mono {
                peak = peak.max(s.abs());
                sum_sq += (s as f64) * (s as f64);
            }
            let rms = (sum_sq / mono.len() as f64).sqrt() as f32;
            let db = if peak > 0.0001 {
                (20.0 * (peak as f64).log10()).clamp(-60.0, 0.0)
            } else {
                -60.0
            };

            const POINTS: usize = 96;
            let mut wave = vec![0.0f32; POINTS];
            let step = mono.len() as f64 / POINTS as f64;
            for (i, w) in wave.iter_mut().enumerate() {
                let idx = ((i as f64 * step) as usize).min(mono.len() - 1);
                *w = mono[idx].clamp(-1.0, 1.0);
            }

            if let Ok(mut lv) = state.level.lock() {
                lv.peak_linear = peak.clamp(0.0, 1.0);
                lv.rms_linear = rms.clamp(0.0, 1.0);
                lv.decibels = db;
                lv.waveform = wave;
            }

            if state.is_recording.load(Ordering::Relaxed) {
                if let Ok(mut buf) = state.record_buf.lock() {
                    if buf.len() < max_record_samples {
                        let remain = max_record_samples - buf.len();
                        let take = mono.len().min(remain);
                        buf.extend_from_slice(&mono[..take]);
                        if buf.len() >= max_record_samples {
                            state.is_recording.store(false, Ordering::SeqCst);
                        }
                    }
                }
            }

            if state.is_monitoring.load(Ordering::Relaxed) {
                if let Ok(mut ring) = state.monitor_ring.lock() {
                    let cap = sample_rate / 3; // ~330ms max buffer
                    for &s in mono {
                        if ring.len() >= cap {
                            ring.pop_front();
                        }
                        ring.push_back(s);
                    }
                }
            }
        };

        let stream = match fmt {
            SampleFormat::F32 => {
                let st = Arc::clone(&state);
                device.build_input_stream(
                    config.clone(),
                    move |data: &[f32], _| {
                        let mono: Vec<f32> = data.chunks(channels).map(|f| f[0]).collect();
                        process_mono(&mono, &st);
                    },
                    err_fn,
                    None,
                )
            }
            SampleFormat::I16 => {
                let st = Arc::clone(&state);
                device.build_input_stream(
                    config.clone(),
                    move |data: &[i16], _| {
                        let mono: Vec<f32> = data
                            .chunks(channels)
                            .map(|f| f[0] as f32 / 32768.0)
                            .collect();
                        process_mono(&mono, &st);
                    },
                    err_fn,
                    None,
                )
            }
            SampleFormat::U16 => {
                let st = Arc::clone(&state);
                device.build_input_stream(
                    config.clone(),
                    move |data: &[u16], _| {
                        let mono: Vec<f32> = data
                            .chunks(channels)
                            .map(|f| (f[0] as f32 / 32768.0) - 1.0)
                            .collect();
                        process_mono(&mono, &st);
                    },
                    err_fn,
                    None,
                )
            }
            _ => return Err(format!("Unsupported mic sample format: {fmt:?}")),
        }
        .map_err(|e| format!("Failed to build capture stream: {e}"))?;

        stream
            .play()
            .map_err(|e| format!("Failed to start mic capture: {e}"))?;

        if let Ok(mut g) = self.capture_stream.lock() {
            *g = Some(stream);
        }
        self.is_capturing.store(true, Ordering::SeqCst);

        if live_monitor {
            self.set_live_monitor(true);
        }
        Ok(())
    }

    pub fn set_live_monitor(&self, enabled: bool) {
        self.state.is_monitoring.store(enabled, Ordering::SeqCst);
        if !enabled {
            if let Ok(mut g) = self.monitor_stream.lock() {
                g.take();
            }
            if let Ok(mut ring) = self.state.monitor_ring.lock() {
                ring.clear();
            }
            return;
        }
        if !self.is_capturing.load(Ordering::Relaxed) {
            return;
        }
        let host = cpal::default_host();
        let Some(dev) = host.default_output_device() else {
            return;
        };
        let Ok(supported) = dev.default_output_config() else {
            return;
        };
        let fmt = supported.sample_format();
        let config: StreamConfig = supported.into();
        let channels = config.channels.max(1) as usize;
        let state = Arc::clone(&self.state);

        let stream = match fmt {
            SampleFormat::F32 => dev.build_output_stream(
                config.clone(),
                move |data: &mut [f32], _| {
                    let mut ring = state.monitor_ring.lock().ok();
                    for frame in data.chunks_mut(channels) {
                        let s = ring.as_mut().and_then(|r| r.pop_front()).unwrap_or(0.0);
                        for ch in frame.iter_mut() {
                            *ch = s;
                        }
                    }
                },
                |_| {},
                None,
            ),
            SampleFormat::I16 => dev.build_output_stream(
                config.clone(),
                move |data: &mut [i16], _| {
                    let mut ring = state.monitor_ring.lock().ok();
                    for frame in data.chunks_mut(channels) {
                        let s = ring.as_mut().and_then(|r| r.pop_front()).unwrap_or(0.0);
                        let v = (s.clamp(-1.0, 1.0) * i16::MAX as f32) as i16;
                        for ch in frame.iter_mut() {
                            *ch = v;
                        }
                    }
                },
                |_| {},
                None,
            ),
            _ => return,
        };
        if let Ok(s) = stream {
            if s.play().is_ok() {
                if let Ok(mut g) = self.monitor_stream.lock() {
                    *g = Some(s);
                }
            }
        }
    }

    pub fn start_recording(&self) {
        if !self.is_capturing.load(Ordering::Relaxed) {
            return;
        }
        self.stop_playback();
        if let Ok(mut buf) = self.state.record_buf.lock() {
            buf.clear();
        }
        self.state.is_recording.store(true, Ordering::SeqCst);
    }

    pub fn stop_recording(&self) {
        self.state.is_recording.store(false, Ordering::SeqCst);
    }

    pub fn has_recording(&self) -> bool {
        self.state.record_buf.lock().is_ok_and(|b| b.len() > 256)
    }

    pub fn recorded_seconds(&self) -> f32 {
        let sr = self.state.record_sample_rate.load(Ordering::Relaxed).max(1) as f32;
        self.state
            .record_buf
            .lock()
            .map(|b| b.len() as f32 / sr)
            .unwrap_or(0.0)
    }

    pub fn play_recording(&self) -> Result<(), String> {
        self.stop_playback();
        let samples = self
            .state
            .record_buf
            .lock()
            .map(|b| b.clone())
            .unwrap_or_default();
        if samples.len() < 256 {
            return Err("No recording available".into());
        }
        let rec_sr = self.state.record_sample_rate.load(Ordering::Relaxed).max(8000) as f64;
        let host = cpal::default_host();
        let dev = host
            .default_output_device()
            .ok_or_else(|| "No audio output device".to_owned())?;
        let supported = dev
            .default_output_config()
            .map_err(|e| format!("Output config error: {e}"))?;
        let fmt = supported.sample_format();
        let config: StreamConfig = supported.into();
        let out_sr = config.sample_rate as f64;
        let channels = config.channels.max(1) as usize;
        let ratio = rec_sr / out_sr.max(1.0);

        let gen = self.state.playback_gen.fetch_add(1, Ordering::SeqCst) + 1;
        self.state.is_playing_back.store(true, Ordering::SeqCst);
        let state = Arc::clone(&self.state);
        let mut cursor = 0.0f64;

        let stream = match fmt {
            SampleFormat::F32 => dev.build_output_stream(
                config.clone(),
                move |data: &mut [f32], _| {
                    if state.playback_gen.load(Ordering::Relaxed) != gen {
                        data.fill(0.0);
                        return;
                    }
                    for frame in data.chunks_mut(channels) {
                        let idx = cursor as usize;
                        let s = if idx < samples.len() {
                            cursor += ratio;
                            samples[idx]
                        } else {
                            state.is_playing_back.store(false, Ordering::Relaxed);
                            0.0
                        };
                        for ch in frame.iter_mut() {
                            *ch = s;
                        }
                    }
                },
                |_| {},
                None,
            ),
            SampleFormat::I16 => dev.build_output_stream(
                config.clone(),
                move |data: &mut [i16], _| {
                    if state.playback_gen.load(Ordering::Relaxed) != gen {
                        data.fill(0);
                        return;
                    }
                    for frame in data.chunks_mut(channels) {
                        let idx = cursor as usize;
                        let s = if idx < samples.len() {
                            cursor += ratio;
                            samples[idx]
                        } else {
                            state.is_playing_back.store(false, Ordering::Relaxed);
                            0.0
                        };
                        let v = (s.clamp(-1.0, 1.0) * i16::MAX as f32) as i16;
                        for ch in frame.iter_mut() {
                            *ch = v;
                        }
                    }
                },
                |_| {},
                None,
            ),
            _ => return Err(format!("Unsupported playback format: {fmt:?}")),
        }
        .map_err(|e| format!("Failed to build playback stream: {e}"))?;

        stream.play().map_err(|e| format!("Playback failed: {e}"))?;
        if let Ok(mut g) = self.playback_stream.lock() {
            *g = Some(stream);
        }
        Ok(())
    }

    pub fn stop_playback(&self) {
        self.state.playback_gen.fetch_add(1, Ordering::SeqCst);
        self.state.is_playing_back.store(false, Ordering::SeqCst);
        if let Ok(mut g) = self.playback_stream.lock() {
            g.take();
        }
    }

    pub fn stop_capture(&self) {
        self.stop_recording();
        self.set_live_monitor(false);
        self.stop_playback();
        self.is_capturing.store(false, Ordering::SeqCst);
        if let Ok(mut g) = self.capture_stream.lock() {
            g.take();
        }
        if let Ok(mut lv) = self.state.level.lock() {
            *lv = MicLevelData::default();
        }
    }
}

impl Drop for MicrophoneService {
    fn drop(&mut self) {
        self.stop_capture();
    }
}
