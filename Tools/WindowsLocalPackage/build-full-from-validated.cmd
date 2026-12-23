@echo off
setlocal EnableExtensions
call "%~dp0..\..\tools\select_python_runtime.cmd"
if errorlevel 1 exit /b 1
%AO_REBIRTH_PYTHON% -B "%~dp0build-full-from-validated.py" %*
exit /b %errorlevel%
