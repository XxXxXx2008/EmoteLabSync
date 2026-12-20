param([string]$Output='D:\EmoteLabSync\Huashijie\HuashijieSync.exe', [string]$ZstdRoot='')
$ErrorActionPreference='Stop'
$Output=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$dest=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Output)).FullName
if(!$ZstdRoot){
    $git=(Get-Command git.exe).Source
    $ZstdRoot=Join-Path (Split-Path (Split-Path $git -Parent) -Parent) 'ucrt64'
}
$dll=Join-Path $ZstdRoot 'bin\libzstd.dll'
$license=Join-Path $ZstdRoot 'share\licenses\zstd\LICENSE'
if(!(Test-Path -LiteralPath $dll) -or !(Test-Path -LiteralPath $license)){throw 'Use -ZstdRoot with the x64 libzstd.dll and its license (Git for Windows ucrt64).'}
Push-Location -LiteralPath $PSScriptRoot
try {
    $csc="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    & $csc /nologo /codepage:65001 /target:winexe /platform:x64 /define:HSJ /optimize+ /win32manifest:app.manifest /win32icon:sync.ico "/out:$Output" /reference:System.Web.Extensions.dll Engine.cs Locations.cs Preview.cs Window.cs HsjEngine.cs HsjDraft.cs HsjSave.cs SaiPsd.cs
    if($LASTEXITCODE -ne 0){throw 'Huashijie build failed'}
    Copy-Item -LiteralPath $dll -Destination $dest
    Copy-Item -LiteralPath $license -Destination (Join-Path $dest 'LICENSE-zstd.txt')
    Copy-Item -LiteralPath '画世界Pro使用说明.txt' -Destination (Join-Path $dest '使用说明.txt')
} finally { Pop-Location }
