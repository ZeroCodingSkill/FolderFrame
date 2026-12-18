# Build FolderFrame

This preview targets Windows 11 x64. The build scripts compile the app and leave it disabled until an installation or update is confirmed. They do not open Explorer windows or run a test host.

## Build

Use PowerShell 7, a recent .NET SDK, the .NET Framework 4.8 reference assemblies and an x64 Windows machine. For MSVC, use an x64 Developer PowerShell with the Desktop C++ workload and the Windows SDK.

```powershell
./Build.ps1 -Target ./out
```

To build with Zig 0.17.1, set $zig to the path of zig.exe and use an empty output directory. The fixed timestamp makes native builds reproducible with the same tools.

```powershell
./BuildApp.ps1 -Zig $zig -Target ./out -SourceDateEpoch 1797616800
```

The four product files are FolderFrame-Setup.exe, FolderFrameDirectory.dll, FolderFrame-Refresh.exe and FolderFrame-Uninstall.exe. Setup contains all three runtime components. Distribute only the settings EXE and supporting non-executable files. The build is unsigned.
