[CmdletBinding()]
param(
    [string]$Destination,
    [switch]$QA
)
$ErrorActionPreference = 'Stop'
if (-not [Environment]::Is64BitOperatingSystem) { throw 'Use a 64-bit Windows installation.' }
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $fx 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Missing Windows .NET Framework C# compiler. Install .NET Framework 4.8.' }
& (Join-Path $PSScriptRoot 'Prepare-Feishu.cmd') # Embed the same checked driver as Build.cmd
if ($LASTEXITCODE -ne 0) { throw 'Feishu driver preparation failed.' }
$src = Join-Path $PSScriptRoot 'src'
$tests = Join-Path $PSScriptRoot 'tests'
if (-not $Destination) {
    $name = if ($QA) { 'DailyNote.Tests.exe' } else { 'DailyNote.exe' }
    $Destination = Join-Path (Join-Path $PSScriptRoot 'artifacts') $name
}
$Destination = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination))
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Destination)) | Out-Null
if ([IO.Path]::GetExtension($Destination) -ne '.exe') { throw 'Destination must be an .exe file.' }
$refs = @('System','System.Core','System.Windows.Forms','System.Xaml','System.Web.Extensions',
          'System.Xml','System.Xml.Linq','System.IO.Compression','System.IO.Compression.FileSystem',
          'System.Net.Http','System.Security','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework')
$flags = @('/nologo','/codepage:65001','/optimize+','/platform:x64','/warn:4','/warnaserror+',"/out:$Destination")
$flags += "/resource:$PSScriptRoot\artifacts\FeishuDriver.zip,FeishuDriver.zip" # Pass as one argument even for paths with spaces
foreach ($assembly in $refs) { $flags += "/reference:$fx\$assembly.dll" }
Push-Location -LiteralPath $src
try {
    foreach ($value in @('Feishu.xaml','Feishu.cjs','Window.xaml','Controls.xaml','Templates.xaml','Float.xaml','Picker.xaml','ChatChoice.xaml','Settings.xaml','schema.json','writing.txt')) {
        if (-not (Test-Path -LiteralPath $value)) { throw "Missing embedded resource: $value" }
        $flags += "/resource:$value,$value"
    }
    $flags += @('/win32icon:DailyNote.ico','/win32manifest:app.manifest')
    $sources = @(Get-ChildItem -LiteralPath $src -File -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
    if ($QA) {
        $flags += @('/target:exe','/define:QA','/main:DailyNote.Tests')
        $sources += @(Get-ChildItem -LiteralPath $tests -File -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
    } else {
        $flags += '/target:winexe'
    }
    & $compiler @flags @sources
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed with code $LASTEXITCODE." }
    Write-Output "Built $Destination"
} finally {
    Pop-Location
}
