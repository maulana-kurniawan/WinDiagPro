using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.Foundation;
using Windows.UI;

namespace WinDiagPro.Pages;

public sealed partial class MicrophonePage : Page, ILocalizablePage
{
    private readonly MicrophoneService _micService = new();
    private List<AudioInputDeviceInfo> _mics = new();
    private DispatcherTimer? _recordTimer;
    private int _recordSeconds;
    private float _peakHold;
    private bool _voiceEverDetected;
    private int _lastLayoutTier = -1;

    public MicrophonePage()
    {
        InitializeComponent();
        _micService.LevelUpdated += OnLevelUpdated;
        _micService.PlaybackFinished += OnPlaybackFinished;
        ApplyLocalization();
        ResponsiveLayoutHelper.AttachResponsiveHandler(this, RootStack, ApplyResponsiveLayout);
    }

    private void ApplyResponsiveLayout(double w)
    {
        int tier = w < 520 ? 0 : (w < 740 ? 1 : (w < 940 ? 2 : 3));
        if (_lastLayoutTier == tier) return;
        _lastLayoutTier = tier;

        bool stackHeader = w < 740;
        HeaderMicControls.Width = stackHeader ? double.NaN : 306;
        HeaderMicControls.HorizontalAlignment = stackHeader ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            HeaderGrid, HeaderTitleArea, HeaderMicControls,
            isStacked: stackHeader,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: new GridLength(306),
            colSpacing: 14, rowSpacing: 10);

        bool stackStageHeader = w < 740;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            StageHeaderGrid, StageLeftMeta, StageRightMeta,
            isStacked: stackStageHeader,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 12, rowSpacing: 8);
        StageRightMeta.HorizontalAlignment = stackStageHeader ? HorizontalAlignment.Left : HorizontalAlignment.Right;

        bool stackCards = w < 940;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            BottomActionGrid, RecordCard, MonitorCard,
            isStacked: stackCards,
            wideFirstCol: new GridLength(1.25, GridUnitType.Star),
            wideSecondCol: new GridLength(1, GridUnitType.Star),
            colSpacing: 16, rowSpacing: 14);

        ResponsiveLayoutHelper.ApplyUniformGrid(
            RecordButtonsGrid,
            [ToggleMicBtn, RecordBtn, PlayBtn],
            columns: w < 520 ? 1 : 3,
            colSpacing: 10, rowSpacing: 10);
    }

    public void ApplyLocalization()
    {
        PageTitleText.Text = Loc.T("Microphone Diagnostics", "Diagnostik Mikrofon");
        PageSubtitleText.Text = Loc.T(
            "Monitor real-time voice waveforms, dB levels, record & play back audio to verify microphone clarity.",
            "Pantau gelombang suara real-time, level dB, rekam & putar ulang suara untuk cek kejernihan mikrofon.");
        MicComboBox.PlaceholderText = Loc.T("Select Microphone", "Pilih Perangkat Mikrofon");
        ToolTipService.SetToolTip(RefreshMicsBtn, Loc.T("Refresh Microphones", "Muat Ulang Mikrofon"));

        InputLevelHeadingText.Text = Loc.T("MICROPHONE INPUT LEVEL", "LEVEL INPUT MIKROFON");
        RecordCardTitleText.Text = Loc.T("Record & Playback Voice Test", "Rekam & Putar Ulang Uji Suara");
        RecordCardSubText.Text = Loc.T(
            "Record a few seconds of your voice and play it back to verify clarity, zero static, and proper volume.",
            "Rekam suara Anda beberapa detik lalu putar ulang untuk memastikan audio jernih, tanpa kresek, dan volume memadai.");
        MonitorCardTitleText.Text = Loc.T("Live Monitor & Confirmation", "Monitor Langsung & Konfirmasi");
        LiveMonitorToggle.Header = Loc.T("Listen Live (Audio Loopback)", "Dengarkan Suara Langsung (Loopback)");
        LiveMonitorToggle.OnContent = Loc.T("Active (Use headphones to avoid feedback)", "Aktif (Gunakan headset agar tidak feedback)");
        LiveMonitorToggle.OffContent = Loc.T("Off", "Mati");
        MicPassBtnText.Text = Loc.T("Microphone OK", "Mikrofon Normal");
        MicFailBtnText.Text = Loc.T("Issue Found", "Bermasalah");

        VoiceDetectedText.Text = _voiceEverDetected
            ? Loc.T("Voice Detected ✓", "Suara Terdeteksi ✓")
            : Loc.T("Speak into your microphone...", "Coba berbicara ke mikrofon...");

        if (_micService.IsCapturing)
        {
            MicLiveStatusText.Text = Loc.T("LIVE • Listening", "LIVE • Mendengarkan");
            ToggleMicText.Text = Loc.T("Stop Mic", "Hentikan Mic");
            RecordBtnText.Text = _micService.IsRecording
                ? Loc.T($"Stop ({_recordSeconds}s)", $"Stop ({_recordSeconds} dtk)")
                : (_micService.HasRecording ? Loc.T("Re-Record", "Rekam Ulang") : Loc.T("Record Voice", "Rekam Suara"));
        }
        else
        {
            MicLiveStatusText.Text = "Standby";
            ToggleMicText.Text = Loc.T("Start Mic Test", "Mulai Tes Mic");
            RecordBtnText.Text = Loc.T("Record Voice", "Rekam Suara");
            RecordStatusText.Text = Loc.T("Click 'Start Mic Test' to activate the microphone.", "Klik 'Mulai Tes Mic' untuk mengaktifkan mikrofon.");
        }

        PlayBtnText.Text = _micService.IsPlayingBack
            ? Loc.T("Stop Playback", "Stop Putar")
            : Loc.T("Play Recording", "Putar Rekaman");
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ApplyLocalization();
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
            MicInfoBar.Title = Loc.T("No Microphone Detected", "Mikrofon Tidak Terdeteksi");
            MicInfoBar.Message = Loc.T(
                "Ensure a microphone is connected and Microphone access is enabled in Windows Privacy Settings.",
                "Pastikan mikrofon terpasang dan izin akses Mikrofon aktif di Windows Privacy Settings.");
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
            MicLiveStatusText.Text = Loc.T("LIVE • Listening", "LIVE • Mendengarkan");
            MicLiveStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128));
            ToggleMicText.Text = Loc.T("Stop Mic", "Hentikan Mic");
            ToggleMicIcon.Glyph = "\uE71A";
            RecordBtn.IsEnabled = true;
            PlayBtn.IsEnabled = _micService.HasRecording;
            RecordStatusText.Text = Loc.T(
                "Microphone active! Speak into it or click 'Record Voice' to run a playback test.",
                "Mikrofon aktif! Coba berbicara atau klik 'Rekam Suara' untuk uji rekaman.");
        }
        catch (Exception ex)
        {
            MicInfoBar.Title = Loc.T("Failed to Open Microphone", "Gagal Membuka Mikrofon");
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
        ToggleMicText.Text = Loc.T("Start Mic Test", "Mulai Tes Mic");
        ToggleMicIcon.Glyph = "\uE720";
        RecordBtn.IsEnabled = false;
        RecordBtnText.Text = Loc.T("Record Voice", "Rekam Suara");
        PlayBtn.IsEnabled = _micService.HasRecording;
        PlayBtnText.Text = Loc.T("Play Recording", "Putar Rekaman");
        MeterFillBar.Width = 4;
        DbReadoutText.Text = "-60.0 dB";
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
            RecordBtnText.Text = Loc.T("Stop (0s)", "Stop (0 dtk)");
            PlayBtn.IsEnabled = false;
            RecordStatusText.Text = Loc.T(
                "● Recording voice... speak clearly (max 15 seconds).",
                "● Merekam suara... bicaralah dengan jelas (maks 15 detik).");

            _recordTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _recordTimer.Tick += (_, _) =>
            {
                _recordSeconds++;
                RecordBtnText.Text = Loc.T($"Stop ({_recordSeconds}s)", $"Stop ({_recordSeconds} dtk)");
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
        RecordBtnText.Text = Loc.T("Re-Record", "Rekam Ulang");
        PlayBtn.IsEnabled = _micService.HasRecording;
        RecordStatusText.Text = _micService.HasRecording
            ? Loc.T(
                $"Recording complete ({Math.Max(1, _recordSeconds)}s). Click 'Play Recording' to listen.",
                $"Rekaman selesai ({Math.Max(1, _recordSeconds)} detik). Klik 'Putar Rekaman' untuk mendengarkan hasilnya.")
            : Loc.T("No recording data saved.", "Tidak ada data rekaman tersimpan.");
    }

    private void PlayBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_micService.IsPlayingBack)
        {
            _micService.StopPlayback();
            PlayBtnText.Text = Loc.T("Play Recording", "Putar Rekaman");
            PlayIcon.Glyph = "\uE768";
            return;
        }

        try
        {
            // Temporarily turn off live monitor during playback to avoid echo
            if (LiveMonitorToggle.IsOn) LiveMonitorToggle.IsOn = false;
            _micService.PlayLastRecording();
            PlayBtnText.Text = Loc.T("Stop Playback", "Stop Putar");
            PlayIcon.Glyph = "\uE71A";
            RecordStatusText.Text = Loc.T("Playing back recorded microphone audio...", "Memutar ulang hasil rekaman suara mikrofon...");
        }
        catch (Exception ex)
        {
            RecordStatusText.Text = Loc.T($"Failed to play recording: {ex.Message}", $"Gagal memutar rekaman: {ex.Message}");
        }
    }

    private void OnPlaybackFinished()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            PlayBtnText.Text = Loc.T("Play Recording", "Putar Rekaman");
            PlayIcon.Glyph = "\uE768";
            RecordStatusText.Text = Loc.T(
                "Playback finished. How was your microphone clarity?",
                "Pemutaran selesai. Bagaimana kejernihan suara mikrofon Anda?");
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
                VoiceDetectedText.Text = Loc.T("Voice Detected ✓", "Suara Terdeteksi ✓");
                VoiceDetectedText.Foreground = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128));
                DiagnosticStateService.Instance.UpdateStatus(
                    ModuleKey.Microphone,
                    TestStatus.Testing,
                    Loc.T("Input Active", "Input Aktif"),
                    Loc.T($"Voice signal detected ({data.Decibels:0.#} dB)", $"Sinyal suara terdeteksi ({data.Decibels:0.#} dB)"),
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
        string micName = (MicComboBox.SelectedItem as AudioInputDeviceInfo)?.FriendlyName ?? Loc.T("Microphone", "Mikrofon");
        DiagnosticStateService.Instance.UpdateStatus(
            ModuleKey.Microphone,
            TestStatus.Passed,
            Loc.T("Microphone OK", "Mikrofon Normal"),
            Loc.T($"{micName} verified clear & responsive", $"{micName} terverifikasi jernih & responsif"),
            100);
        RecordStatusText.Text = Loc.T("✓ Microphone marked NORMAL on Dashboard.", "✓ Status mikrofon ditandai NORMAL di Dashboard.");
    }

    private void MarkFail_Click(object sender, RoutedEventArgs e)
    {
        string micName = (MicComboBox.SelectedItem as AudioInputDeviceInfo)?.FriendlyName ?? Loc.T("Microphone", "Mikrofon");
        DiagnosticStateService.Instance.UpdateStatus(
            ModuleKey.Microphone,
            TestStatus.Failed,
            Loc.T("Issue Found", "Bermasalah"),
            Loc.T($"{micName} reported an issue", $"{micName} dilaporkan bermasalah"),
            100);
        RecordStatusText.Text = Loc.T("✕ Microphone marked ISSUE FOUND on Dashboard.", "✕ Status mikrofon ditandai BERMASALAH di Dashboard.");
    }
}
