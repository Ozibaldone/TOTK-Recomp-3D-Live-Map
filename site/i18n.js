'use strict';
// Langue de l'interface : français (langue source, celle du code) ou anglais.
// Chargé avant tous les autres scripts (index.html). Donne :
//   LANG            'fr' ou 'en'
//   LOCALE, DECIMAL convention des nombres et des dates (toLocaleString), séparateur décimal
//   t(s, ...args)   le texte s dans la langue choisie ; {0}, {1}… sont remplacés par les arguments.
//                   En français, s est rendu tel quel ; en anglais, lu dans le dictionnaire EN (absent : s reste en français).
//   tr              la même fonction, pour les endroits du code où une variable locale s'appelle déjà « t »
//   tc(s, contexte) comme t, pour un mot français qui a deux traductions (« Relais » : Stable, Stables) :
//                   cherche d'abord la clé « s [contexte] », puis s
//   i18nDom(racine) en anglais, traduit le HTML écrit dans index.html : textes et attributs title, aria-label, placeholder, alt
// Choix de la langue : ?lang=en ou ?lang=fr dans l'adresse (sans l'enregistrer), sinon le réglage « Langue » du panneau
// Affichage (localStorage carte3d.langue), sinon la langue du navigateur (français s'il commence par « fr », anglais sinon).
// Les noms tirés du jeu (lieux, personnages, quêtes, objets) viennent des données et ne passent pas par ici.
// Pour un texte qui tourne à chaque image, appeler t une seule fois au chargement et garder le résultat (voir hud dans app.js).
const LANG = (() => {
  const ok = v => v === 'fr' || v === 'en';
  let v = null;
  try { v = new URLSearchParams(location.search).get('lang'); } catch (e) { /* adresse illisible */ }
  if (!ok(v)) { try { v = localStorage.getItem('carte3d.langue'); } catch (e) { v = null; /* stockage indisponible */ } }
  if (!ok(v)) v = /^fr/i.test(navigator.language || '') ? 'fr' : 'en';
  return v;
})();
const LOCALE = LANG === 'en' ? 'en-US' : 'fr-FR';
const DECIMAL = LANG === 'en' ? '.' : ',';
document.documentElement.lang = LANG;      // tout de suite : une règle de style en dépend (« En cours » du menu des quêtes)

// Clés : les textes français exacts du code et de index.html (espaces de début et de fin compris pour ceux du code).
const EN = Object.assign(Object.create(null), {
  // ───── index.html ─────
  "Carte 3D d'Hyrule": '3D map of Hyrule',
  "Revenir à la vue d'ensemble (touche Début)": 'Back to the overview (Home key)',
  "Vue d'ensemble": 'Overview',
  'Rechercher un lieu…': 'Search for a place…',
  'Rechercher un lieu': 'Search for a place',
  'Lieux trouvés': 'Places found',
  'Outils': 'Tools',
  'Affichage': 'Display',
  'Repères': 'Markers',
  'Mélange des couleurs': 'Color blend',
  "Mélange les couleurs calculées par la 3D avec l'image de la carte 2D du jeu": 'Blends the colors computed by the 3D view with the image of the in-game 2D map',
  '80 %': '80%',
  'Couleur 3D': '3D color',
  'Carte 2D': '2D map',
  'Structures': 'Structures',
  'Bâtiments, ruines et ponts du jeu': 'Buildings, ruins and bridges from the game',
  'Rochers': 'Rocks',
  'Rochers et falaises posés sur le relief': 'Rocks and cliffs placed on the terrain',
  'Arbres': 'Trees',
  'Arbres du jeu, feuillage compris': 'Trees from the game, foliage included',
  'Flou sous le ciel': 'Blur below the sky',
  'Vu de près depuis les îles du ciel, le sol en dessous est flouté et dessiné plus grossièrement (plus rapide)': 'Seen up close from the sky islands, the ground below is blurred and drawn more coarsely (faster)',
  'Bulle X-Ray': 'X-Ray bubble',
  "Pendant le suivi, quand le relief cache Link : ouvre une fenêtre ronde dans le relief et recule l'œil pour la voir en entier. Décochée, la vue ne change pas": 'While following, when the terrain hides Link: opens a round window in the terrain and pulls the camera back to show all of it. When off, the view does not change',
  'Soleil': 'Sun',
  'Heure du soleil': 'Time of day',
  '15 h': '3:00 PM',
  'Ombres du soleil': 'Sun shadows',
  "Le relief, les bâtiments et les arbres projettent leur ombre selon l'heure du soleil": 'The terrain, buildings and trees cast shadows according to the time of day',
  'Haute définition': 'High definition',
  'Modèles détaillés': 'Detailed models',
  'Bâtiments, rochers et arbres au détail maximal du jeu : trois fois plus de triangles vus de près, 830 Mo à charger': "Buildings, rocks and trees at the game's highest detail: three times as many triangles up close, 830 MB to load",
  'Vraies textures': 'Real textures',
  "Les bâtiments, les rochers et les arbres portent les vraies textures du jeu au lieu d'une couleur unie par matériau ; les feuillages sont découpés feuille par feuille": "Buildings, rocks and trees wear the game's real textures instead of one flat color per material; foliage is cut out leaf by leaf",
  'Apparence': 'Appearance',
  'Style pierre et laiton': 'Stone and brass style',
  'Panneaux de pierre verte bordés de laiton, au lieu des panneaux sombres translucides': 'Green stone panels edged with brass, instead of the dark translucent panels',
  'Langue': 'Language',
  "Langue de l'interface ; la page se recharge": 'Interface language; the page reloads',
  'Orbite autour du repère choisi': 'Orbit around the chosen marker',
  'Après un clic sur un repère, la caméra tourne autour de lui': 'After a click on a marker, the camera circles around it',
  'Ma partie': 'My progress',
  'Montrer selon la partie en cours': 'Show by progress in the current save',
  'Tout': 'All',
  'À faire': 'To do',
  'Fait': 'Done',
  'Poser un tampon dans le jeu': 'Place a stamp in the game',
  'Tampon à poser dans le jeu': 'Stamp to place in the game',
  'Retirer ce tampon du jeu': 'Remove this stamp from the game',
  'Repères affichés': 'Markers shown',
  'Coordonnées sous le curseur, comme sur la carte du jeu': 'Coordinates under the cursor, as on the in-game map',
  'Chargement des tuiles': 'Loading tiles',
  'Images par seconde, mesurées pendant que la vue bouge': 'Frames per second, measured while the view is moving',
  'Sous le sol': 'Underground',
  "Sous le sol : perce le relief autour du point visé pour montrer l'intérieur des grottes ; la vue descend d'elle-même sur le sol de la grotte": 'Underground: opens the terrain around the target point to show the inside of caves; the view lowers itself onto the cave floor',
  'Coupe': 'Cut',
  'Coupe horizontale : rase tout ce qui dépasse une altitude ; la matière coupée est pleine, les grottes y font des trous': 'Horizontal cut: removes everything above a given altitude; the cut material is solid, and caves show as holes in it',
  'Hauteur de la coupe horizontale': 'Height of the horizontal cut',
  "Hauteur de la coupe horizontale : tout en haut, rien n'est coupé": 'Height of the horizontal cut: at the very top, nothing is cut',
  'Niveau à découvert': 'Level uncovered',
  'Ciel': 'Sky',
  'Surface': 'Surface',
  'Profondeurs': 'Depths',
  "Monter au Ciel : rien n'est coupé, la vue se pose sur les îles (touche Espace pour monter d'un niveau)": 'Go up to the Sky: nothing is cut, the view settles on the islands (Space key to go up one level)',
  'Aller à la Surface : les îles du ciel sont retirées, la vue se pose sur le sol': 'Go to the Surface: the sky islands are removed, the view settles on the ground',
  "Descendre aux Profondeurs : la Surface est retirée (touche C pour descendre d'un niveau)": 'Go down to the Depths: the Surface is removed (C key to go down one level)',
  'Monter / descendre': 'Up / down',
  'Espace': 'Space',
  'Descendre le point visé (C, ou Maj + molette)': 'Lower the target point (C, or Shift + wheel)',
  'Descendre le point visé': 'Lower the target point',
  'Monter le point visé (Espace, ou Maj + molette)': 'Raise the target point (Space, or Shift + wheel)',
  'Monter le point visé': 'Raise the target point',
  'Niveau de zoom : 0 = vue la plus large, +1 chaque fois que la distance au point visé est divisée par deux. Dessous : cette distance.': 'Zoom level: 0 = widest view, +1 each time the distance to the target point is halved. Below: that distance.',
  'Inclinaison de la vue : cliquer pour la verrouiller, glisser pour la régler': 'View tilt: click to lock it, drag to adjust it',
  'Inclinaison de la vue': 'View tilt',
  'Remettre le nord en haut': 'Put north back at the top',
  'Clic gauche': 'Left click',
  'déplacer ·': 'pan ·',
  'clic droit': 'right click',
  'tourner ·': 'rotate ·',
  'molette': 'wheel',
  'zoomer ·': 'zoom ·',
  'double-clic': 'double-click',
  "s'approcher ·": 'zoom in ·',
  'ZQSD': 'WASD',
  'se déplacer (': 'move (',
  'Maj': 'Shift',
  'plus vite)': 'faster)',
  'changer de niveau': 'change level',
  'Jeu en direct': 'Live game',
  'Affichage du jeu en direct': 'Live game display',
  'Suivre Link': 'Follow Link',
  'Afficher le cône de vue du jeu': "Show the game camera's view cone",
  'Tourner la carte avec la caméra du jeu': 'Rotate the map with the game camera',
  'Voir comme dans le jeu (vue miroir)': 'See as in the game (mirror view)',
  'Afficher les entités du jeu': 'Show game entities',
  'Filtrer les entités': 'Filter entities',
  'Entités affichées': 'Entities shown',
  'Nom contient': 'Name contains',
  'bokoblin, pomme…': 'bokoblin, apple…',
  'Tout afficher': 'Show all',

  // ───── app.js ─────
  'Caméra à <b>': 'Camera at <b>',
  ' · visée à <b>': ' · target at <b>',
  ' · coupe à <b>': ' · cut at <b>',
  ' tuiles': ' tiles',
  ' %': '%',
  'WebGL 2 indisponible': 'WebGL 2 unavailable',
  'Ce navigateur ne peut pas afficher la carte 3D. Essayez avec une version récente de Chrome, Edge ou Firefox.': 'This browser cannot display the 3D map. Try a recent version of Chrome, Edge or Firefox.',
  'Données introuvables': 'Data not found',
  "Le dossier {0} est vide ou le site n'est pas servi par serveur.exe. Lancez « Lancer la carte 3D.cmd ».": 'The folder {0} is empty or the site is not being served by serveur.exe. Run “Lancer la carte 3D.cmd”.',
  'Tuile de base illisible': 'Base tile unreadable',
  "{0}h/0/0_0.png n'a pas pu être chargée.": '{0}h/0/0_0.png could not be loaded.',

  // ───── structures.js, grottes.js ─────
  'chargement…': 'loading…',
  'absentes': 'missing',
  'absents': 'missing',
  'incomplètes': 'incomplete',
  'incomplets': 'incomplete',
  'indisponibles': 'unavailable',
  'masquées': 'hidden',
  ' objets': ' objects',
  'Constructions': 'Buildings',
  'Sol': 'Ground',
  ' : ': ': ',
  ' grottes en vue': ' caves in view',
  ' grotte en vue': ' cave in view',
  'grottes indisponibles': 'caves unavailable',
  'aucune': 'none',

  // ───── reperes.js : catégories et sortes de repères ─────
  'Sanctuaires': 'Shrines', 'Sanctuaire': 'Shrine',
  'Tours': 'Skyview Towers', 'Tour': 'Skyview Tower',
  'Relais [pluriel]': 'Stables', 'Relais': 'Stable',
  'Villages et donjons': 'Villages and dungeons', 'Village': 'Village', 'Donjon': 'Dungeon',
  'Racines de lumière': 'Lightroots', 'Racine de lumière': 'Lightroot',
  'Abîmes': 'Chasms', 'Abîme': 'Chasm',
  'Géoglyphes': 'Geoglyphs', 'Géoglyphe': 'Geoglyph',
  'Puits [pluriel]': 'Wells', 'Puits': 'Well',
  'Grottes': 'Caves', 'Grotte': 'Cave',
  'Boutiques': 'Shops', 'Boutique': 'Shop',
  'Noms de lieux': 'Place names', 'Lieu': 'Place',
  'Générateurs': 'Device Dispensers', 'Générateur': 'Device Dispenser',
  'Golems raffineurs': 'Forge Constructs', 'Golem raffineur': 'Forge Construct',
  'Générateurs de cellules': 'Crystal Refineries', 'Générateur de cellules': 'Crystal Refinery',
  'Korogus': 'Koroks', 'Korogu': 'Korok',
  'Donneurs de quêtes': 'Quest givers', 'Donneur de quêtes': 'Quest giver',
  'Tampons du jeu': 'Game stamps', 'Tampon': 'Stamp',
  'Balises du jeu': 'Game pins', 'Balise': 'Pin',
  'Aucun lieu trouvé': 'No place found',
  'Personnage': 'Character',
  'Quête': 'Quest',
  // tampons et balises
  'Épée': 'Sword', 'Marmite': 'Cooking pot', 'Personnage [tampon]': 'Person', 'Losange': 'Diamond', 'Cœur': 'Heart', 'Étoile': 'Star', 'Coffre': 'Chest', 'Crâne': 'Skull', 'Feuille': 'Leaf', 'Minerai': 'Ore',
  'rouge': 'Red', 'bleue': 'Blue', 'jaune': 'Yellow', 'verte': 'Green', 'violette': 'Purple', 'bleu clair': 'Light blue',      // en tête du nom : « Red pin »
  'Tampon : ': 'Stamp: ',
  'Tampon {0}': '{0} stamp',
  'Balise {0}': '{0} pin',
  // menu du clic droit
  ' quêtes': ' quests',
  ' quête': ' quest',
  'Quêtes de {0}': 'Quests from {0}',
  'Aller ici et orbiter': 'Go here and orbit',
  'Se téléporter ici': 'Teleport here',
  'Retirer ce tampon': 'Remove this stamp',
  'Retirer cette balise': 'Remove this pin',
  'Poser un tampon ici': 'Place a stamp here',
  'Poser une balise ici': 'Place a pin here',
  'Voyage vers {0}…': 'Traveling to {0}…',
  'Link est arrivé : {0}.': 'Link has arrived: {0}.',
  'Téléportation impossible ({0}).': 'Teleport failed ({0}).',
  'Tampon « {0} » posé. ': '{0} stamp placed. ',
  'Il est déjà sur la carte du jeu.': 'It is already on the in-game map.',
  'Le jeu le montrera à son prochain chargement de la partie.': 'The game will show it the next time it loads your save.',
  'Balise {0} posée. ': '{0} pin placed. ',
  'Elle est déjà sur la carte du jeu.': 'It is already on the in-game map.',
  'Le jeu la montrera à son prochain chargement de la partie.': 'The game will show it the next time it loads your save.',
  'Tampon retiré': 'Stamp removed',
  'Balise retirée': 'Pin removed',
  ' de la carte du jeu.': ' from the in-game map.',
  '. Le jeu ne le montrera plus à son prochain chargement de la partie.': '. The game will stop showing it the next time it loads your save.',
  '. Le jeu ne la montrera plus à son prochain chargement de la partie.': '. The game will stop showing it the next time it loads your save.',
  // téléportation, tampons, balises : raisons d'un échec
  'Ce lieu n’est pas encore débloqué dans ta partie.': 'This place is not unlocked in your save yet.',
  'Le jeu doit être lancé, avec ta partie chargée.': 'The game must be running, with your save loaded.',
  'Aucune partie n’est chargée dans le jeu.': 'No save is loaded in the game.',
  'La mémoire du jeu n’a pas la forme attendue : rien n’a été écrit.': "The game's memory does not have the expected layout: nothing was written.",
  'Le serveur de la carte est en lecture seule : ajoute « ecritures=oui » dans local.ini pour écrire dans le jeu.': 'The map server is read-only: add “ecritures=oui” to local.ini to write to the game.',
  'Le serveur de la carte ne sait pas encore téléporter (serveur à mettre à jour).': 'The map server cannot teleport yet (server needs updating).',
  'Le jeu est lancé mais aucune partie n’est chargée. Charge ta partie, puis repose le tampon.': 'The game is running but no save is loaded. Load your save, then place the stamp again.',
  'La mémoire du jeu n’a pas la forme attendue (jeu mis à jour ?), rien n’a été écrit.': "The game's memory does not have the expected layout (game updated?); nothing was written.",
  'Les 300 tampons du jeu sont pris. Retires-en un pour en poser un autre.': 'All 300 in-game stamps are in use. Remove one to place another.',
  'La sauvegarde a changé entre-temps, rien n’a été écrit. Réessaie.': 'The save changed in the meantime; nothing was written. Try again.',
  'Aucune sauvegarde du jeu n’a été trouvée, rien n’a été écrit.': 'No game save was found; nothing was written.',
  'Cette sauvegarde n’a pas la forme attendue, rien n’a été écrit.': 'This save does not have the expected layout; nothing was written.',
  'Ce point est hors de la carte du jeu. Clique sur le relief.': 'This point is outside the in-game map. Click on the terrain.',
  'La sauvegarde n’a pas pu être écrite. Réessaie dans un instant.': 'The save could not be written. Try again in a moment.',
  'Toutes les balises du jeu sont prises. Retires-en une pour en poser une autre.': 'All in-game pins are in use. Remove one to place another.',
  'Le serveur de la carte ne sait pas encore poser de balises (serveur à mettre à jour).': 'The map server cannot place pins yet (server needs updating).',
  // raisons que le serveur donne telles quelles (tools/serve.cs, suivi.cs, partie.cs, direct.cs), montrées entre
  // parenthèses après « Téléportation impossible » quand l'interface n'a pas de phrase pour elles
  'serveur': 'server',
  'demande': 'bad request',
  'ecritures coupees': 'writes are turned off',
  'jeu absent': 'the game is not running',
  'acces refuse': 'access denied',
  'jeu non lu en direct': 'the game is not being read live',
  'arrivees.json absent': 'arrivees.json is missing',
  'destination inconnue': 'unknown destination',
  'destination pas encore debloquee': 'destination not unlocked yet',
  'pas de Link': 'no Link',
  'corps physique pas reconnu': 'physics body not recognized',
  'corps physique introuvable': 'physics body not found',
  'ecriture refusee': 'write refused',
  'Link illisible apres le trajet': 'Link could not be read after the trip',
  "Link n'est pas reste au point d'arrivee": 'Link did not stay at the destination',
  // panneau « Ma partie »
  'Partie lue en direct dans le jeu': 'Progress read live from the game',
  'Partie lue dans la sauvegarde de {0}': "Progress read from today's save, {0}",
  'Partie lue dans la sauvegarde du {0} à {1}': 'Progress read from the save of {0}, {1}',
  '{0} / {1} faits ({2} %)': '{0} / {1} done ({2}%)',
  'Envoi au jeu…': 'Sending to the game…',
  'Écriture dans la sauvegarde…': 'Writing to the save…',
  'Poser le tampon {0}': 'Place the {0} stamp',
  'Clique sur la carte à l’endroit voulu pour le tampon « {0} ». Échap pour annuler.': 'Click the map where you want the {0} stamp. Esc to cancel.',

  // ───── suivi.js ─────
  "Le suivi a besoin du serveur de la carte : relancer « Lancer la carte 3D.cmd ».": 'Following needs the map server: run “Lancer la carte 3D.cmd” again.',
  "Le jeu n'est pas lancé. Le suivi démarrera tout seul quand il le sera.": 'The game is not running. Following will start on its own once it is.',
  "Le jeu est lancé, sans partie en cours pour l'instant.": 'The game is running, with no save loaded for now.',
  'Link est en jeu (': 'Link is in the game (',
  'Suivi indisponible': 'Follow unavailable',
  'En attente du jeu…': 'Waiting for the game…',
  'En attente de la partie…': 'Waiting for a save…',
  'Suivi de Link': 'Following Link',
  ' · sur ': ' · on ',
  'Link est ailleurs : ': 'Link is elsewhere: ',
  " Cliquer pour arrêter le suivi ; déplacer la carte l'arrête aussi.": ' Click to stop following; moving the map stops it too.',
  ' Cliquer pour ne plus attendre.': ' Click to stop waiting.',
  ' Ouvrir la vue « Tout » pour le suivre partout.': ' Open the “All” view to follow him everywhere.',
  ' Cliquer pour garder la caméra sur lui.': ' Click to keep the camera on him.',
  ' m du sol': ' m above ground',
  ' · à la dernière sauvegarde': ' · as of the last save',
  // entités du jeu en direct
  'ennemi': 'enemy', 'personnage': 'character', 'objet': 'item', 'animal': 'animal', 'dragon': 'dragon',
  'Ennemi': 'Enemy', 'Objet': 'Item', 'Animal': 'Animal',
  'Cheval': 'Horse', 'Poisson': 'Fish', 'Champignon': 'Mushroom', "Essaim d'abeilles": 'Bee swarm',
  'Épée à deux mains': 'Two-handed sword', 'Lance': 'Spear', 'Arc': 'Bow', 'Bouclier': 'Shield', 'Arme': 'Weapon',
  'Dragons': 'Dragons', 'Ennemis': 'Enemies', 'Personnages': 'Characters',
  'Korogus cachés': 'Hidden Koroks', 'Korogus à emmener': 'Koroks to carry',
  'Animaux': 'Animals', 'Insectes et petites bêtes': 'Insects and small critters', 'Poissons': 'Fish',
  'Matériaux et nourriture': 'Materials and food', 'Étoiles filantes': 'Shooting stars', 'Esprits': 'Poes', 'Armes': 'Weapons', 'Coffres': 'Chests',
  'Korogu à emmener': 'Korok to carry', 'Korogu qui attend son ami': 'Korok waiting for his friend', 'Étoile filante': 'Shooting star',
  'Korogus réunis': 'Koroks reunited',
  'Ordrac': 'Dinraal', 'Nedrac': 'Naydra', 'Rordrac': 'Farosh', 'Dragon blanc': 'Light Dragon',
  // filtre des entités
  'Distance d’apparition': 'Display distance',
  'Esprits et fruits sur pied : jusqu’à ~700 m.': 'Poes and fruit on trees: up to ~700 m.',
  'jusqu’à {0} m de Link': 'up to {0} m from Link',
  'toutes': 'all',
  'Noms sous les icônes': 'Names under icons',
  'Écrit le nom des entités sous leur icône ; décochée, seul le nom de celle que la souris survole s’affiche': 'Writes entity names under their icons; when off, only the name of the one under the mouse is shown',
  'Estomper selon l’étage': 'Fade by height',
  'Rend plus transparentes les entités nettement au-dessus ou au-dessous de Link, ou de l’autre côté du sol (dans une grotte quand il est dehors, et l’inverse)': 'Makes entities clearly above or below Link, or on the other side of the ground (in a cave when he is outside, and vice versa), more transparent',
  'Faisceaux de lumière': 'Light beams',
  'Colonne de lumière sur les balises posées dans le jeu et sur les étoiles filantes, visible de partout': 'Column of light on the pins placed in the game and on shooting stars, visible from anywhere',
  'Dragon': 'Dragon',
  'Trajet': 'Path',
  'Le dragon': 'The dragon',
  'Son trajet': 'Its path',
  ' : le dragon': ': the dragon',
  ' : son trajet': ': its path',
  'Hauteur au-dessus du sol': 'Height above ground',
  'Écrit à côté du nom de chaque dragon sa hauteur au-dessus du sol, à l’aplomb de sa tête': "Writes each dragon's height above the ground, directly below its head, next to its name",
});
const I18N = LANG === 'en' ? EN : null;

const I18N_ARG = /\{(\d)\}/g;
function t(s, ...args) {
  if (I18N !== null) { const e = I18N[s]; if (e !== undefined) s = e; }
  return args.length ? s.replace(I18N_ARG, (m, i) => (i < args.length ? args[i] : m)) : s;
}
const tr = t;
function tc(s, ctx) {
  if (I18N === null) return s;
  const e = I18N[s + ' [' + ctx + ']'];
  return e !== undefined ? e : t(s);
}

// Traduit le HTML statique sous root (document.body par défaut) : nœuds de texte et attributs d'info-bulle ou de lecteur
// d'écran. La clé est le texte sans ses espaces de début et de fin, qui sont gardés. Ne fait rien en français.
function i18nDom(root) {
  document.documentElement.lang = LANG;
  if (I18N === null) return;
  root = root || document.body;
  const ATTRS = ['title', 'aria-label', 'placeholder', 'alt'];
  const put = s => { const k = s.trim(), e = k ? I18N[k] : undefined; return e === undefined ? null : s.replace(k, () => e); };
  const walk = document.createTreeWalker(root, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT);
  for (let n = walk.currentNode; n; n = walk.nextNode()) {
    if (n.nodeType === 3) {
      const p = n.parentNode ? n.parentNode.nodeName : '';
      if (p === 'SCRIPT' || p === 'STYLE') continue;
      const v = put(n.nodeValue);
      if (v !== null) n.nodeValue = v;
    } else if (n.nodeType === 1) {
      for (const a of ATTRS) {
        const s = n.getAttribute(a);
        if (s) { const v = put(s); if (v !== null) n.setAttribute(a, v); }
      }
    }
  }
}
