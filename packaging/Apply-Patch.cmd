@echo off
setlocal
pushd "%~dp0"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-Patch.ps1"
set "PATCH_RC=%ERRORLEVEL%"
popd
pause
exit /b %PATCH_RC%
