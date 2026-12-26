@echo off
setlocal
set "PSModulePath="
set "entry=%~dp0SM.ps1"
if not exist "%entry%" set "entry=%~dp0StorageMechanism\SM.ps1"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%entry%" %*
exit /b %errorlevel%
