'use strict';
// Carte 3D d'Hyrule : rendu WebGL2 d'un quadtree de tuiles (altitude + couleur du sol + eau + carte 2D du jeu).
// Les tuiles sont produites par tools/export.exe ; voir LISEZMOI.md.

// Les cartes du jeu. La page ouvre « tout » (les trois niveaux empilés), la seule proposée ; les autres ne s'ouvrent que
// par l'adresse (?carte=surface, ?carte=ciel, ?carte=profondeurs), pour le dépannage.
//   data    : dossier des tuiles (tools/export.exe) et des repères
//   structs : dossier des structures (tools/structures.exe)
//   base    : altitude du jeu correspondant à l'altitude 0 des tuiles (les Profondeurs sont rangées de 0 à 800 m, comme la Surface)
const LAYERS = {
  surface: { name: t('Surface'), data: 'data/surface/', structs: 'data/structures/', base: 0 },
  // ciel : pas de relief propre, on montre celui de la Surface en contrebas, avec sa propre carte 2D ; les îles sont des
  // objets et des maillages (isles). La carte 2D du ciel (skyMap) n'est appliquée qu'à eux : sur le sol, elle y imprimait le dessin des îles
  ciel: { name: t('Ciel'), data: 'data/surface/', marks: 'data/ciel/reperes.json', structs: 'data/ciel/structures/', base: 0, top: 3000, isles: true, skyMap: 'data/ciel/g/', view: [330, 1230, 2600] },
  // profondeurs : tuiles décalées de 1300 m (altitude du jeu = altitude des tuiles + base), lumière de caverne (dark)
  profondeurs: { name: t('Profondeurs'), data: 'data/profondeurs/', structs: 'data/profondeurs/structures/', base: -1300, top: 1100, dark: true },
  // tout : les trois cartes à leur altitude réelle. Le repère est celui de la Surface ; les îles du ciel (sky) flottent
  // au-dessus, les Profondeurs (deep) sont un second relief dessiné 1 300 m plus bas (voir newTerrain et render()).
  tout: { name: t('Tout'), data: 'data/surface/', structs: 'data/structures/', base: 0, top: 3000, stack: true, skyMap: 'data/ciel/g/',
    sky: { marks: 'data/ciel/reperes.json', structs: 'data/ciel/structures/' },
    deep: { data: 'data/profondeurs/', marks: 'data/profondeurs/reperes.json', structs: 'data/profondeurs/structures/', base: -1300 } },
};
const LAYER_ID = (() => { const v = new URLSearchParams(location.search).get('carte'); return LAYERS[v] ? v : 'tout'; })();
const LAYER = LAYERS[LAYER_ID];
const MARK_DATA = LAYER.marks || LAYER.data + 'reperes.json';
const SEA = 105.9 - LAYER.base;   // altitude, dans le repère des tuiles, du zéro de l'altitude affichée (la mer, à 105,9 m dans le jeu)
const FOV = 45 * Math.PI / 180;
const GRID = 128;              // segments de maillage par tuile
const GRID_FINE = 256;         // maillage complet (1 sommet par point) pour les tuiles vues de très près
const GRID_LOW = 64, GRID_MIN = 32;   // maillages lâches : tuiles lointaines, noeuds qui ne couvrent qu'une partie de leur tuile, eau
const LOW_ERR_PX = 0.75;       // une tuile passe à un maillage plus lâche tant que l'écart de relief qui en résulte reste sous cette taille à l'écran
const MIN_DIST = 4;            // distance minimale de la caméra à son point de visée (m)
const MAX_DIST = 26000;        // distance maximale : c'est le niveau de zoom 0, chaque niveau divise la distance par deux
const MAX_TILES = 700;         // tuiles gardées en mémoire
const MAX_LOADS = 6;           // chargements simultanés
// Sol en haute définition (cases « Sol » sous « Vraies textures » et « Modèles détaillés », structures.js) :
// - textures : les 121 textures de sol du jeu (data/textures/sol-512.bin, tableau de textures) posées selon les matériaux de
//   chaque tuile (tuiles m/, voir export.cs « materiaux ») ; pleines jusqu'à MAT_NEAR m de l'oeil, fondues vers la couleur
//   moyenne à MAT_FAR. MAT_TILE : côté (m) que couvre une texture.
// - relief : maillage complet et tuiles fines plus tôt (voir visit).
const MAT_NEAR = 500, MAT_FAR = 1100, MAT_TILE = 8, MAT_MIN_L = 4;
const MAT_SOFT = 0.2;               // part de la texture du sol, même de tout près (plus fort, le sol paraît trop contrasté)
const MAT_GAIN = [1.35, 1.25];      // murs des Profondeurs seulement : contraste du grain de près, et ce qui s'y ajoute au loin
const MAT_WALL = 110;      // Profondeurs : texture de roche des murs du relief (la plus fréquente sur leurs pentes raides)
const ground = { tex: null, state: 0, blank: null, blankM: null };
const groundTex = () => typeof structures === 'object' && structures.tex && structures.texFam[3] === true;
const groundFine = () => typeof structures === 'object' && structures.hd && structures.hdFam[3] === true;
const TEXEL_PX = 1.4;          // on raffine une tuile quand un de ses texels dépasse cette taille à l'écran
const MAP_TS = 375;            // pixels par tuile de la carte 2D du jeu
const MAP_MAX = 7;             // niveau le plus fin de la carte 2D
const MAP_EXT = [-6000, -5000, 6000, 5000];   // étendue de la carte 2D dans le monde (x0, z0, x1, z1)
const MAP_PIN = 3;             // niveaux de la carte 2D gardés en permanence (57 tuiles)
const MAP_FADE = 350;          // durée du fondu d une tuile de carte qui arrive (ms)
const MAP_LOADS = 10;          // chargements simultanés de tuiles de carte
const MAX_MAP_TILES = 480;

const canvas = document.getElementById('gl');
const gl = canvas.getContext('webgl2', { antialias: true, alpha: false, stencil: true, powerPreference: 'high-performance' });

function fatal(title, text) {
  document.getElementById('fatalTitle').textContent = title;
  document.getElementById('fatalText').textContent = text;
  document.getElementById('fatal').style.display = 'grid';
}

// ───────────────────────── shaders ─────────────────────────

const COMMON = `#version 300 es
precision highp float;
precision highp sampler2D;
uniform sampler2D uH;      // altitude : R = octet fort, G = octet faible
uniform float uHScale;     // u16 -> mètres
uniform float uBase;       // altitude de l'altitude 0 des tuiles (Profondeurs de la vue « Tout » : -1300)
float heightAt(vec2 c) {   // c = position dans le coeur 256x256 de la tuile (0..1)
  vec4 t = textureLod(uH, (c * 256.0 + 2.5) / 260.0, 0.0);
  return (t.r * 65280.0 + t.g * 255.0) * uHScale + uBase;
}
`;

const TERRAIN_VS = COMMON + `
layout(location = 0) in vec3 aPos;   // x, z dans 0..1 ; y = 1 pour la jupe qui masque les raccords
uniform mat4 uVP;
uniform vec3 uTile;        // origine x, origine z, taille (monde)
uniform vec3 uUV;          // décalage et échelle dans la tuile de données
uniform float uExag;
uniform float uSliceY;     // coupe horizontale : le relief est aplati à cette altitude (très grand = pas de coupe)
out vec2 vC;
out vec3 vWorld;
out float vH, vSkirt;
void main() {
  vC = uUV.xy + aPos.xz * uUV.z;
  vH = heightAt(vC);
  vSkirt = aPos.y;
  vWorld = vec3(uTile.x + aPos.x * uTile.z, min(vH * uExag, uSliceY) - aPos.y * uTile.z * 0.04, uTile.y + aPos.z * uTile.z);
  gl_Position = uVP * vec4(vWorld, 1.0);
}`;

// Percée de la vue sous le sol : tout ce qui se trouve dans un cylindre allant de l'oeil jusqu'un peu derrière le point visé est retiré.
const CUT = `
uniform vec3 uCutO;        // oeil
uniform vec4 uCutD;        // direction de visée, longueur du cylindre
uniform float uCutR;       // rayon ; 0 = pas de percée
float cutEdge(vec3 p) {    // < 0 : dans la percée ; sinon distance au bord, en rayons
  if (uCutR <= 0.0) return 1e9;
  vec3 q = p - uCutO; float t = dot(q, uCutD.xyz);
  if (t > uCutD.w) return 1e9;
  return length(q - uCutD.xyz * t) / uCutR - 1.0;
}
`;

// Coupe horizontale (case « Coupe horizontale ») : tout ce qui dépasse l'altitude uSliceY est retiré et la matière coupée
// est montrée pleine, d'une couleur unie. Limite à la carte 2D (case « Limiter à la carte 2D ») : rien hors de uCrop.
// Matière de la roche des îles du ciel, sans texture : grandes plaques, strates horizontales sur les parois et grain fin
// de près. Rend un facteur de couleur autour de 1 (p : position monde, n : normale, d : distance à l'oeil).
const GRAIN = `
float grainH(vec3 p) { p = fract(p * 0.3183099 + 0.1); p *= 17.0; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
float grainN(vec3 x) {
  vec3 i = floor(x), f = fract(x); f = f * f * (3.0 - 2.0 * f);
  return mix(mix(mix(grainH(i), grainH(i + vec3(1, 0, 0)), f.x), mix(grainH(i + vec3(0, 1, 0)), grainH(i + vec3(1, 1, 0)), f.x), f.y),
             mix(mix(grainH(i + vec3(0, 0, 1)), grainH(i + vec3(1, 0, 1)), f.x), mix(grainH(i + vec3(0, 1, 1)), grainH(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}
vec3 rockGrain(vec3 p, vec3 n, float d) {
  float big = grainN(p * vec3(0.030, 0.075, 0.030));
  float strata = grainN(vec3(p.y * 0.42 + big * 3.0, p.xz * 0.010));
  float fine = grainN(p * 0.8) * (1.0 - smoothstep(120.0, 600.0, d));
  float side = 1.0 - smoothstep(0.35, 0.8, abs(n.y));
  float v = 1.0 + (big - 0.5) * 0.24 + (strata - 0.5) * 0.34 * side + (fine - 0.5) * 0.14;
  return v * mix(vec3(0.97, 0.99, 1.03), vec3(1.07, 1.0, 0.88), big);
}
`;
const CLIP = `
uniform float uSliceY;     // altitude de coupe ; très grand = pas de coupe
uniform vec4 uCrop;        // étendue gardée (x0, z0, x1, z1)
uniform vec4 uPit[8];      // vue « Tout » : les Profondeurs ne se voient qu'au fond des abîmes en vue (x0, z0, x1, z1)
uniform int uPitN;         // nombre d'abîmes ; 0 = pas de limite
bool cropped(vec3 p) {
  if (p.x < uCrop.x || p.z < uCrop.y || p.x > uCrop.z || p.z > uCrop.w) return true;
  if (uPitN == 0) return false;
  for (int i = 0; i < 8; i++) { if (i >= uPitN) break; vec4 b = uPit[i]; if (p.x > b.x && p.z > b.y && p.x < b.z && p.z < b.w) return false; }
  return true;
}
// Fenêtre du suivi de Link : un rond à l'écran, centré sur lui, où tout est coupé à plat à sa hauteur (voir seeDisc).
uniform vec4 uWin;         // centre (pixels de l'image), rayon (0 = fermée), altitude de coupe
// Au centre du rond, sous la marque de Link, quelques pixels ne sont jamais coupés : la sonde qui dit si Link est caché
// (seeProbe) y lit la profondeur du décor tel qu'il est, fenêtre ouverte ou non.
const float WIN_PROBE = 6.0;
const vec3 WIN_ROCK = vec3(0.215, 0.195, 0.175);      // roche coupée par la fenêtre
bool inWin() { float d = distance(gl_FragCoord.xy, uWin.xy); return d < uWin.z && d > WIN_PROBE; }
bool sliced(vec3 p) { return p.y > uSliceY || (p.y > uWin.w && inWin()); }
// Fenêtre du suivi, îles du ciel : ce point est-il sous de la roche d'île que la fenêtre a coupée ? (voir coverPass)
uniform highp sampler2D uCover;    // roche des îles au-dessus de la coupe, vue d'en haut (profondeur ; 1 = rien)
uniform vec4 uCoverExt;            // x du bord ouest, z du bord sud, 1 / côté ; w = 1 quand l'image est valable
bool covered(vec3 p) {
  if (uCoverExt.w < 0.5) return false;
  vec2 c = vec2(p.x - uCoverExt.x, uCoverExt.y - p.z) * uCoverExt.z;
  if (c.x <= 0.0 || c.y <= 0.0 || c.x >= 1.0 || c.y >= 1.0) return false;
  return texture(uCover, c).r < 0.9999;
}
// Ombres portées (case « Ombres du soleil ») : image de profondeur vue depuis le soleil (shadowUpdate), lue avec comparaison.
uniform highp sampler2DShadow uShadow;
uniform mat4 uShadowM;     // monde -> image d'ombres (0..1 sur les trois axes)
uniform vec4 uShadowP;     // force (0 = pas d'ombres), 1 / côté de l'image, décalage le long de la normale (m), biais de profondeur
float shadowAt(vec3 w, vec3 n) {      // part de soleil reçue : 1 = en plein soleil
  if (uShadowP.x <= 0.0) return 1.0;
  vec3 p = (uShadowM * vec4(w + n * uShadowP.z, 1.0)).xyz;
  vec2 e = min(p.xy, 1.0 - p.xy);
  float edge = min(e.x, e.y);
  if (edge <= 0.0 || p.z <= 0.0 || p.z >= 1.0) return 1.0;
  p.z -= uShadowP.w;
  float t = uShadowP.y, s = texture(uShadow, p) * 2.0;
  s += texture(uShadow, p + vec3(t, t, 0.0)) + texture(uShadow, p + vec3(-t, t, 0.0)) + texture(uShadow, p + vec3(t, -t, 0.0)) + texture(uShadow, p + vec3(-t, -t, 0.0));
  return 1.0 - uShadowP.x * (1.0 - s / 6.0) * smoothstep(0.0, 0.08, edge);      // fondu au bord de l'image d'ombres
}
vec3 capColor(float over, vec3 sky, vec3 sunCol, float sunY) {   // over : épaisseur de matière retirée au-dessus
  vec3 c = mix(vec3(0.45, 0.38, 0.32), vec3(0.27, 0.23, 0.21), smoothstep(0.0, 160.0, over));
  c *= sky * 0.62 + sunCol * max(sunY, 0.0);
  return c / (1.0 + 0.30 * c) * 1.18;
}
`;

// Sol : couleur moyenne des matériaux, fondue vers la carte 2D du jeu selon uBlend (curseur « Sol »).
const TERRAIN_FS = COMMON + CUT + CLIP + `
precision highp sampler2DArray;
uniform sampler2D uC;
uniform sampler2DArray uMat;   // textures de sol du jeu, une par couche
uniform sampler2D uM;          // matériaux de la tuile : R, G = les deux textures mêlées, B = part de la seconde
uniform float uMatOn;          // 1 = la tuile a ses matériaux et le sol texturé est demandé
uniform float uMatAll;         // 1 = le tableau de textures est chargé et le sol texturé est demandé (murs des Profondeurs)
uniform sampler2D uG, uG2;     // carte 2D : tuile courante, et tuile plus grossière d'où l'on vient (fondu à l'arrivée)
uniform vec3 uGOrg, uG2Org;    // origine monde (x, z) et taille de ces tuiles ; taille 0 = pas de tuile
uniform float uGMix;           // part de uG face à uG2
uniform vec4 uGExt;            // étendue de la carte 2D
uniform float uBlend;          // 0 = couleurs, 1 = carte du jeu
uniform float uTexel;          // taille monde d'un texel de la tuile de données
uniform float uExag;
uniform vec3 uSun, uSunCol, uSkyCol, uHaze, uEye;
uniform float uContours, uSea;
uniform float uHole;           // 1 = passe de fond des trous (abîmes, bouches de grotte), voir render()
uniform float uCap;            // coupe horizontale : 0 = relief resté sous la coupe, 1 = face de coupe, 2 = fond sombre des grottes coupées
uniform float uWall;           // Profondeurs : valeur u16 du dessus des murs (WALL_TOP de export.cs) ; 0 = pas de murs
uniform float uWinCap;         // 1 = face de coupe de la fenêtre du suivi (uSliceY vaut alors son altitude), voir render()
in vec2 vC;
in vec3 vWorld;
in float vH, vSkirt;
out vec4 frag;
vec3 matTex(vec4 m, vec2 uv, vec2 dx, vec2 dy) {
  float a = min(floor(m.r * 255.0 + 0.5), 120.0), b = min(floor(m.g * 255.0 + 0.5), 120.0);
  vec3 ca = textureGrad(uMat, vec3(uv, a), dx, dy).rgb;
  if (m.b < 0.01 || a == b) return ca;
  return mix(ca, textureGrad(uMat, vec3(uv, b), dx, dy).rgb, m.b);
}
// Une texture répétée tous les MAT_TILE mètres dessine un quadrillage dès qu'on s'éloigne, puis n'est plus qu'une couleur
// unie : au loin, elle se fond dans la même texture posée 4,7 fois plus grande et tournée de 35 degrés (far.x : sa part),
// puis 22 fois plus grande et tournée de 70 degrés (far.y). Très loin (far.y = 1), la plus fine n'est plus lue.
vec3 matTex2(vec4 m, vec2 uv, vec2 dx, vec2 dy, vec2 far) {
  const mat2 R = mat2(0.1742, 0.1220, -0.1220, 0.1742), R2 = mat2(0.0155, 0.0425, -0.0425, 0.0155);
  vec3 c;
  if (far.x >= 1.0) c = matTex(m, R * uv, R * dx, R * dy);
  else { c = matTex(m, uv, dx, dy); if (far.x > 0.0) c = mix(c, matTex(m, R * uv, R * dx, R * dy), far.x); }
  if (far.y > 0.0) c = mix(c, matTex(m, R2 * uv, R2 * dx, R2 * dy), 0.75 * far.y);
  return c;
}
// Sol : la texture à sa vraie taille, sans contraste ajouté ni agrandissement au loin (essayés puis abandonnés :
// trop contrasté de loin, textures visiblement agrandies). Seul reste, contre le quadrillage, un fondu jusqu'à moitié
// (far) dans la même texture posée 2,3 fois plus grande et tournée de 35 degrés.
vec3 matTexG(vec4 m, vec2 uv, vec2 dx, vec2 dy, float far) {
  vec3 c = matTex(m, uv, dx, dy);
  if (far <= 0.0) return c;
  const mat2 R = mat2(0.3562, 0.2494, -0.2494, 0.3562);
  return mix(c, matTex(m, R * uv, R * dx, R * dy), far);
}
vec2 matFar(float d) { float f2 = smoothstep(500.0, 1800.0, d); return vec2(max(0.7 * smoothstep(20.0, 150.0, d), f2), f2); }
void main() {
  vec3 wdx = dFdx(vWorld) / ${MAT_TILE.toFixed(1)}, wdy = dFdy(vWorld) / ${MAT_TILE.toFixed(1)};
  // Murs des Profondeurs : leurs flancs sont presque verticaux, les couleurs du sol et la carte 2D s'y étiraient en
  // rayures, et les trous que le jeu marque au pied des murs les découpaient en dents. On regarde les 16 points
  // d'altitude autour du fragment : dessus de mur partout = mur ; forte dénivelée sur une pente raide (steep) = flanc,
  // qui prend la couleur unie du mur (sauf tout en bas, où il rejoint le sol) et n'est jamais troué.
  float wLo = 1e9, wHi = 0.0, wTop = 0.0;
  bool steep = false;
  if (uWall > 0.0) {
    ivec2 i0 = ivec2(floor(vC * 256.0 + 2.0)) - 1;
    for (int k = 0; k < 16; k++) {
      vec4 s = texelFetch(uH, clamp(i0 + ivec2(k & 3, k >> 2), ivec2(0), ivec2(259)), 0);
      float u = s.r * 65280.0 + s.g * 255.0;
      wLo = min(wLo, u); wHi = max(wHi, u);
      if (abs(u - uWall) < 4.5) wTop = 1.0;
    }
    steep = (wHi - wLo) * uHScale > max(40.0, 9.0 * uTexel);
  }
  float over = -1.0, hw = 1.0;
  if (uSliceY < 1e8) {
    float hh = heightAt(vC) * uExag; over = hh - uSliceY; hw = max(fwidth(hh), 1e-4);
    // sur un flanc de mur, l'altitude lue dans la tuile n'est pas celle du maillage (un flanc tient dans une maille) :
    // la face de coupe n'y est que ce qui est réellement aplati sur le plan de coupe, sinon le flanc se rayait de sa couleur
    if (steep) over = vWorld.y > uSliceY - 0.02 ? max(over, 0.02) : -1.0;
  }
  if (cropped(vWorld)) discard;
  // fenêtre du suivi : dedans, le relief plus haut que sa coupe est retiré ; sa face de coupe ne se dessine que dedans
  if (uWinCap > 0.5) { if (!inWin()) discard; }
  else if (inWin() && (steep ? vWorld.y : heightAt(vC) * uExag) > uWin.w) discard;
  if ((over > 0.0) != (uCap > 0.5)) discard;
  float edge = cutEdge(vWorld);
  if (edge < 0.0) discard;                              // la percée de la vue sous le sol traverse aussi la face de coupe
  if (uCap > 0.5) {
    if (vSkirt > 0.001) discard;
    if (uCap > 1.5) { frag = vec4(0.035, 0.030, 0.030, 1.0); return; }
    if (uWinCap > 0.5) {
      // fenêtre du suivi : une roche sombre et unie, comme un plan, où les grottes ressortent ; trait clair au bord de la roche
      vec3 wc = mix(WIN_ROCK, vec3(0.52, 0.47, 0.40), 1.0 - smoothstep(0.6, 2.2, over / hw));
      frag = vec4(wc, 1.0); return;
    }
    vec3 cc = capColor(over, uSkyCol, uSunCol, uSun.y);
    cc *= 1.0 - 0.5 * (1.0 - smoothstep(1.0, 2.6, over / hw));      // trait sombre là où la coupe rejoint le relief
    if (uCutR > 0.0) cc *= 0.55 + 0.45 * smoothstep(0.0, 0.05, edge);
    cc = mix(uHaze, cc, exp(-distance(vWorld, uEye) * 0.000014));
    frag = vec4(cc, 1.0); return;
  }
  if (uCutR > 0.0 && vSkirt > 0.001) discard;         // sous le sol, les jupes des tuiles feraient des rideaux autour de la percée
  // Le jeu marque les trous du relief dans ses matériaux (alpha 0 des tuiles de couleur) : on n'y dessine pas le sol.
  bool hole = texture(uC, (vC * 256.0 + 2.5) / 260.0).a < 0.5;
  float wall = 0.0;
  if (uWall > 0.0) {
    if (wTop > 0.5 && wHi - wLo < 8.0) wall = 1.0;
    else if (steep) {
      float q = ((vH - uBase) / uHScale - wLo) / (wHi - wLo);
      wall = clamp(q * 30.0, 0.0, 1.0);
      if (hole && q > 0.004) { wall = 1.0; hole = false; }
    }
  }
  if (uHole > 0.5) { if (!hole) discard; frag = vec4(0.035, 0.026, 0.032, 1.0); return; }
  if (hole) discard;
  float e = 1.0 / 256.0;
  float hL = heightAt(vC - vec2(e, 0.0)), hR = heightAt(vC + vec2(e, 0.0));
  float hD = heightAt(vC - vec2(0.0, e)), hU = heightAt(vC + vec2(0.0, e));
  vec3 n = normalize(vec3((hL - hR) * uExag, 2.0 * uTexel, (hD - hU) * uExag));
  float nl = max(dot(n, uSun), 0.0) * shadowAt(vWorld, n);
  vec3 alb = texture(uC, (vC * 256.0 + 2.5) / 260.0).rgb;
  // Sol texturé : les quatre points de matériaux autour du fragment, fondus comme la couleur moyenne ; là où ils sont
  // identiques (presque partout), une seule lecture. Sur les pentes raides la texture, posée à plat, s'étirait : elle y est
  // projetée de côté.
  float dEye = distance(vWorld, uEye), det = 1.0;
  float matK = uMatOn > 0.5 ? ${MAT_SOFT.toFixed(2)} - ${MAT_SOFT.toFixed(2)} * smoothstep(${MAT_NEAR.toFixed(1)}, ${MAT_FAR.toFixed(1)}, dEye) : 0.0;
  if (matK > 0.0) {
    float far = 0.5 * smoothstep(20.0, 150.0, dEye);
    vec3 wp = vWorld / ${MAT_TILE.toFixed(1)};
    vec2 f = vC * 256.0 + 2.0, fr = fract(f);
    ivec2 i0 = ivec2(floor(f)), i1 = min(i0 + 1, ivec2(259));
    vec4 m00 = texelFetch(uM, i0, 0), m10 = texelFetch(uM, ivec2(i1.x, i0.y), 0), m01 = texelFetch(uM, ivec2(i0.x, i1.y), 0), m11 = texelFetch(uM, i1, 0);
    vec3 tex;
    if (m00 == m10 && m00 == m01 && m00 == m11) tex = matTexG(m00, wp.xz, wdx.xz, wdy.xz, far);
    else tex = mix(mix(matTexG(m00, wp.xz, wdx.xz, wdy.xz, far), matTexG(m10, wp.xz, wdx.xz, wdy.xz, far), fr.x),
                   mix(matTexG(m01, wp.xz, wdx.xz, wdy.xz, far), matTexG(m11, wp.xz, wdx.xz, wdy.xz, far), fr.x), fr.y);
    float side = 1.0 - smoothstep(0.55, 0.80, n.y);
    if (side > 0.0) {
      vec4 mn = fr.x < 0.5 ? (fr.y < 0.5 ? m00 : m01) : (fr.y < 0.5 ? m10 : m11);
      float wx = n.x * n.x, wz = n.z * n.z;
      vec3 s = (matTexG(mn, wp.zy, wdx.zy, wdy.zy, far) * wx + matTexG(mn, wp.xy, wdx.xy, wdy.xy, far) * wz) / max(wx + wz, 1e-4);
      tex = mix(tex, s, side);
    }
    // det : le grain de la texture face à la couleur moyenne ; la carte 2D du jeu, fondue par-dessus, le reçoit aussi
    const vec3 LUM = vec3(0.30, 0.59, 0.11);
    det = mix(1.0, clamp(dot(tex, LUM) / max(dot(alb, LUM), 0.02), 0.5, 1.8), matK);
    alb = mix(alb, tex, matK);
  }
  if (uWall > 0.0) {
    vec3 wc = vec3(0.165, 0.149, 0.188);
    if (uMatAll > 0.5 && wall > 0.0) {
      // murs des Profondeurs : leur couleur unie reçoit le grain d'une roche du jeu, projetée selon la pente
      const vec3 LUMW = vec3(0.30, 0.59, 0.11);
      vec4 mw = vec4(${(MAT_WALL / 255).toFixed(5)}, ${(MAT_WALL / 255).toFixed(5)}, 0.0, 1.0);
      vec3 wp = vWorld / ${MAT_TILE.toFixed(1)}, an = n * n; vec2 far = matFar(dEye);
      vec3 t = (matTex2(mw, wp.zy, wdx.zy, wdy.zy, far) * an.x + matTex2(mw, wp.xz, wdx.xz, wdy.xz, far) * an.y + matTex2(mw, wp.xy, wdx.xy, wdy.xy, far) * an.z) / max(an.x + an.y + an.z, 1e-4);
      float wm = max(dot(textureLod(uMat, vec3(0.5, 0.5, ${MAT_WALL.toFixed(1)}), 9.0).rgb, LUMW), 0.02);
      wc *= clamp(1.0 + (dot(t, LUMW) / wm - 1.0) * (${MAT_GAIN[0].toFixed(2)} + ${MAT_GAIN[1].toFixed(2)} * far.y), 0.35, 2.2);
    }
    alb = mix(alb, wc, wall);
    nl = mix(nl, 0.22 + 0.6 * nl, wall);                 // flancs à contre-jour : pas de noir complet
  }
  alb = alb * 1.45;                                      // les textures moyennes du jeu sont sombres
  vec3 col = alb * (uSkyCol * (0.40 + 0.20 * n.y) + uSunCol * nl);
  col = col / (1.0 + 0.30 * col) * 1.18;                 // compression douce des hautes lumières
  if (uBlend > 0.0 && uGOrg.z > 0.0) {
    // la carte s'efface en douceur sur 80 m à son bord
    vec2 inside = min(vWorld.xz - uGExt.xy, uGExt.zw - vWorld.xz);
    float k = uBlend * smoothstep(0.0, 80.0, min(inside.x, inside.y)) * (1.0 - wall);
    if (k > 0.0) {
      vec3 g = texture(uG, (vWorld.xz - uGOrg.xy) / uGOrg.z).rgb;
      if (uGMix < 1.0) g = mix(texture(uG2, (vWorld.xz - uG2Org.xy) / uG2Org.z).rgb, g, uGMix);
      // la carte est déjà un dessin fini : on ne garde qu'un ombrage léger pour lire le relief
      col = mix(col, g * det * 1.25 * (0.50 + 0.14 * n.y + 0.50 * nl * dot(uSunCol, vec3(0.33))), k);
    }
  }
  if (uContours > 0.5) {
    float alt = vH - uSea, w = max(fwidth(alt), 1e-4);
    float minor = 1.0 - smoothstep(0.0, 1.3, abs(fract(alt / 20.0 - 0.5) - 0.5) * 20.0 / w);
    float major = 1.0 - smoothstep(0.0, 1.8, abs(fract(alt / 100.0 - 0.5) - 0.5) * 100.0 / w);
    float fade = 1.0 - smoothstep(6.0, 14.0, w);         // on efface les courbes quand elles se touchent
    col *= 1.0 - fade * max(minor * 0.22, major * 0.42);
  }
  if (uCutR > 0.0) {
    if (!gl_FrontFacing) col *= 0.38;                    // dessous du sol
    col *= 0.55 + 0.45 * smoothstep(0.0, 0.05, edge);    // liseré sombre au bord de la percée
  }
  col = mix(uHaze, col, exp(-dEye * 0.000014));
  frag = vec4(col, 1.0);
}`;

const WATER_VS = COMMON + `
layout(location = 0) in vec3 aPos;
uniform sampler2D uW;      // eau : R/G = altitude, B = type (255 = sec)
uniform mat4 uVP;
uniform vec3 uTile, uUV, uWUV;
uniform float uExag;
out vec2 vC, vCw;
out vec3 vWorld;
out float vWh;
void main() {
  vC = uUV.xy + aPos.xz * uUV.z;
  vCw = uWUV.xy + aPos.xz * uWUV.z;
  vec4 t = textureLod(uW, (vCw * 64.0 + 2.5) / 68.0, 0.0);
  vWh = (t.r * 65280.0 + t.g * 255.0) * uHScale + uBase;
  vWorld = vec3(uTile.x + aPos.x * uTile.z, vWh * uExag, uTile.y + aPos.z * uTile.z);
  gl_Position = uVP * vec4(vWorld, 1.0);
}`;

const WATER_FS = COMMON + CUT + CLIP + `
uniform sampler2D uW;
uniform float uWCell;      // taille monde d une cellule d eau
uniform vec3 uSun, uSunCol, uSkyCol, uHaze, uEye;
in vec2 vC, vCw;
in vec3 vWorld;
in float vWh;
out vec4 frag;
void main() {
  // les 4 échantillons autour du fragment doivent tous être de l'eau
  ivec2 i0 = ivec2(floor(vCw * 64.0 + 2.0));
  float dry = 0.0, lo = 1e9, hi = 0.0;
  for (int k = 0; k < 4; k++) {
    vec4 s = texelFetch(uW, clamp(i0 + ivec2(k & 1, k >> 1), ivec2(0), ivec2(67)), 0);
    float h = (s.r * 65280.0 + s.g * 255.0) * uHScale;
    dry = max(dry, s.b); lo = min(lo, h); hi = max(hi, h);
  }
  if (cutEdge(vWorld) < 0.0 || cropped(vWorld) || sliced(vWorld)) discard;
  if (dry > 0.99) discard;
  if (hi - lo > uWCell * 1.5) discard;                    // deux plans d eau de niveaux différents : pas de mur entre eux
  float depth = vWh - heightAt(vC);
  if (depth < 0.03) discard;
  int m = int(texelFetch(uW, clamp(ivec2(floor(vCw * 64.0 + 2.5)), ivec2(0), ivec2(67)), 0).b * 255.0 + 0.5);
  vec3 shallow = vec3(0.30, 0.62, 0.66), deep = vec3(0.07, 0.25, 0.38);
  float emissive = 0.0, clarity = 14.0;
  if (m == 7) { shallow = vec3(0.24, 0.58, 0.68); deep = vec3(0.04, 0.19, 0.36); clarity = 22.0; }        // mer
  else if (m == 1) { shallow = vec3(0.45, 0.72, 0.70); deep = vec3(0.16, 0.42, 0.46); }                 // eau chaude
  else if (m == 2) { shallow = vec3(0.52, 0.34, 0.60); deep = vec3(0.30, 0.14, 0.40); clarity = 4.0; }  // poison
  else if (m == 3) { shallow = vec3(1.00, 0.55, 0.12); deep = vec3(0.86, 0.25, 0.04); emissive = 1.0; clarity = 2.0; } // lave
  else if (m == 4) { shallow = vec3(0.62, 0.82, 0.88); deep = vec3(0.22, 0.46, 0.62); }                 // eau glacée
  else if (m == 5) { shallow = vec3(0.46, 0.38, 0.26); deep = vec3(0.30, 0.24, 0.16); clarity = 2.0; }  // boue
  else if (m == 6) { shallow = vec3(0.36, 0.74, 0.74); deep = vec3(0.08, 0.36, 0.48); clarity = 24.0; } // eau claire
  float k = 1.0 - exp(-depth / clarity);
  vec3 col = mix(shallow, deep, k);
  vec3 v = normalize(uEye - vWorld);
  float fres = pow(1.0 - max(v.y, 0.0), 4.0);
  float light = mix(0.55 + 0.6 * max(uSun.y, 0.0), 1.0, emissive);
  col = col * light * mix(uSkyCol * 0.5 + uSunCol * 0.5, vec3(1.0), emissive);
  col = mix(col, uHaze * 1.05, fres * 0.55 * (1.0 - emissive));
  float alpha = mix(0.50, 0.93, k);
  alpha = mix(alpha, 0.97, max(fres * 0.6, emissive));
  alpha *= smoothstep(0.03, 0.5, depth);
  float d = distance(vWorld, uEye);
  col = mix(uHaze, col, exp(-d * 0.000014));
  frag = vec4(col, alpha);
}`;

const SKY_VS = `#version 300 es
out vec2 vN;
void main() {
  vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2)) * 2.0 - 1.0;
  vN = p;
  gl_Position = vec4(p, 0.9999, 1.0);
}`;

const SKY_FS = `#version 300 es
precision highp float;
uniform vec3 uF, uR, uU, uHaze, uZenith;
uniform float uUnder;      // vue sous le sol : 1 = oeil au-dessus du relief, 2 = oeil sous le relief
in vec2 vN;
out vec4 frag;
void main() {
  vec3 dir = normalize(uF + uR * vN.x + uU * vN.y);
  float t = smoothstep(0.0, 0.55, dir.y);
  vec3 c = mix(uHaze, uZenith, t);
  // à travers la percée on regarde dans la roche : fond sombre sous l'horizon, ou partout quand l'oeil est lui-même sous terre
  if (uUnder > 0.5) c = mix(vec3(0.085, 0.078, 0.072), c, uUnder > 1.5 ? 0.0 : smoothstep(-0.03, 0.08, dir.y));
  frag = vec4(c, 1.0);
}`;

function program(vs, fs) {
  const p = gl.createProgram();
  for (const [type, src] of [[gl.VERTEX_SHADER, vs], [gl.FRAGMENT_SHADER, fs]]) {
    const s = gl.createShader(type);
    gl.shaderSource(s, src); gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
    gl.attachShader(p, s);
  }
  gl.linkProgram(p);
  if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
  const u = {};
  const n = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS);
  for (let i = 0; i < n; i++) { const name = gl.getActiveUniform(p, i).name; u[name] = gl.getUniformLocation(p, name); }
  return { p, u };
}

// ───────────────────────── état ─────────────────────────

// Un « relief » est un jeu de tuiles complet : index, tuiles chargées, carte 2D, liste à dessiner. Il n'y en a qu'un, sauf
// dans la vue « Tout » où les Profondeurs sont un second relief (DEEP), posé à son altitude réelle (base).
// Tout le code lit les variables globales ci-dessous (tiles, index, HS, BASE…) : useTerrain() y met le relief voulu.
// En dehors de render() et de onGround(), c'est toujours le relief principal (MAIN) qui est en place.
const newMap = dir => ({ dir, tiles: new Map(), wanted: [], pinned: false });      // un jeu de tuiles de la carte 2D du jeu
function newTerrain(data, map, base) {
  return { data, base, map: newMap(map), index: new Map(), tiles: new Map(), root: null, HS: 800 / 65536, maxLevel: 0, top: 0, wall: 0, drawList: [], wanted: [], log: [], rev: 0 };
}
const WALL_U16 = 62500;        // Profondeurs : altitude u16 où export.cs remonte les murs (WALL_TOP)
const MAIN = newTerrain(LAYER.data, LAYER.map || LAYER.data + 'g/', 0);
if (LAYER.dark) MAIN.wall = WALL_U16;
const DEEP = LAYER.deep ? newTerrain(LAYER.deep.data, LAYER.deep.data + 'g/', LAYER.deep.base) : null;
if (DEEP) DEEP.wall = WALL_U16;
const SKY_MAP = LAYER.skyMap ? newMap(LAYER.skyMap) : null;      // carte 2D du ciel : pour les îles seulement (skyMapTile)
let TER = MAIN, GMAP = MAIN.map;      // relief et carte 2D en place
let W = 16000, HS = MAIN.HS, BASE = 0, maxLevel = 0;      // BASE : altitude de l'altitude 0 des tuiles du relief en place
let index = MAIN.index;        // clé -> { L, x, z, min, max, water }
let tiles = MAIN.tiles;        // clé -> tuile chargée ou en cours
let root = null;
let drawList = [], wanted = [];
let terrainLog = MAIN.log;     // dernières tuiles de relief chargées : [numéro, x0, z0, x1, z1]
let terrainRev = 0;            // augmente à chaque tuile de relief chargée (grottes.js refait alors ses altitudes)
let tileEpoch = 0;             // augmente à chaque tuile de relief chargée ou évincée (structures.js garde la tuile de chaque groupe)
let deepShown = false;         // vue « Tout » : les Profondeurs sont dessinées dans cette image
function useTerrain(c) {
  if (TER === c) return;
  TER.drawList = drawList; TER.wanted = wanted;
  TER = c; GMAP = c.map;
  index = c.index; tiles = c.tiles; root = c.root; HS = c.HS; BASE = c.base; maxLevel = c.maxLevel;
  drawList = c.drawList; wanted = c.wanted; terrainLog = c.log; terrainRev = c.rev;
}
function inDeep(fn) { useTerrain(DEEP); try { return fn(); } finally { useTerrain(MAIN); } }
const alt = v => (v * HS + BASE) * ui.exag;      // u16 d'une tuile -> altitude affichée
let activeLoads = 0, frameNo = 0, dirty = true;
let dirtyDyn = false;      // seuls les dragons ont bougé : l'image fixe suffit (voir « Image fixe »)
const key = (L, x, z) => (L * 1024 + z) * 1024 + x;

const cam = { x: -250, z: -150, y: 130, yaw: 0, pitch: 0.95, dist: 9000, lift: 0, vy: 0, up: 0, glide: 0, sky: false, back: 1 };   // back : recul de l'oeil quand la fenêtre du suivi fait loupe (voir lensNow)   // sky : vue « Tout », la caméra est au niveau du ciel (le point visé suit le dessus des îles)   // glide : heure jusqu'à laquelle un changement de niveau est en cours (pas de saut de caméra)   // up : hauteur du point visé au-dessus du sol (Espace / C)   // y et lift : voir followGround
const ui = { exag: 1, sunHour: 15, water: true, contours: false, blend: 0, pitchLock: null, crop: true };      // crop : relief, mer et objets limités au bord de la carte du jeu (toujours, plus de case)   // pitchLock : inclinaison verrouillée (radians) ou null   // blend : 0 = couleurs, 1 = carte du jeu
// orbite autour d'un repère : on (en cours), ease (l'inclinaison rejoint encore ORBIT_PITCH)
const follow = { on: false, alt: null, view: null, see: null, win: null, touch: null };      // touch : point [x, y, z] dont on demande s'il touche quelque chose (pieds de Link), voir touchProbe      // see : point à surveiller { p } = les pieds de Link, voir seeProbe ; win : fenêtre ronde { p, a, r }, voir seeDisc
// Fenêtre ronde du suivi de Link, ouverte par suivi.js quand quelque chose le cache (follow.win : p = ses pieds, a = altitude
// de coupe, r = ouverture de 0 à 1). Rend son centre et son rayon à l'écran (pixels CSS) et son altitude, ou null.
// Dans ce rond tout ce qui dépasse l'altitude a est coupé à plat, comme par la coupe horizontale : uWin dans CLIP.
let winGL = null;              // la même pour l'image en cours, en pixels de l'image (voir render et setClip)
function seeDisc() {
  const s = follow.win;
  if (!s || s.r <= 0 || under.on) return null;
  const m = V.vp, x = s.p[0], y = s.p[1] + 1, z = s.p[2], cw = m[3] * x + m[7] * y + m[11] * z + m[15];
  if (cw <= 0.5) return null;
  const w = canvas.clientWidth, h = canvas.clientHeight, k = s.r * s.r * (3 - 2 * s.r);
  return { x: ((m[0] * x + m[4] * y + m[8] * z + m[12]) / cw * 0.5 + 0.5) * w, y: (0.5 - (m[1] * x + m[5] * y + m[9] * z + m[13]) / cw * 0.5) * h,
           r: Math.min(360, 0.26 * Math.min(w, h)) * k, a: s.a };
}
// Loupe. Entre deux montagnes, l'oeil à la distance choisie serait dans la roche : suivi.js le fait reculer (cam.back, voir
// backWant) jusqu'à voir la montagne entière, et la fenêtre ronde devient une loupe : elle montre Link à l'échelle du zoom
// choisi, dans une vue d'ensemble prise de plus loin. render() dessine alors deux fois (voir « Loupe » dans render).
// lensNow : la loupe de l'image en cours, ou null. x, y, r : centre et rayon du rond (pixels CSS) ; z : grossissement ;
// cx, cy, rx, ry : les mêmes en coordonnées d'écran normalisées (-1 à 1).
let lensNow = null;
// Où se dessine un point de la vue d'ensemble (pixels CSS) : [x, y, grossissement]. Dans le rond, c'est sa place grossie ;
// null s'il tombe sous le rond sans y être montré.
function lensXY(sx, sy) {
  const L = lensNow;
  if (!L) return [sx, sy, 1];
  const qx = L.x + (sx - L.x) * L.z, qy = L.y + (sy - L.y) * L.z;
  if (Math.hypot(qx - L.x, qy - L.y) < L.r) return [qx, qy, L.z];
  return Math.hypot(sx - L.x, sy - L.y) < L.r ? null : [sx, sy, 1];
}
// Bouche tout ce qui est hors du rond d (pixels de l'image) en y écrivant la profondeur la plus proche : ce qui est dessiné
// ensuite avec le test de profondeur ne sort plus du rond.
const lensProg = { p: null };
function lensMask(d) {
  if (!lensProg.p) lensProg.p = program('#version 300 es\nvoid main() { gl_Position = vec4(vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2)) * 2.0 - 1.0, -0.999999, 1.0); }',
                                        '#version 300 es\nprecision highp float;\nuniform vec3 uC;\nout vec4 frag;\nvoid main() { if (distance(gl_FragCoord.xy, uC.xy) < uC.z) discard; frag = vec4(0.0); }');
  const P = lensProg.p;
  gl.useProgram(P.p); gl.bindVertexArray(grid.vao);
  gl.uniform3f(P.u.uC, d[0], d[1], d[2]);
  gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.ALWAYS); gl.depthMask(true); gl.colorMask(false, false, false, false);
  gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE); gl.disable(gl.STENCIL_TEST);
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  gl.depthFunc(gl.LESS); gl.colorMask(true, true, true, true);
}
// Link est-il caché par le décor (relief, rochers, bâtiments, arbres) ? C'est la carte graphique qui répond : à chaque image
// un point est dessiné à sa place, sans couleur, et une requête d'occultation dit s'il en est resté quelque chose derrière
// ce qui est déjà dessiné. La réponse arrive une ou deux images plus tard ; seeProbe() rend la dernière connue.
const probe = { prog: null, q: null, pending: false, hidden: false };
function probeDraw(p) {
  if (!p) { probe.hidden = false; return; }
  if (probe.pending) return;
  if (!probe.prog) {
    probe.prog = program('#version 300 es\nuniform mat4 uVP; uniform vec3 uP;\nvoid main() { gl_Position = uVP * vec4(uP, 1.0); gl_PointSize = 3.0; }',
                         '#version 300 es\nprecision highp float;\nout vec4 frag;\nvoid main() { frag = vec4(0.0); }');
    probe.q = gl.createQuery();
  }
  const P = probe.prog;
  gl.useProgram(P.p); gl.bindVertexArray(null);
  gl.uniformMatrix4fv(P.u.uVP, false, V.vp); gl.uniform3f(P.u.uP, p[0], p[1], p[2]);
  gl.enable(gl.DEPTH_TEST); gl.depthMask(false); gl.colorMask(false, false, false, false); gl.disable(gl.BLEND);
  gl.beginQuery(gl.ANY_SAMPLES_PASSED, probe.q);
  gl.drawArrays(gl.POINTS, 0, 1);
  gl.endQuery(gl.ANY_SAMPLES_PASSED);
  gl.depthMask(true); gl.colorMask(true, true, true, true);
  probe.pending = true;
}
function seeProbe() {
  if (probe.pending && gl.getQueryParameter(probe.q, gl.QUERY_RESULT_AVAILABLE)) {
    probe.hidden = !gl.getQueryParameter(probe.q, gl.QUERY_RESULT); probe.pending = false;
  }
  return probe.hidden;
}      // suivi de Link (suivi.js) ; alt : altitude affichée que le point visé doit tenir, ou null ; view : vue miroir, { eye, f } = oeil et regard de la caméra du jeu, ou null
// Link touche-t-il quelque chose ? Le relief et son eau se lisent dans les tuiles (groundHeight, waterHeight) ; pour tout
// le reste (bâtiments, rochers, ponts, arbres, grottes, îles du ciel) c'est encore la carte graphique qui répond. Dix fois
// par seconde au plus, structures et grottes sont redessinées sans couleur dans une image de 16 pixels, vues d'un oeil
// placé à hauteur de tête et regardant droit vers le bas, sur 60° : le champ couvre ce qui est sous ses pieds jusqu'à
// TOUCH_DOWN m plus bas (3 m de rayon au fond) et ce qui l'entoure à 1 m (une paroi qu'il escalade) ; plus large, longer
// une falaise en paravoile comptait comme la toucher. Une requête d'occultation
// dit si un seul pixel a été dessiné. touchSeen() rend la dernière réponse ; suivi.js en fait « Link est en l'air ».
const TOUCH_UP = 1.7, TOUCH_DOWN = 3.5, TOUCH_FOV = 60 * Math.PI / 180;
const touch = { fb: null, q: null, pending: false, hit: true, at: 0 };
function touchProbe(p, draw) {
  const now = performance.now();
  if (touch.pending || now - touch.at < 90) return;
  touch.at = now;
  if (!touch.fb) {
    touch.fb = gl.createFramebuffer(); touch.q = gl.createQuery();
    const rb = gl.createRenderbuffer();
    gl.bindRenderbuffer(gl.RENDERBUFFER, rb); gl.renderbufferStorage(gl.RENDERBUFFER, gl.RGBA8, 16, 16);
    gl.bindFramebuffer(gl.FRAMEBUFFER, touch.fb); gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, rb);
  }
  const m = V.vp, st = typeof structures === 'object' ? structures : {};
  const sv = { vp: m.slice(), planes: V.planes, eye: V.eye, px: V.pxScale, win: winGL, blend: ui.blend, over: st.over, on: st.on, rocks: st.rocks, trees: st.trees, cut: slice.on };
  // oeil au-dessus de la tête, regard à la verticale : r = x, u = -z, f = -y
  const e = [p[0], p[1] + TOUCH_UP, p[2]], fy = 1 / Math.tan(TOUCH_FOV / 2), near = 0.2, far = TOUCH_UP + TOUCH_DOWN, nf = 1 / (near - far);
  const view = [1, 0, 0, 0, 0, 0, 1, 0, 0, -1, 0, 0, -e[0], e[2], -e[1], 1];
  const proj = [fy, 0, 0, 0, 0, fy, 0, 0, 0, 0, (far + near) * nf, -1, 0, 0, 2 * far * near * nf, 0];
  for (let c = 0; c < 4; c++) for (let r = 0; r < 4; r++) { let s = 0; for (let k = 0; k < 4; k++) s += proj[k * 4 + r] * view[c * 4 + k]; m[c * 4 + r] = s; }
  const row = i => [m[i], m[4 + i], m[8 + i], m[12 + i]], r0 = row(0), r1 = row(1), r2 = row(2), r3 = row(3);
  V.planes = [r0, r1, r2].flatMap(a => [r3.map((v, i) => v + a[i]), r3.map((v, i) => v - a[i])]);
  V.eye = e; V.pxScale = 1e7;      // tout en modèles complets, rien d'écarté pour sa petite taille
  // ni fenêtre du suivi, ni carte 2D à charger, ni seconde passe des rochers ; et tout ce que les cases à cocher masquent compte quand même
  // ni coupe horizontale : ce qu'elle retire de l'image porte Link quand même
  winGL = null; ui.blend = 0; st.over = 0; st.on = st.rocks = st.trees = true; slice.on = false;
  gl.bindFramebuffer(gl.FRAMEBUFFER, touch.fb); gl.viewport(0, 0, 16, 16);
  gl.disable(gl.SCISSOR_TEST); gl.disable(gl.STENCIL_TEST); gl.colorMask(false, false, false, false);
  gl.beginQuery(gl.ANY_SAMPLES_PASSED, touch.q);
  try { draw(); } finally {
    gl.endQuery(gl.ANY_SAMPLES_PASSED);
    gl.colorMask(true, true, true, true); gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.viewport(0, 0, canvas.width, canvas.height);
    m.set(sv.vp); V.planes = sv.planes; V.eye = sv.eye; V.pxScale = sv.px;
    winGL = sv.win; ui.blend = sv.blend; st.over = sv.over; st.on = sv.on; st.rocks = sv.rocks; st.trees = sv.trees; slice.on = sv.cut;
  }
  touch.pending = true;
  gl.flush();
}
function touchSeen() {
  if (touch.pending && gl.getQueryParameter(touch.q, gl.QUERY_RESULT_AVAILABLE)) {
    touch.hit = !!gl.getQueryParameter(touch.q, gl.QUERY_RESULT); touch.pending = false;
  }
  return touch.hit;
}
// Fenêtre du suivi sur une île du ciel : roche pleine. Le corps d'une île est un maillage plus de grands blocs de roche
// (STRUCT_BODY dans structures.js), tous creux : autour d'une grotte ils portent une cavité grossière, bien plus large que
// la grotte elle-même. Coupés par la fenêtre, ils montraient ce creux (parois et fond éclairés) tout autour du plan de la
// grotte. coverPass() redessine donc
// cette roche seule, vue d'en haut à la verticale, tranche comprise entre la coupe et COVER_UP m plus haut, dans une image
// de profondeur carrée centrée sur Link : là où il y a quelque chose, le point du dessous est « sous de la roche coupée »,
// et les shaders (covered() dans CLIP) y peignent le maillage et les blocs de la couleur unie de la coupe. La grotte, les
// objets qu'elle contient et le sol à ciel ouvert ne changent pas. Si Link lui-même est sous cette roche sans être dans
// une vraie grotte (creux d'une île sans maillage de grotte, surplomb), rien n'est peint : son sol deviendrait noir.
const COVER_UNIT = 7, COVER_N = 1024, COVER_UP = 300, COVER_SKIN = 0.3, COVER_IN = 24, COVER_TOP = 24, COVER_SKY = 120, COVER_SELF = 1.2;      // unité COVER_UNIT - 1 : l'image « dans une grotte »
const cover = { fb2: null, tex2: null, inProg: null, capProg: null, sky: false, fb: null, tex: null, q: null, prog: null, pending: false, self: false, ok: false, use: false, ext: [0, 0, 0, 1], at: 0, p: [0, 0, 0], h: 0, r: 0 };
function inRealCave(p) {
  if (typeof caves !== 'object' || !caves.list) return false;
  for (const c of caves.list) {
    if (c.sky || c.mesh || c.deep || c.state === 'skip') continue;
    if (p[0] > c.min[0] && p[2] > c.min[2] && p[1] > c.min[1] - 3 && p[0] < c.min[0] + c.size[0] && p[2] < c.min[2] + c.size[2] && p[1] < c.min[1] + c.size[1] + 3) return true;
  }
  return false;
}
function coverPass(p, h, R, draw) {
  const now = performance.now();
  if (cover.pending && gl.getQueryParameter(cover.q, gl.QUERY_RESULT_AVAILABLE)) { cover.self = !gl.getQueryParameter(cover.q, gl.QUERY_RESULT); cover.pending = false; }
  cover.use = cover.ok && (!cover.self || inRealCave(p));
  const moved = !cover.ok || Math.hypot(p[0] - cover.p[0], p[2] - cover.p[2]) > 1 || Math.abs(h - cover.h) > 0.15 || R > cover.r || R < cover.r * 0.4;
  if (cover.pending || (!moved && now - cover.at < 400)) return;
  cover.at = now;
  const unit = on => { gl.activeTexture(gl.TEXTURE0 + COVER_UNIT); gl.bindTexture(gl.TEXTURE_2D, on ? cover.tex : null); gl.activeTexture(gl.TEXTURE0); };
  if (!cover.fb) {
    cover.fb = gl.createFramebuffer(); cover.tex = gl.createTexture(); cover.q = gl.createQuery();
    cover.prog = program('#version 300 es\nuniform mat4 uVP; uniform vec3 uP;\nvoid main() { gl_Position = uVP * vec4(uP, 1.0); gl_PointSize = 3.0; }',
                         '#version 300 es\nprecision highp float;\nout vec4 frag;\nvoid main() { frag = vec4(0.0); }');
    gl.activeTexture(gl.TEXTURE0 + COVER_UNIT); gl.bindTexture(gl.TEXTURE_2D, cover.tex);
    gl.texStorage2D(gl.TEXTURE_2D, 1, gl.DEPTH_COMPONENT24, COVER_N, COVER_N);
    for (const q of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, q, gl.NEAREST);
    for (const q of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, q, gl.CLAMP_TO_EDGE);
    gl.bindFramebuffer(gl.FRAMEBUFFER, cover.fb);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.TEXTURE_2D, cover.tex, 0);
    gl.drawBuffers([gl.NONE]); gl.readBuffer(gl.NONE);
    cover.fb2 = gl.createFramebuffer(); cover.tex2 = gl.createTexture();
    gl.activeTexture(gl.TEXTURE0 + COVER_UNIT - 1); gl.bindTexture(gl.TEXTURE_2D, cover.tex2);
    gl.texStorage2D(gl.TEXTURE_2D, 1, gl.R8, COVER_N, COVER_N);
    for (const q of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, q, gl.LINEAR);
    for (const q of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, q, gl.CLAMP_TO_EDGE);
    const rb = gl.createRenderbuffer();
    gl.bindRenderbuffer(gl.RENDERBUFFER, rb); gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT24, COVER_N, COVER_N);
    gl.bindFramebuffer(gl.FRAMEBUFFER, cover.fb2);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, cover.tex2, 0);
    gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, rb);
    cover.inProg = program(CAVE_VS, '#version 300 es\nprecision highp float;\nout vec4 frag;\nvoid main() { frag = vec4(gl_FrontFacing ? 1.0 : 0.0, 0.0, 0.0, 1.0); }');
    gl.activeTexture(gl.TEXTURE0);
  }
  const m = V.vp, st = typeof structures === 'object' ? structures : {};
  const sv = { vp: m.slice(), planes: V.planes, eye: V.eye, px: V.pxScale, win: winGL, blend: ui.blend, over: st.over, on: st.on, rocks: st.rocks, trees: st.trees, cut: slice.on, pass: blur.pass };
  // oeil au-dessus de la tranche, regard à la verticale, sans perspective : r = x, u = -z, f = -y ; le fond de l'image est la coupe
  const rr = R * 1.25 + 2, e = [p[0], h + COVER_SKIN + COVER_UP, p[2]];
  const view = [1, 0, 0, 0, 0, 0, 1, 0, 0, -1, 0, 0, -e[0], e[2], -e[1], 1];
  const proj = [1 / rr, 0, 0, 0, 0, 1 / rr, 0, 0, 0, 0, -2 / COVER_UP, 0, 0, 0, -1, 1];
  for (let c = 0; c < 4; c++) for (let r = 0; r < 4; r++) { let s = 0; for (let k = 0; k < 4; k++) s += proj[k * 4 + r] * view[c * 4 + k]; m[c * 4 + r] = s; }
  const row = i => [m[i], m[4 + i], m[8 + i], m[12 + i]], r0 = row(0), r1 = row(1), r2 = row(2), r3 = row(3);
  V.planes = [r0, r1, r2].flatMap(a => [r3.map((v, i) => v + a[i]), r3.map((v, i) => v - a[i])]);
  V.eye = e; V.pxScale = 1e7;
  // la roche des îles seulement (ni arbres, ni constructions : sous un toit ou un feuillage le sol reste du sol), sans fenêtre ni coupe
  winGL = null; ui.blend = 0; st.over = 0; st.on = st.rocks = true; st.trees = false; st.bodyOnly = true; slice.on = false; blur.pass = 2;
  if (typeof caves === 'object') caves.seen = -1;      // les grottes en vue sont recomptées pour cet oeil, puis pour l'image
  unit(false);
  gl.bindFramebuffer(gl.FRAMEBUFFER, cover.fb); gl.viewport(0, 0, COVER_N, COVER_N);
  gl.disable(gl.SCISSOR_TEST); gl.disable(gl.STENCIL_TEST); gl.depthMask(true); gl.clear(gl.DEPTH_BUFFER_BIT);
  try {
    draw();
    // Link lui-même est-il dessous ? Un point au fond de l'image, à sa verticale : il ne passe que si rien n'est au-dessus
    const P = cover.prog;
    gl.useProgram(P.p); gl.bindVertexArray(null);
    gl.uniformMatrix4fv(P.u.uVP, false, m); gl.uniform3f(P.u.uP, p[0], h + COVER_SKIN + 0.05, p[2]);
    gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.depthMask(false);
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, cover.q);
    gl.drawArrays(gl.POINTS, 0, 1);
    gl.endQuery(gl.ANY_SAMPLES_PASSED);
    cover.pending = true;
    // Seconde image, pour la face de coupe (winRock) : y a-t-il une vraie grotte à cet endroit ? Les sols des grottes seuls
    // (parois vues de l'intérieur, donc d'en haut ; les plafonds, vus de dos, sont retirés), de COVER_TOP m au-dessus de la
    // coupe (les sols que CAVE_FS garde, WIN_FLOOR) à COVER_IN m dessous : 1 = grotte, 0 = roche. Ne compter que les
    // points de la coupe situés dans le vide de la grotte cachait un couloir qui descend devant Link, dont le plafond
    // passe sous la coupe : il ne s'ouvrait qu'à mesure que Link avançait.
    const list = typeof caves === 'object' && caves.list ? caves.list.filter(c => !c.sky && !c.mesh && !c.deep && c.state === 'ready' && c.vao && c.min[1] < h + COVER_TOP && c.min[1] + c.size[1] > h - COVER_IN
      && c.min[0] < e[0] + rr && c.min[0] + c.size[0] > e[0] - rr && c.min[2] < e[2] + rr && c.min[2] + c.size[2] > e[2] - rr) : [];
    const m2 = new Float32Array(16);
    view[14] = -(h + COVER_TOP); proj[10] = -2 / (COVER_IN + COVER_TOP);
    for (let c = 0; c < 4; c++) for (let r = 0; r < 4; r++) { let s = 0; for (let k = 0; k < 4; k++) s += proj[k * 4 + r] * view[c * 4 + k]; m2[c * 4 + r] = s; }
    gl.activeTexture(gl.TEXTURE0 + COVER_UNIT - 1); gl.bindTexture(gl.TEXTURE_2D, null); gl.activeTexture(gl.TEXTURE0);
    gl.bindFramebuffer(gl.FRAMEBUFFER, cover.fb2);
    gl.depthMask(true); gl.colorMask(true, true, true, true); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    if (list.length) {
      const Q = cover.inProg;
      gl.useProgram(Q.p); gl.uniformMatrix4fv(Q.u.uVP, false, m2);
      gl.enable(gl.CULL_FACE); gl.cullFace(gl.BACK); gl.disable(gl.DEPTH_TEST); gl.disable(gl.BLEND); gl.frontFace(CAVE_FRONT);
      for (const c of list) { gl.uniform3fv(Q.u.uMin, c.min); gl.uniform3fv(Q.u.uSize, c.size); gl.bindVertexArray(c.vao); gl.drawElements(gl.TRIANGLES, c.ni, c.type, 0); }
      gl.bindVertexArray(null); gl.enable(gl.DEPTH_TEST);
    }
    cover.ok = true; cover.p = [p[0], p[1], p[2]]; cover.h = h; cover.r = rr / 1.25;
    cover.ext = [e[0] - rr, e[2] + rr, 0.5 / rr, 1];
  } finally {
    gl.depthMask(true); gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.viewport(0, 0, canvas.width, canvas.height);
    unit(true);
    gl.activeTexture(gl.TEXTURE0 + COVER_UNIT - 1); gl.bindTexture(gl.TEXTURE_2D, cover.tex2); gl.activeTexture(gl.TEXTURE0);
    m.set(sv.vp); V.planes = sv.planes; V.eye = sv.eye; V.pxScale = sv.px;
    winGL = sv.win; ui.blend = sv.blend; st.over = sv.over; st.on = sv.on; st.rocks = sv.rocks; st.trees = sv.trees; st.bodyOnly = false; slice.on = sv.cut; blur.pass = sv.pass;
    if (typeof caves === 'object') caves.seen = -1;
  }
}
// Face de coupe des îles dans la fenêtre du suivi. Repeindre les morceaux un par un (covered() dans les shaders) laissait
// des trous (ciel ou sol flouté vus à travers l'île) et des objets éclairés au fond du creux.
// winRock() pose donc un vrai plan plein à la hauteur de la coupe,
// de la couleur unie de la roche coupée, partout où de la roche d'île a été coupée au-dessus (covered()) sauf là où la
// coupe traverse une vraie grotte (seconde image de coverPass) : on y voit la grotte en plan, comme sur la Surface.
// Seulement quand Link est bien dans le ciel (cover.sky) : sous une île basse, le sol de la Surface ne doit pas noircir.
function winRock() {
  if (!winGL || !cover.use || !cover.sky || blur.pass === 1 || !follow.win) return;
  if (!cover.capProg) cover.capProg = program(
    '#version 300 es\nuniform mat4 uVP; uniform vec4 uQuad;\nout vec3 vWorld;\nvoid main() { vec2 c = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1)) * 2.0 - 1.0; vWorld = vec3(uQuad.x + c.x * uQuad.w, uQuad.y, uQuad.z + c.y * uQuad.w); gl_Position = uVP * vec4(vWorld, 1.0); }',
    '#version 300 es\nprecision highp float;\n' + CLIP + 'uniform sampler2D uIn; uniform vec3 uLink;\nin vec3 vWorld; out vec4 frag;\nvoid main() {\n' +
    '  if (!inWin() || vWorld.y > uSliceY || !covered(vWorld) || distance(vWorld.xz, uLink.xz) < uLink.y) discard;\n' +
    '  if (texture(uIn, vec2(vWorld.x - uCoverExt.x, uCoverExt.y - vWorld.z) * uCoverExt.z).r > 0.5) discard;\n' +
    '  frag = vec4(WIN_ROCK, 1.0);\n}');
  const P = cover.capProg, q = follow.win.p;
  gl.useProgram(P.p); gl.bindVertexArray(null);
  gl.uniformMatrix4fv(P.u.uVP, false, V.vp); setClip(P);
  gl.uniform1i(P.u.uIn, COVER_UNIT - 1); gl.uniform3f(P.u.uLink, q[0], COVER_SELF, q[2]);
  gl.uniform4f(P.u.uQuad, cover.p[0], winGL[3], cover.p[2], cover.r * 1.25 + 2);
  gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.depthMask(true); gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE);
  gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
  gl.enable(gl.CULL_FACE);
}
const orbit = { on: false, ease: false }, ORBIT_SPEED = 2 * Math.PI / 55, ORBIT_PITCH = Math.PI / 4;
// vue sous le sol (grottes.js) : le sol est percé autour de l'axe de visée, la caméra peut descendre sous le relief
// et le point visé garde sa hauteur au lieu de suivre le sol (touches R et F pour le monter ou le descendre).
const under = { on: false, cave: false, ref: 0, off: 0, hint: null, nudged: false, lost: 0, deep: false, snap: false, still: 0 };   // voir followGround ; deep : le point visé est descendu dans les Profondeurs (vue « Tout »)
// coupe horizontale : tout ce qui dépasse l'altitude slice.h est rasé (curseur vertical, ou Espace / C hors de la vue sous le sol), voir CLIP et render()
const slice = { on: false, h: 150 }, SLICE_MIN = LAYER.stack ? -1300 : -1000, SLICE_MAX = LAYER.top || 800;
// Vue « Tout » : regarde-t-on les Profondeurs ? Oui quand la coupe horizontale passe sous leur plafond (deepOnly : toute la
// Surface est alors rasée), ou quand le point visé de la vue sous le sol y est descendu. La caméra, le pointeur et les
// repères suivent alors le relief des Profondeurs (onGround).
// Vue « Tout » : au-dessus de cette altitude, la coupe n'entame que les îles du ciel (le relief de la Surface culmine à 800 m).
// Tant qu'elle y reste, le point visé garde sa hauteur parmi les îles et le sol reste flouté ; en dessous, on regarde la Surface.
// Vue « Tout » : ciel et Surface ne se séparent pas par une altitude (des îles flottent à 600 m, le volcan monte plus
// haut). La coupe agit donc par couche : au-dessus de SKY_CUT elle tranche les îles ; à SKY_CUT et en dessous, tout le
// ciel est masqué d'un bloc (skyHidden) et elle tranche la Surface. SKY_CUT est au-dessus de tout ce que porte la Surface
// (son export s'arrête à 1 050 m, SKY_Y dans structures.cs) : au niveau « Surface », rien n'y est entamé.
const SKY_CUT = 1050;
const skyHidden = () => slice.on && !!LAYER.stack && slice.h <= SKY_CUT;
const deepReady = () => !!DEEP && !!DEEP.root && DEEP.root.state === 'ready';
const deepOnly = () => deepReady() && slice.on && slice.h < DEEP.top;
const deepFocus = () => deepReady() && (slice.on && slice.h < DEEP.top || under.on && under.deep);
const UNDER_DEEP_NEAR = 100;      // vue sous le sol : les Profondeurs se montrent quand le point visé est à moins de tant de mètres de leur plafond
function onGround(fn) { return TER === MAIN && deepFocus() ? inDeep(fn) : fn(); }
const surf = g => slice.on ? Math.min(g, slice.h) : g;      // altitude de ce qu'on voit : le relief, ou la face de coupe
const NO_CROP = [-1e9, -1e9, 1e9, 1e9];
// pitClip : abîmes en vue (remplis par chasmSeen, grottes.js). Pendant le dessin des Profondeurs vues à travers le sol,
// n > 0 les limite au fond de ces abîmes : sans cela elles apparaissaient aussi dans la bouche des grottes ordinaires.
const PIT_MAX = 8;             // abîmes en vue au-delà desquels on ne limite plus les Profondeurs (taille de uPit dans CLIP)
const pitClip = { n: 0, seen: 0, boxes: new Float32Array(PIT_MAX * 4) };
const NO_WIN = [0, 0, 0, 0];

// ───────── ombres portées ─────────
// Une image de profondeur de SHADOW_N pixels de côté, vue depuis le soleil sans perspective, centrée sur le point visé.
// Son côté suit le zoom (2,2 fois la distance de l'oeil, par demi-octaves) : fine de près, large de loin. Elle n'est
// refaite que lorsque quelque chose change (heure, point visé sorti du centre, zoom, tuile ou jeu d'objets chargé, coupe,
// cases), et au plus toutes les SHADOW_EVERY ms : une image immobile ne coûte que sa lecture dans les shaders.
// Y sont dessinés le relief et les structures (arbres compris) ; les reçoivent le relief et les structures.
// Pas d'ombres dans les Profondeurs (pas de soleil), ni dans la vue sous le sol (éclairage de lampe).
const SHADOW_UNIT = 11, SHADOW_N = 4096, SHADOW_STRENGTH = 0.8, SHADOW_EVERY = 160;
const shadow = { on: false, live: false, mute: false, fb: null, tex: null, blank: null, prog: null, m: new Float32Array(16), state: '', at: 0, c: null, r: 0, eye: [0, 0, 0], nOff: 0, bias: 0, ms: 0, n: 0 };
function shadowTex(n) {
  const t = gl.createTexture();
  gl.activeTexture(gl.TEXTURE0 + SHADOW_UNIT); gl.bindTexture(gl.TEXTURE_2D, t);
  gl.texStorage2D(gl.TEXTURE_2D, 1, gl.DEPTH_COMPONENT24, n, n);
  for (const q of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, q, gl.LINEAR);
  for (const q of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, q, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_COMPARE_FUNC, gl.LEQUAL);
  gl.activeTexture(gl.TEXTURE0);
  return t;
}
const shadowBind = t => { gl.activeTexture(gl.TEXTURE0 + SHADOW_UNIT); gl.bindTexture(gl.TEXTURE_2D, t); gl.activeTexture(gl.TEXTURE0); };
// S : soleil ; casters() dessine ce qui porte ombre, avec V réglé sur la vue du soleil (l'oeil et l'échelle de l'écran
// restent ceux de la vraie vue : mêmes niveaux de détail que dans l'image).
function shadowUpdate(S, casters) {
  if (!shadow.blank) shadow.blank = shadowTex(1);
  const now = performance.now(), L = S.dir, f = [-L[0], -L[1], -L[2]];
  const R = Math.min(7000, Math.max(140, Math.pow(2, Math.round(Math.log2(cam.dist * 2.2) * 2) / 2))), D = R * 1.5 + 3200;
  const rl = Math.hypot(f[2], f[0]), r = [-f[2] / rl, 0, f[0] / rl], u = [r[1] * f[2] - r[2] * f[1], r[2] * f[0] - r[0] * f[2], r[0] * f[1] - r[1] * f[0]];
  const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], tgt = [cam.x, cam.y, cam.z];
  const sun = L.map(v => v.toFixed(3)).join(' ');
  let far = !shadow.c || shadow.r !== R || shadow.sun !== sun;
  if (!far) { const o = [tgt[0] - shadow.c[0], tgt[1] - shadow.c[1], tgt[2] - shadow.c[2]]; far = Math.hypot(dot(o, r), dot(o, u)) > 0.3 * R || Math.abs(dot(o, f)) > R; }
  const st = typeof structures === 'object' ? structures : {};
  const sets = typeof STRUCT_SETS !== 'undefined' ? STRUCT_SETS.reduce((n, s) => n + (s.state === 'ready' ? 1 : 0) + (s.hd && s.hd.state === 'ready' ? 16 : 0), 0) : 0;
  const state = [tileEpoch, sets, slice.on ? slice.h : 'x', ui.exag, st.on, st.rocks, st.trees, st.hd, blur.lod > 1].join(' ');
  const moved = Math.hypot(V.eye[0] - shadow.eye[0], V.eye[1] - shadow.eye[1], V.eye[2] - shadow.eye[2]) > 0.35 * R;
  if (shadow.live && !far && !moved && state === shadow.state) return;
  if (shadow.live && now - shadow.at < SHADOW_EVERY) { dirty = true; return; }      // trop tôt : l'image d'avant sert encore
  if (!shadow.fb) {
    shadow.tex = shadowTex(SHADOW_N); shadow.fb = gl.createFramebuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER, shadow.fb);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.TEXTURE_2D, shadow.tex, 0);
    gl.drawBuffers([gl.NONE]); gl.readBuffer(gl.NONE);
    shadow.prog = program(TERRAIN_VS, '#version 300 es\nprecision highp float;\nout vec4 frag;\nvoid main() { frag = vec4(1.0); }');
  }
  // centre calé sur la grille des pixels de l'image : les bords d'ombre ne tremblent pas quand elle se recentre
  const tx = 2 * R / SHADOW_N, cr = Math.round(dot(tgt, r) / tx) * tx - dot(tgt, r), cu = Math.round(dot(tgt, u) / tx) * tx - dot(tgt, u);
  const c = far || !shadow.c ? [tgt[0] + r[0] * cr + u[0] * cu, tgt[1] + r[1] * cr + u[1] * cu, tgt[2] + r[2] * cr + u[2] * cu] : shadow.c;
  const rows = [[r[0] / R, r[1] / R, r[2] / R, -dot(r, c) / R], [u[0] / R, u[1] / R, u[2] / R, -dot(u, c) / R], [f[0] / D, f[1] / D, f[2] / D, -dot(f, c) / D], [0, 0, 0, 1]];
  const m = V.vp, sv = { vp: m.slice(), planes: V.planes, win: winGL, over: st.over, pass: blur.pass };
  for (let i = 0; i < 4; i++) for (let j = 0; j < 4; j++) { m[j * 4 + i] = rows[i][j]; shadow.m[j * 4 + i] = i < 3 ? 0.5 * rows[i][j] + (j === 3 ? 0.5 : 0) : rows[i][j]; }
  V.planes = [rows[0], rows[1], rows[2]].flatMap(a => [rows[3].map((v, i) => v + a[i]), rows[3].map((v, i) => v - a[i])]);
  winGL = null; st.over = 0; blur.pass = 0; shadow.mute = true;
  shadowBind(shadow.blank);      // l'image d'ombres ne peut pas être lue pendant qu'on y dessine
  gl.bindFramebuffer(gl.FRAMEBUFFER, shadow.fb); gl.viewport(0, 0, SHADOW_N, SHADOW_N);
  gl.disable(gl.SCISSOR_TEST); gl.disable(gl.STENCIL_TEST); gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LESS); gl.depthMask(true); gl.clear(gl.DEPTH_BUFFER_BIT);
  gl.enable(gl.POLYGON_OFFSET_FILL); gl.polygonOffset(1.5, 3);
  try { casters(); }
  finally {
    gl.disable(gl.POLYGON_OFFSET_FILL); gl.polygonOffset(0, 0);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.viewport(0, 0, canvas.width, canvas.height);
    m.set(sv.vp); V.planes = sv.planes; winGL = sv.win; st.over = sv.over; blur.pass = sv.pass; shadow.mute = false;
    if (typeof structures === 'object') structures.frame = -1;      // le compte des objets dessinés repart pour l'image
    shadowBind(shadow.tex);
  }
  shadow.c = c; shadow.r = R; shadow.sun = sun; shadow.state = state; shadow.eye = [V.eye[0], V.eye[1], V.eye[2]];
  shadow.nOff = 1.4 * tx; shadow.bias = 1.2 * tx / (2 * D);
  shadow.live = true; shadow.at = now; shadow.n++; shadow.ms = performance.now() - now;
}

function setClip(Q) {
  if (Q.u.uShadow) {
    if (!shadow.blank) shadow.blank = shadowTex(1);
    const on = shadow.on && shadow.live && !shadow.mute;
    gl.uniform1i(Q.u.uShadow, SHADOW_UNIT); gl.uniform4f(Q.u.uShadowP, on ? SHADOW_STRENGTH : 0, 1 / SHADOW_N, shadow.nOff, shadow.bias);
    if (on) gl.uniformMatrix4fv(Q.u.uShadowM, false, shadow.m);
  }
  gl.uniform1f(Q.u.uSliceY, slice.on ? slice.h : 1e9); gl.uniform4fv(Q.u.uCrop, ui.crop ? MAP_EXT : NO_CROP);
  gl.uniform4fv(Q.u.uWin, winGL || NO_WIN);
  if (Q.u.uCover) { gl.uniform1i(Q.u.uCover, COVER_UNIT); gl.uniform4fv(Q.u.uCoverExt, winGL && cover.use ? cover.ext : NO_WIN); }
  const pl = Q.u['uPit[0]'];
  if (pl) { gl.uniform1i(Q.u.uPitN, pitClip.n); if (pitClip.n) gl.uniform4fv(pl, pitClip.boxes); }
}
const UNDER_MIN = LAYER.stack ? -1300 : -1200, VIEW_MAX = Math.max(2500, (LAYER.top || 0) + 500);      // bornes d'altitude du point visé (Espace / C)
const UNDER_EYE = 1.5;         // hauteur du point visé au-dessus du sol d'une grotte

let progTerrain, progWater, progSky, grid, gridFine, gridLow, gridMin, aniso = null;
const gridFor = segs => segs > GRID ? gridFine : segs > GRID_LOW ? grid : segs > GRID_MIN ? gridLow : gridMin;
let pitCull = 0;               // parcours des Profondeurs vues par les abîmes : nombre de boîtes de pitClip hors desquelles on ne descend pas

// ───────── flou sous le ciel ─────────
// Quand on regarde les îles du ciel de près, le sol est loin derrière le point visé : il est alors dessiné à demi-résolution
// dans une image à part, floutée puis posée sous les îles avec sa profondeur. C'est aussi moins de travail : quatre fois
// moins de pixels pour le relief, des tuiles plus grossières et moins d'objets au sol (blur.lod).
//   pass : 0 = tout est dessiné d'un coup ; 1 = passe du sol (floutée) ; 2 = passe du ciel (nette), voir render()
//   lod : facteur sur les seuils de détail de tout ce qui est au sol (1 = normal)
const BLUR_STEP = 1.0;         // écart maximal entre deux prises du flou, en pixels de l'image réduite (13 prises par passe)
const BLUR_GAP = 200;          // hauteur du point visé au-dessus du sol à partir de laquelle le flou peut naître (m)
const BLUR_GREY = 0.30;        // part de couleur que le sol perd sous le flou entier
const BLUR_VEIL = 0.42;        // part du voile bleu posé sur le sol sous le flou entier (dans le jeu, le sol vu des îles est tout bleu)
const BLUR_BLUE = [0.33, 0.64, 0.94];      // couleur du voile en plein jour
const BLUR_FADE = 0.6;         // durée du fondu quand le flou apparaît ou disparaît d'un coup (s)
const blur = { on: true, pass: 0, lod: 1, k: 0, t: 0, fading: false, w: 0, h: 0, fb: null, fb2: null, color: null, color2: null, depth: null, prog: null };
const BLUR_FS = `#version 300 es
precision highp float;
uniform sampler2D uT, uD;
uniform vec2 uStep;
uniform float uDepth;
uniform vec4 uVeil;            // voile d'air entre les îles et le sol : couleur, force (0 à 1)
in vec2 vN;
out vec4 frag;
void main() {
  vec2 uv = vN * 0.5 + 0.5;
  vec3 c = vec3(0.0); float sum = 0.0;
  for (int i = -6; i <= 6; i++) { float w = exp(-float(i * i) / 14.0); c += texture(uT, uv + uStep * float(i)).rgb * w; sum += w; }
  c /= sum;
  if (uDepth > 0.5) {      // dernière passe : le sol perd un peu de couleur et prend le bleu de l'air, il se détache des îles
    c = mix(c, vec3(dot(c, vec3(0.30, 0.59, 0.11))), BLUR_GREY * uVeil.a);
    c = mix(c, uVeil.rgb, BLUR_VEIL * uVeil.a);
  }
  frag = vec4(c, 1.0);
  gl_FragDepth = uDepth > 0.5 ? texture(uD, uv).r : 0.5;
}`.replace('BLUR_GREY', BLUR_GREY.toFixed(3)).replace('BLUR_VEIL', BLUR_VEIL.toFixed(3));
// Force du flou, de 0 à 1 : nulle tant que le point visé est près du sol ou qu'on regarde de loin (le sol est alors presque
// à la même distance que les îles), entière quand on est collé à une île.
function skyBlur() {
  if (!blur.on || !(LAYER.isles || LAYER.stack) || (slice.on && slice.h <= SKY_CUT) || under.on) return 0;
  // Hauteur du point visé au-dessus du sol. Vue « Tout » : c'est cam.up tel quel, pas une mesure. Le point visé suit un sol
  // lissé d'autant plus large qu'on regarde de loin : mesuré contre le sol exact, l'écart changeait avec le zoom au-dessus
  // d'un relief accidenté, et le flou apparaissait ou disparaissait en zoomant.
  const gap = LAYER.stack ? cam.up : cam.y - groundHeight(cam.x, cam.z) * ui.exag;
  if (!(gap > BLUR_GAP)) return 0;
  const s = v => { v = Math.max(0, Math.min(1, v)); return v * v * (3 - 2 * v); };
  // présent dès que le point visé est parmi les îles, quel que soit le zoom ; seulement plus marqué de près
  return s((gap - BLUR_GAP) / 150) * (0.6 + 0.4 * s((gap / (gap + cam.dist) - 0.12) / 0.5));
}
// Met en place l'image réduite où se dessine le sol.
function blurTarget(w, h) {
  const B = blur, bw = Math.max(1, w >> 1), bh = Math.max(1, h >> 1);
  gl.activeTexture(gl.TEXTURE0);
  if (!B.fb) {
    B.prog = program(SKY_VS, BLUR_FS);
    const tex = filter => {
      const t = gl.createTexture();
      gl.bindTexture(gl.TEXTURE_2D, t);
      for (const p of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, p, filter);
      for (const p of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, p, gl.CLAMP_TO_EDGE);
      return t;
    };
    B.color = tex(gl.LINEAR); B.color2 = tex(gl.LINEAR); B.depth = tex(gl.NEAREST);
    B.fb = gl.createFramebuffer(); B.fb2 = gl.createFramebuffer();
  }
  if (B.w !== bw || B.h !== bh) {
    B.w = bw; B.h = bh;
    for (const t of [B.color, B.color2]) { gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, bw, bh, 0, gl.RGBA, gl.UNSIGNED_BYTE, null); }
    gl.bindTexture(gl.TEXTURE_2D, B.depth); gl.texImage2D(gl.TEXTURE_2D, 0, gl.DEPTH_COMPONENT24, bw, bh, 0, gl.DEPTH_COMPONENT, gl.UNSIGNED_INT, null);
    gl.bindFramebuffer(gl.FRAMEBUFFER, B.fb);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, B.color, 0);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.TEXTURE_2D, B.depth, 0);
    gl.bindFramebuffer(gl.FRAMEBUFFER, B.fb2);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, B.color2, 0);
  }
  gl.bindTexture(gl.TEXTURE_2D, null);
  gl.bindFramebuffer(gl.FRAMEBUFFER, B.fb);
  gl.viewport(0, 0, bw, bh);
}
// Floute l'image du sol (deux passes : horizontale, puis verticale vers l'écran) et recopie sa profondeur, pour que les îles
// dessinées ensuite passent bien devant ou derrière le relief.
function blurCompose(k, w, h, haze) {
  const B = blur, P = B.prog, step = Math.max(0.35, k * BLUR_STEP);
  gl.useProgram(P.p);
  gl.bindVertexArray(grid.vao);
  gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE); gl.disable(gl.DEPTH_TEST);
  gl.uniform1i(P.u.uT, 0); gl.uniform1i(P.u.uD, 1);
  gl.bindFramebuffer(gl.FRAMEBUFFER, B.fb2);
  gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, null);
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, B.color);
  gl.uniform2f(P.u.uStep, step / B.w, 0); gl.uniform1f(P.u.uDepth, 0);
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  gl.viewport(0, 0, w, h);
  gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.ALWAYS); gl.depthMask(true);
  gl.bindTexture(gl.TEXTURE_2D, B.color2);
  gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, B.depth);
  gl.uniform2f(P.u.uStep, 0, step / B.h); gl.uniform1f(P.u.uDepth, 1);
  const day = Math.max(0.12, Math.min(1, (haze[0] * 0.30 + haze[1] * 0.59 + haze[2] * 0.11) / 0.80));      // le voile s'assombrit avec le ciel
  gl.uniform4f(P.u.uVeil, BLUR_BLUE[0] * day, BLUR_BLUE[1] * day, BLUR_BLUE[2] * day, k);
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  gl.depthFunc(gl.LESS);
  // ces textures ne doivent pas rester en place : elles seront la cible du dessin à l'image suivante
  gl.bindTexture(gl.TEXTURE_2D, MAIN.root.cTex);
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, MAIN.root.hTex);
}
const scratch = document.createElement('canvas');
scratch.width = scratch.height = 260;
const sctx = scratch.getContext('2d', { willReadFrequently: true });

// ───────────────────────── tuiles ─────────────────────────

async function bitmap(url) {
  const r = await fetch(url);
  if (!r.ok) throw new Error(url + ' : ' + r.status);
  return createImageBitmap(await r.blob(), { colorSpaceConversion: 'none', premultiplyAlpha: 'none' });
}

function pixels(bmp) {
  sctx.globalCompositeOperation = 'copy';
  sctx.drawImage(bmp, 0, 0);
  return sctx.getImageData(0, 0, bmp.width, bmp.height).data;
}

function texture(source, w, h, mip) {
  const t = gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D, t);
  if (w) gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, w, h, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(source.buffer, source.byteOffset, source.byteLength));
  else gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, source);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  if (mip) {
    gl.generateMipmap(gl.TEXTURE_2D);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    if (aniso) gl.texParameterf(gl.TEXTURE_2D, aniso.TEXTURE_MAX_ANISOTROPY_EXT, 8);
  } else gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
  return t;
}

// Sol texturé : le tableau des textures de sol (95 Mo, chargé à la première demande) et les matériaux d'une tuile.
function groundLoad() {
  if (ground.state) return;
  ground.state = 1;
  fetch('data/textures/sol-512.bin').then(r => { if (!r.ok) throw new Error('sol-512.bin : ' + r.status); return r.arrayBuffer(); }).then(buf => {
    const n = 512, layers = Math.floor(buf.byteLength / (n * n * 3)), t = gl.createTexture();
    gl.activeTexture(gl.TEXTURE17); gl.bindTexture(gl.TEXTURE_2D_ARRAY, t);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    gl.texStorage3D(gl.TEXTURE_2D_ARRAY, 10, gl.RGB8, n, n, layers);
    gl.texSubImage3D(gl.TEXTURE_2D_ARRAY, 0, 0, 0, 0, n, n, layers, gl.RGB, gl.UNSIGNED_BYTE, new Uint8Array(buf, 0, n * n * 3 * layers));
    gl.generateMipmap(gl.TEXTURE_2D_ARRAY);
    gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_S, gl.REPEAT); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_T, gl.REPEAT);
    gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.LINEAR); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    if (aniso) gl.texParameterf(gl.TEXTURE_2D_ARRAY, aniso.TEXTURE_MAX_ANISOTROPY_EXT, 8);
    gl.activeTexture(gl.TEXTURE0);
    ground.tex = t; ground.state = 2; dirty = true;
  }).catch(e => { console.error(e); ground.state = 3; });
}
function matTile(t) {
  const c = TER;
  t.mTex = null;                                          // demandée ; reste null si la tuile n'a pas de matériaux
  bitmap(c.data + 'm/' + t.info.L + '/' + t.info.x + '_' + t.info.z + '.png').then(b => {
    if (c.tiles.get(t.k) === t) { t.mTex = texture(b, 0, 0, false); dirty = true; }
    b.close();
  }).catch(() => { /* pas de matériaux pour cette tuile */ });
}

function requestTile(info) {
  const k = key(info.L, info.x, info.z), c = TER;      // c : le relief qui demande ; la réponse arrive plus tard, quand un autre est peut-être en place
  let t = tiles.get(k);
  if (t) return t;
  const size = W / (1 << info.L);
  t = { info, k, state: 'loading', size, x0: -W / 2 + info.x * size, z0: -W / 2 + info.z * size, used: frameNo, hTex: null, cTex: null, wTex: null, H: null };
  tiles.set(k, t);
  activeLoads++;
  const name = info.L + '/' + info.x + '_' + info.z + '.png';
  Promise.all([bitmap(c.data + 'h/' + name), bitmap(c.data + 'c/' + name), info.water === 1 ? bitmap(c.data + 'w/' + name) : null])
    .then(([h, col, w]) => {
      if (c.tiles.get(k) !== t) return;                     // évincée entre-temps
      const px = pixels(h);
      t.H = new Uint16Array(260 * 260);
      for (let i = 0; i < t.H.length; i++) t.H[i] = (px[i * 4] << 8) | px[i * 4 + 1];
      if (c.wall) pruneWalls(px, t.H, c.wall);
      t.hTex = texture(px, 260, 260, false);
      t.cTex = texture(col, 0, 0, true);
      if (w) { const wp = pixels(w); t.wTex = texture(wp, 68, 68, false); t.WH = waterLevels(wp); }
      h.close(); col.close(); if (w) w.close();
      t.state = 'ready'; c.rev++; tileEpoch++;
      c.log.push([c.rev, t.x0, t.z0, t.x0 + t.size, t.z0 + t.size]); if (c.log.length > 256) c.log.shift();
      if (TER === c) terrainRev = c.rev;
    })
    .catch(err => { console.error(err); t.state = 'error'; })
    .finally(() => { activeLoads--; dirty = true; });
  return t;
}

// Profondeurs : les murs sont des points d'altitude remontés d'un bloc par export.cs. Un point de mur isolé (ou un mur
// épais d'un seul point) donne une aiguille de 300 m de haut : on les rabat à l'altitude du sol voisin. Un mur est gardé
// s'il touche un point dont les 8 voisins sont aussi du mur (ouverture morphologique 3 x 3).
function pruneWalls(px, H, wall) {
  const N = 260, core = pruneWalls.core || (pruneWalls.core = new Uint8Array(N * N));
  const is = (x, z) => x < 0 || z < 0 || x >= N || z >= N || H[z * N + x] === wall;      // hors de la tuile : on ne sait pas, compté comme mur
  for (let z = 0, i = 0; z < N; z++) for (let x = 0; x < N; x++, i++) {
    let all = H[i] === wall ? 1 : 0;
    for (let k = 0; all && k < 9; k++) if (!is(x + k % 3 - 1, z + (k / 3 | 0) - 1)) all = 0;
    core[i] = all;
  }
  const fix = [];
  for (let z = 0, i = 0; z < N; z++) for (let x = 0; x < N; x++, i++) {
    if (H[i] !== wall) continue;
    let keep = false, sum = 0, n = 0;
    for (let k = 0; k < 9; k++) {
      const xx = x + k % 3 - 1, zz = z + (k / 3 | 0) - 1;
      if (xx < 0 || zz < 0 || xx >= N || zz >= N) continue;
      const j = zz * N + xx;
      if (core[j]) { keep = true; break; }
      if (H[j] !== wall) { sum += H[j]; n++; }
    }
    if (!keep && n) fix.push(i, Math.round(sum / n));
  }
  for (let k = 0; k < fix.length; k += 2) { const i = fix[k], v = fix[k + 1]; H[i] = v; px[i * 4] = v >> 8; px[i * 4 + 1] = v & 255; }
}

function evict() {
  if (tiles.size <= MAX_TILES) return;
  const old = [...tiles.values()].filter(t => t !== root && t.state !== 'loading' && t.used < frameNo - 30).sort((a, b) => a.used - b.used);
  for (const t of old) {
    if (tiles.size <= MAX_TILES * 0.9) break;
    for (const tex of [t.hTex, t.cTex, t.wTex, t.mTex]) if (tex) gl.deleteTexture(tex);
    tiles.delete(t.k); tileEpoch++;
  }
}

// ───────────────────────── carte 2D du jeu ─────────────────────────
// Tuiles JPEG rangées sur le même quadtree que le relief (tools/images.exe), chargées quand le curseur « Sol » les demande.
// Carte 2D du ciel, nette, autour du point visé. Un objet d'île ne lit qu'une image de carte : une tuile qui le contient
// en entier pour un maillage d'île (skyMapTile), l'atlas du monde (5 m par point) pour les objets groupés — donc les
// grands blocs de roche qui font le dessus des îles. Le dessin de la carte y était flou et sans courbes, alors que le
// sol de la Surface lit des tuiles de 0,3 m par point : sur les îles, la carte 2D
// manquait de finesse. skyClipUpdate() compose donc une image carrée de SKYCLIP_N px centrée sur le point visé, au niveau de
// carte que le zoom demande, à partir des tuiles du ciel ; les shaders (mapG) la lisent à la place de l'image grossière
// partout où elle porte. Elle n'est refaite que si le point visé a bougé d'un huitième de son côté ou si le niveau a
// changé, et seulement quand toutes ses tuiles sont arrivées : l'ancienne sert en attendant.
const SKYCLIP_N = 2048, SKYCLIP_UNIT = 8, SKYCLIP_KEEP = 150, SKYCLIP_MIN_L = 4;      // sous SKYCLIP_MIN_L, l'atlas du monde suffit
const skyClip = { tex: null, cv: null, ctx: null, L: -1, x0: 0, z0: 0, ext: [0, 0, 0, 0], bmps: new Map(), tick: 0 };
function skyClipUpdate() {
  const c = skyClip;
  if (!SKY_MAP || !(ui.blend > 0) || skyHidden()) { c.ext[3] = 0; return; }
  // niveau arrondi au plus proche (et non au plus fin) : l'image couvre alors au moins la largeur de l'écran
  const L = Math.min(MAP_MAX, Math.round(Math.log2(W * V.pxScale / (MAP_TS * Math.max(cam.dist, 1) * 1.2))));
  if (L < SKYCLIP_MIN_L) { c.ext[3] = 0; return; }
  const ts = W / (1 << L), side = SKYCLIP_N / MAP_TS * ts, step = side / 8;
  const x0 = Math.round(cam.x / step) * step - side / 2, z0 = Math.round(cam.z / step) * step - side / 2;
  if (c.tex && c.L === L && c.x0 === x0 && c.z0 === z0) { c.ext[3] = 1; return; }
  c.ext[3] = c.tex ? 1 : 0;
  const ix0 = Math.floor((x0 + W / 2) / ts), iz0 = Math.floor((z0 + W / 2) / ts), ix1 = Math.floor((x0 + side - 0.01 + W / 2) / ts), iz1 = Math.floor((z0 + side - 0.01 + W / 2) / ts);
  const got = []; let missing = 0;
  c.tick++;
  for (let iz = iz0; iz <= iz1; iz++) for (let ix = ix0; ix <= ix1; ix++) {
    if (ix < 0 || iz < 0 || ix >= (1 << L) || iz >= (1 << L) || !mapExists(L, ix, iz)) continue;
    const k = L + '/' + ix + '_' + iz;
    let e = c.bmps.get(k);
    if (!e) {
      e = { bmp: null, done: false, used: 0 };
      c.bmps.set(k, e);
      const slot = e;
      bitmap(SKY_MAP.dir + k + '.jpg').then(b => { if (c.bmps.get(k) === slot) slot.bmp = b; else b.close(); }).catch(() => {}).finally(() => { slot.done = true; dirty = true; });
    }
    e.used = c.tick;
    if (!e.done) missing++; else if (e.bmp) got.push([e.bmp, ix, iz]);
  }
  if (missing) return;
  if (!c.cv) { c.cv = document.createElement('canvas'); c.cv.width = c.cv.height = SKYCLIP_N; c.ctx = c.cv.getContext('2d', { alpha: false }); }
  c.ctx.fillStyle = '#5f6964'; c.ctx.fillRect(0, 0, SKYCLIP_N, SKYCLIP_N);
  const k = MAP_TS / ts;      // pixels par mètre : une tuile se pose telle quelle, sans mise à l'échelle
  for (const [b, ix, iz] of got) c.ctx.drawImage(b, Math.round((ix * ts - W / 2 - x0) * k), Math.round((iz * ts - W / 2 - z0) * k));
  gl.activeTexture(gl.TEXTURE0 + SKYCLIP_UNIT);
  if (!c.tex) {
    c.tex = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, c.tex);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    if (aniso) gl.texParameterf(gl.TEXTURE_2D, aniso.TEXTURE_MAX_ANISOTROPY_EXT, 8);
  }
  gl.bindTexture(gl.TEXTURE_2D, c.tex);
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, c.cv);
  gl.generateMipmap(gl.TEXTURE_2D);
  gl.activeTexture(gl.TEXTURE0);
  c.L = L; c.x0 = x0; c.z0 = z0; c.ext = [x0, z0, 1 / side, 1];
  if (c.bmps.size > SKYCLIP_KEEP) for (const [key, e] of c.bmps) if (e.done && e.used < c.tick - 4) { if (e.bmp) e.bmp.close(); c.bmps.delete(key); }
}


// Les tuiles sont rangées par jeu (newMap) : GMAP.tiles, clé -> { tex, k, x0, z0, size, used, born, loading, pin } ; tex = null
// pendant le chargement ou après un échec. GMAP est la carte du relief en place, ou celle du ciel le temps de skyMapTile().
let mapLoads = 0;

function mapExists(L, x, z) {
  const size = W / (1 << L), x0 = -W / 2 + x * size, z0 = -W / 2 + z * size;
  return x0 < MAP_EXT[2] && z0 < MAP_EXT[3] && x0 + size > MAP_EXT[0] && z0 + size > MAP_EXT[1];
}

function mapReady(L, x, z) {
  const t = GMAP.tiles.get(key(L, x, z));
  return !!(t && t.tex);
}

function requestMapTile(L, x, z, pin) {
  const k = key(L, x, z), m = GMAP, mapTiles = m.tiles;
  if (mapTiles.has(k)) return;
  const size = W / (1 << L);
  const t = { tex: null, k, x0: -W / 2 + x * size, z0: -W / 2 + z * size, size, used: frameNo, born: 0, loading: true, pin };
  mapTiles.set(k, t);
  mapLoads++;
  bitmap(m.dir + L + '/' + x + '_' + z + '.jpg')
    .then(bmp => { if (mapTiles.get(k) === t) { t.tex = texture(bmp, 0, 0, true); t.born = performance.now(); } bmp.close(); })
    .catch(err => console.error(err))
    .finally(() => { t.loading = false; mapLoads--; dirty = true; });
}

// Les niveaux 0 à MAP_PIN restent en mémoire : il y a toujours une image de carte à montrer, même après un grand saut.
function pinMapBase() {
  if (GMAP.pinned) return;
  GMAP.pinned = true;
  for (let L = 0; L <= MAP_PIN; L++) for (let z = 0; z < (1 << L); z++) for (let x = 0; x < (1 << L); x++) if (mapExists(L, x, z)) requestMapTile(L, x, z, true);
}

// Pour le noeud (L, x, z) : la tuile de carte la plus fine déjà chargée (cur) et, tant que celle-ci vient d'arriver,
// la tuile plus grossière qu'elle remplace (prev) pour fondre de l'une à l'autre. Demande la bonne tuile si elle manque.
const mapPick = { cur: null, prev: null };
function mapTileFor(L, x, z, d, now) {
  while (L > MAP_MAX) { L--; x >>= 1; z >>= 1; }
  mapPick.cur = mapPick.prev = null;
  if (!mapExists(L, x, z)) return false;
  for (let first = true; L >= 0; L--, x >>= 1, z >>= 1, first = false) {
    const t = GMAP.tiles.get(key(L, x, z));
    if (!t && first) GMAP.wanted.push([L, x, z, d]);
    if (!t) continue;
    t.used = frameNo;
    if (!t.tex) continue;
    if (!mapPick.cur) { mapPick.cur = t; if (now - t.born >= MAP_FADE) break; }
    else { mapPick.prev = t; break; }
  }
  return !!mapPick.cur;
}

// Vrai si la carte de ce noeud peut s'afficher nette : sa tuile est chargée, ou celles de toutes ses filles visibles le sont.
function mapCovered(L, x, z, t, depth) {
  if (mapReady(L, x, z)) return true;
  if (!depth || L >= MAP_MAX) return false;
  const half = W / (2 << L), y0 = alt(t.info.min), y1 = alt(t.info.max);
  let n = 0;
  for (let i = 0; i < 4; i++) {
    const cx = x * 2 + (i & 1), cz = z * 2 + (i >> 1), x0 = -W / 2 + cx * half, z0 = -W / 2 + cz * half;
    if (!mapExists(L + 1, cx, cz) || !boxVisible(x0, y0, z0, x0 + half, y1, z0 + half)) continue;
    if (!mapCovered(L + 1, cx, cz, t, depth - 1)) return false;
    n++;
  }
  return n > 0;
}

// Tuile de la carte 2D du ciel pour un objet d'île centré en (cx, cz), de demi-largeur half, vu à la distance d : la plus
// fine qui le contient en entier (le shader ne lit qu'une tuile par objet), sans dépasser ce que l'écran peut montrer.
// Renvoie null tant qu'aucune n'est chargée.
function skyMapTile(cx, cz, half, d, now) {
  if (!SKY_MAP) return null;
  const want = Math.max(0, Math.min(MAP_MAX, Math.ceil(Math.log2(W * V.pxScale / (MAP_TS * d * 1.2)))));
  let L = 0, x = 0, z = 0;
  while (L < want) {
    const size = W / (2 << L), nx = Math.floor((cx + W / 2) / size), nz = Math.floor((cz + W / 2) / size), x0 = -W / 2 + nx * size, z0 = -W / 2 + nz * size;
    if (cx - half < x0 || cz - half < z0 || cx + half > x0 + size || cz + half > z0 + size) break;
    L++; x = nx; z = nz;
  }
  const keep = GMAP;
  GMAP = SKY_MAP;
  pinMapBase();
  const ok = mapTileFor(L, x, z, d, now);
  GMAP = keep;
  return ok ? mapPick.cur : null;
}

function loadMapTiles() {
  const m = GMAP, mapTiles = m.tiles;
  m.wanted.sort((a, b) => a[3] - b[3]);
  for (const [L, x, z] of m.wanted) {
    if (mapLoads >= MAP_LOADS) break;
    requestMapTile(L, x, z, false);
  }
  if (m.wanted.length || mapLoads) dirty = true;
  m.wanted = [];
  if (mapTiles.size > MAX_MAP_TILES) {
    const old = [...mapTiles.values()].filter(t => !t.pin && !t.loading && t.used < frameNo - 30).sort((a, b) => a.used - b.used);
    for (const t of old) {
      if (mapTiles.size <= MAX_MAP_TILES * 0.85) break;
      if (t.tex) gl.deleteTexture(t.tex);
      mapTiles.delete(t.k);
    }
  }
}

// Passe d'eau : quelles tuiles sauter. Le jeu donne un niveau d'eau presque partout, y compris sous le sol, et c'est le
// shader qui écarte l'eau enterrée, point par point : sans tri, toutes les tuiles étaient redessinées pour l'eau. On refait
// donc son test à l'avance, une fois par tuile de relief : pour chaque case de sa tuile d'eau (64 par côté), l'eau peut se
// voir si aucun des 4 niveaux que le shader interpole n'est « sec » et si le plus haut dépasse le point le plus bas du
// relief de la tuile dessinée sous cette case (les mêmes points que lit heightAt). Le résultat est gardé en table de
// sommes : savoir si un morceau de tuile contient de l'eau coûte quatre lectures.
function waterLevels(px) {      // niveaux d'une tuile d'eau (68 x 68), 0 = sec (bleu >= 253, « dry » dans WATER_FS)
  const L = new Uint16Array(68 * 68);
  for (let i = 0; i < L.length; i++) L[i] = px[i * 4 + 2] >= 253 ? 0 : (px[i * 4] << 8) | px[i * 4 + 1];
  return L;
}
function wetCells(t, wt) {
  if (t.wetOf === wt) return t.wetS;
  t.wetOf = wt; t.wetS = null;
  const n = 64 * t.size / wt.size, WH = wt.WH, H = t.H;
  if (!WH || !H || n < 1 || n !== Math.floor(n)) return null;      // cas non prévu : on dessine
  const cx0 = Math.round((t.x0 - wt.x0) / wt.size * 64), cz0 = Math.round((t.z0 - wt.z0) / wt.size * 64), step = 256 / n, m = n + 1;
  const S = new Uint16Array(m * m);
  for (let k = 0; k < n; k++) {
    let row = 0;
    const b0 = k * step + 2, b1 = Math.min(259, (k + 1) * step + 3);
    for (let i = 0; i < n; i++) {
      const wq = (cz0 + k + 2) * 68 + cx0 + i + 2, w0 = WH[wq], w1 = WH[wq + 1], w2 = WH[wq + 68], w3 = WH[wq + 69];
      if (w0 && w1 && w2 && w3) {
        const wh = Math.max(w0, w1, w2, w3), a0 = i * step + 2, a1 = Math.min(259, (i + 1) * step + 3);
        let wet = false;
        for (let b = b0; b <= b1 && !wet; b++) for (let a = a0, q = b * 260 + a0; a <= a1; a++, q++) if (H[q] < wh) { wet = true; break; }
        if (wet) row++;
      }
      S[(k + 1) * m + i + 1] = S[k * m + i + 1] + row;
    }
  }
  return t.wetS = { n, S };
}
function wetIn(it, wt) {      // le morceau « it » de sa tuile peut-il montrer de l'eau ?
  const t = it.t, C = wetCells(t, wt);
  if (!C) return true;
  const n = C.n, S = C.S, m = n + 1, u = (it.x0 - t.x0) / t.size * n, v = (it.z0 - t.z0) / t.size * n, s = it.size / t.size * n;
  const x0 = Math.max(0, Math.floor(u + 1e-6)), z0 = Math.max(0, Math.floor(v + 1e-6)), x1 = Math.min(n, Math.ceil(u + s - 1e-6)), z1 = Math.min(n, Math.ceil(v + s - 1e-6));
  return S[z1 * m + x1] - S[z0 * m + x1] - S[z1 * m + x0] + S[z0 * m + x0] > 0;
}

// Tuile d'eau qui couvre une tuile de terrain : elle-même ou son plus proche parent qui en a une.
function waterTile(t) {
  let { L, x, z } = t.info;
  for (;;) {
    const i = index.get(key(L, x, z));
    if (i.water === 1) { const wt = tiles.get(key(L, x, z)); return wt && wt.wTex ? wt : null; }
    if (i.water === 2 || L === 0) return null;
    L--; x >>= 1; z >>= 1;
  }
}

// Altitude en mètres (sans exagération) à partir des tuiles les plus fines déjà chargées.
function groundHeight(wx, wz, maxL = maxLevel) {
  const u = Math.min(0.999999, Math.max(0, (wx + W / 2) / W)), v = Math.min(0.999999, Math.max(0, (wz + W / 2) / W));
  let t = root;
  for (let L = 1; L <= maxL && L <= maxLevel; L++) {
    const n = 1 << L, c = tiles.get(key(L, Math.floor(u * n), Math.floor(v * n)));
    if (!c || c.state !== 'ready') break;
    t = c;
  }
  const fx = Math.min(257.999, Math.max(0, (wx - t.x0) / t.size * 256 + 2)), fz = Math.min(257.999, Math.max(0, (wz - t.z0) / t.size * 256 + 2));
  const ix = Math.floor(fx), iz = Math.floor(fz), ax = fx - ix, az = fz - iz, i = iz * 260 + ix, H = t.H;
  if (!H) return 0;      // rien de chargé encore (molette pendant le chargement de la page)
  return((H[i] * (1 - ax) + H[i + 1] * ax) * (1 - az) + (H[i + 260] * (1 - ax) + H[i + 261] * ax) * az) * HS + BASE;
}

// Altitude lissée autour d'un point : moyenne sur un disque de rayon r, lue à un niveau de détail fixé par r
// (donc stable pendant que les tuiles fines arrivent). Sert à la caméra, qui ne doit pas tressauter sur chaque muret.
function groundSmooth(wx, wz, r) {
  const maxL = Math.max(0, Math.floor(Math.log2(W / 256 / (r / 2))));
  let s = groundHeight(wx, wz, maxL) * 2;
  for (let i = 0; i < 8; i++) {
    const a = i * Math.PI / 4, rr = i & 1 ? r : r * 0.5;
    s += groundHeight(wx + Math.cos(a) * rr, wz + Math.sin(a) * rr, maxL);
  }
  return s / 10;
}

// Point le plus haut du sol dans un disque de rayon r : l'oeil se règle dessus, ce qui lui fait voir venir une falaise
// avant d'être dessus au lieu de buter contre elle.
function groundMax(wx, wz, r) {
  let m = groundHeight(wx, wz);
  for (let i = 0; i < 16; i++) {
    const a = i * Math.PI / 4 + (i & 8 ? Math.PI / 8 : 0), rr = i & 8 ? r : r * 0.5;
    m = Math.max(m, groundHeight(wx + Math.cos(a) * rr, wz + Math.sin(a) * rr));
  }
  return m;
}

// Altitude de l'eau du relief en (wx, wz), en mètres, ou null s'il n'y en a pas : le plus haut des quatre niveaux qui
// entourent le point dans la tuile d'eau (voir waterLevels), comme la dessine WATER_FS.
function waterHeight(wx, wz) {
  const u = Math.min(0.999999, Math.max(0, (wx + W / 2) / W)), v = Math.min(0.999999, Math.max(0, (wz + W / 2) / W));
  let t = root;
  for (let L = 1; L <= maxLevel; L++) {
    const n = 1 << L, c = tiles.get(key(L, Math.floor(u * n), Math.floor(v * n)));
    if (!c || c.state !== 'ready') break;
    t = c;
  }
  const wt = waterTile(t);
  if (!wt || !wt.WH) return null;
  const ix = Math.min(63, Math.max(0, Math.floor((wx - wt.x0) / wt.size * 64))), iz = Math.min(63, Math.max(0, Math.floor((wz - wt.z0) / wt.size * 64)));
  const q = (iz + 2) * 68 + ix + 2, WH = wt.WH, best = Math.max(WH[q], WH[q + 1], WH[q + 68], WH[q + 69]);
  return best ? best * HS + BASE : null;
}

// Carte du ciel : altitude du dessus des îles, en mètres, ou null s'il n'y a pas d'île à moins de reach m.
// Deux sources : la grille des objets (hauteurs.bin de tools/structures.exe : 1024 x 1024 cases, u16 en décimètres, 0 = vide)
// et le sol des maillages d'îles déjà chargés (caveTop dans grottes.js).
const isles = { H: null, N: 1024, last: 1500 };      // last : dernière altitude d'île suivie, gardée entre deux îles
function isleHeight(x, z, reach) {
  let best = null;
  if (isles.H) {
    const N = isles.N, k = N / W, i0 = Math.max(0, Math.floor((x - reach + W / 2) * k)), i1 = Math.min(N - 1, Math.floor((x + reach + W / 2) * k));
    const j0 = Math.max(0, Math.floor((z - reach + W / 2) * k)), j1 = Math.min(N - 1, Math.floor((z + reach + W / 2) * k));
    for (let j = j0; j <= j1; j++) for (let i = i0; i <= i1; i++) { const v = isles.H[j * N + i]; if (v && (best === null || v > best)) best = v; }
    if (best !== null) best /= 10;
  }
  if (typeof caveTop === 'function') { const f = caveTop(x, z, reach); if (f !== null && (best === null || f > best)) best = f; }
  return best;
}
// Altitude (exagérée) où poser un repère : le relief, ou le dessus de l'île dans le ciel (à défaut, l'altitude notée par le jeu).
function markHeight(k) {
  // tampon posé depuis la carte : l'altitude du point cliqué, retenue par serveur.exe (le jeu ne garde que x, z et le niveau)
  if (k.own && typeof k.hy === 'number') return (k.hy - LAYER.base) * ui.exag;
  if (k.lay === 2) return (deepReady() ? inDeep(() => groundHeight(k.x, k.z)) : k.y) * ui.exag;      // vue « Tout » : repère des Profondeurs
  if (!LAYER.isles && k.lay !== 1) return groundHeight(k.x, k.z) * ui.exag;
  // générateur du ciel : hauteur réelle de la machine (mi-globe). Celle de l'île le poserait sur le plateau ou l'île du dessus,
  // alors que plusieurs machines sont dans une salle sous la surface de leur île.
  if (k.cat === 'gacha' && k.y > 600) return (k.y + 6) * ui.exag;
  // tampon ou balise du jeu : le jeu n'en garde que la position à plat (sa carte est en 2D). On le pose sur le dessus de
  // l'île à ce point précis ; avec la portée de 30 m des autres repères il grimpait sur la butte ou l'arbre d'à côté.
  const h0 = k.own ? isleHeight(k.x, k.z, 6) : null;
  const h = h0 !== null ? h0 : isleHeight(k.x, k.z, 30);
  return (h !== null ? h : k.y > 600 && k.y < 3500 ? k.y : 1500) * ui.exag;
}
if (LAYER.isles || LAYER.sky) fetch((LAYER.sky || LAYER).structs + 'hauteurs.bin').then(r => r.ok ? r.arrayBuffer() : Promise.reject(r.status)).then(b => {
  isles.H = new Uint16Array(b);
  // au départ, on se met à la hauteur de l'île la plus proche du point visé
  for (let r = 16; r <= 4096; r *= 2) { const h = isleHeight(cam.x, cam.z, r); if (h !== null) { isles.last = h; break; } }
  dirty = true;
}).catch(e => console.warn('hauteurs des îles :', e));

// Fait suivre le sol à la caméra, en douceur et indépendamment du nombre d'images par seconde.
//   cam.y    : hauteur du point visé ; figée pendant un glisser (hold), sinon le point tenu sous le curseur glisserait
//   cam.lift : relèvement de l'oeil quand le relief monte sous lui
// Renvoie vrai tant que la caméra bouge encore.
function followGround(dt, hold) {
  // vue « Tout » : Espace / C font passer le point visé de la vue sous le sol dans les Profondeurs, ou l'en font sortir
  // (en passant leur plafond) ; une fois la touche lâchée, il se pose sur le sol du niveau où il est arrivé (under.snap).
  if (DEEP) {
    if (!under.on) under.deep = under.snap = false;
    else if (under.nudged) { const d = deepReady() && cam.y < DEEP.top; if (d !== under.deep) { under.deep = d; under.snap = true; } under.still = 0; }
    else if (under.snap && !hold && (under.still += dt) > 0.3) { under.snap = false; under.off = 0; under.cave = false; }
  }
  return onGround(() => followGroundIn(dt, hold));
}
function followGroundIn(dt, hold) {
  if (under.on) {
    // Sous le sol, le point visé suit le sol de la grotte qui se trouve là (under.cave), sinon le relief, à l'écart
    // under.off réglé avec Espace / C ; l'oeil n'est plus relevé au-dessus du relief.
    let moving = false;
    cam.vy = 0;
    if (!hold && follow.alt !== null) {      // suivi de Link : le point visé tient son altitude
      const dy = follow.alt - cam.y;
      if (Math.abs(dy) > 0.01) { cam.y += dy * (1 - Math.exp(-dt / 0.22)); moving = true; }
    } else if (!hold) {
      const g = surf(groundSmooth(cam.x, cam.z, Math.max(3, cam.dist * 0.12)) * ui.exag);
      const want = under.nudged ? cam.y : under.hint !== null ? under.hint : under.cave ? under.ref : g;
      const f = typeof caveFloor === 'function' ? caveFloor(cam.x, cam.z, want, Math.max(6, Math.min(45, cam.dist * 0.15))) : null, cave = f !== null;
      if (!cave && under.cave && !under.nudged && (under.lost += dt) < 0.4) moving = true;      // trou dans le sol de la grotte : on patiente
      else {
        under.lost = 0;
        if (under.nudged) { under.cave = cave; under.off = cam.y - (cave ? f : g); under.nudged = false; under.hint = null; }
        else if (cave && under.hint !== null) { under.cave = true; under.off = UNDER_EYE; under.hint = null; }
        else if (cave !== under.cave) { under.cave = cave; under.off = cave ? UNDER_EYE : 0; }
        under.ref = cave ? f : g;
        const dy = under.ref + under.off - cam.y;
        if (Math.abs(dy) > cam.dist * 3 + 400 && performance.now() > cam.glide) cam.y += dy;
        else if (Math.abs(dy) > Math.max(0.01, cam.dist * 0.0003)) { cam.y += dy * (1 - Math.exp(-dt / 0.22)); moving = true; }
      }
    }
    if (Math.abs(cam.lift) < 0.02) cam.lift = 0; else { cam.lift *= Math.exp(-dt / 0.15); moving = true; }
    return moving;
  }
  const eps = Math.max(0.01, cam.dist * 0.0003);
  let moving = false;
  if (hold) cam.vy = 0;
  else {
    let gs = groundSmooth(cam.x, cam.z, Math.max(3, cam.dist * 0.12)) * ui.exag;
    if (LAYER.isles) {      // ciel : le point visé suit le dessus des îles et garde son altitude entre deux îles
      const h = isleHeight(cam.x, cam.z, Math.max(8, Math.min(40, cam.dist * 0.03)));
      if (h !== null) isles.last = h;
      if (follow.alt !== null) isles.last = follow.alt / ui.exag;
      gs = isles.last * ui.exag;
    }
    // vue « Tout » : une fois la coupe descendue jusqu'à la Surface (SKY_CUT), le point visé quitte les îles pour le sol,
    // en travelling ; il y remonte si la coupe repasse au-dessus
    const cut = slice.on && !!LAYER.stack && slice.h <= SKY_CUT && cam.up > 0;
    if (cut !== !!cam.cut) { cam.cut = cut; cam.glide = Math.max(cam.glide, performance.now() + 2500); }
    // vue « Tout », niveau du ciel : comme sur la carte du Ciel, le point visé suit le dessus des îles et garde son altitude
    // entre deux îles. cam.up ne se règle plus à la main : c'est l'écart entre cette altitude et le sol.
    if (LAYER.stack && cam.sky && !cut) {
      const h = isleHeight(cam.x, cam.z, Math.max(8, Math.min(40, cam.dist * 0.03)));
      if (h !== null && h * ui.exag - gs >= BLUR_GAP) isles.last = h;
      if (follow.alt !== null) isles.last = follow.alt / ui.exag;
      cam.up = Math.max(0, Math.min(VIEW_MAX, isles.last * ui.exag - gs));
    }
    const up = cut ? 0 : cam.up;
    let target = slice.on ? Math.min(gs + up, slice.h) : gs + up;
    if (follow.alt !== null) target = slice.on ? Math.min(follow.alt, slice.h) : follow.alt;      // suivi de Link : son altitude réelle, pas celle du sol
    const dy = target - cam.y;
    if (Math.abs(dy) > cam.dist * 3 + 400 && performance.now() > cam.glide) { cam.y = target; cam.vy = 0; }      // saut lointain : pas d'animation
    else if (Math.abs(dy) > eps || Math.abs(cam.vy) > eps) {
      // ressort à amortissement critique : part et arrive en douceur, sans dépasser
      const w = 2 / 0.4, k = w * dt, e = 1 / (1 + k + 0.48 * k * k + 0.235 * k * k * k), tmp = (cam.vy - w * dy) * dt;
      cam.vy = (cam.vy - w * tmp) * e;
      cam.y = target + (tmp - dy) * e;
      moving = true;
    } else cam.vy = 0;
  }
  const D = cam.dist * cam.back, cp = Math.cos(cam.pitch), ex = cam.x + D * cp * Math.sin(cam.yaw), ez = cam.z + D * cp * Math.cos(cam.yaw);
  const floor = surf(groundMax(ex, ez, Math.max(4, D * 0.1)) * ui.exag) + Math.max(1.5, D * 0.015);
  const dl = Math.max(0, floor - (cam.y + D * Math.sin(cam.pitch))) - cam.lift;
  if (Math.abs(dl) > eps) { cam.lift += dl * (1 - Math.exp(-dt / (dl > 0 ? 0.12 : 0.4))); moving = true; }
  return moving;
}

// ───────────────────────── caméra ─────────────────────────

const V = { eye: [0, 0, 0], f: [0, 0, -1], r: [1, 0, 0], u: [0, 1, 0], vp: new Float32Array(16), planes: [], tanY: Math.tan(FOV / 2), tanX: 1, pxScale: 1000 };

function updateView() {
  const cp = Math.cos(cam.pitch), sp = Math.sin(cam.pitch), sy = Math.sin(cam.yaw), cy = Math.cos(cam.yaw);
  const D = cam.dist * cam.back;      // loupe du suivi : l'oeil recule, le zoom choisi (cam.dist) reste celui du rond
  let eye = [cam.x + D * cp * sy, cam.y + D * sp + cam.lift, cam.z + D * cp * cy];
  const floor = onGround(() => surf(groundHeight(eye[0], eye[2]) * ui.exag)) + Math.max(0.4, D * 0.004);   // garde-fou : jamais sous le sol exact
  if (!under.on && eye[1] < floor) eye[1] = floor;
  let f = [cam.x - eye[0], cam.y - eye[1], cam.z - eye[2]];
  const fl = Math.hypot(f[0], f[1], f[2]); f = [f[0] / fl, f[1] / fl, f[2] / fl];
  let r = [cy, 0, -sy];
  if (follow.view) {      // vue miroir : l'oeil et le regard sont ceux de la caméra du jeu, qui peut aussi regarder vers le haut
    eye = follow.view.eye.slice(); f = follow.view.f.slice();
    const l = Math.hypot(f[0], f[2]);
    if (l > 1e-4) r = [-f[2] / l, 0, f[0] / l];
  }
  const u = [r[1] * f[2] - r[2] * f[1], r[2] * f[0] - r[0] * f[2], r[0] * f[1] - r[1] * f[0]];
  const aspect = canvas.width / canvas.height;
  const near = Math.max(0.15, D * 0.02), far = D * 4 + 45000;
  const fy = 1 / V.tanY, nf = 1 / (near - far);
  // VP = projection * vue, en colonnes
  const view = [r[0], u[0], -f[0], 0, r[1], u[1], -f[1], 0, r[2], u[2], -f[2], 0,
    -(r[0] * eye[0] + r[1] * eye[1] + r[2] * eye[2]), -(u[0] * eye[0] + u[1] * eye[1] + u[2] * eye[2]), f[0] * eye[0] + f[1] * eye[1] + f[2] * eye[2], 1];
  const proj = [fy / aspect, 0, 0, 0, 0, fy, 0, 0, 0, 0, (far + near) * nf, -1, 0, 0, 2 * far * near * nf, 0];
  const m = V.vp;
  for (let c = 0; c < 4; c++) for (let rr = 0; rr < 4; rr++) {
    let s = 0; for (let k = 0; k < 4; k++) s += proj[k * 4 + rr] * view[c * 4 + k];
    m[c * 4 + rr] = s;
  }
  const row = i => [m[i], m[4 + i], m[8 + i], m[12 + i]];
  const r0 = row(0), r1 = row(1), r2 = row(2), r3 = row(3);
  V.planes = [r0, r1, r2].flatMap(a => [r3.map((v, i) => v + a[i]), r3.map((v, i) => v - a[i])]);
  V.eye = eye; V.f = f; V.r = r; V.u = u; V.tanX = V.tanY * aspect;
  V.pxScale = canvas.height / (2 * V.tanY);
}

function boxVisible(x0, y0, z0, x1, y1, z1) {
  for (const p of V.planes) {
    if (p[0] * (p[0] > 0 ? x1 : x0) + p[1] * (p[1] > 0 ? y1 : y0) + p[2] * (p[2] > 0 ? z1 : z0) + p[3] < 0) return false;
  }
  return true;
}

function cursorRay(px, py) {
  const rect = canvas.getBoundingClientRect(), L = lensNow;
  let x = px - rect.left, y = py - rect.top;
  if (L && Math.hypot(x - L.x, y - L.y) < L.r) { x = L.x + (x - L.x) / L.z; y = L.y + (y - L.y) / L.z; }      // dans la loupe : le point de la vue d'ensemble qui s'y trouve grossi
  const nx = (x / rect.width * 2 - 1) * V.tanX, ny = (1 - y / rect.height * 2) * V.tanY;
  const d = [V.f[0] + V.r[0] * nx + V.u[0] * ny, V.f[1] + V.r[1] * nx + V.u[1] * ny, V.f[2] + V.r[2] * nx + V.u[2] * ny];
  const l = Math.hypot(d[0], d[1], d[2]);
  return [d[0] / l, d[1] / l, d[2] / l];
}

// Premier point du relief touché par un rayon partant de l'oeil.
function pick(d, nav) { return onGround(() => pickIn(d, nav)); }
function pickIn(d, nav) {
  // ciel : on pointe les îles ; pour se déplacer (nav), jamais le sol de la Surface, bien trop bas sous le point visé
  // vue « Tout » : pareil tant que le point visé est parmi les îles (sinon zoomer ou glisser s'accrochait au sol, des
  // centaines de mètres sous le point visé, et la vue filait de côté)
  if (LAYER.isles || (LAYER.stack && cam.up > BLUR_GAP && !skyHidden() && !under.on)) { const p = pickIsle(d); if (p || nav) return p; }
  const o = V.eye;
  let t = 0, prev = 0;
  for (let i = 0; i < 600 && t < 90000; i++) {
    const x = o[0] + d[0] * t, z = o[2] + d[2] * t, above = o[1] + d[1] * t - surf(groundHeight(x, z) * ui.exag);
    if (above < 0) {
      let a = prev, b = t;
      for (let k = 0; k < 24; k++) { const m = (a + b) / 2; if (o[1] + d[1] * m - surf(groundHeight(o[0] + d[0] * m, o[2] + d[2] * m) * ui.exag) < 0) b = m; else a = m; }
      return [o[0] + d[0] * b, o[1] + d[1] * b, o[2] + d[2] * b];
    }
    prev = t; t += Math.max(1.5, above * 0.4);
  }
  return null;
}

// Ciel : premier point d'une île touché par le rayon (les îles sont minces : on ne compte que les 150 m sous leur dessus).
function pickIsle(d) {
  const o = V.eye;
  let t = Math.max(0, cam.dist * 0.05), prev = t;
  for (let i = 0; i < 500 && t < 40000; i++) {
    const x = o[0] + d[0] * t, y = o[1] + d[1] * t, z = o[2] + d[2] * t, h = isleHeight(x, z, 8);
    if (h !== null && y < h * ui.exag && y > (h - 150) * ui.exag) return [x, h * ui.exag, z];
    if (y < 400) break;
    prev = t; t += Math.max(6, (h !== null ? Math.abs(y - h * ui.exag) : 60) * 0.35);
  }
  return null;
}

function planeHit(d, y) {
  if (d[1] > -0.015) return null;
  const t = (y - V.eye[1]) / d[1];
  return [V.eye[0] + d[0] * t, y, V.eye[2] + d[2] * t];
}

function clampCam() {
  cam.x = Math.max(-W / 2, Math.min(W / 2, cam.x)); cam.z = Math.max(-W / 2, Math.min(W / 2, cam.z));
  cam.dist = Math.max(MIN_DIST, Math.min(MAX_DIST, cam.dist));
  if (under.on) cam.y = Math.max(UNDER_MIN, Math.min(VIEW_MAX, cam.y));
  cam.pitch = Math.max(0.06, Math.min(1.553, ui.pitchLock === null ? cam.pitch : ui.pitchLock));
  dirty = true;
}

// ───────────────────────── rendu ─────────────────────────

function visit(L, x, z, dn, virt) {            // virt : noeud découpé pour la carte 2D seulement, il garde le relief de dn
  const size = W / (1 << L), x0 = -W / 2 + x * size, z0 = -W / 2 + z * size;
  if (pitCull) {      // Profondeurs vues par un abîme : le shader ne garde que le fond des abîmes, inutile de parcourir le reste
    const b = pitClip.boxes; let hit = false;
    for (let q = 0; q < pitCull * 4 && !hit; q += 4) hit = x0 + size > b[q] && z0 + size > b[q + 1] && x0 < b[q + 2] && z0 < b[q + 3];
    if (!hit) return;
  }
  const info = virt ? undefined : index.get(key(L, x, z));
  let t = dn;
  if (info) { t = tiles.get(key(L, x, z)); t.used = frameNo; }
  // fenêtre du suivi de Link : une tuile plus haute que sa coupe y est dessinée aplatie à cette altitude ; sa boîte descend
  // donc jusque-là, sinon une tuile sortie de l'écran par le haut manquait dans le rond (un rectangle de ciel)
  const y0 = Math.min(alt(t.info.min) - size * 0.04, winGL && TER === MAIN ? winGL[3] : Infinity), y1 = alt(t.info.max);
  if (!boxVisible(x0, y0, z0, x0 + size, y1, z0 + size)) return;
  const e = V.eye;
  const dx = Math.max(x0 - e[0], 0, e[0] - x0 - size), dy = Math.max(y0 - e[1], 0, e[1] - y1), dz = Math.max(z0 - e[2], 0, e[2] - z0 - size);
  const d = Math.max(1, Math.hypot(dx, dy, dz));
  let any = false;
  const fine = groundFine();      // « Modèles détaillés » du sol : tuiles fines et maillage complet plus tôt, moins de maillages lâches
  if (info && L < maxLevel && size / 256 * V.pxScale > d * TEXEL_PX * (fine ? 0.85 : 1) * blur.lod) {
    let ready = true;
    for (let i = 0; i < 4; i++) {
      const ci = index.get(key(L + 1, x * 2 + (i & 1), z * 2 + (i >> 1)));
      if (!ci) continue;
      any = true;
      const ct = tiles.get(key(ci.L, ci.x, ci.z));
      if (!ct) { wanted.push([ci, d]); ready = false; }
      else if (ct.state !== 'ready') { ct.used = frameNo; ready = false; }
    }
    if (any && ready) {
      for (let i = 0; i < 4; i++) visit(L + 1, x * 2 + (i & 1), z * 2 + (i >> 1), t);
      return;
    }
  }
  if (ui.blend > 0 && L < MAP_MAX && mapExists(L, x, z)) {
    // là où le relief n'a pas de niveau plus fin, on découpe quand même pour atteindre la résolution de la carte 2D
    let split = !any && size / MAP_TS * V.pxScale > d * 1.2 * blur.lod;
    // on vient de dézoomer : la tuile de carte de ce noeud n'est pas encore là mais ses filles le sont ; on les garde en attendant
    if (!split && !mapReady(L, x, z) && mapCovered(L, x, z, t, 2)) { split = true; GMAP.wanted.push([L, x, z, d]); }
    if (split) {
      for (let i = 0; i < 4; i++) visit(L + 1, x * 2 + (i & 1), z * 2 + (i >> 1), t, true);
      return;
    }
  }
  // Maillage. En temps normal, un segment pour deux points d'altitude : 128 segments pour une tuile entière, 64 ou 32 pour
  // un noeud qui n'en couvre que la moitié ou le quart (découpe pour la carte 2D). Vu de très près (segments de plus de
  // 3 pixels), un segment par point. Et une tuile entière passe à 64 ou 32 segments quand le relief n'y perd pas
  // LOW_ERR_PX pixel à l'écran (meshError) : plaines, mer, désert et lointains. Les triangles d'un ou deux pixels coûtaient
  // plus de la moitié de l'image dans les vues rasantes.
  const base = GRID * size / t.size, px = size * V.pxScale / (d * blur.lod);
  let segs = px / base > (fine ? 2 : 3) ? base * 2 : base;
  if (segs === GRID && t.size === size && t.H) {
    const e = t.err || (t.err = meshError(t.H)), k = HS * ui.exag * V.pxScale / (d * blur.lod);
    const lim = fine ? LOW_ERR_PX * 0.5 : LOW_ERR_PX;
    if (e[1] * k < lim) segs = GRID_MIN; else if (e[0] * k < lim) segs = GRID_LOW;
  }
  drawList.push({ x0, z0, size, t, d, L, x, z, g: gridFor(segs) });
}

// Écart maximal (en unités d'altitude des tuiles) entre le maillage normal d'une tuile (128 segments) et les maillages de
// 64 puis 32 segments, mesuré aux sommets du maillage normal. H : altitudes 260 x 260 de la tuile ; le sommet (i, j) du
// maillage normal lit le point (2i + 2, 2j + 2). Les triangles d'une maille sont (a, c, b) et (b, c, d), comme buildGrid.
function meshError(H) {
  const at = (i, j) => H[(2 * j + 2) * 260 + 2 * i + 2], e = [0, 0];
  for (let lv = 0; lv < 2; lv++) {
    const s = 2 << lv;
    let mx = 0;
    for (let j = 0; j <= GRID; j++) {
      const fj = j % s, j0 = j - fj, j1 = Math.min(GRID, j0 + s), v = fj / s;
      for (let i = 0; i <= GRID; i++) {
        const fi = i % s;
        if (!fi && !fj) continue;
        const i0 = i - fi, i1 = Math.min(GRID, i0 + s), u = fi / s;
        const b = at(i1, j0), c = at(i0, j1);
        let h;
        if (u + v <= 1) { const a = at(i0, j0); h = a + (b - a) * u + (c - a) * v; }
        else { const q = at(i1, j1); h = q + (c - q) * (1 - u) + (b - q) * (1 - v); }
        const dv = Math.abs(h - at(i, j));
        if (dv > mx) mx = dv;
      }
    }
    e[lv] = mx;
  }
  return e;
}

function sunState(dark) {
  const a = (ui.sunHour - 6) / 14 * Math.PI;           // 6 h à l'est, 20 h à l'ouest
  const el = Math.sin(a);
  const v = [Math.cos(a) * 0.9, el * 0.95 + 0.12, 0.38];
  const l = Math.hypot(v[0], v[1], v[2]);
  const warm = 1 - Math.min(1, el * 1.6);              // lumière plus chaude près de l'horizon
  // Profondeurs : pas de ciel. Une lumière froide et faible, dont la direction suit encore le curseur pour lire le relief.
  if (LAYER.dark || dark) return { dir: v.map(c => c / l), sun: [0.74, 0.76, 0.90], sky: [0.50, 0.52, 0.68], haze: [0.045, 0.045, 0.075], zenith: [0.012, 0.012, 0.028] };
  return {
    dir: v.map(c => c / l),
    sun: [1.12, 1.06 - 0.28 * warm, 0.98 - 0.5 * warm].map(c => c * (0.55 + 0.45 * Math.min(1, el * 2 + 0.2))),
    sky: [0.60 + 0.10 * warm, 0.68, 0.80 - 0.10 * warm],
    haze: [0.74 + 0.14 * warm, 0.82 - 0.06 * warm, 0.90 - 0.26 * warm],
    zenith: [0.30 - 0.06 * warm, 0.52 - 0.12 * warm, 0.82 - 0.14 * warm],
  };
}

// ───────────────────────── image fixe ─────────────────────────
// Un dragon qui glisse (dragons.js) demandait une image complète à chaque fois, caméra immobile comprise : 18 à 25 ms vu
// de loin. Quand rien d'autre ne change, l'image complète est donc gardée sans les dragons, avec sa profondeur (stillTake) ;
// tant que seuls les dragons bougent (dirtyDyn), elle est reposée telle quelle et ils sont redessinés par-dessus, avec
// leurs trajets, les repères et le marqueur de Link (renderDyn). La moindre autre demande (dirty) refait une image complète.
// Pas d'image fixe sous la loupe (deux passes, deux vues). Si la copie échoue sur une machine, tout revient au dessin d'avant.
const still = { want: false, valid: false, off: false, tried: 0, w: 0, h: 0, fb: null, color: null, depth: null, prog: null, S: null, SD: null, pass: 0, win: null, lines: 1 };
const STILL_FS = `#version 300 es
precision highp float;
uniform sampler2D uT, uD;
out vec4 frag;
void main() {
  ivec2 p = ivec2(gl_FragCoord.xy);
  frag = vec4(texelFetch(uT, p, 0).rgb, 1.0);
  gl_FragDepth = texelFetch(uD, p, 0).r;
}`;
// Copie l'image qui vient d'être dessinée (couleur et profondeur) : l'écran est en RGB8 et D24S8, 4 échantillons ; la copie
// vers les mêmes formats, sans échantillons, est permise et fait la moyenne des couleurs.
function stillTake(w, h) {
  const T = still;
  gl.activeTexture(gl.TEXTURE0);
  if (!T.fb) {
    T.prog = program(SKY_VS, STILL_FS);
    const tex = () => { const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); for (const p of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, p, gl.NEAREST); for (const p of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, p, gl.CLAMP_TO_EDGE); return t; };
    T.color = tex(); T.depth = tex(); T.fb = gl.createFramebuffer();
  }
  if (T.w !== w || T.h !== h) {
    T.w = w; T.h = h; T.tried = 0;
    gl.bindTexture(gl.TEXTURE_2D, T.color); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGB8, w, h, 0, gl.RGB, gl.UNSIGNED_BYTE, null);
    gl.bindTexture(gl.TEXTURE_2D, T.depth); gl.texImage2D(gl.TEXTURE_2D, 0, gl.DEPTH24_STENCIL8, w, h, 0, gl.DEPTH_STENCIL, gl.UNSIGNED_INT_24_8, null);
    gl.bindFramebuffer(gl.FRAMEBUFFER, T.fb);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, T.color, 0);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.DEPTH_STENCIL_ATTACHMENT, gl.TEXTURE_2D, T.depth, 0);
  }
  gl.bindTexture(gl.TEXTURE_2D, MAIN.root.hTex);
  const check = T.tried < 2;      // getError attend la carte graphique : seulement aux premières copies d'une taille
  if (check) { T.tried++; while (gl.getError()) { /* erreurs d'avant */ } }
  gl.disable(gl.SCISSOR_TEST);
  gl.bindFramebuffer(gl.READ_FRAMEBUFFER, null); gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, T.fb);
  gl.blitFramebuffer(0, 0, w, h, 0, 0, w, h, gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT, gl.NEAREST);
  gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  if (check && gl.getError()) { T.off = true; console.warn('image fixe : copie refusée, dessin complet à chaque image'); return false; }
  return true;
}
function stillOk() {
  const T = still, dpr = Math.min(window.devicePixelRatio || 1, 2);
  return T.valid && !T.off && canvas.width === T.w && canvas.height === T.h && Math.round(canvas.clientWidth * dpr) === T.w && Math.round(canvas.clientHeight * dpr) === T.h;
}
// Image rapide : l'image fixe, puis ce qui bouge.
function renderDyn() {
  const T = still;
  gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.viewport(0, 0, T.w, T.h);
  gl.disable(gl.SCISSOR_TEST); gl.disable(gl.STENCIL_TEST); gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE);
  gl.colorMask(true, true, true, true);
  gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.ALWAYS); gl.depthMask(true);
  gl.useProgram(T.prog.p); gl.bindVertexArray(grid.vao);
  gl.uniform1i(T.prog.u.uT, 0); gl.uniform1i(T.prog.u.uD, 1);
  gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, T.depth);
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, T.color);
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  gl.depthFunc(gl.LESS);
  gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, MAIN.root.cTex);
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, MAIN.root.hTex);
  blur.pass = T.pass; winGL = T.win;
  dragons3d.draw(T.S, T.SD); dragons3d.lines(null, T.lines);
  blur.pass = 0;
  if (typeof drawMarks === 'function') drawMarks();
  if (typeof drawLink === 'function') drawLink();
}

function render() {
  const dpr = Math.min(window.devicePixelRatio || 1, 2);
  const w = Math.round(canvas.clientWidth * dpr), h = Math.round(canvas.clientHeight * dpr);
  if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
  if (!w || !h) return;
  frameNo++;
  updateView();
  if (aim.on) aimPlace();

  // tuiles à dessiner
  const collect = () => { drawList = []; wanted = []; root.used = frameNo; visit(0, 0, 0, root); drawList.sort((a, b) => a.d - b.d); };
  // Vue « Tout » : below = la coupe passe sous le plafond des Profondeurs, la Surface entière est rasée et n'est plus dessinée ;
  // deep = les Profondeurs peuvent se voir (coupe, vue sous le sol, ou abîme en vue) : elles ne sont parcourues et dessinées que là.
  // Flou sous le ciel : soft = force du flou ; le sol est alors dessiné à part, en plus grossier (voir blur)
  // Il naît et s'éteint en fondu (BLUR_FADE) au lieu de sauter quand la coupe atteint la Surface ou en revient.
  const want = skyBlur(), tb = performance.now(), db = (blur.fading ? Math.min(0.1, (tb - blur.t) / 1000) : 0.016) / BLUR_FADE;
  blur.t = tb;
  blur.k = under.on ? want : want > blur.k ? Math.min(want, blur.k + db) : Math.max(want, blur.k - db);
  blur.fading = blur.k !== want;
  if (blur.fading) dirty = true;
  const soft = blur.k, hazy = soft > 0.02;
  blur.lod = hazy ? 2 + 3 * soft : 1;
  // fenêtre du suivi de Link. Sol flouté (Link est parmi les îles) : elle ne coupe que les îles et ce qu'elles portent,
  // dessinés nets après le sol (voir plus bas), et ne fait jamais loupe
  const disc = seeDisc(), px = h / canvas.clientHeight;
  const discGL = disc ? [disc.x * px, h - disc.y * px, disc.r * px, disc.a] : null;
  // loupe : l'oeil a reculé ; l'image entière est alors la vue d'ensemble, sans fenêtre, et le rond est redessiné grossi
  const cw = canvas.clientWidth, ch = canvas.clientHeight;
  lensNow = disc && cam.back > 1.004 && !follow.view && !hazy
    ? { x: disc.x, y: disc.y, r: disc.r, z: cam.back, cx: disc.x / cw * 2 - 1, cy: 1 - disc.y / ch * 2, rx: disc.r / cw * 2, ry: disc.r / ch * 2 } : null;
  winGL = lensNow || hazy ? null : discGL;
  const snap = still.want && !still.off && !lensNow && typeof dragons3d === 'object';      // image fixe à prendre (voir plus haut)
  still.want = false; still.valid = false;
  const below = deepOnly();
  // through : la vue sous le sol laisse voir les Profondeurs au fond de sa percée, mais seulement quand le point visé y est
  // descendu ou s'en approche (Espace / C, repère des Profondeurs). Près de la surface on regarde les grottes : voir les
  // Profondeurs 400 m plus bas au fond de chaque percée était un défaut.
  const through = under.on && deepReady() && (under.deep || cam.y < DEEP.top + UNDER_DEEP_NEAR);
  // (dans la vue sous le sol, pas non plus par les abîmes : leur rectangle de Profondeurs se découpait au fond de la percée)
  const deep = deepShown = deepReady() && (below || through || (!under.on && typeof chasmSeen === 'function' && chasmSeen()));
  // Profondeurs vues à travers le sol (ni coupe, ni vue sous le sol) : seulement au fond des abîmes en vue
  const pitsN = deep && !below && !through ? pitClip.seen : 0;
  const gather = () => {
    if (below) { drawList = []; wanted = []; root.used = frameNo; } else collect();
    if (deep) { pitCull = pitsN; try { inDeep(collect); } finally { pitCull = 0; } }
  };
  gather();

  const deepDraw = fn => { pitClip.n = pitsN; shadow.mute = true; try { inDeep(fn); } finally { pitClip.n = 0; shadow.mute = false; } };
  const S = sunState(below), SD = deep ? sunState(true) : S;      // SD : lumière de caverne des Profondeurs
  // fenêtre du suivi parmi les îles du ciel : image de la roche qu'elle coupe (voir coverPass), avant tout dessin
  skyClipUpdate();      // carte 2D du ciel nette autour du point visé (îles)
  if (discGL && follow.win && !skyHidden() && typeof drawStructures === 'function' && typeof drawCaves === 'function' && STRUCT_SETS.some(s => s.sky)) {
    const q = follow.win.p, d = Math.hypot(V.eye[0] - q[0], V.eye[1] - q[1], V.eye[2] - q[2]);
    const g = groundHeight(q[0], q[2]);
    cover.sky = !(q[1] - g < COVER_SKY);      // Link est bien dans le ciel, pas sur la Surface sous une île basse
    coverPass(q, discGL[3], Math.min(700, Math.max(40, discGL[2] * d / V.pxScale / Math.max(0.3, -V.f[1]) * 1.1)), () => { drawStructures(S, false); drawCaves(S, false); });
  } else cover.ok = cover.use = false;
  // ombres portées : image de profondeur vue du soleil, refaite seulement si quelque chose a changé (voir shadowUpdate)
  if (shadow.on && !below && !under.on && !LAYER.dark) shadowUpdate(S, () => {
    const keepList = drawList, keepWanted = wanted;
    collect();
    const Q = shadow.prog;
    gl.useProgram(Q.p); gl.enable(gl.CULL_FACE); gl.disable(gl.BLEND);
    gl.uniformMatrix4fv(Q.u.uVP, false, V.vp); gl.uniform1f(Q.u.uHScale, HS); gl.uniform1f(Q.u.uBase, BASE); gl.uniform1f(Q.u.uExag, ui.exag);
    gl.uniform1f(Q.u.uSliceY, slice.on ? slice.h : 1e9); gl.uniform1i(Q.u.uH, 0);
    gl.activeTexture(gl.TEXTURE0);
    for (const it of drawList) {
      const t = it.t;
      gl.bindTexture(gl.TEXTURE_2D, t.hTex);
      gl.uniform3f(Q.u.uTile, it.x0, it.z0, it.size); gl.uniform3f(Q.u.uUV, (it.x0 - t.x0) / t.size, (it.z0 - t.z0) / t.size, it.size / t.size);
      gl.bindVertexArray(it.g.vao); gl.drawElements(gl.TRIANGLES, it.g.count, gl.UNSIGNED_INT, 0);
    }
    drawList = keepList; wanted = keepWanted;
    if (typeof drawStructures === 'function') drawStructures(S, false);
  }); else shadow.live = false;
  if (hazy) blurTarget(w, h); else gl.viewport(0, 0, w, h);
  blur.pass = hazy ? 1 : 0;
  gl.clearColor(S.haze[0], S.haze[1], S.haze[2], 1);
  gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT);
  gl.bindVertexArray(grid.vao);

  // ciel. lens : dans le rond de la loupe, où il passe par le test de profondeur pour s'arrêter au bord du rond (lensMask),
  // et où ses directions sont celles de la vue grossie
  const sky = lens => {
    gl.bindVertexArray(grid.vao);
    if (lens) { gl.enable(gl.DEPTH_TEST); gl.depthFunc(gl.LEQUAL); gl.depthMask(false); } else gl.disable(gl.DEPTH_TEST);
    gl.disable(gl.BLEND);
    gl.useProgram(progSky.p);
    const k = lens ? 1 / lensNow.z : 1, tx = V.tanX * k, ty = V.tanY * k, ox = lens ? lensNow.cx * (V.tanX - tx) : 0, oy = lens ? lensNow.cy * (V.tanY - ty) : 0;
    gl.uniform3f(progSky.u.uF, V.f[0] + V.r[0] * ox + V.u[0] * oy, V.f[1] + V.r[1] * ox + V.u[1] * oy, V.f[2] + V.r[2] * ox + V.u[2] * oy);
    gl.uniform3f(progSky.u.uR, V.r[0] * tx, V.r[1] * tx, V.r[2] * tx);
    gl.uniform3f(progSky.u.uU, V.u[0] * ty, V.u[1] * ty, V.u[2] * ty);
    gl.uniform3fv(progSky.u.uHaze, S.haze); gl.uniform3fv(progSky.u.uZenith, S.zenith);
    gl.uniform1f(progSky.u.uUnder, !under.on ? 0 : V.eye[1] < surf(groundHeight(V.eye[0], V.eye[2]) * ui.exag) ? 2 : 1);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    if (lens) { gl.depthFunc(gl.LESS); gl.depthMask(true); }
  };

  // Les passes ci-dessous dessinent le relief en place (useTerrain). L = lumière, r = rayon de la percée de la vue sous
  // le sol (0 = pas de percée : les Profondeurs de la vue « Tout » ne sont jamais percées).
  const now = performance.now(), cutR = under.on ? Math.max(8, cam.dist * 0.3) : 0;
  const setCut = (Q, r) => { gl.uniform3fv(Q.u.uCutO, V.eye); gl.uniform4f(Q.u.uCutD, V.f[0], V.f[1], V.f[2], cam.dist + r); gl.uniform1f(Q.u.uCutR, r); };
  const ease = v => { v = Math.max(0, Math.min(1, v)); return v * v * (3 - 2 * v); };
  let P = progTerrain;
  const setup = (L, r) => {
    P = progTerrain;
    gl.useProgram(P.p);
    gl.enable(gl.DEPTH_TEST); gl.depthMask(true); gl.disable(gl.BLEND);
    if (r) gl.disable(gl.CULL_FACE); else gl.enable(gl.CULL_FACE);      // sous le sol, le dessous du relief se voit aussi
    gl.uniformMatrix4fv(P.u.uVP, false, V.vp);
    gl.uniform1f(P.u.uHScale, HS); gl.uniform1f(P.u.uBase, BASE); gl.uniform1f(P.u.uExag, ui.exag); gl.uniform1f(P.u.uSea, SEA);
    gl.uniform1f(P.u.uContours, ui.contours ? 1 : 0);
    gl.uniform3fv(P.u.uSun, L.dir); gl.uniform3fv(P.u.uSunCol, L.sun); gl.uniform3fv(P.u.uSkyCol, L.sky);
    gl.uniform3fv(P.u.uHaze, L.haze); gl.uniform3fv(P.u.uEye, V.eye);
    gl.uniform1i(P.u.uH, 0); gl.uniform1i(P.u.uC, 1); gl.uniform1i(P.u.uG, 2); gl.uniform1i(P.u.uG2, 3);
    gl.uniform4fv(P.u.uGExt, MAP_EXT);
    setCut(P, r); setClip(P); gl.uniform1f(P.u.uCap, 0); gl.uniform1f(P.u.uHole, 0); gl.uniform1f(P.u.uWall, TER.wall);
    // sol texturé : unités 16 (matériaux de la tuile) et 17 (textures de sol) ; sans eux, des textures vides
    if (!ground.blank) {
      ground.blankM = texture(new Uint8Array(4), 1, 1, false);
      ground.blank = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D_ARRAY, ground.blank); gl.texStorage3D(gl.TEXTURE_2D_ARRAY, 1, gl.RGB8, 1, 1, 1);
      gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    }
    gl.uniform1i(P.u.uM, 16); gl.uniform1i(P.u.uMat, 17); gl.uniform1f(P.u.uMatOn, 0);
    gl.uniform1f(P.u.uMatAll, groundTex() && ground.state === 2 ? 1 : 0);
    gl.activeTexture(gl.TEXTURE16); gl.bindTexture(gl.TEXTURE_2D, ground.blankM);
    gl.activeTexture(gl.TEXTURE17); gl.bindTexture(gl.TEXTURE_2D_ARRAY, ground.tex || ground.blank);
  };
  const tile = it => {
    const t = it.t;
    gl.uniform3f(P.u.uTile, it.x0, it.z0, it.size);
    gl.uniform3f(P.u.uUV, (it.x0 - t.x0) / t.size, (it.z0 - t.z0) / t.size, it.size / t.size);
    gl.uniform1f(P.u.uTexel, t.size / 256);
    gl.bindVertexArray(it.g.vao);
    gl.drawElements(gl.TRIANGLES, it.g.count, gl.UNSIGNED_INT, 0);
  };

  const terrain = (L, r) => {
    const blend = ui.blend;
    if (blend > 0) pinMapBase();
    setup(L, r);
    const wantMat = groundTex();
    if (wantMat) groundLoad();
    const matOn = wantMat && ground.state === 2;
    let matNow = 0;
    for (const it of drawList) {
      const t = it.t;
      gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, t.hTex);
      gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, t.cTex);
      let mOn = 0;
      if (matOn && it.d < MAT_FAR && t.info.L >= MAT_MIN_L) {
        if (t.mTex === undefined) matTile(t);
        if (t.mTex) { gl.activeTexture(gl.TEXTURE16); gl.bindTexture(gl.TEXTURE_2D, t.mTex); mOn = 1; }
      }
      if (mOn !== matNow) { matNow = mOn; gl.uniform1f(P.u.uMatOn, mOn); }
      if (blend > 0 && mapTileFor(it.L, it.x, it.z, it.d, now)) {
        // une tuile de carte qui vient d'arriver se fond sur 1/3 s : depuis la tuile plus grossière si on en a une, sinon depuis les couleurs
        const cur = mapPick.cur, prev = mapPick.prev || cur, a = ease((now - cur.born) / MAP_FADE);
        if (a < 1) dirty = true;
        gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, cur.tex);
        gl.activeTexture(gl.TEXTURE3); gl.bindTexture(gl.TEXTURE_2D, prev.tex);
        gl.uniform3f(P.u.uGOrg, cur.x0, cur.z0, cur.size);
        gl.uniform3f(P.u.uG2Org, prev.x0, prev.z0, prev.size);
        gl.uniform1f(P.u.uGMix, mapPick.prev ? a : 1);
        gl.uniform1f(P.u.uBlend, mapPick.prev ? blend : blend * a);
      } else {
        gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, t.cTex);
        gl.activeTexture(gl.TEXTURE3); gl.bindTexture(gl.TEXTURE_2D, t.cTex);
        gl.uniform3f(P.u.uGOrg, 0, 0, 0); gl.uniform1f(P.u.uBlend, 0);
      }
      tile(it);
    }
    if (matNow) gl.uniform1f(P.u.uMatOn, 0);
    // Fond des trous : là où rien n'a été dessiné derrière un trou, un noir de gouffre à la profondeur maximale,
    // que les Profondeurs, l'intérieur des grottes et les structures dessinés ensuite recouvrent.
    let holes = false;
    for (const it of drawList) {
      const t = it.t;
      if (!t.info.hole) continue;
      if (!holes) { holes = true; gl.uniform1f(P.u.uHole, 1); gl.depthRange(1, 1); gl.depthFunc(gl.LEQUAL); }
      gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, t.hTex);
      gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, t.cTex);
      tile(it);
    }
    if (holes) { gl.uniform1f(P.u.uHole, 0); gl.depthRange(0, 1); gl.depthFunc(gl.LESS); }
  };

  // Face de coupe : le relief qui dépasse est redessiné aplati à l'altitude de coupe, d'une couleur unie, sauf là où le plan
  // de coupe passe dans une grotte (pochoir rempli par caveStencil, grottes.js) : on y voit le fond de la grotte.
  const cap = (L, r) => {
    const pierced = typeof caveStencil === 'function' && caveStencil();
    setup(L, r);
    gl.enable(gl.CULL_FACE);
    const pass = () => {
      for (const it of drawList) {
        if (alt(it.t.info.max) <= slice.h) continue;
        gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, it.t.hTex);
        tile(it);
      }
    };
    gl.enable(gl.STENCIL_TEST); gl.stencilOp(gl.KEEP, gl.KEEP, gl.KEEP); gl.stencilFunc(gl.EQUAL, 0, 0xFF);
    gl.uniform1f(P.u.uCap, 1); pass();
    if (pierced) {
      gl.stencilFunc(gl.NOTEQUAL, 0, 0xFF); gl.uniform1f(P.u.uCap, 2); gl.depthRange(1, 1); gl.depthFunc(gl.LEQUAL);
      pass();
      gl.depthRange(0, 1); gl.depthFunc(gl.LESS);
    }
    gl.disable(gl.STENCIL_TEST); gl.uniform1f(P.u.uCap, 0);
  };
  // Face de coupe de la fenêtre du suivi : la même, à l'altitude de la fenêtre et dans son rond seulement, sombre et unie.
  // Elle n'écrit pas dans la profondeur : les grottes, dessinées ensuite, se voient à travers elle, même celles qui passent
  // sous la coupe. Elle marque en revanche le pochoir, et les structures ne sont pas dessinées là où il est marqué (underCap) :
  // le pied enterré des rochers et des falaises ressortirait sinon à travers la roche coupée.
  const winCap = L => {
    if (slice.on) { gl.stencilMask(0xFF); gl.clear(gl.STENCIL_BUFFER_BIT); }      // le pochoir de la coupe horizontale a servi (cap) : il ne doit pas masquer les structures hors du rond
    setup(L, 0);
    gl.enable(gl.CULL_FACE); gl.depthMask(false);
    gl.enable(gl.STENCIL_TEST); gl.stencilMask(0xFF); gl.stencilFunc(gl.ALWAYS, 1, 0xFF); gl.stencilOp(gl.KEEP, gl.KEEP, gl.REPLACE);
    gl.uniform1f(P.u.uSliceY, winGL[3]); gl.uniform1f(P.u.uCap, 1); gl.uniform1f(P.u.uWinCap, 1);
    for (const it of drawList) {
      if (alt(it.t.info.max) <= winGL[3]) continue;
      gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, it.t.hTex);
      tile(it);
    }
    gl.uniform1f(P.u.uWinCap, 0); gl.uniform1f(P.u.uCap, 0); gl.uniform1f(P.u.uSliceY, 1e9); gl.depthMask(true);
    gl.stencilOp(gl.KEEP, gl.KEEP, gl.KEEP); gl.disable(gl.STENCIL_TEST);
  };
  // Dessine sans toucher à la face de coupe de la fenêtre du suivi (voir winCap).
  const underCap = fn => {
    if (!winGL) return fn();
    gl.enable(gl.STENCIL_TEST); gl.stencilOp(gl.KEEP, gl.KEEP, gl.KEEP); gl.stencilFunc(gl.EQUAL, 0, 0xFF);
    try { fn(); } finally { gl.disable(gl.STENCIL_TEST); }
  };

  const water = (L, r) => {
    const P = progWater;
    gl.useProgram(P.p);
    gl.bindVertexArray(grid.vao);
    gl.enable(gl.BLEND); gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA); gl.depthMask(false); gl.disable(gl.CULL_FACE);
    gl.uniformMatrix4fv(P.u.uVP, false, V.vp);
    gl.uniform1f(P.u.uHScale, HS); gl.uniform1f(P.u.uBase, BASE); gl.uniform1f(P.u.uExag, ui.exag);
    gl.uniform3fv(P.u.uSun, L.dir); gl.uniform3fv(P.u.uSunCol, L.sun); gl.uniform3fv(P.u.uSkyCol, L.sky);
    gl.uniform3fv(P.u.uHaze, L.haze); gl.uniform3fv(P.u.uEye, V.eye);
    gl.uniform1i(P.u.uH, 0); gl.uniform1i(P.u.uW, 1);
    setCut(P, r); setClip(P);
    let bound = null;
    for (let i = drawList.length - 1; i >= 0; i--) {
      const it = drawList[i], t = it.t, wt = waterTile(t);
      if (!wt) continue;
      const ws = it.size / wt.size;
      if (!wetIn(it, wt)) continue;
      // une tuile d'eau a 64 cases : 64 segments suffisent quand le morceau la couvre entière, 32 pour la moitié ou moins
      const g = ws > 0.75 ? gridLow : gridMin;
      if (g !== bound) { bound = g; gl.bindVertexArray(g.vao); }
      gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, t.hTex);
      gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, wt.wTex);
      gl.uniform3f(P.u.uTile, it.x0, it.z0, it.size);
      gl.uniform3f(P.u.uUV, (it.x0 - t.x0) / t.size, (it.z0 - t.z0) / t.size, it.size / t.size);
      gl.uniform3f(P.u.uWUV, (it.x0 - wt.x0) / wt.size, (it.z0 - wt.z0) / wt.size, it.size / wt.size);
      gl.uniform1f(P.u.uWCell, wt.size / 64);
      gl.drawElements(gl.TRIANGLES, g.count, gl.UNSIGNED_INT, 0);
    }
    gl.depthMask(true); gl.disable(gl.BLEND);
  };

  // Link est-il caché ? (suivi.js ouvre alors la fenêtre) Rend le point à sonder (probeDraw), ou null s'il est hors de l'image.
  const seeAsk = () => {
    const s = follow.see, m = V.vp;
    if (!s || under.on) return null;
    const x = s.p[0], y = s.p[1] + 1, z = s.p[2], cw = m[3] * x + m[7] * y + m[11] * z + m[15];
    return cw > 0.5 && Math.abs(m[0] * x + m[4] * y + m[8] * z + m[12]) < cw && Math.abs(m[1] * x + m[5] * y + m[9] * z + m[13]) < cw ? [x, y, z] : null;
  };
  // Une passe de dessin. pass : 0 = l'image entière ; 1 = la vue d'ensemble de la loupe ; 2 = le rond de la loupe.
  const paint = pass => {
  sky(pass === 2);
  // relief : la Surface (ou la seule carte affichée), puis les Profondeurs dessous
  if (!below) terrain(S, cutR);
  if (deep) deepDraw(() => terrain(SD, 0));
  if (slice.on && !hazy) { if (below) inDeep(() => cap(SD, 0)); else cap(S, cutR); }      // sol flouté : la coupe est au-dessus du relief, rien à refermer
  if (winGL) { if (below) inDeep(() => winCap(SD)); else winCap(S); }

  gl.enable(gl.CULL_FACE);
  if (typeof drawStructures === 'function') {            // structures (structures.js)
    if (!below) underCap(() => drawStructures(S, false, 'solid'));
    if (deep) underCap(() => deepDraw(() => drawStructures(SD, true)));
  }
  if (typeof drawCaves === 'function') {                 // intérieur des grottes, îles du ciel (grottes.js)
    drawCaves(S, false);
    if (!below) winRock();      // île coupée par la fenêtre du suivi : sa roche pleine
    if (deep) underCap(() => deepDraw(() => drawCaves(SD, true)));
  }
  if (pass !== 1 && !hazy) probeDraw(seeAsk());      // Link est-il caché ? Loupe : la question se pose dans le rond, là où Link est montré
  // dragons (dragons.js) : après la sonde, un dragon ne « cache » pas Link qui marche sur son dos
  if (!hazy && !snap && typeof dragons3d === 'object') dragons3d.draw(S, SD);
  if (ui.water) {                                        // eau, lave des Profondeurs
    if (deep) deepDraw(() => water(SD, 0));
    if (!below) water(S, cutR);
  }
  // eau posée en objet (bassins des îles, cascades) : translucide comme l'eau du relief, donc après tout ce qui est plein
  if (!below && typeof drawStructures === 'function') {
    gl.enable(gl.BLEND); gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA); gl.depthMask(false); gl.enable(gl.CULL_FACE);
    underCap(() => drawStructures(S, false, 'water'));
    gl.disable(gl.CULL_FACE); gl.enable(gl.BLEND); gl.depthMask(false);      // état laissé par water()
  }
  // trajets des dragons (dragons.js) : par-dessus tout ; dans le rond de la loupe, rognés au rond
  if (!hazy && !snap && typeof dragons3d === 'object') dragons3d.lines(pass === 2 ? discGL : null, 1);
  };

  if (!lensNow) paint(0);
  else {
    // Loupe. 1 : la vue d'ensemble, de l'oeil reculé, sans fenêtre. 2 : le rond, redessiné du même oeil mais grossi cam.back
    // fois autour de son centre : Link y est à l'échelle du zoom choisi, avec la fenêtre et sa coupe. Le carré du rond est
    // découpé aux ciseaux, sa profondeur remise à neuf puis bouchée hors du rond : rien de la seconde passe n'en sort.
    paint(1);
    const L = lensNow, m = V.vp, keep = wanted, keepDeep = deep ? DEEP.wanted : null, sv = { vp: m.slice(), planes: V.planes, px: V.pxScale };
    for (let c = 0; c < 16; c += 4) { m[c] = L.z * m[c] + (1 - L.z) * L.cx * m[c + 3]; m[c + 1] = L.z * m[c + 1] + (1 - L.z) * L.cy * m[c + 3]; }
    const row = i => [m[i], m[4 + i], m[8 + i], m[12 + i]], r0 = row(0), r1 = row(1), r2 = row(2), r3 = row(3);
    V.planes = [r3.map((v, i) => r0[i] - (L.cx - L.rx) * v), r3.map((v, i) => (L.cx + L.rx) * v - r0[i]),      // le champ : le carré du rond
                r3.map((v, i) => r1[i] - (L.cy - L.ry) * v), r3.map((v, i) => (L.cy + L.ry) * v - r1[i]), r3.map((v, i) => v + r2[i]), r3.map((v, i) => v - r2[i])];
    V.pxScale *= L.z;      // détail du relief et des objets : celui du zoom choisi
    winGL = discGL;
    try {
      gather();
      // les tuiles demandées par la vue d'ensemble restent à charger
      const more = (list, old) => { const seen = new Set(list.map(e => e[0])); for (const e of old) if (!seen.has(e[0])) list.push(e); };
      more(wanted, keep);
      if (keepDeep) more(DEEP.wanted, keepDeep);
      const R = Math.ceil(discGL[2]) + 2;
      gl.enable(gl.SCISSOR_TEST); gl.scissor(Math.floor(discGL[0]) - R, Math.floor(discGL[1]) - R, 2 * R, 2 * R);
      gl.depthMask(true); gl.stencilMask(0xFF);
      gl.clear(gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT);
      lensMask(discGL);
      paint(2);
    } finally { gl.disable(gl.SCISSOR_TEST); m.set(sv.vp); V.planes = sv.planes; V.pxScale = sv.px; }
  }

  if (hazy) {                                            // le sol flouté passe à l'écran, puis les îles du ciel, nettes, par-dessus
    blurCompose(soft, w, h, S.haze);
    blur.pass = 2;
    winGL = discGL;      // fenêtre du suivi : Link est sur une île, sous un arbre ou dans une construction
    gl.enable(gl.CULL_FACE);
    if (typeof drawStructures === 'function') drawStructures(S, false);
    if (typeof drawCaves === 'function') { drawCaves(S, false); winRock(); }
    probeDraw(seeAsk());
    if (typeof dragons3d === 'object' && !snap) { dragons3d.draw(S, SD); dragons3d.lines(lensNow ? discGL : null, 2); }      // toujours nets, au-dessus du sol flouté comme au ras du sol
    blur.pass = 0;
  }

  // image fixe : tout est dessiné sauf les dragons ; on la garde, puis on les ajoute (comme le fera renderDyn)
  if (snap) {
    still.valid = stillTake(w, h);
    gl.viewport(0, 0, w, h);
    gl.disable(gl.STENCIL_TEST); gl.depthFunc(gl.LESS); gl.colorMask(true, true, true, true);
    still.S = S; still.SD = SD; still.pass = hazy ? 2 : 0; still.win = winGL; still.lines = hazy ? 2 : 1;
    blur.pass = still.pass;
    dragons3d.draw(S, SD); dragons3d.lines(null, still.lines);
    blur.pass = 0;
  }

  // Link touche-t-il quelque chose ? (voir touchProbe ; demandé par suivi.js quand il est au-dessus du relief ou dans un abîme)
  if (follow.touch && !under.on && typeof drawStructures === 'function' && typeof drawCaves === 'function') {
    touchProbe(follow.touch, () => {
      if (!below) { drawStructures(S, false); drawCaves(S, false); }
      if (deep) deepDraw(() => { drawStructures(SD, true); drawCaves(SD, true); });
    });
  }

  // chargements : les tuiles les plus proches d'abord
  const load = () => {
    wanted.sort((a, b) => a[1] - b[1]);
    for (const [info] of wanted) { if (activeLoads >= MAX_LOADS) break; requestTile(info); }
    evict();
    loadMapTiles();
    if (wanted.length) dirty = true;
  };
  load();
  if (deep) inDeep(load);
  if (SKY_MAP) { GMAP = SKY_MAP; loadMapTiles(); GMAP = MAIN.map; }
  if (activeLoads) dirty = true;
  hud();
  if (typeof drawMarks === 'function') drawMarks();   // repères (reperes.js)
  if (typeof drawLink === 'function') drawLink();     // marqueur de Link (suivi.js)
}

// ───────────────────────── interface ─────────────────────────

const $ = id => document.getElementById(id);
const fmt = v => (v < 0 ? '−' : '') + String(Math.abs(Math.round(v))).padStart(4, '0');
let cursor = null, hashTimer = 0, moved = false;
// textes du bandeau, traduits une seule fois (i18n.js) : hud() tourne à chaque image
const HUD_CAM = t('Caméra à <b>'), HUD_AIM = t(' · visée à <b>'), HUD_CUT = t(' · coupe à <b>'), HUD_TILES = t(' tuiles'), PCT = t(' %');

function hud() {
  if (cursor) {
    const p = pick(cursorRay(cursor[0], cursor[1]));
    if (p) { $('cx').textContent = fmt(p[0]); $('cy').textContent = fmt(-p[2]); $('cz').textContent = fmt(p[1] / ui.exag - SEA); }
    else { $('cx').textContent = $('cy').textContent = $('cz').textContent = '—'; }
  }
  $('needle').setAttribute('transform', 'rotate(' + (cam.yaw * 180 / Math.PI).toFixed(1) + ' 28 28)');
  const tiltA = cam.pitch;
  $('tiltNeedle').setAttribute('x2', (10 + 36 * Math.cos(tiltA)).toFixed(1)); $('tiltNeedle').setAttribute('y2', (48 - 36 * Math.sin(tiltA)).toFixed(1));
  $('tiltOut').textContent = Math.round(tiltA * 180 / Math.PI) + '°';
  $('zoomOut').textContent = Math.log2(MAX_DIST / cam.dist).toFixed(1).replace('.', DECIMAL);
  $('zoomDist').textContent = cam.dist >= 1000 ? (cam.dist / 1000).toFixed(1).replace('.', DECIMAL) + ' km' : Math.round(cam.dist) + ' m';
  const alt = V.eye[1] / ui.exag - SEA;
  $('statusText').innerHTML = HUD_CAM + Math.round(alt).toLocaleString(LOCALE) + ' m</b>' + (under.on || cam.up > 0.5 ? HUD_AIM + Math.round(cam.y / ui.exag - SEA).toLocaleString(LOCALE) + ' m</b>' : '') + (slice.on ? HUD_CUT + Math.round(slice.h / ui.exag - SEA).toLocaleString(LOCALE) + ' m</b>' : '') + ' · ' + (drawList.length + (deepShown ? DEEP.drawList.length : 0)) + HUD_TILES;
  $('spin').classList.toggle('idle', !(activeLoads || mapLoads));      // le rond tourne tant que des tuiles arrivent
  if (slice.sync) slice.sync();
  clearTimeout(hashTimer);
  hashTimer = setTimeout(() => history.replaceState(null, '', '#' + [cam.x.toFixed(0), cam.z.toFixed(0), cam.dist.toFixed(0), (cam.yaw * 180 / Math.PI).toFixed(1), (cam.pitch * 180 / Math.PI).toFixed(1)].join(',')), 400);
}

function readHash() {
  const v = location.hash.slice(1).split(',').map(Number);
  if (v.length === 5 && v.every(Number.isFinite)) { cam.x = v[0]; cam.z = v[1]; cam.dist = v[2]; cam.yaw = v[3] * Math.PI / 180; cam.pitch = v[4] * Math.PI / 180; }
}

// ───────────────────────── viseur ─────────────────────────
// Pendant qu'on déplace ou qu'on tourne la vue (souris, doigts, ZQSD) : une mire sur le point visé (cam.x, cam.y, cam.z),
// en SVG par-dessus la carte, sans effet sur le rendu ; elle s'efface 0,45 s après le geste. Pas de viseur pendant le suivi
// de Link ni en orbite : le point visé y est déjà marqué. Un fil à plomb (sol, île à l'aplomb) a été essayé
// puis retiré : il n'était pas lisible.
const aim = { svg: null, on: false, until: 0, mire: null };
function aimBuild() {
  const NS = 'http://www.w3.org/2000/svg', svg = document.createElementNS(NS, 'svg');
  svg.id = 'viseur'; svg.setAttribute('aria-hidden', 'true');
  svg.style.cssText = 'position:fixed;left:0;top:0;width:100vw;height:100vh;pointer-events:none;z-index:1;opacity:0;visibility:hidden;overflow:visible';
  const shapes = '<g class="mire"><circle r="7" fill="none"/><path d="M0-11V-18M0 11V18M-11 0H-18M11 0H18" fill="none"/><circle r="1.3"/></g>';
  svg.innerHTML = '<g stroke="rgba(8,14,12,.8)" stroke-width="3.6" fill="rgba(8,14,12,.8)" stroke-linecap="round">' + shapes + '</g>' +
    '<g stroke="#f3f6f1" stroke-width="1.4" fill="#f3f6f1" stroke-linecap="round">' + shapes + '</g>';
  canvas.after(svg);
  aim.svg = svg; aim.mire = svg.querySelectorAll('.mire');
}
function aimPlace() {
  const rect = canvas.getBoundingClientRect(), m = V.vp, x = cam.x, y = cam.y, z = cam.z, w = m[3] * x + m[7] * y + m[11] * z + m[15];
  const ok = w > 1e-3;
  const sx = ok ? Math.round((rect.left + (0.5 + 0.5 * (m[0] * x + m[4] * y + m[8] * z + m[12]) / w) * rect.width) * 2) / 2 : 0;
  const sy = ok ? Math.round((rect.top + (0.5 - 0.5 * (m[1] * x + m[5] * y + m[9] * z + m[13]) / w) * rect.height) * 2) / 2 : 0;
  aim.mire.forEach(e => { e.style.display = ok ? '' : 'none'; if (ok) e.setAttribute('transform', 'translate(' + sx + ' ' + sy + ')'); });
}
function aimTick(now) {
  if (bindUI.aiming() && !follow.on && !follow.view && !orbit.on) aim.until = now + 450;
  const on = now < aim.until;
  if (on === aim.on) return;
  aim.on = on;
  if (!aim.svg) aimBuild();
  const s = aim.svg.style;
  s.transition = on ? 'opacity .1s' : 'opacity .4s, visibility 0s .4s';
  s.visibility = on ? 'visible' : 'hidden'; s.opacity = on ? 1 : 0;
  if (on) aimPlace();
}

function bindUI() {
  const pointers = new Map();
  let grab = null, mode = null, pinch = null;

  canvas.addEventListener('contextmenu', e => e.preventDefault());
  canvas.addEventListener('pointerdown', e => {
    try { canvas.setPointerCapture(e.pointerId); } catch (err) { /* pointeur déjà relâché */ }
    canvas.focus();
    pointers.set(e.pointerId, [e.clientX, e.clientY]);
    moved = false;
    if (pointers.size === 2) {
      const [a, b] = [...pointers.values()];
      pinch = { d: Math.hypot(a[0] - b[0], a[1] - b[1]), a: Math.atan2(b[1] - a[1], b[0] - a[0]), y: (a[1] + b[1]) / 2 }; mode = 'pinch'; return;
    }
    mode = (e.button === 2 || e.button === 1 || e.ctrlKey || e.shiftKey) ? 'rotate' : 'pan';
    if (mode === 'pan') { const d = cursorRay(e.clientX, e.clientY); grab = (under.on ? null : pick(d, true)) || planeHit(d, cam.y); }
    canvas.classList.add('dragging');
  });
  canvas.addEventListener('pointermove', e => {
    cursor = [e.clientX, e.clientY];
    const prev = pointers.get(e.pointerId);
    if (!prev) { dirty = true; return; }
    const dx = e.clientX - prev[0], dy = e.clientY - prev[1];
    pointers.set(e.pointerId, [e.clientX, e.clientY]);
    if (Math.abs(dx) + Math.abs(dy) > 0) moved = true;
    if (mode === 'pinch' && pointers.size === 2) {
      const [a, b] = [...pointers.values()];
      const d = Math.hypot(a[0] - b[0], a[1] - b[1]), ang = Math.atan2(b[1] - a[1], b[0] - a[0]), y = (a[1] + b[1]) / 2;
      cam.dist *= pinch.d / Math.max(1, d); cam.yaw -= ang - pinch.a; cam.pitch += (y - pinch.y) * 0.004;
      pinch = { d, a: ang, y };
    } else if (mode === 'rotate') {
      cam.yaw -= dx * 0.005; cam.pitch += dy * 0.005;
    } else if (mode === 'pan' && grab) {
      const p = planeHit(cursorRay(e.clientX, e.clientY), grab[1]);
      if (p) { cam.x += grab[0] - p[0]; cam.z += grab[2] - p[2]; clampCam(); updateView(); }
    }
    clampCam();
  });
  const release = e => {
    pointers.delete(e.pointerId);
    if (pointers.size === 0) { mode = null; grab = null; canvas.classList.remove('dragging'); }
    else if (pointers.size === 1) { mode = 'pan'; const [p] = [...pointers.values()]; const d = cursorRay(p[0], p[1]); grab = (under.on ? null : pick(d, true)) || planeHit(d, cam.y); }
  };
  canvas.addEventListener('pointerup', release);
  canvas.addEventListener('pointercancel', release);
  canvas.addEventListener('pointerleave', () => { if (!pointers.size) { cursor = null; } });

  function zoomAt(px, py, factor) {
    const before = cam.dist;
    const p = under.on ? null : pick(cursorRay(px, py), true);      // sous le sol, on zoome sur le point visé
    cam.dist = Math.max(MIN_DIST, Math.min(26000, cam.dist * factor));
    const f = cam.dist / before;
    if (p) { cam.x += (p[0] - cam.x) * (1 - f); cam.z += (p[2] - cam.z) * (1 - f); }
    clampCam();
  }
  canvas.addEventListener('wheel', e => {
    e.preventDefault();
    const dy = e.deltaMode === 1 ? e.deltaY * 33 : e.deltaY;
    const factor = Math.exp(Math.max(-300, Math.min(300, dy)) * 0.0016);
    if (under.on && e.shiftKey) { cam.y -= Math.max(-300, Math.min(300, dy)) * cam.dist * 0.0012; under.nudged = true; clampCam(); }   // sous le sol, Maj + molette monte ou descend le point visé
    else if (orbit.on) { cam.dist *= factor; clampCam(); }     // en orbite, on zoome sur le repère, pas sous le curseur
    else zoomAt(e.clientX, e.clientY, factor);
    $('help').classList.add('hidden');
  }, { passive: false });
  canvas.addEventListener('dblclick', e => zoomAt(e.clientX, e.clientY, 0.45));

  // clavier : écouté sur la fenêtre, pour que ZQSD marche encore après un clic sur un repère ou un bouton
  const keys = new Set();
  const typing = e => {
    const t = e.target; if (e.ctrlKey || e.metaKey || e.altKey) return true;
    if (!t || !t.tagName) return false;
    if (t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable) return true;
    if (t.tagName !== 'INPUT' || t.type === 'checkbox' || t.type === 'radio') return false;
    return t.type === 'range' ? /^(Arrow|Page)/.test(e.code) : true;      // un curseur garde ses flèches, un champ de texte garde tout
  };
  const MOVE = /^(Key[WASDQEC]|Space|Arrow(Up|Down|Left|Right)|NumpadAdd|NumpadSubtract|Minus|Equal|PageUp|PageDown)$/;
  let fast = false;      // Maj enfoncée : déplacement au clavier trois fois plus rapide
  for (const ev of ['keydown', 'keyup']) window.addEventListener(ev, e => { fast = e.shiftKey; });
  window.addEventListener('blur', () => { fast = false; });
  const brand = document.querySelector('#title h1');
  if (brand) brand.addEventListener('click', () => window.homeView());
  window.addEventListener('keydown', e => {
    if (e.code === 'Home' && !typing(e)) { e.preventDefault(); window.homeView(); return; }      // touche Début : vue d'ensemble
    if (typing(e) || !MOVE.test(e.code)) return;
    if (e.code === 'Space' || e.code === 'KeyC') {             // monter / descendre le point visé
      if (e.ctrlKey || e.metaKey || e.altKey) return;
      const t = e.target, control = t && t.matches && t.matches('button, input, select, a, summary');
      if (control && t.matches(':focus-visible')) return;       // contrôle atteint au clavier : Espace l'actionne, comme d'habitude
      if (control) t.blur();                                     // contrôle cliqué à la souris : la touche va à la carte
      e.preventDefault();
      if (!under.on) {      // hors de la vue sous le sol : Espace monte d'un niveau, C en descend un (vue « Tout », voir grottes.js)
        if (!e.repeat) window.dispatchEvent(new CustomEvent('carte:niveau', { detail: e.code === 'Space' ? 1 : -1 }));
        return;
      }
    }
    keys.add(e.code); if (e.code.startsWith('Arrow') || e.code.startsWith('Page')) e.preventDefault();
    if (!e.repeat) window.dispatchEvent(new Event('carte:manuel'));
    dirty = true;
  });
  window.addEventListener('keyup', e => keys.delete(e.code));
  window.addEventListener('blur', () => keys.clear());
  bindUI.panning = () => mode === 'pan' && !!grab;
  bindUI.turning = () => mode === 'rotate' || mode === 'pinch';
  let keyAim = 0;      // dernier déplacement au clavier (viseur)
  bindUI.aiming = () => (mode !== null && moved) || performance.now() - keyAim < 80;
  bindUI.keys = dt => {
    if (!keys.size) return;
    const fwd = (keys.has('KeyW') || keys.has('ArrowUp') ? 1 : 0) - (keys.has('KeyS') || keys.has('ArrowDown') ? 1 : 0);
    const side = (keys.has('KeyD') || keys.has('ArrowRight') ? 1 : 0) - (keys.has('KeyA') || keys.has('ArrowLeft') ? 1 : 0);
    const turn = (keys.has('KeyE') ? 1 : 0) - (keys.has('KeyQ') ? 1 : 0);
    const zoom = (keys.has('NumpadSubtract') || keys.has('Minus') || keys.has('PageDown') ? 1 : 0) - (keys.has('NumpadAdd') || keys.has('Equal') || keys.has('PageUp') ? 1 : 0);
    // Espace / C ne règlent une hauteur que sous le sol (le point visé dans les grottes). Ailleurs la molette est le seul
    // zoom : deux réglages de hauteur se marchaient dessus. En vue « Tout » ces touches changent de niveau (voir keydown).
    const vert = under.on ? (keys.has('Space') ? 1 : 0) - (keys.has('KeyC') ? 1 : 0) : 0;
    if (!fwd && !side && !turn && !zoom && !vert) return;
    if (fwd || side || turn) keyAim = performance.now();
    if (vert) {
      const step = vert * cam.dist * 0.4 * dt;
      cam.y = Math.max(UNDER_MIN, Math.min(VIEW_MAX, cam.y + step)); under.nudged = true;
    }
    const sp = cam.dist * 0.9 * dt * (fast ? 3 : 1), sy = Math.sin(cam.yaw), cy = Math.cos(cam.yaw);
    cam.x += (-sy * fwd + cy * side) * sp; cam.z += (-cy * fwd - sy * side) * sp;
    cam.yaw += turn * 1.4 * dt; cam.dist *= Math.exp(zoom * 1.5 * dt);
    clampCam();
  };

  $('sun').addEventListener('input', e => {
    ui.sunHour = +e.target.value;
    const h = Math.floor(ui.sunHour), m = Math.round((ui.sunHour - h) * 60);
    $('sunOut').textContent = LANG === 'en' ? ((h + 11) % 12 + 1) + ':' + String(m).padStart(2, '0') + (h < 12 ? ' AM' : ' PM') : h + ' h' + (m ? ' ' + String(m).padStart(2, '0') : ''); dirty = true;
  });
  // mélange des couleurs : fondu entre les couleurs de la 3D (0) et la carte 2D du jeu (1), mémorisé par le navigateur ;
  // 80 % tant que rien n'a été réglé (valeur du curseur dans index.html)
  const setBlend = v => {
    ui.blend = Math.max(0, Math.min(1, v)); dirty = true;
    $('blendOut').textContent = Math.round(ui.blend * 100) + PCT;
  };
  let saved = null;
  try { saved = localStorage.getItem('carte3d.sol'); } catch (err) { /* stockage indisponible */ }
  if (saved === 'carte') saved = '1';                    // ancien réglage à trois choix
  if (saved !== null && Number.isFinite(+saved)) { $('blend').value = +saved; setBlend(+saved); }
  else setBlend(+$('blend').value);
  $('blend').addEventListener('input', e => {
    setBlend(+e.target.value);
    try { localStorage.setItem('carte3d.sol', String(ui.blend)); } catch (err) { /* stockage indisponible */ }
  });
  $('compass').addEventListener('click', () => { orbit.on = false; cam.yaw = 0; clampCam(); });
  // inclinaison : un clic la verrouille (ou la libère), un glisser sur le cadran la règle
  const setLock = v => {
    ui.pitchLock = v; $('tilt').setAttribute('aria-pressed', v !== null);
    try { if (v === null) localStorage.removeItem('carte3d.inclinaison'); else localStorage.setItem('carte3d.inclinaison', String(Math.round(v * 180 / Math.PI))); } catch (err) { /* stockage indisponible */ }
    clampCam();
  };
  try { const v = localStorage.getItem('carte3d.inclinaison'); if (v !== null && Number.isFinite(+v)) { cam.pitch = +v * Math.PI / 180; clampCam(); setLock(cam.pitch); } } catch (err) { /* stockage indisponible */ }
  let tiltDrag = null;
  $('tilt').addEventListener('pointerdown', e => { tiltDrag = { x: e.clientX, y: e.clientY, on: false }; try { $('tilt').setPointerCapture(e.pointerId); } catch (err) { /* pointeur déjà relâché */ } });
  $('tilt').addEventListener('pointermove', e => {
    if (!tiltDrag) return;
    if (!tiltDrag.on && Math.hypot(e.clientX - tiltDrag.x, e.clientY - tiltDrag.y) < 4) return;
    tiltDrag.on = true;
    const r = $('tilt').getBoundingClientRect();
    const a = Math.atan2(r.top + r.height * 48 / 58 - e.clientY, e.clientX - (r.left + r.width * 10 / 58));
    const deg = Math.round(Math.max(4, Math.min(89, a * 180 / Math.PI)));
    ui.pitchLock = null; orbit.ease = false; cam.pitch = deg * Math.PI / 180; clampCam();
    if ($('tilt').getAttribute('aria-pressed') === 'true') setLock(cam.pitch);
  });
  $('tilt').addEventListener('pointerup', () => { if (tiltDrag && tiltDrag.on) setTimeout(() => { tiltDrag = null; }, 0); else tiltDrag = null; });
  $('tilt').addEventListener('pointercancel', () => { tiltDrag = null; });
  $('tilt').addEventListener('click', () => { if (tiltDrag && tiltDrag.on) return; setLock(ui.pitchLock === null ? cam.pitch : null); });
  window.addEventListener('resize', () => { dirty = true; });
  window.addEventListener('hashchange', () => { readHash(); clampCam(); });
  setTimeout(() => $('help').classList.add('hidden'), 12000);
}

// ───────────────────────── démarrage ─────────────────────────

function buildGrid(GRID) {
  const n = GRID + 1, pos = [], idx = [];
  for (let z = 0; z < n; z++) for (let x = 0; x < n; x++) pos.push(x / GRID, 0, z / GRID);
  for (let z = 0; z < GRID; z++) for (let x = 0; x < GRID; x++) {
    const a = z * n + x, b = a + 1, c = a + n, d = c + 1;
    idx.push(a, c, b, b, c, d);
  }
  // jupe : chaque bord est doublé par des sommets abaissés, pour cacher les fentes entre niveaux de détail
  const edge = (get, flip) => {
    const base = pos.length / 3;
    for (let i = 0; i < n; i++) { const [x, z] = get(i); pos.push(x / GRID, 1, z / GRID); }
    for (let i = 0; i < GRID; i++) {
      const [x0, z0] = get(i), [x1, z1] = get(i + 1), a = z0 * n + x0, b = z1 * n + x1, c = base + i, d = base + i + 1;
      if (flip) idx.push(a, b, c, b, d, c); else idx.push(a, c, b, b, c, d);
    }
  };
  edge(i => [i, 0], false); edge(i => [i, GRID], true); edge(i => [0, i], true); edge(i => [GRID, i], false);
  const vao = gl.createVertexArray();
  gl.bindVertexArray(vao);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(pos), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 0, 0);
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint32Array(idx), gl.STATIC_DRAW);
  return { vao, count: idx.length };
}

async function loadTerrain(c) {
  const r = await fetch(c.data + 'manifest.json');
  if (!r.ok) throw new Error('manifest ' + r.status);
  const M = await r.json();
  W = M.worldSize; c.HS = M.heightScale; c.maxLevel = M.maxLevel;
  M.levels.forEach((a, L) => { for (let i = 0; i < a.length; i += 5) c.index.set(key(L, a[i], a[i + 1]), { L, x: a[i], z: a[i + 1], min: a[i + 2], max: a[i + 3], water: a[i + 4], hole: false }); });
  const th = M.trous || [];                // tuiles dont le relief est troué
  for (let i = 0; i < th.length; i += 3) { const e = c.index.get(key(th[i], th[i + 1], th[i + 2])); if (e) e.hole = true; }
  c.top = c.index.get(key(0, 0, 0)).max * c.HS + c.base;      // point le plus haut du relief
}

async function start() {
  if (!gl) return fatal(t('WebGL 2 indisponible'), t("Ce navigateur ne peut pas afficher la carte 3D. Essayez avec une version récente de Chrome, Edge ou Firefox."));
  try { await loadTerrain(MAIN); } catch (e) {
    return fatal(t('Données introuvables'), t("Le dossier {0} est vide ou le site n'est pas servi par serveur.exe. Lancez « Lancer la carte 3D.cmd ».", MAIN.data));
  }
  HS = MAIN.HS; maxLevel = MAIN.maxLevel;
  if (DEEP) try { await loadTerrain(DEEP); } catch (e) { console.warn('Profondeurs indisponibles :', e); DEEP.index.clear(); }

  aniso = gl.getExtension('EXT_texture_filter_anisotropic');
  gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, gl.NONE);
  gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
  progTerrain = program(TERRAIN_VS, TERRAIN_FS);
  progWater = program(WATER_VS, WATER_FS);
  progSky = program(SKY_VS, SKY_FS);
  grid = buildGrid(GRID); gridFine = buildGrid(GRID_FINE); gridLow = buildGrid(GRID_LOW); gridMin = buildGrid(GRID_MIN);
  if (LAYER.view) { cam.x = LAYER.view[0]; cam.z = LAYER.view[1]; cam.dist = LAYER.view[2]; }
  // La page s'ouvre toujours sur la vue d'ensemble. L'adresse note la dernière vue, mais la retrouver au rechargement
  // déroutait (on rouvrait la carte collé au sol, où tout déplacement est lent) : elle n'est relue qu'avec « ?fixe » (essais).
  const HOME = { x: cam.x, z: cam.z, dist: cam.dist, yaw: cam.yaw, pitch: cam.pitch };
  // Vue d'ensemble (bouton en bas de l'écran, touche Début) : la vue de départ, sans coupe ni vue sous le sol.
  window.homeView = () => {
    window.dispatchEvent(new Event('carte:accueil'));      // grottes.js décoche « Coupe » et « Sous le sol »
    Object.assign(cam, HOME); cam.up = 0; cam.sky = false; cam.vy = 0; cam.glide = 0; clampCam();
    window.dispatchEvent(new Event('carte:manuel')); dirty = true;
  };
  { const b = $('home'); if (b) b.addEventListener('click', () => window.homeView()); const s = $('helpLevels'); if (s && !LAYER.stack) s.hidden = true; }
  if (new URLSearchParams(location.search).has('fixe')) readHash();
  bindUI();

  MAIN.root = root = requestTile(index.get(key(0, 0, 0)));
  if (DEEP && DEEP.index.size) inDeep(() => { DEEP.root = root = requestTile(index.get(key(0, 0, 0))); });
  let last = performance.now(), drew = false, frameMs = 0, perfAt = 0;
  const loop = now => {
    requestAnimationFrame(loop);
    const gap = now - last, dt = Math.min(0.1, gap / 1000); last = now;
    if (root.state === 'error') return fatal(t('Tuile de base illisible'), t("{0}h/0/0_0.png n'a pas pu être chargée.", MAIN.data));
    if (root.state !== 'ready') return;
    bindUI.keys(dt);
    aimTick(now);
    if (typeof followTick === 'function' && followTick(dt)) dirty = true;      // suivi de Link (suivi.js)
    if (orbit.on) {
      cam.yaw = (cam.yaw + ORBIT_SPEED * dt) % (2 * Math.PI);
      if (orbit.ease && ui.pitchLock === null) { cam.pitch += (ORBIT_PITCH - cam.pitch) * (1 - Math.exp(-2.2 * dt)); if (Math.abs(cam.pitch - ORBIT_PITCH) < 0.002) orbit.ease = false; }
      clampCam();
    }
    if (followGround(dt, bindUI.panning())) dirty = true;
    // Images par seconde : la carte ne se redessine que quand elle change, on ne mesure donc que les images qui se suivent.
    const count = () => {
      if (drew && gap > 0) {
        frameMs += (Math.min(250, gap) - frameMs) * (frameMs ? 0.1 : 1);
        if (now - perfAt > 500) { perfAt = now; $('perf').innerHTML = '· <b>' + Math.round(1000 / frameMs) + '</b> FPS'; }
      }
      drew = true;
    };
    if (!dirty) {
      if (!dirtyDyn) { drew = false; return; }
      dirtyDyn = false;
      // seuls les dragons ont bougé : l'image fixe et eux ; sans image fixe valable, une image complète la prend
      if (stillOk()) { count(); renderDyn(); still.dyn = true; return; }
      still.want = true;
    }
    // l'image d'avant était une image rapide : la caméra ne bougeait pas, on reprend une image fixe tout de suite (les
    // entités du jeu redemandent une image complète chaque seconde)
    if (still.dyn) { still.dyn = false; still.want = true; }
    dirty = false; dirtyDyn = false;
    count();
    render();
  };
  requestAnimationFrame(loop);
}

window.__map = { cam, ui, under, slice, blur, tiles, groundHeight, MAIN, DEEP, redraw: () => { dirty = true; } };
start();
