# Build the removal component before the shell DLL.
# The header binds the DLL to these exact bytes, independently of the registry.
param([Parameter(Mandatory=$true)][string]$Target)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $Target
try {
    . "$PSScriptRoot\setup\Compiler.ps1"
    . "$PSScriptRoot\setup\Release.ps1"
    $spec=Get-FolderFrameRelease
    [IO.File]::WriteAllText((Join-Path $PWD.Path 'Release.g.cs'),$spec.Managed,[Text.Encoding]::ASCII)
    [IO.File]::WriteAllText((Join-Path $PWD.Path 'BuildVersion.h'),$spec.Header,[Text.Encoding]::ASCII)
    $file='FolderFrame-Uninstall.exe'
    & dotnet.exe $compiler /noconfig /nologo /nostdlib+ /deterministic+ /target:winexe /platform:x64 /optimize+ /win32icon:Setup.ico "/out:$file" /define:FF_REMOVAL @refs "$PSScriptRoot\setup\Messages.cs" "$PSScriptRoot\setup\Uninstall.cs" .\Release.g.cs "$PSScriptRoot\setup\Lifecycle.cs" "$PSScriptRoot\setup\Automatic.cs" "$PSScriptRoot\setup\Registration.cs" "$PSScriptRoot\setup\Menus.cs" "$PSScriptRoot\setup\RefreshWorker.cs" "$PSScriptRoot\setup\ThumbnailReset.cs"
    if($LASTEXITCODE){throw 'Removal application build failed'}
    $hash=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    $header="#pragma once"+[Environment]::NewLine+"#define FF_REMOVE_SHA256 L"+[char]34+$hash+[char]34
    [IO.File]::WriteAllText((Join-Path $PWD.Path 'RemovalHash.h'),$header,[Text.Encoding]::ASCII)
    Write-Host "Built removal component $hash"
}finally{Pop-Location}
