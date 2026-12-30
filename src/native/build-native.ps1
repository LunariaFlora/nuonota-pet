[CmdletBinding()]
param([switch]$Rebuild)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'out'
New-Item -Path $out -ItemType Directory -Force | Out-Null
$dest = Join-Path $out 'Nuonota.Render.dll'
$latestSource = (Get-ChildItem -LiteralPath $root -File | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc
if (!$Rebuild -and (Test-Path -LiteralPath $dest) -and (Get-Item -LiteralPath $dest).LastWriteTimeUtc -gt $latestSource) { return }
if (!(Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    $finder = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs = & $finder -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) { throw 'Install Visual Studio C++ x64 tools with the Windows SDK.' }
    & (Join-Path $vs 'Common7\Tools\Launch-VsDevShell.ps1') -Arch amd64 -HostArch amd64 -SkipAutomaticLocation -NoLogo | Out-Null
}
Push-Location -LiteralPath $out
try {
    foreach ($entry in 'ModelVS','ModelPS','QuadVS','ResolvePS') {
        $profile = if ($entry.EndsWith('VS')) { 'vs_5_0' } else { 'ps_5_0' }
        & fxc.exe /nologo /O3 /Ges /WX /T $profile /E $entry /Fh "$entry.h" /Vn "g_$entry" '..\Moon.hlsl'
        if ($LASTEXITCODE) { throw "Shader compilation failed in $entry" }
    }
    & cl.exe /nologo /std:c++17 /utf-8 /O2 /Oi /MT /EHsc /W4 /LD /permissive- /I. '..\Renderer.cpp' /link /OUT:Nuonota.Render.dll d3d11.lib dxgi.lib
    if ($LASTEXITCODE) { throw 'Native renderer build failed' }
} finally { Pop-Location }
