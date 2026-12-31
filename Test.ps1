[CmdletBinding()]
param([switch]$LiveCodex)
$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot ('artifacts\tests\' + [guid]::NewGuid().ToString('N').Substring(0,10))
$binary = Join-Path $folder 'DailyNote.Tests.exe'
& (Join-Path $PSScriptRoot 'Build.ps1') -QA -Destination $binary
# A fixture-only directory junction exercises the Windows migration check.
$fixtureTarget = [IO.Directory]::CreateDirectory((Join-Path $folder 'qa-chat-auto\other-disk\2025-01-01\plotter')).FullName
$fixtureParent = [IO.Directory]::CreateDirectory((Join-Path $folder 'fixture-workspaces\2025-01-01')).FullName
[void](New-Item -ItemType Junction -Path (Join-Path $fixtureParent 'plotter') -Target $fixtureTarget)
$flatTarget = [IO.Directory]::CreateDirectory((Join-Path $folder 'qa-chat-auto\other-disk\motor')).FullName
[void](New-Item -ItemType Junction -Path (Join-Path $folder 'fixture-workspaces\motor') -Target $flatTarget)
$testArguments = @('--dialogue', '--imports', '--window', '--junctions')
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
