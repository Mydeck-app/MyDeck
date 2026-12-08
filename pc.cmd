@echo off
rem pc.cmd - runs pc.ps1 directly and hidden (no scheduled task, no window flash).
rem pc.ps1 lives in %USERPROFILE%\Claude-Scripts\pc-control (older setups: %USERPROFILE%\pc.ps1).
rem pc.bat goes through the PCCmd scheduled task for the iPhone shortcut; that task shows a PowerShell window briefly.
rem MyDeck already runs in the user's session, so it can call pc.ps1 directly.
set "PCPS=%USERPROFILE%\Claude-Scripts\pc-control\pc.ps1"
if not exist "%PCPS%" set "PCPS=%USERPROFILE%\pc.ps1"
if not exist "%PCPS%" (
  echo pc.ps1 not found
  exit /b 1
)
>"%USERPROFILE%\pc_cmd.txt" echo %*
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%PCPS%"
if errorlevel 1 exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "Get-Content '%USERPROFILE%\pc_cmd.log' -Tail 1 -Encoding UTF8"
