@echo off
rem One line, because Windows reads this file while it runs and the update can change it.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0start.ps1" & pause & exit /b
