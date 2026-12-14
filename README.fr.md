# TOTK Recomp 3D Live Map

[English](README.md) · **Français**

Carte 3D en direct de *Tears of the Kingdom* pour le portage PC (le « recomp »), dans le navigateur, avec les trois
couches du jeu : Surface, ciel et Profondeurs. Elle montre le relief, les
bâtiments, les arbres, l'eau, les grottes, les repères du jeu (sanctuaires, tours, Korogus, donneurs de quêtes…) et
les dragons sur leur trajet. Quand le jeu tourne, elle peut aussi suivre Link en direct et afficher votre progression.

**Ce dépôt ne contient que du code.** Aucune donnée du jeu n'y est incluse : la carte se fabrique sur votre machine, à
partir de **vos propres fichiers du jeu**.

## Ce qu'il faut

- Windows 10 ou 11, 64 bits, et un navigateur récent (WebGL 2).
- **Le portage PC du jeu, version 1.4.3** (le `totk.exe` dont l'installeur produit `romfs\romfs.bin` et
  `romfs\index.json`). C'est le seul format pris en charge : pas de lecture directe d'un dump Switch.
- Environ 5 Go d'espace libre.

## Installer la carte

1. Téléchargez **`TotkRecomp3DLiveMap-win-Setup.exe`** dans les publications (Releases) du dépôt et lancez-le. Il installe la
   carte dans votre dossier utilisateur, sans droits d'administrateur, et pose un raccourci « TOTK Recomp 3D Live Map » sur
   le bureau et dans le menu Démarrer. Windows peut avertir que le programme n'est pas signé (SmartScreen) :
   « Informations complémentaires », puis « Exécuter quand même ».
2. Au premier lancement, la carte vous demande de choisir `totk.exe`, puis fabrique ses données à partir de vos fichiers
   du jeu, avec une barre d'avancement (5 à 15 minutes, 4,5 Go). Elle s'ouvre ensuite dans sa propre fenêtre ; les fois
   suivantes, elle s'ouvre directement.
3. La carte continue de tourner en arrière-plan, avec une icône dans la zone de notification (près de l'horloge).
   Cliquez sur l'icône pour rouvrir la carte ; clic droit pour l'ouvrir dans votre navigateur, ou pour **Quitter**, ce
   qui arrête la carte.

Si une étape échoue, la fenêtre dit pourquoi et garde le journal complet (`work\fabrication.log`) ; « Réessayer »
reprend où elle s'était arrêtée.

**Fenêtre d'application ou navigateur** : la fenêtre d'application est le « mode application » de votre navigateur
Chromium (Chrome, Edge, Brave ou Vivaldi s'il est votre navigateur par défaut, sinon Edge) : même vitesse et mêmes
réglages de la carte que dans un onglet. « Ouvrir dans le navigateur », dans le menu de l'icône, ouvre un onglet
normal, et « Au lancement : dans le navigateur » en fait le choix par défaut. Relancer le programme pendant qu'il
tourne rouvre la carte.

**Mises à jour** : quand une nouvelle version est publiée, l'icône le signale et son menu propose « Installer la
version … ». Vos données et vos réglages sont gardés.

**Où sont les fichiers** : tout est dans `%LocalAppData%\TotkRecomp3DLiveMap\` — le programme dans `current\`, les données
dans `donnees\`, les réglages dans `local.ini`. Pour mettre les données sur un autre disque, ajoutez
`donnees=D:\un\dossier` dans `local.ini`. Désinstaller la carte (Paramètres de Windows, Applications) efface tout ce
dossier, données comprises. Rien n'est jamais écrit dans le dossier du jeu.

## Depuis le code

Pour qui veut lire, modifier ou compiler lui-même. Le compilateur C# du .NET Framework 4, livré avec Windows, suffit ;
il faut aussi `libzstd.dll` (64 bits, 1.5.x), fournie par [Git for Windows](https://git-scm.com/download/win) ou
copiée dans `tools\`.

1. **Placez le dépôt** dans le dossier du jeu, à côté de `romfs\` et `totk.exe` (par exemple
   `…\Tears of the Kingdom\carte-3d\`). Si vous le placez ailleurs, créez un fichier `local.ini` à sa racine avec la
   ligne :
   ```
   jeu=D:\Jeux\Tears of the Kingdom
   ```
   (ou définissez la variable d'environnement `TOTK_JEU`).
2. **Compilez les outils** : `tools\construire.cmd` (il fait aussi `serveur.exe` et le lanceur `Carte 3D.exe`).
3. **Fabriquez les données** : `fabriquer.cmd` (5 à 15 minutes, 4,5 Go dans `site\data\`), ou `Carte 3D.exe`. La liste
   et l'ordre des étapes sont dans `tools\etapes.txt` ; une étape déjà faite n'est pas refaite. Pour les textes du jeu
   dans une autre langue : `fabriquer.cmd site\data USen` (codes : `EUfr` par défaut, `USen`, `EUen`, `EUde`, `EUes`,
   `EUit`, `JPja`…). Le script s'arrête à la première erreur, avec son message.
4. **Ouvrez la carte** : `Carte 3D.exe` (il reste dans la zone de notification, comme décrit plus haut), ou
   `Lancer la carte 3D.cmd`, qui démarre le petit serveur local dans une fenêtre à laisser ouverte et ouvre
   `http://localhost:8137/` dans votre navigateur.

**Fabriquer l'installateur** : `tools\installateur.cmd 0.9.0 "Auteur"` produit `Setup.exe` et les fichiers de mise à
jour dans `work\installateur\Releases\`, avec [Velopack](https://velopack.io). Il faut pour cela le SDK .NET et l'outil
`vpk` (`dotnet tool install -g vpk`). L'installateur ne contient aucune donnée du jeu.

## Langues

- **La carte** est en français ou en anglais : elle suit la langue du navigateur, et « Langue » dans le panneau
  d'affichage la change.
- **Le lanceur et les outils** suivent Windows (français sur un Windows en français, anglais sinon) ; `interface=fr` ou
  `interface=en` dans `local.ini` force l'une des deux.
- **Les textes tirés du jeu** (noms des lieux, des personnages, des quêtes) sont dans la langue choisie à la
  fabrication des données : `EUfr` sur un Windows en français, `USen` sinon. Pour une autre, ajoutez par exemple
  `langue=EUde` dans `local.ini` avant de fabriquer les données (codes : `USen`, `EUen`, `EUfr`, `EUde`, `EUes`,
  `EUit`, `JPja`…), puis « Refaire les données ».

## Jeu en marche

Lancez le jeu, puis cliquez sur **« Suivre Link »** dans la carte. Le serveur **lit** la mémoire de `totk.exe` : la
position de Link, les entités autour de lui, les drapeaux de progression (sanctuaires faits, Korogus trouvés…). Sans le
jeu, la progression est lue dans la sauvegarde la plus récente (`profile\save`).

Les adresses mémoire utilisées valent **pour ce portage et la version 1.4.3 du jeu seulement**. Avec une autre version,
le suivi et la progression en direct ne s'affichent pas ; le reste de la carte fonctionne.

### Écritures dans le jeu (coupées par défaut)

La carte sait aussi **écrire** dans le jeu : poser ou retirer des tampons et des balises, téléporter Link vers un
sanctuaire ou une tour déjà débloqués. C'est coupé par défaut, et la carte ne propose alors pas ces actions. Pour les
activer, ajoutez dans `local.ini` :

```
ecritures=oui
```

Ces écritures modifient la mémoire du jeu en marche et, jeu fermé, votre fichier de sauvegarde (une copie en est gardée
dans `work\sauvegardes\` avant chaque modification). Utilisez-les à vos risques, de préférence après avoir copié vos
sauvegardes.

## Limites

- Windows seulement ; un seul format de jeu (portage PC 1.4.3).
- L'interface n'existe qu'en français et en anglais (voir « Langues » plus bas).
- Le niveau de détail le plus fin du relief et les modèles détaillés sont lourds : prévoyez une carte graphique correcte.

## Contenu

| Élément | Rôle |
|---|---|
| `site/` | la carte (WebGL 2, sans bibliothèque) ; `site/data/` est fabriqué par `fabriquer.cmd` |
| `tools/*.cs` | outils d'extraction et serveur local, en C# ; `tools/construire.cmd` les compile |
| `Carte 3D.exe` (`tools/lanceur.cs`) | le lanceur : dossier du jeu, fabrication avec avancement, ouverture de la carte |
| `tools/etapes.txt`, `tools/etapes.cs` | la liste des étapes de fabrication et le moteur commun au lanceur et à `fabriquer.cmd` |
| `fabriquer.cmd` | la même fabrication, en ligne de commande |
| `tools/paquet.cmd` | fabrique le zip à joindre à une publication (sans aucune donnée du jeu) |
| `Lancer la carte 3D.cmd` | démarre le serveur et ouvre la carte |

## Crédits et licence

- Idée, direction et essais en jeu : **Ozibaldone**.
- Code écrit avec **Claude** (Anthropic), dans Claude Code.
- Installateur et mises à jour : [Velopack](https://velopack.io). Décompression : [Zstandard](https://github.com/facebook/zstd)
  (`libzstd`, licence BSD, fournie dans l'installateur avec sa licence).

Code sous licence MIT, voir [LICENSE](LICENSE). Elle ne couvre que le code de ce dépôt.

Projet de fan, sans lien avec Nintendo. Aucun fichier du jeu n'est distribué : utilisez votre propre copie.
