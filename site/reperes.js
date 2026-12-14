'use strict';
// Repères de la carte : sanctuaires, tours, relais, villages, puits, grottes, abîmes, géoglyphes, noms de lieux.
// Données : reperes.json de la carte affichée (MARK_DATA, produit par tools/reperes.exe). S'appuie sur l'état global de app.js (cam, V, ui…).
(() => {
  const GROUPS = [
    { id: 'shrine', label: t('Sanctuaires'), cats: ['shrine'], on: true },
    { id: 'tower', label: t('Tours'), cats: ['tower'], on: true },
    { id: 'stable', label: tc('Relais', 'pluriel'), cats: ['stable'], on: true },
    { id: 'city', label: t('Villages et donjons'), cats: ['city', 'dungeon'], on: true },
    { id: 'root', label: t('Racines de lumière'), cats: ['root'], on: true },
    { id: 'chasm', label: t('Abîmes'), cats: ['chasm'], on: true },
    { id: 'tear', label: t('Géoglyphes'), cats: ['tear'], on: true },
    { id: 'well', label: tc('Puits', 'pluriel'), cats: ['well'], on: true },
    { id: 'cave', label: t('Grottes'), cats: ['cave'], on: true },
    { id: 'shop', label: t('Boutiques'), cats: ['shop'], on: false },
    { id: 'place', label: t('Noms de lieux'), cats: ['place1', 'place2', 'place3'], on: true },
    { id: 'gacha', label: t('Générateurs'), cats: ['gacha'], on: true },
    { id: 'smelt', label: t('Golems raffineurs'), cats: ['smelt'], on: true },
    { id: 'battery', label: t('Générateurs de cellules'), cats: ['battery'], on: true },
    { id: 'korok', label: t('Korogus'), cats: ['korok'], on: false },
    // personnages qui donnent des quêtes annexes (data/quetes.json, tools/quetes.exe), état lu dans la partie
    { id: 'quest', label: t('Donneurs de quêtes'), cats: ['quest'], on: true },
    // posés par le joueur sur la carte du jeu, lus dans sa sauvegarde (voir « progression de la partie » plus bas)
    { id: 'stamp', label: t('Tampons du jeu'), cats: ['stamp'], on: true },
    { id: 'pin', label: t('Balises du jeu'), cats: ['pin'], on: true },
  ];
  // range : distance d'affichage ; near : distance sous laquelle le nom accompagne l'icône ; fly : distance d'arrivée
  const STYLE = {
    tower: { range: Infinity, near: 5000, prio: 9, fly: 900, kind: t('Tour') },
    city: { range: Infinity, near: 9000, prio: 8, fly: 1100, kind: t('Village') },
    dungeon: { range: Infinity, near: 9000, prio: 8, fly: 1500, kind: t('Donjon') },
    place1: { range: Infinity, prio: 7, fly: 3500, text: true, font: '600 13px Georgia, serif', kind: t('Lieu') },
    stable: { range: 16000, near: 3500, prio: 6, fly: 600, kind: t('Relais') },
    chasm: { range: 16000, near: 3500, prio: 6, fly: 900, kind: t('Abîme') },
    shrine: { range: 11000, near: 2200, prio: 5, fly: 500, kind: t('Sanctuaire') },
    root: { range: 11000, near: 2200, prio: 5, fly: 500, kind: t('Racine de lumière') },
    tear: { range: 16000, near: 3500, prio: 5, fly: 1400, kind: t('Géoglyphe') },
    place2: { range: 9000, prio: 4, fly: 2000, text: true, font: 'italic 12.5px Georgia, serif', kind: t('Lieu') },
    place3: { range: 3600, prio: 3, fly: 1200, text: true, font: 'italic 11.5px Georgia, serif', kind: t('Lieu') },
    well: { range: 4500, near: 1300, prio: 2, fly: 350, kind: t('Puits') },
    cave: { range: 4500, near: 1300, prio: 2, fly: 450, kind: t('Grotte') },
    shop: { range: 1500, near: 500, prio: 1, fly: 250, kind: t('Boutique') },
    gacha: { range: 9000, near: 1500, prio: 5, fly: 400, kind: t('Générateur') },
    smelt: { range: 9000, near: 2200, prio: 5, fly: 400, kind: t('Golem raffineur') },
    battery: { range: 11000, near: 2200, prio: 5, fly: 400, kind: t('Générateur de cellules') },
    korok: { range: 2600, prio: 1, fly: 250, kind: t('Korogu') },
    quest: { range: 11000, near: 1300, prio: 6, fly: 300, kind: t('Donneur de quêtes') },      // portée et priorité relevées le 2026-12-08 : à 4,5 km et priorité 4, aucun en vue d'ensemble
    stamp: { range: 16000, near: 1200, prio: 6, fly: 500, kind: t('Tampon') },
    pin: { range: Infinity, near: 3500, prio: 8, fly: 500, kind: t('Balise') },
  };
  const MAX_SHOWN = 260;
  const LAY_NAME = ['', t('Ciel'), t('Profondeurs')];
  const SEP = t(' : ');      // « Sorte : nom » ; traduit une seule fois (i18n.js)
  // icônes du jeu (tools/images.exe icones) : fichier par catégorie, sauf boutiques et temples qui portent le leur
  const ICON = { root: 'root', shrine: 'shrine', tower: 'tower', stable: 'stable', city: 'village', dungeon: 'castle', well: 'well', cave: 'cave', chasm: 'chasm', tear: 'tear', shop: 'shop-general',
    gacha: 'gacha', smelt: 'smelt', battery: 'battery', korok: 'korok', stamp: 'stamp-6', pin: 'pin-1', quest: 'quest' };
  const ICON_PX = 0.8, ICON_MAX = 46;     // pixels par unité d'écran du jeu (1080p), taille maximale
  let iconUnits = {};
  const iconSize = id => Math.round(Math.min(ICON_MAX, (iconUnits[id] || 40) * ICON_PX));

  const layer = document.getElementById('marks');
  const search = document.getElementById('search'), results = document.getElementById('results');
  const norm = s => s.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
  const enabled = {};
  let marks = [], selected = null, shownBefore = new Set(), anim = 0, flying = false;
  // progression de la partie (voir plus bas) : on = une sauvegarde a été lue ; mode : 'all', 'todo' (à faire) ou 'done' (fait)
  const game = { on: false, mode: 'all', t: '', date: '', b: new Set(), e: new Map(), own: [] };
  try { const m = localStorage.getItem('carte3d.progression'); if (m === 'todo' || m === 'done') game.mode = m; } catch (e) { /* stockage indisponible */ }
  window.__map.progression = () => (game.on ? game.mode : 'all');      // pour suivi.js : les Korogus en direct suivent le même filtre

  try { Object.assign(enabled, JSON.parse(localStorage.getItem('carte3d.reperes') || '{}')); } catch (e) { /* stockage indisponible */ }
  for (const g of GROUPS) if (typeof enabled[g.id] !== 'boolean') enabled[g.id] = g.on;
  const catGroup = {};
  for (const g of GROUPS) for (const c of g.cats) catGroup[c] = g.id;

  // ───────── affichage ─────────

  function element(k) {
    if (k.el) return k.el;
    const d = document.createElement(k.s.text ? 'div' : 'button');
    d.className = 'mk mk-' + k.cat + (k.s.text ? ' mk-text' : ' mk-icon');
    if (k.s.text) d.textContent = k.name;
    else {
      d.innerHTML = '<img alt="" draggable="false"><span></span>';
      d.firstChild.src = 'data/icones/' + k.icon + '.png';
      d.firstChild.width = d.firstChild.height = k.size;
      d.style.setProperty('--s', k.size + 'px');      // place de la coche « fait »
      d.lastChild.textContent = k.label || k.name;
      d.setAttribute('aria-label', k.own || k.s.kind === k.name ? k.label || k.name : k.s.kind + SEP + k.name);      // sans redite : « Générateur : Planeur, Turbine », pas « Générateur : Générateur »
      d.addEventListener('click', () => select(k));
      d.addEventListener('contextmenu', e => { e.preventDefault(); e.stopPropagation(); goOpen(e, k); });
    }
    layer.appendChild(d);
    return k.el = d;
  }

  // Le relief cache-t-il le repère ? On échantillonne le segment oeil -> repère.
  function occluded(k, gy, d) {
    const e = V.eye, ty = gy + 12, tol = 6 + d * 0.012;
    const test = () => {
      for (let i = 1; i < 15; i++) {
        const t = i / 15;
        if (groundHeight(e[0] + (k.x - e[0]) * t, e[2] + (k.z - e[2]) * t) * ui.exag > e[1] + (ty - e[1]) * t + tol) return true;
      }
      return false;
    };
    return k.lay === 2 && deepReady() ? inDeep(test) : test();      // vue « Tout » : un repère des Profondeurs n'est caché que par leur relief
  }

  window.drawMarks = function () {
    const w = canvas.clientWidth, h = canvas.clientHeight, m = V.vp, e = V.eye, cand = [], zoom = lensNow ? lensNow.z : 1;
    const focus = LAYER.stack && deepFocus();      // vue « Tout » : on regarde les Profondeurs, seuls leurs repères sont montrés (et jamais sinon)
    questLive();      // donneurs que le jeu envoie : à leur position du moment
    for (const k of marks) {
      const forced = k === selected;
      if (LAYER.stack && (k.lay === 2) !== focus && !(forced && k.lay !== 2)) continue;
      // donneur de quêtes près de Link (son entité est envoyée par le jeu) : montré même si sa catégorie est décochée
      if (!forced && !enabled[catGroup[k.cat]] && !(k.cat === 'quest' && k.live)) continue;
      if (k.cat === 'quest' && !forced && (k.st === undefined || (k.st === 2 && game.mode !== 'done'))) continue;
      // filtre « à faire » / « fait » : les repères dont le jeu ne note pas l'état ne se montrent que sous « Tout »
      if (!forced && game.on && game.mode !== 'all' && !k.own && (k.st === undefined || (game.mode === 'todo') === (k.st === 2))) continue;
      if (!forced && k.lay === 1 && skyHidden()) continue;     // coupe descendue à la Surface : le ciel est masqué, ses repères aussi
      const dh = Math.hypot(k.x - e[0], k.z - e[2]);
      if (!forced && dh > k.s.range * zoom) continue;
      const gy = k.live ? liveY(k.live) : markHeight(k), far = Math.hypot(dh, gy - e[1]);
      if (!forced && far > k.s.range * zoom) continue;
      const cw = m[3] * k.x + m[7] * gy + m[11] * k.z + m[15];
      if (cw <= 0.01) continue;
      // loupe du suivi de Link : dans son rond, le repère est à sa place grossie, et compte comme vu d'autant plus près
      const lp = lensXY(((m[0] * k.x + m[4] * gy + m[8] * k.z + m[12]) / cw * 0.5 + 0.5) * w, (0.5 - (m[1] * k.x + m[5] * gy + m[9] * k.z + m[13]) / cw * 0.5) * h);
      if (!lp) continue;
      const sx = lp[0], sy = lp[1], d = far / lp[2];
      if (!forced && d > k.s.range) continue;
      if (sx < -30 || sx > w + 30 || sy < -10 || sy > h + 30) continue;
      cand.push({ k, sx, sy, d, far, gy, forced, ppm: h / (2 * V.tanY * cw) * lp[2] });
    }
    cand.sort((a, b) => (b.forced - a.forced) || (b.k.s.prio - a.k.s.prio) || (a.d - b.d));
    const placed = [], shown = new Set();
    for (const c of cand) {
      if (placed.length >= MAX_SHOWN) break;
      const k = c.k, near = c.forced || (k.s.near && c.d < k.s.near);
      if (k.cat === 'quest') questSize(k, c.ppm);
      const r = k.s.text ? [c.sx - k.w / 2 - 3, c.sy - 9, c.sx + k.w / 2 + 3, c.sy + 9]
        : [c.sx - k.size * 0.4, c.sy - k.size * 0.4, c.sx + k.size * 0.4 + (near ? k.w + 12 : 0), c.sy + k.size * 0.4];
      if (!c.forced) {
        let hit = false;
        // un donneur que le jeu envoie (près de Link) n'est pas écarté par un voisin
        if (!k.live) for (const p of placed) if (r[0] < p[2] && r[2] > p[0] && r[1] < p[3] && r[3] > p[1]) { hit = true; break; }
        if (hit || (typeof k.hy !== 'number' && occluded(k, c.gy, c.far))) continue;      // un tampon posé depuis la carte reste montré, même sous le relief (grotte)
      }
      placed.push(r);
      const el = element(k);
      el.style.display = '';
      el.style.transform = k.s.text
        ? 'translate(calc(' + c.sx.toFixed(1) + 'px - 50%), calc(' + c.sy.toFixed(1) + 'px - 50%))'
        : 'translate(' + (c.sx - k.size / 2).toFixed(1) + 'px, ' + (c.sy - k.size / 2).toFixed(1) + 'px)';
      el.classList.toggle('near', !!near);
      el.classList.toggle('sel', c.forced);
      el.classList.toggle('done', game.on && k.st === 2 && k.cat !== 'quest');      // donneur dont tout est fait : anneau vert de son icône, pas de coche
      shown.add(k);
    }
    for (const k of shownBefore) if (!shown.has(k)) k.el.style.display = 'none';
    shownBefore = shown;
  };

  // ───────── donneurs de quêtes suivis en direct (2026-12-08) ─────────
  // Le jeu envoie les entités proches de Link (suivi.js, window.__ents, lues dans sa mémoire). Un donneur dont l'acteur
  // y est prend sa position du moment (il marche, son point le suit) ; sinon il revient à sa place fixe (quetes.json).
  // Un seul point par personnage : suivi.js ne dessine pas l'entité reliée à un donneur que ce panneau montre
  // (window.questEnts, numéros d'entité : deux entités du jeu peuvent porter le même nom d'acteur, l'autre reste dessinée).
  // Taille : celle de la pastille des entités, rayon 2 à 5 px selon la distance (QUEST_PX = côté de l'icône à 5 px).
  const QUEST_PX = 16, qByActor = new Map();
  window.questEnts = new Set();
  const liveY = o => (o.y - LAYER.base) * ui.exag + 0.6;      // comme suivi.js (worldY + 0,6)
  const questShows = k => (enabled[catGroup.quest] || !!k.live) && k.st !== undefined && !(k.st === 2 && game.mode !== 'done')
    && !(game.on && game.mode !== 'all' && (game.mode === 'todo') === (k.st === 2));
  // relie chaque donneur à son entité (la plus proche de sa place fixe s'il y en a plusieurs) ; vrai si un lien a changé
  function questLive() {
    const en = window.__ents, best = new Map(), qa = window.questEnts;
    if (en && en.map.size) for (const o of en.map.values()) {
      const k = qByActor.get(o.name); if (!k) continue;
      const b = best.get(k), d = Math.hypot(o.x - k.fx, o.z - k.fz);
      if (!b || d < b[1]) best.set(k, [o, d]);
    }
    let changed = false; qa.clear();
    for (const k of qByActor.values()) {
      const b = best.get(k), o = b ? b[0] : null;
      if (o !== (k.live || null)) { k.live = o; changed = true; }
      if (o) { k.x = o.x; k.z = o.z; } else if (k.x !== k.fx || k.z !== k.fz) { k.x = k.fx; k.z = k.fz; }
      if (o && questShows(k)) qa.add(o.id);
    }
    return changed;
  }
  function questSize(k, ppm) {
    const s = Math.round(Math.max(2, Math.min(5, 1.6 + ppm * 1.4)) / 5 * QUEST_PX);
    if (s === k.size) return;
    k.size = s;
    if (k.el) { const im = k.el.firstChild; im.width = im.height = s; k.el.style.setProperty('--s', s + 'px'); }
  }
  // appelé par suivi.js quand les entités bougent sans que la carte soit redessinée : on ne déplace que les points des
  // donneurs suivis déjà montrés (pas de nouveau tri des repères) ; un lien gagné ou perdu redessine tout
  window.questMove = function () {
    if (questLive()) { dirty = true; return; }
    const w = canvas.clientWidth, h = canvas.clientHeight, m = V.vp;
    for (const k of shownBefore) {
      if (!k.live) continue;
      const gy = liveY(k.live), cw = m[3] * k.x + m[7] * gy + m[11] * k.z + m[15];
      if (cw <= 0.01) continue;
      const lp = lensXY(((m[0] * k.x + m[4] * gy + m[8] * k.z + m[12]) / cw * 0.5 + 0.5) * w, (0.5 - (m[1] * k.x + m[5] * gy + m[9] * k.z + m[13]) / cw * 0.5) * h);
      if (!lp) continue;
      questSize(k, h / (2 * V.tanY * cw) * lp[2]);
      k.el.style.transform = 'translate(' + (lp[0] - k.size / 2).toFixed(1) + 'px, ' + (lp[1] - k.size / 2).toFixed(1) + 'px)';
    }
  };

  // ───────── déplacement vers un repère ─────────

  function flyTo(x, z, dist) {
    cancelAnimationFrame(anim); flying = true;
    const from = { x: cam.x, z: cam.z, d: cam.dist }, travel = Math.hypot(x - cam.x, z - cam.z);
    const bump = Math.max(0, travel * 0.55 - Math.max(from.d, dist));       // on prend de la hauteur pour les longs trajets
    const dur = Math.min(2600, 700 + travel * 0.25), t0 = performance.now();
    const step = now => {
      const t = Math.min(1, (now - t0) / dur), s = t * t * (3 - 2 * t);
      cam.x = from.x + (x - from.x) * s; cam.z = from.z + (z - from.z) * s;
      cam.dist = Math.exp(Math.log(from.d) + (Math.log(dist) - Math.log(from.d)) * s) + bump * Math.sin(Math.PI * t);
      clampCam();
      if (t < 1) anim = requestAnimationFrame(step); else flying = false;
    };
    anim = requestAnimationFrame(step);
    return dur;      // durée du trajet (ms) : le faisceau de « Aller ici et orbiter » se cale dessus
  }
  // Reprendre la main (glisser, touches de déplacement) arrête le trajet et l'orbite ; la molette n'arrête que le trajet.
  const stopFly = () => { cancelAnimationFrame(anim); flying = false; };
  const manual = () => { stopFly(); orbit.on = false; };
  canvas.addEventListener('pointerdown', manual, { capture: true });
  window.addEventListener('carte:manuel', manual);
  canvas.addEventListener('wheel', () => { if (flying) manual(); }, { capture: true });
  window.addEventListener('keydown', e => { if (e.key === 'Escape' && orbit.on) { orbit.on = false; dirty = true; } if (e.key === 'Escape') stampCancel(); });

  // orbite autour du repère choisi : option cochée par défaut, mémorisée par le navigateur
  const orbitBox = document.getElementById('orbit');
  try { const v = localStorage.getItem('carte3d.orbite'); if (v !== null) orbitBox.checked = v === '1'; } catch (e) { /* stockage indisponible */ }
  orbitBox.addEventListener('change', () => {
    try { localStorage.setItem('carte3d.orbite', orbitBox.checked ? '1' : '0'); } catch (e) { /* stockage indisponible */ }
    if (!orbitBox.checked) orbit.on = false; else if (selected) select(selected);
    dirty = true;
  });

  // la case « Sous le sol » vient d'être cochée : si un repère est choisi, on vise sa hauteur réelle
  window.addEventListener('carte:sous-sol', () => { if (under.on && selected && selected.y) { cam.y = under.hint = selected.y * ui.exag; cam.vy = 0; under.deep = selected.lay === 2; dirty = true; } });

  function select(k) {
    selected = k;
    stampSel();
    if (k && typeof followStop === 'function') followStop();      // aller à un repère arrête le suivi de Link
    if (k) { cam.up = 0; cam.sky = false; }
    if (k) flyTo(k.x, k.z, Math.min(Math.max(cam.dist, 150), k.s.fly));
    if (k && LAYER.isles) isles.last = markHeight(k) / ui.exag;      // ciel : on monte à la hauteur de l'île du repère
    if (k && LAYER.stack) {
      if (k.lay === 2) {
        // repère des Profondeurs : il faut les voir. Si la coupe ne les montre pas déjà, on passe par la vue sous le sol.
        const box = document.getElementById('under');
        if (!deepOnly() && !under.on && box) { box.checked = true; box.dispatchEvent(new Event('change')); }
        under.deep = true;
      } else {
        under.deep = false;
        // repère du ciel : le point visé monte à la hauteur de l'île
        if (k.lay === 1 && !under.on) { try { cam.up = Math.max(0, Math.min(VIEW_MAX, markHeight(k) / ui.exag - groundHeight(k.x, k.z))); cam.sky = true; isles.last = markHeight(k) / ui.exag; } catch (e) { /* relief pas encore chargé */ } }
      }
    }
    if (k && under.on && k.y) { cam.y = under.hint = k.y * ui.exag; cam.vy = 0; }     // sous le sol, on vise le repère lui-même (entrée de grotte, puits…) et non le relief
    orbit.on = orbit.ease = !!k && orbitBox.checked;
    dirty = true;
  }

  // ───────── menu du clic droit ─────────
  // Aller à un point et orbiter autour, comme si un repère y était posé et que la caméra s'y déplaçait,
  // sans rien montrer de ce repère. Un clic droit sans glisser (glisser = tourner la vue) ouvre le menu sous le curseur ;
  // le point retenu est celui du relief ou de l'île sous le curseur au moment du clic. Le menu sert aussi à poser un tampon
  // ou une balise, se téléporter (sanctuaire ou tour débloqués), et, sur un donneur de quêtes, la liste de ses quêtes.
  // Balisage et classes : session design (side-session-notes, menu-clic-droit.md) ; le style est dans index.html et laiton.css.
  const goMenu = document.createElement('div');
  goMenu.id = 'goMenu'; goMenu.className = 'panel'; goMenu.setAttribute('role', 'menu'); goMenu.hidden = true;
  document.body.appendChild(goMenu);
  let goDown = null, goPoint = null, goStamp = null, goMark = null, goBeam = 0, goBusy = false;
  const goClose = () => { if (!goMenu.hidden) { goMenu.hidden = true; goPoint = goStamp = goMark = null; } };
  const esc = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const cap = s => s.charAt(0).toUpperCase() + s.slice(1);
  const goItem = (act, text) => '<button type="button" role="menuitem" class="ctx-item" data-act="' + act + '">' + text + '</button>';
  const goGrid = (act, title, cls, list) => '<div class="ctx-group"><span class="ctx-label">' + title + '</span><div class="ctx-grid' + cls + '" role="group">'
    + list.map(([t, icon, name, aria]) => '<button type="button" role="menuitem" aria-label="' + esc(aria) + '" data-act="' + act + '" data-t="' + t + '"><img src="data/icones/' + icon + '.png" alt=""><span>' + esc(name) + '</span></button>').join('')
    + '</div></div>';
  // téléportation : sanctuaire ou tour dont le voyage rapide est débloqué (lieu visité), jeu en marche.
  // Déplacement direct (sans animation ni chargement) : le seul possible,
  // le vrai voyage rapide du jeu n'étant pas faisable (il faudrait faire exécuter du code au jeu). false = menu sans « Se téléporter ici ».
  const WARP_ON = true;
  const canWarp = k => WARP_ON && game.ecrire && !!k &&(k.cat === 'shrine' || k.cat === 'tower') && !!k.id && k.st >= 1 && !!game.live;
  function goFill() {
    const k = goMark, h = [];
    if (k && k.cat === 'quest') {
      const qs = questList(k);
      h.push('<div class="ctx-head"><img src="data/icones/' + k.icon + '.png" alt=""><div><strong>' + esc(k.name) + '</strong><small>' + qs.length + (qs.length > 1 ? t(' quêtes') : t(' quête')) + '</small></div></div>',
        '<ul class="ctx-quests" aria-label="' + t('Quêtes de {0}', esc(k.name)) + '">'
        + qs.map(q => '<li class="quest" data-state="' + q.state + '"><b>' + esc(q.title) + '</b>' + (q.text ? '<p>' + esc(q.text) + '</p>' : '') + '</li>').join('') + '</ul>',
        '<hr class="ctx-sep">', goItem('orbit', t('Aller ici et orbiter')));
    } else {
      h.push(goItem('orbit', t('Aller ici et orbiter')));
      if (canWarp(k)) h.push(goItem('warp', t('Se téléporter ici')));
      if (game.ecrire && k && k.own && (k.cat === 'stamp' || (k.cat === 'pin' && k.slot !== undefined))) h.push(goItem('drop', k.cat === 'stamp' ? t('Retirer ce tampon') : t('Retirer cette balise')));
      if (goStamp && game.ecrire) {
        h.push('<hr class="ctx-sep">',
          goGrid('stamp', t('Poser un tampon ici'), '', STAMPS.slice(1).map((n, i) => [i + 1, 'stamp-' + (i + 1), n, t('Tampon {0}', n)])),
          goGrid('pin', t('Poser une balise ici'), ' pins', PINS.slice(1).map((n, i) => [i + 1, 'pin-' + (i + 1), cap(n), t('Balise {0}', n)])));
      }
    }
    h.push('<p class="ctx-status" role="status"></p>');
    goMenu.innerHTML = h.join('');
  }
  function goPlace(x, y) {
    const w = goMenu.offsetWidth, h = goMenu.offsetHeight;
    goMenu.style.left = Math.max(8, Math.min(innerWidth - w - 8, x + 2)) + 'px';
    goMenu.style.top = Math.max(8, Math.min(innerHeight - h - 8, y + 2)) + 'px';
  }
  // k : repère sous le clic (icône), sinon le point du relief sous le curseur
  function goOpen(e, k) {
    if (k) { const gy = k.live ? liveY(k.live) : markHeight(k); goPoint = [k.x, gy, k.z]; goStamp = k.cat === 'quest' ? null : [k.x, gy, k.z]; }
    else {
      const d = cursorRay(e.clientX, e.clientY), p = (under.on ? null : pick(d, true)) || planeHit(d, cam.y);
      if (!p) return;
      goPoint = p; goStamp = stampPoint(e.clientX, e.clientY);
    }
    goMark = k || null;
    goFill();
    goMenu.hidden = false;
    goPlace(e.clientX, e.clientY);
    const first = goMenu.querySelector('[role=menuitem]'); if (first) first.focus({ preventScroll: true });
  }
  function goSay(text, err) {
    const p = goMenu.querySelector('.ctx-status'); if (!p) return;
    p.textContent = text; p.classList.toggle('err', !!err);
    goPlace(parseFloat(goMenu.style.left) - 2, parseFloat(goMenu.style.top) - 2);      // le message agrandit le menu : il reste dans l'écran
  }
  canvas.addEventListener('pointerdown', e => { goClose(); goDown = e.button === 2 ? [e.clientX, e.clientY] : null; }, { capture: true });
  canvas.addEventListener('contextmenu', e => {
    const d0 = goDown; goDown = null;
    if (d0 && Math.hypot(e.clientX - d0[0], e.clientY - d0[1]) > 5) return;      // on a tourné la vue : pas de menu
    goOpen(e, null);
  });
  goMenu.addEventListener('contextmenu', e => e.preventDefault());
  goMenu.addEventListener('keydown', e => {
    if (e.key === 'Escape') { goClose(); canvas.focus(); e.stopPropagation(); }
    else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      const b = [...goMenu.querySelectorAll('[role=menuitem]')]; if (!b.length) return;
      b[(b.indexOf(document.activeElement) + (e.key === 'ArrowDown' ? 1 : b.length - 1)) % b.length].focus(); e.preventDefault(); e.stopPropagation();
    }
  });
  window.addEventListener('pointerdown', e => { if (!goMenu.contains(e.target)) goClose(); }, { capture: true });
  window.addEventListener('wheel', e => { if (!goMenu.contains(e.target)) goClose(); }, { capture: true, passive: true });      // la liste des quêtes défile
  window.addEventListener('blur', goClose);
  function goOrbit(p) {
    goClose(); canvas.focus();
    selected = null; stampSel();
    if (typeof followStop === 'function') followStop();
    // même réglage de hauteur que pour un repère : sur une île du ciel le point visé monte à sa hauteur, sinon il suit le sol
    let g = 0; try { g = groundHeight(p[0], p[2]) * ui.exag; } catch (err) { /* relief pas encore chargé */ }
    const high = p[1] - g >= BLUR_GAP;
    cam.up = 0; cam.sky = false;
    if (LAYER.isles) isles.last = p[1] / ui.exag;
    if (LAYER.stack && high && !under.on) { cam.up = Math.max(0, Math.min(VIEW_MAX, p[1] - g)); cam.sky = true; isles.last = p[1] / ui.exag; }
    if (under.on) { cam.y = under.hint = p[1]; cam.vy = 0; }
    const flyDur = flyTo(p[0], p[2], 500);      // arrivée à 500 m du point
    orbit.on = orbit.ease = true;
    // faisceau passager sur le point choisi (dessiné par suivi.js, beamList), le temps du trajet
    clearInterval(goBeam);
    const until = performance.now() + flyDur + 1100;      // calé sur le trajet de la caméra : plein pendant le vol, la sortie (1,1 s) commence à l'arrivée
    window.__orbitBeam = { x: p[0], y: p[1], z: p[2], from: performance.now(), until };
    goBeam = setInterval(() => { dirty = true; if (performance.now() > until + 100) { clearInterval(goBeam); window.__orbitBeam = null; } }, 16);
    dirty = true;
  }
  goMenu.addEventListener('click', async e => {
    const b = e.target.closest('button[data-act]'), p = goPoint, k = goMark, at = goStamp;
    if (!b || !p) return;
    const act = b.dataset.act, t = +b.dataset.t;
    if (act === 'orbit') { goOrbit(p); return; }
    if (goBusy) return;
    goBusy = true;
    try {
      if (act === 'warp') {
        goSay(tr('Voyage vers {0}…', k.name));
        const j = await post('teleporter?id=' + encodeURIComponent(k.id));
        goSay(j.ok ? tr('Link est arrivé : {0}.', k.name) : WARP_WHY[j.raison] || tr('Téléportation impossible ({0}).', tr(j.raison || 'serveur')), !j.ok);
      } else if (act === 'stamp' && at) {
        const lv = stampLevel(at);
        const j = await stampSend('op=poser&type=' + t + '&x=' + at[0].toFixed(1) + '&z=' + at[2].toFixed(1) + '&niveau=' + lv + (lv === 2 ? '' : '&y=' + (at[1] / ui.exag + LAYER.base).toFixed(1)));
        if (j) goSay(j.ok ? tr('Tampon « {0} » posé. ', STAMPS[t]) + (j.direct ? tr('Il est déjà sur la carte du jeu.') : tr('Le jeu le montrera à son prochain chargement de la partie.')) : WHY[j.raison] || WHY.ecriture, !j.ok);
      } else if (act === 'pin' && at) {
        const lv = stampLevel(at);
        const y = lv === 2 && LAYER.stack ? at[1] / ui.exag - LAYER.deep.base : at[1] / ui.exag + LAYER.base;      // altitude du jeu au point cliqué
        const j = await pinSend('op=poser&type=' + t + '&x=' + at[0].toFixed(1) + '&y=' + y.toFixed(1) + '&z=' + at[2].toFixed(1));
        if (j) goSay(j.ok ? tr('Balise {0} posée. ', PINS[t]) + (j.direct ? tr('Elle est déjà sur la carte du jeu.') : tr('Le jeu la montrera à son prochain chargement de la partie.')) : PIN_WHY[j.raison] || WHY[j.raison] || WHY.ecriture, !j.ok);
      } else if (act === 'drop' && k) {
        const j = k.cat === 'stamp' ? await stampSend('op=retirer&i=' + k.slot + '&x=' + k.x + '&z=' + k.z) : await pinSend('op=retirer&i=' + k.slot + '&x=' + k.x + '&z=' + k.z);
        const what = k.cat === 'stamp' ? tr('Tampon retiré') : tr('Balise retirée');
        if (j) goSay(j.ok ? what + (j.direct ? tr(' de la carte du jeu.') : k.cat === 'stamp' ? tr('. Le jeu ne le montrera plus à son prochain chargement de la partie.') : tr('. Le jeu ne la montrera plus à son prochain chargement de la partie.')) : WHY[j.raison] || WHY.ecriture, !j.ok);
        if (j && j.ok) for (const o of goMenu.querySelectorAll('[data-act=drop]')) o.remove();
      }
    } finally { goBusy = false; }
  });
  async function post(url) {
    try { const r = await fetch(url, { method: 'POST', headers: { 'X-Carte': '1' } }); return await r.json(); } catch (e) { return { ok: false, raison: 'serveur' }; }
  }
  const WARP_WHY = {
    'destination pas encore debloquee': t('Ce lieu n’est pas encore débloqué dans ta partie.'),
    'jeu non lu en direct': t('Le jeu doit être lancé, avec ta partie chargée.'),
    'pas de Link': t('Aucune partie n’est chargée dans le jeu.'),
    'corps physique pas reconnu': t('La mémoire du jeu n’a pas la forme attendue : rien n’a été écrit.'),
    'corps physique introuvable': t('La mémoire du jeu n’a pas la forme attendue : rien n’a été écrit.'),
    'ecritures coupees': t('Le serveur de la carte est en lecture seule : ajoute « ecritures=oui » dans local.ini pour écrire dans le jeu.'),
    serveur: t('Le serveur de la carte ne sait pas encore téléporter (serveur à mettre à jour).'),
  };

  // La molette au-dessus d'une icône doit continuer à zoomer la carte.
  layer.addEventListener('wheel', e => {
    e.preventDefault();
    canvas.dispatchEvent(new WheelEvent('wheel', { deltaY: e.deltaY, deltaMode: e.deltaMode, clientX: e.clientX, clientY: e.clientY, cancelable: true }));
  }, { passive: false });

  // ───────── recherche ─────────

  let found = [], active = 0;
  function showResults() {
    const q = norm(search.value.trim()).split(/\s+/).filter(Boolean);
    results.textContent = '';
    found = [];
    if (q.length) {
      for (const k of marks) if (q.every(t => k.norm.includes(t))) found.push(k);
      found.sort((a, b) => (b.norm.startsWith(q[0]) - a.norm.startsWith(q[0])) || (b.s.prio - a.s.prio) || a.name.localeCompare(b.name, LANG));
      found = found.slice(0, 8);
    }
    active = 0;
    found.forEach((k, i) => {
      const li = document.createElement('li');
      li.setAttribute('role', 'option');
      li.innerHTML = '<span></span><small></small>';
      li.firstChild.textContent = k.label || k.name; li.lastChild.textContent = k.s.kind + (LAYER.stack && k.lay ? ' · ' + LAY_NAME[k.lay] : '');
      li.addEventListener('pointerdown', e => { e.preventDefault(); choose(i); });
      results.appendChild(li);
    });
    if (q.length && !found.length) { const li = document.createElement('li'); li.className = 'none'; li.textContent = t('Aucun lieu trouvé'); results.appendChild(li); }
    results.hidden = !q.length;
    highlight();
  }
  function highlight() { [...results.children].forEach((li, i) => li.classList.toggle('active', i === active && found.length > 0)); }
  function choose(i) {
    const k = found[i]; if (!k) return;
    search.value = k.name; results.hidden = true;
    select(k); search.blur();
  }
  search.addEventListener('input', () => { showResults(); if (!search.value.trim() && selected) { selected = null; orbit.on = false; dirty = true; } });
  search.addEventListener('focus', () => { if (search.value.trim()) showResults(); });
  search.addEventListener('blur', () => { results.hidden = true; });
  search.addEventListener('keydown', e => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); if (found.length) { active = (active + (e.key === 'ArrowDown' ? 1 : found.length - 1)) % found.length; highlight(); } }
    else if (e.key === 'Enter') choose(active);
    else if (e.key === 'Escape') { search.value = ''; results.hidden = true; selected = null; orbit.on = false; dirty = true; search.blur(); }
  });

  // ───────── chargement ─────────

  const json = url => fetch(url).then(r => r.ok ? r.json() : Promise.reject(r.status));
  const measure = document.createElement('canvas').getContext('2d');
  // id : nom du lieu dans le jeu (sert à lire son état dans la sauvegarde) ; fl : drapeaux que le jeu tient pour lui (voir
  // tools/reperes.cs) ; more : détail (contenu d'un générateur), ajouté au nom affiché et à la recherche
  function make(cat, name, x, y, z, lay, ic, id, fl, more) {
    const s = STYLE[cat];
    measure.font = s.font || '500 12px "Segoe UI", sans-serif';
    const icon = s.text ? null : ic || ICON[cat];
    const label = Array.isArray(more) && more.length ? name + SEP + more.join(', ') : null;
    return { cat, s, name, label, x, y, z, lay, icon, size: icon ? iconSize(icon) : 0, norm: norm(label || name), w: measure.measureText(label || name).width, el: null, id: id || '', fl: fl || 0 };
  }
  // Fichiers à charger : [adresse, carte (lay : 0 = celle du relief affiché, 1 = ciel, 2 = Profondeurs de la vue « Tout »), décalage vertical].
  const SOURCES = [[MARK_DATA, LAYER.isles ? 1 : 0, 0]];
  if (LAYER.stack) SOURCES.push([LAYER.sky.marks, 1, 0], [LAYER.deep.marks, 2, LAYER.deep.base]);
  Promise.all([Promise.all(SOURCES.map(q => json(q[0]).catch(err => { console.warn('Repères ' + q[0] + ' :', err); return null; }))), json('data/icones/icones.json').catch(() => ({})),
    json('data/quetes.json').catch(() => null)]).then(([files, units, quetes]) => {
    iconUnits = units;
    if (!files[0]) throw new Error(SOURCES[0][0]);
    marks = [];
    files.forEach((data, i) => {
      if (!data) return;
      const lay = SOURCES[i][1], dy = SOURCES[i][2];
      for (const [c, name, x, y, z, ic, id, fl, more] of data.marks) {
        const cat = data.categories[c];
        if (!STYLE[cat]) continue;
        const k = make(cat, name, x, y + dy, z, lay, ic, id, fl, more);
        rule(k);
        marks.push(k);
      }
    });
    // donneurs de quêtes : [personnage, x, y, z, niveau du jeu, nom, quêtes [hachage de l'état, titre, [[valeur, texte]…]]]
    if (quetes) {
      Q.ready = quetes.ready; Q.complete = quetes.complete; Q.notready = quetes.notready;
      for (const [actor, x, y, z, lv, name, qs] of quetes.p) {
        const lay = layOfLevel(lv);
        if (lay === null) continue;
        const k = make('quest', name || t('Personnage'), x, y, z, lay, 'quest-now', actor);      // nom des textes du jeu (tools/quetes.exe) ; jamais « Npc_… »
        k.quests = qs; k.fx = x; k.fz = z; k.size = QUEST_PX;
        qByActor.set(actor, k);
        marks.push(k);
      }
    }

    const box = document.getElementById('marksUI');
    for (const g of GROUPS) {
      const label = document.createElement('label');
      label.className = 'row check';
      label.innerHTML = '<span>' + (g.id === 'place' ? '<svg class="swatch" viewBox="0 0 16 16" aria-hidden="true"><use href="#i-place"/></svg>'
        : '<img class="swatch" alt="" src="data/icones/' + ICON[g.cats[0]] + '.png">') + '</span><input type="checkbox">';
      label.firstChild.append(g.label + ' ');
      g.small = document.createElement('small'); label.firstChild.append(g.small);
      const input = label.lastChild;
      input.checked = enabled[g.id];
      input.addEventListener('change', () => {
        enabled[g.id] = input.checked; dirty = true;
        try { localStorage.setItem('carte3d.reperes', JSON.stringify(enabled)); } catch (e) { /* stockage indisponible */ }
      });
      g.row = label;
      box.appendChild(label);
    }
    counts();
    document.getElementById('marksSection').hidden = false;
    search.disabled = false;
    window.__map.marks = marks;
    dirty = true;
    poll();
  }).catch(err => console.warn('Repères indisponibles :', err));

  // ───────── progression de la partie ─────────
  // Le serveur (tools/partie.cs) lit la sauvegarde la plus récente du jeu et donne les drapeaux posés : b = hachages des
  // booléens vrais, e = énumérations [hachage, hachage de la valeur]. Le nom du drapeau de chaque repère est connu (rule) ;
  // haché ici comme dans le jeu (MurmurHash3 32 bits). État d'un repère : 2 = fait, 1 = trouvé mais pas fini, 0 = à faire,
  // undefined = le jeu ne le note pas. La sauvegarde est relue toutes les 15 s : la carte suit donc les sauvegardes
  // automatiques du jeu, sans rien à faire.
  function mm3(s) {
    let h = 0, i = 0, k;
    const n = s.length & ~3, mix = v => { v = Math.imul(v, 0xcc9e2d51); v = (v << 15) | (v >>> 17); return Math.imul(v, 0x1b873593); };
    for (; i < n; i += 4) {
      k = s.charCodeAt(i) | (s.charCodeAt(i + 1) << 8) | (s.charCodeAt(i + 2) << 16) | (s.charCodeAt(i + 3) << 24);
      h ^= mix(k); h = (h << 13) | (h >>> 19); h = (Math.imul(h, 5) + 0xe6546b64) | 0;
    }
    k = 0;
    if ((s.length & 3) === 3) k ^= s.charCodeAt(i + 2) << 16;
    if ((s.length & 3) >= 2) k ^= s.charCodeAt(i + 1) << 8;
    if ((s.length & 3) >= 1) { k ^= s.charCodeAt(i); h ^= mix(k); }
    h ^= s.length; h ^= h >>> 16; h = Math.imul(h, 0x85ebca6b); h ^= h >>> 13; h = Math.imul(h, 0xc2b2ae35); h ^= h >>> 16;
    return h >>> 0;
  }
  const H_CLEAR = mm3('Clear'), H_OPEN = mm3('Open');
  // Lieux que le jeu note comme visités. Les petits lieux, les boutiques, les golems raffineurs et les générateurs de cellules
  // ont bien un drapeau, mais le jeu ne le pose pas (sauvegarde du 2026-12-06 : 1 petit lieu sur 416, aucune boutique) :
  // ils restent sans état.
  const VISITED = new Set(['place1', 'place2', 'city', 'stable', 'dungeon', 'chasm', 'well', 'cave']);
  function rule(k) {
    const id = k.id, B = n => ['b', mm3(n)], E = (n, v) => ['e', mm3(n), v];
    if (!id) return;
    if (k.cat === 'shrine') { k.done = E('DungeonState.' + id, H_CLEAR); k.seen = B('IsVisitLocation.' + id); }      // terminé ; trouvé
    else if (k.cat === 'root') k.done = E('ArrivalPointState.' + id, H_OPEN);
    else if (k.cat === 'tower') { k.done = B('IsOpenCannon.' + id); k.seen = B('IsVisitLocation.' + id); }             // carte de la région révélée
    else if (k.cat === 'tear') k.done = B('Complete_' + id);
    else if (k.cat === 'korok') { if (k.fl & 4) k.done = id.startsWith('IsAppearKorok.') ? B(id) : E(id, H_CLEAR); }
    else if (k.cat === 'cave' && (k.fl & 2)) { k.done = B('IsGetCaveMasterMedal.' + id); k.seen = B('IsVisitLocation.' + id); }      // gemme de la grotte ; visitée
    else if ((k.fl & 1) && VISITED.has(k.cat)) k.done = B('IsVisitLocation.' + id);
  }
  const test = r => r[0] === 'b' ? game.b.has(r[1]) : game.e.get(r[1]) === r[2];
  function apply() {
    for (const k of marks) {
      if (k.cat === 'quest') { questApply(k); continue; }
      k.st = !k.done ? undefined : test(k.done) ? 2 : k.seen && test(k.seen) ? 1 : 0;
    }
  }
  // ----- donneurs de quêtes -----
  // État d'une quête : l'Enum « Step_<quête> » de la partie, dont la valeur est le hachage du nom de l'étape (NotReady,
  // Ready, Step1…, Complete). Ready = proposée (« ! » rouge du jeu) ; Complete = faite ; NotReady = pas encore
  // proposée : masquée (rien à faire pour l'instant, et pas de révélation) ; toute autre étape = en cours.
  // Repère montré si le personnage a une quête à proposer (icône rouge) ou en cours (icône dorée) ; si tout est fait :
  // état « fait », montré seulement sous « Fait ».
  const Q = { ready: 0, complete: 0, notready: 0 };
  function questStateOf(h) {
    const v = game.e.get(h);
    return v === undefined || v === Q.notready ? null : v === Q.ready ? 'todo' : v === Q.complete ? 'done' : 'now';
  }
  function questApply(k) {
    let todo = 0, now = 0, done = 0;
    for (const q of k.quests) { const s = questStateOf(q[0]); if (s === 'todo') todo++; else if (s === 'now') now++; else if (s === 'done') done++; }
    k.st = todo || now ? 0 : done ? 2 : undefined;
    const ic = todo ? 'quest' : now ? 'quest-now' : 'quest-done';      // « ! » rouge seulement s'il y a une quête à proposer
    if (k.icon !== ic) {
      k.icon = ic;      // la taille, elle, suit la distance (questSize)
      if (k.el) k.el.firstChild.src = 'data/icones/' + ic + '.png';
    }
  }
  // quêtes du menu : en cours, puis à proposer, puis faites ; résumé = texte du jeu de l'étape en cours, de la première
  // étape pour une quête à proposer, de la fin (Complete) pour une quête faite
  function questList(k) {
    const order = { now: 0, todo: 1, done: 2 }, out = [];
    for (const [h, title, steps] of k.quests) {
      const st = questStateOf(h); if (!st) continue;
      const v = game.e.get(h), first = steps.find(x => x[0] !== Q.complete);
      const tx = st === 'now' ? steps.find(x => x[0] === v) || first : st === 'done' ? steps.find(x => x[0] === Q.complete) || first : first;
      out.push({ state: st, title: title || t('Quête'), text: tx ? tx[1] : '' });
    }
    return out.sort((a, b) => order[a.state] - order[b.state]);
  }
  // Compteurs du panneau : « faits / suivis » quand une partie est lue, sinon le nombre de repères
  function counts() {
    let done = 0, all = 0;
    for (const g of GROUPS) {
      if (!g.row) continue;
      let n = 0, t = 0, d = 0;
      for (const k of marks) if (catGroup[k.cat] === g.id) { n++; if (k.st !== undefined) { t++; if (k.st === 2) d++; } }
      g.row.style.display = n ? '' : 'none';
      // donneurs : le nombre de ceux que le filtre montre (à proposer ou en cours ; sous « Fait », ceux dont tout est fait)
      if (g.id === 'quest' && game.on) { let v = 0; for (const k of marks) if (k.cat === 'quest' && k.st !== undefined && (k.st === 2) === (game.mode === 'done')) v++; g.small.textContent = v; }
      else g.small.textContent = game.on && t ? d + ' / ' + t : n;
      if (g.id !== 'quest') { done += d; all += t; }      // les donneurs ne comptent pas dans le total de la partie
    }
    const info = document.getElementById('gameInfo');
    if (info && game.on) {
      const when = new Date(game.date), today = when.toDateString() === new Date().toDateString();
      // jeu lancé : la partie est lue en direct dans sa mémoire ; sinon dans la dernière sauvegarde
      const hour = () => when.toLocaleTimeString(LOCALE, { hour: '2-digit', minute: '2-digit' });
      info.textContent = (game.direct ? t('Partie lue en direct dans le jeu') : today ? t('Partie lue dans la sauvegarde de {0}', hour())
        : t('Partie lue dans la sauvegarde du {0} à {1}', when.toLocaleDateString(LOCALE, { day: 'numeric', month: 'long' }), hour())) + ' · ' + t('{0} / {1} faits ({2} %)', done, all, all ? Math.round(done / all * 100) : 0);
    }
  }
  // niveau du jeu (0 ciel, 1 surface, 2 Profondeurs) -> carte du repère (lay) ; null : pas sur la carte affichée
  function layOfLevel(l) { return LAYER.stack ? (l === 0 ? 1 : l === 2 ? 2 : 0) : LAYER.isles ? (l === 0 ? 1 : null) : LAYER.dark ? (l === 2 ? 0 : null) : (l === 1 ? 0 : null); }
  // Tampons et balises posés sur la carte du jeu : des repères comme les autres, refaits à chaque lecture
  const STAMPS = ['', t('Épée'), t('Marmite'), tc('Personnage', 'tampon'), t('Losange'), t('Cœur'), t('Étoile'), t('Coffre'), t('Crâne'), t('Feuille'), t('Minerai')];
  const PINS = ['', t('rouge'), t('bleue'), t('jaune'), t('verte'), t('violette'), t('bleu clair')];
  function ownMarks(j) {
    for (const k of game.own) { if (k.el) k.el.remove(); shownBefore.delete(k); if (selected === k) selected = null; }
    marks = marks.filter(k => !k.own);
    game.own = [];
    const layOf = layOfLevel;
    const add = (k) => { k.own = true; game.own.push(k); };
    for (const [t, x, z, l, i, hy] of j.tampons || []) {
      const lay = layOf(l);
      // slot : case du tampon dans la sauvegarde ; hy : altitude retenue par serveur.exe pour un tampon posé depuis la carte
      if (lay !== null && STAMPS[t]) { const k = make('stamp', tr('Tampon : ') + STAMPS[t], x, l === 2 ? -400 : 0, z, lay, 'stamp-' + t); k.slot = i; if (typeof hy === 'number') k.hy = hy; add(k); }
    }
    for (const [t, x, y, z, i] of j.balises || []) {
      const lay = layOf(y < -100 ? 2 : y > 950 ? 0 : 1);
      // i : case de la balise dans la partie (pour la retirer), donnée par les serveurs récents
      if (lay !== null && PINS[t]) { const k = make('pin', tr('Balise {0}', PINS[t]), x, y, z, lay, 'pin-' + t); if (typeof i === 'number') k.slot = i; add(k); }
    }
    marks.push(...game.own);
    window.__map.marks = marks;
    stampSel();
  }
  async function load() {
    const j = await json('partie.json?t=' + game.t);
    game.live = !!(j && j.direct);      // le jeu tourne : on redemande plus souvent
    // écritures dans le jeu permises par le serveur (local.ini) ; un ancien serveur ne le dit pas : permises
    game.ecrire = !!j && j.ecrire !== false;
    { const sb = document.getElementById('stampBox'); if (sb) sb.hidden = !game.ecrire; }
    if (j && j.ok && !j.meme) {
      game.b = new Set(j.b); game.e = new Map(j.e); game.t = String(j.t); game.date = j.date; game.on = true; game.direct = !!j.direct;
      ownMarks(j); apply(); counts();
      const boxUI = document.getElementById('gameBox'); if (boxUI) boxUI.hidden = false;
      dirty = true;
    }
  }
  async function poll() {
    let wait = 15000;
    try { await load(); if (game.live) wait = 3000; } catch (e) { wait = 60000; }      // serveur sans lecture de sauvegarde : pas de progression
    setTimeout(poll, wait);
  }

  // ----- Carte -> Jeu : poser ou retirer un tampon dans la sauvegarde du jeu (POST /tampon, voir tools/partie.cs) -----
  // On choisit un tampon dans le panneau, puis on clique sur la carte ; le serveur remplit une case libre des tampons de
  // la sauvegarde la plus récente (après en avoir fait une copie) : le jeu le montre à son prochain chargement de la
  // partie. Si le jeu tourne, le serveur écrit la même case dans sa mémoire (tools/direct.cs) : le tampon est sur la
  // carte du jeu tout de suite, et le jeu l'enregistre à sa prochaine sauvegarde.
  const stamp = { armed: 0, busy: false, down: null };
  const WHY = {
    titre: t('Le jeu est lancé mais aucune partie n’est chargée. Charge ta partie, puis repose le tampon.'),
    memoire: t('La mémoire du jeu n’a pas la forme attendue (jeu mis à jour ?), rien n’a été écrit.'),
    plein: t('Les 300 tampons du jeu sont pris. Retires-en un pour en poser un autre.'),
    change: t('La sauvegarde a changé entre-temps, rien n’a été écrit. Réessaie.'),
    sauvegarde: t('Aucune sauvegarde du jeu n’a été trouvée, rien n’a été écrit.'),
    format: t('Cette sauvegarde n’a pas la forme attendue, rien n’a été écrit.'),
    demande: t('Ce point est hors de la carte du jeu. Clique sur le relief.'),
    ecriture: t('La sauvegarde n’a pas pu être écrite. Réessaie dans un instant.'),
    'ecritures coupees': t('Le serveur de la carte est en lecture seule : ajoute « ecritures=oui » dans local.ini pour écrire dans le jeu.'),
  };
  const stampEl = id => document.getElementById(id);
  function stampSay(text, err) { const p = stampEl('stampInfo'); if (p) { p.textContent = text; p.classList.toggle('err', !!err); } }
  function stampSel() { const b = stampEl('stampDrop'); if (b) b.hidden = !(selected && selected.own && selected.cat === 'stamp'); }
  function stampArm(t) {
    stamp.armed = t;
    const box = stampEl('stampPick');
    if (box) for (const b of box.children) b.setAttribute('aria-pressed', String(+b.dataset.t === t));
    canvas.style.cursor = t ? 'crosshair' : '';
  }
  function stampCancel() { if (stamp.armed) { stampArm(0); stampSay(''); } }
  // niveau du jeu sous le clic : 0 ciel (le point est sur une île), 1 surface, 2 Profondeurs
  function stampLevel(p) {
    if (LAYER.dark || (LAYER.stack && typeof deepFocus === 'function' && deepFocus())) return 2;
    const h = typeof isleHeight === 'function' ? isleHeight(p[0], p[2], 8) : null, y = p[1] / ui.exag;
    return h !== null && y < h + 4 && y > h - 150 ? 0 : 1;      // sur une île, ou dans une île (grotte du ciel)
  }
  // Point visé par un clic : celui du relief ou du dessus d'une île (pick). Dans la fenêtre ronde du suivi, la carte est
  // coupée à plat juste au-dessus de Link : là où le relief dépasse cette coupe, c'est le plan à la hauteur de ses pieds
  // qu'on voit (sa grotte), et c'est ce point-là qu'on prend.
  function stampPoint(px, py) {
    const d = cursorRay(px, py), p = pick(d);
    try {
      const disc = typeof seeDisc === 'function' ? seeDisc() : null, win = follow.win;
      if (disc && win && d[1] < -0.02) {
        const r = canvas.getBoundingClientRect(), t = (disc.a - V.eye[1]) / d[1];
        if (t > 0 && Math.hypot(px - r.left - disc.x, py - r.top - disc.y) < disc.r && (!p || p[1] > disc.a + 0.5)) {
          const x = V.eye[0] + d[0] * t, z = V.eye[2] + d[2] * t, g = groundHeight(x, z) * ui.exag;
          return [x, g > disc.a - 0.5 ? win.p[1] : g, z];
        }
      }
    } catch (e) { /* relief pas encore chargé */ }
    return p;
  }
  async function stampSend(query) {
    if (stamp.busy) return null;
    stamp.busy = true;
    stampSay(game.live ? t('Envoi au jeu…') : t('Écriture dans la sauvegarde…'));
    try {
      const r = await fetch('tampon?' + query, { method: 'POST', headers: { 'X-Carte': '1' } });
      const j = await r.json();
      if (j.ok) { try { await load(); } catch (e) { /* la prochaine relecture le montrera */ } }
      return j;
    } catch (e) { return { ok: false, raison: 'ecriture' }; } finally { stamp.busy = false; }
  }
  // Balises (colonnes de lumière de la longue-vue) : même chemin que les tampons, route POST /balise (tools/direct.cs et
  // partie.cs) : op=poser&type=1..6&x&y&z, op=retirer&i&x&z
  const PIN_WHY = {
    plein: t('Toutes les balises du jeu sont prises. Retires-en une pour en poser une autre.'),
    absent: t('Le serveur de la carte ne sait pas encore poser de balises (serveur à mettre à jour).'),
  };
  async function pinSend(query) {
    try {
      const r = await fetch('balise?' + query, { method: 'POST', headers: { 'X-Carte': '1' } });
      if (r.status === 404) return { ok: false, raison: 'absent' };
      const j = await r.json();
      if (j.ok) { try { await load(); } catch (e) { /* la prochaine relecture le montrera */ } }
      return j;
    } catch (e) { return { ok: false, raison: 'ecriture' }; }
  }
  {
    const box = stampEl('stampPick');
    if (box) for (let t = 1; t < STAMPS.length; t++) {
      const b = document.createElement('button'), tip = document.createElement('span'), im = document.createElement('img');
      b.type = 'button'; b.dataset.t = t; b.setAttribute('aria-pressed', 'false');
      b.setAttribute('aria-label', tr('Poser le tampon {0}', STAMPS[t])); b.setAttribute('aria-describedby', 'tipStamp' + t);
      im.src = 'data/icones/stamp-' + t + '.png'; im.alt = '';
      tip.className = 'tip'; tip.id = 'tipStamp' + t; tip.setAttribute('role', 'tooltip'); tip.textContent = tr('Poser le tampon {0}', STAMPS[t]);
      b.append(im, tip);
      b.addEventListener('click', () => {
        if (stamp.armed === t) { stampCancel(); return; }
        stampArm(t);
        stampSay(tr('Clique sur la carte à l’endroit voulu pour le tampon « {0} ». Échap pour annuler.', STAMPS[t]));
      });
      box.append(b);
    }
    // un clic sans glisser sur la carte pose le tampon choisi (glisser déplace toujours la carte)
    canvas.addEventListener('pointerdown', e => { stamp.down = stamp.armed && e.button === 0 ? [e.clientX, e.clientY] : null; });
    canvas.addEventListener('pointerup', async e => {
      const d0 = stamp.down; stamp.down = null;
      if (!d0 || !stamp.armed || Math.hypot(e.clientX - d0[0], e.clientY - d0[1]) > 5) return;
      const p = stampPoint(e.clientX, e.clientY);
      if (!p) { stampSay(WHY.demande, true); return; }
      const t = stamp.armed;
      stampArm(0);
      // y : l'altitude du point cliqué, que serveur.exe retient (le jeu ne garde que la position à plat et le niveau) ;
      // pas dans les Profondeurs, où le point cliqué est déjà sur leur relief
      const lv = stampLevel(p);
      const j = await stampSend('op=poser&type=' + t + '&x=' + p[0].toFixed(1) + '&z=' + p[2].toFixed(1) + '&niveau=' + lv + (lv === 2 ? '' : '&y=' + (p[1] / ui.exag + LAYER.base).toFixed(1)));
      if (j) stampSay(j.ok ? tr('Tampon « {0} » posé. ', STAMPS[t]) + (j.direct ? tr('Il est déjà sur la carte du jeu.') : tr('Le jeu le montrera à son prochain chargement de la partie.')) : WHY[j.raison] || WHY.ecriture, !j.ok);
    });
    const drop = stampEl('stampDrop');
    if (drop) drop.addEventListener('click', async () => {
      const k = selected;
      if (!k || !k.own || k.cat !== 'stamp') return;
      const j = await stampSend('op=retirer&i=' + k.slot + '&x=' + k.x + '&z=' + k.z);
      if (j) stampSay(j.ok ? t('Tampon retiré') + (j.direct ? t(' de la carte du jeu.') : t('. Le jeu ne le montrera plus à son prochain chargement de la partie.')) : WHY[j.raison] || WHY.ecriture, !j.ok);
    });
  }
  for (const b of document.querySelectorAll('#gameBox [data-mode]')) {
    b.setAttribute('aria-pressed', String(b.dataset.mode === game.mode));
    b.addEventListener('click', () => {
      game.mode = b.dataset.mode;
      for (const o of document.querySelectorAll('#gameBox [data-mode]')) o.setAttribute('aria-pressed', String(o === b));
      try { localStorage.setItem('carte3d.progression', game.mode); } catch (e) { /* stockage indisponible */ }
      counts();      // le compteur des donneurs dépend du filtre
      dirty = true;
    });
  }
})();
