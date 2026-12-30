[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$folder = Join-Path $PSScriptRoot ('output\dismiss-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Path $folder | Out-Null
$assembly = Join-Path $folder 'Start-Codex-Dragon.exe'
Copy-Item -LiteralPath (Join-Path $root 'Start-Codex-Dragon.exe') -Destination $assembly
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$fixture = Join-Path $folder 'DismissButtonCheck.exe'
$build = @('/nologo','/target:exe','/warn:4','/warnaserror+','/codepage:65001',('/out:' + $fixture),('/r:' + $assembly))
foreach ($name in @('PresentationCore','PresentationFramework','WindowsBase','UIAutomationProvider','UIAutomationTypes')) {
    $build += '/r:' + (Join-Path $fx ('WPF\' + $name + '.dll'))
}
$build += '/r:' + (Join-Path $fx 'System.Xaml.dll')
$build += Join-Path $PSScriptRoot 'DismissButtonCheck.cs'
& (Join-Path $fx 'csc.exe') @build
if ($LASTEXITCODE) { throw 'Button fixture build failed.' }
$output = @(& $fixture $root)
$success = $LASTEXITCODE -eq 0
$checks = @($output | Where-Object { $_ -match '^PASS: ' } | ForEach-Object { $_.Substring(6) })
$output
$report = [ordered]@{
    passed = ($success -and $checks.Count -eq 14)
    launcherSha256 = (Get-FileHash -LiteralPath $assembly).Hash
    checks = $checks
}
$report | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $folder 'results.json') -Encoding UTF8
if (-not $report.passed) { throw 'Incomplete dismiss button checks.' }
