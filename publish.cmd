@echo off
chcp 65001 >nul
cd /d "%~dp0"
if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" set "PATH=%LOCALAPPDATA%\Microsoft\dotnet;%PATH%"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1"
dotnet publish src\FilmCreator.App\FilmCreator.App.csproj -c Release -r win-x64 --self-contained true -o dist\FilmCreator -m:1 --disable-build-servers -nologo
if errorlevel 1 exit /b 1
echo 실행 파일: dist\FilmCreator\FilmCreator.exe
