using System.IO;

namespace DriveSafeRelocator.Core;

/// <summary>
/// Maps source paths to target structure on a chosen drive — mirror the original path
/// (e.g. C:\Qt → D:\C\Qt). No extra prefix folder.
/// </summary>
public static class PathMapper
{
    /// <summary>
    /// Maps a source path (e.g. C:\Qt) to a mirror path on the given drive.
    /// Examples:
    ///   C:\Qt              + D:\   → D:\C\Qt
    ///   C:\Users\Budi\X    + E:\   → E:\C\Users\Budi\X
    ///   E:\Games\Steam     + D:\   → D:\E\Games\Steam
    /// </summary>
    public static string MapToTarget(string source, string targetDrive)
    {
        if (string.IsNullOrEmpty(source))
            return "";

        string drive = targetDrive.TrimEnd('\\', '/');
        if (!drive.EndsWith(':'))
            drive += ":";
        if (!drive.EndsWith("\\"))
            drive += "\\";

        string relative;
        if (source.Length >= 2 && source[1] == ':')
        {
            // Strip the drive letter + colon, keep leading backslash (e.g. "\Qt")
            relative = source[2..];
        }
        else if (source.StartsWith("\\") || source.StartsWith("/"))
        {
            relative = source.StartsWith("/") ? "\\" + source[1..] : source;
        }
        else
        {
            relative = "\\" + source;
        }

        return $"{drive}{relative.TrimStart('\\')}";
    }

    /// <summary>
    /// Formats bytes to human-readable string (KB, MB, GB, TB).
    /// </summary>
    public static string FormatSize(long bytes)
    {
        string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
        int order = 0;
        double size = bytes;

        while (size >= 1024 && order < suffixes.Length - 1)
        {
            order++;
            size /= 1024;
        }

        return $"{size:0.##} {suffixes[order]}";
    }
}
