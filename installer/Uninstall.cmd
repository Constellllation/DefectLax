@echo off
setlocal
powershell.exe -NoLogo -NoProfile -File "%~dp0Manage.ps1" -Action Uninstall %*
set "result=%errorlevel%"
if "%~1"=="" pause
exit /b %result%
