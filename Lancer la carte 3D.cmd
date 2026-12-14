@echo off
rem Demarre le petit serveur local puis ouvre la carte dans le navigateur.
cd /d "%~dp0"
if not exist serveur.exe ( echo serveur.exe manque : lance d abord tools\construire.cmd puis fabriquer.cmd. & pause & exit /b 1 )
if not exist site\data\surface\manifest.json ( echo Les donnees de la carte manquent : lance d abord fabriquer.cmd. & pause & exit /b 1 )
start "Carte 3D - serveur (laisser ouvert)" /min serveur.exe 8137
timeout /t 1 /nobreak >nul
start "" "http://localhost:8137/"
