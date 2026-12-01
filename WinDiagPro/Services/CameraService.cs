using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace WinDiagPro.Services;

public sealed class CameraDeviceInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Location { get; init; } = string.Empty;
    public override string ToString() => Name;
}

public sealed class CameraStreamInfo
{
    public uint Width { get; init; }
    public uint Height { get; init; }
    public double Fps { get; init; }
    public string Subtype { get; init; } = string.Empty;
    public string ResolutionText => $"{Width} × {Height} @ {Fps:0.#} FPS ({Subtype})";
}

public sealed class CameraService : IDisposable
{
    private MediaCapture? _mediaCapture;
    private MediaFrameReader? _frameReader;
    private SoftwareBitmap? _latestSnapshotBitmap;
    private readonly object _bitmapLock = new();
    private int _frameCount;
    private DateTime _fpsWindowStart = DateTime.UtcNow;

    public event Action<SoftwareBitmap>? FrameReady;
    public event Action<double>? FpsUpdated;

    public bool IsRunning { get; private set; }
    public CameraStreamInfo? CurrentStreamInfo { get; private set; }

    public async Task<List<CameraDeviceInfo>> GetCamerasAsync()
    {
        var result = new List<CameraDeviceInfo>();
        try
        {
            var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            foreach (var d in devices)
            {
                result.Add(new CameraDeviceInfo
                {
                    Id = d.Id,
                    Name = string.IsNullOrWhiteSpace(d.Name) ? "USB / Integrated Camera" : d.Name,
                    Location = d.EnclosureLocation?.Panel.ToString() ?? "External / Integrated"
                });
            }
        }
        catch { }
        return result;
    }

    public async Task<CameraStreamInfo> StartPreviewAsync(string deviceId)
    {
        await StopPreviewAsync();

        var settings = new MediaCaptureInitializationSettings
        {
            VideoDeviceId = deviceId,
            StreamingCaptureMode = StreamingCaptureMode.Video,
            MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            SharingMode = MediaCaptureSharingMode.SharedReadOnly
        };

        var capture = new MediaCapture();
        try
        {
            await capture.InitializeAsync(settings);
        }
        catch
        {
            // Fallback to exclusive mode if shared read-only is rejected by virtual/legacy drivers
            capture.Dispose();
            capture = new MediaCapture();
            settings.SharingMode = MediaCaptureSharingMode.ExclusiveControl;
            await capture.InitializeAsync(settings);
        }

        _mediaCapture = capture;

        var colorSource = _mediaCapture.FrameSources.Values
            .FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color)
            ?? _mediaCapture.FrameSources.Values.FirstOrDefault();

        if (colorSource is null)
        {
            throw new InvalidOperationException("Sumber frame video tidak ditemukan pada kamera ini.");
        }

        // Pick a balanced HD format (prefer ~720p/1080p at >=24fps)
        var bestFormat = colorSource.SupportedFormats
            .Where(f => f.VideoFormat is not null && f.VideoFormat.Width > 0)
            .OrderByDescending(f =>
            {
                double fps = f.FrameRate.Denominator > 0 ? (double)f.FrameRate.Numerator / f.FrameRate.Denominator : 0;
                bool isSweetSpot = f.VideoFormat.Width is >= 640 and <= 1920;
                return (isSweetSpot ? 10000 : 0) + Math.Min(fps, 30) * 100 + (f.VideoFormat.Width <= 1280 ? f.VideoFormat.Width : 1280);
            })
            .FirstOrDefault();

        if (bestFormat is not null)
        {
            try { await colorSource.SetFormatAsync(bestFormat); } catch { }
        }

        var activeFmt = colorSource.CurrentFormat;
        double activeFps = activeFmt?.FrameRate.Denominator > 0
            ? (double)activeFmt.FrameRate.Numerator / activeFmt.FrameRate.Denominator
            : 30.0;

        CurrentStreamInfo = new CameraStreamInfo
        {
            Width = activeFmt?.VideoFormat?.Width ?? 0,
            Height = activeFmt?.VideoFormat?.Height ?? 0,
            Fps = activeFps,
            Subtype = activeFmt?.Subtype ?? "BGRA8"
        };

        _frameReader = await _mediaCapture.CreateFrameReaderAsync(colorSource, MediaEncodingSubtypes.Bgra8);
        _frameReader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
        _frameReader.FrameArrived += OnFrameArrived;

        var status = await _frameReader.StartAsync();
        if (status != MediaFrameReaderStartStatus.Success)
        {
            await StopPreviewAsync();
            throw new InvalidOperationException($"Gagal memulai preview kamera (Status: {status}). Pastikan kamera tidak sedang dipakai aplikasi lain.");
        }

        _frameCount = 0;
        _fpsWindowStart = DateTime.UtcNow;
        IsRunning = true;
        return CurrentStreamInfo;
    }

    private void OnFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        using var frame = sender.TryAcquireLatestFrame();
        var vmf = frame?.VideoMediaFrame;
        var rawBitmap = vmf?.SoftwareBitmap;
        if (rawBitmap is null) return;

        try
        {
            SoftwareBitmap converted = (rawBitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8 &&
                                        rawBitmap.BitmapAlphaMode == BitmapAlphaMode.Premultiplied)
                ? SoftwareBitmap.Copy(rawBitmap)
                : SoftwareBitmap.Convert(rawBitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

            lock (_bitmapLock)
            {
                _latestSnapshotBitmap?.Dispose();
                _latestSnapshotBitmap = SoftwareBitmap.Copy(converted);
            }

            _frameCount++;
            var now = DateTime.UtcNow;
            var elapsed = (now - _fpsWindowStart).TotalSeconds;
            if (elapsed >= 1.0)
            {
                double measuredFps = _frameCount / elapsed;
                _frameCount = 0;
                _fpsWindowStart = now;
                FpsUpdated?.Invoke(measuredFps);
            }

            FrameReady?.Invoke(converted);
        }
        catch { }
    }

    public async Task<string?> CaptureSnapshotAsync()
    {
        SoftwareBitmap? copy = null;
        lock (_bitmapLock)
        {
            if (_latestSnapshotBitmap is not null)
            {
                copy = SoftwareBitmap.Copy(_latestSnapshotBitmap);
            }
        }

        if (copy is null) return null;

        try
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                "WinDiagPro");
            Directory.CreateDirectory(folder);

            string fileName = $"CameraTest_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            string fullPath = Path.Combine(folder, fileName);

            var storageFolder = await StorageFolder.GetFolderFromPathAsync(folder);
            var file = await storageFolder.CreateFileAsync(fileName, CreationCollisionOption.GenerateUniqueName);

            using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetSoftwareBitmap(copy);
            await encoder.FlushAsync();

            return file.Path;
        }
        finally
        {
            copy.Dispose();
        }
    }

    public async Task StopPreviewAsync()
    {
        IsRunning = false;
        if (_frameReader is not null)
        {
            _frameReader.FrameArrived -= OnFrameArrived;
            try { await _frameReader.StopAsync(); } catch { }
            _frameReader.Dispose();
            _frameReader = null;
        }

        if (_mediaCapture is not null)
        {
            try { _mediaCapture.Dispose(); } catch { }
            _mediaCapture = null;
        }

        lock (_bitmapLock)
        {
            _latestSnapshotBitmap?.Dispose();
            _latestSnapshotBitmap = null;
        }
    }

    public void Dispose()
    {
        _frameReader?.Dispose();
        _mediaCapture?.Dispose();
        lock (_bitmapLock)
        {
            _latestSnapshotBitmap?.Dispose();
            _latestSnapshotBitmap = null;
        }
    }
}
