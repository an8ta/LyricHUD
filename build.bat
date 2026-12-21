@echo off
chcp 65001 >nul
setlocal

rem ------------------------------------------------------------
rem  LyricHUD 一键编译
rem  依赖：Windows 自带的 .NET Framework 4.x（csc.exe），不需要装 Visual Studio
rem  产物：dist\LyricHUD.exe + dist\assets\bridge.ps1
rem ------------------------------------------------------------

set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo 找不到 csc.exe，请确认这台机器有 .NET Framework 4.x
  pause
  exit /b 1
)

if not exist dist mkdir dist
if not exist dist\assets mkdir dist\assets

echo [1/3] 编译 LyricHUD.exe ...
"%CSC%" /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ ^
  /out:dist\LyricHUD.exe ^
  /win32icon:assets\app.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:System.Runtime.Serialization.dll ^
  src\*.cs
if errorlevel 1 (
  echo.
  echo 编译失败，看上面的错误。
  pause
  exit /b 1
)

echo [2/3] 复制 bridge.ps1 ...
copy /y assets\bridge.ps1 dist\assets\bridge.ps1 >nul
if errorlevel 1 (
  echo 复制 bridge.ps1 失败
  pause
  exit /b 1
)

echo [3/3] 自检 ...
dist\LyricHUD.exe --selftest
ping -n 2 127.0.0.1 >nul
if exist "%TEMP%\LyricHUD_selftest.txt" (
  type "%TEMP%\LyricHUD_selftest.txt"
) else (
  echo 自检没写出报告，程序可能启动失败。
)

echo.
echo 编译完成：dist\LyricHUD.exe
echo 双击它即可运行，或在设置里点「创建桌面快捷方式」。
pause
