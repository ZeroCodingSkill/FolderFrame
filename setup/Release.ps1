# Use the C++ catalogue also for the managed installer and removal helper.
# Each item creates one explicit SystemFileAssociations verb. Reject any
# path characters, duplicate, wildcard or unexpected declaration.
function Get-FolderFrameMedia {
    $h=Get-Content -LiteralPath "$PSScriptRoot\..\src\MediaFormats.h" -Encoding utf8 -Raw
    $names='LegacyPhotos','LegacyVideos','ModernPhotos','CameraPhotos','OtherVideos'
    $defs=[regex]::Matches($h,'(?s)inline constexpr PCWSTR ([A-Za-z]+)\[\]=\{([^}]+)\};')
    if($defs.Count -ne $names.Count){throw 'Incomplete media catalogue.'}
    $all=@()
    $seen=@{}
    for($i=0;$i -lt $names.Count;$i++){
        $body=$defs[$i].Groups[2].Value
        if($defs[$i].Groups[1].Value -cne $names[$i] -or
           $body -cnotmatch '^\s*L"\.[a-z0-9][a-z0-9-]{0,10}"(\s*,\s*L"\.[a-z0-9][a-z0-9-]{0,10}")*\s*\z'){
            throw 'Invalid media declaration.'
        }
        foreach($ext in [regex]::Matches($body,'\.[a-z0-9-]+')){
            if($seen.ContainsKey($ext.Value)){throw "Duplicate media extension $($ext.Value)"}
            $seen[$ext.Value]=$true
            $all+=$ext.Value
        }
        if($i -eq 1){
            $legacy=$all.Count
            if(($all -join ' ') -cne '.png .jpg .jpeg .jpe .bmp .gif .tif .tiff .jfif .mp4 .m4v .mov .mkv .avi .wmv .mpeg .mpg .webm .ts .m2ts .mts .3gp .3g2 .asf .flv .vob'){
                throw 'Earlier installation order changed.'
            }
        }
    }
    [pscustomobject]@{Legacy=$legacy; All=$all}
}
# Until 0.5.8 the installer changed InprocServer32 while keeping the
# same five CLSIDs. An Explorer process with an old class factory could
# then keep calling stale code. Reserve distinct CLSIDs for each release.
# The 48-bit version suffix contains three unsigned 16-bit components.
function Get-FolderFrameClassIds([string]$Number){
    $bases=@(
        '{6AFF22B7-63D2-408D-9718-A89D3E5787F8}',
        '{8BC9D49C-0737-49EA-A708-3CCD89D144AB}',
        '{CF7099FD-5F12-48E5-882F-98340134A25B}',
        '{39304DC7-9893-4BA1-B219-979C8D492D5E}',
        '{A9359227-C06F-46AF-BC89-D35C3E436F27}'
    )
    $v=[version]$Number
    if($v -lt [version]'0.5.9'){return $bases}
    $suffix='{0:X4}{1:X4}{2:X4}' -f $v.Major,$v.Minor,$v.Build
    foreach($base in $bases){
        $value=$base.Substring(0,15)+'8'+$base.Substring(16,9)+$suffix+'}'
        ([Guid]::ParseExact($value,'B')).ToString('B').ToUpperInvariant()
    }
}
function ConvertTo-FolderFrameInitializer([string]$GuidString){
    $hex=[Guid]::Parse($GuidString).ToString('N')
    $tail=8..15|ForEach-Object {'0x'+$hex.Substring(2*$_,2)}
    '{0x'+$hex.Substring(0,8)+',0x'+$hex.Substring(8,4)+',0x'+$hex.Substring(12,4)+',{'+($tail -join ',')+'}}'
}
# One source of version and compatibility data for managed and native code.
# Generate literals only from strictly validated numbers and digests.
function Get-FolderFrameRelease {
    $release=Get-Content -LiteralPath "$PSScriptRoot\..\Releases.json" -Encoding utf8 -Raw | ConvertFrom-Json
    $number='^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z'
    $seen=@{}
    foreach($v in @($release)+@($release.compatible)){
        if($v.version -isnot [string] -or $v.version -cnotmatch $number -or
           $seen.ContainsKey($v.version) -or [version]$v.version -gt [version]$release.version){
            throw 'Expected unique version numbers, with the newest build first.'
        }
        foreach($n in $v.version.Split('.')){if([int]$n -ge 65535){throw 'Invalid assembly version.'}}
        $seen[$v.version]=$true
    }
    $versions=@()
    foreach($v in $release.compatible){
        if($v.provider -isnot [string] -or $v.removal -isnot [string] -or
           $v.provider -cnotmatch '^[A-F0-9]{64}\z' -or $v.removal -cnotmatch '^[A-F0-9]{64}\z'){
            throw 'Expected the two uppercase SHA-256 values of each shipped release.'
        }
        $versions+=('        new Release("{0}","{1}","{2}"),' -f $v.version,$v.provider,$v.removal)
    }
    $media=Get-FolderFrameMedia
    $cs=@('internal sealed partial class Registration {',
          ('    internal const string BuildVersion="{0}";' -f $release.version),
          ('    internal const int LegacyCount={0};' -f $media.Legacy),
          ('    internal static string[] MediaExtensions=>new string[]{{"{0}"}};' -f ($media.All -join '","')),
          '#if !FF_REMOVAL',
          '    static readonly Release[] Compatible={')+$versions+@('    };','#endif')
    $header=@('#pragma once',('#define FF_BUILD_VERSION L"{0}"' -f $release.version),
              '#define FF_INSTALL_FOLDER L"FolderFrame\\Explorer-" FF_BUILD_VERSION')
    $active=@(Get-FolderFrameClassIds $release.version)
    $cases=@()
    $keys=@{}
    foreach($v in @($release)+@($release.compatible)){
        $ids=@(Get-FolderFrameClassIds $v.version)
        if($ids.Count -ne 5){throw 'Invalid Explorer class set.'}
        foreach($id in $ids){
            if($keys.ContainsKey($id) -and [version]$keys[$id] -ge [version]'0.5.9'){
                throw 'An Explorer class was reused across builds.'
            }
            $keys[$id]=$v.version
        }
        $cases+='            case "'+$v.version+'": return new string[]{"'+($ids -join '","')+'"};'
    }
    $cs+=@('    internal static string[] ShellIds(string version) {',
           '        switch(version){')+$cases+@(
           '            default: throw new System.InvalidOperationException("Unsupported Explorer version.");',
           '        }','    }','}')
    $header+='#define FF_DIRECTORY_GUID L"'+$active[0]+'"'
    $tags='DIRECTORY','PIN','HIDE','SHOW','CLEAR'
    for($i=0;$i -lt $tags.Length;$i++){
        $header+='#define FF_'+$tags[$i]+'_CLSID '+(ConvertTo-FolderFrameInitializer $active[$i])
    }
    [pscustomobject]@{Number=$release.version; Compatible=$release.compatible
        Managed=[string]::Join([Environment]::NewLine,$cs)
        Header=[string]::Join([Environment]::NewLine,$header)}
}
