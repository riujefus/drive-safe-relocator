using DriveSafeRelocator.Core;

namespace DriveSafeRelocator;

/// <summary>
/// Result of a folder analysis operation (size, file count, app type).
/// </summary>
public class AnalysisResult
{
    public long TotalSize { get; set; }
    public long FileCount { get; set; }
    public long DirectoryCount { get; set; }
    public string AppType { get; set; } = "UNKNOWN";
    public string WarningLevel { get; set; } = "unknown";
    public string FormattedSize => PathMapper.FormatSize(TotalSize);
}