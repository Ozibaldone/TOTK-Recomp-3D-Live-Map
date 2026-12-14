@echo off
rem Fabrique le zip a joindre a une publication : le lanceur, le serveur, les outils compiles et le code du site.
rem AUCUNE donnee du jeu (pas de site\data), aucun local.ini, rien de work\ : chacun fabrique ses donnees avec le lanceur.
rem   paquet.cmd   ->  work\publication\carte-3d.zip   (dossier de preparation : work\publication\carte-3d\)
setlocal
cd /d "%~dp0"
set P=%~dp0..
for %%I in ("%P%") do set P=%%~fI
set R=%P%\work\publication
set Z=%R%\carte-3d
if exist "%Z%" rmdir /s /q "%Z%"
if exist "%R%\carte-3d.zip" del "%R%\carte-3d.zip"
mkdir "%Z%\tools" "%Z%\site" || exit /b 1
call "%~dp0construire.cmd" "%Z%" || exit /b 1
for %%F in (export reperes images structures textures grottes profondeurs noms icones dragons korogus dragon3d arrivees quetes fabriquer) do (
  copy /y "%~dp0%%F.exe" "%Z%\tools\" >nul || exit /b 1
)
copy /y "%~dp0etapes.txt" "%Z%\tools\" >nul || exit /b 1
for %%F in (index.html i18n.js app.js dragons.js grottes.js reperes.js structures.js suivi.js laiton.css favicon.ico) do (
  copy /y "%P%\site\%%F" "%Z%\site\" >nul || exit /b 1
)
copy /y "%P%\README.md" "%Z%\" >nul || exit /b 1
copy /y "%P%\README.fr.md" "%Z%\" >nul
copy /y "%P%\fabriquer.cmd" "%Z%\" >nul || exit /b 1
copy /y "%P%\Lancer la carte 3D.cmd" "%Z%\" >nul || exit /b 1
if exist "%Z%\site\data" ( echo site\data ne doit pas etre dans le paquet. & exit /b 1 )
powershell -NoProfile -Command "Compress-Archive -Path '%Z%' -DestinationPath '%R%\carte-3d.zip' -CompressionLevel Optimal" || exit /b 1
echo Paquet : %R%\carte-3d.zip
