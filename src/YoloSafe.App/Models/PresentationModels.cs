using System.Windows.Media;
using YoloSafe.Core.Models;

namespace YoloSafe.App.Models;

public static class AlarmDisplayTime
{
    public static DateTimeOffset ToLocal(DateTimeOffset value, TimeZoneInfo? timeZone = null) =>
        TimeZoneInfo.ConvertTime(value, timeZone ?? TimeZoneInfo.Local);
}

public sealed record ZonePoint(double X, double Y);

public sealed record FixedModelStatus(
    string Purpose,
    bool IsValid,
    string Path,
    string? Version,
    string? Sha256,
    string Detail)
{
    public bool IsReadOnly => true;
    public string StatusText => IsValid ? "已校验" : "不可用";
}

public sealed record AlarmCard(
    Guid EventId,
    string ViolationType,
    DateTimeOffset StoredTriggeredAt,
    float Confidence,
    string? SnapshotPath,
    string EvidenceStatus)
{
    public DateTimeOffset TriggeredAt => AlarmDisplayTime.ToLocal(StoredTriggeredAt);

    public string ViolationText => ViolationType.Equals("Phone", StringComparison.OrdinalIgnoreCase)
        ? "疑似使用手机"
        : "疑似未戴安全帽";
}

public sealed record OverlayItem(string Label, string TrackText, double Left, double Top, double Width, double Height, string State)
{
    public string DisplayText => string.Join(" ", new[] { Label, TrackText, State }.Where(value => !string.IsNullOrWhiteSpace(value)));
}

public sealed record AlarmHistoryRow(AlarmEvent Event, string dataRoot)
{
    public Guid EventId => Event.EventId;
    public string VideoSourceId => Event.VideoSourceId;
    public string ViolationType => Event.ViolationType;
    public DateTimeOffset TriggeredAt => AlarmDisplayTime.ToLocal(Event.TriggeredAt);
    public float Confidence => Event.MaximumConfidence;
    public AlarmDisposition Disposition => Event.Disposition;
    public string DispositionText => Disposition switch
    {
        AlarmDisposition.Confirmed => "已确认",
        AlarmDisposition.FalsePositive => "误报",
        _ => "未处理"
    };
    public string EvidenceText => Event.EvidenceSaved ? "截图已保存" : "证据保存失败";
    public string? SnapshotFullPath => Event.SnapshotRelativePath is null
        ? null
        : Path.GetFullPath(Path.Combine(dataRoot, Event.SnapshotRelativePath.Replace('/', Path.DirectorySeparatorChar)));
}
