@echo off
rem pc.cmd - runs %USERPROFILE%\pc.ps1 directly and hidden (no scheduled task, no window flash).
rem pc.bat goes through the PCCmd scheduled task for the iPhone shortcut; that task shows a PowerShell window briefly.
rem MyDeck already runs in the user's session, so it can call pc.ps1 directly.
>"%USERPROFILE%\pc_cmd.txt" echo %*
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%USERPROFILE%\pc.ps1"
powershell.exe -NoProfile -NonInteractive -Command "Get-Content '%USERPROFILE%\pc_cmd.log' -Tail 1 -Encoding UTF8"
