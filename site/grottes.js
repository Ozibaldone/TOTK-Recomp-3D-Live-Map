'use strict';
// Intérieur des grottes et vue sous le sol.
// Données produites par tools/grottes.exe : data/grottes/grottes.json (nom, boîte, tailles) et un fichier <n>.bin par grotte
// (sommets de 12 octets : position u16 x 3 dans la boîte, normale i8 x 3, couleur u8 x 3 ; puis indices u16, ou u32 au-delà de 65 536 sommets).
// Les grottes sont chargées à la demande, quand on s'en approche.
// La vue sous le sol (case « Sous le sol ») perce le relief autour de l'axe de visée : voir « under » et CUT dans app.js.

const CAVE_DATA = 'data/grottes/';
// Maillage des Profondeurs (tools/profondeurs.exe) : rochers lisses, buttes et parois que le relief ne porte pas, découpés
// en morceaux de 250 m au format des grottes. Ils rejoignent la liste des grottes (c.mesh) et se chargent à la demande.
const MESH_DATA = 'data/profondeurs/maillage/';
const MESH_MIN_PX = 260;       // un morceau n'est chargé et dessiné qu'à partir de cette taille à l'écran (environ 2,5 km de l'oeil)
const MESH_TILE = 250;         // côté d'un morceau : sa couleur de sol vient de la tuile de relief de cette taille, ou d'une plus grande
const PIT_MARGIN = 150;        // vue « Tout » : les Profondeurs se voient jusqu'à cette distance autour d'un abîme en vue (m)
const CAVE_MIN_PX = 50;        // une grotte n'est chargée et dessinée que si elle dépasse cette taille à l'écran
const CAVE_ISLE_PX = 14;       // les îles du ciel, elles, se voient de loin
const CHASM_VIEW = 0.07;       // vue « Tout » : on dessine les Profondeurs au fond d'un abîme dès qu'il occupe cette part de la hauteur de l'écran
const CAVE_LOADS = 3;          // chargements simultanés
const CAVE_DEEP = -400;        // une grotte entièrement sous cette altitude appartient aux Profondeurs (arène sous le château)
const CAVE_CHASM = [0.50, 0.25, 0.27];      // teinte des parois d'un abîme
const CAVE_EDIT = /^EditParts/;                 // morceaux de relief refaits à la main par le jeu (crevasse du désert, forts de monstres)
// Chaque carte a ses maillages : « SkyIsland_ » pour le ciel (ceux restés près de l'origine sont des gabarits jamais posés),
// « Cave_Minus » et les salles très profondes pour les Profondeurs, le reste pour la Surface.
function caveKeep(name, y0, y1) {
  const sky = /^SkyIsland_/.test(name), minus = /^Cave_Minus/.test(name);
  if (LAYER.stack) return sky ? y0 > 500 : minus ? y1 < -150 : true;      // vue « Tout » : les trois, chacun à sa place
  if (LAYER.isles) return sky && y0 > 500;
  if (LAYER.dark) return minus ? y1 < -150 : !sky && y1 < CAVE_DEEP;
  return !sky && !minus && y1 >= CAVE_DEEP;
}

const CAVE_VS = `#version 300 es
precision highp float;
layout(location = 0) in vec3 aPos;     // position quantifiée dans la boîte de la grotte (0..1)
layout(location = 1) in vec3 aNrm;
layout(location = 2) in vec3 aCol;
uniform mat4 uVP;
uniform vec3 uMin, uSize;
out vec3 vN, vCol, vWorld;
void main() {
  vWorld = uMin + aPos * uSize;
  vN = aNrm; vCol = aCol;
  gl_Position = uVP * vec4(vWorld, 1.0);
}`;

// Pas de soleil sous terre : la paroi est éclairée depuis l'oeil (comme une lampe frontale), un peu plus par le haut,
// et s'assombrit avec la distance pour donner de la profondeur.
// Le maillage d'une grotte déborde autour de son entrée et se pose sur le relief : cette lèvre, à fleur de sol, prend la
// couleur du sol (comme les rochers, voir STRUCT_FS), sinon elle fait un halo gris autour de chaque entrée.
const CAVE_FS = `#version 300 es
precision highp float;
` + CLIP + GRAIN + `
const float WIN_WALL = 1.5, WIN_FLOOR = 24.0;      // fenêtre du suivi : hauteur gardée au-dessus de sa coupe, parois et sols
uniform vec3 uEye, uHaze, uTint, uSun, uSunCol, uSkyCol;
uniform float uDist;                   // distance de l'oeil au point visé
uniform sampler2D uC, uG, uH;          // couleur du sol, carte 2D du jeu, altitude du relief sur la boîte de la grotte
uniform vec3 uCOrg, uGOrg;             // origine monde (x, z) et taille de ces tuiles ; taille 0 = pas de tuile
uniform vec4 uGExt, uHExt;             // étendue de la carte 2D ; origine (x, z) et 1 / côtés de la grille d'altitudes
uniform sampler2D uGC;         // carte 2D du ciel, nette, autour du point visé (skyClip dans app.js)
uniform vec4 uGCExt;           // son bord ouest, son bord nord, 1 / côté ; w = 1 quand elle sert
vec3 mapG(vec2 xz) {
  vec3 g = texture(uG, (xz - uGOrg.xy) / uGOrg.z).rgb;
  if (uGCExt.w > 0.5) {
    vec2 c = (xz - uGCExt.xy) * uGCExt.z, e = min(c, 1.0 - c);
    float k = smoothstep(0.0, 0.05, min(e.x, e.y));      // fondu vers l'image grossière au bord
    if (k > 0.0) g = mix(g, texture(uGC, c).rgb, k);
  }
  return g;
}
uniform vec2 uHN;                      // nombre de points de la grille
uniform vec3 uBoreO, uBoreD;           // vue sous le sol : axe de la percée (oeil, direction)
uniform float uBoreR;                  // et son rayon ; 0 = vue normale
uniform float uBlend, uEdit;           // uEdit = 1 : morceau de relief refait à la main (EditParts), tout le dessus est du sol
// Roche des Profondeurs, option « Vraies textures » : le maillage n'a ni coordonnées de texture ni matériau, on y plaque
// donc par projection (sur les trois axes, selon la pente) les deux matériaux de sol que le jeu emploie le plus là-bas :
// la roche lisse violette (couche 106 de MaterialAlb) sur ce qui regarde vers le haut, la paroi ravinée (110) sur les flancs
// et les dessous. Deux échelles : le motif fin de près, un motif large qui prend le relais de loin.
// Grottes de la Surface et roche des îles du ciel (uRockOn = 2) : leur couleur reste celle du sommet, la roche grise
// fissurée du jeu (couche 17, la roche de falaise la plus courante) n'y apporte que son dessin.
uniform highp sampler2DArray uRock;
uniform float uRockOn;                 // 0 = sans, 1 = maillage des Profondeurs, 2 = grotte ou île
const vec3 ROCK_MEAN = vec3(78.0, 72.0, 92.0) / 255.0;      // moyenne de la couche 106
vec3 rockAt(vec2 uv, float layer, float far) { return mix(texture(uRock, vec3(uv / ROCK_NEAR, layer)).rgb, texture(uRock, vec3(uv / ROCK_FAR, layer)).rgb, far); }
vec3 rockDraw(vec3 p, vec3 n, float d) {
  vec3 w = abs(n); w *= w; w *= w; w /= w.x + w.y + w.z;
  float far = smoothstep(120.0, 600.0, d);
  vec3 t = rockAt(p.zy, 2.0, far) * w.x + rockAt(p.xy, 2.0, far) * w.z + rockAt(p.xz, 2.0, far) * w.y;
  return mix(vec3(1.0), t / (vec3(81.0, 82.0, 81.0) / 255.0), 0.9);
}
// Dessus des îles du ciel (herbe dorée) : avec le sol texturé (uMat, le tableau des textures de sol, app.js), il reçoit le
// grain de l'herbe du jeu (couche 38), à deux échelles selon la distance ; sa couleur ne change pas.
uniform highp sampler2DArray uMat;
uniform float uMatAll;                 // 1 = tableau chargé et sol texturé demandé
float topGrain(vec3 p, float d) {
  const vec3 LUM = vec3(0.30, 0.59, 0.11);
  float k = smoothstep(60.0, 600.0, d);
  float l = dot(texture(uMat, vec3(p.xz / 45.0, 38.0)).rgb, LUM);
  if (k < 1.0) l = mix(dot(texture(uMat, vec3(p.xz / 9.0, 38.0)).rgb, LUM), l, 0.8 * k);
  l /= max(dot(textureLod(uMat, vec3(0.5, 0.5, 38.0), 9.0).rgb, LUM), 0.02);
  return clamp(1.0 + (l - 1.0) * (0.8 + 0.5 * k), 0.6, 1.5);
}
uniform float uOut;                    // roche vue du dehors, au soleil : 1 = île céleste (herbe dorée sur le dessus), 2 = roche nue
in vec3 vN, vCol, vWorld;
out vec4 frag;
float groundAt(vec2 xz) {
  vec2 c = clamp((xz - uHExt.xy) * uHExt.zw, 0.0, 1.0) * (uHN - 1.0);
  vec2 b = min(floor(c), uHN - 2.0), f = c - b; ivec2 i = ivec2(b);
  return mix(mix(texelFetch(uH, i, 0).r, texelFetch(uH, i + ivec2(1, 0), 0).r, f.x), mix(texelFetch(uH, i + ivec2(0, 1), 0).r, texelFetch(uH, i + ivec2(1, 1), 0).r, f.x), f.y);
}
void main() {
  if (cropped(vWorld) || vWorld.y > uSliceY) discard;
  vec3 n = normalize(vN), v = uEye - vWorld;
  // Fenêtre du suivi de Link : on y regarde la grotte en plan. Ses parois sont coupées un peu au-dessus de lui (hautes,
  // elles rempliraient le rond), ses sols restent bien plus haut, pour que les couloirs qui montent se voient encore.
  // Île du ciel : garder ses sols 24 m plus haut laissait le dessus de l'île en lambeaux au-dessus d'une roche vidée de
  // ses parois. Elle est coupée net à la hauteur de la fenêtre, comme les structures, et sa roche coupée paraît pleine :
  // ses faces arrière (dessinées seulement fenêtre ouverte, voir drawCaves) y prennent la couleur unie de la coupe.
  if (uOut > 0.5) {
    // de même ce qui reste de l'île sous de la roche coupée (creux grossier autour d'une vraie grotte, voir coverPass dans app.js)
    if (inWin()) { if (vWorld.y > uWin.w) discard; if (!gl_FrontFacing || covered(vWorld)) { frag = vec4(WIN_ROCK, 1.0); return; } }
    else if (!gl_FrontFacing) discard;
  } else if (inWin() && vWorld.y > uWin.w + (n.y > 0.5 ? WIN_FLOOR : WIN_WALL)) discard;
  float d = length(v);
  float head = abs(dot(n, v / max(d, 1e-4)));
  vec3 base = vCol, grain = vec3(1.0);
  if (uRockOn > 1.5) { if (uOut < 0.5) base *= rockDraw(vWorld, n, d); }
  else if (uRockOn > 0.5) {
    vec3 w = abs(n); w *= w; w *= w; w /= w.x + w.y + w.z;
    float far = smoothstep(120.0, 600.0, d);
    vec3 up = rockAt(vWorld.xz, n.y > 0.0 ? 0.0 : 1.0, far);
    base = (rockAt(vWorld.zy, 1.0, far) * w.x + rockAt(vWorld.xy, 1.0, far) * w.z + up * w.y) * ROCK_GAIN;
    if (n.y > 0.0) grain = mix(vec3(1.0), up / ROCK_MEAN, 0.85);      // le dessus garde la couleur du sol (uEdit), avec le grain de la roche
  }
  vec3 col = base * uTint * (0.30 + 0.62 * head + 0.16 * n.y);
  col *= mix(1.0, 0.5, smoothstep(0.6, 3.0, d / uDist));
  if (uOut > 0.5) {
    float nl = max(dot(n, uSun), 0.0), ao = clamp(dot(vCol, vec3(0.6)), 0.45, 1.0);
    // roche ocre des îles, avec sa matière (strates sur les parois) ; herbe dorée sur le dessus
    float top = uOut < 1.5 ? smoothstep(0.55, 0.85, n.y) : 0.0;
    vec3 gr = uRockOn > 1.5 ? rockDraw(vWorld, n, d) : rockGrain(vWorld, n, d);
    vec3 base = mix(vec3(0.76, 0.62, 0.40) * gr, vec3(0.64, 0.60, 0.34) * (uMatAll > 0.5 ? vec3(topGrain(vWorld, d)) : mix(vec3(1.0), gr, 0.5)), top);
    col = base * ao * (uSkyCol * (0.46 + 0.22 * n.y) + uSunCol * nl * 0.95);
    col = col / (1.0 + 0.30 * col) * 1.18;
    if (uBlend > 0.0 && uGOrg.z > 0.0) {      // carte 2D du jeu : l'île se fond vers son dessin
      vec2 inside = min(vWorld.xz - uGExt.xy, uGExt.zw - vWorld.xz);
      vec3 m = mapG(vWorld.xz);
      col = mix(col, m * 1.25 * (0.50 + 0.14 * n.y + 0.50 * nl * dot(uSunCol, vec3(0.33))), uBlend * smoothstep(0.0, 80.0, min(inside.x, inside.y)) * (uOut < 1.5 ? smoothstep(0.25, 0.65, n.y) : 1.0));      // les parois gardent leur roche
    }
  } else if (uCOrg.z > 0.0) {
    float dy = vWorld.y - groundAt(vWorld.xz);
    vec2 c = clamp((vWorld.xz - uCOrg.xy) / uCOrg.z, 0.0, 1.0);
    vec4 g = texture(uC, (c * 256.0 + 2.5) / 260.0);
    // à fleur de sol, tourné vers le haut ou le côté, et hors du trou lui-même (alpha nul : voir TERRAIN_FS)
    float k = smoothstep(-CAVE_LIP_IN, -CAVE_LIP_IN * 0.25, dy) * (1.0 - smoothstep(CAVE_LIP_OUT, CAVE_LIP_OUT * 2.0, dy)) * smoothstep(-0.5, 0.0, n.y) * smoothstep(0.15, 0.6, g.a);
    // dans la percée de la vue sous le sol on regarde l'intérieur de la grotte : il garde sa couleur de roche
    if (uBoreR > 0.0) { vec3 q = vWorld - uBoreO; k *= smoothstep(uBoreR, uBoreR * 1.3, length(q - uBoreD * dot(q, uBoreD))); }
    k = mix(k, smoothstep(0.10, 0.55, n.y), uEdit);
    if (k > 0.0) {
      float nl = max(dot(n, uSun), 0.0);
      vec3 s = g.rgb * grain * 1.45 * (uSkyCol * (0.40 + 0.20 * n.y) + uSunCol * nl);
      s = s / (1.0 + 0.30 * s) * 1.18;
      if (uBlend > 0.0 && uGOrg.z > 0.0) {
        vec2 inside = min(vWorld.xz - uGExt.xy, uGExt.zw - vWorld.xz);
        vec3 m = texture(uG, (vWorld.xz - uGOrg.xy) / uGOrg.z).rgb;
        s = mix(s, m * 1.25 * (0.50 + 0.14 * n.y + 0.50 * nl * dot(uSunCol, vec3(0.33))), uBlend * smoothstep(0.0, 80.0, min(inside.x, inside.y)));
      }
      col = mix(col, s, k);
    }
  }
  col = mix(uHaze, col, exp(-d * 0.000014));
  frag = vec4(col, 1.0);
}`.replace(/CAVE_LIP_IN/g, '6.0').replace(/CAVE_LIP_OUT/g, '8.0').replace(/ROCK_NEAR/g, '11.0').replace(/ROCK_FAR/g, '53.0').replace(/ROCK_GAIN/g, '1.7');

// Les trois textures de roche (512 px, sorties par « textures.exe materiau ») dans un tableau à trois couches, unité ROCK_UNIT.
const ROCK_UNIT = 15, ROCK_FILES = ['data/textures/roche-106.png', 'data/textures/roche-110.png', 'data/textures/roche-017.png'];
function loadRock() {
  caves.rock = 'loading';
  Promise.all(ROCK_FILES.map(f => fetch(f).then(r => { if (!r.ok) throw new Error(f + ' : ' + r.status); return r.blob(); }).then(b => createImageBitmap(b)))).then(im => {
    const t = gl.createTexture(), n = im[0].width;
    gl.activeTexture(gl.TEXTURE0 + ROCK_UNIT); gl.bindTexture(gl.TEXTURE_2D_ARRAY, t);
    gl.texStorage3D(gl.TEXTURE_2D_ARRAY, Math.floor(Math.log2(n)) + 1, gl.RGBA8, n, n, im.length);
    im.forEach((b, i) => gl.texSubImage3D(gl.TEXTURE_2D_ARRAY, 0, 0, 0, i, n, n, 1, gl.RGBA, gl.UNSIGNED_BYTE, b));
    gl.generateMipmap(gl.TEXTURE_2D_ARRAY);
    gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_S, gl.REPEAT); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_T, gl.REPEAT);
    const an = gl.getExtension('EXT_texture_filter_anisotropic');
    if (an) gl.texParameterf(gl.TEXTURE_2D_ARRAY, an.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(4, gl.getParameter(an.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
    gl.activeTexture(gl.TEXTURE0);
    caves.rock = t; dirty = true;
  }).catch(e => { console.warn('textures de roche :', e); caves.rock = 'error'; });
}

// Coupe horizontale : ce shader ne remplit que le pochoir (voir caveStencil).
const CAVE_MASK_FS = `#version 300 es
precision highp float;
` + CLIP + `
in vec3 vN, vCol, vWorld;
out vec4 frag;
void main() {
  if (cropped(vWorld) || sliced(vWorld)) discard;
  frag = vec4(0.0);
}`;

// Maillage des Profondeurs, roche coupée pleine. Le maillage borde le vide : un pilier, une butte ou une falaise rasés
// par la coupe laissent voir l'intérieur d'une coque creuse. On les ferme par un aplat uni posé sur le plan de coupe, mais
// seulement sur le « coeur de roche » : les cases de 1 m sous lesquelles, vu de dessus, le maillage n'a aucune face, donc
// aucun sol à montrer (profondeurs.exe le calcule une fois, fichier <n>.c du morceau : 252 x 252 bits, une case de bord
// comprise). Partout ailleurs on voit le sol, même sous un surplomb ou sous la voûte quand elle descend sous le plan.
// Essayé avant, et retiré : décider au rendu, pixel par pixel, d'après la première paroi vue de dos. L'aplat débordait
// alors sous les surplombs et, quand la voûte comptait pour de la roche, recouvrait les salles (« le plafond obstrue la vue »).
// Couleur de l'aplat : celle des plateaux de mur du relief (TERRAIN_FS, wall) au ras des murs, de la face de coupe plus bas.
const MESH_CORE = 252;
const MESH_SQ_VS = `#version 300 es
precision highp float;
uniform mat4 uVP;
uniform vec4 uSq;                      // carré horizontal : x0, z0, côté, altitude
out vec3 vN, vCol, vWorld;
void main() {
  vWorld = vec3(uSq.x + float(gl_VertexID & 1) * uSq.z, uSq.w, uSq.y + float(gl_VertexID >> 1) * uSq.z);
  vN = vec3(0.0, 1.0, 0.0); vCol = vec3(0.0);
  gl_Position = uVP * vec4(vWorld, 1.0);
}`;
const MESH_CAP_FS = `#version 300 es
precision highp float;
` + CLIP + `
uniform vec3 uEye, uHaze, uSun, uSunCol, uSkyCol;
uniform float uMeshCap;                // épaisseur retirée au-dessus des murs (0 = coupe au ras des murs)
uniform vec4 uSq;
uniform sampler2D uCore;               // coeur de roche du morceau, lissé : le bord de l'aplat suit le demi-ton
in vec3 vN, vCol, vWorld;
out vec4 frag;
void main() {
  if (cropped(vWorld) || inWin()) discard;
  // 1 = coeur (aucun sol dessous : vrai à toute hauteur), 0.5 = roche au-dessus d'un sol (vrai seulement au ras des murs)
  if (texture(uCore, (vWorld.xz - uSq.xy + 1.0) / float(` + MESH_CORE + `)).r < (uMeshCap < 4.0 ? 0.25 : 0.75)) discard;
  vec3 cc;
  if (uMeshCap < 1.0) { cc = vec3(0.165, 0.149, 0.188) * 1.45 * (uSkyCol * 0.60 + uSunCol * (0.22 + 0.6 * max(uSun.y, 0.0))); cc = cc / (1.0 + 0.30 * cc) * 1.18; }
  else cc = capColor(uMeshCap, uSkyCol, uSunCol, uSun.y);
  frag = vec4(mix(uHaze, cc, exp(-distance(vWorld, uEye) * 0.000014)), 1.0);
}`;
function meshCaps(list, S, eye, meshTop, meshCap) {
  if (!caves.sqVao) { caves.sqVao = gl.createVertexArray(); caves.capProg = program(MESH_SQ_VS, MESH_CAP_FS); }
  const Pc = caves.capProg;
  gl.useProgram(Pc.p); gl.uniformMatrix4fv(Pc.u.uVP, false, V.vp); setClip(Pc);
  gl.uniform3fv(Pc.u.uEye, eye); gl.uniform3fv(Pc.u.uHaze, S.haze); gl.uniform3fv(Pc.u.uSun, S.dir); gl.uniform3fv(Pc.u.uSunCol, S.sun); gl.uniform3fv(Pc.u.uSkyCol, S.sky);
  gl.uniform1f(Pc.u.uMeshCap, meshCap);
  gl.activeTexture(gl.TEXTURE3); gl.uniform1i(Pc.u.uCore, 3);
  gl.bindVertexArray(caves.sqVao); gl.disable(gl.CULL_FACE);
  for (const c of list) {
    if (!c.core) continue;
    gl.bindTexture(gl.TEXTURE_2D, c.core);
    gl.uniform4f(Pc.u.uSq, c.tc[0] - MESH_TILE / 2, c.tc[1] - MESH_TILE / 2, MESH_TILE, meshTop + 0.03);      // un rien au-dessus de la face de coupe du relief, à la même hauteur : pas de scintillement
    gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
  }
  gl.enable(gl.CULL_FACE);
}
// Roche coupée d'un morceau du maillage : texture d'un octet par case, 255 = coeur (roche pleine du bas jusqu'à la coupe),
// 128 = roche au-dessus d'un sol (pilier penché).
async function meshCore(c) {
  try {
    const r = await fetch(c.dir + c.file + '.c');
    if (!r.ok) throw new Error(c.file + '.c ' + r.status);
    const b = new Uint8Array(await r.arrayBuffer()), n = MESH_CORE * MESH_CORE, px = new Uint8Array(n);
    const pl = n + 7 >> 3;      // deux plans de bits : toute la roche coupée, puis les coeurs seuls
    if (b.length !== 2 * pl) throw new Error('fichier incomplet');
    for (let k = 0; k < n; k++) px[k] = b[pl + (k >> 3)] >> (k & 7) & 1 ? 255 : b[k >> 3] >> (k & 7) & 1 ? 128 : 0;
    const t = gl.createTexture();
    gl.activeTexture(gl.TEXTURE3); gl.bindTexture(gl.TEXTURE_2D, t);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.R8, MESH_CORE, MESH_CORE, 0, gl.RED, gl.UNSIGNED_BYTE, px);
    for (const p of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, p, gl.LINEAR);
    for (const p of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, p, gl.CLAMP_TO_EDGE);
    gl.activeTexture(gl.TEXTURE0);
    return t;
  } catch (e) { console.warn('coeur de roche ' + c.name + ' :', e); return null; }
}

// Altitude du relief sur la boîte d'une grotte (un point tous les 2 m, 256 au plus par côté), refaite quand le relief
// chargé change. Posée sur l'unité de texture 3. Renvoie false tant que le relief n'est pas lisible.
function caveGround(c, P) {
  const now = performance.now();
  // La grille n'est refaite que si une tuile de relief chargée depuis touche la grotte, une seule grotte par image, et
  // pas plus d'une fois par seconde pour la même : la refaire pour toutes à chaque tuile faisait ramer la carte.
  let stale = !c.hTex;
  if (!stale && c.hRev !== terrainRev) {
    const x1 = c.min[0] + c.size[0], z1 = c.min[2] + c.size[2];
    stale = !terrainLog.length || terrainLog[0][0] > c.hRev + 1 || terrainLog.some(e => e[0] > c.hRev && e[1] < x1 && e[3] > c.min[0] && e[2] < z1 && e[4] > c.min[2]);
    if (!stale) c.hRev = terrainRev;
  }
  if (stale && c.hTex && (caveGround.frame === frameNo || now - c.hAt < 1000)) {
    stale = false;
    if (!caveGround.timer) caveGround.timer = setTimeout(() => { caveGround.timer = 0; dirty = true; }, 500);
  }
  if (stale) {
    caveGround.frame = frameNo;
    const nx = Math.max(2, Math.min(128, Math.ceil(c.size[0] / 3) + 1)), nz = Math.max(2, Math.min(128, Math.ceil(c.size[2] / 3) + 1));
    const h = new Float32Array(nx * nz), sx = c.size[0] / (nx - 1), sz = c.size[2] / (nz - 1);
    try {
      for (let j = 0, k = 0; j < nz; j++) for (let i = 0; i < nx; i++) h[k++] = groundHeight(c.min[0] + i * sx, c.min[2] + j * sz);
    } catch (e) { return false; }
    gl.activeTexture(gl.TEXTURE3);
    if (!c.hTex) {
      c.hTex = gl.createTexture();
      gl.bindTexture(gl.TEXTURE_2D, c.hTex);
      for (const p of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, p, gl.NEAREST);
      for (const p of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, p, gl.CLAMP_TO_EDGE);
    } else gl.bindTexture(gl.TEXTURE_2D, c.hTex);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.R32F, nx, nz, 0, gl.RED, gl.FLOAT, h);
    c.hN = [nx, nz]; c.hRev = terrainRev; c.hAt = now;
  } else {
    gl.activeTexture(gl.TEXTURE3); gl.bindTexture(gl.TEXTURE_2D, c.hTex);
  }
  gl.uniform4f(P.u.uHExt, c.min[0], c.min[2], 1 / c.size[0], 1 / c.size[2]);
  gl.uniform2f(P.u.uHN, c.hN[0], c.hN[1]);
  return true;
}

const caves = { state: 'idle', list: [], prog: null, loads: 0, drawn: 0 };

// textes d'état, traduits une seule fois (i18n.js) : caveVisible tourne à chaque image
const CAVES_SEEN = t(' grottes en vue'), CAVE_SEEN = t(' grotte en vue'), CAVE_LOADING = t('chargement…'), SLICE_NONE = t('aucune');
function caveStatus(text) {
  const el = document.getElementById('underState');
  if (el) el.textContent = text;
}

async function loadCaveList() {
  if (caves.state !== 'idle') return;
  caves.state = 'loading';
  try {
    const r = await fetch(CAVE_DATA + 'grottes.json');
    if (!r.ok) throw new Error('grottes.json ' + r.status);
    const J = await r.json();
    caves.list = J.grottes.map((g, i) => ({
      id: i, name: g[0], min: [g[1], g[2] - LAYER.base, g[3]], size: [g[4], g[5], g[6]], nv: g[7], ni: g[8],      // altitudes dans le repère des tuiles
      c: [g[1] + g[4] / 2, g[2] - LAYER.base + g[5] / 2, g[3] + g[6] / 2], rad: Math.hypot(g[4], g[5], g[6]) / 2,
      state: caveKeep(g[0], g[2], g[2] + g[5]) ? 'idle' : 'skip', vao: null, type: 0,
      sky: /^SkyIsland_/.test(g[0]),
      // high : vraie grotte creusée dans une île du ciel (vue « Tout »). Elle se dessine avec les îles, nette, et non avec le sol flouté
      high: !!LAYER.stack && !/^SkyIsland_/.test(g[0]) && g[2] - LAYER.base > SKY_CUT,
      // deep (vue « Tout ») : grotte des Profondeurs, dessinée avec leur relief et seulement quand on les voit
      deep: !!LAYER.stack && (/^Cave_Minus/.test(g[0]) || g[2] + g[5] < CAVE_DEEP),
    }));
    // les abîmes sont taillés dans la roche sombre des miasmes : ce sont les grottes de la surface
    // qui plongent sous le niveau de la mer (les repères ne suffisent pas, certains abîmes sont classés « grotte »)
    for (const c of caves.list) c.pit = c.chasm = /^Cave_(?!Minus)/.test(c.name) && c.min[1] < -60;
    if (LAYER.dark || LAYER.stack) {
      try {
        const rm = await fetch(MESH_DATA + 'grottes.json');
        if (!rm.ok) throw new Error('grottes.json ' + rm.status);
        const M = await rm.json(), first = caves.list.length;
        M.grottes.forEach((g, i) => {
          const b = g[0].match(/_(\d+)_(\d+)$/);
          caves.list.push({
            id: first + i, file: i, dir: MESH_DATA, mesh: true, name: g[0], min: [g[1], g[2] - LAYER.base, g[3]], size: [g[4], g[5], g[6]], nv: g[7], ni: g[8], nc: g[9] || 0,      // nc : cases de coeur de roche (fichier .c, voir meshCaps)
            c: [g[1] + g[4] / 2, g[2] - LAYER.base + g[5] / 2, g[3] + g[6] / 2], rad: Math.hypot(g[4], g[5], g[6]) / 2,
            tc: b ? [(+b[1] + 0.5) * MESH_TILE - W / 2, (+b[2] + 0.5) * MESH_TILE - W / 2] : [g[1] + g[4] / 2, g[3] + g[6] / 2],      // centre de son carré de 250 m
            state: 'idle', vao: null, type: 0, sky: false, deep: !!LAYER.stack, pit: false, chasm: false,
          });
        });
      } catch (e) { console.warn('maillage des Profondeurs :', e); }
    }
    caves.prog = program(CAVE_VS, CAVE_FS);
    caves.state = 'ready';
    dirty = true;
  } catch (e) {
    caves.state = 'error';
    caveStatus(t('grottes indisponibles'));
    console.warn('grottes :', e);
  }
}

async function loadCave(c) {
  c.state = 'loading'; caves.loads++;
  try {
    const r = await fetch(c.mesh ? c.dir + c.file + '.bin' : CAVE_DATA + c.id + '.bin');
    if (!r.ok) throw new Error(c.name + '.bin ' + r.status);
    const buf = await r.arrayBuffer(), vBytes = c.nv * 12, small = c.nv <= 65536;
    if (buf.byteLength !== vBytes + c.ni * (small ? 2 : 4)) throw new Error('fichier incomplet');
    const vao = gl.createVertexArray();
    gl.bindVertexArray(vao);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array(buf, 0, vBytes), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.UNSIGNED_SHORT, true, 12, 0);
    gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 3, gl.BYTE, true, 12, 6);
    gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 3, gl.UNSIGNED_BYTE, true, 12, 9);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array(buf, vBytes), gl.STATIC_DRAW);
    gl.bindVertexArray(null);
    c.vao = vao; c.type = small ? gl.UNSIGNED_SHORT : gl.UNSIGNED_INT;
    if (c.mesh && c.nc) c.core = await meshCore(c);
    if (!c.mesh) caveFloors(c, buf, small);      // le maillage des Profondeurs ne guide pas la caméra : elle suit leur relief
    c.state = 'ready';
  } catch (e) {
    c.state = 'error';
    console.warn('grotte ' + c.name + ' :', e);
  }
  caves.loads--;
  dirty = true;
}

// Sols d'une grotte : grille horizontale de cases de CAVE_CELL m, avec jusqu'à 4 altitudes de sol par case (galeries superposées).
// Sert à la caméra : sous le sol, le point visé suit le sol de la grotte (followGround dans app.js).
const CAVE_CELL = 3, CAVE_LEVELS = 4;
function caveFloors(c, buf, small) {
  const pos = new DataView(buf), vBytes = c.nv * 12, idx = small ? new Uint16Array(buf, vBytes, c.ni) : new Uint32Array(buf.slice(vBytes), 0, c.ni);
  const nx = Math.max(1, Math.ceil(c.size[0] / CAVE_CELL)), nz = Math.max(1, Math.ceil(c.size[2] / CAVE_CELL));
  const lv = new Float32Array(nx * nz * CAVE_LEVELS).fill(NaN);
  const kx = c.size[0] / 65535, ky = c.size[1] / 65535, kz = c.size[2] / 65535;
  const put = (x, y, z) => {
    const o = (Math.min(nz - 1, Math.floor(z / CAVE_CELL)) * nx + Math.min(nx - 1, Math.floor(x / CAVE_CELL))) * CAVE_LEVELS;
    for (let k = 0; k < CAVE_LEVELS; k++) {
      const h = lv[o + k];
      if (h !== h) { lv[o + k] = y; return; }
      if (Math.abs(h - y) < 2.5) { lv[o + k] = h + (y - h) * 0.25; return; }
    }
  };
  const P = [0, 0, 0, 0, 0, 0, 0, 0, 0];
  for (let i = 0; i + 2 < idx.length; i += 3) {
    let up = 0;
    for (let k = 0; k < 3; k++) {
      const o = idx[i + k] * 12;
      P[k * 3] = pos.getUint16(o, true) * kx; P[k * 3 + 1] = pos.getUint16(o + 2, true) * ky; P[k * 3 + 2] = pos.getUint16(o + 4, true) * kz;
      up += pos.getInt8(o + 7);
    }
    if (up * CAVE_UP < 3 * 70) continue;                 // seulement les faces à peu près horizontales tournées vers le haut
    // sommets, milieux des arêtes et centre : assez pour ne pas laisser de case vide sous un grand triangle
    for (let a = 0; a < 3; a++) {
      const b = (a + 1) % 3;
      put(P[a * 3], P[a * 3 + 1], P[a * 3 + 2]);
      put((P[a * 3] + P[b * 3]) / 2, (P[a * 3 + 1] + P[b * 3 + 1]) / 2, (P[a * 3 + 2] + P[b * 3 + 2]) / 2);
    }
    put((P[0] + P[3] + P[6]) / 3, (P[1] + P[4] + P[7]) / 3, (P[2] + P[5] + P[8]) / 3);
  }
  c.floor = { nx, nz, lv };
}
const CAVE_UP = 1;             // sens de la normale d'un sol (voir grottes.cs)

// Altitude du sol de grotte le plus proche de yRef autour de (x, z) : au plus à reach m sur le côté et CAVE_GAP m en hauteur.
// Renvoie null s'il n'y a pas de grotte chargée là.
const CAVE_GAP = 120;          // au-delà (gouffres qui descendent aux Profondeurs), la vue ne plonge pas toute seule
function caveFloor(x, z, yRef, reach) {
  let best = null, gap = CAVE_GAP;
  const R = Math.max(2, Math.ceil(reach / CAVE_CELL));
  for (const c of caves.list) {
    const F = c.floor;
    if (LAYER.stack && !c.sky) continue;      // vue « Tout » : les grottes de la Surface sont dans la même liste, ce ne sont pas des îles
    if (!F || x < c.min[0] - reach || z < c.min[2] - reach || x > c.min[0] + c.size[0] + reach || z > c.min[2] + c.size[2] + reach) continue;
    const ix = Math.floor((x - c.min[0]) / CAVE_CELL), iz = Math.floor((z - c.min[2]) / CAVE_CELL);
    for (let r = 0; r <= R; r++) {                       // case exacte, sinon ses voisines de proche en proche
      let found = false;
      for (let j = Math.max(0, iz - r); j <= Math.min(F.nz - 1, iz + r); j++) for (let i = Math.max(0, ix - r); i <= Math.min(F.nx - 1, ix + r); i++) {
        if (Math.max(Math.abs(i - ix), Math.abs(j - iz)) !== r) continue;
        const o = (j * F.nx + i) * CAVE_LEVELS;
        for (let k = 0; k < CAVE_LEVELS; k++) {
          const h = F.lv[o + k];
          if (h !== h) break;
          const y = (c.min[1] + h) * ui.exag, d = Math.abs(y - yRef);
          if (d < gap) { gap = d; best = y; found = true; }
        }
      }
      if (found) break;
    }
  }
  return best;
}

// Ciel : altitude du sol le plus haut des maillages chargés, à moins de reach m de (x, z) ; null s'il n'y en a pas.
function caveTop(x, z, reach) {
  let best = null;
  for (const c of caves.list) {
    const F = c.floor;
    if (!F || x < c.min[0] - reach || z < c.min[2] - reach || x > c.min[0] + c.size[0] + reach || z > c.min[2] + c.size[2] + reach) continue;
    const i0 = Math.max(0, Math.floor((x - reach - c.min[0]) / CAVE_CELL)), i1 = Math.min(F.nx - 1, Math.floor((x + reach - c.min[0]) / CAVE_CELL));
    const j0 = Math.max(0, Math.floor((z - reach - c.min[2]) / CAVE_CELL)), j1 = Math.min(F.nz - 1, Math.floor((z + reach - c.min[2]) / CAVE_CELL));
    for (let j = j0; j <= j1; j++) for (let i = i0; i <= i1; i++) {
      const o = (j * F.nx + i) * CAVE_LEVELS;
      for (let k = 0; k < CAVE_LEVELS; k++) { const h = F.lv[o + k]; if (h !== h) break; if (best === null || c.min[1] + h > best) best = c.min[1] + h; }
    }
  }
  return best;
}

// Appelé par render() après les structures. Les parois ne sont dessinées que de l'intérieur (faces arrière retirées) :
// vue de dehors, une grotte s'ouvre donc comme une maison de poupée.
// Grottes assez grosses à l'écran pour être dessinées (calculé une fois par image) ; lance le chargement des autres.
// Une grotte ou une île dont la boîte contient ce point attend-elle encore son chargement ? Tant que oui, la sonde de
// contact (touchProbe, app.js) ne peut pas la voir : suivi.js garde alors Link « posé ».
function caveWaiting(x, y, z) {
  if (caves.state !== 'ready') return caves.state !== 'error';
  for (const c of caves.list) {
    if (c.state !== 'idle' && c.state !== 'loading') continue;
    if (c.deep && !deepShown) continue;
    if (x > c.min[0] - 4 && z > c.min[2] - 4 && x < c.min[0] + c.size[0] + 4 && z < c.min[2] + c.size[2] + 4 && y > c.min[1] - 6 && y < c.min[1] + c.size[1] + 6) return true;
  }
  return false;
}
function caveVisible() {
  if (caves.seen === frameNo) return caves.show;
  caves.seen = frameNo;
  const eye = V.eye, show = caves.show = [], want = [];
  const T = typeof follow === 'object' && follow.touch;      // pieds de Link (suivi) : le morceau qui le porte doit être là pour la sonde de contact, même vu de très loin
  for (const c of caves.list) {
    if (c.state === 'skip' || c.state === 'error' || (c.deep && !deepShown)) continue;
    const dx = Math.max(c.min[0] - eye[0], 0, eye[0] - c.min[0] - c.size[0]), dy = Math.max(c.min[1] - eye[1], 0, eye[1] - c.min[1] - c.size[1]), dz = Math.max(c.min[2] - eye[2], 0, eye[2] - c.min[2] - c.size[2]);
    const d = Math.max(1, Math.hypot(dx, dy, dz));
    // la grotte ou l'île dont la boîte contient Link aussi : dézoomé, elle n'était plus dessinée et Link y passait pour être en vol (signalé le 2026-12-06)
    const holds = T && T[0] > c.min[0] - 4 && T[2] > c.min[2] - 4 && T[0] < c.min[0] + c.size[0] + 4 && T[2] < c.min[2] + c.size[2] + 4 && (c.mesh || (T[1] > c.min[1] - 6 && T[1] < c.min[1] + c.size[1] + 6));
    if (!holds) {
      if ((c.mesh ? MESH_TILE * 1.44 : c.rad * 2) / d * V.pxScale < (c.mesh ? MESH_MIN_PX : c.sky ? CAVE_ISLE_PX : CAVE_MIN_PX * blur.lod)) continue;      // maillage : même taille pour tous, les morceaux se chargent du plus proche au plus loin
      if (!boxVisible(c.min[0], c.min[1], c.min[2], c.min[0] + c.size[0], c.min[1] + c.size[1], c.min[2] + c.size[2])) continue;
    }
    if (c.state === 'ready') show.push(c); else if (c.state === 'idle') want.push([c, holds ? 0 : d]);      // ce qui porte Link se charge d'abord
  }
  want.sort((a, b) => a[1] - b[1]);
  for (const [c] of want) { if (caves.loads >= CAVE_LOADS) break; loadCave(c); }
  caves.drawn = show.length;
  if (under.on) caveStatus(show.length ? show.length + (show.length > 1 ? CAVES_SEEN : CAVE_SEEN) : want.length ? CAVE_LOADING : '');
  return show;
}

// Vue « Tout » : un abîme est-il en vue d'assez près pour qu'on voie les Profondeurs au fond ?
function chasmSeen() {
  if (caves.state === 'idle') loadCaveList();
  if (caves.state !== 'ready') return false;
  // les vrais abîmes sont les grottes plongeantes qui portent un repère « abîme » ; avant l'arrivée des repères, toutes comptent
  const marks = !caves.pits && window.__map && window.__map.marks;
  if (marks) {
    caves.pits = true;
    const pits = marks.filter(k => k.cat === 'chasm');
    if (pits.length) for (const c of caves.list) c.pit = c.chasm && pits.some(k => k.x > c.min[0] - 30 && k.z > c.min[2] - 30 && k.x < c.min[0] + c.size[0] + 30 && k.z < c.min[2] + c.size[2] + 30);
  }
  const eye = V.eye;
  let n = 0;
  for (const c of caves.list) {
    if (!c.pit || c.deep || c.state === 'skip') continue;
    const dx = Math.max(c.min[0] - eye[0], 0, eye[0] - c.min[0] - c.size[0]), dy = Math.max(c.min[1] - eye[1], 0, eye[1] - c.min[1] - c.size[1]), dz = Math.max(c.min[2] - eye[2], 0, eye[2] - c.min[2] - c.size[2]);
    if (Math.max(c.size[0], c.size[2]) / Math.max(1, Math.hypot(dx, dy, dz)) * V.pxScale < CHASM_VIEW * canvas.height) continue;
    if (!boxVisible(c.min[0], c.min[1], c.min[2], c.min[0] + c.size[0], c.min[1] + c.size[1], c.min[2] + c.size[2])) continue;
    if (n < PIT_MAX) { const o = n * 4, b = pitClip.boxes; b[o] = c.min[0] - PIT_MARGIN; b[o + 1] = c.min[2] - PIT_MARGIN; b[o + 2] = c.min[0] + c.size[0] + PIT_MARGIN; b[o + 3] = c.min[2] + c.size[2] + PIT_MARGIN; }
    n++;
  }
  pitClip.seen = n > PIT_MAX ? 0 : n;      // trop d'abîmes en vue : on ne limite plus rien
  return n > 0;
}

// Coupe horizontale : marque dans le pochoir les pixels où le plan de coupe passe à l'intérieur d'une grotte, pour que
// render() n'y dessine pas la face pleine. Une grotte est une coque fermée : derrière un point du plan situé dedans, le
// regard traverse une paroi de plus dans un sens que dans l'autre (faces avant +1, faces arrière −1, reste ≠ 0).
// Renvoie vrai si quelque chose a été marqué.
function caveStencil() {
  if (caves.state === 'idle') loadCaveList();
  if (caves.state !== 'ready') return false;
  const show = caveVisible().filter(c => !c.mesh && c.min[1] < slice.h && c.min[1] + c.size[1] > slice.h);      // le maillage des Profondeurs n'est pas une coque fermée
  if (!show.length) return false;
  const P = caves.mask || (caves.mask = program(CAVE_VS, CAVE_MASK_FS));
  gl.useProgram(P.p);
  gl.uniformMatrix4fv(P.u.uVP, false, V.vp); setClip(P);
  gl.colorMask(false, false, false, false); gl.depthMask(false); gl.disable(gl.DEPTH_TEST); gl.disable(gl.CULL_FACE);
  gl.enable(gl.STENCIL_TEST); gl.stencilMask(0xFF); gl.stencilFunc(gl.ALWAYS, 0, 0xFF);
  gl.stencilOpSeparate(gl.FRONT, gl.KEEP, gl.KEEP, gl.INCR_WRAP); gl.stencilOpSeparate(gl.BACK, gl.KEEP, gl.KEEP, gl.DECR_WRAP);
  for (const c of show) {
    gl.uniform3fv(P.u.uMin, c.min); gl.uniform3fv(P.u.uSize, c.size);
    gl.bindVertexArray(c.vao);
    gl.drawElements(gl.TRIANGLES, c.ni, c.type, 0);
  }
  gl.bindVertexArray(null);
  gl.stencilOp(gl.KEEP, gl.KEEP, gl.KEEP); gl.disable(gl.STENCIL_TEST);
  gl.colorMask(true, true, true, true); gl.depthMask(true); gl.enable(gl.DEPTH_TEST); gl.enable(gl.CULL_FACE);
  return true;
}

// deep : les grottes des Profondeurs (vue « Tout »), dessinées pendant que leur relief est en place ; les autres sinon.
function drawCaves(S, deep) {
  if (caves.state === 'idle') loadCaveList();
  if (caves.state !== 'ready') return;
  const eye = V.eye, hideSky = skyHidden(), show = caveVisible().filter(c => c.deep === !!deep && !((c.sky || c.high) && hideSky) && (!blur.pass || (c.sky || c.high ? 2 : 1) === blur.pass));
  if (!show.length) return;
  const P = caves.prog;
  gl.useProgram(P.p);
  gl.enable(gl.DEPTH_TEST); gl.depthMask(true); gl.disable(gl.BLEND);
  gl.enable(gl.CULL_FACE); gl.frontFace(CAVE_FRONT);
  gl.uniformMatrix4fv(P.u.uVP, false, V.vp);
  gl.uniform3fv(P.u.uEye, eye); gl.uniform3fv(P.u.uHaze, S.haze); gl.uniform1f(P.u.uDist, cam.dist); setClip(P);
  gl.uniform3fv(P.u.uSun, S.dir); gl.uniform3fv(P.u.uSunCol, S.sun); gl.uniform3fv(P.u.uSkyCol, S.sky);
  gl.uniform1i(P.u.uC, 1); gl.uniform1i(P.u.uG, 2); gl.uniform1i(P.u.uH, 3); gl.uniform4fv(P.u.uGExt, MAP_EXT);
  gl.uniform1i(P.u.uGC, SKYCLIP_UNIT); gl.uniform4fv(P.u.uGCExt, skyClip.ext);      // carte du ciel nette (îles seulement : la branche uOut de CAVE_FS)
  const now = performance.now(), blend = ui.blend;
  // roche texturée (« Vraies textures ») : chargée à la première fois qu'une grotte, une île ou un morceau du maillage est en vue
  const wantRock = typeof structures === 'object' && structures.tex && structures.texFam[1];      // la roche suit la famille « Rochers »
  if (wantRock && !caves.rock) loadRock();
  const rockOn = wantRock && caves.rock instanceof WebGLTexture;
  gl.uniform1i(P.u.uRock, ROCK_UNIT);
  {      // grain de l'herbe sur le dessus des îles (topGrain) : le tableau du sol texturé, unité 17
    const mat = typeof groundTex === 'function' && groundTex() && ground.state === 2;
    gl.uniform1i(P.u.uMat, 17); gl.uniform1f(P.u.uMatAll, mat ? 1 : 0);
    if (ground.tex || ground.blank) { const au = gl.getParameter(gl.ACTIVE_TEXTURE); gl.activeTexture(gl.TEXTURE17); gl.bindTexture(gl.TEXTURE_2D_ARRAY, ground.tex || ground.blank); gl.activeTexture(au); }
  }
  if (rockOn) { gl.activeTexture(gl.TEXTURE0 + ROCK_UNIT); gl.bindTexture(gl.TEXTURE_2D_ARRAY, caves.rock); }
  // Maillage des Profondeurs : rasé à la hauteur du dessus des murs (les plateaux sombres du relief), comme le reste de la
  // carte. Au-dessus, les colonnes s'évasent pour rejoindre la voûte, qui n'est pas exportée : leur bord faisait une couronne déchirée.
  const sliceY = slice.on ? slice.h : 1e9, meshTop = Math.min(sliceY, WALL_U16 * HS + BASE + 0.5);
  // Face de coupe du maillage (voir meshCaps) : seulement quand l'oeil est au-dessus du plan, tous les regards le traversent alors.
  // Dessous (vue rasante dans les Profondeurs, sonde de contact), on est dans le vide ou dans la roche : faces arrière retirées, comme avant.
  const meshCap = eye[1] > meshTop + 1 ? Math.max(0, WALL_U16 * HS + BASE - meshTop) : -1;
  gl.uniform3fv(P.u.uBoreO, eye); gl.uniform3f(P.u.uBoreD, V.f[0], V.f[1], V.f[2]); gl.uniform1f(P.u.uBoreR, under.on ? Math.max(8, cam.dist * 0.3) : 0);
  for (const c of show) {
    gl.uniform3fv(P.u.uMin, c.min); gl.uniform3fv(P.u.uSize, c.size);
    if (c.chasm) gl.uniform3fv(P.u.uTint, CAVE_CHASM); else gl.uniform3f(P.u.uTint, 1, 1, 1);
    gl.uniform1f(P.u.uSliceY, c.mesh ? meshTop : sliceY);
    if (c.sky && winGL) gl.disable(gl.CULL_FACE); else gl.enable(gl.CULL_FACE);      // île dans la fenêtre du suivi : ses faces arrière font la roche pleine (CAVE_FS)
    gl.uniform1f(P.u.uRockOn, !rockOn ? 0 : c.mesh ? 1 : 2);
    gl.uniform1f(P.u.uEdit, c.mesh || CAVE_EDIT.test(c.name) ? 1 : 0);     // rochers et buttes des Profondeurs : le dessus prend la couleur du sol
    const rock = c.sky;
    gl.uniform1f(P.u.uOut, !rock ? 0 : LAYER.isles || LAYER.stack ? 1 : 2);
    const cx = c.c[0], cz = c.c[2], hx = c.size[0] / 2, hz = c.size[2] / 2;
    const dc = Math.max(1, Math.hypot(cx - eye[0], c.c[1] - eye[1], cz - eye[2]) - c.rad);
    let mt = null;
    if (rock) {
      // une île du ciel n'a pas de lèvre : il ne lui faut que sa tuile de la carte 2D du ciel
      gl.uniform3f(P.u.uCOrg, 0, 0, 0);
      if (blend > 0) mt = skyMapTile(cx, cz, Math.max(hx, hz), dc, now);
    } else if (c.mesh || caveGround(c, P)) {
      // couleur du sol pour la lèvre : tuile de sol la plus fine déjà chargée qui contient toute la grotte, et sa tuile de carte 2D
      // (morceau du maillage des Profondeurs : la tuile de son carré de 250 m, ou une plus grande ; ce qui dépasse du carré
      // prend la couleur du bord ; il n'a pas besoin de l'altitude du relief, une grille vide suffit)
      if (c.mesh) {
        gl.activeTexture(gl.TEXTURE3);
        if (!caves.flat) {
          caves.flat = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, caves.flat);
          for (const p of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, p, gl.NEAREST);
          gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
          gl.texImage2D(gl.TEXTURE_2D, 0, gl.R32F, 2, 2, 0, gl.RED, gl.FLOAT, new Float32Array(4));
        } else gl.bindTexture(gl.TEXTURE_2D, caves.flat);
        gl.uniform4f(P.u.uHExt, c.min[0], c.min[2], 1 / c.size[0], 1 / c.size[2]); gl.uniform2f(P.u.uHN, 2, 2);
      }
      const px = c.mesh ? c.tc[0] : cx, pz = c.mesh ? c.tc[1] : cz;
      let t = root, L = 0, tx = 0, tz = 0;
      for (;;) {
        const n = 2 << L, size = W / n, x = Math.floor((px + W / 2) / size), z = Math.floor((pz + W / 2) / size), q = tiles.get(key(L + 1, x, z));
        if (!q || q.state !== 'ready' || (c.mesh ? size < MESH_TILE : cx - hx < q.x0 || cz - hz < q.z0 || cx + hx > q.x0 + size || cz + hz > q.z0 + size)) break;
        t = q; L++; tx = x; tz = z;
      }
      t.used = frameNo;
      gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, t.cTex);
      gl.uniform3f(P.u.uCOrg, t.x0, t.z0, t.size);
      if (blend > 0 && mapTileFor(L, tx, tz, dc, now)) mt = mapPick.cur;
    } else gl.uniform3f(P.u.uCOrg, 0, 0, 0);
    if (mt) { gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, mt.tex); gl.uniform3f(P.u.uGOrg, mt.x0, mt.z0, mt.size); }
    else gl.uniform3f(P.u.uGOrg, 0, 0, 0);
    gl.uniform1f(P.u.uBlend, mt ? blend : 0);
    gl.bindVertexArray(c.vao);
    gl.drawElements(gl.TRIANGLES, c.ni, c.type, 0);
  }
  gl.enable(gl.CULL_FACE);
  if (meshCap >= 0) { const ms = show.filter(c => c.mesh); if (ms.length) meshCaps(ms, S, eye, meshTop, meshCap); }
  gl.bindVertexArray(null);
  gl.activeTexture(gl.TEXTURE0);
  gl.frontFace(gl.CCW);
}
const CAVE_FRONT = gl ? gl.CCW : 0;      // sens des triangles du jeu vus de l'intérieur

// ───────── case « Sous le sol » ─────────
(function () {
  const box = document.getElementById('under'), keysHelp = document.getElementById('underKeys');
  if (!box) return;
  const apply = () => {
    under.on = box.checked;
    if (keysHelp) keysHelp.hidden = !box.checked;
    if (!box.checked) caveStatus('');
    under.cave = false; under.off = 0; under.nudged = false; under.lost = 0; under.deep = false; cam.up = 0;
    dirty = true;
  };
  box.addEventListener('change', () => { apply(); window.dispatchEvent(new Event('carte:sous-sol')); });
  window.addEventListener('carte:accueil', () => { if (box.checked) { box.checked = false; box.dispatchEvent(new Event('change')); } });
  // monter / descendre le point visé avec les deux boutons (un appui maintenu répète)
  let timer = 0;
  const stop = () => { clearInterval(timer); timer = 0; };
  for (const [id, dir] of [['underUp', 1], ['underDown', -1]]) {
    const b = document.getElementById(id);
    if (!b) continue;
    const step = () => { cam.y += dir * Math.max(0.5, cam.dist * 0.03); under.nudged = true; clampCam(); };
    b.addEventListener('pointerdown', e => { e.preventDefault(); stop(); step(); timer = setInterval(step, 40); });
    for (const ev of ['pointerup', 'pointerleave', 'pointercancel']) b.addEventListener(ev, stop);
    b.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); step(); } });
  }
  apply();
})();

// ───────── cases « Coupe horizontale » et « Limiter à la carte 2D » ─────────
(function () {
  const box = document.getElementById('slice'), keysHelp = document.getElementById('sliceKeys'), underBox = document.getElementById('under');
  if (box) {
    const apply = () => {
      slice.on = box.checked;
      if (keysHelp) keysHelp.hidden = !box.checked;
      if (slice.on) {
        if (!LAYER.stack) cam.up = 0;      // vue « Tout » : le point visé reste parmi les îles tant que la coupe ne les a pas dépassées (SKY_CUT)
        // première coupe un peu sous le sol visé, pour qu'on voie tout de suite la tranche
        let g = 150;
        try { g = LAYER.stack ? cam.y : (LAYER.isles ? isles.last : groundHeight(cam.x, cam.z)) * ui.exag; } catch (e) { /* relief pas encore chargé */ }      // ciel : on coupe l'île visée
        slice.h = Math.max(SLICE_MIN, Math.min(SLICE_MAX, Math.round(g - Math.max(8, Math.min(60, cam.dist * 0.04)))));
      }
      dirty = true;
    };
    box.addEventListener('change', apply);
    // Curseur vertical : le quart du bas couvre le sous-sol (de SLICE_MIN à l'altitude 0 du relief, pour les abîmes),
    // le reste couvre le relief (0 à SLICE_MAX), où il faut de la précision.
    const bar = document.getElementById('sliceBar'), range = document.getElementById('sliceRange'), out = document.getElementById('sliceOut');
    const LOW = LAYER.stack ? 0.4 : 0.25, keysAlt = document.getElementById('sliceKeysAlt');
    const toH = p => p < LOW ? SLICE_MIN * (1 - p / LOW) : (p - LOW) / (1 - LOW) * SLICE_MAX;
    const toP = h => h < 0 ? LOW * (1 - h / SLICE_MIN) : LOW + h / SLICE_MAX * (1 - LOW);
    // le curseur reste affiché en permanence : le bouger met la coupe en route, sans passer par la case
    if (range) range.addEventListener('input', () => {
      if (!slice.on) { box.checked = true; slice.on = true; if (!LAYER.stack) cam.up = 0; if (keysHelp) keysHelp.hidden = false; }
      slice.h = Math.max(SLICE_MIN, Math.min(SLICE_MAX, toH(range.value / 1000))); dirty = true;
    });
    // Vue « Tout » : un bouton par niveau (Ciel, Surface, Profondeurs), affiché à gauche du curseur, à sa hauteur, quand on
    // survole le curseur. Il amène le curseur en douceur à l'altitude qui découvre ce niveau (rien de coupé ; coupe juste
    // au-dessus du relief de la Surface ; coupe juste sous le plafond des Profondeurs) et la caméra y va en travelling.
    const levels = document.getElementById('sliceLevels'), SLICE_SURFACE = SKY_CUT, SKY_DEFAULT = 1400;
    let levelNow = null;
    if (levels && range && LAYER.stack) {
      levels.hidden = false;
      const buttons = [...levels.querySelectorAll('button')];
      const levelAlt = id => id === 'ciel' ? SLICE_MAX : id === 'surface' ? SLICE_SURFACE : Math.max(SLICE_MIN, (DEEP && DEEP.top ? DEEP.top : -240) - 12);
      // chaque bouton se place en face de la position du curseur pour son niveau (le curseur parcourt la piste moins son bouton rond)
      const place = () => {
        const r = range.getBoundingClientRect(), b = bar.getBoundingClientRect(), knob = 8;
        for (const el of buttons) el.style.top = (r.top - b.top + knob + (1 - toP(levelAlt(el.dataset.level))) * (r.height - 2 * knob)).toFixed(1) + 'px';
      };
      place();
      window.addEventListener('resize', place);
      bar.addEventListener('pointerenter', place);
      bar.addEventListener('focusin', place);
      let anim = 0;
      let heading = null;      // niveau vers lequel un travelling est en cours
      // travelling interrompu (curseur repris en main) : la caméra reste au niveau où elle se trouve
      const stop = () => { if (anim) { cancelAnimationFrame(anim); anim = 0; cam.glide = 0; heading = null; if (cam.up > BLUR_GAP && !under.on) { cam.sky = true; isles.last = cam.y / ui.exag; } } };
      const go = id => {
        stop();
        cam.sky = false; heading = id;
        const to = levelAlt(id);
        // travelling : le point visé monte à la hauteur des îles voisines (ciel) ou revient au sol du niveau choisi
        let up1 = 0, alt = SKY_DEFAULT;
        if (id === 'ciel') {
          let h = null, g = 0;
          try { g = groundHeight(cam.x, cam.z); } catch (e) { /* relief pas encore chargé */ }
          // l'île la plus proche, à condition qu'elle soit vraiment en l'air (pas un objet posé près du sol)
          for (let r = 60; r <= 2000 && h === null; r *= 1.3) { const v = isleHeight(cam.x, cam.z, r); if (v !== null && v - g >= 200) h = v; }      // pas serré : au premier rayon qui touche une île, le carré ne déborde guère sur ses voisines plus hautes
          if (h !== null) alt = h;
          up1 = Math.max(0, Math.min(VIEW_MAX, alt - g));
        }
        const up0 = cam.up, travel = !under.on;      // sous le sol, le point visé a ses propres règles
        if (!slice.on && id !== 'ciel') {
          box.checked = true; slice.on = true; slice.h = SLICE_MAX;
          if (keysHelp) keysHelp.hidden = false;
        }
        // on anime la position du curseur, pas l'altitude : il glisse à vitesse régulière sur ses deux échelles
        const p0 = toP(slice.on ? slice.h : SLICE_MAX), p1 = toP(to), t0 = performance.now();
        const dur = Math.max(450 + 1100 * Math.abs(p1 - p0), travel ? Math.min(1600, 450 + Math.abs(up1 - up0) * 0.8) : 0);
        cam.glide = t0 + dur + 1500;
        const step = now => {
          const t = Math.min(1, (now - t0) / dur), e = t * t * (3 - 2 * t);
          if (slice.on) slice.h = t < 1 ? toH(p0 + (p1 - p0) * e) : to;
          if (travel) cam.up = up0 + (up1 - up0) * e;
          dirty = true;
          if (t < 1) { anim = requestAnimationFrame(step); return; }
          anim = 0; heading = null;
          if (id === 'ciel' && travel) { cam.sky = true; isles.last = alt; }      // au ciel : le point visé suit désormais le dessus des îles (followGround)
          if (id === 'ciel' && slice.on) { box.checked = false; slice.on = false; if (keysHelp) keysHelp.hidden = true; }      // tout en haut : plus de coupe
        };
        anim = requestAnimationFrame(step);
      };
      for (const b of buttons) b.addEventListener('click', () => go(b.dataset.level));
      range.addEventListener('input', stop); box.addEventListener('change', stop);
      // Espace / C : un niveau plus haut ou plus bas que celui où se trouve la caméra
      const ORDER = ['prof', 'surface', 'ciel'];
      const camLevel = () => heading || (slice.on && DEEP && DEEP.top && slice.h < DEEP.top ? 'prof' : cam.sky && !(slice.on && slice.h <= SKY_CUT) ? 'ciel' : 'surface');
      window.addEventListener('carte:niveau', e => { const i = ORDER.indexOf(camLevel()) + e.detail; if (i >= 0 && i < ORDER.length) go(ORDER[i]); });
      // suivi de Link (suivi.js) : la carte passe d'elle-même au niveau où il se trouve
      // « tout » (vue miroir à la Surface) : plus de coupe, on doit voir les îles au-dessus de soi comme dans le jeu
      window.addEventListener('carte:aller', e => {
        if (e.detail === 'tout') { stop(); if (slice.on) { box.checked = false; box.dispatchEvent(new Event('change')); } cam.sky = false; cam.up = 0; dirty = true; }
        else if (ORDER.includes(e.detail) && camLevel() !== e.detail) go(e.detail);
      });
      // le bouton allumé dit à quel niveau on se trouve ; aucun dans la vue de départ (caméra au sol, ciel visible)
      levelNow = () => {
        const id = slice.on && DEEP && DEEP.top && slice.h < DEEP.top ? 'prof' : slice.on && slice.h <= SKY_CUT ? 'surface' : cam.sky ? 'ciel' : 'tout';
        if (id === levels.dataset.now) return;
        levels.dataset.now = id;
        for (const b of buttons) b.setAttribute('aria-pressed', b.dataset.level === id);
        place();      // le plafond des Profondeurs n'est connu qu'une fois leurs tuiles décrites
      };
    }
    // appelé à chaque image (hud) : le curseur suit aussi Espace / C
    slice.sync = () => {
      if (levelNow) levelNow();
      if (keysAlt && keysAlt.hidden !== under.on) keysAlt.hidden = under.on;      // sous le sol, Espace / C règlent le point visé
      if (!range) return;
      // sans coupe, le curseur attend tout en haut : rien n'est rasé
      const v = slice.on ? String(Math.round(toP(slice.h) * 1000)) : range.max;
      if (range.value !== v) range.value = v;
      const t = slice.on ? Math.round(slice.h / ui.exag - SEA).toLocaleString(LOCALE) + ' m' : SLICE_NONE;
      if (out && out.textContent !== t) out.textContent = t;
    };
    window.addEventListener('carte:accueil', () => { if (box.checked || slice.on) { box.checked = false; box.dispatchEvent(new Event('change')); } });
    box.checked = false; apply(); slice.sync();
  }
  const crop = document.getElementById('crop');
  if (crop) {
    try { crop.checked = localStorage.getItem('carte3d.carte2d') === '1'; } catch (e) { /* stockage indisponible */ }
    const set = () => { ui.crop = crop.checked; dirty = true; };
    crop.addEventListener('change', () => { set(); try { localStorage.setItem('carte3d.carte2d', crop.checked ? '1' : '0'); } catch (e) { /* stockage indisponible */ } });
    set();
  }
})();
