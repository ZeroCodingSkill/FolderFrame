param([string]$Target = (Join-Path $PSScriptRoot 'out'))
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $Target
try {
    . "$PSScriptRoot\setup\Compiler.ps1"
    . "$PSScriptRoot\setup\Release.ps1"
    $spec=Get-FolderFrameRelease
    if((Get-Content -LiteralPath .\Release.g.cs -Raw -Encoding ascii) -cne $spec.Managed -or
       (Get-Content -LiteralPath .\BuildVersion.h -Raw -Encoding ascii) -cne $spec.Header){
        throw 'The release definition changed. Rebuild both native and managed components.'
    }
    if(!(Test-Path -LiteralPath .\FolderFrame-Refresh.exe) -or !(Test-Path -LiteralPath .\RemovalHash.h) -or !(Test-Path -LiteralPath .\FolderFrame-Uninstall.exe)){
        throw 'Build the native provider and removal helper together first.'
    }
    $expected=(Get-Content -LiteralPath .\RemovalHash.h -Encoding ascii -Raw)
    if(!$expected.Contains((Get-FileHash -LiteralPath .\FolderFrame-Uninstall.exe).Hash)){throw 'Removal component mismatch.'}
    & dotnet.exe $compiler /noconfig /nologo /nostdlib+ /deterministic+ /target:winexe /platform:x64 /optimize+ /win32icon:Setup.ico "/win32manifest:$PSScriptRoot\setup\Setup.manifest" /out:FolderFrame-Setup.exe @refs "/reference:$framework\Microsoft.CSharp.dll" /resource:FolderFrame-Refresh.exe,FolderFrame-Refresh.exe /resource:FolderFrameDirectory.dll,FolderFrameDirectory.dll /resource:FolderFrame-Uninstall.exe,FolderFrame-Uninstall.exe @res "$PSScriptRoot\setup\Setup.cs" "$PSScriptRoot\setup\Messages.cs" "$PSScriptRoot\setup\Compatibility.cs" "$PSScriptRoot\setup\CompatibilityPanel.cs" "$PSScriptRoot\setup\DisplayArea.cs" "$PSScriptRoot\setup\FolderExample.cs" "$PSScriptRoot\setup\Appearance.cs" "$PSScriptRoot\setup\SettingsChecks.cs" "$PSScriptRoot\setup\Registration.cs" .\Release.g.cs "$PSScriptRoot\setup\Lifecycle.cs" "$PSScriptRoot\setup\Automatic.cs" "$PSScriptRoot\setup\Upgrade.cs" "$PSScriptRoot\setup\Menus.cs" "$PSScriptRoot\setup\RefreshWorker.cs" "$PSScriptRoot\setup\ThumbnailReset.cs" "$PSScriptRoot\setup\SelfTest.cs"
    if($LASTEXITCODE){throw 'Setup build failed'}
    Write-Host 'Built FolderFrame-Setup.exe'
}finally{Pop-Location}
