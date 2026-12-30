# Run on a Windows client. Only pass a build directory produced by a trusted build.
[CmdletBinding()]
param(
    [switch]$RequireWindows11,
    [ValidateNotNullOrEmpty()][string]$BuildDirectory
)
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT' -or ![Environment]::Is64BitProcess) {
    throw 'Use 64-bit Windows PowerShell or PowerShell on a Windows desktop.'
}

# Client and Server releases can share a build number. ProductName can still say Windows 10.
$os = Get-CimInstance -ClassName Win32_OperatingSystem -Property BuildNumber, ProductType, Version
$cpu = (Get-CimInstance -ClassName Win32_Processor -Property Architecture | Select-Object -First 1).Architecture
$arch = switch ($cpu) { 9 { 'x64' } 12 { 'Arm64' } default { throw 'Expected x64 or Arm64 hardware.' } }
$build = [int]$os.BuildNumber
if ($os.ProductType -ne 1 -or $os.Version -notlike '10.0.*') {
    throw 'A Windows 10 or Windows 11 client is required. Server builds do not count as client tests.'
}
$isWin11 = $build -ge 22000
if ($RequireWindows11 -and !$isWin11) { throw "Expected a Windows 11 client. Found build $build." }
if (!$isWin11 -and $arch -eq 'Arm64') { throw 'The x64 application requires Windows 11 on Arm.' }
$framework = Get-ItemPropertyValue -LiteralPath 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -Name Release
if ($framework -lt 528040) { throw 'Install .NET Framework 4.8 or newer.' }
$client = if ($isWin11) { 'Windows 11' } else { 'Windows 10' }
Write-Host "$client client build $build, host $arch, target x64, .NET Framework release $framework"

if ($PSBoundParameters.ContainsKey('BuildDirectory')) {
    # Exercise the documented command-line build path on the client as well.
    $folder = (Get-Item -LiteralPath $BuildDirectory).FullName
    & (Join-Path $PSScriptRoot 'Build.cmd') test
    if ($LASTEXITCODE -ne 0) { throw 'Windows client offline tests failed.' }
} else {
    # Local mode runs Test.ps1 as part of a fresh release build.
    $folder = (& (Join-Path $PSScriptRoot 'Release.ps1') -PassThru).Directory
}

$hashes = @(Get-Content -LiteralPath (Join-Path $folder 'SHA256SUMS.txt') -Encoding Ascii)
$files = @{}
if ($hashes.Count -ne 2) { throw 'Expected two release checksums.' }
foreach ($line in $hashes) {
    if ($line -cnotmatch '^([0-9a-f]{64})  (DailyNote-([0-9]+\.[0-9]+\.[0-9]+)-(win-x64|source)\.zip)$') {
        throw 'Invalid checksum entry.'
    }
    $expected, $name, $version, $kind = $Matches[1], $Matches[2], $Matches[3], $Matches[4]
    if ($files.ContainsKey($kind) -or ($files.Count -and $version -cne $packageVersion)) {
        throw 'Mismatched archive set.'
    }
    $packageVersion = $version
    $zipPath = Join-Path $folder $name
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $zipPath).Hash -ine $expected) {
        throw "Checksum mismatch for $name."
    }
    $files[$kind] = $zipPath
}
Write-Host 'PASS source and portable ZIP checksums'

# Keep each run separate. Use a non-ASCII path with spaces, without relying on the shell code page.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$leaf = 'client ' + [char]0x65e5 + [char]0x62a5 + ' ' + [Guid]::NewGuid().ToString('N').Substring(0, 10)
$scratch = Join-Path (Join-Path $PSScriptRoot 'artifacts') $leaf
[void][IO.Directory]::CreateDirectory($scratch)
$exe = Join-Path $scratch 'DailyNote.exe'
$zip = [IO.Compression.ZipFile]::OpenRead($files['win-x64'])
try {
    $entries = @($zip.Entries | Where-Object { $_.FullName -ceq 'DailyNote/DailyNote.exe' })
    if ($entries.Count -ne 1) { throw 'Missing or duplicate executable in the portable ZIP.' }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0], $exe, $false)
} finally { $zip.Dispose() }

$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
if ($info.ProductName -cne 'DailyNote' -or $info.FileVersion -cne ($packageVersion + '.0')) {
    throw 'Unexpected program or version.'
}
$reader = [IO.BinaryReader]::new([IO.File]::OpenRead($exe))
try {
    $reader.BaseStream.Position = 0x3c
    $reader.BaseStream.Position = $reader.ReadInt32()
    if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) {
        throw 'Expected an x64 Windows executable.'
    }
} finally { $reader.Dispose() }
Write-Host "PASS x64 DailyNote $packageVersion extracted to a Unicode path with spaces"

# Verify the actual packaged program, including its WPF entry point. Never attach to a user process.
$app = Start-Process -FilePath $exe -WorkingDirectory $scratch -WindowStyle Hidden -PassThru
try {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $app.Refresh()
        if ($app.HasExited) { throw 'The portable application exited before showing its main window.' }
        if ($app.MainWindowHandle -ne [IntPtr]::Zero -and $app.MainWindowTitle -like 'DailyNote*') { break }
        if ($timer.Elapsed.TotalSeconds -ge 45) { throw 'The DailyNote main window did not open in time.' }
        [void]$app.WaitForExit(200)
    } while ($true)
    if (!$app.WaitForInputIdle(15000) -or !$app.Responding) { throw 'The main window did not respond.' }
    if (!$app.CloseMainWindow() -or !$app.WaitForExit(15000) -or $app.ExitCode -ne 0) {
        throw 'The portable application did not close cleanly.'
    }
    Write-Host "PASS $client $arch - x64 portable window opened, responded and closed"
} finally {
    if (!$app.HasExited) { $app.Kill() }
    $app.Dispose()
}
