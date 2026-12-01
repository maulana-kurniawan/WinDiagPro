using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.Graphics.Imaging;

namespace WinDiagPro.Pages;

public sealed partial class CameraPage : Page
{
    private readonly CameraService _cameraService = new();
    private readonly SoftwareBitmapSource _imageSource = new();
    private List<CameraDeviceInfo> _cameras = new();
    private int _isRenderingFrame;

    public CameraPage()
    {
        InitializeComponent();
        CameraPreviewImage.Source = _imageSource;
        MirrorTransform.ScaleX = -1;
        _cameraService.FrameReady += OnFrameReady;
        _cameraService.FpsUpdated += OnFpsUpdated;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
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
        CamCountInfo.Text = $"{_cameras.Count} kamera terdeteksi";

        if (_cameras.Count > 0)
        {
            CameraComboBox.SelectedIndex = 0;
            CamNameInfo.Text = _cameras[0].Name;
            CameraInfoBar.IsOpen = false;
        }
        else
        {
            CamNameInfo.Text = "Tidak ada kamera ditemukan";
            CameraInfoBar.Title = "Kamera Tidak Terdeteksi";
            CameraInfoBar.Message = "Pastikan webcam terpasang dan izin Kamera aktif di Windows Privacy Settings.";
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
            ToggleCameraText.Text = "Hentikan Preview";
            ToggleCameraIcon.Glyph = "\uE71A";
            SnapshotButton.IsEnabled = true;

            DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Camera, TestStatus.Testing, "Preview Aktif", $"{cam.Name} • {streamInfo.Width}×{streamInfo.Height}", 50);
        }
        catch (Exception ex)
        {
            CameraInfoBar.Title = "Gagal Membuka Kamera";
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
        ToggleCameraText.Text = "Mulai Preview Kamera";
        ToggleCameraIcon.Glyph = "\uE768";
        CamStreamInfo.Text = "Tidak aktif";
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
                SnapshotStatusText.Text = $"Foto tersimpan: {saved}";
            }
        }
        catch (Exception ex)
        {
            SnapshotStatusText.Text = $"Gagal menyimpan foto: {ex.Message}";
        }
        finally
        {
            SnapshotButton.IsEnabled = _cameraService.IsRunning;
        }
    }

    private void MarkPass_Click(object sender, RoutedEventArgs e)
    {
        string camName = (CameraComboBox.SelectedItem as CameraDeviceInfo)?.Name ?? "Kamera";
        DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Camera, TestStatus.Passed, "Kamera Normal", $"{camName} terverifikasi jernih & berfungsi", 100);
        SnapshotStatusText.Text = "Status kamera ditandai NORMAL di Dashboard.";
    }

    private void MarkFail_Click(object sender, RoutedEventArgs e)
    {
        string camName = (CameraComboBox.SelectedItem as CameraDeviceInfo)?.Name ?? "Kamera";
        DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Camera, TestStatus.Failed, "Bermasalah", $"{camName} dilaporkan bermasalah", 100);
        SnapshotStatusText.Text = "Status kamera ditandai BERMASALAH di Dashboard.";
    }
}
