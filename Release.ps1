# Package allow-listed sources. Only the build step fetches the pinned Playwright driver.
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()][string]$SignedExecutable,
    [switch]$PassThru
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$version = '1.2.1'
$common = @(
    'LICENSE', 'README.md', 'CHANGELOG.md', 'CONTRIBUTING.md', 'SECURITY.md',
    'docs/SETUP.md', 'docs/images/editor.png', 'docs/images/api.png', 'docs/images/sources.png',
    'docs/images/conversations.png', 'docs/images/templates.png',
    'docs/images/linked.png', 'docs/images/weekly.png', 'docs/images/week-card.png', 'docs/images/week-picker.png', 'CODE_SIGNING.md'
)
$source = $common + @(
    '.editorconfig', '.gitattributes', '.gitignore', '.github/PULL_REQUEST_TEMPLATE.md',
    '.github/ISSUE_TEMPLATE/bug_report.md', 'docs/signpath.xml',
    '.github/workflows/windows.yml', '.github/workflows/windows-sign.yml',
    'Build.cmd', 'Build.ps1', 'Test.ps1', 'Test-Windows.ps1', 'Release.ps1',
    'Prepare-Feishu.cmd', 'tools/FeishuDriver.cs',
    'DailyNote.csproj', 'src/app.manifest', 'src/App.cs', 'src/AssemblyInfo.cs',
    'src/ChatChoice.cs', 'src/ChatChoice.xaml', 'src/Conversation.cs', 'src/Core.cs', 'src/DailyNote.ico', 'src/DraftFiles.cs',
    'src/Feishu.cs', 'src/Feishu.xaml', 'src/Feishu.cjs',
    'src/Evidence.cs', 'src/FileMaterial.cs', 'src/Float.xaml', 'src/OpenAiClient.cs', 'src/Picker.cs',
    'src/Period.cs', 'src/WeekImage.cs', 'src/Picker.xaml', 'src/Controls.xaml', 'src/Preferences.cs', 'src/schema.json', 'src/Settings.cs',
    'src/Settings.xaml', 'src/TitleIndex.cs', 'src/Window.xaml', 'src/Templates.xaml', 'src/Layouts.cs', 'src/TemplateEditor.cs', 'src/Workspaces.cs', 'src/WorkspaceLocation.cs',
    'src/writing.txt', 'tests/ChatTests.cs', 'tests/ReleaseTests.cs', 'tests/TemplateTests.cs', 'tests/WeekTests.cs', 'tests/LinkedTests.cs', 'tests/DiscoveryTests.cs', 'tests/Tests.cs'
)

function Test-ReleaseFile([string]$Root, [string]$Name) {
    $file = Get-Item -LiteralPath (Join-Path $Root $Name) -Force
    if ($file.PSIsContainer -or $file.Length -le 0) { throw "Invalid file: $Name" }
    for ($f = $file; $null -ne $f -and $f.FullName -ne $Root; ) {
        if ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Links may not be included: $Name"
        }
        if ($f.PSIsContainer) { $f = $f.Parent } else { $f = $f.Directory }
    }
    if ($file.Extension -notin @('.png', '.ico', '.exe')) {
        $value = [IO.File]::ReadAllText($file.FullName, [Text.UTF8Encoding]::new($false, $true))
        $forbidden = @(
            '(?i)sk-(?:proj-|svcacct-|admin-)?[a-z0-9_-]{20,}',
            '(?i)gh[pousr]_[a-z0-9_]{20,}', '(?i)[a-z]:[\\/]Users[\\/][^\\/]+[\\/]',
            '(?m)^[a-fA-F0-9]{64}\s*$', '(?i)-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----'
        )
        foreach ($pattern in $forbidden) {
            if ($value -match $pattern) { throw "Review possible sensitive text in $Name" }
        }
    }
}

function New-ReleaseArchive([string]$Root, [string[]]$Files, [string]$Path) {
    $zip = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $Files) {
            $full = Join-Path $Root $name
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, $full, ('DailyNote/' + $name), [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally {
        $zip.Dispose()
    }
    $read = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        if ($read.Entries.Count -ne $Files.Count) { throw 'Unexpected archive size.' }
        foreach ($name in $Files) {
            $entry = $read.GetEntry('DailyNote/' + $name)
            if ($null -eq $entry) { throw "Missing entry: $name" }
            $stream = $entry.Open()
            try {
                $actual = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
            } finally {
                $stream.Dispose()
            }
            if ($actual -ne (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $Root $name)).Hash) {
                throw "Archive checksum failed: $name"
            }
        }
    } finally {
        $read.Dispose()
    }
}

# Work in a fresh location so stale binaries and local data cannot enter a package.
$artifacts = Join-Path $PSScriptRoot 'artifacts'
[void][IO.Directory]::CreateDirectory($artifacts)
if ((Get-Item -LiteralPath $artifacts -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'Use a local artifacts directory.'
}
$id = [guid]::NewGuid().ToString('N').Substring(0,10)
$stage = Join-Path $artifacts ('s-' + $id)
$out = Join-Path $artifacts ('release-' + $id)
[void](New-Item -ItemType Directory -Path $stage)
if (($source | Sort-Object -Unique).Count -ne $source.Count) { throw 'Duplicate manifest entry.' }
foreach ($name in $source) {
    Test-ReleaseFile $PSScriptRoot $name
    $target = Join-Path $stage $name
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    [IO.File]::Copy((Join-Path $PSScriptRoot $name), $target, $false)
}
$exe = Join-Path $stage 'DailyNote.exe'
if ($PSBoundParameters.ContainsKey('SignedExecutable')) {
    # Only accept the returned program. Never rebuild it or fall back to an unsigned one.
    $inputFile = Get-Item -LiteralPath $SignedExecutable -Force
    if ($inputFile.Name -cne 'DailyNote.exe' -or $inputFile.PSIsContainer -or
        ($inputFile.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Expected a regular DailyNote.exe from the signing job.'
    }
    [IO.File]::Copy($inputFile.FullName, $exe, $false)
    $signature = Get-AuthenticodeSignature -LiteralPath $exe
    if ($signature.Status -ne 'Valid' -or $signature.SignatureType -ne 'Authenticode' -or
        !$signature.SignerCertificate -or !$signature.TimeStamperCertificate -or
        $signature.SignerCertificate.GetNameInfo('SimpleName', $false) -cne 'SignPath Foundation') {
        throw 'Expected a valid, timestamped SignPath Foundation signature.'
    }
} else {
    & (Join-Path $stage 'Test.ps1') | Out-Host
    & (Join-Path $stage 'Build.ps1') -Destination $exe | Out-Host
}
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
if ($info.ProductName -cne 'DailyNote' -or $info.ProductVersion -cne ($version + '.0') -or
    $info.FileVersion -cne ($version + '.0')) {
    throw 'Product or version does not match the release.'
}
[void](New-Item -ItemType Directory -Path $out)
$srcZip = Join-Path $out "DailyNote-$version-source.zip"
$winZip = Join-Path $out "DailyNote-$version-win-x64.zip"
New-ReleaseArchive $stage $source $srcZip
New-ReleaseArchive $stage ($common + @('DailyNote.exe')) $winZip
$hashes = foreach ($zip in @($srcZip, $winZip)) {
    (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($zip)
}
[IO.File]::WriteAllLines((Join-Path $out 'SHA256SUMS.txt'), [string[]]$hashes, [Text.Encoding]::ASCII)
Write-Host "Archives verified: $out"
if ($PassThru) {
    [pscustomobject]@{ Directory = $out; Executable = $exe; Version = $version }
}
