param([string]$Output='D:\EmoteLabSync\SAI2\SAI2Sync.exe')
$ErrorActionPreference='Stop'
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Output)) | Out-Null
Push-Location -LiteralPath $PSScriptRoot
try {
    $csc="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    & $csc /nologo /codepage:65001 /target:winexe /platform:x64 /define:SAI2 /optimize+ /win32manifest:app.manifest /win32icon:sync.ico "/out:$Output" /reference:System.Web.Extensions.dll Engine.cs Locations.cs Preview.cs Window.cs SaiEngine.cs SaiPsd.cs SaiBridge.cs
    if($LASTEXITCODE -ne 0) {throw 'SAI2 build failed'}
} finally {Pop-Location}
