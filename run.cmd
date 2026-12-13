@echo off
chcp 65001 >nul
cd /d "%~dp0"
if exist "dist\FilmCreator\FilmCreator.exe" (
  start "" "dist\FilmCreator\FilmCreator.exe" %*
  exit /b 0
)
if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" set "DOTNET_ROOT=%LOCALAPPDATA%\Microsoft\dotnet"
if exist "src\FilmCreator.App\bin\Debug\net10.0-windows10.0.19041.0\FilmCreator.exe" (
  start "" "src\FilmCreator.App\bin\Debug\net10.0-windows10.0.19041.0\FilmCreator.exe" %*
  exit /b 0
)
echo 실행 파일이 없습니다. publish.cmd 또는 build-and-test.cmd를 실행하세요.
pause
