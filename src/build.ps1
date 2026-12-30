[CmdletBinding()]
param([switch]$RebuildNative,[switch]$Reimport)
$ErrorActionPreference = 'Stop'
$petRoot = Split-Path -Parent $PSScriptRoot
$exe=Join-Path $petRoot 'app\NuonotaPet.exe'
if (Get-Process -Name NuonotaPet -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    throw 'Close this copy of NuonotaPet before rebuilding it, or use a separate staging folder.'
}
Push-Location -LiteralPath $PSScriptRoot
try {
    if ($Reimport -or !(Test-Path -LiteralPath "$petRoot\assets\model\rig-lit.json")) {
        & python.exe .\import_model.py
        if ($LASTEXITCODE) { throw 'Model import failed' }
    }
    & .\native\build-native.ps1 -Rebuild:$RebuildNative
    & dotnet.exe publish .\NuonotaPet.csproj -c Release -r win-x64 --self-contained true -o "$petRoot\app" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
    if ($LASTEXITCODE) { throw 'Publish failed' }
    if (!(Test-Path -LiteralPath "$petRoot\app\Nuonota.Render.dll")) { throw 'Missing renderer' }
    $tests=[ordered]@{'--self-test'='self-test.txt';'--studio check'='studio-test.txt';'--window-check'='window-test.txt'}
    foreach ($arg in $tests.Keys) {
        $p=Start-Process -FilePath $exe -ArgumentList $arg -Wait -PassThru -WindowStyle Hidden
        $report=Get-Content -LiteralPath (Join-Path "$petRoot\data" $tests[$arg]) -Encoding utf8 -Raw
        Write-Output $report
        if ($p.ExitCode -or $report -notmatch '(?m)^PASS' -or $report -match 'FAIL:') { throw "Failed: $arg" }
    }
} finally { Pop-Location }
