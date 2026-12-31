@echo off
setlocal EnableExtensions DisableDelayedExpansion
rem Use the Windows .NET Framework compiler directly. No PowerShell or SDK required.
set "FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" (
    echo Missing 64-bit .NET Framework compiler. Please install .NET Framework 4.8.
    exit /b 1
)
rem 编译前准备内嵌的飞书驱动，失败时不生成缺少依赖的程序。
call "%~dp0Prepare-Feishu.cmd" || exit /b 1
pushd "%~dp0src" || exit /b 1
if not exist "..\artifacts" mkdir "..\artifacts"
set "COMMON=/nologo /platform:x64 /codepage:65001 /warn:4 /warnaserror+ /optimize+ /win32icon:DailyNote.ico /win32manifest:app.manifest"
set "REFS=/r:System.dll,System.Core.dll,System.Windows.Forms.dll,System.Xaml.dll,System.Web.Extensions.dll,System.Xml.dll,System.Xml.Linq.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll,System.Net.Http.dll,System.Security.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll"
set "ASSETS=/res:..\artifacts\FeishuDriver.zip,FeishuDriver.zip /res:Feishu.xaml,Feishu.xaml /res:Feishu.cjs,Feishu.cjs /res:Window.xaml,Window.xaml /res:Controls.xaml,Controls.xaml /res:Templates.xaml,Templates.xaml /res:Picker.xaml,Picker.xaml /res:ChatChoice.xaml,ChatChoice.xaml /res:Float.xaml,Float.xaml /res:Settings.xaml,Settings.xaml /res:writing.txt,writing.txt /res:schema.json,schema.json"
if /I "%~1"=="test" goto check
"%FX%\csc.exe" %COMMON% /lib:"%FX%\WPF" %REFS% %ASSETS% /target:winexe /out:"..\artifacts\DailyNote.exe" *.cs
if errorlevel 1 goto fail
echo Built artifacts\DailyNote.exe
popd
exit /b 0

:check
"%FX%\csc.exe" %COMMON% /lib:"%FX%\WPF" %REFS% %ASSETS% /target:exe /define:QA /main:DailyNote.Tests /out:"..\artifacts\DailyNote.Tests.exe" *.cs ..\tests\*.cs
if errorlevel 1 goto fail
set "TESTDIR=..\artifacts\qa-%RANDOM%-%RANDOM%"
mkdir "%TESTDIR%" || goto fail
cd /d "%TESTDIR%" || goto fail
"..\DailyNote.Tests.exe" --imports --dialogue --window
if errorlevel 1 goto fail
popd
exit /b 0

:fail
popd
exit /b 1
