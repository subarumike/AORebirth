@echo off
setlocal EnableExtensions
set "ENGINE_REPOSITORY_ROOT=%~dp0"
if defined AO_REBIRTH_STARTUP_REPOSITORY_ROOT set "ENGINE_REPOSITORY_ROOT=%AO_REBIRTH_STARTUP_REPOSITORY_ROOT%"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0start-engines.ps1" -ValidateEngineSelectionOnly %*
if errorlevel 1 exit /b 1

pushd "%ENGINE_REPOSITORY_ROOT%" >nul
if errorlevel 1 (
    echo [AORebirth Start] Failed to switch to repository root.
    exit /b 1
)

call "%ENGINE_REPOSITORY_ROOT%\preflight-database.cmd"
set "PREFLIGHT_EXIT=%ERRORLEVEL%"
if not "%PREFLIGHT_EXIT%"=="0" (
    echo [AORebirth Start] Database preflight failed with exit code %PREFLIGHT_EXIT%; no engine was started.
    popd >nul
    exit /b %PREFLIGHT_EXIT%
)

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0start-engines.ps1" %*
set "START_EXIT=%ERRORLEVEL%"
popd >nul
exit /b %START_EXIT%
