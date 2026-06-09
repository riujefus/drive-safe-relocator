using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace DriveSafeRelocator.Core;

/// <summary>
/// Manages NTFS junction points (mklink /J) with full automation:
///  - Create(): If a real folder already exists at the source path, it is auto-renamed
///    to "{source}_dsr_backup_{ticks}" so the junction can be created in its place.
///  - Remove(): If a "_dsr_backup_*" sibling exists next to the junction, the original
///    folder is auto-restored and the backup is renamed back to the original name.
/// </summary>
public static class JunctionEngine
{
    // NTFS reparse tag for junction/mount point
    private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;
    private const int FSCTL_GET_REPARSE_POINT = 0x000900A8;
    private const int MAXIMUM_REPARSE_DATA_BUFFER_SIZE = 16384;

    public const string BackupSuffix = "_dsr_backup_";

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct REPARSE_DATA_BUFFER_HEADER
    {
        public uint ReparseTag;
        public ushort ReparseDataLength;
        public ushort Reserved;
    }

    /// <summary>
    /// Creates an NTFS junction (mklink /J) at <paramref name="source"/> pointing to <paramref name="target"/>.
    /// If a real folder already exists at <paramref name="source"/>, it is auto-renamed to
    /// "{source}_dsr_backup_{ticks}" so the junction can take its place. The backup path
    /// is returned in <see cref="JunctionResult.BackupPath"/>.
    /// </summary>
    public static JunctionResult Create(string source, string target)
    {
        var result = new JunctionResult();

        try
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(target))
            {
                result.Message = "Source and target are required.";
                return result;
            }

            if (!Directory.Exists(target))
            {
                result.Message = $"Target path does not exist: {target}";
                return result;
            }

            if (IsJunction(source))
            {
                result.Message = $"Junction already exists at: {source}";
                result.Success = true;
                return result;
            }

            // Safety check: If source does NOT exist but there's an orphaned _dsr_backup_ sibling
            // from a previous crash (e.g. app killed after Move but before mklink), restore it first.
            TryRestoreOrphanedBackup(source);

            // If a real folder/file exists at the source path, auto-rename it so the junction can take its place.
            if (Directory.Exists(source))
            {
                string backup = source + BackupSuffix + DateTime.UtcNow.Ticks;
                Directory.Move(source, backup);
                result.BackupPath = backup;
            }
            else if (File.Exists(source))
            {
                string backup = source + BackupSuffix + DateTime.UtcNow.Ticks;
                File.Move(source, backup);
                result.BackupPath = backup;
            }

            // Ensure parent directory exists
            string? sourceParent = Path.GetDirectoryName(source);
            if (!string.IsNullOrEmpty(sourceParent) && !Directory.Exists(sourceParent))
                Directory.CreateDirectory(sourceParent);

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/C mklink /J \"{source}\" \"{target}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var process = Process.Start(psi);
            if (process == null)
            {
                // Roll back the rename so the user is not left without their folder
                TryRestoreBackup(result.BackupPath, source);
                result.Message = "Failed to start mklink process";
                return result;
            }

            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode == 0 && IsJunction(source))
            {
                result.Success = true;
                result.Message = string.IsNullOrEmpty(result.BackupPath)
                    ? $"Junction created: {source} → {target}"
                    : $"Junction created: {source} → {target}\nOriginal folder backed up to: {result.BackupPath}";
            }
            else
            {
                // mklink failed — restore the backup so the user keeps their data
                TryRestoreBackup(result.BackupPath, source);
                result.BackupPath = null;
                result.Message = $"Failed to create junction: {(string.IsNullOrEmpty(stderr) ? stdout : stderr).Trim()}";
            }
        }
        catch (Exception ex)
        {
            TryRestoreBackup(result.BackupPath, source);
            result.BackupPath = null;
            result.Message = $"Error creating junction: {ex.Message}";
        }

        return result;
    }

    /// <summary>
    /// Removes a junction at <paramref name="junctionPath"/>.
    /// If a "_dsr_backup_*" sibling exists next to the junction, it is auto-restored
    /// to the original path (the junction's place). Restore path is returned in <see cref="JunctionResult.BackupPath"/>.
    /// </summary>
    public static JunctionResult Remove(string junctionPath)
    {
        var result = new JunctionResult();

        try
        {
            if (string.IsNullOrEmpty(junctionPath))
            {
                result.Message = "Path is required.";
                return result;
            }

            if (!Directory.Exists(junctionPath) && !File.Exists(junctionPath))
            {
                result.Message = $"Path does not exist: {junctionPath}";
                return result;
            }

            if (!IsJunction(junctionPath))
            {
                result.Message = $"Path is not a junction: {junctionPath}";
                return result;
            }

            // Look for a sibling backup created by Create() and remember it before removing the junction
            string? backupToRestore = null;
            try
            {
                string? parent = Path.GetDirectoryName(junctionPath);
                string name = Path.GetFileName(junctionPath);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    var siblings = Directory.GetDirectories(parent, name + BackupSuffix + "*");
                    if (siblings.Length > 0)
                    {
                        // Pick the most recent backup
                        Array.Sort(siblings, StringComparer.OrdinalIgnoreCase);
                        backupToRestore = siblings[^1];
                    }
                }
            }
            catch { /* best-effort discovery */ }

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/C rmdir \"{junctionPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var process = Process.Start(psi);
            if (process == null)
            {
                result.Message = "Failed to start rmdir process";
                return result;
            }

            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                result.Message = $"Failed to remove junction: {(string.IsNullOrEmpty(stderr) ? stdout : stderr).Trim()}";
                return result;
            }

            // Junction removed successfully — auto-restore the backup if present
            if (!string.IsNullOrEmpty(backupToRestore) && Directory.Exists(backupToRestore))
            {
                try
                {
                    Directory.Move(backupToRestore, junctionPath);
                    result.BackupPath = backupToRestore;
                    result.Success = true;
                    result.Message = $"Junction removed and original folder restored: {junctionPath}";
                }
                catch (Exception ex)
                {
                    result.Success = true;
                    result.Message = $"Junction removed. Failed to restore backup '{backupToRestore}': {ex.Message}";
                }
            }
            else
            {
                result.Success = true;
                result.Message = $"Junction removed: {junctionPath}";
            }
        }
        catch (Exception ex)
        {
            result.Message = $"Error removing junction: {ex.Message}";
        }

        return result;
    }

    /// <summary>
    /// Returns true only if path is an NTFS junction point (reparse tag 0xA0000003).
    /// </summary>
    public static bool IsJunction(string path)
    {
        try
        {
            var di = new DirectoryInfo(path);
            if (!di.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return false;

            // Distinguish junctions from symlinks/OneDrive via the reparse tag
            return GetReparseTag(path) == IO_REPARSE_TAG_MOUNT_POINT;
        }
        catch
        {
            // Fallback: attribute-only check (less precise but always works)
            try
            {
                return new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint);
            }
            catch
            {
                return false;
            }
        }
    }

    private static void TryRestoreBackup(string? backupPath, string originalPath)
    {
        if (string.IsNullOrEmpty(backupPath) || string.IsNullOrEmpty(originalPath))
            return;
        try
        {
            if (Directory.Exists(backupPath) && !Directory.Exists(originalPath))
                Directory.Move(backupPath, originalPath);
            else if (File.Exists(backupPath) && !File.Exists(originalPath))
                File.Move(backupPath, originalPath);
        }
        catch { /* best-effort rollback */ }
    }

    /// <summary>
    /// If source path doesn't exist, but a _dsr_backup_* sibling is found nearby,
    /// it means the app crashed after Move() but before mklink in a previous run.
    /// Restore the backup back to original path so the user doesn't lose data.
    /// </summary>
    private static void TryRestoreOrphanedBackup(string source)
    {
        try
        {
            if (Directory.Exists(source) || File.Exists(source))
                return; // source already exists, nothing orphaned

            string? parent = Path.GetDirectoryName(source);
            string name = Path.GetFileName(source);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
                return;

            var siblings = Directory.GetDirectories(parent, name + BackupSuffix + "*");
            if (siblings.Length == 0)
                return;

            // Pick the most recent backup
            Array.Sort(siblings, StringComparer.OrdinalIgnoreCase);
            string newestBackup = siblings[^1];

            Directory.Move(newestBackup, source);
        }
        catch { /* best-effort */ }
    }

    private static uint GetReparseTag(string path)
    {
        IntPtr handle = CreateFile(
            path,
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
            IntPtr.Zero);

        if (handle == INVALID_HANDLE_VALUE)
            return 0;

        try
        {
            IntPtr buffer = Marshal.AllocHGlobal(MAXIMUM_REPARSE_DATA_BUFFER_SIZE);
            try
            {
                if (DeviceIoControl(handle, FSCTL_GET_REPARSE_POINT,
                    IntPtr.Zero, 0,
                    buffer, MAXIMUM_REPARSE_DATA_BUFFER_SIZE,
                    out _, IntPtr.Zero))
                {
                    var header = Marshal.PtrToStructure<REPARSE_DATA_BUFFER_HEADER>(buffer);
                    return header.ReparseTag;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            CloseHandle(handle);
        }

        return 0;
    }
}

public class JunctionResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    /// <summary>
    /// For Create: the path where the original folder was moved aside (so the junction could take its place).
    /// For Remove: the path of the backup that was restored back to the original location.
    /// </summary>
    public string? BackupPath { get; set; }
}
