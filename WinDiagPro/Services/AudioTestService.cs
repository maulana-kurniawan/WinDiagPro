using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace WinDiagPro.Services;

public enum SpeakerChannelMode
{
    Left,
    Right,
    Both,
    Alternating
}

public enum TestToneType
{
    MusicalChime,
    PureSine440,
    FrequencySweep,
    DeepBass110,
    PinkNoise
}

public sealed class AudioOutputDeviceInfo
{
    public string Id { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
    public override string ToString() => IsDefault ? $"{FriendlyName} (Default)" : FriendlyName;
}

public sealed class AudioTestService : IDisposable
{
    private WasapiOut? _output;
    private StereoDiagnosticWaveProvider? _provider;
    private readonly object _lock = new();
    private long _playbackGeneration;

    public event Action<float, float, SpeakerChannelMode>? LevelsUpdated;
    public event Action? PlaybackStopped;

    public bool IsPlaying { get; private set; }
    public SpeakerChannelMode ActiveChannel { get; private set; } = SpeakerChannelMode.Both;

    public List<AudioOutputDeviceInfo> GetOutputDevices()
    {
        var list = new List<AudioOutputDeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? defaultId = null;
            try
            {
                using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                defaultId = def.ID;
            }
            catch { }

            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (var d in devices)
            {
                list.Add(new AudioOutputDeviceInfo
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

    public void StartTest(string? deviceId, SpeakerChannelMode channel, TestToneType tone, float volume, double? durationSeconds = null)
    {
        // Stop any existing stream silently without firing PlaybackStopped so UI Stop button stays active during channel switches
        StopInternal(raiseStoppedEvent: false);

        lock (_lock)
        {
            long gen = Interlocked.Increment(ref _playbackGeneration);

            MMDevice? selectedDevice = null;
            using (var enumerator = new MMDeviceEnumerator())
            {
                if (!string.IsNullOrEmpty(deviceId))
                {
                    try { selectedDevice = enumerator.GetDevice(deviceId); } catch { }
                }
                selectedDevice ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }

            ActiveChannel = channel;
            _provider = new StereoDiagnosticWaveProvider(48000, channel, tone, volume, durationSeconds);
            _provider.LevelsComputed += (l, r, currentCh) =>
            {
                if (Volatile.Read(ref _playbackGeneration) == gen)
                {
                    LevelsUpdated?.Invoke(l, r, currentCh);
                }
            };
            _provider.Completed += () =>
            {
                Task.Run(() =>
                {
                    if (Volatile.Read(ref _playbackGeneration) == gen)
                    {
                        Stop();
                    }
                });
            };

            _output = new WasapiOut(selectedDevice, AudioClientShareMode.Shared, true, 50);
            _output.Init(_provider);
            _output.Play();
            IsPlaying = true;
        }
    }

    public void SetVolume(float volume)
    {
        lock (_lock)
        {
            if (_provider is not null)
            {
                _provider.Volume = Math.Clamp(volume, 0f, 1f);
            }
        }
    }

    public void SetTone(TestToneType tone)
    {
        lock (_lock)
        {
            if (_provider is not null)
            {
                _provider.ToneType = tone;
            }
        }
    }

    public void SetChannel(SpeakerChannelMode channel)
    {
        lock (_lock)
        {
            ActiveChannel = channel;
            if (_provider is not null)
            {
                _provider.ChannelMode = channel;
            }
        }
    }

    public void Stop() => StopInternal(raiseStoppedEvent: true);

    private void StopInternal(bool raiseStoppedEvent)
    {
        bool wasPlaying;
        lock (_lock)
        {
            Interlocked.Increment(ref _playbackGeneration);
            wasPlaying = IsPlaying;
            IsPlaying = false;
            try
            {
                _output?.Stop();
                _output?.Dispose();
            }
            catch { }
            _output = null;
            _provider = null;
        }

        if (raiseStoppedEvent)
        {
            LevelsUpdated?.Invoke(0f, 0f, ActiveChannel);
            if (wasPlaying)
            {
                PlaybackStopped?.Invoke();
            }
        }
    }

    public void Dispose() => Stop();

    private sealed class StereoDiagnosticWaveProvider : WaveProvider32
    {
        private readonly int _sampleRate;
        private readonly double? _durationSeconds;
        private readonly Random _rng = new();
        private double _phase;
        private double _phase2;
        private double _phase3;
        private double _elapsedSeconds;
        private int _meterCounter;
        private float _peakL;
        private float _peakR;
        private float _pinkB0, _pinkB1, _pinkB2, _pinkB3, _pinkB4, _pinkB5, _pinkB6;
        private bool _completedRaised;

        public SpeakerChannelMode ChannelMode { get; set; }
        public TestToneType ToneType { get; set; }
        public float Volume { get; set; }

        public event Action<float, float, SpeakerChannelMode>? LevelsComputed;
        public event Action? Completed;

        public StereoDiagnosticWaveProvider(int sampleRate, SpeakerChannelMode channel, TestToneType tone, float volume, double? durationSeconds)
            : base(sampleRate, 2)
        {
            _sampleRate = sampleRate;
            ChannelMode = channel;
            ToneType = tone;
            Volume = Math.Clamp(volume, 0f, 1f);
            _durationSeconds = durationSeconds;
        }

        public override int Read(float[] buffer, int offset, int sampleCount)
        {
            int frames = sampleCount / 2;
            SpeakerChannelMode effectiveChannel = ChannelMode;

            for (int n = 0; n < frames; n++)
            {
                _elapsedSeconds += 1.0 / _sampleRate;

                if (_durationSeconds.HasValue && _elapsedSeconds >= _durationSeconds.Value)
                {
                    buffer[offset + n * 2] = 0f;
                    buffer[offset + n * 2 + 1] = 0f;
                    if (!_completedRaised)
                    {
                        _completedRaised = true;
                        Completed?.Invoke();
                    }
                    continue;
                }

                // Determine active channel (supports smooth automatic Left -> Right -> Both sequence)
                if (ChannelMode == SpeakerChannelMode.Alternating)
                {
                    double cycle = _elapsedSeconds % 6.0;
                    effectiveChannel = cycle < 2.0 ? SpeakerChannelMode.Left
                                     : cycle < 4.0 ? SpeakerChannelMode.Right
                                     : SpeakerChannelMode.Both;
                }
                else
                {
                    effectiveChannel = ChannelMode;
                }

                float sample = GenerateSample();

                // Soft fade-in over first 40ms to avoid clicks
                if (_elapsedSeconds < 0.04)
                {
                    sample *= (float)(_elapsedSeconds / 0.04);
                }

                float left = effectiveChannel is SpeakerChannelMode.Left or SpeakerChannelMode.Both ? sample * Volume : 0f;
                float right = effectiveChannel is SpeakerChannelMode.Right or SpeakerChannelMode.Both ? sample * Volume : 0f;

                buffer[offset + n * 2] = left;
                buffer[offset + n * 2 + 1] = right;

                float absL = MathF.Abs(left);
                float absR = MathF.Abs(right);
                if (absL > _peakL) _peakL = absL;
                if (absR > _peakR) _peakR = absR;

                _meterCounter++;
                if (_meterCounter >= _sampleRate / 30)
                {
                    LevelsComputed?.Invoke(Math.Clamp(_peakL, 0f, 1f), Math.Clamp(_peakR, 0f, 1f), effectiveChannel);
                    _peakL = 0f;
                    _peakR = 0f;
                    _meterCounter = 0;
                }
            }

            return sampleCount;
        }

        private float GenerateSample()
        {
            double dt = 1.0 / _sampleRate;
            switch (ToneType)
            {
                case TestToneType.PureSine440:
                    _phase += 2.0 * Math.PI * 440.0 * dt;
                    return (float)(Math.Sin(_phase) * 0.65);

                case TestToneType.DeepBass110:
                    _phase += 2.0 * Math.PI * 110.0 * dt;
                    _phase2 += 2.0 * Math.PI * 220.0 * dt;
                    return (float)((Math.Sin(_phase) * 0.65 + Math.Sin(_phase2) * 0.20));

                case TestToneType.FrequencySweep:
                {
                    double sweepCycle = (_elapsedSeconds % 4.0) / 4.0;
                    double freq = 220.0 * Math.Pow(16.0, sweepCycle); // 220 Hz to 3520 Hz logarithmic sweep
                    _phase += 2.0 * Math.PI * freq * dt;
                    return (float)(Math.Sin(_phase) * 0.55);
                }

                case TestToneType.PinkNoise:
                {
                    float white = (float)(_rng.NextDouble() * 2.0 - 1.0);
                    _pinkB0 = 0.99886f * _pinkB0 + white * 0.0555179f;
                    _pinkB1 = 0.99332f * _pinkB1 + white * 0.0750759f;
                    _pinkB2 = 0.96900f * _pinkB2 + white * 0.1538520f;
                    _pinkB3 = 0.86650f * _pinkB3 + white * 0.3104856f;
                    _pinkB4 = 0.55000f * _pinkB4 + white * 0.5329522f;
                    _pinkB5 = -0.7616f * _pinkB5 - white * 0.0168980f;
                    float pink = (_pinkB0 + _pinkB1 + _pinkB2 + _pinkB3 + _pinkB4 + _pinkB5 + _pinkB6 + white * 0.5362f) * 0.09f;
                    _pinkB6 = white * 0.115926f;
                    return Math.Clamp(pink, -0.8f, 0.8f);
                }

                case TestToneType.MusicalChime:
                default:
                {
                    // Pleasant rhythmic warm stereo diagnostic chime (C5 -> E5 -> G5 -> C6)
                    double beatPos = _elapsedSeconds % 1.0;
                    int noteIndex = (int)(_elapsedSeconds % 4.0);
                    double baseFreq = noteIndex switch
                    {
                        0 => 523.25, // C5
                        1 => 659.25, // E5
                        2 => 783.99, // G5
                        _ => 1046.50 // C6
                    };
                    double env = Math.Exp(-beatPos * 3.8) * Math.Min(1.0, beatPos / 0.015);
                    _phase += 2.0 * Math.PI * baseFreq * dt;
                    _phase2 += 2.0 * Math.PI * (baseFreq * 1.5) * dt;
                    _phase3 += 2.0 * Math.PI * (baseFreq * 0.5) * dt;
                    double wave = Math.Sin(_phase) * 0.6 + Math.Sin(_phase2) * 0.2 + Math.Sin(_phase3) * 0.25;
                    return (float)(wave * env * 0.78);
                }
            }
        }
    }
}
