@echo off
setlocal
if not defined AO_REBIRTH_PWSH_EXE if exist "%ProgramFiles%\PowerShell\7\pwsh.exe" set "AO_REBIRTH_PWSH_EXE=%ProgramFiles%\PowerShell\7\pwsh.exe"
if not defined AO_REBIRTH_PWSH_EXE set "AO_REBIRTH_PWSH_EXE=pwsh.exe"
"%AO_REBIRTH_PWSH_EXE%" -NoLogo -NoProfile -File "%~dp0InspectHashSpawnResolution.ps1" %*
exit /b %errorlevel%
