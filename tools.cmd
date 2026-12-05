@echo off
rem tools.cmd <name> - runs tools.ps1 hidden. Used by My Deck's ready-made buttons ("%MYDECK%\tools.cmd" dark).
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0tools.ps1" %*
