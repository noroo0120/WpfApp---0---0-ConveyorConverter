using System;

namespace WpfApp___0___0.Models;

public enum InspectionStatus
{
    Idle,
    Running,
    Pass,
    Fail
}

public class InspectionResult
{
    public InspectionStatus Status { get; set; }
    public string Label { get; set; } = string.Empty;
    public float Confidence { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;

    public string StatusText => Status switch
    {
        InspectionStatus.Pass => "✅ 정상",
        InspectionStatus.Fail => "❌ 불량",
        InspectionStatus.Running => "⏳ 검사 중",
        _ => "대기"
    };
}
