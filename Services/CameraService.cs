using OpenCvSharp;
using System.Windows.Media.Imaging;
using OpenCvSharp.WpfExtensions;

namespace WpfApp___0___0.Services;

public class CameraService : IDisposable
{
    private VideoCapture? _capture;
    private CancellationTokenSource? _cts;
    private bool _isRunning;

    public event Action<BitmapSource>? FrameReady;
    public event Action<Mat>? RawFrameReady;   // ONNX 추론용

    public bool IsRunning => _isRunning;

    public static List<string> GetAvailableCameras()
    {
        var result = new List<string>();
        for (int i = 0; i < 10; i++)
        {
            using var cap = new VideoCapture(i);
            if (cap.IsOpened())
                result.Add($"Camera {i}");
            else
                break;
        }
        if (result.Count == 0)
            result.Add("Camera 0 (기본)");
        return result;
    }

    public bool Start(int cameraIndex)
    {
        Stop();
        _capture = new VideoCapture(cameraIndex);
        if (!_capture.IsOpened())
        {
            _capture.Dispose();
            _capture = null;
            return false;
        }
        _capture.Set(VideoCaptureProperties.FrameWidth, 1280);
        _capture.Set(VideoCaptureProperties.FrameHeight, 720);
        _capture.Set(VideoCaptureProperties.Fps, 30);

        _cts = new CancellationTokenSource();
        _isRunning = true;
        Task.Run(() => CaptureLoop(_cts.Token));
        return true;
    }

    public void Stop()
    {
        _cts?.Cancel();
        _isRunning = false;
        Thread.Sleep(100);
        _capture?.Release();
        _capture?.Dispose();
        _capture = null;
    }

    /// <summary>
    /// 현재 프레임 스냅샷을 Mat으로 반환 (추론 시 사용)
    /// </summary>
    public Mat? GrabFrame()
    {
        if (_capture == null || !_capture.IsOpened()) return null;
        var mat = new Mat();
        _capture.Read(mat);
        return mat.Empty() ? null : mat;
    }

    private async Task CaptureLoop(CancellationToken ct)
    {
        using var mat = new Mat();
        while (!ct.IsCancellationRequested)
        {
            if (_capture == null || !_capture.Read(mat) || mat.Empty())
            {
                await Task.Delay(30, ct).ConfigureAwait(false);
                continue;
            }

            // WPF 스레드에서 BitmapSource 변환
            Mat clone = mat.Clone();
            RawFrameReady?.Invoke(clone);

            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                try
                {
                    var bmp = clone.ToBitmapSource();
                    bmp.Freeze();
                    FrameReady?.Invoke(bmp);
                }
                finally
                {
                    clone.Dispose();
                }
            });

            await Task.Delay(33, ct).ConfigureAwait(false); // ~30fps
        }
    }

    public void Dispose()
    {
        Stop();
    }
}