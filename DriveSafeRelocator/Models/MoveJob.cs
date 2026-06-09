using System.IO;

namespace DriveSafeRelocator;

/// <summary>
/// Represents a complete relocation job — from source to target with all metadata.
/// </summary>
public class MoveJob
{
    public string SourcePath { get; set; } = "";
    public string TargetPath { get; set; } = "";
    public string TargetDrive { get; set; } = "";
    public AnalysisResult? Analysis { get; set; }
    public bool CopyCompleted { get; set; }
    public bool VerifyPassed { get; set; }
    public bool JunctionCreated { get; set; }

    public bool IsValid =>
        !string.IsNullOrEmpty(SourcePath) &&
        !string.IsNullOrEmpty(TargetPath) &&
        Directory.Exists(SourcePath);
}