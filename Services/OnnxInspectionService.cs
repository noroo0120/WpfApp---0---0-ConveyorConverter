using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using WpfApp___0___0.Models;
using System.Linq;

namespace WpfApp___0___0.Services;

/// <summary>
/// ONNX 모델을 사용하여 이미지 분류 검사를 수행합니다.
/// 모델 미로드 시 더미 추론(데모 모드)으로 동작합니다.
///
/// 지원 모델 입력 형식: [1, 3, H, W] NCHW float32 (ImageNet 정규화)
/// 출력: [1, N] softmax 확률 벡터
/// 
/// 커스텀 모델의 경우 InputWidth/InputHeight/ClassNames를 맞게 설정하세요.
/// </summary>
public class OnnxInspectionService : IDisposable
{
    private InferenceSession? _session;
    private bool _isDemoMode = true;

    public bool IsModelLoaded => !_isDemoMode;
    public int InputWidth { get; set; } = 224;
    public int InputHeight { get; set; } = 224;

    /// <summary>클래스 이름 목록 (index 순서)</summary>
    public string[] ClassNames { get; set; } = new[] { "정상", "불량" };

    /// <summary>불량으로 판정되는 클래스 인덱스 목록</summary>
    public HashSet<int> DefectClassIndices { get; set; } = new HashSet<int> { 1 };

    private readonly Random _rnd = new();

    public bool LoadModel(string modelPath)
    {
        try
        {
            var options = new SessionOptions();
            options.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            _session = new InferenceSession(modelPath, options);
            _isDemoMode = false;
            return true;
        }
        catch
        {
            _session = null;
            _isDemoMode = true;
            return false;
        }
    }

    public void UnloadModel()
    {
        _session?.Dispose();
        _session = null;
        _isDemoMode = true;
    }

    /// <summary>
    /// Mat 이미지를 분류하여 InspectionResult 반환
    /// </summary>
    public async Task<InspectionResult> InspectAsync(Mat frame)
    {
        if (_isDemoMode)
            return await DemoInspectAsync();

        return await Task.Run(() => RunOnnx(frame));
    }

    private InspectionResult RunOnnx(Mat frame)
    {
        // 1. 전처리
        using var resized = new Mat();
        Cv2.Resize(frame, resized, new Size(InputWidth, InputHeight));

        using var floatMat = new Mat();
        resized.ConvertTo(floatMat, MatType.CV_32FC3, 1.0 / 255.0);

        // ImageNet 정규화
        var mean = new Scalar(0.485, 0.456, 0.406);
        var std = new Scalar(0.229, 0.224, 0.225);
        using var normalized = new Mat();
        Cv2.Subtract(floatMat, mean, normalized);
        Cv2.Divide(normalized, std, normalized);

        // NHWC → NCHW 변환
        int h = InputHeight, w = InputWidth;
        var tensor = new DenseTensor<float>(new[] { 1, 3, h, w });
        for (int row = 0; row < h; row++)
            for (int col = 0; col < w; col++)
            {
                var px = normalized.At<Vec3f>(row, col);
                tensor[0, 0, row, col] = px.Item2; // R
                tensor[0, 1, row, col] = px.Item1; // G
                tensor[0, 2, row, col] = px.Item0; // B
            }

        // 2. 추론
        string inputName = _session!.InputMetadata.Keys.First();
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(inputName, tensor)
        };

        using var results = _session.Run(inputs);
        var output = results.First().AsEnumerable<float>().ToArray();

        // Softmax
        float max = output.Max();
        float sum = output.Sum(v => MathF.Exp(v - max));
        float[] probs = output.Select(v => MathF.Exp(v - max) / sum).ToArray();

        int predIdx = Array.IndexOf(probs, probs.Max());
        bool isDefect = DefectClassIndices.Contains(predIdx);

        return new InspectionResult
        {
            Status = isDefect ? InspectionStatus.Fail : InspectionStatus.Pass,
            Label = predIdx < ClassNames.Length ? ClassNames[predIdx] : $"Class{predIdx}",
            Confidence = probs[predIdx],
            Timestamp = DateTime.Now
        };
    }

    private async Task<InspectionResult> DemoInspectAsync()
    {
        await Task.Delay(600); // 추론 시간 시뮬레이션
        bool isDefect = _rnd.NextDouble() < 0.3; // 30% 확률 불량
        return new InspectionResult
        {
            Status = isDefect ? InspectionStatus.Fail : InspectionStatus.Pass,
            Label = isDefect ? "불량 (데모)" : "정상 (데모)",
            Confidence = (float)(_rnd.NextDouble() * 0.2 + 0.78),
            Timestamp = DateTime.Now
        };
    }

    public void Dispose()
    {
        _session?.Dispose();
    }
}