@echo off
rem FilmCreator 빌드 + 자동 테스트. 결과는 artifacts\build-and-test.log 에도 남는다.
chcp 65001 >nul
cd /d "%~dp0"
if not exist artifacts mkdir artifacts
set "LOG=artifacts\build-and-test.log"

rem PATH에 dotnet이 없으면 흔한 설치 위치를 찾아본다.
rem (PATH 안의 "Program Files (x86)" 괄호 때문에 if 블록 대신 한 줄짜리 if를 쓴다.)
where dotnet >nul 2>&1
if not errorlevel 1 goto :dotnet_found
if exist "%ProgramFiles%\dotnet\dotnet.exe" set "PATH=%ProgramFiles%\dotnet;%PATH%"
if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" set "PATH=%LOCALAPPDATA%\Microsoft\dotnet;%PATH%"
:dotnet_found
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1

echo === %date% %time% === > "%LOG%"
where dotnet >> "%LOG%" 2>&1
dotnet --list-sdks >> "%LOG%" 2>&1

echo. >> "%LOG%"
echo === dotnet build === >> "%LOG%"
dotnet build FilmCreator.slnx -c Debug -m:1 --disable-build-servers -nologo >> "%LOG%" 2>&1
echo BUILD_EXIT=%ERRORLEVEL% >> "%LOG%"

echo. >> "%LOG%"
echo === dotnet test === >> "%LOG%"
dotnet test tests\FilmCreator.Core.Tests\FilmCreator.Core.Tests.csproj -c Debug --no-build -nologo --logger "console;verbosity=normal" >> "%LOG%" 2>&1
echo TEST_EXIT=%ERRORLEVEL% >> "%LOG%"
echo DONE >> "%LOG%"

type "%LOG%"
