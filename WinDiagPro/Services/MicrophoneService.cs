using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace WinDiagPro.Services;

public sealed class AudioInputDeviceInfo
{
    public string Id { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
    public override string ToString() => IsDefault ? $"{FriendlyName} (Default)" : FriendlyName;
}

public sealed class MicLevelData
{
    public float PeakLinear { get; init; }       // 0..1
    public float RmsLinear { get; init; }        // 0..1
    public double Decibels { get; init; }        // -60..0 dBFS
    public float[] WaveformSamples { get; init; } = [];
}

public sealed class MicrophoneService : IDisposable
{
    private WasapiCapture? _capture;
    private WasapiOut? _monitorOut;
    private BufferedWaveProvider? _monitorBuffer;
    private WasapiOut? _playbackOut;
    private WaveStream? _playbackReader;

    private MemoryStream? _recordedWavStream;
    private WaveFileWriter? _wavWriter;
    private byte[]? _lastRecordingBytes;
    private readonly object _lock = new();
    private long _playbackGeneration;
    private bool _isRecording;
    private bool _isMonitoring;

    public bool IsCapturing { get; private set; }
    public bool IsRecording => _isRecording;
    public bool IsPlayingBack { get; private set; }
    public bool HasRecording => _lastRecordingBytes is { Length: > 100 };
    public string ActiveFormatDescription { get; private set; } = "-";

    public event Action<MicLevelData>? LevelUpdated;
    public event Action? PlaybackFinished;

    public List<AudioInputDeviceInfo> GetInputDevices()
    {
        var list = new List<AudioInputDeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? defaultId = null;
            try
            {
                using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                defaultId = def.ID;
            }
            catch
            {
                try
                {
                    using var def2 = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
                    defaultId = def2.ID;
                }
                catch { }
            }

            foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                list.Add(new AudioInputDeviceInfo
                {
                    Id = d.ID,
                    FriendlyName = d.FriendlyName,
                    IsDefault = d.ID == defaultId
                });
                d.Dispose();
            }
        }
        catch { }

        return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.FriendlyName).ToList();
    }

    public void StartCapture(string? deviceId, bool enableLiveMonitor = false)
    {
        StopCapture();

        lock (_lock)
        {
            MMDevice? dev = null;
            using (var enumerator = new MMDeviceEnumerator())
            {
                if (!string.IsNullOrEmpty(deviceId))
                {
                    try { dev = enumerator.GetDevice(deviceId); } catch { }
                }
                dev ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
            }

            _capture = new WasapiCapture(dev);
            var fmt = _capture.WaveFormat;
            ActiveFormatDescription = $"{fmt.SampleRate:N0} Hz • {fmt.Channels} Ch • {fmt.BitsPerSample}-bit {fmt.Encoding}";

            _isMonitoring = enableLiveMonitor;
            if (_isMonitoring)
            {
                SetupLiveMonitor(fmt);
            }

            _capture.DataAvailable += OnCaptureDataAvailable;
            _capture.StartRecording();
            IsCapturing = true;
        }
    }

    private void SetupLiveMonitor(WaveFormat fmt)
    {
        try
        {
            _monitorBuffer = new BufferedWaveProvider(fmt)
            {
                DiscardOnBufferOverflow = true,
                BufferDuration = TimeSpan.FromMilliseconds(350)
            };
            _monitorOut = new WasapiOut(AudioClientShareMode.Shared, 60);
            _monitorOut.Init(_monitorBuffer);
            _monitorOut.Play();
        }
        catch
        {
            StopLiveMonitorInternal();
        }
    }

    public void SetLiveMonitor(bool enabled)
    {
        lock (_lock)
        {
            _isMonitoring = enabled;
            if (!IsCapturing || _capture is null) return;

            if (enabled && _monitorOut is null)
            {
                SetupLiveMonitor(_capture.WaveFormat);
            }
            else if (!enabled)
            {
                StopLiveMonitorInternal();
            }
        }
    }

    private void StopLiveMonitorInternal()
    {
        try
        {
            _monitorOut?.Stop();
            _monitorOut?.Dispose();
        }
        catch { }
        _monitorOut = null;
        _monitorBuffer = null;
    }

    private void OnCaptureDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;

        WaveFormat fmt;
        lock (_lock)
        {
            if (_capture is null) return;
            fmt = _capture.WaveFormat;

            if (_isRecording && _wavWriter is not null)
            {
                try { _wavWriter.Write(e.Buffer, 0, e.BytesRecorded); } catch { }
            }

            if (_isMonitoring && _monitorBuffer is not null)
            {
                try { _monitorBuffer.AddSamples(e.Buffer, 0, e.BytesRecorded); } catch { }
            }
        }

        // Compute Peak, RMS, dBFS & downsampled waveform (~120 points for silky smooth UI oscilloscope)
        int channels = Math.Max(1, fmt.Channels);
        float peak = 0f;
        double sumSq = 0;
        var allSamples = new List<float>();

        if (fmt.Encoding == WaveFormatEncoding.IeeeFloat && fmt.BitsPerSample == 32)
        {
            int frameBytes = 4 * channels;
            for (int off = 0; off + frameBytes <= e.BytesRecorded; off += frameBytes)
            {
                float s = BitConverter.ToSingle(e.Buffer, off);
                float abs = MathF.Abs(s);
                if (abs > peak) peak = abs;
                sumSq += s * s;
                allSamples.Add(Math.Clamp(s, -1f, 1f));
            }
        }
        else if (fmt.BitsPerSample == 16)
        {
            int frameBytes = 2 * channels;
            for (int off = 0; off + frameBytes <= e.BytesRecorded; off += frameBytes)
            {
                float s = BitConverter.ToInt16(e.Buffer, off) / 32768f;
                float abs = MathF.Abs(s);
                if (abs > peak) peak = abs;
                sumSq += s * s;
                allSamples.Add(Math.Clamp(s, -1f, 1f));
            }
        }

        if (allSamples.Count == 0) return;

        float rms = (float)Math.Sqrt(sumSq / allSamples.Count);
        double db = peak > 0.0001f ? Math.Clamp(20.0 * Math.Log10(peak), -60.0, 0.0) : -60.0;

        const int targetPoints = 96;
        float[] wave = new float[targetPoints];
        double step = (double)allSamples.Count / targetPoints;
        for (int i = 0; i < targetPoints; i++)
        {
            int idx = Math.Clamp((int)(i * step), 0, allSamples.Count - 1);
            wave[i] = allSamples[idx];
        }

        LevelUpdated?.Invoke(new MicLevelData
        {
            PeakLinear = Math.Clamp(peak, 0f, 1f),
            RmsLinear = Math.Clamp(rms, 0f, 1f),
            Decibels = db,
            WaveformSamples = wave
        });
    }

    public void StartVoiceRecording()
    {
        lock (_lock)
        {
            if (!IsCapturing || _capture is null) return;
            StopPlaybackInternal();

            _wavWriter?.Dispose();
            _recordedWavStream?.Dispose();

            _recordedWavStream = new MemoryStream();
            _wavWriter = new WaveFileWriter(new IgnoreDisposeStream(_recordedWavStream), _capture.WaveFormat);
            _isRecording = true;
        }
    }

    public void StopVoiceRecording()
    {
        lock (_lock)
        {
            if (!_isRecording) return;
            _isRecording = false;
            try
            {
                _wavWriter?.Flush();
                _wavWriter?.Dispose();
            }
            catch { }
            _wavWriter = null;

            if (_recordedWavStream is not null && _recordedWavStream.Length > 44)
            {
                _lastRecordingBytes = _recordedWavStream.ToArray();
            }
            _recordedWavStream?.Dispose();
            _recordedWavStream = null;
        }
    }

    public void PlayLastRecording()
    {
        lock (_lock)
        {
            StopPlaybackInternal();
            if (_lastRecordingBytes is null || _lastRecordingBytes.Length <= 44) return;

            long gen = Interlocked.Increment(ref _playbackGeneration);
            var ms = new MemoryStream(_lastRecordingBytes, writable: false);
            _playbackReader = new WaveFileReader(ms);
            _playbackOut = new WasapiOut(AudioClientShareMode.Shared, 60);
            _playbackOut.PlaybackStopped += (_, _) =>
            {
                if (Volatile.Read(ref _playbackGeneration) != gen) return;
                lock (_lock) { IsPlayingBack = false; }
                PlaybackFinished?.Invoke();
            };
            _playbackOut.Init(_playbackReader);
            _playbackOut.Play();
            IsPlayingBack = true;
        }
    }

    public void StopPlayback()
    {
        lock (_lock)
        {
            StopPlaybackInternal();
        }
    }

    private void StopPlaybackInternal()
    {
        Interlocked.Increment(ref _playbackGeneration);
        IsPlayingBack = false;
        try { _playbackOut?.Stop(); } catch { }
        try { _playbackOut?.Dispose(); } catch { }
        try { _playbackReader?.Dispose(); } catch { }
        _playbackOut = null;
        _playbackReader = null;
    }

    public void StopCapture()
    {
        lock (_lock)
        {
            StopVoiceRecording();
            StopLiveMonitorInternal();
            StopPlaybackInternal();
            IsCapturing = false;

            if (_capture is not null)
            {
                _capture.DataAvailable -= OnCaptureDataAvailable;
                try { _capture.StopRecording(); } catch { }
                try { _capture.Dispose(); } catch { }
                _capture = null;
            }
        }
    }

    public void Dispose() => StopCapture();

    private sealed class IgnoreDisposeStream : Stream
    {
        private readonly Stream _inner;
        public IgnoreDisposeStream(Stream inner) => _inner = inner;
        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
        protected override void Dispose(bool disposing) { /* keep inner MemoryStream alive to call ToArray() */ }
    }
}
