using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.Graphics.Imaging;

namespace WinDiagPro.Pages;

public sealed partial class CameraPage : Page, ILocalizablePage
{
    private readonly CameraService _cameraService = new();
    private readonly SoftwareBitmapSource _imageSource = new();
    private List<CameraDeviceInfo> _cameras = new();
    private int _isRenderingFrame;
    private int _lastLayoutTier = -1;

    public CameraPage()
    {
        InitializeComponent();
        CameraPreviewImage.Source = _imageSource;
        MirrorTransform.ScaleX = -1;
        _cameraService.FrameReady += OnFrameReady;
        _cameraService.FpsUpdated += OnFpsUpdated;
        ApplyLocalization();
        ResponsiveLayoutHelper.AttachResponsiveHandler(this, RootStack, ApplyResponsiveLayout);
    }

    private void ApplyResponsiveLayout(double w)
    {
        int tier = w < 660 ? 0 : (w < 740 ? 1 : (w < 860 ? 2 : 3));
        if (_lastLayoutTier == tier) return;
        _lastLayoutTier = tier;

        bool stackHeader = w < 740;
        HeaderCameraControls.Width = stackHeader ? double.NaN : 306;
        HeaderCameraControls.HorizontalAlignment = stackHeader ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            HeaderGrid, HeaderTitleArea, HeaderCameraControls,
            isStacked: stackHeader,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: new GridLength(306),
            colSpacing: 14, rowSpacing: 10);

        bool stackMain = w < 860;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            CameraMainGrid, CameraViewportCard, CameraSidePanel,
            isStacked: stackMain,
            wideFirstCol: new GridLength(1.65, GridUnitType.Star),
            wideSecondCol: new GridLength(1, GridUnitType.Star),
            colSpacing: 18, rowSpacing: 14);
        CameraViewportSurface.Height = w < 660 ? 320 : 420;
    }

    public void ApplyLocalization()
    {
        PageTitleText.Text = Loc.T("Camera Diagnostics", "Diagnostik Kamera");
        PageSubtitleText.Text = Loc.T(
            "Test live camera preview, frame rate, resolution, mirror flip, and capture test snapshots.",
            "Uji preview kamera real-time, frame rate, resolusi, flip cermin, dan tangkap foto.");
        CameraComboBox.PlaceholderText = Loc.T("Select Camera Device", "Pilih Perangkat Kamera");
        ToolTipService.SetToolTip(RefreshCamerasBtn, Loc.T("Rescan Cameras", "Scan Ulang Kamera"));

        PlaceholderTitle.Text = Loc.T("Camera Preview Ready", "Preview Kamera Siap");
        PlaceholderSub.Text = Loc.T("Click 'Start Camera Preview' to inspect the camera sensor.", "Klik 'Mulai Preview Kamera' untuk memeriksa sensor kamera.");
        CameraControlsHeadingText.Text = Loc.T("Camera Controls", "Kontrol Kamera");
        ToggleCameraText.Text = _cameraService.IsRunning
            ? Loc.T("Stop Preview", "Hentikan Preview")
            : Loc.T("Start Camera Preview", "Mulai Preview Kamera");
        SnapshotBtnText.Text = Loc.T("Take Test Snapshot", "Ambil Foto Uji (Snapshot)");
        MirrorToggle.Header = Loc.T("Mirror Mode (Flip Horizontal)", "Mode Cermin (Flip Horizontal)");
        MirrorToggle.OnContent = Loc.T("On", "Aktif");
        MirrorToggle.OffContent = Loc.T("Off", "Mati");

        SensorInfoHeadingText.Text = Loc.T("Sensor Information", "Informasi Sensor");
        DeviceInfoLabelText.Text = Loc.T("Device", "Perangkat");
        CamCountLabelText.Text = Loc.T("Cameras Found", "Jumlah Kamera");
        ActiveStreamLabelText.Text = Loc.T("Active Stream", "Stream Aktif");
        VerifyCameraHeadingText.Text = Loc.T("Verify Camera Result", "Verifikasi Hasil Kamera");
        CamPassBtnText.Text = Loc.T("Camera OK", "Kamera Normal");
        CamFailBtnText.Text = Loc.T("Issue Found", "Bermasalah");

        CamCountInfo.Text = Loc.T($"{_cameras.Count} camera(s) detected", $"{_cameras.Count} kamera terdeteksi");
        if (_cameras.Count == 0)
        {
            CamNameInfo.Text = Loc.T("No camera found", "Tidak ada kamera ditemukan");
        }
        if (!_cameraService.IsRunning)
        {
            CamStreamInfo.Text = Loc.T("Inactive", "Tidak aktif");
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ApplyLocalization();
        await LoadCamerasAsync();
    }

    protected override async void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        await StopCameraAsync();
    }

    private async Task LoadCamerasAsync()
    {
        _cameras = await _cameraService.GetCamerasAsync();
        CameraComboBox.ItemsSource = _cameras;
        CamCountInfo.Text = Loc.T($"{_cameras.Count} camera(s) detected", $"{_cameras.Count} kamera terdeteksi");

        if (_cameras.Count > 0)
        {
            CameraComboBox.SelectedIndex = 0;
            CamNameInfo.Text = _cameras[0].Name;
            CameraInfoBar.IsOpen = false;
        }
        else
        {
            CamNameInfo.Text = Loc.T("No camera found", "Tidak ada kamera ditemukan");
            CameraInfoBar.Title = Loc.T("No Camera Detected", "Kamera Tidak Terdeteksi");
            CameraInfoBar.Message = Loc.T(
                "Ensure a webcam is connected and Camera access is enabled in Windows Privacy Settings.",
                "Pastikan webcam terpasang dan izin Kamera aktif di Windows Privacy Settings.");
            CameraInfoBar.IsOpen = true;
        }
    }

    private async void RefreshCameras_Click(object sender, RoutedEventArgs e)
    {
        await StopCameraAsync();
        await LoadCamerasAsync();
    }

    private async void CameraComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CameraComboBox.SelectedItem is CameraDeviceInfo cam)
        {
            CamNameInfo.Text = cam.Name;
            if (_cameraService.IsRunning)
            {
                await StartSelectedCameraAsync();
            }
        }
    }

    private async void ToggleCameraButton_Click(object sender, RoutedEventArgs e)
    {
        if (_cameraService.IsRunning)
        {
            await StopCameraAsync();
        }
        else
        {
            await StartSelectedCameraAsync();
        }
    }

    private async Task StartSelectedCameraAsync()
    {
        if (CameraComboBox.SelectedItem is not CameraDeviceInfo cam) return;

        CameraInfoBar.IsOpen = false;
        CameraLoadingRing.IsActive = true;
        ToggleCameraButton.IsEnabled = false;

        try
        {
            var streamInfo = await _cameraService.StartPreviewAsync(cam.Id);
            CameraPlaceholder.Visibility = Visibility.Collapsed;
            LiveBadge.Visibility = Visibility.Visible;
            ResBadge.Visibility = Visibility.Visible;
            FpsBadge.Visibility = Visibility.Visible;
            ResBadgeText.Text = streamInfo.ResolutionText;
            CamStreamInfo.Text = streamInfo.ResolutionText;
            ToggleCameraText.Text = Loc.T("Stop Preview", "Hentikan Preview");
            ToggleCameraIcon.Glyph = "\uE71A";
            SnapshotButton.IsEnabled = true;

            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Camera,
                TestStatus.Testing,
                Loc.T("Preview Active", "Preview Aktif"),
                $"{cam.Name} • {streamInfo.Width}×{streamInfo.Height}",
                50);
        }
        catch (Exception ex)
        {
            CameraInfoBar.Title = Loc.T("Failed to Open Camera", "Gagal Membuka Kamera");
            CameraInfoBar.Message = ex.Message;
            CameraInfoBar.Severity = InfoBarSeverity.Error;
            CameraInfoBar.IsOpen = true;
            await StopCameraAsync();
        }
        finally
        {
            CameraLoadingRing.IsActive = false;
            ToggleCameraButton.IsEnabled = true;
        }
    }

    private async Task StopCameraAsync()
    {
        await _cameraService.StopPreviewAsync();
        CameraPlaceholder.Visibility = Visibility.Visible;
        LiveBadge.Visibility = Visibility.Collapsed;
        ResBadge.Visibility = Visibility.Collapsed;
        FpsBadge.Visibility = Visibility.Collapsed;
        SnapshotButton.IsEnabled = false;
        ToggleCameraText.Text = Loc.T("Start Camera Preview", "Mulai Preview Kamera");
        ToggleCameraIcon.Glyph = "\uE768";
        CamStreamInfo.Text = Loc.T("Inactive", "Tidak aktif");
    }

    private void OnFrameReady(SoftwareBitmap bitmap)
    {
        if (Interlocked.Exchange(ref _isRenderingFrame, 1) == 1)
        {
            bitmap.Dispose();
            return;
        }

        DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (_cameraService.IsRunning)
                {
                    await _imageSource.SetBitmapAsync(bitmap);
                }
            }
            catch { }
            finally
            {
                bitmap.Dispose();
                Interlocked.Exchange(ref _isRenderingFrame, 0);
            }
        });
    }

    private void OnFpsUpdated(double fps)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            FpsBadgeText.Text = $"{fps:0.#} FPS";
        });
    }

    private void MirrorToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (MirrorTransform is null) return;
        MirrorTransform.ScaleX = MirrorToggle.IsOn ? -1 : 1;
    }

    private async void SnapshotButton_Click(object sender, RoutedEventArgs e)
    {
        SnapshotButton.IsEnabled = false;
        try
        {
            var saved = await _cameraService.CaptureSnapshotAsync();
            if (!string.IsNullOrEmpty(saved))
            {
                SnapshotStatusText.Text = Loc.T($"Snapshot saved: {saved}", $"Foto tersimpan: {saved}");
            }
        }
        catch (Exception ex)
        {
            SnapshotStatusText.Text = Loc.T($"Failed to save snapshot: {ex.Message}", $"Gagal menyimpan foto: {ex.Message}");
        }
        finally
        {
            SnapshotButton.IsEnabled = _cameraService.IsRunning;
        }
    }

    private void MarkPass_Click(object sender, RoutedEventArgs e)
    {
        string camName = (CameraComboBox.SelectedItem as CameraDeviceInfo)?.Name ?? Loc.T("Camera", "Kamera");
        DiagnosticStateService.Instance.UpdateStatus(
            ModuleKey.Camera,
            TestStatus.Passed,
            Loc.T("Camera OK", "Kamera Normal"),
            Loc.T($"{camName} verified clear & working", $"{camName} terverifikasi jernih & berfungsi"),
            100);
        SnapshotStatusText.Text = Loc.T("Camera marked NORMAL on Dashboard.", "Status kamera ditandai NORMAL di Dashboard.");
    }

    private void MarkFail_Click(object sender, RoutedEventArgs e)
    {
        string camName = (CameraComboBox.SelectedItem as CameraDeviceInfo)?.Name ?? Loc.T("Camera", "Kamera");
        DiagnosticStateService.Instance.UpdateStatus(
            ModuleKey.Camera,
            TestStatus.Failed,
            Loc.T("Issue Found", "Bermasalah"),
            Loc.T($"{camName} reported an issue", $"{camName} dilaporkan bermasalah"),
            100);
        SnapshotStatusText.Text = Loc.T("Camera marked ISSUE FOUND on Dashboard.", "Status kamera ditandai BERMASALAH di Dashboard.");
    }
}
