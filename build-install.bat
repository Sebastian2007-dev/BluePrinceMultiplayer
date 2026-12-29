@echo off
rem Baut den Mod und kopiert ihn in den Mods-Ordner des Spiels.
rem Optional: build-install.bat "D:\Pfad\zu\Blue Prince"
setlocal
title Blue Prince Multiplayer - Build und Installation

set "GAMEARG="
set "GAME=%~1"
if not defined GAME goto checks
if "%GAME:~-1%"=="\" set "GAME=%GAME:~0,-1%"
set GAMEARG="-p:GameDir=%GAME%"

:checks
where dotnet >nul 2>&1
if errorlevel 1 (
    echo [FEHLER] Das .NET SDK wurde nicht gefunden: https://dotnet.microsoft.com/download
    goto failed
)

tasklist /FI "IMAGENAME eq BLUE PRINCE.exe" 2>nul | find /I "BLUE PRINCE.exe" >nul
if not errorlevel 1 (
    echo [FEHLER] Blue Prince laeuft noch. Bitte das Spiel zuerst beenden.
    goto failed
)

dotnet build "%~dp0src\BluePrinceMultiplayer" -c Release -p:Deploy=true %GAMEARG%
if errorlevel 1 goto failed

echo.
echo [OK] Mod gebaut und installiert.
pause
exit /b 0

:failed
echo.
echo [FEHLER] Der Mod wurde nicht installiert.
pause
exit /b 1
