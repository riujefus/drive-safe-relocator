using System.IO;

namespace DriveSafeRelocator.Core;

public static class CleanupEngine
{
    public static CleanupResult MoveToRecycleBin(string sourcePath)
    {
        var result = new CleanupResult();

        try
        {
            if (!Directory.Exists(sourcePath) && !File.Exists(sourcePath))
            {
                result.Message = $"Path does not exist: {sourcePath}";
                return result;
            }

            if (SafetyGuard.IsBlocked(sourcePath))
            {
                result.Message = "BLOCKED: Cannot cleanup system folders!";
                return result;
            }

            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                sourcePath,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin
            );

            result.Success = true;
            result.Message = $"Original folder moved to Recycle Bin: {sourcePath}";
        }
        catch (Exception ex)
        {
            result.Message = $"Cleanup error: {ex.Message}";
        }

        return result;
    }
}

public class CleanupResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
}