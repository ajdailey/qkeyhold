# Runs dist/bundle/<target> on Windows: the version prints, and the main
# window opens with its title within 30 s.
param([Parameter(Mandatory)][string]$Target)
$ErrorActionPreference = 'Stop'

$program = "dist/bundle/$Target/qkeyhold.exe"
$version = & $program --version | Out-String
if ($version -notmatch '^QKeyhold \d+\.\d+\.\d+') { throw "Unexpected version: $version" }

$settings = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid())
$process = Start-Process $program -ArgumentList '--settings', "`"$settings`"" -PassThru
try {
    for ($i = 0; $i -lt 60; $i++) {
        $process.Refresh()
        if ($process.HasExited) { throw "The program ended with status $($process.ExitCode)" }
        if ($process.MainWindowTitle -eq 'QKeyhold') {
            Write-Output "check-bundle: window open on $env:PROCESSOR_ARCHITECTURE"
            return
        }
        Start-Sleep -Milliseconds 500
    }
    throw 'No window within 30 s'
}
finally {
    if (-not $process.HasExited) { $process.Kill() }
    $process.WaitForExit()
    if (Test-Path $settings) { Remove-Item $settings -Recurse -Force }
}
