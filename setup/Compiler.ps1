$framework=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$s=@(& dotnet.exe --list-sdks | Where-Object {$_ -match '^\d+\.\d+\.\d+ '})[-1]
if($s -notmatch '^([0-9.]+) \[(.+)\]'){throw 'Install the .NET SDK'}
$compiler=Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$refs='mscorlib','System','System.Core','System.Xaml','System.Xml','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','WPF\UIAutomationProvider','WPF\UIAutomationTypes' | ForEach-Object{"/reference:$framework\$_.dll"}
$res='Setup.xaml','icon.png' | ForEach-Object {"/resource:$PSScriptRoot\$_,$_"}
# The same 128 px PNG used by the window, in a single-frame ICO container.
$icon=[IO.File]::ReadAllBytes("$PSScriptRoot\icon.png")
if([BitConverter]::ToString($icon,16,8) -ne '00-00-00-80-00-00-00-80'){throw 'Expected the 128 x 128 setup icon.'}
$ico=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PWD.Path 'Setup.ico')))
try{
    $ico.Write([byte[]]@(0,0,1,0,1,0,128,128,0,0,1,0,32,0))
    $ico.Write([int]$icon.Length)
    $ico.Write([int]22)
    $ico.Write($icon)
}finally{$ico.Dispose()}
