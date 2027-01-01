@echo off
rem Baut die Ausgabe fuer Nexus Mods nach dist\nexus. Version und Autor stehen in Mod.cs unter NEXUS.
setlocal
set "ROOT=%~dp0"
set "OUT=%ROOT%dist\nexus"
set "ZIP=%OUT%\BluePrinceMultiplayer-0.2b.zip"

dotnet build "%ROOT%src\BluePrinceMultiplayer" -c Release -t:Rebuild -p:Nexus=true -o "%OUT%\bau"
if errorlevel 1 goto failed

if not exist "%OUT%\paket\Mods" mkdir "%OUT%\paket\Mods"
if not exist "%OUT%\paket\UserLibs" mkdir "%OUT%\paket\UserLibs"
copy /y "%OUT%\bau\BluePrinceMultiplayer.dll" "%OUT%\paket\Mods\" >nul || goto failed
copy /y "%OUT%\bau\webrtc-apm.dll" "%OUT%\paket\UserLibs\" >nul || goto failed
copy /y "%ROOT%installer\THIRD-PARTY-LICENSES.txt" "%OUT%\paket\" >nul || goto failed
copy /y "%ROOT%installer\nexus\README.txt" "%OUT%\paket\" >nul || goto failed
if exist "%ZIP%" del "%ZIP%"
"%SystemRoot%\System32\tar.exe" -a -cf "%ZIP%" -C "%OUT%\paket" Mods UserLibs README.txt THIRD-PARTY-LICENSES.txt || goto failed

echo.
echo [OK] Nexus-Paket fertig: %ZIP%
pause
exit /b 0

:failed
echo.
echo [FEHLER] Das Nexus-Paket wurde nicht gebaut.
pause
exit /b 1
