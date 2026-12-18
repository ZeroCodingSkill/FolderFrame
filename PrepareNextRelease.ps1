# Run in a development copy with the LAST published build and its checksums.
# Default action prints the new release definition. -Apply replaces only the
# development copy's Releases.json after checking all four published files.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$NextVersion,
    [Parameter(Mandatory=$true)][string]$PublishedBuild,
    [Parameter(Mandatory=$true)][string]$PublishedChecksums,
    [switch]$Apply
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot\setup\Release.ps1"
$spec=Get-FolderFrameRelease
if($NextVersion -cnotmatch '^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z' -or
   [version]$NextVersion -le [version]$spec.Number -or
   ($NextVersion.Split('.')|Where-Object {[int]$_ -ge 65535})){
    throw 'Choose a higher three-part version with each number between 0 and 65534.'
}
$published=(Resolve-Path -LiteralPath $PublishedBuild).Path
$manifest=Get-Content -LiteralPath $PublishedChecksums -Encoding utf8
$hash=@{}
foreach($file in 'FolderFrame-Setup.exe','FolderFrame-Uninstall.exe','FolderFrameDirectory.dll','FolderFrame-Refresh.exe'){
    $path=Join-Path $published $file
    $measured=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    $rows=@($manifest|Where-Object {$_.EndsWith('  '+$file,[StringComparison]::Ordinal)})
    if($rows.Count -ne 1 -or $rows[0] -ne "$measured  $file"){throw "Published file mismatch for $file."}
    $hash[$file]=$measured
    if($file.EndsWith('.exe') -and $file -ne 'FolderFrame-Refresh.exe'){
        $release=([version][Diagnostics.FileVersionInfo]::GetVersionInfo($path).FileVersion).ToString(3)
        if($release -ne $spec.Number){throw 'These are not the binaries for the current release number.'}
    }
}
$previous=[ordered]@{version=$spec.Number; provider=$hash['FolderFrameDirectory.dll']; removal=$hash['FolderFrame-Uninstall.exe']}
$next=[ordered]@{version=$NextVersion; compatible=@($previous)+@($spec.Compatible)}
$json=($next|ConvertTo-Json -Depth 5)+[Environment]::NewLine
if(!$Apply){Write-Output $json;return}
$target=Join-Path $PSScriptRoot 'Releases.json'
if((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Refusing a linked release file.'}
$temp=Join-Path $PSScriptRoot ('Releases.'+[guid]::NewGuid().ToString('N')+'.tmp')
$stream=[IO.File]::Open($temp,'CreateNew','Write','None')
try{
    $data=[Text.UTF8Encoding]::new($false).GetBytes($json)
    $stream.Write($data,0,$data.Length)
    $stream.Flush($true)
}finally{$stream.Dispose()}
[IO.File]::Replace($temp,$target,[Management.Automation.Language.NullString]::Value)
Write-Output "Prepared $NextVersion with $($next.compatible.Count) compatible release(s). Build into a new directory."
