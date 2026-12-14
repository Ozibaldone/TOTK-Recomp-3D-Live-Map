@echo off
rem Fabrique l'installateur de la carte avec Velopack : Setup.exe et les fichiers de mise a jour, dans work\installateur\Releases\.
rem   installateur.cmd <version> [auteur]        exemple : installateur.cmd 0.1.0 "MonPseudo"
rem Il faut, seulement pour FABRIQUER l'installateur (pas pour s'en servir) : le SDK .NET et l'outil vpk de Velopack
rem   (dotnet tool install -g vpk). L'installateur ne contient AUCUNE donnee du jeu : le lanceur les fabrique chez chacun.
rem Contenu installe (dossier current\ de Velopack) : TotkRecomp3DLiveMap.exe (lanceur), serveur.exe, tools\ (outils, etapes.txt,
rem   libzstd.dll), site\ (le code de la carte). Reglages, cache et donnees vivent un cran plus haut (voir chemins.cs).
setlocal
set V=%~1
if "%V%"=="" ( echo Usage : installateur.cmd ^<version^> [auteur]      exemple : installateur.cmd 0.1.0 & exit /b 1 )
set A=%~2
if "%A%"=="" set A=carte-3d
cd /d "%~dp0"
set P=%~dp0..
for %%I in ("%P%") do set P=%%~fI
set R=%P%\work\installateur
set Z=%R%\app
set VPK=vpk
where vpk >nul 2>nul || set VPK=%USERPROFILE%\.dotnet\tools\vpk.exe
where dotnet >nul 2>nul || ( echo Le SDK .NET manque : https://dotnet.microsoft.com/download & exit /b 1 )
if exist "%Z%" rmdir /s /q "%Z%"
mkdir "%Z%\tools" "%Z%\site" || exit /b 1

echo == Outils et serveur
call "%~dp0construire.cmd" "%Z%" || exit /b 1
if exist "%Z%\Carte 3D.exe" del "%Z%\Carte 3D.exe"
for %%F in (export reperes images structures textures grottes profondeurs noms icones dragons korogus dragon3d arrivees quetes fabriquer) do (
  copy /y "%~dp0%%F.exe" "%Z%\tools\" >nul || exit /b 1
)
copy /y "%~dp0etapes.txt" "%Z%\tools\" >nul || exit /b 1

echo == Lanceur (avec Velopack)
dotnet build "%~dp0velopack\Lanceur.csproj" -c Release -nologo -v q -p:Version=%V% -o "%Z%" || exit /b 1

echo == Code de la carte
for %%F in ("%P%\site\*.html" "%P%\site\*.js" "%P%\site\*.css") do ( copy /y "%%~fF" "%Z%\site\" >nul || exit /b 1 )
if exist "%Z%\site\data" ( echo site\data ne doit pas etre dans l'installateur. & exit /b 1 )
if exist "%P%\README.md" copy /y "%P%\README.md" "%Z%\" >nul
if exist "%P%\README.fr.md" copy /y "%P%\README.fr.md" "%Z%\" >nul
if exist "%P%\LICENSE" copy /y "%P%\LICENSE" "%Z%\" >nul

rem libzstd (licence BSD, redistribuable avec sa licence) : celle de tools\ si elle y est, sinon celle de Git for Windows.
set ZD=
if exist "%~dp0libzstd.dll" set ZD=%~dp0
if "%ZD%"=="" if exist "%ProgramFiles%\Git\mingw64\bin\libzstd.dll" set ZD=%ProgramFiles%\Git\mingw64\bin\
if "%ZD%"=="" (
  echo ATTENTION : libzstd.dll introuvable, l'installateur ne l'aura pas ^(le lanceur demandera Git for Windows^).
) else (
  copy /y "%ZD%libzstd.dll" "%Z%\tools\" >nul || exit /b 1
  if exist "%ProgramFiles%\Git\mingw64\share\licenses\zstd\LICENSE" copy /y "%ProgramFiles%\Git\mingw64\share\licenses\zstd\LICENSE" "%Z%\tools\libzstd-LICENSE.txt" >nul
)

echo == Installateur
"%VPK%" pack --packId TotkRecomp3DLiveMap --packVersion %V% --packDir "%Z%" --mainExe TotkRecomp3DLiveMap.exe --runtime win-x64 --packTitle "TOTK Recomp 3D Live Map" --packAuthors "%A%" --outputDir "%R%\Releases" || exit /b 1
echo.
echo Installateur : %R%\Releases\TotkRecomp3DLiveMap-win-Setup.exe
echo A joindre a une publication GitHub : tout le contenu de %R%\Releases\
