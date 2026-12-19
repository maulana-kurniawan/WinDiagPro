using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.UI;

namespace WinDiagPro.Pages;

public sealed partial class SpeakerPage : Page, ILocalizablePage
{
    private readonly AudioTestService _audioService = new();
    private List<AudioOutputDeviceInfo> _devices = new();
    private int _lastLayoutTier = -1;

    public SpeakerPage()
    {
        InitializeComponent();
        _audioService.LevelsUpdated += OnLevelsUpdated;
        _audioService.PlaybackStopped += OnPlaybackStopped;
        ApplyLocalization();
        ResponsiveLayoutHelper.AttachResponsiveHandler(this, RootStack, ApplyResponsiveLayout);
    }

    private void ApplyResponsiveLayout(double w)
    {
        int tier = w < 460 ? 0 : (w < 540 ? 1 : (w < 780 ? 2 : (w < 900 ? 3 : 4)));
        if (_lastLayoutTier == tier) return;
        _lastLayoutTier = tier;

        bool stackHeader = w < 780;
        HeaderDeviceControls.Width = stackHeader ? double.NaN : 306;
        HeaderDeviceControls.HorizontalAlignment = stackHeader ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            HeaderGrid, HeaderTitleArea, HeaderDeviceControls,
            isStacked: stackHeader,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: new GridLength(306),
            colSpacing: 14, rowSpacing: 10);

        double ringSize = w < 540 ? 78 : 108;
        LeftRingBox.Width = LeftRingBox.Height = ringSize;
        RightRingBox.Width = RightRingBox.Height = ringSize;
        LeftSpeakerCard.Padding = RightSpeakerCard.Padding = w < 540 ? new Thickness(10) : new Thickness(16);

        // Stereo visual preview stage: 5 cols side-by-side when wide, or Speakers+VUs on Row 0 + full-width Status/Stop on Row 1
        SpeakerStageGrid.ColumnDefinitions.Clear();
        SpeakerStageGrid.RowDefinitions.Clear();
        if (w < 780)
        {
            SpeakerStageGrid.ColumnSpacing = w < 540 ? 6 : 10;
            SpeakerStageGrid.RowSpacing = 14;
            SpeakerStageGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            SpeakerStageGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            SpeakerStageGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            SpeakerStageGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            SpeakerStageGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SpeakerStageGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(LeftSpeakerCard, 0); Grid.SetColumn(LeftSpeakerCard, 0); Grid.SetColumnSpan(LeftSpeakerCard, 1);
            Grid.SetRow(LeftVuPanel, 0); Grid.SetColumn(LeftVuPanel, 1); Grid.SetColumnSpan(LeftVuPanel, 1);
            Grid.SetRow(RightVuPanel, 0); Grid.SetColumn(RightVuPanel, 2); Grid.SetColumnSpan(RightVuPanel, 1);
            Grid.SetRow(RightSpeakerCard, 0); Grid.SetColumn(RightSpeakerCard, 3); Grid.SetColumnSpan(RightSpeakerCard, 1);
            Grid.SetRow(CenterBridgePanel, 1); Grid.SetColumn(CenterBridgePanel, 0); Grid.SetColumnSpan(CenterBridgePanel, 4);
        }
        else
        {
            SpeakerStageGrid.ColumnSpacing = 18;
            SpeakerStageGrid.RowSpacing = 0;
            SpeakerStageGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            SpeakerStageGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            SpeakerStageGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(195) });
            SpeakerStageGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            SpeakerStageGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            SpeakerStageGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(LeftSpeakerCard, 0); Grid.SetColumn(LeftSpeakerCard, 0); Grid.SetColumnSpan(LeftSpeakerCard, 1);
            Grid.SetRow(LeftVuPanel, 0); Grid.SetColumn(LeftVuPanel, 1); Grid.SetColumnSpan(LeftVuPanel, 1);
            Grid.SetRow(CenterBridgePanel, 0); Grid.SetColumn(CenterBridgePanel, 2); Grid.SetColumnSpan(CenterBridgePanel, 1);
            Grid.SetRow(RightVuPanel, 0); Grid.SetColumn(RightVuPanel, 3); Grid.SetColumnSpan(RightVuPanel, 1);
            Grid.SetRow(RightSpeakerCard, 0); Grid.SetColumn(RightSpeakerCard, 4); Grid.SetColumnSpan(RightSpeakerCard, 1);
        }
        SpeakerStageGrid.InvalidateMeasure();
        SpeakerStageGrid.InvalidateArrange();

        // 4 primary channel test buttons: 4-col (wide), 2x2 (medium), 1-col (extra narrow)
        ResponsiveLayoutHelper.ApplyUniformGrid(
            ChannelButtonsGrid,
            [TestLeftBtn, TestRightBtn, TestBothBtn, TestAutoBtn],
            columns: w < 460 ? 1 : (w < 900 ? 2 : 4),
            colSpacing: 12, rowSpacing: 12);

        // Signal generator & confirmation cards
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            BottomCardsGrid, ToneSettingsCard, ConfirmCard,
            isStacked: w < 900,
            wideFirstCol: new GridLength(1.2, GridUnitType.Star),
            wideSecondCol: new GridLength(1, GridUnitType.Star),
            colSpacing: 16, rowSpacing: 14);

        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            ToneControlsGrid, ToneTypePanel, VolumePanel,
            isStacked: w < 540,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: new GridLength(1, GridUnitType.Star),
            colSpacing: 16, rowSpacing: 12);

        ResponsiveLayoutHelper.ApplyUniformGrid(
            CheckboxesGrid,
            [LeftOkCheck, RightOkCheck, BothOkCheck],
            columns: w < 460 ? 1 : 3,
            colSpacing: 10, rowSpacing: 4);
    }

    public void ApplyLocalization()
    {
        PageTitleText.Text = Loc.T("Speaker & Audio Diagnostics", "Diagnostik Speaker & Audio");
        PageSubtitleText.Text = Loc.T(
            "Test left, right, stereo channels, and frequency response of your speakers.",
            "Uji saluran kiri, kanan, stereo keduanya, serta respons frekuensi speaker Anda.");
        DeviceComboBox.PlaceholderText = Loc.T("Select Audio Device", "Pilih Perangkat Audio");
        ToolTipService.SetToolTip(RefreshDevicesBtn, Loc.T("Refresh Audio Devices", "Muat Ulang Perangkat Audio"));

        LeftSpeakerTitleText.Text = Loc.T("LEFT SPEAKER (L)", "SPEAKER KIRI (L)");
        RightSpeakerTitleText.Text = Loc.T("RIGHT SPEAKER (R)", "SPEAKER KANAN (R)");
        OutputStatusHeadingText.Text = Loc.T("OUTPUT STATUS", "STATUS OUTPUT");
        StopSoundBtnText.Text = Loc.T("Stop Sound", "Hentikan Suara");

        TestLeftTitleText.Text = Loc.T("Test Left Channel", "Tes Suara Kiri");
        TestLeftSubText.Text = Loc.T("Left Channel Only (100% L)", "Hanya Saluran L (100% Kiri)");
        TestRightTitleText.Text = Loc.T("Test Right Channel", "Tes Suara Kanan");
        TestRightSubText.Text = Loc.T("Right Channel Only (100% R)", "Hanya Saluran R (100% Kanan)");
        TestBothTitleText.Text = Loc.T("Test Both (Stereo)", "Tes Keduanya (Stereo)");
        TestBothSubText.Text = Loc.T("Simultaneous L + R Output", "Saluran L + R Bersamaan");
        TestAutoTitleText.Text = Loc.T("Auto Test L → R → L+R", "Tes Otomatis L → R → L+R");
        TestAutoSubText.Text = Loc.T("Switches Every 2 Seconds", "Bergantian Tiap 2 Detik");

        ToneSettingsHeadingText.Text = Loc.T("Test Tone & Volume Settings", "Pengaturan Nada Uji & Volume");
        ToneTypeLabelText.Text = Loc.T("Test Signal Type", "Jenis Suara Uji");
        ToneChimeItem.Content = Loc.T("Musical Chime (Pleasant)", "Chime Melodi (Nyaman)");
        ToneSineItem.Content = Loc.T("Sine Wave 440 Hz (Standard)", "Sine Wave 440 Hz (Standar)");
        ToneSweepItem.Content = Loc.T("Frequency Sweep (220–3520 Hz)", "Frequency Sweep (220–3520 Hz)");
        ToneBassItem.Content = Loc.T("Deep Bass Test (110 Hz)", "Deep Bass Test (110 Hz)");
        TonePinkItem.Content = Loc.T("Pink Noise (Acoustic)", "Pink Noise (Akustik)");
        VolumeOutputLabelText.Text = Loc.T("Test Output Volume", "Volume Output Uji");

        ConfirmHeadingText.Text = Loc.T("Speaker Test Confirmation", "Konfirmasi Hasil Tes Speaker");
        ConfirmSubText.Text = Loc.T("Check each channel that sounds clear without distortion:", "Centang saluran yang terdengar jelas dan tanpa distorsi:");
        LeftOkCheck.Content = Loc.T("Left (L) OK", "Kiri (L) OK");
        RightOkCheck.Content = Loc.T("Right (R) OK", "Kanan (R) OK");
        BothOkCheck.Content = Loc.T("Stereo OK", "Stereo OK");

        if (_audioService.IsPlaying)
        {
            UpdateActiveChannelLabel(_audioService.ActiveChannel);
            UpdateChannelVisualHighlight(_audioService.ActiveChannel);
        }
        else
        {
            ActiveChannelText.Text = Loc.T("Ready", "Siap Diuji");
            LeftStatusLabel.Text = Loc.T("Standby", "Standby");
            RightStatusLabel.Text = Loc.T("Standby", "Standby");
        }
    }

    private void UpdateActiveChannelLabel(SpeakerChannelMode mode)
    {
        ActiveChannelText.Text = mode switch
        {
            SpeakerChannelMode.Left => Loc.T("Playing: Left (L)", "Memutar: Kiri (L)"),
            SpeakerChannelMode.Right => Loc.T("Playing: Right (R)", "Memutar: Kanan (R)"),
            SpeakerChannelMode.Both => Loc.T("Playing: Stereo (L+R)", "Memutar: Stereo (L+R)"),
            SpeakerChannelMode.Alternating => Loc.T("Auto L → R → L+R", "Otomatis L → R → L+R"),
            _ => Loc.T("Active", "Aktif")
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ApplyLocalization();
        LoadDevices();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _audioService.Stop();
    }

    private void LoadDevices()
    {
        _devices = _audioService.GetOutputDevices();
        DeviceComboBox.ItemsSource = _devices;
        if (_devices.Count > 0)
        {
            DeviceComboBox.SelectedIndex = 0;
        }
    }

    private void RefreshDevices_Click(object sender, RoutedEventArgs e) => LoadDevices();

    private void DeviceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_audioService.IsPlaying)
        {
            StartSelectedChannel(_audioService.ActiveChannel);
        }
    }

    private TestToneType GetSelectedTone()
    {
        if (ToneComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag &&
            Enum.TryParse<TestToneType>(tag, out var tone))
        {
            return tone;
        }
        return TestToneType.MusicalChime;
    }

    private void StartSelectedChannel(SpeakerChannelMode mode)
    {
        AudioInfoBar.IsOpen = false;
        try
        {
            var selected = DeviceComboBox.SelectedItem as AudioOutputDeviceInfo;
            float vol = (float)(VolumeSlider.Value / 100.0);
            _audioService.StartTest(selected?.Id, mode, GetSelectedTone(), vol);

            StopButton.IsEnabled = true;
            UpdateActiveChannelLabel(mode);
            UpdateChannelVisualHighlight(mode);
        }
        catch (Exception ex)
        {
            StopButton.IsEnabled = _audioService.IsPlaying;
            AudioInfoBar.Title = Loc.T("Failed to Play Audio", "Gagal Memutar Audio");
            AudioInfoBar.Message = ex.Message;
            AudioInfoBar.IsOpen = true;
        }
    }

    private void TestLeft_Click(object sender, RoutedEventArgs e) => StartSelectedChannel(SpeakerChannelMode.Left);
    private void TestRight_Click(object sender, RoutedEventArgs e) => StartSelectedChannel(SpeakerChannelMode.Right);
    private void TestBoth_Click(object sender, RoutedEventArgs e) => StartSelectedChannel(SpeakerChannelMode.Both);
    private void TestAutoSequence_Click(object sender, RoutedEventArgs e) => StartSelectedChannel(SpeakerChannelMode.Alternating);

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        _audioService.Stop();
    }

    private void ToneComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ToneComboBox is null) return;
        _audioService.SetTone(GetSelectedTone());
    }

    private void VolumeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (VolumePercentText is null) return;
        VolumePercentText.Text = $"{(int)e.NewValue}%";
        _audioService.SetVolume((float)(e.NewValue / 100.0));
    }

    private void OnLevelsUpdated(float left, float right, SpeakerChannelMode effectiveChannel)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            double lHeight = Math.Clamp(left * 140.0, 4, 140);
            double rHeight = Math.Clamp(right * 140.0, 4, 140);
            LeftVuFill.Height = lHeight;
            RightVuFill.Height = rHeight;
            LeftDbText.Text = $"{(int)(left * 100)}%";
            RightDbText.Text = $"{(int)(right * 100)}%";

            // Smooth reactive speaker cone pulse animation
            double lScale = 1.0 + left * 0.22;
            double rScale = 1.0 + right * 0.22;
            LeftOuterScale.ScaleX = LeftOuterScale.ScaleY = lScale;
            LeftInnerScale.ScaleX = LeftInnerScale.ScaleY = 1.0 + left * 0.14;
            LeftPulseOuter.Opacity = left > 0.01 ? 0.35 + left * 0.65 : 0.2;

            RightOuterScale.ScaleX = RightOuterScale.ScaleY = rScale;
            RightInnerScale.ScaleX = RightInnerScale.ScaleY = 1.0 + right * 0.14;
            RightPulseOuter.Opacity = right > 0.01 ? 0.35 + right * 0.65 : 0.2;

            if (_audioService.IsPlaying)
            {
                UpdateChannelVisualHighlight(effectiveChannel);
            }
        });
    }

    private void UpdateChannelVisualHighlight(SpeakerChannelMode active)
    {
        bool leftActive = active is SpeakerChannelMode.Left or SpeakerChannelMode.Both;
        bool rightActive = active is SpeakerChannelMode.Right or SpeakerChannelMode.Both;

        LeftSpeakerCard.BorderBrush = new SolidColorBrush(leftActive
            ? Color.FromArgb(255, 56, 189, 248)
            : Color.FromArgb(40, 255, 255, 255));
        LeftSpeakerIcon.Foreground = new SolidColorBrush(leftActive
            ? Color.FromArgb(255, 56, 189, 248)
            : Color.FromArgb(255, 148, 163, 184));
        LeftStatusLabel.Text = leftActive ? Loc.T("Playing Audio", "Aktif Mengeluarkan Suara") : Loc.T("Muted", "Mute (Hening)");

        RightSpeakerCard.BorderBrush = new SolidColorBrush(rightActive
            ? Color.FromArgb(255, 167, 139, 250)
            : Color.FromArgb(40, 255, 255, 255));
        RightSpeakerIcon.Foreground = new SolidColorBrush(rightActive
            ? Color.FromArgb(255, 167, 139, 250)
            : Color.FromArgb(255, 148, 163, 184));
        RightStatusLabel.Text = rightActive ? Loc.T("Playing Audio", "Aktif Mengeluarkan Suara") : Loc.T("Muted", "Mute (Hening)");
    }

    private void OnPlaybackStopped()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            // Guard against stale queued callbacks if user already started another channel
            if (_audioService.IsPlaying) return;

            StopButton.IsEnabled = false;
            ActiveChannelText.Text = Loc.T("Ready", "Siap Diuji");
            LeftStatusLabel.Text = "Standby";
            RightStatusLabel.Text = "Standby";
            LeftVuFill.Height = 4;
            RightVuFill.Height = 4;
            LeftDbText.Text = "0%";
            RightDbText.Text = "0%";
            LeftOuterScale.ScaleX = LeftOuterScale.ScaleY = 1.0;
            LeftInnerScale.ScaleX = LeftInnerScale.ScaleY = 1.0;
            RightOuterScale.ScaleX = RightOuterScale.ScaleY = 1.0;
            RightInnerScale.ScaleX = RightInnerScale.ScaleY = 1.0;
            LeftPulseOuter.Opacity = 0.25;
            RightPulseOuter.Opacity = 0.25;
            LeftSpeakerCard.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            RightSpeakerCard.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            LeftSpeakerIcon.Foreground = new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));
            RightSpeakerIcon.Foreground = new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));
        });
    }

    private void VerificationCheck_Changed(object sender, RoutedEventArgs e)
    {
        int count = (LeftOkCheck.IsChecked == true ? 1 : 0)
                  + (RightOkCheck.IsChecked == true ? 1 : 0)
                  + (BothOkCheck.IsChecked == true ? 1 : 0);

        if (count == 3)
        {
            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Speaker,
                TestStatus.Passed,
                "L • R • Stereo OK",
                Loc.T("All speaker channels verified normal", "Semua saluran speaker diverifikasi normal"),
                100);
        }
        else if (count > 0)
        {
            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Speaker,
                TestStatus.Testing,
                Loc.T($"{count}/3 Channels OK", $"{count}/3 Saluran OK"),
                Loc.T("Some speaker channels confirmed", "Sebagian saluran speaker telah dikonfirmasi"),
                count * 33.3);
        }
        else
        {
            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Speaker,
                TestStatus.Untested,
                Loc.T("Ready", "Siap Diuji"),
                Loc.T("Test left, right, stereo output + live VU meter", "Uji output kiri, kanan, keduanya + VU meter"),
                0);
        }
    }
}
