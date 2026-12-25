@echo off
rem Runs the containerized build on Windows; Linux and WSL use container.sh.
setlocal
cd /d "%~dp0.."
set "ENGINE=%QKEYHOLD_CONTAINER_ENGINE%"
if not defined ENGINE set "ENGINE=docker"

if /i "%~1"=="--rebuild" (
    "%ENGINE%" compose build build || exit /b 1
    shift
)
if "%~1"=="" goto build
if /i "%~1"=="build" goto build
if /i "%~1"=="check" goto check
if /i "%~1"=="shell" goto shell
echo usage: container.bat [--rebuild] [build ^| check ^| shell] 1>&2
exit /b 2

:build
"%ENGINE%" compose run --rm build
exit /b %ERRORLEVEL%

:check
"%ENGINE%" compose run --rm build timeout 90m xvfb-run -a -s "-screen 0 1280x1024x24 -noreset" scripts/check.sh
exit /b %ERRORLEVEL%

:shell
"%ENGINE%" compose run --rm build bash
exit /b %ERRORLEVEL%
