@echo off
setlocal
net session >nul 2>&1
if not "%errorlevel%"=="0" (
    echo Requesting administrator rights...
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)

cd /d "%~dp0NetLabOpt"
echo Applying the reversible low-latency gaming profile...
echo.
dotnet run -- --optimize-gaming
echo.
echo Done. To undo, run rollback_network.cmd
pause
