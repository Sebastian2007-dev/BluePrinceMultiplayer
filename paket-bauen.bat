@echo off
rem Baut den Mod und packt die ZIP-Datei fuer Mitspieler nach dist\.
setlocal
set "ROOT=%~dp0"
set "STAGE=%ROOT%dist\BluePrinceMultiplayer"
set "ZIP=%ROOT%dist\BluePrinceMultiplayer.zip"

dotnet build "%ROOT%src\BluePrinceMultiplayer" -c Release
if errorlevel 1 goto failed

if not exist "%STAGE%\dateien" mkdir "%STAGE%\dateien"
copy /y "%ROOT%installer\Installieren.bat" "%STAGE%\" >nul || goto failed
copy /y "%ROOT%installer\LIESMICH.txt" "%STAGE%\" >nul || goto failed
copy /y "%ROOT%installer\install.ps1" "%STAGE%\dateien\" >nul || goto failed
copy /y "%ROOT%installer\THIRD-PARTY-LICENSES.txt" "%STAGE%\" >nul || goto failed
copy /y "%ROOT%src\BluePrinceMultiplayer\bin\Release\net6.0\BluePrinceMultiplayer.dll" "%STAGE%\dateien\" >nul || goto failed
copy /y "%ROOT%src\BluePrinceMultiplayer\bin\Release\net6.0\webrtc-apm.dll" "%STAGE%\dateien\" >nul || goto failed

set "BPMP_STAGE=%STAGE%"
set "BPMP_ZIP=%ZIP%"
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; Compress-Archive -LiteralPath $env:BPMP_STAGE -DestinationPath $env:BPMP_ZIP -Force"
if errorlevel 1 goto failed

echo.
echo [OK] Paket fertig: %ZIP%
pause
exit /b 0

:failed
echo.
echo [FEHLER] Das Paket wurde nicht gebaut.
pause
exit /b 1
