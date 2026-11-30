@echo off
setlocal enabledelayedexpansion
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [ERROR] .NET Framework 4.0 csc.exe not found.
  pause
  exit /b 1
)

if not exist "bin" mkdir "bin"

set SOURCES=
for /r "src" %%f in (*.cs) do set SOURCES=!SOURCES! "%%f"

rem assets\wechat-pay.png is embedded into the exe (support page in Settings), so the exe stays self-contained.
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /win32icon:"app.ico" /resource:"assets\wechat-pay.png",FloatingBall.WechatPay.png /out:"bin\FloatingBall.exe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll !SOURCES!

if errorlevel 1 (
  echo [FAILED] Build failed, see compiler output above.
  pause
  exit /b 1
)

rem Seed holiday data: copy data\holidays\*.json into bin\holidays only when missing,
rem so files the app has downloaded or the user has replaced are never overwritten.
if not exist "bin\holidays" mkdir "bin\holidays"
for %%f in ("data\holidays\*.json") do (
  if not exist "bin\holidays\%%~nxf" copy /y "%%f" "bin\holidays\" >nul
)

echo [OK] bin\FloatingBall.exe
pause
