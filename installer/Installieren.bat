@echo off
title Blue Prince Multiplayer - Installation
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0dateien\install.ps1" %*
set "RESULT=%ERRORLEVEL%"
echo.
pause
exit /b %RESULT%
