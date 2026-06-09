using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using DriveSafeRelocator.Core;
using DriveSafeRelocator.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DriveSafeRelocator.ViewModels;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty] private string _titleText = "";
    [ObservableProperty] private string _sourcePath = "";
    [ObservableProperty] private string _targetPath = "";
    [ObservableProperty] private string _statusText = "Select a folder to begin";
    [ObservableProperty] private string _statusColor = "Green";
    [ObservableProperty] private int _progressValue;
    [ObservableProperty] private string _progressText = "0%";
    [ObservableProperty] private string _speedText = "";
    [ObservableProperty] private string _folderSize = "-";
    [ObservableProperty] private string _fileCount = "-";
    [ObservableProperty] private string _appType = "";
    [ObservableProperty] private string _warningLabel = "";
    [ObservableProperty] private string _warningColor = "";
    [ObservableProperty] private string _spaceStatus = "";
    [ObservableProperty] private string _spaceColor = "Gray";
    [ObservableProperty] private string _verifyResult = "";
    [ObservableProperty] private string _driveInfo = "";
    [ObservableProperty] private bool _isAnalyzing;
    [ObservableProperty] private bool _isCopying;
    [ObservableProperty] private bool _isVerifying;
    [ObservableProperty] private bool _isAdmin;
    [ObservableProperty] private bool _canCancel;
    [ObservableProperty] private bool _canCreateJunction = true;
    [ObservableProperty] private string _adminTooltip = "";
    [ObservableProperty] private DriveInfoModel? _selectedDriveItem;

    public ObservableCollection<DriveInfoModel> Drives { get; } = new();

    private readonly CopyEngine _copyEngine = new();
    private readonly Logger _logger;
    private CancellationTokenSource? _cts;
    private AnalysisResult? _lastAnalysis;
    private string? _lastAnalyzedPath;
    private DateTime _copyStartTime;
    private int _copyFileCount;
    private DateTime _lastProgressUpdate;
    private DriveInfoModel? _currentDrive;
    private bool _suppressAutoDetect;

    public MainViewModel()
    {
        _logger = new Logger(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs"));
        DetectAdmin();
        LoadDrives();
        UpdateTitleAndAdminStatus();
        _logger.Log("App", "Application started");
    }

    private void DetectAdmin()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            IsAdmin = principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { IsAdmin = false; }
    }

    private void UpdateTitleAndAdminStatus()
    {
        TitleText = IsAdmin ? "Drive Safe Relocator [Admin]" : "Drive Safe Relocator [No Admin - Junction disabled]";
        CanCreateJunction = IsAdmin;
        AdminTooltip = IsAdmin ? "Junction creation available" : "Restart as Administrator to enable Junction creation";
    }

    private void LoadDrives()
    {
        Drives.Clear();
        foreach (var d in SafetyGuard.GetAvailableDrives()) Drives.Add(d);
        if (Drives.Count > 0) SelectedDriveItem = Drives[0];
    }

    partial void OnSelectedDriveItemChanged(DriveInfoModel? value)
    {
        if (value != null)
        {
            _currentDrive = value;
            DriveInfo = $"Total: {value.TotalStr}  |  Free: {value.FreeStr}";
            UpdateTargetPreview();
            _ = CheckSpaceAsync();
        }
    }

    partial void OnSourcePathChanged(string value)
    {
        UpdateTargetPreview();
        if (!_suppressAutoDetect && !string.IsNullOrEmpty(value) && Directory.Exists(value)) AutoDetect();
    }

    [RelayCommand] private void Browse()
    {
        var dialog = new Microsoft.WindowsAPICodePack.Dialogs.CommonOpenFileDialog { Title = "Select Source Folder", IsFolderPicker = true };
        if (dialog.ShowDialog() == Microsoft.WindowsAPICodePack.Dialogs.CommonFileDialogResult.Ok)
        {
            SourcePath = dialog.FileName;
            _logger.Log("Browse", $"Selected folder: {dialog.FileName}");
        }
    }

    [RelayCommand] private async Task Analyze()
    {
        if (string.IsNullOrEmpty(SourcePath)) { StatusText = "Please select a source folder first"; StatusColor = "Yellow"; return; }
        if (!Directory.Exists(SourcePath)) { StatusText = "Source folder does not exist"; StatusColor = "Red"; return; }

        string level = SafetyGuard.GetWarningLevel(SourcePath);
        if (level == "blocked")
        {
            MessageBox.Show("This is a Windows system folder.\n\nDrive Safe Relocator will NEVER move or modify:\n  C:\\Windows\n  C:\\Windows\\System32\n  C:\\Windows\\WinSxS\n  C:\\Windows\\Installer\n  C:\\Program Files\\WindowsApps\n  C:\\Boot\n  C:\\EFI", "BLOCKED", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        if (level == "warning")
        {
            string app = SafetyGuard.GetAppType(SourcePath);
            if (MessageBox.Show($"Detected: {app}\n\nFolder: {SourcePath}\n\nThis application type may require additional configuration after relocation.\n\nDo you want to proceed?", "Warning - Confirmation Required", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            if (MessageBox.Show("Are you ABSOLUTELY sure?\n\nMake sure you understand the implications.", "Second Confirmation", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        }
        await AnalyzeBackgroundAsync();
    }

    [RelayCommand] private async Task Copy()
    {
        if (string.IsNullOrEmpty(SourcePath) || string.IsNullOrEmpty(TargetPath)) { StatusText = "Please select source and target first"; StatusColor = "Yellow"; return; }
        if (!Directory.Exists(SourcePath)) { StatusText = "Source folder does not exist"; StatusColor = "Red"; return; }
        if (SafetyGuard.GetWarningLevel(SourcePath) == "blocked") { MessageBox.Show("Cannot copy system folders!", "BLOCKED", MessageBoxButton.OK, MessageBoxImage.Error); return; }

        if (_lastAnalysis != null && _lastAnalyzedPath == SourcePath)
        {
            long srcSize = _lastAnalysis.TotalSize;
            if (_currentDrive != null && _currentDrive.Free < srcSize * 1.05)
            {
                if (MessageBox.Show($"Target drive may not have enough space!\n\nSource size: {_lastAnalysis.FormattedSize}\nFree space: {_currentDrive.FreeStr}\n\nContinue anyway?", "Low Space Warning", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            }
        }

        if (MessageBox.Show($"Copy folder:\n{SourcePath}\n\nTo:\n{TargetPath}\n\nThis will COPY (not move) the folder.\nYour original files will remain intact.", "Confirm Copy", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await CopyBackgroundAsync();
    }

    [RelayCommand] private async Task Verify()
    {
        if (string.IsNullOrEmpty(SourcePath) || string.IsNullOrEmpty(TargetPath)) { StatusText = "Please select source and target first"; StatusColor = "Yellow"; return; }
        if (!Directory.Exists(SourcePath)) { StatusText = $"Source does not exist: {SourcePath}"; StatusColor = "Red"; return; }
        if (!Directory.Exists(TargetPath)) { StatusText = $"Target does not exist: {TargetPath}\nPlease COPY first."; StatusColor = "Red"; return; }
        await VerifyBackgroundAsync();
    }

    [RelayCommand] private void CreateJunction()
    {
        _logger.Log("Junction", $"CreateJunction invoked. Source='{SourcePath}' Target='{TargetPath}' Admin={IsAdmin}");
        if (!IsAdmin) { MessageBox.Show("Junction creation requires Administrator privileges.\n\nPlease restart the application as Administrator.", "Admin Required", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (string.IsNullOrEmpty(SourcePath) || string.IsNullOrEmpty(TargetPath)) { StatusText = "Please select source and target first"; StatusColor = "Yellow"; return; }
        if (!Directory.Exists(TargetPath)) { MessageBox.Show($"Target folder does not exist!\n\n{TargetPath}\n\nPlease COPY first, then create junction.", "Error", MessageBoxButton.OK, MessageBoxImage.Error); return; }
        if (JunctionEngine.IsJunction(SourcePath)) { MessageBox.Show($"A junction already exists at:\n{SourcePath}", "Info", MessageBoxButton.OK, MessageBoxImage.Information); return; }

        bool sourceExisted = Directory.Exists(SourcePath) || File.Exists(SourcePath);
        if (MessageBox.Show(
            $"Create junction (1-click):\n\nSource (link): {SourcePath}\nTarget (real): {TargetPath}\n\n" +
            (sourceExisted ? $"The existing folder at:\n{SourcePath}\nwill be auto-renamed to a '_dsr_backup_*' sibling so the junction can take its place,\nthen moved to the Recycle Bin to free up space.\n\n" : "") +
            "Make sure you have VERIFIED the copy first!",
            "Confirm Junction", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            _logger.Log("Junction", "User cancelled at confirm dialog.");
            return;
        }

        string capturedSource = SourcePath;
        string capturedTarget = TargetPath;
        StatusText = "Creating junction..."; StatusColor = "Cyan";
        _logger.Log("Junction", $"Calling JunctionEngine.Create: '{capturedSource}' -> '{capturedTarget}'");

        var result = JunctionEngine.Create(capturedSource, capturedTarget);

        if (result.Success)
        {
            _logger.Log("Junction", $"Create success. BackupPath='{result.BackupPath}'");
            StatusText = "Junction created successfully!"; StatusColor = "Green";

            if (!string.IsNullOrEmpty(result.BackupPath) && Directory.Exists(result.BackupPath))
            {
                StatusText = "Junction created. Cleaning up original..."; StatusColor = "Cyan";
                var cleanResult = CleanupEngine.MoveToRecycleBin(result.BackupPath);
                if (cleanResult.Success)
                {
                    _logger.Log("Cleanup", $"Original moved to Recycle Bin: {result.BackupPath}");
                    StatusText = "Junction created + original cleaned up - space freed!"; StatusColor = "Green";
                }
                else
                {
                    _logger.Log("Cleanup", $"Recycle Bin move failed: {cleanResult.Message}");
                    StatusText = "Junction created. Cleanup of original failed - delete manually."; StatusColor = "Orange";
                }
                MessageBox.Show(result.Message + "\n\n" + cleanResult.Message, "Junction Created", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(result.Message, "Junction Created", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        else
        {
            _logger.Log("Junction", $"Create failed: {result.Message}");
            StatusText = "Junction failed!"; StatusColor = "Red";
            MessageBox.Show(result.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand] private void RemoveJunction()
    {
        _logger.Log("Junction", $"RemoveJunction invoked. Source='{SourcePath}'");
        if (string.IsNullOrEmpty(SourcePath)) { StatusText = "Please enter the junction path (source folder)"; StatusColor = "Yellow"; return; }
        if (!Directory.Exists(SourcePath)) { StatusText = "Path does not exist"; StatusColor = "Red"; return; }
        if (!JunctionEngine.IsJunction(SourcePath)) { StatusText = "This path is not a junction"; StatusColor = "Cyan"; return; }

        if (MessageBox.Show(
            $"Remove junction at:\n{SourcePath}\n\nThis will remove the junction and auto-restore the original folder from its '_dsr_backup_*' sibling if present.\nThe actual data at the target will NOT be deleted.\n\nProceed?",
            "Confirm Junction Removal", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            _logger.Log("Junction", "User cancelled remove at confirm dialog.");
            return;
        }

        StatusText = "Removing junction..."; StatusColor = "Yellow";
        _logger.Log("Junction", $"Calling JunctionEngine.Remove: '{SourcePath}'");
        var result = JunctionEngine.Remove(SourcePath);

        if (result.Success)
        {
            _logger.Log("Junction", $"Remove success. RestoredFrom='{result.BackupPath}'");
            StatusText = "Junction removed"; StatusColor = "Green";
            MessageBox.Show(result.Message, "Done", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            _logger.Log("Junction", $"Remove failed: {result.Message}");
            StatusText = "Failed to remove junction"; StatusColor = "Red";
            MessageBox.Show(result.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand] private void Cancel()
    {
        _cts?.Cancel();
        _copyEngine.Cancel();
        CanCancel = false;
        StatusText = "Operation cancelled by user"; StatusColor = "Yellow";
        _logger.Log("Copy", "Cancelled by user");
    }

    [RelayCommand] private void HandleDrop(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        string folder = path;
        if (!Directory.Exists(folder)) folder = Path.GetDirectoryName(path) ?? path;
        if (Directory.Exists(folder)) { SourcePath = folder; _logger.Log("Drop", $"Dropped folder: {folder}"); }
    }

    private void AutoDetect()
    {
        string appType = SafetyGuard.GetAppType(SourcePath);
        string level = SafetyGuard.GetWarningLevel(SourcePath);
        AppType = appType != "UNKNOWN" ? $"Detected: {appType}" : "";
        WarningLabel = level switch { "blocked" => "BLOCKED", "warning" => "WARNING", _ => "SAFE" };
        WarningColor = level switch { "blocked" => "Red", "warning" => "Yellow", _ => "Green" };
        StatusText = level switch { "blocked" => "BLOCKED - System folder detected!", "warning" => "Warning - Confirmation required", _ => "Safe to relocate" };
        StatusColor = level switch { "blocked" => "Red", "warning" => "Yellow", _ => "Green" };
        UpdateTargetPreview();
        if (!IsAnalyzing) _ = AnalyzeBackgroundAsync();
    }

    private async Task AnalyzeBackgroundAsync()
    {
        if (IsAnalyzing) return;
        string capturedSource = SourcePath;
        if (string.IsNullOrEmpty(capturedSource) || !Directory.Exists(capturedSource))
        {
            StatusText = "Source folder not valid"; StatusColor = "Yellow";
            return;
        }

        IsAnalyzing = true;
        ProgressValue = 0; ProgressText = "0%";
        StatusText = "Analyzing folder... please wait"; StatusColor = "Yellow";
        _logger.Log("Analysis", $"Starting analysis: {capturedSource}");

        try
        {
            var result = await Task.Run(() =>
            {
                var analysis = new AnalysisResult();
                int fileCount = 0;
                long totalSize = 0;
                int dirCount = 0;

                foreach (string dirPath in Directory.EnumerateDirectories(capturedSource, "*", SearchOption.AllDirectories))
                    dirCount++;

                foreach (string filePath in Directory.EnumerateFiles(capturedSource, "*", SearchOption.AllDirectories))
                {
                    fileCount++;
                    try { totalSize += new FileInfo(filePath).Length; } catch { }
                    if (fileCount % 1000 == 0)
                    {
                        int pct = Math.Min(95, fileCount);
                        App.Current.Dispatcher.Invoke(() =>
                        {
                            ProgressValue = pct; ProgressText = $"{pct}%";
                            FileCount = $"~{fileCount}";
                            FolderSize = $"~{PathMapper.FormatSize(totalSize)}";
                        });
                    }
                }

                analysis.FileCount = fileCount;
                analysis.TotalSize = totalSize;
                analysis.DirectoryCount = dirCount;
                analysis.AppType = SafetyGuard.GetAppType(capturedSource);
                analysis.WarningLevel = SafetyGuard.GetWarningLevel(capturedSource);
                return analysis;
            });

            _lastAnalysis = result;
            _lastAnalyzedPath = capturedSource;
            FolderSize = result.FormattedSize;
            FileCount = result.FileCount.ToString("N0");
            AppType = result.AppType != "UNKNOWN" ? $"Type: {result.AppType}" : "";
            ProgressValue = 100; ProgressText = "100%";
            await Task.Delay(300);
            ProgressValue = 0; ProgressText = "0%";
            await CheckSpaceAsync();
            _logger.Log("Analysis", $"Complete: {result.FileCount} files, {result.FormattedSize}");
            StatusText = "Analysis complete - Ready"; StatusColor = "Green";
        }
        catch (Exception ex)
        {
            _logger.Log("Analysis", $"Error: {ex.Message}");
            StatusText = $"Analysis error: {ex.Message}"; StatusColor = "Orange";
        }
        finally { IsAnalyzing = false; }
    }

    private async Task CopyBackgroundAsync()
    {
        if (IsCopying) return;
        string capturedSource = SourcePath;
        string capturedTarget = TargetPath;
        if (string.IsNullOrEmpty(capturedSource) || string.IsNullOrEmpty(capturedTarget))
        {
            StatusText = "Source or target not set"; StatusColor = "Yellow";
            return;
        }

        IsCopying = true; CanCancel = true;
        _cts = new CancellationTokenSource();
        _copyStartTime = DateTime.Now; _copyFileCount = 0; _lastProgressUpdate = DateTime.Now;
        ProgressValue = 5; ProgressText = "5%";
        SpeedText = "Starting..."; VerifyResult = "";
        StatusText = "Starting copy..."; StatusColor = "Cyan";
        _logger.Log("Copy", $"Starting: {capturedSource} -> {capturedTarget}");

        try
        {
            bool success = await Task.Run(() =>
                _copyEngine.Copy(capturedSource, capturedTarget, (pct, line) =>
                {
                    _copyFileCount++;
                    var now = DateTime.Now;
                    if ((now - _lastProgressUpdate).TotalMilliseconds >= 500)
                    {
                        _lastProgressUpdate = now;
                        var elapsed = (now - _copyStartTime).TotalSeconds;
                        int estimatedPct = Math.Min(95, ProgressValue + 2);
                        App.Current.Dispatcher.Invoke(() =>
                        {
                            ProgressValue = estimatedPct; ProgressText = $"{estimatedPct}%";
                            if (elapsed > 0)
                            {
                                double filesPerSec = _copyFileCount / elapsed;
                                SpeedText = $"{elapsed:F0}s  |  ~{filesPerSec:F0} files/s";
                            }
                            StatusText = $"Copying... ({estimatedPct}%)"; StatusColor = "Cyan";
                        });
                    }
                })
            );

            var totalElapsed = (DateTime.Now - _copyStartTime).TotalSeconds;

            if (success)
            {
                ProgressValue = 100; ProgressText = "100%";
                SpeedText = $"Done in {totalElapsed:F0}s";
                StatusText = "Copy completed successfully!"; StatusColor = "Green";
                _logger.Log("Copy", $"Success: {capturedSource} in {totalElapsed:F0}s");
                _logger.Log("Verify", "Auto-starting verify after copy success.");
                await VerifyBackgroundAsync();
            }
            else
            {
                ProgressValue = 0; ProgressText = "0%"; SpeedText = "";
                StatusText = "Copy failed or cancelled!"; StatusColor = "Red";
                _logger.Log("Copy", "Failed or cancelled");
            }
        }
        catch (Exception ex)
        {
            ProgressValue = 0; ProgressText = "0%"; SpeedText = "";
            StatusText = $"Copy error: {ex.Message}"; StatusColor = "Red";
            _logger.Log("Copy", $"Error: {ex.Message}");
        }
        finally
        {
            IsCopying = false; CanCancel = false;
            _cts?.Dispose(); _cts = null;
        }
    }

    private async Task VerifyBackgroundAsync()
    {
        if (IsVerifying) return;
        string capturedSource = SourcePath;
        string capturedTarget = TargetPath;

        string realSource = capturedSource;
        try
        {
            if (!string.IsNullOrEmpty(capturedSource) && JunctionEngine.IsJunction(capturedSource))
            {
                var linkTarget = Directory.ResolveLinkTarget(capturedSource, false);
                if (linkTarget != null)
                {
                    realSource = linkTarget.FullName;
                    _logger.Log("Verify", $"Source is a junction -> real path '{realSource}'");
                }
            }
        }
        catch (Exception ex) { _logger.Log("Verify", $"Junction resolve failed: {ex.Message}"); }

        if (!Directory.Exists(realSource)) { StatusText = $"Source does not exist: {realSource}"; StatusColor = "Red"; return; }
        if (!Directory.Exists(capturedTarget)) { StatusText = $"Target does not exist: {capturedTarget}"; StatusColor = "Red"; return; }

        IsVerifying = true;
        ProgressValue = 30; ProgressText = "30%"; VerifyResult = "";
        StatusText = "Verifying files..."; StatusColor = "Yellow";
        _logger.Log("Verify", $"Starting: '{realSource}' vs '{capturedTarget}'");

        try
        {
            var progress = new Progress<int>(pct => { ProgressValue = pct; ProgressText = $"{pct}%"; });
            var result = await Task.Run(() => VerifyEngine.Compare(realSource, capturedTarget, progress));

            if (result.Match)
            {
                ProgressValue = 100; ProgressText = "100%";
                VerifyResult = $"VERIFY PASSED\n{result.SourceFiles:N0} files OK\n{PathMapper.FormatSize(result.SourceSize)} OK";
                StatusText = "Verification passed!"; StatusColor = "Green";
                _logger.Log("Verify", $"Passed: {result.SourceFiles} files, {PathMapper.FormatSize(result.SourceSize)}");
                MessageBox.Show($"Source and target MATCH!\n\nFiles: {result.SourceFiles:N0} / {result.TargetFiles:N0}\nSize: {PathMapper.FormatSize(result.SourceSize)}\nDirectories: {result.SourceDirs:N0}\n\nYou can now create the junction safely.", "Verify Passed", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                ProgressValue = 0; ProgressText = "0%";
                int missingCount = result.MissingFiles.Count;
                VerifyResult = $"VERIFY FAILED\nSource: {result.SourceFiles:N0} files\nTarget: {result.TargetFiles:N0} files\nMissing: {missingCount} files";
                StatusText = "Verification failed!"; StatusColor = "Red";
                _logger.Log("Verify", $"Failed: src={result.SourceFiles} tgt={result.TargetFiles} missing={missingCount}");
                MessageBox.Show($"Source and target DO NOT match!\n\nSource files: {result.SourceFiles:N0}\nTarget files: {result.TargetFiles:N0}\nSource size: {PathMapper.FormatSize(result.SourceSize)}\nTarget size: {PathMapper.FormatSize(result.TargetSize)}\nMissing files: {missingCount}\n\nPlease copy again before creating junction.", "Verify Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            ProgressValue = 0; ProgressText = "0%";
            StatusText = $"Verification error: {ex.Message}"; StatusColor = "Red";
            _logger.Log("Verify", $"Error: {ex.Message}");
        }
        finally { IsVerifying = false; }
    }

    private async Task CheckSpaceAsync()
    {
        long srcSize = 0;
        if (_lastAnalysis != null && _lastAnalyzedPath == SourcePath)
            srcSize = _lastAnalysis.TotalSize;
        else
        {
            SpaceStatus = "Analyze folder first to check space"; SpaceColor = "Gray";
            return;
        }

        if (_currentDrive == null || srcSize == 0)
        {
            SpaceStatus = "Select a source folder to check space"; SpaceColor = "Gray";
            return;
        }

        long freeBytes = _currentDrive.Free;
        string freeStr = _currentDrive.FreeStr;
        string srcStr = PathMapper.FormatSize(srcSize);
        long needed = (long)(srcSize * 1.1);

        if (freeBytes >= needed)
        {
            long remaining = freeBytes - srcSize;
            SpaceStatus = $"Source: {srcStr}  ->  Free: {freeStr}  (Remaining: {PathMapper.FormatSize(remaining)})";
            SpaceColor = "Green";
        }
        else if (freeBytes >= srcSize)
        {
            SpaceStatus = $"Tight! Source: {srcStr}  ->  Free: {freeStr} (only {(freeBytes - srcSize) / (1024.0 * 1024 * 1024):F1} GB left!)";
            SpaceColor = "Yellow";
        }
        else
        {
            long shortage = srcSize - freeBytes;
            SpaceStatus = $"NOT ENOUGH SPACE! Need {srcStr}, only {freeStr} free (short {PathMapper.FormatSize(shortage)})";
            SpaceColor = "Red";
        }
    }

    private void UpdateTargetPreview()
    {
        if (string.IsNullOrEmpty(SourcePath)) return;
        string drive = _currentDrive?.Drive ?? "D:\\";
        TargetPath = PathMapper.MapToTarget(SourcePath, drive);
    }
}