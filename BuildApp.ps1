# Compile the four shipping components only. The build does not start the app,
# change Windows settings or run a private shell, setup fixture or probe.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Zig,
    [string]$Target=(Join-Path $PSScriptRoot 'out'),
    [uint32]$SourceDateEpoch
)
$ErrorActionPreference='Stop'
$zigExe=(Resolve-Path -LiteralPath $Zig).Path
$lib=Join-Path (Split-Path -Parent $zigExe) 'lib'
$mingw=Join-Path $lib 'libc\mingw'
$root=$PSScriptRoot
$out=[IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($Target,$PWD.Path)).FullName

function Invoke-ZigTool {
    & $zigExe @args
    if($LASTEXITCODE){throw "Zig $($args[0]) failed with exit code $LASTEXITCODE."}
}
Push-Location -LiteralPath $out
try {
    & "$root\BuildRemoval.ps1" -Target $out
    $arch=@('-target','x86_64-w64-windows-gnu')
    $flags=@('-std=c++17','-nostdinc','-isystem',"$lib\include",'-isystem',"$lib\libc\include\any-windows-any",
        "-I$out",'-O2','-DUNICODE','-D_UNICODE','-D_WIN32_WINNT=0x0a00','-DINITGUID','-DFF_FREESTANDING',
        '-D__USE_MINGW_ANSI_STDIO=0','-fno-rtti','-fno-exceptions','-Wall','-Wextra')

    # Import only the CRT functions used by these components. No global
    # constructors, C++ runtime or DLL entry points are required on this path.
    $symbols='wprintf','memcpy','memset','memmove','memcmp','wcsrchr','wcslen','wcscmp','wcsncmp',
        'wcspbrk','_vsnwprintf','_wcsicmp','_wcsnicmp','wcsstr','wcschr','wcsncpy','swprintf',
        'malloc','free','_wtoi','qsort'
    [IO.File]::WriteAllLines("$out\msvcrt.def",(@('LIBRARY msvcrt.dll','EXPORTS') + $symbols),[Text.Encoding]::ASCII)
    $libraries = foreach($name in 'kernel32','user32','shell32','shlwapi','gdi32','ole32','oleaut32','advapi32','windowscodecs','msvcrt'){
        $def = if ($name -eq 'msvcrt') { "$out\msvcrt.def" } else { "$mingw\lib-common\$name.def" }
        if(Test-Path -LiteralPath "$def.in"){
            # Zig 0.17.1's bundled func.def.in uses a non-standard macro guard.
            Invoke-ZigTool clang @arch -E -P -x c -Wno-extra-tokens "-I$mingw\def-include" "$def.in" -o "$name.def"
            $def="$out\$name.def"
        }
        Invoke-ZigTool dlltool -d $def -m i386:x86-64 -l "$name.lib"
        "$name.lib"
    }
    [IO.File]::WriteAllText("$out\entry.cpp",@'
#include <windows.h>
#include <shellapi.h>
int wmain(int,wchar_t**);
extern "C" void Start(){
    int n=0;
    auto args=CommandLineToArgvW(GetCommandLineW(),&n);
    if(!args)ExitProcess(1);
    int result=wmain(n,args);
    LocalFree(args);
    ExitProcess(result);
}
'@)
    Invoke-ZigTool clang @arch @flags -c entry.cpp -o entry.obj
    $sources=[ordered]@{
        'FolderFrameDirectory'='src\Directory'
        'FolderFrame-Refresh'='src\Auto'
    }
    foreach($name in $sources.Keys){
        $file=Join-Path $root ($sources[$name]+'.cpp')
        Invoke-ZigTool clang @arch @flags -c $file -o "$name.obj"
        $link=@('/nologo','/machine:x64','/opt:ref','/opt:icf','/nodefaultlib')
        if($PSBoundParameters.ContainsKey('SourceDateEpoch')){$link+="/timestamp:$SourceDateEpoch"}
        if($name -eq 'FolderFrameDirectory'){
            $link+=@('/dll','/noentry','/export:DllGetClassObject','/export:DllCanUnloadNow',"/out:$name.dll")
        }else{
            $link+=@('/entry:Start','/subsystem:windows','entry.obj',"/out:$name.exe")
        }
        Invoke-ZigTool lld-link @link "$name.obj" @libraries
        Write-Host "Built $name"
    }
    & "$root\SetupBuild.ps1" -Target $out
}finally{Pop-Location}
