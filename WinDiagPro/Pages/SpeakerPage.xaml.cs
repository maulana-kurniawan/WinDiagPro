using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.UI;

namespace WinDiagPro.Pages;

public sealed partial class SpeakerPage : Page
{
    private readonly AudioTestService _audioService = new();
    private List<AudioOutputDeviceInfo> _devices = new();

    public SpeakerPage()
    {
        InitializeComponent();
        _audioService.LevelsUpdated += OnLevelsUpdated;
        _audioService.PlaybackStopped += OnPlaybackStopped;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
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
            ActiveChannelText.Text = mode switch
            {
                SpeakerChannelMode.Left => "Memutar: Kiri (L)",
                SpeakerChannelMode.Right => "Memutar: Kanan (R)",
                SpeakerChannelMode.Both => "Memutar: Stereo (L+R)",
                SpeakerChannelMode.Alternating => "Otomatis L → R → L+R",
                _ => "Aktif"
            };

            UpdateChannelVisualHighlight(mode);
        }
        catch (Exception ex)
        {
            AudioInfoBar.Title = "Gagal Memutar Audio";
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
            double lHeight = Math.Clamp(left * 150.0, 4, 150);
            double rHeight = Math.Clamp(right * 150.0, 4, 150);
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
        LeftStatusLabel.Text = leftActive ? "Aktif Mengeluarkan Suara" : "Mute (Hening)";

        RightSpeakerCard.BorderBrush = new SolidColorBrush(rightActive
            ? Color.FromArgb(255, 167, 139, 250)
            : Color.FromArgb(40, 255, 255, 255));
        RightSpeakerIcon.Foreground = new SolidColorBrush(rightActive
            ? Color.FromArgb(255, 167, 139, 250)
            : Color.FromArgb(255, 148, 163, 184));
        RightStatusLabel.Text = rightActive ? "Aktif Mengeluarkan Suara" : "Mute (Hening)";
    }

    private void OnPlaybackStopped()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            StopButton.IsEnabled = false;
            ActiveChannelText.Text = "Siap Diuji";
            LeftStatusLabel.Text = "Standby";
            RightStatusLabel.Text = "Standby";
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
            DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Speaker, TestStatus.Passed, "L • R • Stereo OK", "Semua saluran speaker diverifikasi normal", 100);
        }
        else if (count > 0)
        {
            DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Speaker, TestStatus.Testing, $"{count}/3 Saluran OK", "Sebagian saluran speaker telah dikonfirmasi", count * 33.3);
        }
        else
        {
            DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Speaker, TestStatus.Untested, "Siap Diuji", "Uji output kiri, kanan, keduanya + VU meter", 0);
        }
    }
}
