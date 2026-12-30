[CmdletBinding()]
param([switch]$LiveCodex)
$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot ('artifacts\tests\' + [guid]::NewGuid().ToString('N').Substring(0,10))
$binary = Join-Path $folder 'DailyNote.Tests.exe'
& (Join-Path $PSScriptRoot 'Build.ps1') -QA -Destination $binary
$testArguments = @('--dialogue', '--imports', '--window')
if ($LiveCodex) {
    Write-Warning 'Opt-in live test: sends a synthetic example to your signed-in Codex account.'
    $testArguments += '--live'
}
Push-Location -LiteralPath $folder
try {
    & $binary @testArguments | Tee-Object -FilePath (Join-Path $folder 'test.log')
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath (Join-Path $folder 'test.log') -Tail 8 | Write-Warning
        throw "Tests failed. See $folder"
    }
    Write-Output "Test results and synthetic previews: $folder"
} finally {
    Pop-Location
}
