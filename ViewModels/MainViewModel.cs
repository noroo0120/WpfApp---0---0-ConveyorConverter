using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp___0___0.Models;
using WpfApp___0___0.Services;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;


namespace WpfApp___0___0.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    // ── Services ──────────────────────────────────────────────
    private readonly CameraService _camera = new();
    private readonly OnnxInspectionService _onnx = new();
    private ArduinoMotorService _motor;
    private readonly MotorSettings _motorSettings = new();

    // ── Observable Properties ──────────────────────────────────

    [ObservableProperty] private BitmapSource? _cameraFrame;
    [ObservableProperty] private string _statusText = "준비";
    [ObservableProperty] private string _statusColor = "#89B4FA"; // Blue

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isCameraRunning;
    [ObservableProperty] private bool _isMotorConnected;
    [ObservableProperty] private bool _isModelLoaded;

    // 설정
    [ObservableProperty] private string _selectedCamera = "Camera 0";
    [ObservableProperty] private string _selectedPort = "";
    [ObservableProperty] private int _baudRate = 115200;
    [ObservableProperty] private string _onnxModelPath = "(모델 미선택 - 데모 모드)";
    [ObservableProperty] private int _rotations = 3;

    // 검사 결과
    [ObservableProperty] private string _lastResult = "—";
    [ObservableProperty] private string _lastResultColor = "#A6ADC8";
    [ObservableProperty] private float _confidence;
    [ObservableProperty] private int _totalPass;
    [ObservableProperty] private int _totalFail;

    // 통계
    public int TotalInspected => TotalPass + TotalFail;
    public double PassRate => TotalInspected == 0 ? 0 : (double)TotalPass / TotalInspected * 100;

    // 목록
    public ObservableCollection<string> CameraList { get; } = new ObservableCollection<string>();
    public ObservableCollection<string> PortList { get; } = new ObservableCollection<string>();
    public ObservableCollection<LogEntry> LogItems { get; } = new ObservableCollection<LogEntry>();
    public ObservableCollection<InspectionResult> History { get; } = new ObservableCollection<InspectionResult>();

    // ── 모터 방향 제어 표시 ──
    [ObservableProperty] private string _motorDirectionText = "—";
    [ObservableProperty] private bool _isAutoMode;

    public MainViewModel()
    {
        _motor = new ArduinoMotorService(_motorSettings);
        _motorSettings.Rotations = 3;
        RefreshCameraList();
        RefreshPortList();

        _camera.FrameReady += frame =>
            System.Windows.Application.Current?.Dispatcher.Invoke(() => CameraFrame = frame);

        AddLog("시스템 초기화 완료. ONNX 모델을 로드하거나 데모 모드로 실행합니다.", LogLevel.Info);
    }

    // ── Commands ───────────────────────────────────────────────

    [RelayCommand]
    private void RefreshCameraList()
    {
        CameraList.Clear();
        foreach (var c in CameraService.GetAvailableCameras())
            CameraList.Add(c);
        if (CameraList.Count > 0) SelectedCamera = CameraList[0];
    }

    [RelayCommand]
    private void RefreshPortList()
    {
        PortList.Clear();
        PortList.Add("(시뮬레이션)");
        foreach (var p in ArduinoMotorService.GetAvailablePorts())
            PortList.Add(p);
        SelectedPort = PortList[0];
    }

    [RelayCommand]
    private void ToggleCamera()
    {
        if (IsCameraRunning)
        {
            _camera.Stop();
            IsCameraRunning = false;
            CameraFrame = null;
            AddLog("카메라 중지", LogLevel.Info);
        }
        else
        {
            int idx = int.TryParse(SelectedCamera.Replace("Camera ", ""), out int i) ? i : 0;
            bool ok = _camera.Start(idx);
            IsCameraRunning = ok;
            AddLog(ok ? $"카메라 {idx} 시작" : "카메라 열기 실패", ok ? LogLevel.Info : LogLevel.Error);
        }
    }

    [RelayCommand]
    private void ConnectMotor()
    {
        if (IsMotorConnected)
        {
            _motor.Disconnect();
            IsMotorConnected = false;
            AddLog("모터 연결 해제", LogLevel.Info);
        }
        else
        {
            if (SelectedPort == "(시뮬레이션)")
            {
                IsMotorConnected = true;
                AddLog("시뮬레이션 모드로 연결됨", LogLevel.Warn);
                return;
            }
            bool ok = _motor.Connect(SelectedPort, BaudRate);
            IsMotorConnected = ok;
            AddLog(ok ? $"Arduino 연결 성공: {SelectedPort}" : $"연결 실패: {SelectedPort}", ok ? LogLevel.Info : LogLevel.Error);
        }
    }

    [RelayCommand]
    private void LoadOnnxModel()
    {
        var dlg = new OpenFileDialog
        {
            Title = "ONNX 모델 선택",
            Filter = "ONNX 모델 (*.onnx)|*.onnx"
        };
        if (dlg.ShowDialog() != true) return;

        bool ok = _onnx.LoadModel(dlg.FileName);
        IsModelLoaded = ok;
        OnnxModelPath = ok ? System.IO.Path.GetFileName(dlg.FileName) : "(로드 실패)";
        AddLog(ok ? $"모델 로드: {OnnxModelPath}" : "모델 로드 실패", ok ? LogLevel.Info : LogLevel.Error);
    }

    [RelayCommand]
    private async Task RunInspectionAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        SetStatus("검사 시작...", "#F9E2AF");

        var progress = new Progress<string>(msg => AddLog(msg, LogLevel.Info));

        try
        {
            // 1. 컨베이어 전진 3바퀴
            MotorDirectionText = "▶ 정방향";
            AddLog($"정방향 {Rotations}바퀴 회전 시작", LogLevel.Info);
            SetStatus($"모터 정방향 {Rotations}바퀴 회전 중...", "#F9E2AF");
            await _motor.MoveForwardAsync(Rotations, progress);

            // 2. 카메라 프레임 캡처 후 ONNX 검사
            SetStatus("이미지 분석 중...", "#89DCEB");
            AddLog("ONNX 추론 시작", LogLevel.Info);

            InspectionResult result;
            var frame = _camera.GrabFrame();
            if (frame != null)
            {
                result = await _onnx.InspectAsync(frame);
                frame.Dispose();
            }
            else
            {
                // 카메라 없음 → 데모 추론
                result = await _onnx.InspectAsync(new OpenCvSharp.Mat());
            }

            History.Insert(0, result);
            Confidence = result.Confidence;

            if (result.Status == InspectionStatus.Fail)
            {
                // 3-A. 불량 → 역방향
                TotalFail++;
                LastResult = $"❌ 불량  [{result.Label}  {result.Confidence:P1}]";
                LastResultColor = "#F38BA8";
                SetStatus("불량 감지 — 역방향 회전", "#F38BA8");
                AddLog($"불량 판정: {result.Label} ({result.Confidence:P1})", LogLevel.Error);

                MotorDirectionText = "◀ 역방향";
                await _motor.MoveReverseAsync(Rotations, progress);
                AddLog("불량품 반환 완료", LogLevel.Warn);
            }
            else
            {
                // 3-B. 정상 → 정방향 추가 이송
                TotalPass++;
                LastResult = $"✅ 정상  [{result.Label}  {result.Confidence:P1}]";
                LastResultColor = "#A6E3A1";
                SetStatus("정상 — 정방향 이송", "#A6E3A1");
                AddLog($"정상 판정: {result.Label} ({result.Confidence:P1})", LogLevel.Info);

                MotorDirectionText = "▶ 정방향";
                await _motor.MoveForwardAsync(Rotations, progress);
                AddLog("정상품 이송 완료", LogLevel.Info);
            }

            OnPropertyChanged(nameof(TotalInspected));
            OnPropertyChanged(nameof(PassRate));
            SetStatus("대기 중", "#89B4FA");
        }
        catch (Exception ex)
        {
            AddLog($"오류: {ex.Message}", LogLevel.Error);
            SetStatus("오류 발생", "#F38BA8");
        }
        finally
        {
            IsBusy = false;
            MotorDirectionText = "—";
        }
    }

    [RelayCommand]
    private async Task EmergencyStopAsync()
    {
        await _motor.StopAsync();
        IsBusy = false;
        SetStatus("비상정지", "#F38BA8");
        AddLog("⚠ 비상정지 실행", LogLevel.Error);
    }

    [RelayCommand]
    private async Task MotorForwardAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        MotorDirectionText = "▶ 정방향";
        var p = new Progress<string>(msg => AddLog(msg, LogLevel.Info));
        try { await _motor.MoveForwardAsync(Rotations, p); }
        finally { IsBusy = false; MotorDirectionText = "—"; }
    }

    [RelayCommand]
    private async Task MotorReverseAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        MotorDirectionText = "◀ 역방향";
        var p = new Progress<string>(msg => AddLog(msg, LogLevel.Info));
        try { await _motor.MoveReverseAsync(Rotations, p); }
        finally { IsBusy = false; MotorDirectionText = "—"; }
    }

    [RelayCommand]
    private void ClearLog() => LogItems.Clear();

    [RelayCommand]
    private void ClearStats()
    {
        TotalPass = 0;
        TotalFail = 0;
        History.Clear();
        OnPropertyChanged(nameof(TotalInspected));
        OnPropertyChanged(nameof(PassRate));
    }

    // ── Helpers ────────────────────────────────────────────────

    private void SetStatus(string text, string color)
    {
        StatusText = text;
        StatusColor = color;
    }

    private void AddLog(string message, LogLevel level)
    {
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            LogItems.Add(new LogEntry
            {
                Time = DateTime.Now.ToString("HH:mm:ss.fff"),
                Message = message,
                Level = level
            });
            // 최대 300줄 유지
            while (LogItems.Count > 300)
                LogItems.RemoveAt(0);
        });
    }

    public void Dispose()
    {
        _camera.Dispose();
        _motor.Dispose();
        _onnx.Dispose();
    }
}

public enum LogLevel { Info, Warn, Error }

public class LogEntry
{
    public string Time { get; set; } = "";
    public string Message { get; set; } = "";
    public LogLevel Level { get; set; }

    public string Color => Level switch
    {
        LogLevel.Warn => "#F9E2AF",
        LogLevel.Error => "#F38BA8",
        _ => "#A6ADC8"
    };

    public override string ToString() => $"[{Time}] {Message}";
}