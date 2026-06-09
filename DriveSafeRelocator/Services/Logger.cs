using System.IO;

namespace DriveSafeRelocator.Services;

/// <summary>
/// Simple file logger for debug and troubleshooting.
/// </summary>
public class Logger
{
    private readonly string _logPath;

    public Logger(string logDir)
    {
        Directory.CreateDirectory(logDir);
        _logPath = Path.Combine(logDir, $"dsr_{DateTime.Now:yyyyMMdd}.log");
    }

    public void Log(string message)
    {
        try
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            File.AppendAllText(_logPath, line + Environment.NewLine);
        }
        catch
        {
            // Silently fail — logging should never crash the app
        }
    }

    public void Log(string context, string message) => Log($"[{context}] {message}");
}