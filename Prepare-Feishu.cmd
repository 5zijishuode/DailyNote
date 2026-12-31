@echo off
setlocal EnableExtensions DisableDelayedExpansion
rem 编译阶段只在项目产物目录准备驱动，用户运行时不下载依赖。
if not exist "%~dp0artifacts" mkdir "%~dp0artifacts"
rem 将工具和缓存留在同一个目录，兼容带空格的工程路径。
pushd "%~dp0artifacts" || exit /b 1
rem 用系统编译器生成构建工具，不依赖开发者预装 Node.js。
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /warnaserror+ /r:System.IO.Compression.dll /out:FeishuDriver.exe "..\tools\FeishuDriver.cs"
rem 编译失败时不运行之前的版本。
if not errorlevel 1 ".\FeishuDriver.exe"
rem 恢复调用方目录并传回构建状态。
set "RC=%ERRORLEVEL%"
popd
exit /b %RC%
