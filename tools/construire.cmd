@echo off
rem Recompile les outils avec le compilateur C# livre avec Windows (.NET Framework 4, aucune installation).
rem   construire.cmd [dossier]   dossier de serveur.exe et de "Carte 3D.exe" (le lanceur) ; par defaut celui de la carte (..)
rem   serveur.exe et "Carte 3D.exe" ne peuvent etre remplaces que s'ils sont arretes.
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" ( echo Compilateur C# introuvable : %CSC% & exit /b 1 )
cd /d "%~dp0"
set OUT=%~1
if "%OUT%"=="" set OUT=..
set O=-nologo -optimize -platform:x64 -codepage:65001
set MC=mc_core.cs mc_index.cs mc_vertex.cs mc_attr.cs
set TK=tk.cs chemins.cs
"%CSC%" %O% -nowarn:0675 -main:Export -out:export.exe export.cs %TK% || goto :err
"%CSC%" %O% -main:Reperes -out:reperes.exe reperes.cs mals.cs byml.cs %TK% || goto :err
"%CSC%" %O% -r:System.Drawing.dll -main:Images -out:images.exe images.cs astc.cs %TK% || goto :err
"%CSC%" %O% -unsafe -nowarn:0675 -r:System.Drawing.dll -main:Structures -out:structures.exe structures.cs textures.cs astc.cs export.cs bfres.cs %MC% byml.cs %TK% || goto :err
"%CSC%" %O% -unsafe -nowarn:0675 -main:Textures -out:textures.exe textures.cs astc.cs bfres.cs %MC% byml.cs %TK% || goto :err
"%CSC%" %O% -unsafe -main:Grottes -out:grottes.exe grottes.cs %MC% byml.cs %TK% || goto :err
"%CSC%" %O% -nowarn:0675 -main:Profondeurs -out:profondeurs.exe profondeurs.cs export.cs %TK% || goto :err
"%CSC%" %O% -unsafe -out:sonde.exe sonde.cs || goto :err
"%CSC%" %O% -main:Noms -out:noms.exe noms.cs mals.cs %TK% || goto :err
"%CSC%" %O% -r:System.Drawing.dll -main:Icones -out:icones.exe icones.cs astc.cs %TK% || goto :err
"%CSC%" %O% -main:Dragons -out:dragons.exe dragons.cs byml.cs %TK% || goto :err
"%CSC%" %O% -main:Korogus -out:korogus.exe korogus.cs byml.cs %TK% || goto :err
"%CSC%" %O% -unsafe -nowarn:0675 -r:System.Drawing.dll -main:Dragon3d -out:dragon3d.exe dragon3d.cs textures.cs astc.cs bfres.cs %MC% byml.cs %TK% || goto :err
"%CSC%" %O% -main:Arrivees -out:arrivees.exe arrivees.cs byml.cs %TK% || goto :err
"%CSC%" %O% -main:Quetes -out:quetes.exe quetes.cs mals.cs byml.cs %TK% || goto :err
"%CSC%" %O% -main:Fabriquer -out:fabriquer.exe etapes.cs chemins.cs || goto :err
"%CSC%" %O% -main:Serve -out:"%OUT%\serveur.exe" serve.cs suivi.cs partie.cs direct.cs chemins.cs || ( echo serveur.exe n'a pas pu etre ecrit : ferme la carte puis relance construire.cmd. & exit /b 1 )
"%CSC%" %O% -target:winexe -win32icon:app.ico -r:System.Windows.Forms.dll -r:System.Drawing.dll -main:Lanceur -out:"%OUT%\Carte 3D.exe" lanceur.cs etapes.cs chemins.cs || ( echo "Carte 3D.exe" n'a pas pu etre ecrit : ferme-le puis relance construire.cmd. & exit /b 1 )
echo OK
exit /b 0
:err
echo Echec de la compilation (voir le message au-dessus).
exit /b 1
