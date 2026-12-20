$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $csc="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    foreach ($edition in 'PS','SAI2','HSJ') {
        $folder = Join-Path $PSScriptRoot "out\tests\$edition"
        [IO.Directory]::CreateDirectory($folder) | Out-Null
        $output = Join-Path $folder 'LocationTests.exe'
        $options = @('/resource:Photoshop.jsx,Photoshop.jsx')
        if ($edition -eq 'SAI2') { $options = @('/define:SAI2','SaiEngine.cs','SaiBridge.cs','SaiPsd.cs') }
        if ($edition -eq 'HSJ') { $options = @('/define:HSJ','HsjEngine.cs','HsjDraft.cs','HsjSave.cs','SaiPsd.cs') }
        & $csc /nologo /codepage:65001 /platform:x64 /win32manifest:app.manifest /main:LocationTests "/out:$output" /reference:System.Web.Extensions.dll @options Engine.cs Window.cs Locations.cs Preview.cs LocationTests.cs
        if($LASTEXITCODE -ne 0) { throw "Compile failed for $edition" }
        & $output
        if($LASTEXITCODE -ne 0) { throw "Tests failed for $edition" }
    }
} finally { Pop-Location }
