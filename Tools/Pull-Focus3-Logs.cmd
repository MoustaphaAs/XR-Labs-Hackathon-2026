@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Pull-Focus3-Logs.ps1" %*
pause
