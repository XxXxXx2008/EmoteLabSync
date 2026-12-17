param([string]$Output = 'D:\EmoteLabSync\EmoteLabSync.exe')
$ErrorActionPreference='Stop'
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Output)) | Out-Null
Push-Location -LiteralPath $PSScriptRoot
try {
    $csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $icon = @()
    if(Test-Path -LiteralPath '.\sync.ico') { $icon = @('/win32icon:sync.ico') }
    & $csc /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /win32manifest:app.manifest @icon "/out:$Output" /reference:System.Web.Extensions.dll /resource:Photoshop.jsx,Photoshop.jsx Engine.cs Locations.cs Preview.cs Window.cs
    if($LASTEXITCODE -ne 0) { throw 'Build failed' }
} finally { Pop-Location }
