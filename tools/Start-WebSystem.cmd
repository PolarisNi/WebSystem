@echo off
setlocal
cd /d "%~dp0..\publish"
set ASPNETCORE_ENVIRONMENT=Production
WebSystem.exe --urls "http://0.0.0.0:5099"
