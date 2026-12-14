@echo off
setlocal
set "args=%*"
rem Preserve quoted arguments across PowerShell's -Command parsing.
set "args=%args:"=\"%"
powershell -ExecutionPolicy ByPass -NoProfile -command "& """%~dp0eng\build.ps1""" -installWindowsSdk -restore -build %args%; exit $LASTEXITCODE"
exit /b %ErrorLevel%
