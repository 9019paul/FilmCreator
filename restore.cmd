@echo off
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\tools\restore-ffmpeg.ps1"
if errorlevel 1 exit /b 1
call publish.cmd
exit /b %errorlevel%
