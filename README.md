# Drive Safe Relocator (DSR)

C# WPF .NET 8 — A safe Windows tool for relocating large applications, SDKs, games, and development environments without breaking system integrity.

**COPY -> VERIFY -> JUNCTION -> OPTIONAL CLEANUP**

---

## Documentation

See [docs/README.md](docs/README.md) for full documentation, build instructions, and audit report.
See [docs/SAFETY.md](docs/SAFETY.md) for safety rules and blocked paths.

---

## Quick Start

```
# Prerequisites: Windows 10/11, .NET 8 SDK
git clone https://github.com/YOUR_USER/drive-safe-relocator.git
cd drive-safe-relocator
.\build\publish.ps1
.\build\output\DriveSafeRelocator.exe
```

---

## Project Structure

```
drive-safe-relocator/
  DriveSafeRelocator.sln
  DriveSafeRelocator/
    Core/       - PathMapper, SafetyGuard, CopyEngine, VerifyEngine, JunctionEngine, CleanupEngine
    Models/     - DriveInfoModel, AnalysisResult, MoveJob
    ViewModels/ - MainViewModel
    Views/      - MainWindow.xaml + code-behind
    Converters/ - Color, BoolToVisibility, InvertBool converters
    Services/   - FileLogger
  build/        - Build scripts
  docs/         - Documentation
```

---

## License

MIT License