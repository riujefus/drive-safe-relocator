namespace DriveSafeRelocator;

/// <summary>
/// Represents a drive's information for display in the UI.
/// </summary>
public class DriveInfoModel
{
    public string Drive { get; set; } = "";
    public long Total { get; set; }
    public long Free { get; set; }
    public string TotalStr { get; set; } = "";
    public string FreeStr { get; set; } = "";

    /// <summary>
    /// Display string for ComboBox: "E:\  (100 GB free / 500 GB)"
    /// </summary>
    public string DisplayText => $"{Drive}  ({FreeStr} free / {TotalStr})";
}