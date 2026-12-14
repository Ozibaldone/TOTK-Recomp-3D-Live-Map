@echo off
rem Fabrique les donnees de la carte a partir des fichiers du jeu (romfs\romfs.bin et romfs\index.json).
rem   fabriquer.cmd [dossier de sortie] [langue] [tout]
rem     dossier de sortie : site\data par defaut (c'est la que la carte les lit)
rem     langue            : "langue=" de local.ini, sinon EUfr ; aussi USen, EUen, EUde, EUes, EUit, JPja...
rem     tout              : refait aussi les etapes deja faites
rem La liste et l'ordre des etapes sont dans tools\etapes.txt (la meme pour le lanceur "Carte 3D.exe").
rem Les etapes faites sont sautees ; le journal complet est dans work\fabrication.log. Rien n'est ecrit dans le jeu.
setlocal
cd /d "%~dp0"
set P=%CD%
set D=%~1
if "%D%"=="" set D=%P%\site\data
for %%I in ("%D%") do set D=%%~fI
if /i "%D%"=="%P%\site\data" (
  tasklist /FI "IMAGENAME eq serveur.exe" 2>nul | find /i "serveur.exe" >nul && (
    echo La carte est ouverte ^(serveur.exe tourne^) : ferme-la avant de refaire ses donnees.
    exit /b 1
  )
)
if not exist "%P%\tools\fabriquer.exe" (
  echo == Compilation des outils
  call "%P%\tools\construire.cmd" || exit /b 1
)
shift
"%P%\tools\fabriquer.exe" "%D%" %1 %2
