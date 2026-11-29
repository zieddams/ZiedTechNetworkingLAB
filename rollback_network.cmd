@echo off
setlocal
net session >nul 2>&1
if not "%errorlevel%"=="0" (
    echo Requesting administrator rights...
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)

cd /d "%~dp0NetLabOpt"
echo Restoring the snapshot captured before optimization...
echo.
dotnet run -- --rollback
echo.
pause
