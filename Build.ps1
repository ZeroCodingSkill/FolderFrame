# Run from an x64 Developer PowerShell for Visual Studio with the Windows SDK,
# .NET Framework 4.8 and a current .NET SDK. No registration or elevation.
param(
    [string]$Target = (Join-Path $PSScriptRoot 'out')
)
$ErrorActionPreference='Stop'
$null=New-Item -ItemType Directory -Force -Path $Target
$out=(Resolve-Path -LiteralPath $Target).Path
Push-Location -LiteralPath $out
try {
    & "$PSScriptRoot\BuildRemoval.ps1" -Target $out
    $flags=@('/nologo','/EHsc','/std:c++17','/O2','/MT','/utf-8','/DUNICODE','/D_UNICODE','/D_WIN32_WINNT=0x0A00',"/I$out")
    $libs='shell32.lib','ole32.lib','oleaut32.lib','user32.lib','gdi32.lib','shlwapi.lib','advapi32.lib','uuid.lib','windowscodecs.lib'
    & cl.exe @flags /LD "$PSScriptRoot\src\Directory.cpp" @libs /link /OUT:FolderFrameDirectory.dll /EXPORT:DllGetClassObject /EXPORT:DllCanUnloadNow
    if($LASTEXITCODE){throw 'DLL build failed'}
    & cl.exe @flags "$PSScriptRoot\src\Auto.cpp" @libs /link /SUBSYSTEM:WINDOWS /OUT:FolderFrame-Refresh.exe
    if($LASTEXITCODE){throw 'Auto repair host build failed'}
    & "$PSScriptRoot\SetupBuild.ps1" -Target $out
}finally{Pop-Location}
