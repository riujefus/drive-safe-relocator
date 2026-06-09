using System.Diagnostics;
using System.IO;

namespace DriveSafeRelocator.Core;

/// <summary>
/// Copy engine using Windows robocopy for safe, reliable copying with realtime progress.
/// </summary>
public class CopyEngine
{
    private Process? _process;
    private volatile bool _cancelled;

    public bool Copy(string source, string target, Action<int, string>? progressCallback)
    {
        _cancelled = false;

        Directory.CreateDirectory(target);

        try
        {
            string cmd = $"robocopy \"{source}\" \"{target}\" /E /COPY:DAT /R:2 /W:2 /MT:16 /NFL /NDL /NP";

            _process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/C {cmd}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                }
            };

            _process.Start();

            string? line;
            while ((line = _process.StandardOutput.ReadLine()) != null)
            {
                if (_cancelled)
                {
                    _process.Kill(entireProcessTree: true);
                    return false;
                }

                progressCallback?.Invoke(0, line);
            }

            _process.WaitForExit();
            return _process.ExitCode < 8;
        }
        catch (Exception ex)
        {
            progressCallback?.Invoke(0, $"Error: {ex.Message}");
            return false;
        }
        finally
        {
            _process?.Dispose();
            _process = null;
        }
    }

    public void Cancel()
    {
        _cancelled = true;
        try
        {
            _process?.Kill(entireProcessTree: true);
        }
        catch
        {
        }
    }
}