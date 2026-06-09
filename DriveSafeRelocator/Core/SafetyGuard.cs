using System.IO;

namespace DriveSafeRelocator.Core;

/// <summary>
/// Safety rules engine — blocks system folders, detects app types, assigns warning levels.
/// FIXED v3.1: Dynamic system root detection (no more hardcoded C:\).
/// </summary>
public static class SafetyGuard
{
    // Resolved once at startup using environment variables — works regardless of which drive Windows is on
    private static readonly HashSet<string> BlockedPaths = BuildBlockedPaths();

    private static readonly HashSet<string> ProtectedUserPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        @"AppData\Local\Microsoft",
        @"AppData\Roaming\Microsoft",
    };

    private static readonly Dictionary<string, string[]> WarningAppSignatures = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Unreal Engine"] = new[] { "UE_", "UnrealEngine", "Epic Games\\UE_", "Engine\\Binaries" },
        ["Android Studio"] = new[] { "AndroidStudio", ".gradle", "Android\\SDK" },
        ["Unity"] = new[] { "Unity", "UnityHub" },
        ["Houdini"] = new[] { "Houdini" },
        ["DaVinci Resolve"] = new[] { "DaVinci Resolve", "Blackmagic Design" },
        ["Adobe"] = new[] { "Adobe", "Adobe Creative Cloud" },
        ["Chrome/Brave Profile"] = new[] { "Chrome\\User Data", "Brave-Browser\\User Data" },
        ["Steam Library"] = new[] { "Steam\\steamapps\\common" },
    };

    private static HashSet<string> BuildBlockedPaths()
    {
        var systemRoot = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
        var systemDrive = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";

        return new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            systemRoot,
            Path.Combine(systemRoot, "System32"),
            Path.Combine(systemRoot, "WinSxS"),
            Path.Combine(systemRoot, "Installer"),
            $"{systemDrive}\\Program Files\\WindowsApps",
            $"{systemDrive}\\Boot",
            $"{systemDrive}\\EFI",
        };
    }

    public static bool IsBlocked(string path)
    {
        foreach (var blocked in BlockedPaths)
        {
            if (path.StartsWith(blocked, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        foreach (var protectedPath in ProtectedUserPaths)
        {
            if (path.Contains(protectedPath, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static string GetWarningLevel(string path)
    {
        if (IsBlocked(path))
            return "blocked";

        if (GetAppType(path) != "UNKNOWN")
            return "warning";

        return "safe";
    }

    public static string GetAppType(string path)
    {
        foreach (var kvp in WarningAppSignatures)
        {
            foreach (var sig in kvp.Value)
            {
                if (path.Contains(sig, StringComparison.OrdinalIgnoreCase))
                    return kvp.Key;
            }
        }

        if (Directory.Exists(path))
        {
            try
            {
                string dirName = Path.GetFileName(path);

                if (dirName.Contains("Qt", StringComparison.OrdinalIgnoreCase) &&
                    Directory.GetFiles(path, "*.exe", SearchOption.TopDirectoryOnly)
                        .Any(f => f.Contains("qt", StringComparison.OrdinalIgnoreCase)))
                    return "Qt SDK";

                if (Directory.GetFiles(path, "*.unity", SearchOption.AllDirectories).Any())
                    return "Unity Project";

                if (Directory.GetFiles(path, "*.uproject", SearchOption.TopDirectoryOnly).Any())
                    return "Unreal Engine Project";
            }
            catch { }
        }

        return "UNKNOWN";
    }

    /// <summary>
    /// Returns all non-C fixed drives available on this machine.
    /// </summary>
    public static List<DriveInfoModel> GetAvailableDrives()
    {
        var systemDrive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');
        var drives = new List<DriveInfoModel>();

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.IsReady
                && drive.DriveType == DriveType.Fixed
                && !drive.Name.StartsWith(systemDrive, StringComparison.OrdinalIgnoreCase))
            {
                drives.Add(new DriveInfoModel
                {
                    Drive = drive.Name,
                    Total = drive.TotalSize,
                    Free = drive.AvailableFreeSpace,
                    TotalStr = PathMapper.FormatSize(drive.TotalSize),
                    FreeStr = PathMapper.FormatSize(drive.AvailableFreeSpace),
                });
            }
        }

        return drives;
    }
}
