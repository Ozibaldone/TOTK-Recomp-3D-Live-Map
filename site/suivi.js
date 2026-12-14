'use strict';
// Suivi de Link en direct. serveur.exe lit la position du joueur et la caméra du jeu en cours (tools/suivi.cs) et les
// donne à l'adresse suivi.json ; cette page les relit vingt fois par seconde. Rien à lancer : la page voit toute seule si
// le jeu tourne et si une partie est en cours. Le marqueur est montré dès que Link est en jeu ; le bouton « Suivre Link »
// garde en plus la caméra sur lui (et, vue « Tout », passe au niveau où il se trouve).
// Trois boutons icônes règlent l'angle de vue du jeu : le cône (où regarde la caméra du jeu), la carte qui tourne avec
// cette caméra, et la vue miroir (la carte se place là où est la caméra du jeu). Les deux derniers s'excluent et ne
// jouent que pendant le suivi ; les choisir le met en route. Un quatrième montre les entités du jeu (ennemis, animaux,
// personnages, Korogus, objets à ramasser) là où elles sont en ce moment : voir « Entités du jeu en direct » plus bas.
(function () {
  const btn = document.getElementById('follow'), layer = document.getElementById('marks');
  if (!btn || !layer) return;
  const text = btn.querySelector('span');
  const el = document.createElement('div');
  el.id = 'link'; el.style.display = 'none';
  el.innerHTML = '<svg viewBox="-18 -18 36 36" aria-hidden="true"><defs><linearGradient id="linkCone" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="0" y2="-80">'
    + '<stop offset="0" stop-color="#ffd95a" stop-opacity=".58"/><stop offset="1" stop-color="#ffd95a" stop-opacity=".07"/></linearGradient></defs>'
    + '<path class="cone" fill="url(#linkCone)"/><line class="tige"/><ellipse class="ombre" rx="8" ry="4"/><circle r="15"/>'
    + '<path class="aile" d="M-3.5 -1 Q-10 -9 -17 -1.5 Q-10.5 -4 -3.5 4 Z M3.5 -1 Q10 -9 17 -1.5 Q10.5 -4 3.5 4 Z"/>'
    + '<path class="fleche" d="M0 -12 L8.5 9 L0 4.5 L-8.5 9 Z"/></svg><span>Link</span><span class="haut"></span>';
  layer.appendChild(el);
  const arrow = el.querySelector('.fleche'), cone = el.querySelector('.cone'), grad = el.querySelector('linearGradient');
  const wings = el.querySelector('.aile'), stem = el.querySelector('.tige'), shade = el.querySelector('.ombre'), high = el.querySelector('.haut');
  const bCone = document.getElementById('fCone'), bTurn = document.getElementById('fTurn'), bMirror = document.getElementById('fMirror');

  const NAMES = { prof: t('Profondeurs'), surface: t('Surface'), ciel: t('Ciel') };
  // textes du bouton « Suivre Link » et de son info-bulle, traduits une seule fois (i18n.js) : refresh() suit chaque lecture du jeu
  const TXT = {
    follow: t('Suivre Link'),
    noServer: t("Le suivi a besoin du serveur de la carte : relancer « Lancer la carte 3D.cmd »."),
    noGame: t("Le jeu n'est pas lancé. Le suivi démarrera tout seul quand il le sera."),
    noSave: t("Le jeu est lancé, sans partie en cours pour l'instant."),
    inGame: t('Link est en jeu ('),
    off: t('Suivi indisponible'), waitGame: t('En attente du jeu…'), waitSave: t('En attente de la partie…'),
    on: t('Suivi de Link'), ride: t(' · sur '), away: t('Link est ailleurs : '),
    tipStop: t(" Cliquer pour arrêter le suivi ; déplacer la carte l'arrête aussi."), tipWait: t(' Cliquer pour ne plus attendre.'),
    tipAll: t(' Ouvrir la vue « Tout » pour le suivre partout.'), tipKeep: t(' Cliquer pour garder la caméra sur lui.'),
    ground: t(' m du sol'), lastSave: t(' · à la dernière sauvegarde'),
  };
  const DEEP_Y = -150, SKY_GAP = 250, HYST = 50;      // Profondeurs sous cette altitude du jeu ; Ciel à plus de SKY_GAP m du sol
  const FOLLOW_DIST = 260;                            // distance de vue prise au début du suivi quand on part de plus loin
  const CONE_HALF = 32 * Math.PI / 180, CONE_PX = 0.2; // demi-ouverture du cône ; sa longueur, en part de la distance à l'oeil
  const RESUME = 'carte3d.suivre';                    // posé juste avant de changer de carte pour suivre Link, relu à l'arrivée
  // got : dernière lecture ; pos : position affichée (lissée) ; dir : direction où Link est tourné (x, z) ;
  // eye, look : caméra du jeu lissée (position, regard) ; mode : '' | 'tourne' | 'miroir' ; kept : vue d'avant le miroir
  const st = { err: false, game: false, got: null, pos: null, dir: [0, -1], eye: null, look: null, level: null, sent: null, zoom: 0, locked: false,
    cone: true, mode: '', kept: null };
  const worldY = y => (y - LAYER.base) * ui.exag;
  try { st.cone = localStorage.getItem('carte3d.suivi.cone') !== '0'; const m = localStorage.getItem('carte3d.suivi.vue'); if (m === 'tourne' || m === 'miroir') st.mode = m; } catch (e) { /* stockage indisponible */ }
  const save = () => { try { localStorage.setItem('carte3d.suivi.cone', st.cone ? '1' : '0'); localStorage.setItem('carte3d.suivi.vue', st.mode); } catch (e) { /* stockage indisponible */ } };

  // Niveau où se trouve Link, avec une marge pour ne pas osciller à la frontière.
  function levelOf(p, prev) {
    if (p.y < DEEP_Y + (prev === 'prof' ? HYST : 0)) return 'prof';
    if (LAYER.dark) return 'surface';
    let g = null;
    try { g = groundHeight(p.x, p.z); } catch (e) { /* relief pas encore chargé */ }
    if (g !== null && p.y - g > SKY_GAP - (prev === 'ciel' ? 2 * HYST : 0)) return 'ciel';
    return 'surface';
  }
  // La carte ouverte montre-t-elle ce niveau ?
  const shows = level => LAYER.stack || (LAYER.dark ? level === 'prof' : LAYER.isles ? level !== 'prof' : level === 'surface');

  function refresh() {
    const here = st.got && shows(st.level);
    let t = TXT.follow, tip;
    if (st.err) tip = TXT.noServer;
    else if (!st.game) tip = TXT.noGame;
    else if (!st.got) tip = TXT.noSave;
    else tip = TXT.inGame + NAMES[st.level] + ').';
    if (follow.on) {
      t = st.err ? TXT.off : !st.game ? TXT.waitGame : !st.got ? TXT.waitSave
        : here ? TXT.on + (LAYER.stack ? ' · ' + NAMES[st.level] : '') + (st.ride ? TXT.ride + st.ride : '') : TXT.away + NAMES[st.level];
      tip += here ? TXT.tipStop : !st.got || st.err ? TXT.tipWait : TXT.tipAll;
    } else tip += TXT.tipKeep;
    if (text.textContent !== t) text.textContent = t;
    if (btn.title !== tip) btn.title = tip;
    btn.setAttribute('aria-pressed', follow.on);
    btn.classList.toggle('jeu', !!st.got);
    btn.classList.toggle('attente', follow.on && !st.got && !st.err);
    if (bCone) bCone.setAttribute('aria-pressed', st.cone);
    if (bTurn) bTurn.setAttribute('aria-pressed', st.mode === 'tourne');
    if (bMirror) bMirror.setAttribute('aria-pressed', st.mode === 'miroir');
    if (bEnts) bEnts.setAttribute('aria-pressed', en.on);
  }

  async function poll() {
    let wait;
    try {
      const r = await fetch('suivi.json', { cache: 'no-store' });
      if (!r.ok) throw new Error(r.status);
      const j = await r.json();
      st.err = false; st.game = !!j.jeu;
      st.got = j.link ? j : null;
      wait = st.got ? (follow.on && st.mode ? 33 : 50) : follow.on ? 1000 : 3000;
    } catch (e) { st.err = true; st.game = false; st.got = null; wait = 5000; }
    if (st.got) st.level = levelOf(st.got, st.level);
    // Link est à un niveau que cette carte ne montre pas (les Profondeurs depuis la carte de la Surface…) : on passe à la
    // vue « Tout », qui les montre tous, et le suivi y reprend tout seul
    if (follow.on && st.got && !shows(st.level)) {
      try { sessionStorage.setItem(RESUME, '1'); } catch (e) { /* stockage indisponible */ }
      location.href = location.pathname + '?carte=tout';
      return;
    }
    refresh();
    if (st.got || st.pos) dirty = true;
    setTimeout(poll, wait);
  }

  // La vue miroir a pris la main sur la caméra de la carte : on lui rend la vue d'avant.
  function leaveMirror() {
    if (!follow.view) return;
    follow.view = null;
    if (st.kept) { cam.dist = st.kept.dist; cam.pitch = st.kept.pitch; st.kept = null; }
    clampCam();
  }
  function start() {
    if (follow.on) return;
    follow.on = true; st.sent = null; st.locked = false;
    st.zoom = cam.dist > FOLLOW_DIST * 1.5 ? FOLLOW_DIST : 0;
    window.dispatchEvent(new Event('carte:manuel'));      // arrête un trajet ou une orbite en cours
    refresh(); dirty = true;
  }
  function stop() {
    if (!follow.on) return;
    follow.on = false; follow.alt = null; st.zoom = 0; st.locked = false; st.sent = null;
    leaveMirror();
    refresh(); dirty = true;
  }
  function setMode(m) {
    if (st.mode === m) return;
    st.mode = m; st.sent = null;
    if (m !== 'miroir') leaveMirror();
    save(); refresh(); dirty = true;
  }
  window.followStop = stop;
  btn.addEventListener('click', () => { if (follow.on) stop(); else start(); });
  if (bCone) bCone.addEventListener('click', () => { st.cone = !st.cone; save(); refresh(); dirty = true; });
  if (bTurn) bTurn.addEventListener('click', () => { const on = st.mode !== 'tourne'; setMode(on ? 'tourne' : ''); if (on) start(); });
  if (bMirror) bMirror.addEventListener('click', () => { const on = st.mode !== 'miroir'; setMode(on ? 'miroir' : ''); if (on) start(); });
  // Reprendre la main arrête le suivi : touches de déplacement, vue d'ensemble (glisser la carte : voir followTick).
  window.addEventListener('keydown', e => {
    if (!follow.on || e.ctrlKey || e.metaKey || e.altKey) return;
    const t = e.target;
    if (t && t.tagName && (t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || (t.tagName === 'INPUT' && t.type !== 'checkbox' && t.type !== 'radio'))) return;
    if (/^(Key[WASD]|Arrow(Up|Down|Left|Right))$/.test(e.code) || e.code === 'Escape') stop();
  });
  window.addEventListener('carte:accueil', stop);
  canvas.addEventListener('wheel', () => { st.zoom = 0; }, { passive: true });      // la molette garde la main sur le zoom
  // remettre le nord en haut, c'est ne plus vouloir que la carte tourne avec le jeu
  { const c = document.getElementById('compass'); if (c) c.addEventListener('click', () => { if (st.mode === 'tourne') setMode(''); }); }

  const ease = (a, b, k) => { let moved = false; for (let i = 0; i < 3; i++) { const d = b[i] - a[i]; if (Math.abs(d) < 0.004) a[i] = b[i]; else { a[i] += d * k; moved = true; } } return moved; };

  // ───── Entités du jeu en direct ─────
  // serveur.exe donne à l'adresse entites.json tous les ennemis, animaux, personnages, Korogus et objets que le jeu a
  // chargés autour de Link : [sorte, nom interne, numéro, x, altitude, z]. Ils sont dessinés sur un calque posé sur la
  // carte, refait quand la vue change et quand ils bougent, sans refaire l'image de la carte. De près chacun porte
  // l'icône que le jeu lui donne (data/acteurs/, tools/icones.exe), cerclée de la couleur de sa sorte ; de loin, ou s'il
  // n'a pas d'icône (la plupart des personnages, les Korogus), un petit signe de cette couleur.
  const bEnts = document.getElementById('fEnts');
  const cv = document.createElement('canvas'); cv.id = 'ents'; layer.insertBefore(cv, layer.firstChild);
  const cx = cv.getContext('2d');
  // second calque, par-dessus les repères : les dragons, qu'aucun nom de lieu ne doit recouvrir
  const cvTop = document.createElement('canvas'); cvTop.id = 'entsTop'; layer.appendChild(cvTop);
  const cxTop = cvTop.getContext('2d');
  // rang : ordre de dessin et priorité des noms ; nom : zoom (pixels par mètre) à partir duquel le nom est écrit
  const KINDS = {
    e: { rang: 4, col: '#ff6a5c', mot: t('ennemi'), nom: 0.9 },
    k: { rang: 3, col: '#c8f062', mot: t('Korogu'), nom: 0.9 },
    n: { rang: 2, col: '#6ab8ff', mot: t('personnage'), nom: 0.9 },
    o: { rang: 1, col: '#ffa64d', mot: t('objet'), nom: 1.8 },
    a: { rang: 0, col: '#5ad695', mot: t('animal'), nom: 2.6 },
    d: { rang: 5, col: '#f6f0dc', mot: t('dragon'), nom: 0 }      // les quatre dragons : voir « Dragons » plus bas
  };
  const colOf = o => o.col || KINDS[o.cat].col;
  const GENERIC = { e: t('Ennemi'), k: t('Korogu'), n: t('Personnage'), o: t('Objet'), a: t('Animal') };
  const PREFIX = [['GameRomHorse', t('Cheval')], ['Animal_Fish', t('Poisson')], ['Item_Mushroom', t('Champignon')], ['Item_CookSet', t('Marmite')], ['TBox', t('Coffre')],
    ['Enemy_Bee', t("Essaim d'abeilles")], ['Npc_Korogu', t('Korogu')], ['Weapon_Sword', t('Épée')], ['Weapon_Lsword', t('Épée à deux mains')], ['Weapon_Spear', t('Lance')], ['Weapon_Bow', t('Arc')], ['Weapon_Shield', t('Bouclier')], ['Weapon_', t('Arme')]];
  // Familles du filtre : [clé, nom, sorte (pour le signe et la couleur), sous-famille ?]. Animaux et objets sont
  // partagés d'après le début du nom interne (groupOf).
  const GROUPS = [['d', t('Dragons'), 'd'], ['e', t('Ennemis'), 'e'], ['n', t('Personnages'), 'n'], ['k', t('Korogus cachés'), 'k'], ['q', t('Korogus à emmener'), 'k', 1],
    ['a', t('Animaux'), 'a'], ['i', t('Insectes et petites bêtes'), 'a', 1], ['p', t('Poissons'), 'a', 1],
    ['o', t('Matériaux et nourriture'), 'o'], ['f', t('Étoiles filantes'), 'o', 1], ['s', t('Esprits'), 'o', 1], ['w', t('Armes'), 'o', 1], ['c', t('Coffres'), 'o', 1]];
  // Étoile filante : l'acteur qui tombe (FldObj_ShootingStar), puis le fragment d'étoile posé au sol, qui brille jusqu'à
  // ce qu'on le ramasse. Toutes deux ont leur faisceau (drawBeams) et ne sont pas soumises à la distance d'apparition.
  const STAR = { FldObj_ShootingStar: 1, Item_Ore_J: 1 };
  const groupOf = (cat, name) => cat === 'a' ? (name.startsWith('Animal_Insect') ? 'i' : name.startsWith('Animal_Fish') ? 'p' : 'a')
    : cat === 'o' ? (STAR[name] ? 'f' : name.startsWith('Weapon_') ? 'w' : name.startsWith('TBox') ? 'c' : name.startsWith('MinusRupee') ? 's' : 'o')
    : cat === 'k' && carryKind(name) ? 'q' : cat;      // Korogus à emmener (et leur ami qui attend) : à part des Korogus cachés
  const norm = t => t.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase().trim();      // sans accents ni majuscules
  const ICON_PPM = 1.8, ICON_MAX = 13, ICON_OVER = 21;      // zoom à partir duquel l'icône du jeu remplace le signe ; son rayon au plus près, et survolée
  // icons : acteur -> sorte d'image (data/acteurs.json) ; imgs : images chargées ; sprites : pastilles rondes toutes prêtes
  const en = { on: true, map: new Map(), names: null, icons: null, imgs: new Map(), sprites: new Map(), hide: new Set(), text: '', asked: false, redraw: false, blank: true, mouse: null, hover: 0, hits: [] };
  try {
    en.on = localStorage.getItem('carte3d.suivi.entites') !== '0';
    en.fade = localStorage.getItem('carte3d.suivi.estompe') !== '0';      // bulles estompées selon l'étage (voir drawEnts)
    en.beams = localStorage.getItem('carte3d.suivi.faisceaux') !== '0';      // faisceaux de lumière des balises et des étoiles filantes (drawBeams)
    en.labels = localStorage.getItem('carte3d.suivi.noms') !== '0';      // noms écrits sous les icônes (sinon : seulement celui de l'entité survolée)
    for (const k of (localStorage.getItem('carte3d.suivi.filtre') || '').split(',')) if (GROUPS.some(g => g[0] === k)) en.hide.add(k);
  } catch (e) { /* stockage indisponible */ }
  // Nom de l'entité prêt à être comparé au texte du filtre ; null tant que les noms ne sont pas chargés.
  function keyOf(o) {
    if (o.label === null) { if (!en.names) return null; o.label = labelOf(o.name, o.cat); }
    if (o.key === null) o.key = norm(o.label);
    return o.key;
  }
  const textHides = o => { if (!en.text) return false; const k = keyOf(o); return k !== null && !k.includes(en.text); };
  // Distance d'apparition (curseur du filtre) : au-delà, à plat sur la carte, une entité n'est pas montrée. Les esprits et
  // les fruits sur pied viennent jusqu'à ~700 m de Link ; DIST_MAX = pas de limite. Les dragons n'y sont pas soumis.
  const DIST_MIN = 50, DIST_MAX = 750, DIST_STEP = 25;
  en.dist = DIST_MAX;
  try { const d = +localStorage.getItem('carte3d.suivi.distance'); if (d >= DIST_MIN && d < DIST_MAX) en.dist = d; } catch (e) { /* stockage indisponible */ }
  const farHides = o => !STAR[o.name] && en.dist < DIST_MAX && !!st.got && Math.hypot(o.tx - st.got.x, o.tz - st.got.z) > en.dist;

  // Noms que le jeu ne distingue pas : les deux Korogus d'une paire à réunir s'y appellent tous deux « Korogu ».
  const OWN = { KorokCarryPassenger_Pair: t('Korogu à emmener'), KorokCarry_Destination: t('Korogu qui attend son ami'), FldObj_ShootingStar: t('Étoile filante') };
  // ───── Korogus à emmener : accordés à la partie ─────
  // Une fois le Korogu amené à son ami, le jeu garde quand même son acteur au point de départ, sans le montrer : la carte
  // l'affichait donc toujours « à emmener ». data/korogus.json (tools/korogus.exe) donne pour chacune des 100 paires le
  // gardien de son état, le point de départ et l'ami ; l'état vient du repère du gardien (reperes.js, st === 2 : fait).
  // Paire réunie : le Korogu resté au départ n'est plus montré, l'ami s'appelle « Korogus réunis » (et disparaît quand
  // le panneau Repères ne montre que ce qui reste à faire).
  const kc = { pairs: null };
  const carryKind = name => name.startsWith('KorokCarryPassenger') ? 1 : name.startsWith('KorokCarry_Destination') ? 2 : 0;
  function carryDone(o) {
    if (!kc.pairs) return false;
    if (o.pair === undefined) {      // sa paire : celle dont le départ (ou l'ami) est là où on le voit pour la première fois
      const i = o.carry === 2 ? 4 : 1;
      o.pair = kc.pairs.find(p => Math.hypot(p[i] - o.tx, p[i + 1] - o.ty, p[i + 2] - o.tz) < 6) || null;
    }
    const p = o.pair;
    if (!p) return false;
    if (!p.mark) { const all = window.__map && window.__map.marks; p.mark = all ? all.find(k => k.id === 'KorokCarryProgress.' + p[0]) : null; }
    return !!p.mark && p.mark.st === 2;
  }
  // Faut-il taire ce Korogu ? Oui s'il est l'acteur resté au départ d'une paire réunie, ou une paire réunie quand seul
  // ce qui reste à faire est montré. Tient aussi son nom à jour.
  function carryHidden(o) {
    const done = carryDone(o);
    if (done !== o.wasDone) { o.wasDone = done; o.label = done ? t('Korogus réunis') : null; o.key = null; }
    if (!done) return false;
    const p = o.pair;
    if (o.carry === 1 && Math.hypot(p[1] - o.tx, p[2] - o.ty, p[3] - o.tz) < 6) return true;
    return !!(window.__map && window.__map.progression && window.__map.progression() === 'todo');
  }

  // Nom français d'un acteur (data/noms.json, tiré des textes du jeu) ; à défaut celui de sa famille, puis de sa sorte.
  function labelOf(name, cat) {
    if (OWN[name]) return OWN[name];
    let n = name;
    while (n) {
      if (en.names[n]) return en.names[n];
      const t = n.replace(/(_[A-Za-z0-9]+|\d+[A-Z]?)$/, '');
      if (t === n) break;
      n = t;
    }
    const got = /^Item_([A-Za-z]+)_(.+)$/.exec(name);      // nom de l'objet ramassé : Item_Mushroom_K -> Item_MushroomGet_K (Champi lumos)
    if (got && en.names['Item_' + got[1] + 'Get_' + got[2]]) return en.names['Item_' + got[1] + 'Get_' + got[2]];
    for (const [p, l] of PREFIX) if (name.startsWith(p)) return l;
    return GENERIC[cat];
  }
  // Icône d'un acteur : la sienne, sinon celle de sa famille (GameRomHorse21 -> GameRomHorse) ; un poisson vivant prend
  // celle du poisson pêché. Rend le nom du fichier dans data/acteurs/, ou null.
  function iconKey(name) {
    let n = name === 'FldObj_ShootingStar' ? 'Item_Ore_J' : name;      // l'étoile qui tombe prend l'icône du fragment d'étoile
    const fish = /^Animal_Fish_([A-Z]+)$/.exec(name);
    if (fish && en.icons['Item_FishGet_' + fish[1]]) return 'Item_FishGet_' + fish[1];
    while (n) {
      if (en.icons[n]) return n;
      const t = n.replace(/(_[A-Za-z0-9]+|\d+[A-Z]?)$/, '');
      if (t === n) break;
      n = t;
    }
    // Pas d'icône à son nom : celle de l'objet ramassé (Item_Mushroom_K -> Item_MushroomGet_K), sinon celle d'un proche de
    // la même famille, de même rang s'il existe, sinon le nom le plus court (Animal_Kokko_C -> Animal_Kokko_A,
    // Enemy_Chuchu_Middle -> Enemy_Chuchu_Junior).
    // Pas pour les personnages : chacun a son portrait, celui d'un autre serait faux.
    const got = /^Item_([A-Za-z]+)_(.+)$/.exec(name);
    if (got && en.icons['Item_' + got[1] + 'Get_' + got[2]]) return 'Item_' + got[1] + 'Get_' + got[2];
    if (name.startsWith('Npc_')) return null;
    if (!en.near) en.near = new Map();
    const tail = name.slice(name.lastIndexOf('_'));      // même rang d'abord : Enemy_Horablin_Guard_Junior -> Enemy_Horablin_Junior
    for (n = name.replace(/(_[A-Za-z0-9]+|\d+[A-Z]?)$/, ''); n.includes('_'); ) {
      if (en.icons[n + tail]) return n + tail;
      if (!en.near.has(n)) { let best = null; for (const k in en.icons) if (k.startsWith(n + '_') && (!best || k.length < best.length)) best = k; en.near.set(n, best); }
      if (en.near.get(n)) return en.near.get(n);
      const t = n.replace(/(_[A-Za-z0-9]+|\d+[A-Z]?)$/, '');
      if (t === n) break;
      n = t;
    }
    // nom composé : la plus longue icône dont il commence par le nom (Item_CookSetOnFire -> Item_CookSet)
    const pre = '^' + name;
    if (!en.near.has(pre)) {
      let best = null;
      for (const k in en.icons) if (k.includes('_') && name.startsWith(k) && /^[A-Z_\d]/.test(name.slice(k.length)) && (!best || k.length > best.length)) best = k;
      en.near.set(pre, best);
    }
    return en.near.get(pre);
  }
  // Pastille ronde de l'entité : l'icône du jeu dans un disque, cerclée de la couleur de sa sorte. Faite une fois par
  // icône et par sorte, puis seulement recopiée à chaque dessin. null tant que l'image n'est pas chargée, ou sans icône.
  function spriteOf(o) {
    if (o.ikey === undefined) o.ikey = iconKey(o.name);
    if (!o.ikey) return null;
    const id = o.ikey + '|' + o.cat;
    let s = en.sprites.get(id);
    if (s) return s;
    let im = en.imgs.get(o.ikey);
    if (!im) {
      im = { img: new Image(), ok: false };
      im.img.onload = () => { im.ok = true; en.redraw = true; };
      im.img.src = 'data/acteurs/' + o.ikey + '.png';
      en.imgs.set(o.ikey, im);
    }
    if (!im.ok) return null;
    s = document.createElement('canvas'); s.width = s.height = 80;
    const g = s.getContext('2d'), photo = !en.icons || en.icons[o.ikey] !== 'i';      // photo de l'encyclopédie ou portrait : remplit le disque
    g.imageSmoothingQuality = 'high';
    g.beginPath(); g.arc(40, 40, 35, 0, 2 * Math.PI);
    g.fillStyle = 'rgba(14, 24, 22, .86)'; g.fill();
    g.save(); g.clip();
    if (photo) g.drawImage(im.img, 5, 5, 70, 70); else g.drawImage(im.img, 9, 9, 62, 62);
    g.restore();
    g.lineWidth = 5; g.strokeStyle = colOf(o); g.stroke();
    g.beginPath(); g.arc(40, 40, 38.6, 0, 2 * Math.PI); g.lineWidth = 1.6; g.strokeStyle = 'rgba(8, 14, 13, .9)'; g.stroke();
    en.sprites.set(id, s);
    return s;
  }
  async function pollEnts() {
    let wait = 300;
    if (en.on && st.got) {
      if (!en.asked) {
        en.asked = true;
        fetch('data/noms.json').then(r => r.ok ? r.json() : {}).catch(() => ({})).then(j => { en.names = j; for (const o of en.map.values()) { o.label = null; o.key = null; } en.redraw = true; });
        fetch('data/korogus.json').then(r => r.ok ? r.json() : {}).catch(() => ({})).then(j => { kc.pairs = j.paires || []; en.redraw = true; });
        fetch('data/acteurs.json').then(r => r.ok ? r.json() : {}).catch(() => ({})).then(j => { en.icons = j; for (const o of en.map.values()) o.ikey = undefined; en.redraw = true; });
      }
      try {
        const r = await fetch('entites.json', { cache: 'no-store' });
        if (!r.ok) throw new Error(r.status);
        const j = await r.json(), seen = new Set();
        for (const [cat, name, id, x, y, z] of j.e) {
          if (!KINDS[cat]) continue;
          seen.add(id);
          let o = en.map.get(id);
          if (!o || o.name !== name) { o = { id, name, cat, grp: groupOf(cat, name), label: null, key: null, ikey: undefined, x, y, z, tx: x, ty: y, tz: z, carry: carryKind(name) }; en.map.set(id, o); }
          else if (Math.hypot(x - o.x, y - o.y, z - o.z) > 60) { o.x = o.tx = x; o.y = o.ty = y; o.z = o.tz = z; }      // réapparu ailleurs
          else { o.tx = x; o.ty = y; o.tz = z; }
          o.cat = cat;
        }
        for (const id of [...en.map.keys()]) if (!seen.has(id)) en.map.delete(id);
        en.redraw = true; wait = 200;
        counts();
      } catch (e) { wait = 2000; }
    } else if (en.map.size) { en.map.clear(); en.redraw = true; counts(); }
    setTimeout(pollEnts, wait);
  }
  // Rapproche chaque entité de sa dernière position lue, et refait le calque si l'image de la carte, elle, ne bouge pas.
  function entTick(dt) {
    let moved = en.redraw;
    const k = 1 - Math.exp(-dt / 0.12);
    for (const o of en.map.values()) {
      const dx = o.tx - o.x, dy = o.ty - o.y, dz = o.tz - o.z;
      if (dx === 0 && dy === 0 && dz === 0) continue;
      if (Math.abs(dx) + Math.abs(dy) + Math.abs(dz) < 0.02) { o.x = o.tx; o.y = o.ty; o.z = o.tz; }
      else { o.x += dx * k; o.y += dy * k; o.z += dz * k; }
      moved = true;
    }
    if (!moved) return;
    if (typeof questMove === 'function') questMove();      // donneurs de quêtes suivis en direct (reperes.js)
    if (dirty) en.redraw = true; else drawEnts();      // image refaite à cette passe : drawLink s'en charge après elle
  }
  function pick() {
    let over = null, best = 1e9;
    if (en.mouse) for (const t of en.hits) { const d = Math.hypot(t.sx - en.mouse[0], t.sy - en.mouse[1]); if (d < Math.max(9, t.rad + 4) && d < best) { best = d; over = t; } }
    return over;
  }
  // Les donneurs de quête sont dans les Repères (reperes.js, 2026-12-08), plus dans les entités.
  window.__ents = en;      // pour regarder depuis la console

  // ───── Faisceaux de lumière : balises posées par le joueur et étoiles filantes ─────
  // Comme dans le jeu, une colonne de lumière qui se voit de partout : un trait vertical de BEAM_H m (exagération du
  // relief comprise) posé sur l'objet, dessiné sur le calque des entités, par-dessus le relief. Balises : celles que
  // reperes.js a lues (repères 'pin' de la carte affichée, couleur d'après leur icône pin-1..6), seulement la case
  // « Faisceaux de lumière » ; étoiles : les entités FldObj_ShootingStar et Item_Ore_J (fragment au sol), famille « Étoiles filantes ».
  const BEAM_H = 900;
  const PIN_COL = ['', '#ff5a3c', '#3f7dff', '#ffd23c', '#4fdc5a', '#e56ee8', '#6fe6ff'];      // rouge, bleue, jaune, verte, violette (rose), bleu clair
  const STAR_COL = '#e6f56a';
  function beamList(show) {
    const out = [];
    // point choisi par « Aller ici et orbiter » (reperes.js) : faisceau blanc passager, qui s'éteint en fin de délai ; il ne
    // dépend pas de la case « Faisceaux de lumière ». wy = altitude déjà en unités de la carte.
    const ob = window.__orbitBeam, left = ob ? ob.until - performance.now() : 0;
    if (left > 0) {
      // Faisceau passager du point d'orbite, avec une onde sur le sol (ring : rayon et opacité de 0 à 1).
      // Entrée, le miroir de la sortie : l'onde se resserre sur le
      // pied en une demi-seconde, puis le faisceau s'en élève en 0,6 s.
      const age = performance.now() - (ob.from || 0), t = Math.max(0, Math.min(1, (age - 500) / 600)), e = 1 - (1 - t) * (1 - t);
      // Sortie :
      // le sommet tombe jusqu'au sol en accélérant (de 1,1 s à 0,5 s de la fin) ; à l'instant où il le touche, l'onde part
      // du pied et s'élargit en s'effaçant (les 0,5 dernière seconde).
      const ki = age / 500, ko = 1 - left / 500;
      const ring = ki < 1 ? { r: 1 - ki * ki, a: ki } : ko > 0 ? { r: 1 - (1 - ko) * (1 - ko), a: 1 - ko } : null;
      const r = Math.max(0, Math.min(1, (left - 500) / 600)), down = 1 - (1 - r) * (1 - r);
      out.push({ x: ob.x, wy: ob.y, z: ob.z, col: '#ffffff', star: false, a: Math.min(1, t * 4), grow: Math.max(0.001, e * down), wk: 1 + 1.6 * (1 - e), ring, foot: Math.min(1, ki, left / 500) });
    }
    if (en.beams === false) return out;
    const marks = window.__map && window.__map.marks;
    if (marks) for (const k of marks) if (k.cat === 'pin') {
      const t = +String(k.icon || '').replace('pin-', '');
      out.push({ x: k.x, y: k.y, z: k.z, col: PIN_COL[t] || PIN_COL[1], star: false });
    }
    if (show && !en.hide.has('o') && !en.hide.has('f')) for (const o of en.map.values()) if (STAR[o.name] && !textHides(o)) out.push({ x: o.x, y: o.y, z: o.z, col: STAR_COL, star: true });
    return out;
  }
  function drawBeams(list, m, w, h) {
    const scr = (x, y, z, cw) => lensXY(((m[0] * x + m[4] * y + m[8] * z + m[12]) / cw * 0.5 + 0.5) * w, (0.5 - (m[1] * x + m[5] * y + m[9] * z + m[13]) / cw * 0.5) * h);
    cx.save();
    cx.lineCap = 'round';
    for (const b of list) {
      let y0 = b.wy !== undefined ? b.wy : worldY(b.y), y1 = y0 + BEAM_H * ui.exag;
      if (b.grow !== undefined) y1 = y0 + (y1 - y0) * b.grow;
      const ba = b.a === undefined ? 1 : b.a;
      // coupé là où il passe derrière la caméra (cw linéaire le long du trait)
      let c0 = m[3] * b.x + m[7] * y0 + m[11] * b.z + m[15], c1 = m[3] * b.x + m[7] * y1 + m[11] * b.z + m[15];
      if (c0 < 0.5 && c1 < 0.5) continue;
      if (c0 < 0.5) { y0 += (y1 - y0) * (0.5 - c0) / (c1 - c0); c0 = 0.5; }
      else if (c1 < 0.5) { y1 = y0 + (y1 - y0) * (c0 - 0.5) / (c0 - c1); c1 = 0.5; }
      const p0 = scr(b.x, y0, b.z, c0), p1 = scr(b.x, y1, b.z, c1);
      if (!p0 || !p1 || p0[2] !== p1[2]) continue;
      if (Math.max(p0[0], p1[0]) < -20 || Math.min(p0[0], p1[0]) > w + 20 || Math.max(p0[1], p1[1]) < -20 || Math.min(p0[1], p1[1]) > h + 20) continue;
      const ppm = h / (2 * V.tanY * c0) * p0[2], wd = Math.max(1.4, Math.min(7, ppm * 2.2)) * (b.wk === undefined ? 1 : b.wk);      // largeur : ~2 m, au moins un trait fin
      const g = cx.createLinearGradient(p0[0], p0[1], p1[0], p1[1]);
      g.addColorStop(0, b.col); g.addColorStop(0.6, b.col + '99'); g.addColorStop(1, b.col + '00');
      cx.strokeStyle = g;
      cx.setLineDash(b.star ? [wd * 2.5, wd * 2] : []);
      if (b.ring) {      // onde sur le sol : un anneau à plat, qui s'élargit (entrée) ou se resserre (sortie)
        const R = 4 + Math.max(28, Math.min(140, ppm * 66)) * b.ring.r, sq = Math.max(0.25, Math.sin(cam.pitch)), ra = b.ring.a;
        cx.setLineDash([]);
        cx.globalAlpha = ra * 0.3; cx.strokeStyle = '#000000'; cx.lineWidth = Math.max(3, wd * (1.2 + ra));
        cx.beginPath(); cx.ellipse(p0[0], p0[1], R, R * sq, 0, 0, 2 * Math.PI); cx.stroke();
        cx.globalAlpha = ra * 0.95; cx.strokeStyle = b.col; cx.lineWidth = Math.max(1.5, wd * (0.6 + ra));
        cx.beginPath(); cx.ellipse(p0[0], p0[1], R, R * sq, 0, 0, 2 * Math.PI); cx.stroke();
        cx.strokeStyle = g;
      }
      const full = b.grow === undefined || b.grow > 0.003, foot = b.foot === undefined ? 1 : b.foot;
      cx.globalAlpha = 0.28 * ba; cx.lineWidth = wd * 3.2;      // halo
      if (full) { cx.beginPath(); cx.moveTo(p0[0], p0[1]); cx.lineTo(p1[0], p1[1]); cx.stroke(); }
      cx.globalAlpha = 0.95 * ba; cx.lineWidth = wd;
      if (full) { cx.beginPath(); cx.moveTo(p0[0], p0[1]); cx.lineTo(p1[0], p1[1]); cx.stroke(); }
      if (!b.star) { cx.globalAlpha = 0.5 * ba * foot; cx.fillStyle = b.col; cx.beginPath(); cx.ellipse(p0[0], p0[1], wd * 2.4, wd * 1.1, 0, 0, 2 * Math.PI); cx.fill(); }      // halo au pied
    }
    cx.restore();
  }
  function drawEnts() {
    en.redraw = false;
    const show = en.on && en.map.size && st.got && shows(st.level);
    const showDr = en.on && dr.map.size > 0 && !en.hide.has('d');
    const beams = beamList(show), showB = beams.length > 0;
    if (!show && !showDr && !showB && en.blank) return;
    const w = canvas.clientWidth, h = canvas.clientHeight, dpr = Math.min(2, window.devicePixelRatio || 1);
    if (cv.width !== Math.round(w * dpr) || cv.height !== Math.round(h * dpr)) { cv.width = Math.round(w * dpr); cv.height = Math.round(h * dpr); }
    cx.setTransform(dpr, 0, 0, dpr, 0, 0);
    cx.clearRect(0, 0, w, h);
    if (cvTop.width !== cv.width || cvTop.height !== cv.height) { cvTop.width = cv.width; cvTop.height = cv.height; }
    cxTop.setTransform(dpr, 0, 0, dpr, 0, 0);
    cxTop.clearRect(0, 0, w, h);
    en.hits.length = 0; en.blank = !show && !showDr && !showB;
    if (en.blank) { en.hover = 0; return; }
    const m = V.vp, hits = en.hits;
    if (showB) drawBeams(beams, m, w, h);      // sous les icônes
    // Estompage selon l'étage (case du panneau du filtre) : une entité nettement plus haut ou plus bas que Link, ou de
    // l'autre côté du sol (dans une grotte quand il est dehors, dehors quand il est dans une grotte), est dessinée plus
    // transparente. Pleine à moins de FADE_FLAT m de dénivelé, FADE_MIN au-delà de FADE_FULL m ; pas les dragons.
    const lk = en.fade !== false && st.got && st.pos ? st.pos : null;
    const below = o => {      // sous le relief de la Surface ? (gardé tant que l'entité et le relief ne bougent pas)
      if (o.y <= DEEP_Y) return false;
      if (o.ux !== o.x || o.uz !== o.z || o.uy !== o.y || o.urev !== terrainRev) {
        o.ux = o.x; o.uz = o.z; o.uy = o.y; o.urev = terrainRev;
        try { o.und = onGround(() => groundHeight(o.x, o.z)) * ui.exag - worldY(o.y) > 4; } catch (e) { o.und = false; }
      }
      return o.und;
    };
    const lkUnder = lk ? below(lk) : false;
    const fadeOf = o => {
      if (!lk || o.dragon) return 1;
      const dy = Math.abs(o.y - lk.y);
      const a = dy <= FADE_FLAT ? 1 : Math.max(FADE_MIN, 1 - (dy - FADE_FLAT) / (FADE_FULL - FADE_FLAT) * (1 - FADE_MIN));
      return below(o) !== lkUnder ? Math.min(a, FADE_SIDE) : a;
    };
    // l'étage, pour la petite flèche au coin de l'icône : 1 = au-dessus de Link, -1 = au-dessous, 0 = le sien
    const dirOf = o => {
      if (!lk || o.dragon) return 0;
      const dy = o.y - lk.y;
      return dy > FADE_FLAT ? 1 : dy < -FADE_FLAT ? -1 : below(o) !== lkUnder ? (lkUnder ? 1 : -1) : 0;
    };
    const place = o => {
      if (en.hide.has(o.grp) || (o.carry && carryHidden(o)) || textHides(o) || (!o.dragon && farHides(o))) return;      // écartée par le filtre, ou Korogu déjà amené
      if (window.questEnts && questEnts.has(o.id)) return;      // donneur de quêtes : son repère le suit (reperes.js), pas de doublon
      // un dragon : là où sa tête est dessinée (elle glisse entre deux lectures du jeu, voir dragons.js), pas la dernière lecture
      const hd = o.dragon && typeof dragons3d === 'object' && dragons3d.head ? dragons3d.head(o.name) : null, ox = hd ? hd[0] : o.x, oz = hd ? hd[2] : o.z;
      const y = (hd ? hd[1] : worldY(o.y)) + 0.6, cw = m[3] * ox + m[7] * y + m[11] * oz + m[15];
      if (cw <= 0.5) return;
      const lp = lensXY(((m[0] * ox + m[4] * y + m[8] * oz + m[12]) / cw * 0.5 + 0.5) * w, (0.5 - (m[1] * ox + m[5] * y + m[9] * oz + m[13]) / cw * 0.5) * h);
      if (!lp) return;      // sous la loupe du suivi, hors de ce qu'elle montre
      const sx = lp[0], sy = lp[1];
      if (sx < -20 || sx > w + 20 || sy < -20 || sy > h + 20) return;
      const ppm = h / (2 * V.tanY * cw) * lp[2];      // pixels par mètre à cette distance (grossis dans la loupe)
      // de près, l'icône du jeu ; de loin (ou sans icône), le signe de sa sorte. rad : le rayon de ce qui est dessiné
      const t = { o, sx, sy, cw, ppm, r: Math.max(2, Math.min(5, 1.6 + ppm * 1.4)), sp: null, rad: 0, ang: null, foot: null, hgt: null, a: fadeOf(o), dir: dirOf(o) };
      // hauteur du dragon au-dessus du sol, à l'aplomb de sa tête ; dans les Profondeurs, au-dessus de leur sol à elles
      if (o.dragon && dr.height) try {
        const g = o.y <= DEEP_Y && typeof inDeep === 'function' && typeof DEEP === 'object' && DEEP ? inDeep(() => groundHeight(ox, oz)) : groundHeight(ox, oz);
        const hm = (y - 0.6) / ui.exag - g;
        if (isFinite(hm) && hm > -5 && hm < 5000) t.hgt = Math.max(0, hm);      // sous le sol de la Surface sans être aux Profondeurs (il plonge dans un abîme) : rien
      } catch (e) { /* relief pas encore chargé */ }
      // son modèle est dans la scène (dragons.js) : dès qu'il y fait DRAGON_PX pixels de long, il ne reste que son nom à écrire
      if (o.dragon && typeof dragons3d === 'object' && dragons3d.ready(o.name) && ppm * DRAGON_LEN >= DRAGON_PX) { t.model = true; t.r = 5; t.rad = 10; }
      else if (o.dragon) {
        // de loin (ou modèle pas encore chargé), le modèle ne se voit pas : un dragon se repère de partout : son portrait à toute distance, et une pointe du côté où il va
        t.r = 5; t.sp = spriteOf(o); t.rad = t.sp ? ICON_MAX : t.r;
        const bx = ox + o.dx * 40, by = y + o.dy * 40 * ui.exag, bz = oz + o.dz * 40, bw = m[3] * bx + m[7] * by + m[11] * bz + m[15];
        if (bw > 0.5 && Math.hypot(o.dx, o.dy, o.dz) > 0.5) {
          const ex = ((m[0] * bx + m[4] * by + m[8] * bz + m[12]) / bw - (m[0] * ox + m[4] * y + m[8] * oz + m[12]) / cw) * w, ey = -((m[1] * bx + m[5] * by + m[9] * bz + m[13]) / bw - (m[1] * ox + m[5] * y + m[9] * oz + m[13]) / cw) * h;
          if (Math.hypot(ex, ey) > 0.05) t.ang = Math.atan2(ey, ex);
        }
        // au-dessus du sol : le point du relief à son aplomb, pour le trait qui dit où il est (pas dans les Profondeurs)
        if (o.y > DEEP_Y) try {
          const gy = groundHeight(ox, oz) * ui.exag, gw = m[3] * ox + m[7] * gy + m[11] * oz + m[15];
          if (y - gy > 20 * ui.exag && gw > 0.5) {
            const fp = lensXY(((m[0] * ox + m[4] * gy + m[8] * oz + m[12]) / gw * 0.5 + 0.5) * w, (0.5 - (m[1] * ox + m[5] * gy + m[9] * oz + m[13]) / gw * 0.5) * h);
            if (fp && lp[2] === fp[2]) t.foot = fp;
          }
        } catch (e) { /* relief pas encore chargé */ }
      } else {
        if (en.icons && ppm >= ICON_PPM) t.sp = spriteOf(o);
        t.rad = t.sp ? Math.min(ICON_MAX, 4 + ppm * 2.2) * (o.cat === 'a' ? 0.85 : 1) : t.r;
      }
      hits.push(t);
    };
    if (show) for (const o of en.map.values()) if (!(DRAGONS[o.name] && dr.map.has(o.name))) place(o);      // le dragon chargé près de Link est déjà dessiné comme dragon
    if (showDr) for (const o of dr.map.values()) if (!dr.hideD.has(o.name) && shows(levelOf(o, null))) place(o);
    hits.sort((a, b) => KINDS[a.o.cat].rang - KINDS[b.o.cat].rang || b.cw - a.cw);
    const over = pick();      // l'entité sous la souris
    en.hover = over ? over.o.id : 0;
    if (over && !over.model && (en.icons || over.o.dragon)) { const s = spriteOf(over.o); if (s) { over.sp = s; over.rad = ICON_OVER; } }      // survolée : son icône en grand, même de loin
    syncRails();      // le dragon survolé a peut-être changé
    cx.imageSmoothingQuality = 'high';
    cx.lineWidth = 1.2; cx.strokeStyle = 'rgba(8, 14, 13, .9)'; cx.lineJoin = 'round';
    for (const t of hits) {
      const { sx, sy } = t, r = t === over ? t.r + 1.5 : t.r, c = t.o.cat;
      if (t.o.dragon) continue;      // dessiné sur le calque du dessus (drawDragons)
      cx.globalAlpha = t === over ? 1 : t.a;
      if (t.sp) { if (t !== over) cx.drawImage(t.sp, sx - t.rad, sy - t.rad, 2 * t.rad, 2 * t.rad); continue; }
      cx.fillStyle = colOf(t.o);
      cx.beginPath();
      if (c === 'e') { const q = r * 1.3; cx.moveTo(sx, sy - q); cx.lineTo(sx + q, sy); cx.lineTo(sx, sy + q); cx.lineTo(sx - q, sy); cx.closePath(); }      // losange
      else if (c === 'o') { const q = r * 0.85; cx.rect(sx - q, sy - q, 2 * q, 2 * q); }                                                                   // carré
      else if (c === 'k') { const q = r * 1.25; cx.moveTo(sx, sy - q); cx.lineTo(sx + q, sy + q * 0.8); cx.lineTo(sx - q, sy + q * 0.8); cx.closePath(); }  // triangle
      else cx.arc(sx, sy, c === 'a' ? r * 0.8 : r, 0, 2 * Math.PI);
      cx.fill(); cx.stroke();
    }
    cx.globalAlpha = 1;
    if (over && over.sp && !over.o.dragon) cx.drawImage(over.sp, over.sx - over.rad, over.sy - over.rad, 2 * over.rad, 2 * over.rad);      // par-dessus les autres
    // Flèche d'étage (avec l'estompage) : un petit triangle au coin de l'icône, pointe en haut et clair si l'entité est
    // au-dessus de Link, pointe en bas si elle est au-dessous ; gris dans les deux sens, estompé comme l'icône.
    cx.lineWidth = 1;
    for (const t of hits) {
      if (!t.dir || t.o.dragon || t.rad < 3.5) continue;
      const d = t.dir, s = Math.max(3, Math.min(6, t.rad * 0.42)), x = t.sx + t.rad * 0.8, y = t.sy - d * t.rad * 0.8;
      cx.beginPath(); cx.moveTo(x, y - d * s); cx.lineTo(x + s * 0.9, y + d * s * 0.7); cx.lineTo(x - s * 0.9, y + d * s * 0.7); cx.closePath();
      cx.globalAlpha = t === over ? 1 : t.a;
      cx.fillStyle = '#c4c9c8'; cx.fill(); cx.stroke();
    }
    cx.globalAlpha = 1;
    if (showDr) drawDragons(hits, over);
    // noms : d'abord l'entité survolée, puis les plus importantes et les plus proches ; un nom ne recouvre pas un autre
    if (!en.names) return;
    const cand = hits.filter(t => !t.o.dragon && (t === over || (en.labels !== false && t.ppm >= KINDS[t.o.cat].nom)));
    cand.sort((a, b) => (b === over) - (a === over) || KINDS[b.o.cat].rang - KINDS[a.o.cat].rang || a.cw - b.cw);
    const placed = [];
    cx.font = '600 11px "Segoe UI", system-ui, sans-serif'; cx.textBaseline = 'middle'; cx.textAlign = 'center';
    for (const t of cand) {
      if (placed.length >= 48) break;
      const o = t.o;
      if (o.label === null) o.label = labelOf(o.name, o.cat);
      const text = t === over ? o.label + ' · ' + KINDS[o.cat].mot : o.label;
      const tw = cx.measureText(text).width + 10, x0 = t.sx - tw / 2, y0 = t.sy + t.rad + 4, box = [x0, y0, x0 + tw, y0 + 16];
      if (t !== over && placed.some(b => box[0] < b[2] + 2 && box[2] > b[0] - 2 && box[1] < b[3] + 1 && box[3] > b[1] - 1)) continue;
      placed.push(box);
      cx.globalAlpha = t === over ? 1 : t.a;
      cx.fillStyle = t === over ? 'rgba(10, 18, 17, .96)' : 'rgba(10, 18, 17, .72)';
      cx.beginPath(); cx.roundRect(x0, y0, tw, 16, 4); cx.fill();
      if (t === over) { cx.strokeStyle = colOf(o); cx.lineWidth = 1; cx.stroke(); }
      cx.fillStyle = t === over ? '#ffffff' : colOf(o);
      cx.fillText(text, t.sx, y0 + 8.5);
    }
    cx.globalAlpha = 1;
  }
  const FADE_FLAT = 6, FADE_FULL = 50, FADE_MIN = 0.3, FADE_SIDE = 0.45;
  // ───── Dragons ─────
  // Les quatre dragons se voient de partout : serveur.exe donne à l'adresse dragons.json la position et la direction de
  // chacun, que le jeu tient à jour en continu même loin de Link (jeu fermé : là où la dernière sauvegarde les a laissés).
  // Chacun est dans la scène en 3D, courbé le long de son rail (dragons.js), avec le trajet qu'il suit (data/dragons.json,
  // tiré des rails du jeu par tools/dragons.exe). Le dragon blanc a plusieurs rails : on montre celui sur lequel il se
  // trouve. De loin, où le modèle ne fait plus que quelques pixels, son portrait le repère comme une entité.
  // Le panneau du filtre a une ligne par dragon, avec deux cases indépendantes : le dragon, son trajet.
  const DRAGON_LEN = 350, DRAGON_PX = 70;      // longueur d'un dragon (m) ; taille à l'écran à partir de laquelle son modèle 3D remplace son icône
  const DRAGONS = {
    Enemy_Dragon_Fire: { nom: t('Ordrac'), col: '#ff7d4f' }, Enemy_Dragon_Ice: { nom: t('Nedrac'), col: '#8ed6ff' },
    Enemy_Dragon_Electric: { nom: t('Rordrac'), col: '#f0e25a' }, Enemy_Dragon_Light_001: { nom: t('Dragon blanc'), col: '#f6f0dc' }
  };
  // hideD, hideT : dragons dont on a décoché le modèle, le trajet (panneau du filtre, une ligne par dragon)
  // height : écrire à côté du nom de chaque dragon sa hauteur au-dessus du sol (case du panneau du filtre)
  const dr = { map: new Map(), rails: null, asked: false, live: false, hideD: new Set(), hideT: new Set(), height: false };
  try { dr.height = localStorage.getItem('carte3d.suivi.hauteur') === '1'; } catch (e) { /* stockage indisponible */ }
  try {
    for (const k of (localStorage.getItem('carte3d.suivi.dragons') || '').split(',')) { const [n, w] = k.split(':'); if (DRAGONS[n] && (w === 'd' || w === 't')) (w === 't' ? dr.hideT : dr.hideD).add(n); }
  } catch (e) { /* stockage indisponible */ }
  // Les modèles 3D (dragons.js) : chaque dragon y est tenu à jour, même caché (il sert aussi à savoir si Link marche dessus).
  const dragonShown = o => en.on && !en.hide.has('d') && !dr.hideD.has(o.name) && !textHides(o) && shows(levelOf(o, null));
  function sync3d() {
    if (typeof dragons3d !== 'object') return;
    dragons3d.update([...dr.map.values()].filter(o => !isNaN(o.x)).map(o => ({ name: o.name, x: o.x, y: o.y, z: o.z, dx: o.dx, dy: o.dy, dz: o.dz, rail: o.rail, show: dragonShown(o) })));
    syncRails();
  }
  if (typeof dragons3d === 'object') dragons3d.onReady = () => { en.redraw = true; dirty = true; };
  // Le rail du dragon : parmi les siens, celui qui passe le plus près de lui.
  function railOf(o) {
    let best = null, near = Infinity;
    for (const r of dr.rails || []) {
      if (r.qui !== o.name) continue;
      const p = r.pts;
      for (let i = 0; i < p.length; i += 3) { const d = (p[i] - o.x) ** 2 + (p[i + 1] - o.y) ** 2 + (p[i + 2] - o.z) ** 2; if (d < near) { near = d; best = r; } }
    }
    return best;
  }
  async function pollDragons() {
    let wait = 15000;
    if (!dr.asked) {
      dr.asked = true;
      fetch('data/dragons.json').then(r => r.ok ? r.json() : { rails: [] }).catch(() => ({ rails: [] })).then(j => { dr.rails = j.rails || []; for (const o of dr.map.values()) o.rail = railOf(o); sync3d(); en.redraw = true; dirty = true; });
    }
    try {
      const r = await fetch('dragons.json', { cache: 'no-store' });
      if (!r.ok) throw new Error(r.status);
      const j = await r.json(), seen = new Set();
      let changed = dr.live !== !!j.direct;
      dr.live = !!j.direct;
      for (const [name, x, y, z, dx, dy, dz] of j.d || []) {
        const info = DRAGONS[name];
        if (!info) continue;
        seen.add(name);
        let o = dr.map.get(name);
        if (!o) { o = { id: 'dragon:' + name, name, cat: 'd', grp: 'd', dragon: true, label: info.nom, key: null, ikey: name, col: info.col, x: NaN, y: 0, z: 0, dx: 0, dy: 0, dz: 0, rail: null }; dr.map.set(name, o); }
        if (o.x !== x || o.y !== y || o.z !== z) { o.x = x; o.y = y; o.z = z; o.dx = dx; o.dy = dy; o.dz = dz; o.rail = railOf(o); changed = true; }
      }
      for (const name of [...dr.map.keys()]) if (!seen.has(name)) { dr.map.delete(name); changed = true; }
      if (changed) { en.redraw = true; counts(); sync3d(); }
      if (dr.live) wait = 1000;
    } catch (e) { wait = 20000; }
    setTimeout(pollDragons, wait);
  }
  // Sur le calque du dessus : le nom du dragon (survolé : le niveau où il vole, et « à la dernière sauvegarde » quand le
  // jeu est fermé) et, de loin seulement, son portrait avec une pointe du côté où il va.
  function drawDragons(hits, over) {
    const c = cxTop;
    c.imageSmoothingQuality = 'high'; c.lineJoin = 'round';
    c.font = '600 11px "Segoe UI", system-ui, sans-serif'; c.textBaseline = 'middle'; c.textAlign = 'center';
    for (const t of hits) {
      const o = t.o;
      if (!o.dragon) continue;
      const { sx, sy } = t, col = o.col;
      if (t.foot) {
        c.strokeStyle = 'rgba(8, 14, 13, .55)'; c.lineWidth = 3; c.beginPath(); c.moveTo(sx, sy); c.lineTo(t.foot[0], t.foot[1]); c.stroke();
        c.strokeStyle = col; c.lineWidth = 1.2; c.stroke();
        c.fillStyle = col; c.strokeStyle = 'rgba(8, 14, 13, .9)'; c.beginPath(); c.arc(t.foot[0], t.foot[1], 2.6, 0, 2 * Math.PI); c.fill(); c.stroke();
      }
      if (t.ang !== null) {
        const q = t.rad + 1.5, ca = Math.cos(t.ang), sa = Math.sin(t.ang);
        c.fillStyle = col; c.strokeStyle = 'rgba(8, 14, 13, .9)'; c.lineWidth = 1.2;
        c.beginPath(); c.moveTo(sx + ca * (q + 8), sy + sa * (q + 8)); c.lineTo(sx + ca * q - sa * 5, sy + sa * q + ca * 5); c.lineTo(sx + ca * q + sa * 5, sy + sa * q - ca * 5); c.closePath();
        c.fill(); c.stroke();
      }
      if (t.model) { /* le dragon est dessiné en 3D dans la scène */ }
      else if (t.sp) c.drawImage(t.sp, sx - t.rad, sy - t.rad, 2 * t.rad, 2 * t.rad);
      else { c.fillStyle = col; c.strokeStyle = 'rgba(8, 14, 13, .9)'; c.lineWidth = 1.2; c.beginPath(); c.arc(sx, sy, t.rad, 0, 2 * Math.PI); c.fill(); c.stroke(); }
      const hm = t.hgt === null ? '' : Math.round(t.hgt).toLocaleString(LOCALE) + TXT.ground, hgt = hm && ' · ' + hm;
      const named = en.labels !== false || t === over;      // noms décochés : il ne reste que la hauteur, si elle est demandée
      if (!named && !hm) continue;
      const text = t === over ? o.label + ' · ' + NAMES[levelOf(o, null)] + hgt + (dr.live ? '' : TXT.lastSave) : named ? o.label + hgt : hm;
      const tw = c.measureText(text).width + 10, x0 = sx - tw / 2, y0 = t.model ? sy - 36 : sy + t.rad + 4;      // modèle 3D : le nom au-dessus de la tête
      c.fillStyle = t === over ? 'rgba(10, 18, 17, .96)' : 'rgba(10, 18, 17, .8)';
      c.beginPath(); c.roundRect(x0, y0, tw, 16, 4); c.fill();
      if (t === over) { c.strokeStyle = col; c.lineWidth = 1; c.stroke(); }
      c.fillStyle = t === over ? '#ffffff' : col;
      c.fillText(text, sx, y0 + 8.5);
    }
  }
  // Trajets : dessinés dans la scène par dragons.js (lines), en pointillé de la couleur du dragon, plus franc pour le
  // dragon survolé. Ici on lui dit seulement lesquels. (Ils étaient tracés sur le calque des entités : trop coûteux.)
  let railKey = null;
  function syncRails() {
    if (typeof dragons3d !== 'object') return;
    const list = [];
    if (en.on && !en.hide.has('d')) for (const o of dr.map.values()) if (o.rail && !dr.hideT.has(o.name) && !textHides(o)) list.push({ rail: o.rail, col: o.col, bold: en.hover === o.id });
    const key = list.map(i => dr.rails.indexOf(i.rail) + (i.bold ? '!' : '')).join(' ');
    if (key === railKey) return;
    railKey = key;
    dragons3d.setRails(list);
  }

  if (bEnts) bEnts.addEventListener('click', () => {
    en.on = !en.on;
    try { localStorage.setItem('carte3d.suivi.entites', en.on ? '1' : '0'); } catch (e) { /* stockage indisponible */ }
    refresh(); sync3d(); drawEnts();
  });
  // ───── Filtre des entités : un panneau au-dessus des boutons, des familles à cocher et un texte à chercher dans le nom
  const bFilter = document.getElementById('fFilter'), fPanel = document.getElementById('entFilter'), fName = document.getElementById('entName'), fAll = document.getElementById('entAll');
  const SIGN = { e: '<path d="M7 1.3 12.7 7 7 12.7 1.3 7Z"/>', n: '<circle cx="7" cy="7" r="5"/>', k: '<path d="M7 1.8 12.6 12H1.4Z"/>', a: '<circle cx="7" cy="7" r="4"/>', o: '<rect x="2.3" y="2.3" width="9.4" height="9.4"/>',
    d: '<path d="M7 1 8.7 5.3 13 7 8.7 8.7 7 13 5.3 8.7 1 7 5.3 5.3Z"/>' };
  // curseur de la distance d'apparition, glissé avant « Nom contient » (fait ici, pas dans index.html)
  let fDist = null, fDistOut = null;
  if (fPanel && fName) {
    const lab = document.createElement('label');
    lab.className = 'field'; lab.htmlFor = 'entDist';
    lab.innerHTML = t('Distance d’apparition') + ' <output for="entDist" style="float:right;color:var(--ink)"></output>';
    fDist = document.createElement('input');
    Object.assign(fDist, { id: 'entDist', type: 'range', min: DIST_MIN, max: DIST_MAX, step: DIST_STEP });
    fDist.style.cssText = 'display:block;width:100%;margin:2px 0 0;accent-color:var(--accent)';
    fDist.setAttribute('aria-describedby', 'entDistTip');
    fDistOut = lab.querySelector('output');
    const tip = document.createElement('small');
    tip.id = 'entDistTip'; tip.style.cssText = 'display:block;margin-top:3px';
    tip.textContent = t('Esprits et fruits sur pied : jusqu’à ~700 m.');
    const field = fName.previousElementSibling && fName.previousElementSibling.classList.contains('field') ? fName.previousElementSibling : fName;
    field.before(lab, fDist, tip);
    fDist.addEventListener('input', () => { en.dist = +fDist.value; filterChanged(); });
  }
  const rows = new Map();      // clé de famille -> { box, num }
  const dRows = [];            // lignes des dragons : { row, bd (case du dragon), bt (case du trajet) }
  if (fPanel) {
    const host = document.getElementById('entGroups');
    for (const [k, label, cat, sub] of GROUPS) {
      const row = document.createElement('label');
      row.className = sub ? 'row sub' : 'row';
      row.innerHTML = '<span>' + (sub ? '' : '<svg viewBox="0 0 14 14" aria-hidden="true" fill="' + KINDS[cat].col + '">' + SIGN[cat] + '</svg>') + label + ' <small></small></span><input type="checkbox">';
      const box = row.querySelector('input');
      box.checked = !en.hide.has(k);
      box.addEventListener('change', () => { if (box.checked) en.hide.delete(k); else en.hide.add(k); filterChanged(); });
      rows.set(k, { box, num: row.querySelector('small') });
      host.appendChild(row);
      if (k === 'd') dragonRows(host);
    }
    // une option d'affichage, pas un filtre : les noms sous les icônes (décochée, seul le nom de l'entité survolée s'écrit)
    const opt = document.createElement('label');
    opt.className = 'row';
    opt.style.cssText = 'margin-top:11px;padding-top:10px;border-top:1px solid var(--line)';
    opt.title = t('Écrit le nom des entités sous leur icône ; décochée, seul le nom de celle que la souris survole s’affiche');
    opt.innerHTML = '<span>' + t('Noms sous les icônes') + '</span><input type="checkbox">';
    const bn = opt.querySelector('input');
    bn.checked = en.labels !== false;
    bn.addEventListener('change', () => {
      en.labels = bn.checked;
      try { localStorage.setItem('carte3d.suivi.noms', en.labels ? '1' : '0'); } catch (e) { /* stockage indisponible */ }
      en.redraw = true; dirty = true; drawEnts();
    });
    host.appendChild(opt);
    const opt2 = document.createElement('label');
    opt2.className = 'row';
    opt2.style.cssText = 'margin-top:8px';
    opt2.title = t('Rend plus transparentes les entités nettement au-dessus ou au-dessous de Link, ou de l’autre côté du sol (dans une grotte quand il est dehors, et l’inverse)');
    opt2.innerHTML = '<span>' + t('Estomper selon l’étage') + '</span><input type="checkbox">';
    const bf = opt2.querySelector('input');
    bf.checked = en.fade !== false;
    bf.addEventListener('change', () => {
      en.fade = bf.checked;
      try { localStorage.setItem('carte3d.suivi.estompe', en.fade ? '1' : '0'); } catch (e) { /* stockage indisponible */ }
      en.redraw = true; dirty = true; drawEnts();
    });
    host.appendChild(opt2);
    const opt3 = document.createElement('label');
    opt3.className = 'row';
    opt3.style.cssText = 'margin-top:8px';
    opt3.title = t('Colonne de lumière sur les balises posées dans le jeu et sur les étoiles filantes, visible de partout');
    opt3.innerHTML = '<span>' + t('Faisceaux de lumière') + '</span><input type="checkbox">';
    const bb = opt3.querySelector('input');
    bb.checked = en.beams !== false;
    bb.addEventListener('change', () => {
      en.beams = bb.checked;
      try { localStorage.setItem('carte3d.suivi.faisceaux', en.beams ? '1' : '0'); } catch (e) { /* stockage indisponible */ }
      en.redraw = true; dirty = true; drawEnts();
    });
    host.appendChild(opt3);
  }
  // Sous « Dragons » : une ligne par dragon, avec deux cases indépendantes, le dragon lui-même et son trajet.
  // En petit tableau : une colonne « Dragon », une colonne « Trajet ».
  function dragonRows(host) {
    const head = document.createElement('div');
    head.className = 'row sub duo drh'; head.setAttribute('aria-hidden', 'true');
    head.innerHTML = '<span></span><small>' + t('Dragon') + '</small><small>' + t('Trajet') + '</small>';
    host.appendChild(head);
    for (const [name, info] of Object.entries(DRAGONS)) {
      const row = document.createElement('div');
      row.className = 'row sub duo';
      row.innerHTML = '<span><i style="background:' + info.col + '"></i>' + info.nom + '</span><label title="' + t('Le dragon') + '"><input type="checkbox"></label><label title="' + t('Son trajet') + '"><input type="checkbox"></label>';
      const [bd, bt] = row.querySelectorAll('input');
      bd.setAttribute('aria-label', info.nom + t(' : le dragon')); bt.setAttribute('aria-label', info.nom + t(' : son trajet'));
      bd.checked = !dr.hideD.has(name); bt.checked = !dr.hideT.has(name);
      bd.addEventListener('change', () => { if (bd.checked) dr.hideD.delete(name); else dr.hideD.add(name); filterChanged(); });
      bt.addEventListener('change', () => { if (bt.checked) dr.hideT.delete(name); else dr.hideT.add(name); filterChanged(); });
      dRows.push({ row, bd, bt });
      host.appendChild(row);
    }
    // une option d'affichage, pas un filtre : la hauteur de chaque dragon au-dessus du sol, à côté de son nom
    const opt = document.createElement('div');
    opt.className = 'row sub';
    opt.innerHTML = '<label style="display:flex;align-items:center;gap:6px;cursor:pointer" title="' + t('Écrit à côté du nom de chaque dragon sa hauteur au-dessus du sol, à l’aplomb de sa tête') + '"><input type="checkbox">' + t('Hauteur au-dessus du sol') + '</label>';
    const bh = opt.querySelector('input');
    bh.checked = dr.height;
    bh.addEventListener('change', () => {
      dr.height = bh.checked;
      try { localStorage.setItem('carte3d.suivi.hauteur', dr.height ? '1' : '0'); } catch (e) { /* stockage indisponible */ }
      en.redraw = true; dirty = true;
    });
    host.appendChild(opt);
  }
  // Nombre d'entités chargées par famille (celles dont le nom contient le texte, s'il y en a un) ; seulement panneau ouvert.
  function counts() {
    if (!fPanel || fPanel.hidden) return;
    const n = {};
    for (const o of en.map.values()) if (!(o.carry && carryHidden(o)) && !textHides(o) && !farHides(o) && !(DRAGONS[o.name] && dr.map.has(o.name))) n[o.grp] = (n[o.grp] || 0) + 1;
    for (const o of dr.map.values()) if (!textHides(o)) n.d = (n.d || 0) + 1;
    for (const [k, r] of rows) { const t = String(n[k] || 0); if (r.num.textContent !== t) r.num.textContent = t; }
  }
  function filterChanged(keep) {
    if (keep !== false) try {
      localStorage.setItem('carte3d.suivi.filtre', [...en.hide].join(','));
      localStorage.setItem('carte3d.suivi.dragons', [...dr.hideD].map(n => n + ':d').concat([...dr.hideT].map(n => n + ':t')).join(','));
      localStorage.setItem('carte3d.suivi.distance', String(en.dist));
    } catch (e) { /* stockage indisponible */ }
    const active = en.hide.size > 0 || !!en.text || dr.hideD.size > 0 || dr.hideT.size > 0 || en.dist < DIST_MAX;
    if (fDist) { fDist.value = en.dist; fDistOut.textContent = en.dist < DIST_MAX ? t('jusqu’à {0} m de Link', en.dist) : t('toutes'); }
    for (const r of dRows) r.row.classList.toggle('off', en.hide.has('d'));      // famille décochée : ses lignes n'agissent plus
    sync3d();
    if (bFilter) bFilter.classList.toggle('on', active);      // pastille : quelque chose est caché
    if (fAll) fAll.disabled = !active;
    counts(); drawEnts();
  }
  function openFilter(open) {
    if (!fPanel || fPanel.hidden === !open) return;
    fPanel.hidden = !open;
    bFilter.setAttribute('aria-expanded', open);
    if (open) counts();
  }
  if (bFilter && fPanel) {
    bFilter.addEventListener('click', () => openFilter(fPanel.hidden));
    fName.addEventListener('input', () => { en.text = norm(fName.value); filterChanged(); });
    fAll.addEventListener('click', () => {
      en.hide.clear(); en.text = ''; fName.value = ''; dr.hideD.clear(); dr.hideT.clear(); en.dist = DIST_MAX;
      for (const r of rows.values()) r.box.checked = true;
      for (const r of dRows) r.bd.checked = r.bt.checked = true;
      filterChanged();
    });
    // Échap ferme le panneau et rend la main au bouton ; les touches frappées ici ne déplacent pas la carte
    fPanel.addEventListener('keydown', e => { if (e.key === 'Escape') { openFilter(false); bFilter.focus(); } e.stopPropagation(); });
    fPanel.addEventListener('keyup', e => e.stopPropagation());
    document.addEventListener('pointerdown', e => { if (!fPanel.hidden && !fPanel.contains(e.target) && !bFilter.contains(e.target)) openFilter(false); });
    filterChanged(false);
  }
  // le nom de l'entité survolée s'affiche même de loin
  const hoverAt = p => { en.mouse = p; const t = pick(); if ((t ? t.o.id : 0) !== en.hover) drawEnts(); };
  canvas.addEventListener('mousemove', e => hoverAt([e.offsetX, e.offsetY]));
  canvas.addEventListener('mouseleave', () => hoverAt(null));

  // Appelé à chaque image avant le calcul de la caméra ; renvoie vrai tant que quelque chose bouge encore.
  // ───── Voir Link à travers ce qui le cache ─────
  // Pendant le suivi, quand quelque chose cache Link — le relief (grotte, montagne entre la caméra et lui), un rocher, un
  // bâtiment, un arbre — une fenêtre ronde s'ouvre à l'écran autour de lui (follow.win, seeDisc dans app.js) : la carte y
  // est coupée à plat un peu au-dessus de ses pieds, comme par la coupe horizontale. Les grottes s'y voient en plan, à
  // travers la face de coupe. Un anneau en marque le bord. Une seule bulle, la même quel que soit ce qui le cache.
  // Caché ? Pour le relief, on le calcule ici (buried, rayBlocked) ; pour tout le reste c'est la carte graphique qui le
  // dit (follow.see = le point à surveiller, seeProbe dans app.js).
  // Rien de tout cela quand l'utilisateur a lui-même coché « Sous le sol ».
  const xr = { open: false, seen: 0, r: 0, a: 0, glide: false, goal: 0 };      // goal : distance de l'oeil visée par la loupe (backTick)
  const WIN_ON = 0.2, WIN_OFF = 1;      // secondes pendant lesquelles Link doit rester caché avant d'ouvrir la fenêtre ; visible avant de la refermer
  const WIN_FADE = 0.3;                 // secondes que met la fenêtre à s'ouvrir ou à se refermer
  const WIN_UP = 2, WIN_SLACK = 1.2;    // hauteur de la coupe au-dessus des pieds de Link ; écart toléré avant qu'elle le rejoigne (un saut ne la fait pas bouger)
  const ring = document.createElement('div');
  ring.style.cssText = 'position:absolute;left:0;top:0;display:none;border-radius:50%;pointer-events:none;' +
    'box-shadow:inset 0 0 0 1.5px rgba(255,238,200,.62),inset 0 0 26px 6px rgba(0,0,0,.42),0 0 0 1.5px rgba(0,0,0,.45),0 0 18px 2px rgba(0,0,0,.28)';
  cv.parentNode.insertBefore(ring, cv);
  // altitude affichée du relief (ou de la face de coupe) en un point, pour le niveau où l'on se trouve
  const top = (x, z) => onGround(() => { const g = groundHeight(x, z) * ui.exag; return slice.on ? Math.min(g, slice.h) : g; });
  // Link est-il sous le relief (grotte) ?
  function buried() {
    const p = st.pos;
    try { return top(p.x, p.z) - worldY(p.y) > 5; } catch (e) { return false; }      // relief pas encore chargé
  }
  // Le relief passe-t-il entre l'oeil et Link ?
  function rayBlocked(eye) {
    const p = st.pos, ty = worldY(p.y) + 1.2;
    try {
      const dx = p.x - eye[0], dy = ty - eye[1], dz = p.z - eye[2], n = Math.max(8, Math.min(90, Math.ceil(Math.hypot(dx, dy, dz) / 4)));
      for (let i = 1; i < n; i++) { const t = i / n * 0.97; if (top(eye[0] + dx * t, eye[2] + dz * t) - (eye[1] + dy * t) > 1.5) return true; }
    } catch (e) { /* relief pas encore chargé */ }
    return false;
  }
  // Case « Bulle X-Ray » (panneau Affichage) : décochée, ni fenêtre ronde ni recul de l'oeil (follow.lens).
  try { follow.lens = localStorage.getItem('carte3d.suivi.fenetre') !== '0'; } catch (e) { follow.lens = true; }
  {
    const bw = document.getElementById('linkWin');
    if (bw) {
      bw.checked = follow.lens;
      bw.addEventListener('change', () => {
        follow.lens = bw.checked;
        try { localStorage.setItem('carte3d.suivi.fenetre', follow.lens ? '1' : '0'); } catch (e) { /* stockage indisponible */ }
        dirty = true;
      });
    }
  }
  function xrayTick(dt) {
    // coupe horizontale (celle que posent les niveaux Surface et Profondeurs de la vue « Tout », ou celle de l'utilisateur) :
    // la fenêtre s'ouvre quand même tant que Link est sous la coupe ; au-dessus, tout ce qui l'entoure est déjà retiré
    const p = st.pos, live = follow.on && !!st.got && !!p && st.locked && shows(st.level) && !follow.view && !under.on && follow.lens !== false
      && !(slice.on && worldY(p.y) + WIN_UP + 1 > slice.h);
    const feet = live ? [p.x, worldY(p.y), p.z] : null;
    const moved = old => !feet !== !old || (feet && feet.some((c, i) => Math.abs(c - old.p[i]) > 0.01));
    if (moved(follow.see)) { follow.see = feet && { p: feet }; dirty = true; }      // le point que la carte graphique surveille
    const seen = seeProbe();
    const hid = live && (seen || buried() || rayBlocked(V.eye));
    if (!live) { xr.open = false; xr.seen = 0; xr.r = 0; }
    else if (hid === xr.open) xr.seen = 0;
    else if ((xr.seen += dt) > (hid ? WIN_ON : WIN_OFF)) { xr.open = hid; xr.seen = 0; }
    const r = live ? Math.max(0, Math.min(1, xr.r + (xr.open ? dt : -dt) / WIN_FADE)) : 0;
    let a = xr.a;
    if (r > 0) {
      const want = feet[1] + WIN_UP;
      if (xr.r <= 0) { a = want; xr.glide = false; }
      else if (xr.glide || Math.abs(want - a) > WIN_SLACK) { a += (want - a) * (1 - Math.exp(-dt / 0.25)); xr.glide = Math.abs(want - a) > 0.05; }
    }
    const old = follow.win;
    if (r !== xr.r || a !== xr.a || (r > 0 ? !old || moved(old) : !!old)) {
      xr.r = r; xr.a = a;
      follow.win = r > 0 ? { p: feet, a, r } : null; dirty = true;
    }
    backTick(dt, live && xr.open);
  }
  // Loupe : tant que la fenêtre est ouverte, l'oeil recule jusqu'à sortir du relief (cam.back, voir lensNow dans app.js) ;
  // la fenêtre garde le zoom choisi. La distance visée ne change que si elle bouge de plus de BACK_SLACK (sinon la vue
  // d'ensemble respire à chaque pas de Link), et l'oeil la rejoint en douceur.
  const BACK_GAP = 1.5, BACK_MIN = 60;      // au-delà du dernier point enterré du rayon : cette part de sa distance en plus, au moins tant de mètres
  const BACK_MAX = 3000, BACK_SLACK = 0.07, BACK_EASE = 0.4;      // distance maximale de l'oeil (m) ; tolérance ; durée du glissement (s)
  // Distance oeil - Link qui sort l'oeil du relief, le long de la direction de vue choisie : cam.dist si elle est déjà dégagée.
  // Le rayon part de Link vers l'oeil ; on note son dernier point sous le relief (avec la même marge que le relèvement de
  // l'oeil, voir followGround, et deux rayons de part et d'autre pour ne pas finir contre une paroi), et l'oeil se place plus loin.
  function backWant() {
    const d0 = cam.dist, cp = Math.cos(cam.pitch), sp = Math.sin(cam.pitch), sy = Math.sin(cam.yaw), cy = Math.cos(cam.yaw);
    return onGround(() => {
      let goal = d0;
      for (let t = 4; t <= goal * 1.1 && t < BACK_MAX; t += Math.max(4, t * 0.03)) {
        const x = cam.x + cp * sy * t, z = cam.z + cp * cy * t, y = cam.y + sp * t - Math.max(1.5, t * 0.015), side = t * 0.08;
        const g = Math.max(groundHeight(x, z), groundHeight(x + cy * side, z - sy * side), groundHeight(x - cy * side, z + sy * side)) * ui.exag;
        if (y < g) goal = Math.max(goal, t + Math.max(BACK_MIN, t * BACK_GAP));
      }
      return Math.min(goal, Math.max(d0, BACK_MAX));
    });
  }
  function backTick(dt, on) {
    const d0 = cam.dist;
    let want = d0;
    if (on) {
      const g = backWant();
      if (g > d0 * 1.02) want = xr.goal > d0 && Math.abs(Math.log(g / xr.goal)) < BACK_SLACK ? xr.goal : g;
    }
    xr.goal = want;
    const cur = d0 * cam.back;
    let next = Math.exp(Math.log(cur) + Math.log(want / cur) * (1 - Math.exp(-dt / BACK_EASE)));
    if (Math.abs(next - want) < want * 0.002) next = want;
    const back = Math.max(1, next / d0);
    if (back !== cam.back) { cam.back = back; dirty = true; }
  }
  function drawRing() {
    const d = seeDisc();
    if (!d) { if (ring.style.display !== 'none') ring.style.display = 'none'; return; }
    ring.style.display = ''; ring.style.width = ring.style.height = (d.r * 2).toFixed(1) + 'px';
    ring.style.transform = 'translate(' + (d.x - d.r).toFixed(1) + 'px,' + (d.y - d.r).toFixed(1) + 'px)';
  }
  // ───────── Link en l'air ─────────
  // Vu de haut, rien ne dit que Link vole : sa flèche semble posée sur le sol qu'on voit derrière elle. En vol (paravoile,
  // chute, saut depuis une île, engin volant), la flèche prend des ailes, un trait descend jusqu'à une ombre posée sur le
  // sol à sa verticale, et sa hauteur est écrite. « En l'air » : plus de AIR_MIN m au-dessus du relief et de son eau (lus
  // dans les tuiles), et rien d'autre sous ses pieds ni à portée de bras (touchProbe dans app.js : bâtiments, rochers,
  // ponts, grottes, îles). L'ombre se pose sur le relief ou l'eau, ou sur l'île du ciel qu'il survole.
  const AIR_MIN = 3, AIR_ON = 0.3, AIR_OFF = 0.15;      // délais (s) avant de passer en vol, et d'en sortir
  const air = { on: false, seen: 0, h: 0, gy: null };     // gy : altitude affichée du sol sous lui ; h : sa hauteur au-dessus (m)
  const inLevel = fn => st.level === 'prof' && !LAYER.dark && deepReady() ? inDeep(fn) : fn();      // relief du niveau où est Link
  // Sous le relief, Link est dans une grotte, posé… sauf dans un abîme ou un puits (grottes plongeantes de grottes.js), où il
  // tombe : là aussi la sonde décide. Rend la grotte plongeante dont la boîte contient le point, ou null. Seulement si elle
  // est dessinée (caves.show) : la sonde ne voit ni les parois ni le fond d'une grotte pas encore chargée ou trop petite à
  // l'écran, et Link y serait toujours « en vol ».
  const pitAt = (x, y, z) => {
    if (typeof caves !== 'object' || !caves.show) return null;
    for (const c of caves.show) {
      if (c.chasm && !c.deep && !c.sky && x > c.min[0] && z > c.min[2] && x < c.min[0] + c.size[0] && z < c.min[2] + c.size[2] && y < c.min[1] + c.size[1] + 5) return c;
    }
    return null;
  };
  function airTick(dt) {
    const p = st.pos;
    let fly = false, gy = null, h = 0, ask = null, ride = null;
    if (st.got && p && shows(st.level) && !under.on) {
      const y = worldY(p.y);
      gy = inLevel(() => { const w = waterHeight(p.x, p.z); return Math.max(groundMax(p.x, p.z, 1.2), w === null ? -1e9 : w) * ui.exag; });
      if (st.level === 'ciel') { const i = isleHeight(p.x, p.z, 2); if (i !== null && i * ui.exag <= y + 1) gy = Math.max(gy, i * ui.exag); }
      h = (y - gy) / ui.exag;
      // la coupe horizontale n'y change rien : ce qu'elle retire de l'image porte Link quand même (voir touchProbe)
      // tant que la grotte ou l'île qui l'entoure n'est pas chargée, la sonde ne peut rien dire : il reste posé
      const wait = typeof caveWaiting === 'function' && caveWaiting(p.x, p.y, p.z);
      if (wait) touch.hit = true;
      ride = typeof dragons3d === 'object' ? dragons3d.under(p.x, p.y, p.z) : null;
      if (ride) { /* il marche sur le dos d'un dragon : posé, si haut que soit le dragon au-dessus du sol */ }
      else if (h > AIR_MIN) { ask = [p.x, y, p.z]; fly = !touchSeen() && !wait; }
      else if (h < -AIR_MIN && st.level !== 'prof' && pitAt(p.x, p.y, p.z)) {
        // dans un abîme : le sol sous lui est celui des Profondeurs (vue « Tout ») ; sur les autres cartes on ne le connaît
        // pas, la flèche prend ses ailes sans trait ni hauteur
        ask = [p.x, y, p.z]; fly = !touchSeen();
        let d = null;
        if (LAYER.stack && deepReady()) { try { d = inDeep(() => groundHeight(p.x, p.z)) * ui.exag; } catch (e) { /* relief pas encore chargé */ } }
        if (d !== null && d < y) { gy = d; h = (y - gy) / ui.exag; } else gy = null;
      }
    }
    const old = follow.touch;
    if (!ask) { follow.touch = null; touch.hit = true; }      // posé tant que la sonde n'a pas dit le contraire
    else if (!old || ask.some((c, i) => Math.abs(c - old[i]) > 0.01)) { follow.touch = ask; dirty = true; }
    if (fly === air.on) air.seen = 0;
    else if ((air.seen += dt) > (fly ? AIR_ON : AIR_OFF)) { air.on = fly; air.seen = 0; dirty = true; }
    air.gy = gy; air.h = h;
    const on = ride ? DRAGONS[ride].nom : null;
    if (on !== st.ride) { st.ride = on; refresh(); }      // écrit sur le bouton du suivi : « sur Rordrac »
  }
  window.followTick = dt => { const moving = linkTick(dt); xrayTick(dt); airTick(dt); entTick(dt); return moving; };
  function linkTick(dt) {
    const g = st.got;
    if (!g) { st.pos = st.eye = st.look = null; follow.alt = null; st.locked = false; leaveMirror(); return false; }
    let moving = false;
    if (!st.pos || Math.hypot(g.x - st.pos.x, g.y - st.pos.y, g.z - st.pos.z) > 400) st.pos = { x: g.x, y: g.y, z: g.z };      // première lecture ou téléportation
    else {
      const k = 1 - Math.exp(-dt / 0.09), p = st.pos;
      if (Math.hypot(g.x - p.x, g.y - p.y, g.z - p.z) < 0.01) { p.x = g.x; p.y = g.y; p.z = g.z; }
      else { p.x += (g.x - p.x) * k; p.y += (g.y - p.y) * k; p.z += (g.z - p.z) * k; moving = true; }
    }
    const fl = Math.hypot(g.fx, g.fz);
    if (fl > 0.2) {
      const k = 1 - Math.exp(-dt / 0.12), d = st.dir, nx = d[0] + (g.fx / fl - d[0]) * k, nz = d[1] + (g.fz / fl - d[1]) * k, l = Math.hypot(nx, nz);
      if (Math.abs(nx - d[0]) + Math.abs(nz - d[1]) > 0.002) moving = true;
      if (l > 0.01) st.dir = [nx / l, nz / l]; else st.dir = [g.fx / fl, g.fz / fl];
    }
    // caméra du jeu : position et regard, lissés de la même façon
    if (typeof g.cx !== 'number') st.eye = st.look = null;
    else {
      const e = [g.cx, g.cy, g.cz], v = [g.vx, g.vy, g.vz];
      if (!st.eye || Math.hypot(e[0] - st.eye[0], e[1] - st.eye[1], e[2] - st.eye[2]) > 200) { st.eye = e; st.look = v; }
      else {
        const k = 1 - Math.exp(-dt / 0.07);
        if (ease(st.eye, e, k)) moving = true;
        if (ease(st.look, v, k)) moving = true;
        const l = Math.hypot(st.look[0], st.look[1], st.look[2]);
        if (l > 0.01) st.look = st.look.map(c => c / l);
      }
    }
    if (!follow.on || !shows(st.level)) { follow.alt = null; return moving; }
    if (bindUI.panning && bindUI.panning()) { stop(); return moving; }      // la carte a été saisie : on rend la main
    const p = st.pos, mirror = st.mode === 'miroir' && !!st.eye;
    // la caméra rejoint Link en glissant, puis reste accrochée à lui
    if (mirror) st.locked = true;
    if (!st.locked) {
      const k = 1 - Math.exp(-dt / 0.22), dx = p.x - cam.x, dz = p.z - cam.z;
      if (Math.hypot(dx, dz) < Math.max(0.05, cam.dist * 0.002)) st.locked = true;
      else { cam.x += dx * k; cam.z += dz * k; clampCam(); moving = true; }
    }
    if (st.locked && (cam.x !== p.x || cam.z !== p.z)) { cam.x = p.x; cam.z = p.z; clampCam(); }
    if (st.zoom && !mirror) {
      const r = Math.log(st.zoom / cam.dist);
      if (Math.abs(r) < 0.01) st.zoom = 0;
      else { cam.dist *= Math.exp(r * (1 - Math.exp(-dt / 0.3))); clampCam(); moving = true; }
    }
    follow.alt = worldY(p.y);
    const look = st.look, flat = look ? Math.hypot(look[0], look[2]) : 0;
    if (mirror) {
      // vue miroir : l'oeil et le regard sont ceux du jeu (updateView) ; la distance, le cap et l'inclinaison de la
      // carte les suivent pour que la boussole, le zoom affiché et le niveau de détail restent justes
      if (!st.kept) st.kept = { dist: cam.dist, pitch: cam.pitch };
      const eye = [st.eye[0], worldY(st.eye[1]), st.eye[2]], f = [look[0], look[1] * ui.exag, look[2]], fn = Math.hypot(f[0], f[1], f[2]);
      const fu = f.map(c => c / fn), v = follow.view;
      if (!v || v.eye.some((c, i) => Math.abs(c - eye[i]) > 1e-4) || v.f.some((c, i) => Math.abs(c - fu[i]) > 1e-5)) { follow.view = { eye, f: fu }; dirty = true; }
      st.zoom = 0;
      cam.dist = Math.hypot(eye[0] - p.x, eye[1] - follow.alt, eye[2] - p.z);
      if (flat > 0.05) cam.yaw = Math.atan2(-look[0], -look[2]);
      cam.pitch = Math.asin(Math.max(-1, Math.min(1, -look[1])));
      const before = dirty; clampCam(); dirty = before;      // clampCam borne la distance et l'inclinaison ; l'image n'est refaite que si la vue a changé
    } else {
      leaveMirror();
      if (st.mode === 'tourne' && look && flat > 0.05) {
        if (bindUI.turning && bindUI.turning()) setMode('');      // la carte a été tournée à la main : on rend la main
        else {
          let d = Math.atan2(-look[0], -look[2]) - cam.yaw;
          d -= Math.round(d / (2 * Math.PI)) * 2 * Math.PI;
          if (Math.abs(d) > 0.0015) { cam.yaw += d * (1 - Math.exp(-dt / 0.14)); clampCam(); moving = true; }
        }
      }
    }
    // vue miroir à la Surface : pas de coupe, pour voir les îles au-dessus de soi comme dans le jeu
    const want = mirror && st.level === 'surface' ? 'tout' : st.level;
    if (LAYER.stack && want !== st.sent) { st.sent = want; window.dispatchEvent(new CustomEvent('carte:aller', { detail: want })); }
    return moving;
  };

  // Appelé à la fin du rendu : place la flèche à l'écran, tournée comme Link, et le cône de vue de la caméra du jeu.
  window.drawLink = () => {
    drawEnts(); drawRing();
    const p = st.pos;
    if (!p || !shows(st.level)) { if (el.style.display !== 'none') el.style.display = 'none'; return; }
    const w = canvas.clientWidth, h = canvas.clientHeight, m = V.vp, y = worldY(p.y) + 1;
    const proj = (x, z) => {
      const cw = m[3] * x + m[7] * y + m[11] * z + m[15];
      return cw <= 0.01 ? null : [((m[0] * x + m[4] * y + m[8] * z + m[12]) / cw * 0.5 + 0.5) * w, (0.5 - (m[1] * x + m[5] * y + m[9] * z + m[13]) / cw * 0.5) * h];
    };
    const a = proj(p.x, p.z);
    if (!a || a[0] < -40 || a[0] > w + 40 || a[1] < -40 || a[1] > h + 40) { el.style.display = 'none'; return; }
    const far = Math.hypot(p.x - V.eye[0], y - V.eye[1], p.z - V.eye[2]), step = Math.max(1, far * 0.03);
    const b = proj(p.x + st.dir[0] * step, p.z + st.dir[1] * step);
    if (b && Math.hypot(b[0] - a[0], b[1] - a[1]) > 0.3) {
      const turn = 'rotate(' + (Math.atan2(b[0] - a[0], a[1] - b[1]) * 180 / Math.PI).toFixed(1) + ')';
      arrow.setAttribute('transform', turn); wings.setAttribute('transform', turn);
    }
    // en l'air : trait jusqu'à l'ombre au sol, hauteur écrite à mi-chemin (dans la loupe, à l'échelle de la loupe)
    const fly = air.on;
    if (fly !== el.classList.contains('vol')) el.classList.toggle('vol', fly);
    const known = fly && air.gy !== null ? '' : 'none';      // sol inconnu (abîme, hors de la vue « Tout ») : des ailes, sans trait ni hauteur
    if (high.style.display !== known) high.style.display = known;
    if (fly && air.gy === null) { if (stem.style.display !== 'none') stem.style.display = shade.style.display = 'none'; }
    else if (fly) {
      const gw = m[3] * p.x + m[7] * air.gy + m[11] * p.z + m[15], k = lensNow ? lensNow.z : 1;
      let gx = 0, gy = 0;
      if (gw > 0.01) {
        gx = (((m[0] * p.x + m[4] * air.gy + m[8] * p.z + m[12]) / gw * 0.5 + 0.5) * w - a[0]) * k;
        gy = ((0.5 - (m[1] * p.x + m[5] * air.gy + m[9] * p.z + m[13]) / gw * 0.5) * h - a[1]) * k;
      }
      const seen = gw > 0.01 ? '' : 'none';
      if (stem.style.display !== seen) stem.style.display = shade.style.display = seen;
      stem.setAttribute('x2', gx.toFixed(1)); stem.setAttribute('y2', gy.toFixed(1));
      shade.setAttribute('cx', gx.toFixed(1)); shade.setAttribute('cy', gy.toFixed(1)); shade.setAttribute('ry', Math.max(1.5, 8 * Math.sin(cam.pitch)).toFixed(1));
      const t = air.h >= 1000 ? (air.h / 1000).toFixed(1).replace('.', DECIMAL) + ' km' : Math.round(air.h) + ' m';
      if (high.textContent !== t) high.textContent = t;
      high.style.transform = 'translate(' + (gx / 2 + 14).toFixed(1) + 'px, calc(' + (gy / 2).toFixed(1) + 'px - 50%))';
    }
    // cône : un secteur posé à plat à la hauteur de Link, dans la direction où regarde la caméra du jeu
    let d = '';
    const look = st.look, flat = look ? Math.hypot(look[0], look[2]) : 0;
    if (st.cone && !follow.view && flat > 0.05) {
      const a0 = Math.atan2(look[0], look[2]), len = Math.max(4, far * CONE_PX), pts = [];
      let ok = true;
      for (let i = 0; i <= 8 && ok; i++) {
        const t = a0 + CONE_HALF * (i / 4 - 1), q = proj(p.x + Math.sin(t) * len, p.z + Math.cos(t) * len);
        if (q) pts.push((q[0] - a[0]).toFixed(1) + ' ' + (q[1] - a[1]).toFixed(1)); else ok = false;      // un bord passe derrière l'oeil : pas de cône
      }
      if (ok) {
        d = 'M0 0L' + pts.join('L') + 'Z';
        const mid = pts[4].split(' ');
        grad.setAttribute('x2', mid[0]); grad.setAttribute('y2', mid[1]);
      }
    }
    if (cone.getAttribute('d') !== d) cone.setAttribute('d', d);
    el.style.display = '';
    el.style.transform = 'translate(' + a[0].toFixed(1) + 'px, ' + a[1].toFixed(1) + 'px)';
  };

  let resume = false;
  try { resume = sessionStorage.getItem(RESUME) === '1'; sessionStorage.removeItem(RESUME); } catch (e) { /* stockage indisponible */ }
  if (resume) start();
  refresh();
  poll();
  pollEnts();
  pollDragons();
})();
