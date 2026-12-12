@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Deploy-Focus3.ps1" %*
pause
