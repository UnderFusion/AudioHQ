@echo off
cd /d "%~dp0"
rem Limit the development restart to this checkout's Debug executable.
set "AUDIOHQ_DEBUG_EXE=%CD%\src\AudioHQ.App\bin\Debug\net10.0-windows\AudioHQ.exe"
powershell -NoProfile -Command "Get-Process -Name AudioHQ -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $env:AUDIOHQ_DEBUG_EXE } | Stop-Process -Force"
echo Building AudioHQ...
dotnet build src\AudioHQ.App --nologo -v minimal
if errorlevel 1 (
    echo.
    echo Build FAILED - details above.
    pause
    exit /b 1
)
start "" "%AUDIOHQ_DEBUG_EXE%"
