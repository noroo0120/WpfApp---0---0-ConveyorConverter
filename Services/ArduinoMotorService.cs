
using System.IO.Ports;
using WpfApp___0___0.Models;

namespace WpfApp___0___0.Services;

/// <summary>
/// Arduino와 시리얼 통신을 통해 스텝모터를 제어합니다.
/// Arduino 펌웨어와 JSON 명령 프로토콜을 사용합니다.
/// 
/// Arduino 펌웨어 명령 포맷:
///   {"cmd":"move","dir":0,"steps":4800}   → 정방향 3바퀴
///   {"cmd":"move","dir":1,"steps":4800}   → 역방향 3바퀴
///   {"cmd":"stop"}                        → 즉시 정지
/// Arduino 응답 포맷:
///   {"status":"done"}  or  {"status":"error","msg":"..."}
/// </summary>
public class ArduinoMotorService : IDisposable
{
    private SerialPort? _port;
    private readonly WpfApp___0___0.Models.MotorSettings _settings;

    public bool IsConnected => _port?.IsOpen ?? false;

    public ArduinoMotorService(WpfApp___0___0.Models.MotorSettings settings)
    {
        _settings = settings;
    }

    public static string[] GetAvailablePorts() => SerialPort.GetPortNames();

    public bool Connect(string portName, int baudRate = 115200)
    {
        try
        {
            Disconnect();
            _port = new SerialPort(portName, baudRate)
            {
                ReadTimeout = 10000,
                WriteTimeout = 3000,
                NewLine = "\n"
            };
            _port.Open();
            Thread.Sleep(2000); // Arduino 리셋 대기
            return true;
        }
        catch
        {
            _port = null;
            return false;
        }
    }

    public void Disconnect()
    {
        if (_port?.IsOpen == true)
            _port.Close();
        _port?.Dispose();
        _port = null;
    }

    /// <summary>
    /// 정방향(앞으로) 회전
    /// </summary>
    public async Task MoveForwardAsync(int rotations = 3, IProgress<string>? progress = null)
        => await MoveAsync(direction: 0, rotations, progress);

    /// <summary>
    /// 역방향(뒤로) 회전
    /// </summary>
    public async Task MoveReverseAsync(int rotations = 3, IProgress<string>? progress = null)
        => await MoveAsync(direction: 1, rotations, progress);

    private async Task MoveAsync(int direction, int rotations, IProgress<string>? progress)
    {
        int totalSteps = _settings.StepsPerRev * rotations;
        string dirStr = direction == 0 ? "정방향" : "역방향";

        if (_port == null || !_port.IsOpen)
        {
            // 포트 없음 → 시뮬레이션 모드
            progress?.Report($"[시뮬] 모터 {dirStr} {rotations}바퀴 ({totalSteps} 스텝) 시작");
            int msPerRev = (_settings.StepDelayUs * 2 * _settings.StepsPerRev) / 1000;
            for (int r = 1; r <= rotations; r++)
            {
                await Task.Delay(msPerRev);
                progress?.Report($"[시뮬] {r}/{rotations}바퀴 완료");
            }
            progress?.Report($"[시뮬] 모터 {dirStr} 완료");
            return;
        }

        try
        {
            progress?.Report($"모터 {dirStr} {rotations}바퀴 시작...");
            string cmd = $"{{\"cmd\":\"move\",\"dir\":{direction},\"steps\":{totalSteps}}}";
            _port.WriteLine(cmd);

            // 완료 응답 대기 (타임아웃 30초)
            string response = await Task.Run(() => _port.ReadLine());
            progress?.Report($"모터 완료: {response}");
        }
        catch (Exception ex)
        {
            progress?.Report($"모터 오류: {ex.Message}");
            throw;
        }
    }

    public async Task StopAsync()
    {
        if (_port?.IsOpen == true)
        {
            _port.WriteLine("{\"cmd\":\"stop\"}");
            await Task.Delay(100);
        }
    }

    public void Dispose() => Disconnect();
}