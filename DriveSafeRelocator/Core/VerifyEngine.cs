using System.IO;

namespace DriveSafeRelocator.Core;

/// <summary>
/// Verifies integrity between source and target — compares file count, total size, and folder structure.
/// FIXED v3.1: Per-file try/catch to prevent UnauthorizedAccessException from crashing entire verify.
/// </summary>
public static class VerifyEngine
{
    /// <summary>
    /// Compares source and target directories. Returns detailed comparison result.
    /// </summary>
    public static VerifyResult Compare(string source, string target, IProgress<int>? progress = null)
    {
        var result = new VerifyResult();

        try
        {
            // Use EnumerateFiles with per-file try/catch for resilience
            long sourceTotalSize = 0;
            long sourceFileCount = 0;
            long sourceDirCount = 0;
            var sourceRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            {
                sourceDirCount++;
            }

            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                sourceFileCount++;
                try
                {
                    sourceTotalSize += new FileInfo(file).Length;
                }
                catch { /* Skip inaccessible files */ }

                sourceRelativePaths.Add(Path.GetRelativePath(source, file));
            }

            result.SourceFiles = sourceFileCount;
            result.SourceDirs = sourceDirCount;
            result.SourceSize = sourceTotalSize;

            // Target
            long targetTotalSize = 0;
            long targetFileCount = 0;
            long targetDirCount = 0;
            var targetRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string dir in Directory.EnumerateDirectories(target, "*", SearchOption.AllDirectories))
            {
                targetDirCount++;
            }

            foreach (string file in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories))
            {
                targetFileCount++;
                try
                {
                    targetTotalSize += new FileInfo(file).Length;
                }
                catch { }

                targetRelativePaths.Add(Path.GetRelativePath(target, file));
            }

            result.TargetFiles = targetFileCount;
            result.TargetDirs = targetDirCount;
            result.TargetSize = targetTotalSize;

            // Compare
            result.Match = result.SourceFiles == result.TargetFiles
                        && result.SourceDirs == result.TargetDirs
                        && Math.Abs(result.SourceSize - result.TargetSize) < 1024;

            if (!result.Match)
            {
                result.MissingFiles = sourceRelativePaths.Except(targetRelativePaths).ToList();
                result.ExtraFiles = targetRelativePaths.Except(sourceRelativePaths).ToList();
            }

            progress?.Report(100);
        }
        catch (Exception ex)
        {
            result.Error = ex.Message;
        }

        return result;
    }
}

public class VerifyResult
{
    public bool Match { get; set; }
    public long SourceFiles { get; set; }
    public long TargetFiles { get; set; }
    public long SourceDirs { get; set; }
    public long TargetDirs { get; set; }
    public long SourceSize { get; set; }
    public long TargetSize { get; set; }
    public List<string> MissingFiles { get; set; } = new();
    public List<string> ExtraFiles { get; set; } = new();
    public string? Error { get; set; }
}