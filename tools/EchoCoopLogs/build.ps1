# Build only the portable reader. Does not reference or install the game or mod.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out = Join-Path $root 'artifacts/EchoCoopLogs'
$shared = Join-Path $root 'src/CrucibleRestoration/Diagnostics'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'Requires Windows .NET Framework 4.8 compiler' }
New-Item -ItemType Directory -Path $out -Force | Out-Null
$target = Join-Path $out 'EchoCoopLogs.exe'
$files = @(
    (Join-Path $shared 'CoopTraceFormat.cs')
    (Join-Path $shared 'EngineSignals.cs')
    (Join-Path $PSScriptRoot 'CoopReport.cs')
    (Join-Path $PSScriptRoot 'CoopReportComparison.cs')
    (Join-Path $PSScriptRoot 'CoopReportMelon.cs')
    (Join-Path $PSScriptRoot 'Program.cs')
    (Join-Path $PSScriptRoot 'MainWindow.cs')
)
& $compiler /nologo /target:winexe /optimize+ /debug- /warnaserror+ /codepage:65001 /define:ECHO_LOG_TOOL "/out:$target" /reference:System.dll,System.Core.dll,System.Windows.Forms.dll,System.Drawing.dll @files
if ($LASTEXITCODE -ne 0) { throw 'EchoCoopLogs compilation failed' }
$guide = Join-Path $PSScriptRoot 'README.md'
if (Test-Path -LiteralPath $guide) {
    [IO.File]::WriteAllText((Join-Path $out 'README.txt'), [IO.File]::ReadAllText($guide), [Text.UTF8Encoding]::new($true))
}
Write-Output 'Built artifacts/EchoCoopLogs/EchoCoopLogs.exe'
