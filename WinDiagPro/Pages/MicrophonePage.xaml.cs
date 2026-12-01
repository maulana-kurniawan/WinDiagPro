using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.Foundation;
using Windows.UI;

namespace WinDiagPro.Pages;

public sealed partial class MicrophonePage : Page
{
    private readonly MicrophoneService _micService = new();
    private List<AudioInputDeviceInfo> _mics = new();
    private DispatcherTimer? _recordTimer;
    private int _recordSeconds;
    private float _peakHold;
    private bool _voiceEverDetected;

    public MicrophonePage()
    {
        InitializeComponent();
        _micService.LevelUpdated += OnLevelUpdated;
        _micService.PlaybackFinished += OnPlaybackFinished;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadMicrophones();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        StopEverything();
    }

    private void LoadMicrophones()
    {
        _mics = _micService.GetInputDevices();
        MicComboBox.ItemsSource = _mics;
        if (_mics.Count > 0)
        {
            MicComboBox.SelectedIndex = 0;
            MicInfoBar.IsOpen = false;
        }
        else
        {
            MicInfoBar.Title = "Mikrofon Tidak Terdeteksi";
            MicInfoBar.Message = "Pastikan mikrofon terpasang dan izin akses Mikrofon aktif di Windows Privacy Settings.";
            MicInfoBar.Severity = InfoBarSeverity.Warning;
            MicInfoBar.IsOpen = true;
        }
    }

    private void RefreshMics_Click(object sender, RoutedEventArgs e)
    {
        StopEverything();
        LoadMicrophones();
    }

    private void MicComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_micService.IsCapturing)
        {
            StartMicCapture();
        }
    }

    private void ToggleMicBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_micService.IsCapturing)
            StopEverything();
        else
            StartMicCapture();
    }

    private void StartMicCapture()
    {
        MicInfoBar.IsOpen = false;
        try
        {
            var dev = MicComboBox.SelectedItem as AudioInputDeviceInfo;
            _peakHold = 0f;
            _micService.StartCapture(dev?.Id, LiveMonitorToggle.IsOn);

            MicFormatText.Text = $"Format: {_micService.ActiveFormatDescription}";
            MicLiveDot.Fill = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94));
            MicLiveStatusText.Text = "LIVE • Mendengarkan";
            MicLiveStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128));
            ToggleMicText.Text = "Hentikan Mic";
            ToggleMicIcon.Glyph = "\uE71A";
            RecordBtn.IsEnabled = true;
            PlayBtn.IsEnabled = _micService.HasRecording;
            RecordStatusText.Text = "Mikrofon aktif! Coba berbicara atau klik 'Rekam Suara' untuk uji rekaman.";
        }
        catch (Exception ex)
        {
            MicInfoBar.Title = "Gagal Membuka Mikrofon";
            MicInfoBar.Message = ex.Message;
            MicInfoBar.Severity = InfoBarSeverity.Error;
            MicInfoBar.IsOpen = true;
            StopEverything();
        }
    }

    private void StopEverything()
    {
        _recordTimer?.Stop();
        _recordTimer = null;
        _micService.StopCapture();

        MicLiveDot.Fill = new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));
        MicLiveStatusText.Text = "Standby";
        MicLiveStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 203, 213, 225));
        ToggleMicText.Text = "Mulai Tes Mic";
        ToggleMicIcon.Glyph = "\uE720";
        RecordBtn.IsEnabled = false;
        RecordBtnText.Text = "Rekam Suara";
        PlayBtn.IsEnabled = _micService.HasRecording;
        PlayBtnText.Text = "Putar Rekaman";
        MeterFillBar.Width = 4;
        DbReadoutText.Text = "-60,0 dB";
        WaveformLine.Points.Clear();
    }

    private void RecordBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_micService.IsRecording)
        {
            FinishRecording();
        }
        else
        {
            _recordSeconds = 0;
            _micService.StartVoiceRecording();
            RecordBtnText.Text = "Stop (0 dtk)";
            PlayBtn.IsEnabled = false;
            RecordStatusText.Text = "● Merekam suara... bicaralah dengan jelas (maks 15 detik).";

            _recordTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _recordTimer.Tick += (_, _) =>
            {
                _recordSeconds++;
                RecordBtnText.Text = $"Stop ({_recordSeconds} dtk)";
                if (_recordSeconds >= 15)
                {
                    FinishRecording();
                }
            };
            _recordTimer.Start();
        }
    }

    private void FinishRecording()
    {
        _recordTimer?.Stop();
        _recordTimer = null;
        _micService.StopVoiceRecording();
        RecordBtnText.Text = "Rekam Ulang";
        PlayBtn.IsEnabled = _micService.HasRecording;
        RecordStatusText.Text = _micService.HasRecording
            ? $"Rekaman selesai ({Math.Max(1, _recordSeconds)} detik). Klik 'Putar Rekaman' untuk mendengarkan hasilnya."
            : "Tidak ada data rekaman tersimpan.";
    }

    private void PlayBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_micService.IsPlayingBack)
        {
            _micService.StopPlayback();
            PlayBtnText.Text = "Putar Rekaman";
            PlayIcon.Glyph = "\uE768";
            return;
        }

        try
        {
            // Temporarily turn off live monitor during playback to avoid echo
            if (LiveMonitorToggle.IsOn) LiveMonitorToggle.IsOn = false;
            _micService.PlayLastRecording();
            PlayBtnText.Text = "Stop Putar";
            PlayIcon.Glyph = "\uE71A";
            RecordStatusText.Text = "Memutar ulang hasil rekaman suara mikrofon...";
        }
        catch (Exception ex)
        {
            RecordStatusText.Text = $"Gagal memutar rekaman: {ex.Message}";
        }
    }

    private void OnPlaybackFinished()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            PlayBtnText.Text = "Putar Rekaman";
            PlayIcon.Glyph = "\uE768";
            RecordStatusText.Text = "Pemutaran selesai. Bagaimana kejernihan suara mikrofon Anda?";
        });
    }

    private void LiveMonitorToggle_Toggled(object sender, RoutedEventArgs e)
    {
        _micService.SetLiveMonitor(LiveMonitorToggle.IsOn);
    }

    private void OnLevelUpdated(MicLevelData data)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_micService.IsCapturing) return;

            if (data.PeakLinear > _peakHold) _peakHold = data.PeakLinear;
            else _peakHold = Math.Max(data.PeakLinear, _peakHold * 0.96f);

            double trackW = MeterTrackGrid.ActualWidth > 20 ? MeterTrackGrid.ActualWidth : 800;
            // Boost visual responsiveness gently on voice levels
            double visualPct = Math.Clamp((data.Decibels + 55.0) / 55.0, 0.0, 1.0);
            MeterFillBar.Width = Math.Max(4, visualPct * trackW);
            DbReadoutText.Text = $"{data.Decibels:0.0} dB";
            PeakPercentText.Text = $"{(int)(visualPct * 100)}% (Peak: {(int)(_peakHold * 100)}%)";

            if (data.PeakLinear > 0.035f && !_voiceEverDetected)
            {
                _voiceEverDetected = true;
                VoiceDetectedBadge.Background = new SolidColorBrush(Color.FromArgb(45, 34, 197, 94));
                VoiceDetectedText.Text = "Suara Terdeteksi ✓";
                VoiceDetectedText.Foreground = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128));
                DiagnosticStateService.Instance.UpdateStatus(
                    ModuleKey.Microphone,
                    TestStatus.Testing,
                    "Input Aktif",
                    $"Sinyal suara terdeteksi ({data.Decibels:0.#} dB)",
                    60);
            }

            // Draw real-time oscilloscope waveform
            double w = WaveformCanvas.ActualWidth > 20 ? WaveformCanvas.ActualWidth : 900;
            double h = WaveformCanvas.ActualHeight > 20 ? WaveformCanvas.ActualHeight : 190;
            double midY = h / 2.0;

            var pts = new PointCollection();
            int n = data.WaveformSamples.Length;
            for (int i = 0; i < n; i++)
            {
                double x = (i / (double)Math.Max(1, n - 1)) * w;
                double y = midY - (data.WaveformSamples[i] * midY * 1.35);
                pts.Add(new Point(x, Math.Clamp(y, 4, h - 4)));
            }
            WaveformLine.Points = pts;
        });
    }

    private void WaveformCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        WaveformLine.Points.Clear();
    }

    private void MarkPass_Click(object sender, RoutedEventArgs e)
    {
        string micName = (MicComboBox.SelectedItem as AudioInputDeviceInfo)?.FriendlyName ?? "Mikrofon";
        DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Microphone, TestStatus.Passed, "Mikrofon Normal", $"{micName} terverifikasi jernih & responsif", 100);
        RecordStatusText.Text = "✓ Status mikrofon ditandai NORMAL di Dashboard.";
    }

    private void MarkFail_Click(object sender, RoutedEventArgs e)
    {
        string micName = (MicComboBox.SelectedItem as AudioInputDeviceInfo)?.FriendlyName ?? "Mikrofon";
        DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Microphone, TestStatus.Failed, "Bermasalah", $"{micName} dilaporkan bermasalah", 100);
        RecordStatusText.Text = "✕ Status mikrofon ditandai BERMASALAH di Dashboard.";
    }
}
