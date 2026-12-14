'use strict';
// Structures (bâtiments, ruines, ponts, rochers posés…) : modèles du jeu dessinés par instances.
// Données produites par tools/structures.exe : structures.json, modeles.bin (sommets de 12 octets puis indices u32),
// instances.bin (une matrice 3 x 4 par objet). Les objets sont groupés par case de 500 m et par modèle.

// Une exportation par carte (voir LAYERS dans app.js) ; la vue « Tout » charge les trois.
//   y : décalage vertical (les Profondeurs sont exportées 1 300 m plus haut) ; sky : objets des îles du ciel ;
//   deep : objets des Profondeurs, dessinés avec leur relief (voir render() dans app.js)
//   tree : arbres (case « Arbres »), exportés à part dans …/arbres/ et chargés seulement si la case est cochée
const newStructSet = (dir, y, sky, deep, tree, water) => ({ dir, y, sky, deep, tree: !!tree, water: !!water, state: 'idle', multi: false, models: null, groups: null, natural: null, body: null, skip: null, vao: null, inst: null, objects: 0 });
const STRUCT_SETS = [newStructSet(LAYER.structs, 0, !!LAYER.isles, false)];
if (LAYER.stack) STRUCT_SETS.push(newStructSet(LAYER.sky.structs, 0, true, false), newStructSet(LAYER.deep.structs, LAYER.deep.base, false, true));
for (const s of STRUCT_SETS.slice()) {
  STRUCT_SETS.push(newStructSet(s.dir.replace('structures/', 'arbres/'), s.y, s.sky, s.deep, true));
  // plans d'eau et cascades posés comme des objets (étangs des îles, chutes) : toujours affichés
  if (!s.deep && !LAYER.dark) STRUCT_SETS.push(newStructSet(s.dir.replace('structures/', 'eau/'), s.y, s.sky, false, false, true));
}
// Version « HD » (case « Modèles détaillés ») : le même export au niveau de détail 0 du jeu, rangé dans data/hd/…, chargé
// seulement quand la case est cochée et dessiné à la place du jeu léger dès qu'il est prêt. Le jeu léger reste en mémoire :
// il sert pendant le chargement, et on y revient sans attendre en décochant. L'eau n'a pas de version détaillée.
for (const s of STRUCT_SETS) if (!s.water) { s.hd = newStructSet(s.dir.replace('data/', 'data/hd/'), s.y, s.sky, s.deep, s.tree); s.hd.isHd = true; }
const TREE_MIN_PX = 4;         // même règle pour les arbres
const TREE_FAR_PX = 45;        // en dessous de ce rayon à l'écran, un arbre est dessiné en version simplifiée (60 triangles au lieu de 1 100)
const STRUCT_LOW_PX = 14;      // en dessous de ce rayon à l'écran, une structure est dessinée en version lointaine (grille de 4)…
const STRUCT_MID_PX = 36;      // … et en dessous de celui-ci en version moyenne (grille de 8) ; voir Cluster dans structures.cs
const HD_FULL_PX = 110;       // modèles détaillés : rayon à l'écran à partir duquel le niveau 0 du jeu est dessiné (voir structLevel)
const STRUCT_MIN_PX = 3;       // un groupe n'est dessiné que si son plus gros objet dépasse cette taille à l'écran
// Falaises et rochers naturels : ils prennent la couleur du sol à leur emplacement (mêmes textures et même curseur « Sol »
// que le relief), pour ne pas faire de taches grises sur la carte ; seul leur volume est ombré.
// Dans la vue sous le sol, ils ne sont pas dessinés : ils s'enfoncent sous le relief et cacheraient les grottes.
// Les constructions, elles, ne sont percées que devant le point visé, pour garder ce qui est dans la grotte.
// STRUCT_JUNK : supports invisibles du jeu (plaques où sont projetés les géoglyphes, empreintes, murs d'air), jamais dessinés.
const STRUCT_JUNK = /^FldObj_Geoglyph|Umaprint|AirWall|GerudoLag/;
// Le volcan garde ses propres couleurs : familles « DeathMt » à moins de STRUCT_VOLCANO[2] m du cratère.
const STRUCT_VOLCANO = [2536, -2604, 2000];
// Avec la carte 2D du jeu comme sol, constructions et volcan se fondent vers les teintes de la carte : part maximale.
const STRUCT_MAP_TINT = 0.7;
const STRUCT_NATURAL = /^(FldObj|Obj)_(Cliff|Rock|Mountain|GerudoHighland|GerudoDesertRock|FissureValley|DeathMtHardLava|WorldEnd|OblivionValley|Landslide|FirstBigCliff|FirstEdge|RiverEdge|Icicle)/;
// Corps des îles du ciel : grands blocs de roche creux (île, falaise d'île, pilier du dessous). Dans la fenêtre du suivi
// de Link, ce qui en reste sous de la roche coupée est peint plein (voir coverPass dans app.js). Ni bâtiments ni dalles.
const STRUCT_BODY = /(Island|IslandCliff|IslandCliffWall|IslandRockWall|RockWall|BottomPillar|LayeredRockMoss|Zora_Area|Rito_Area|Tar_Area)(_|$)/, STRUCT_BODY_NOT = /Building|Room|Floor|Passageway|Stair|Road|Gate|Door|Highway|Debris|SpurGear|SwitchGear|Shutter/;
const structBody = name => { const b = name.split('.').pop(); return (STRUCT_BODY.test(b) && !STRUCT_BODY_NOT.test(b)) || /^(Obj|FldObj)_(Rock|Cliff)/.test(b); };

// Cascades qui finissent dans le vide (champ 14 du modèle, voir FadeFalls dans structures.cs) : part de leur hauteur, depuis
// le bas, sur laquelle elles se dissipent.
const STRUCT_FADE = 0.80;
// Rochers devant le sol. Dans les données du jeu, le relief et les rochers posés dessus s'entrecroisent à quelques mètres
// près (le jeu le cache : les deux portent la même roche). Ici le relief porte la carte et ses courbes de niveau, et ses
// morceaux qui dépassent d'un rocher en déchiraient le bord. Les rochers à la couleur du sol sont donc dessinés une
// seconde fois, avancés de STRUCT_OVER mètres en profondeur seulement (plus STRUCT_OVER_FAR par mètre de distance), là où
// c'est le relief qui est devant : ils recouvrent ce qui les dépasse de peu. Rien d'autre ne bouge : la profondeur
// enregistrée reste la vraie (voir drawStructSetMulti). « structures.over = 0 » dans la console revient au dessin simple.
const STRUCT_OVER = 3, STRUCT_OVER_FAR = 0.001;
const STRUCT_OVER_MIN = 8, STRUCT_OVER_BIG = 25;      // rayon (m) en dessous duquel un rocher n'avance pas du tout, et à partir duquel il avance en plein
const STRUCT_VS = `#version 300 es
precision highp float;
layout(location = 0) in vec3 aPos;     // position quantifiée dans la boîte du modèle (0..1)
layout(location = 1) in vec3 aNrm;
layout(location = 2) in vec3 aCol;
layout(location = 6) in vec2 aUV;      // « Vraies textures » : coordonnées de texture, et couche dans le tableau (65535 = aucune)
layout(location = 7) in float aLayer;
out vec2 vUV;
flat out float vLayer;
layout(location = 3) in vec4 aM0;      // matrice de l'objet, par lignes
layout(location = 4) in vec4 aM1;
layout(location = 5) in vec4 aM2;
uniform mat4 uVP;
uniform vec3 uMin, uSize;
uniform float uYOff;                   // décalage vertical du jeu d'objets
uniform float uSliceY;                 // coupe horizontale (voir CLIP dans app.js)
uniform vec4 uWin;                     // fenêtre du suivi de Link (voir CLIP) : z = rayon (0 = fermée), w = altitude de coupe
uniform float uFlat;
uniform vec3 uEye;
uniform float uOver;                   // repasse des rochers devant le sol : avance en profondeur (m), 0 = dessin normal
uniform float uBody;                   // 1 = corps d'île du ciel (STRUCT_BODY)
flat out float vBody;
out vec3 vN, vCol, vWorld;
flat out float vCross;                 // 1 = l'objet dépasse l'altitude de coupe : il est tranché ; 2 = celle de la fenêtre du suivi seulement
flat out float vFlat;                  // 1 = version allégée d'une construction : éclairage par facette
out float vFade;                       // cascade qui finit dans le vide : hauteur dans le modèle (0 en bas), 1 partout ailleurs
void main() {
  vec4 p = vec4(uMin + aPos * uSize, 1.0);
  vWorld = vec3(dot(aM0, p), dot(aM1, p) + uYOff, dot(aM2, p));
  vec4 mid = vec4(uMin + uSize * 0.5, 1.0);
  float top = dot(aM1, mid) + uYOff + 0.5 * dot(abs(aM1.xyz), uSize);
  vCross = top > uSliceY ? 1.0 : uWin.z > 0.0 && top > uWin.w ? 2.0 : 0.0;
  vN = vec3(dot(aM0.xyz, aNrm), dot(aM1.xyz, aNrm), dot(aM2.xyz, aNrm));
  vCol = aCol;
  vUV = aUV; vLayer = aLayer;
  float body = uBody;
  vBody = body;
  float fl = uFlat;      // 0 = normal, 1 = éclairage par facette, 2 = cascade qui se dissipe vers le bas
  vFlat = fl > 1.5 ? 0.0 : fl;
  vFade = fl > 1.5 ? aPos.y : 1.0;
  gl_Position = uVP * vec4(vWorld, 1.0);
  if (uOver > 0.0) {
    // même place à l'écran, mais profondeur d'un point un peu plus près de l'oeil (davantage au loin, où le relief est simplifié)
    // les petits rochers à demi enterrés restent comme ils sont : seules les grandes masses avancent (rayon de l'objet)
    float big = smoothstep(STRUCT_OVER_MIN, STRUCT_OVER_BIG, 0.5 * length(uSize) * length(vec3(aM0.x, aM1.x, aM2.x)));
    vec3 e = uEye - vWorld; float d = length(e);
    vec4 q = uVP * vec4(vWorld + e * (min(uOver * big * (1.0 + d * STRUCT_OVER_FAR), d * 0.5) / d), 1.0);
    gl_Position.z = q.z / q.w * gl_Position.w;
  }
}`.replace('STRUCT_OVER_FAR', STRUCT_OVER_FAR.toFixed(5)).replace('STRUCT_OVER_MIN', STRUCT_OVER_MIN.toFixed(1)).replace('STRUCT_OVER_BIG', STRUCT_OVER_BIG.toFixed(1));

const STRUCT_FS = `#version 300 es
precision highp float;
` + CUT + CLIP + GRAIN + `
uniform vec3 uSun, uSunCol, uSkyCol, uHaze, uEye;
uniform sampler2D uC, uG;      // couleur du sol et carte 2D du jeu, pour les rochers
uniform vec3 uCOrg, uGOrg;     // origine monde (x, z) et taille de ces tuiles ; taille 0 = pas de tuile
uniform vec4 uGExt;            // étendue de la carte 2D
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
uniform float uGround, uBlend; // 1 = rocher à la couleur du sol ; part de la carte 2D (curseur « Sol »)
uniform float uTint;           // part de la carte 2D dans la couleur des constructions quand le curseur est à fond
uniform float uGrain;          // 1 = objets des îles du ciel : matière de roche (voir GRAIN dans app.js)
uniform float uWaterSet;       // 1 = eau posée en objet (bassins des îles, cascades) : teintes des lacs du relief
uniform float uWaterA;         // 1 = passe translucide de l'eau posée en objet (après l'eau du relief, voir render)
float wa = 1.0;                // opacité écrite : 1 partout, moins pour cette eau dans sa passe
uniform float uSoft;           // 1 = arbre : lumière adoucie, le feuillage est fait de plans orientés en tous sens
uniform sampler2D uH;          // vue sous le sol : altitude du relief autour de la percée (grille carrée, voir cutGround)
uniform vec4 uHExt;            // origine monde (x, z), 1 / côté, nombre de points par côté
uniform float uCutFull, uHMargin;   // longueur complète de la percée ; marge sous le relief
float groundAt(vec2 xz) {
  vec2 c = clamp((xz - uHExt.xy) * uHExt.z, 0.0, 1.0) * (uHExt.w - 1.0);
  vec2 b = min(floor(c), uHExt.w - 2.0), f = c - b; ivec2 i = ivec2(b);
  return mix(mix(texelFetch(uH, i, 0).r, texelFetch(uH, i + ivec2(1, 0), 0).r, f.x), mix(texelFetch(uH, i + ivec2(0, 1), 0).r, texelFetch(uH, i + ivec2(1, 1), 0).r, f.x), f.y);
}
in vec3 vN, vCol, vWorld;
// « Vraies textures » : deux tableaux de textures (la carte graphique limite le nombre de couches de chacun). Chaque
// texture y est rangée divisée par sa couleur moyenne (0,5 = la moyenne, voir Atlas dans structures.cs) : elle module la
// couleur du matériau au lieu de la remplacer, les teintes réglées restent les mêmes de loin.
uniform highp sampler2DArray uTexA, uTexB;
uniform float uTexOn, uTexSplit;
in vec2 vUV;
flat in float vLayer;
// Feuillages : leur texture est « à trou » (BC1 avec vide, voir Atlas). Un pixel vide vaut (0, 0, 0, 0) : la couleur
// filtrée est donc déjà pondérée par l'alpha, on la divise par lui pour ne pas noircir le bord des feuilles. a = part pleine.
vec4 texDetail() {
  if (uTexOn < 0.5 || vLayer > 65000.0) return vec4(1.0);
  vec2 dx = dFdx(vUV), dy = dFdy(vUV);
  vec4 t = vLayer < uTexSplit ? textureGrad(uTexA, vec3(vUV, vLayer), dx, dy) : textureGrad(uTexB, vec3(vUV, vLayer - uTexSplit), dx, dy);
  return vec4(t.rgb / max(t.a, 0.05) * 2.0, t.a);
}
vec3 texFar(vec2 uv, vec2 dx, vec2 dy) {      // la texture du matériau à une autre échelle (rochers vus de loin)
  vec4 t = vLayer < uTexSplit ? textureGrad(uTexA, vec3(uv, vLayer), dx, dy) : textureGrad(uTexB, vec3(uv, vLayer - uTexSplit), dx, dy);
  return t.rgb / max(t.a, 0.05) * 2.0;
}
const float STRUCT_FAR_TILE = 45.0;
flat in float vCross;
flat in float vFlat;
// (Plus appelée : les textures agrandies et contrastées de loin ont été abandonnées.)
// De loin, la texture d'un rocher ou d'un corps d'île (posée comme dans le jeu, quelques mètres par répétition) n'est plus
// qu'une couleur unie : elle se fond dans la même texture posée tous les STRUCT_FAR_TILE mètres, projetée selon la pente,
// au contraste accentué comme le sol vu de loin (MAT_GAIN, app.js).
vec3 farDetail(vec3 det, vec3 n, vec3 fdx, vec3 fdy) {
  float farK = 0.8 * smoothstep(120.0, 900.0, distance(vWorld, uEye));
  if (farK <= 0.0) return det;
  vec3 fp = vWorld / STRUCT_FAR_TILE, an = n * n;
  vec3 fd = (texFar(fp.zy, fdx.zy, fdy.zy) * an.x + texFar(fp.xz, fdx.xz, fdy.xz) * an.y + texFar(fp.xy, fdx.xy, fdy.xy) * an.z) / max(an.x + an.y + an.z, 1e-4);
  return mix(det, max(1.0 + (fd - 1.0) * 1.8, 0.0), farK);
}
// Rocher ou corps d'île sans texture à lui (le sol des îles du ciel, que le jeu peint avec ses matériaux de terrain) : il
// reçoit le grain d'une texture de sol du jeu (uMat, le tableau du sol texturé, app.js), herbe sur le plat, roche sur les
// pentes, à deux échelles selon la distance. Sa couleur ne change pas : seule la luminance de la texture le module.
uniform highp sampler2DArray uMat;
uniform float uMatAll;         // 1 = tableau chargé et sol texturé demandé
vec3 matDetail(vec3 n, vec3 fdx, vec3 fdy) {
  const vec3 LUM = vec3(0.30, 0.59, 0.11);
  vec3 p = vWorld / STRUCT_FAR_TILE; vec2 uv, dx, dy; float layer;
  if (n.y > 0.75) { uv = p.xz; dx = fdx.xz; dy = fdy.xz; layer = 38.0; }
  else if (abs(n.x) > abs(n.z)) { uv = p.zy; dx = fdx.zy; dy = fdy.zy; layer = 110.0; }
  else { uv = p.xy; dx = fdx.xy; dy = fdy.xy; layer = 110.0; }
  float k = smoothstep(60.0, 600.0, distance(vWorld, uEye));
  float l = dot(textureGrad(uMat, vec3(uv, layer), dx, dy).rgb, LUM);
  if (k < 1.0) l = mix(dot(textureGrad(uMat, vec3(uv * 5.0, layer), dx * 5.0, dy * 5.0).rgb, LUM), l, 0.8 * k);
  l /= max(dot(textureLod(uMat, vec3(0.5, 0.5, layer), 9.0).rgb, LUM), 0.02);
  return vec3(clamp(1.0 + (l - 1.0) * (0.8 + 0.5 * k), 0.6, 1.5));
}
flat in float vBody;
in float vFade;
out vec4 frag;
void main() {
  if (cropped(vWorld) || sliced(vWorld)) discard;
  if (vFade < 0.999) {
    // cascade sans rien pour la recevoir : elle se dissipe vers le bas comme dans le jeu, par un semis de points de plus en
    // plus clairsemé (pas de transparence : l'ordre de dessin n'a pas à changer)
    float a = smoothstep(0.02, STRUCT_FADE, vFade);
    if (a < fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))))) discard;
  }
  if (uCutR > 0.0) {
    // vue sous le sol : rien ne doit boucher la percée. Devant le point visé tout est retiré ; autour de lui on garde
    // ce qui est enterré, mais ce qui dépasse du relief part avec lui (sinon les maisons flottent devant la grotte).
    vec3 q = vWorld - uCutO; float t = dot(q, uCutD.xyz);
    if (t <= uCutFull && length(q - uCutD.xyz * t) < uCutR && (t <= uCutD.w || vWorld.y > groundAt(vWorld.xz) - uHMargin)) discard;
  }
  vec4 det4 = texDetail();
  if (det4.a < 0.5) discard;      // feuillage découpé
  vec3 fdx = dFdx(vWorld) / STRUCT_FAR_TILE, fdy = dFdy(vWorld) / STRUCT_FAR_TILE;
  vec3 n;
  if (vFlat > 0.5) {
    // version allégée : ses normales, moyennes de faces fondues ensemble, feraient des dégradés sombres sur de grandes faces
    n = normalize(cross(dFdx(vWorld), dFdy(vWorld)));
    if (dot(n, uEye - vWorld) < 0.0) n = -n;
  } else {
    n = normalize(vN);
    if (!gl_FrontFacing) n = -n;
  }
  float sh = shadowAt(vWorld, n), nl = max(dot(n, uSun), 0.0) * sh;
  vec3 col, det = det4.rgb;
  bool textured = uTexOn > 0.5 && vLayer < 65000.0;
  if (uGround > 0.5) {
    // rocher : mêmes couleurs que le relief juste en dessous (voir TERRAIN_FS), éclairées selon la pente du rocher
    vec2 c = clamp((vWorld.xz - uCOrg.xy) / uCOrg.z, 0.0, 1.0);
    vec3 alb = texture(uC, (c * 256.0 + 2.5) / 260.0).rgb * 1.45;
    if (!textured && uMatAll > 0.5) det = matDetail(n, fdx, fdy);
    alb *= mix(1.0, dot(det, vec3(0.3333)), 0.8);      // rocher à la couleur du sol : sa texture n'apporte que son grain
    // « Vraies textures » : ses flancs portent sa vraie texture, comme dans le jeu ; seul ce qui est à peu près à plat garde
    // la couleur du sol (herbe, neige ou sable du relief qui le prolonge), sinon les grandes masses feraient des plaques grises
    float rockK = textured ? 1.0 - smoothstep(0.55, 0.85, n.y) : 0.0;
    alb = mix(alb, vCol * det, rockK);
    col = alb * (uSkyCol * (0.40 + 0.20 * n.y) + uSunCol * nl);
    col = col / (1.0 + 0.30 * col) * 1.18;
    if (uBlend > 0.0 && uGOrg.z > 0.0) {
      vec2 inside = min(vWorld.xz - uGExt.xy, uGExt.zw - vWorld.xz);
      float k = uBlend * smoothstep(0.0, 80.0, min(inside.x, inside.y)) * (1.0 - 0.75 * rockK);      // les flancs texturés gardent leur roche
      vec3 g = mapG(vWorld.xz);
      col = mix(col, g * 1.25 * (0.50 + 0.14 * n.y + 0.50 * nl * dot(uSunCol, vec3(0.33))), k);
    }
  } else {
    if (!textured && vBody > 0.5 && uMatAll > 0.5) { det = matDetail(n, fdx, fdy); textured = true; }
    vec3 alb = textured ? vCol * det : uGrain > 0.5 ? vCol * rockGrain(vWorld, n, distance(vWorld, uEye)) : vCol;
    // Eau posée en objet : l'export lui donne trois bleus clairs (plan d'eau, chute, écume) qui juraient avec les lacs du
    // relief, plus sombres. On garde leur ordre de clarté, dans les teintes de WATER_FS (app.js).
    float wl = smoothstep(0.50, 0.66, dot(vCol, vec3(0.2126, 0.7152, 0.0722)));
    if (uWaterSet > 0.5) { alb = mix(vec3(0.105, 0.306, 0.422), vec3(0.21, 0.47, 0.55), wl); wa = uWaterA > 0.5 ? mix(0.88, 0.70, wl) : 1.0; }
    col = alb * mix(uSkyCol * (0.46 + 0.22 * n.y) + uSunCol * nl * 0.95, uSkyCol * (0.60 + 0.14 * n.y) + uSunCol * (0.26 * (0.45 + 0.55 * sh) + 0.30 * nl), uSoft);
    // vue sous le sol : même éclairage de lampe que les parois des grottes, sinon les faces enterrées prennent le bleu du ciel
    if (uCutR > 0.0) col = vCol * det * (0.26 + 0.50 * abs(dot(n, normalize(uEye - vWorld))) + 0.12 * n.y);
    col = col / (1.0 + 0.30 * col) * 1.18;
    if (uWaterSet > 0.5) col = alb * (0.55 + 0.6 * max(uSun.y, 0.0)) * (uSkyCol * 0.5 + uSunCol * 0.5);      // même lumière que WATER_FS
    // carte 2D du jeu : les constructions se fondent vers les teintes de la carte (sans s'y perdre : STRUCT_MAP_TINT),
    // sinon leurs couleurs réalistes jurent avec le dessin
    if (uBlend > 0.0 && uGOrg.z > 0.0 && uCutR <= 0.0) {
      vec2 inside = min(vWorld.xz - uGExt.xy, uGExt.zw - vWorld.xz);
      float k = uBlend * smoothstep(0.0, 80.0, min(inside.x, inside.y)) * (vBody > 0.5 ? 1.0 : uTint);      // corps d'île : c'est le sol de l'île, la carte y a la même force que sur le relief
      if (uGrain > 0.5) k *= smoothstep(0.25, 0.65, n.y);      // îles du ciel : les parois gardent leur roche
      vec3 g = mapG(vWorld.xz);
      col = mix(col, g * 1.25 * (0.50 + 0.14 * n.y + 0.50 * nl * dot(uSunCol, vec3(0.33))), k);
    }
  }
  // coupe horizontale : l'intérieur d'un objet tranché (faces arrière) est peint de la couleur unie de la coupe, il paraît plein
  if (vCross > 1.5) { if (!gl_FrontFacing && inWin()) col = WIN_ROCK; }      // fenêtre du suivi de Link : de même, de la couleur de sa roche coupée
  else if (vCross > 0.5 && !gl_FrontFacing) col = capColor(0.0, uSkyCol, uSunCol, uSun.y) * 0.94;
  // sous de la roche d'île coupée par la fenêtre (voir coverPass) : le corps de l'île paraît plein ; le reste (rochers,
  // racines, objets d'une grotte) n'est plus au soleil, il prend le ton éteint de la grotte au lieu de faire des éclats clairs
  // (l'intérieur d'un objet tranché garde la couleur de la coupe, telle quelle)
  if (inWin() && covered(vWorld)) {
    if (vBody > 0.5) col = WIN_ROCK;
    else if (gl_FrontFacing || vCross < 1.5) col = mix(col, vec3(dot(col, vec3(0.3333))), 0.35) * 0.56;
  }
  float d = distance(vWorld, uEye);
  col = mix(uHaze, col, exp(-d * 0.000014));
  frag = vec4(col, wa);
}`.replace('STRUCT_FADE', STRUCT_FADE.toFixed(2));

// Dessin par lots (extension WEBGL_multi_draw) : un appel de dessin par groupe coûtait plus cher que tout le reste de
// l'image (7 000 appels dans une vue large). Ici tous les exemplaires visibles d'un même modèle partent en un seul dessin,
// et tous les dessins qui partagent leurs textures en un seul appel :
//   - les matrices des objets sont dans une texture (uInst, 3 texels par objet) ;
//   - une seconde texture (uDraw), refaite à chaque image, porte 3 texels par dessin (début de sa liste d'objets, boîte du
//     modèle) puis, à partir de la ligne uListRow, la liste des objets visibles (4 numéros par texel) ;
//   - le shader s'y retrouve avec gl_DrawID et gl_InstanceID.
// Pour que des objets éloignés les uns des autres partagent leurs textures, la teinte de la carte 2D et, pour les rochers
// lointains, la couleur du sol viennent d'une seule image du monde entier (structAtlas) et non plus d'une tuile par groupe.
// « ?lots=0 » dans l'adresse revient au dessin groupe par groupe (comparaison, dépannage).
const STRUCT_TW = 1536;        // largeur des deux textures, multiple de 3 et de 4
const STRUCT_VS_MULTI = STRUCT_VS
  .replace('#version 300 es\nprecision highp float;', '#version 300 es\n#extension GL_ANGLE_multi_draw : require\nprecision highp float;\nprecision highp sampler2D;')
  .replace(/layout\(location = 3\) in vec4 aM0;[^\n]*\nlayout\(location = 4\) in vec4 aM1;\nlayout\(location = 5\) in vec4 aM2;/, 'uniform sampler2D uInst, uDraw;\nuniform int uDrawBase, uListRow;')
  .replace('uniform vec3 uMin, uSize;', '')
  .replace('float fl = uFlat;', 'float fl = texelFetch(uDraw, ivec2(qx, qy), 0).y;')
  .replace('float body = uBody;', 'float body = texelFetch(uDraw, ivec2(qx, qy), 0).z;')
  .replace('vLayer = aLayer;', 'vLayer = texelFetch(uDraw, ivec2(qx, qy), 0).w > 0.5 ? 65535.0 : aLayer;')      // famille sans textures (structNoTex)
  .replace('void main() {', `void main() {
  int q = (uDrawBase + gl_DrawID) * 3, qy = q / ${STRUCT_TW}, qx = q - qy * ${STRUCT_TW};
  int li = int(texelFetch(uDraw, ivec2(qx, qy), 0).x) + gl_InstanceID, lt = li >> 2, ly = lt / ${STRUCT_TW}, lx = lt - ly * ${STRUCT_TW};
  int o = int(texelFetch(uDraw, ivec2(lx, uListRow + ly), 0)[li & 3]) * 3, oy = o / ${STRUCT_TW}, ox = o - oy * ${STRUCT_TW};
  vec3 uMin = texelFetch(uDraw, ivec2(qx + 1, qy), 0).xyz, uSize = texelFetch(uDraw, ivec2(qx + 2, qy), 0).xyz;
  vec4 aM0 = texelFetch(uInst, ivec2(ox, oy), 0), aM1 = texelFetch(uInst, ivec2(ox + 1, oy), 0), aM2 = texelFetch(uInst, ivec2(ox + 2, oy), 0);`);
// Image du monde entier assemblée à partir des 64 tuiles de niveau 3 : kind 'g' = carte 2D du jeu (3 000 px, 5 m par
// pixel), 'c' = couleur du sol (2 048 px utiles, 8 m par pixel, avec la même marge que les tuiles : voir (c * 256 + 2.5) / 260
// dans le shader). Renvoie null tant qu'elle n'est pas prête. Se lit comme une tuile : tex, x0, z0, size.
const structAtlases = new Map();
function structAtlas(kind, dir, has) {
  const id = kind + dir;
  let a = structAtlases.get(id);
  if (a) return a.ready ? a : null;
  const T = kind === 'c' ? 256 : MAP_TS, pad = kind === 'c' ? 20 : 0, side = 8 * T + 2 * pad;
  a = { tex: gl.createTexture(), cTex: null, x0: -W / 2, z0: -W / 2, size: W, ready: false };
  a.cTex = a.tex;
  structAtlases.set(id, a);
  const bind = on => { gl.activeTexture(gl.TEXTURE5); gl.bindTexture(gl.TEXTURE_2D, on ? a.tex : null); if (!on) gl.activeTexture(gl.TEXTURE0); };
  bind(true);
  gl.texStorage2D(gl.TEXTURE_2D, 12, gl.RGBA8, side, side);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  for (const p of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, p, gl.CLAMP_TO_EDGE);
  bind(false);
  const opts = { colorSpaceConversion: 'none', premultiplyAlpha: 'none' }, jobs = [];
  for (let z = 0; z < 8; z++) for (let x = 0; x < 8; x++) {
    if (!has(x, z)) continue;
    const url = kind === 'c' ? dir + 'c/3/' + x + '_' + z + '.png' : dir + '3/' + x + '_' + z + '.jpg';
    jobs.push(fetch(url).then(r => r.ok ? r.blob() : null)
      .then(bl => bl && (kind === 'c' ? createImageBitmap(bl, 2, 2, 256, 256, opts) : createImageBitmap(bl, opts)))
      .then(bmp => { if (!bmp) return; bind(true); gl.texSubImage2D(gl.TEXTURE_2D, 0, pad + x * T, pad + z * T, gl.RGBA, gl.UNSIGNED_BYTE, bmp); bind(false); bmp.close(); })
      .catch(e => console.warn('atlas ' + url + ' :', e)));
  }
  Promise.all(jobs).then(() => { bind(true); gl.generateMipmap(gl.TEXTURE_2D); bind(false); a.ready = true; dirty = true; });
  return null;
}
function structMultiInit() {
  if (structures.multi !== undefined) return structures.multi;
  structures.multi = null;
  try {
    const ext = new URLSearchParams(location.search).get('lots') === '0' ? null : gl.getExtension('WEBGL_multi_draw');
    if (ext) structures.multi = { ext, prog: program(STRUCT_VS_MULTI, STRUCT_FS) };
  } catch (e) { console.warn('dessin par lots indisponible :', e); structures.multi = null; }
  return structures.multi;
}
function structFloatTex(rows, data) {
  const t = gl.createTexture();
  gl.activeTexture(gl.TEXTURE5);
  gl.bindTexture(gl.TEXTURE_2D, t);
  for (const p of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, p, gl.NEAREST);
  for (const p of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, p, gl.CLAMP_TO_EDGE);
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, STRUCT_TW, rows, 0, gl.RGBA, gl.FLOAT, data);
  gl.bindTexture(gl.TEXTURE_2D, null);
  gl.activeTexture(gl.TEXTURE0);
  return t;
}
// Tuile de sol la plus fine déjà chargée qui contient tout un groupe (pour la couleur du sol et la carte 2D).
function structTile(cx, cz, rad) {
  let t = root, L = 0;
  for (;;) {
    const n = 2 << L, size = W / n, x = Math.floor((cx + W / 2) / size), z = Math.floor((cz + W / 2) / size), c = tiles.get(key(L + 1, x, z));
    if (!c || c.state !== 'ready' || cx - rad < c.x0 || cz - rad < c.z0 || cx + rad > c.x0 + size || cz + rad > c.z0 + size) break;
    t = c; L++;
  }
  return t;
}

// « Vraies textures » (case du même nom) : tableau de textures commun à tous les jeux (data/textures/textures.bin, voir
// Atlas dans structures.cs), en BC1, sur les unités STRUCT_TEX_UNIT et la suivante ; et, par jeu, uv.bin (12 octets par
// sommet : u, v, couche). Les deux unités portent toujours un tableau (d'un texel tant que le vrai n'est pas là) : le
// shader a ses deux échantillonneurs même quand la case est décochée.
const STRUCT_TEX_UNIT = 9;
const structTex = { state: 'idle', split: 2048, init: false };
function structTexInit() {
  if (structTex.init) return;
  structTex.init = true;
  for (let a = 0; a < 2; a++) {
    gl.activeTexture(gl.TEXTURE0 + STRUCT_TEX_UNIT + a);
    gl.bindTexture(gl.TEXTURE_2D_ARRAY, gl.createTexture());
    gl.texImage3D(gl.TEXTURE_2D_ARRAY, 0, gl.RGBA8, 1, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([128, 128, 128, 255]));
    gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
  }
  gl.activeTexture(gl.TEXTURE0);
}
async function loadStructTex() {
  if (structTex.state !== 'idle') return;
  structTex.state = 'loading'; texStatus();
  try {
    const ext = gl.getExtension('WEBGL_compressed_texture_s3tc');
    if (!ext) throw new Error('compression BC1 indisponible');
    const r = await fetch('data/textures/textures.bin');
    if (!r.ok) throw new Error('textures.bin ' + r.status);
    const b = await r.arrayBuffer(), h = new Uint32Array(b, 0, 4);
    if (h[0] !== 0x31415854) throw new Error('textures.bin : format inconnu');
    const T = h[1], N = h[2], L = h[3], split = Math.min(2048, gl.getParameter(gl.MAX_ARRAY_TEXTURE_LAYERS));
    let total = 16; for (let l = 0; l < L; l++) total += N * ((T >> l) * (T >> l) / 2);
    if (b.byteLength !== total || N > 2 * split) throw new Error('textures.bin : ' + N + ' textures, fichier incomplet ou trop de couches');
    const an = gl.getExtension('EXT_texture_filter_anisotropic');
    for (let a = 0; a * split < N; a++) {
      const n = Math.min(split, N - a * split);
      gl.activeTexture(gl.TEXTURE0 + STRUCT_TEX_UNIT + a);
      gl.bindTexture(gl.TEXTURE_2D_ARRAY, gl.createTexture());
      gl.texStorage3D(gl.TEXTURE_2D_ARRAY, L, ext.COMPRESSED_RGBA_S3TC_DXT1_EXT, T, T, n);
      let off = 16;
      for (let l = 0; l < L; l++) {
        const s = T >> l, per = s * s / 2;
        gl.compressedTexSubImage3D(gl.TEXTURE_2D_ARRAY, l, 0, 0, 0, s, s, n, ext.COMPRESSED_RGBA_S3TC_DXT1_EXT, new Uint8Array(b, off + a * split * per, n * per));
        off += N * per;
      }
      gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_S, gl.REPEAT); gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_WRAP_T, gl.REPEAT);
      if (an) gl.texParameterf(gl.TEXTURE_2D_ARRAY, an.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(8, gl.getParameter(an.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
    }
    gl.activeTexture(gl.TEXTURE0);
    structTex.split = split; structTex.count = N;
    structTex.state = 'ready';
  } catch (e) {
    structTex.state = 'error';
    gl.activeTexture(gl.TEXTURE0);
    console.warn('textures des modèles :', e);
  }
  texStatus(); dirty = true;
}
async function loadStructUV(set) {
  if (set.uvState) return;
  set.uvState = 'loading'; texStatus();
  try {
    const r = await fetch(set.dir + 'uv.bin');
    if (!r.ok) throw new Error('uv.bin ' + r.status);
    const b = await r.arrayBuffer();
    if (b.byteLength !== set.verts * 12) throw new Error('uv.bin incomplet');
    gl.bindVertexArray(set.vao);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array(b), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(6); gl.vertexAttribPointer(6, 2, gl.FLOAT, false, 12, 0);
    gl.enableVertexAttribArray(7); gl.vertexAttribPointer(7, 1, gl.UNSIGNED_SHORT, false, 12, 8);
    gl.bindVertexArray(null); gl.bindBuffer(gl.ARRAY_BUFFER, null);
    set.uvState = 'ready';
  } catch (e) {
    set.uvState = 'error';
    gl.bindVertexArray(null);
    console.warn('textures ' + set.dir + ' :', e);
  }
  texStatus(); dirty = true;
}
// Vrai quand ce jeu peut être dessiné avec ses textures ; lance au besoin les chargements.
function structTexReady(set) {
  structTexInit();
  if (!structures.tex || !set.hasUV || !(set.tree ? structures.texFam[2] : structures.texFam[0] || structures.texFam[1])) return false;
  if (structTex.state === 'idle') loadStructTex();
  if (!set.uvState) loadStructUV(set);
  return structTex.state === 'ready' && set.uvState === 'ready';
}
// Familles, pour choisir à quoi s'appliquent « Modèles détaillés » et « Vraies textures » (structures.hdFam, texFam) :
// 0 = constructions, 1 = rochers, 2 = arbres. Les arbres ont leurs propres jeux (set.tree) : la case joue sur le jeu entier.
// Constructions et rochers partagent leurs jeux : le choix se fait modèle par modèle (set.mfam).
const structFam = kind => kind === 4 ? 2 : kind === 1 || kind === 2 || kind === 6 ? 1 : 0;
// Par famille, vrai si elle doit rester sans textures dans ce jeu texturé ; null quand il n'y a rien à retirer.
function structNoTex(set) {
  const f = structures.texFam;
  return structures.tex && !set.tree && !set.water && !(f[0] && f[1]) ? [!f[0], !f[1], false] : null;
}
// Par famille, vrai si elle doit garder le modèle léger (le palier, voir structLevel) dans ce jeu détaillé.
function structLite(set) {
  const f = structures.hdFam;
  return set.isHd && !set.tree && !set.water && !(f[0] && f[1]) ? [!f[0], !f[1], false] : null;
}
function structTexUniforms(P, set) {
  gl.uniform1f(P.u.uTexOn, structTexReady(set) ? 1 : 0); gl.uniform1f(P.u.uTexSplit, structTex.split);
  gl.uniform1i(P.u.uTexA, STRUCT_TEX_UNIT); gl.uniform1i(P.u.uTexB, STRUCT_TEX_UNIT + 1);
  // grain des textures de sol pour ce qui n'a pas de texture à lui (matDetail) : le tableau du sol texturé, unité 17
  const mat = typeof groundTex === 'function' && groundTex() && ground.state === 2;
  gl.uniform1i(P.u.uMat, 17); gl.uniform1f(P.u.uMatAll, mat ? 1 : 0);
  if (ground.tex || ground.blank) { const au = gl.getParameter(gl.ACTIVE_TEXTURE); gl.activeTexture(gl.TEXTURE17); gl.bindTexture(gl.TEXTURE_2D_ARRAY, ground.tex || ground.blank); gl.activeTexture(au); }
}
// État des textures, à côté de leur case : rien quand tout est prêt.
function texStatus() {
  const el = document.getElementById('texState');
  if (!el) return;
  const sets = []; for (const s of STRUCT_SETS) { sets.push(s); if (s.hd) sets.push(s.hd); }
  el.textContent = !structures.tex ? '' : structTex.state === 'error' ? t('absentes') : structTex.state === 'loading' || sets.some(s => s.uvState === 'loading') ? t('chargement…')
    : sets.some(s => s.uvState === 'error') ? t('incomplètes') : '';
}
const structures = { multi: undefined, on: true, rocks: true, trees: true, hd: false, tex: false, hdFam: [true, true, true, true], texFam: [true, true, true, true], hdPx: HD_FULL_PX, hTex: null, prog: null, drawn: 0, over: STRUCT_OVER, overPx: 1.5, overCull: false };

function structStatus(text) {
  const el = document.getElementById('structState');
  if (el) el.textContent = text;
}

// Nombre d'objets des jeux chargés, pour le panneau.
function structCount() {
  let n = 0;
  for (const s of STRUCT_SETS) if (s.state === 'ready' && !s.tree && !s.water) n += s.objects;
  return STRUCT_SETS.some(s => s.state === 'loading' && !s.tree && !s.water) ? t('chargement…') : n ? n.toLocaleString(LOCALE) + t(' objets') : t('indisponibles');
}

async function loadStructures(structures) {            // structures : un jeu de STRUCT_SETS
  const STRUCT_DATA = structures.dir, set = structures;
  if (set.state !== 'idle') return;
  set.state = 'loading';
  if (set.isHd) hdStatus(); else if (!set.tree && !set.water && structBoxOn()) structStatus(t('chargement…'));
  try {
    const r = await fetch(STRUCT_DATA + 'structures.json');
    if (!r.ok) throw new Error('structures.json ' + r.status);
    const J = await r.json();
    const [mb, ib] = await Promise.all([STRUCT_DATA + 'modeles.bin', STRUCT_DATA + 'instances.bin'].map(async u => {
      const q = await fetch(u);
      if (!q.ok) throw new Error(u + ' ' + q.status);
      return q.arrayBuffer();
    }));
    const vBytes = J.sommets * 12;
    if (mb.byteLength !== vBytes + J.indices * 4 || ib.byteLength !== J.objets * 48) throw new Error('fichiers incomplets');
    // les indices sont relatifs à chaque modèle : on les rend absolus pour n'avoir qu'un seul tableau de sommets
    const idx = new Uint32Array(mb, vBytes, J.indices);
    for (const m of J.modeles) { const v0 = m[1], end = m[3] + m[4] + (m[12] || 0) + (m[13] || 0) + (set.water ? 0 : m[14] || 0); for (let i = m[3]; i < end; i++) idx[i] += v0; }

    const vao = gl.createVertexArray();
    gl.bindVertexArray(vao);
    const vbo = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, vbo);
    gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array(mb, 0, vBytes), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.UNSIGNED_SHORT, true, 12, 0);
    gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 3, gl.BYTE, true, 12, 6);
    gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 3, gl.UNSIGNED_BYTE, true, 12, 9);
    const ebo = gl.createBuffer();
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ebo);
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, idx, gl.STATIC_DRAW);
    if (structMultiInit()) {
      // dessin par lots : matrices dans une texture, tableaux des lots remplis à chaque image (voir drawStructSetMulti)
      const G = J.groupes.length, rows = Math.max(1, Math.ceil(J.objets / (STRUCT_TW / 3))), data = new Float32Array(rows * STRUCT_TW * 4);
      data.set(new Float32Array(ib));
      gl.bindVertexArray(null);
      set.instTex = structFloatTex(rows, data);
      const M2 = J.modeles.length * 4;
      set.recRows = Math.max(1, Math.ceil(G * 3 / STRUCT_TW)); set.listRows = Math.max(1, Math.ceil(J.objets / 4 / STRUCT_TW));
      set.table = new Float32Array(set.recRows * STRUCT_TW * 4); set.ilist = new Float32Array(set.listRows * STRUCT_TW * 4);
      set.tableTex = structFloatTex(set.recRows + set.listRows, null);
      set.counts = new Int32Array(G); set.offsets = new Int32Array(G); set.icounts = new Int32Array(G);
      set.kStamp = new Int32Array(M2); set.kCnt = new Int32Array(M2); set.kPos = new Int32Array(M2); set.stampNo = 0; set.keys = [];
      set.tcache = new Array(G).fill(null); set.tcEpoch = -1; set.buckets = []; set.bmap = new Map();
      set.multi = true;
    } else {
      structures.inst = gl.createBuffer();
      gl.bindBuffer(gl.ARRAY_BUFFER, structures.inst);
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(ib), gl.STATIC_DRAW);
      for (let a = 3; a < 6; a++) { gl.enableVertexAttribArray(a); gl.vertexAttribDivisor(a, 1); }
    }
    gl.bindVertexArray(null);
    structures.vao = vao;
    set.verts = J.sommets; set.hasUV = !!J.uv;
    structures.models = J.modeles;
    // dans le ciel, pas de sol sous les rochers : ils gardent leurs propres couleurs
    structures.natural = J.modeles.map(m => !set.sky && STRUCT_NATURAL.test(m[0]) && !/Cave|Tunnel|Hole/.test(m[0]));
    structures.body = set.sky && !set.tree && !set.water ? J.modeles.map(m => structBody(m[0])) : null;
    structures.groups = J.groupes;
    // par groupe : 0 = construction ; 1 = rocher naturel à la couleur du sol ; 2 = rocher du volcan, à ses propres couleurs
    // (1 et 2 sont masqués dans la vue sous le sol) ; 3 = support invisible, jamais dessiné ; 6 = roche où l'on entre :
    // entrée de grotte (CaveEntrance_*, un grand morceau de montagne refait par le jeu autour d'une grotte, jusqu'à
    // 700 m de rayon, qui remplace le relief) ou rocher naturel à tunnel, à trou ou à grotte. Elle se montre et se cache
    // comme une construction (elle reste dans la vue sous le sol, où l'on passe dedans) mais prend la couleur du sol
    // comme un rocher : peinte de la couleur de son matériau (gris), elle tranchait sur le relief qu'elle prolonge,
    // d'où des raccords « déchirés ».
    structures.skip = new Uint8Array(J.groupes.length);
    let hidden = 0;
    J.groupes.forEach((g, i) => {
      const name = J.modeles[g[0]][0];
      if (STRUCT_JUNK.test(name)) { structures.skip[i] = 3; hidden += g[2]; }
      else if (!set.sky && !set.deep && (/^CaveEntrance_/.test(name) || (STRUCT_NATURAL.test(name) && /Cave|Tunnel|Hole/.test(name) && !(/DeathMt/.test(name) && Math.hypot(g[3] - STRUCT_VOLCANO[0], g[5] - STRUCT_VOLCANO[1]) < STRUCT_VOLCANO[2])))) structures.skip[i] = 6;
      else if (structures.natural[g[0]]) structures.skip[i] = /DeathMt/.test(name) && Math.hypot(g[3] - STRUCT_VOLCANO[0], g[5] - STRUCT_VOLCANO[1]) < STRUCT_VOLCANO[2] ? 2 : 1;
    });
    if (set.tree) structures.skip.fill(4);      // 4 = arbre
    structures.mfam = new Uint8Array(J.modeles.length);      // famille de chaque modèle (structFam)
    // (dans le ciel et les Profondeurs, où les rochers gardent leurs propres couleurs, la famille se lit dans le nom ; les corps d'île sont de la roche)
    J.groupes.forEach((g, i) => {
      const k = structures.skip[i], name = J.modeles[g[0]][0];
      if (k !== 3) structures.mfam[g[0]] = set.tree ? 2 : set.water ? 0 : structFam(k) || (STRUCT_NATURAL.test(name) || (structures.body && structures.body[g[0]]) ? 1 : 0);
    });
    if (set.water) structures.skip.fill(5);     // 5 = eau
    structures.objects = J.objets - hidden;
    structures.state = 'ready';
  } catch (e) {
    structures.state = 'error';
    console.warn('structures ' + STRUCT_DATA + ' :', e);
  }
  if (set.isHd) hdStatus(); else if (structBoxOn()) structStatus(structCount());
  dirty = true;
}
// État des modèles détaillés, à côté de leur case : rien quand tout est prêt.
function hdStatus() {
  const el = document.getElementById('hdState');
  if (!el) return;
  const tw = STRUCT_SETS.filter(s => s.hd).map(s => s.hd), asked = tw.filter(s => s.state !== 'idle');
  el.textContent = !structures.hd ? '' : asked.some(s => s.state === 'loading') ? t('chargement…')
    : asked.length && asked.every(s => s.state === 'error') ? t('absents') : asked.some(s => s.state === 'error') ? t('incomplets') : '';
}
const structBoxOn = () => { const b = document.getElementById('structures'); return !b || b.checked; };

// Appelé par render() après le relief et avant l'eau. S : état du soleil ; deep : les objets des Profondeurs (vue « Tout »),
// dessinés pendant que leur relief est en place, les autres sinon.
// mode : rien = tout, opaque ; 'solid' = tout sauf l'eau posée en objet ; 'water' = elle seule, translucide (l'appelant
// active le mélange et coupe l'écriture de profondeur).
function drawStructures(S, deep, mode) {
  structures.waterA = mode === 'water';
  if (structures.frame !== frameNo) { structures.frame = frameNo; structures.drawn = 0; structures.draws = 0; }
  for (const set of STRUCT_SETS) {
    if (set.deep !== !!deep || !(set.tree ? structures.trees : set.water || structures.on || structures.rocks)) continue;
    if (mode && (mode === 'water') !== set.water) continue;
    if (set.sky && skyHidden()) continue;      // coupe descendue à la Surface : plus rien du ciel
    if (blur.pass && (set.sky ? 2 : 1) !== blur.pass) continue;      // flou sous le ciel : le sol d'abord, les îles ensuite
    let use = set;
    if (structures.hd && set.hd && (set.tree ? structures.hdFam[2] : structures.hdFam[0] || structures.hdFam[1])) {      // modèles détaillés : à la place du jeu léger dès qu'ils sont chargés
      if (set.hd.state === 'idle') loadStructures(set.hd);
      if (set.hd.state === 'ready') use = set.hd;
    }
    if (use === set && set.state === 'idle') loadStructures(set);
    if (use.state === 'ready') drawStructSet(use, S);
  }
}

function drawStructSet(set, S) {
  if (set.multi) return drawStructSetMulti(set, S);
  if (!structures.prog) structures.prog = program(STRUCT_VS, STRUCT_FS);
  const P = structures.prog, eye = V.eye;
  gl.useProgram(P.p);
  gl.bindVertexArray(set.vao);
  gl.bindBuffer(gl.ARRAY_BUFFER, set.inst);
  gl.enable(gl.DEPTH_TEST);
  if (structures.waterA) { gl.depthMask(false); gl.enable(gl.BLEND); gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA); } else { gl.depthMask(true); gl.disable(gl.BLEND); }
  // beaucoup de pièces du jeu sont à double face ; sous le sol on ne garde que les faces avant, sinon le dessous des gros rochers cache les grottes
  // (les Profondeurs de la vue « Tout » ne sont jamais percées : elles sont ce qu'on regarde au fond)
  const cutR = under.on && !set.deep ? Math.max(8, cam.dist * 0.3) : 0;
  if (cutR) gl.enable(gl.CULL_FACE); else gl.disable(gl.CULL_FACE);
  gl.uniform3fv(P.u.uCutO, eye); gl.uniform4f(P.u.uCutD, V.f[0], V.f[1], V.f[2], cam.dist * 0.85); gl.uniform1f(P.u.uCutR, cutR);
  gl.uniform1i(P.u.uH, 3);
  if (cutR) cutGround(P, cutR);
  gl.uniformMatrix4fv(P.u.uVP, false, V.vp); gl.uniform1f(P.u.uYOff, set.y);
  gl.uniform3fv(P.u.uSun, S.dir); gl.uniform3fv(P.u.uSunCol, S.sun); gl.uniform3fv(P.u.uSkyCol, S.sky);
  gl.uniform3fv(P.u.uHaze, S.haze); gl.uniform3fv(P.u.uEye, eye); setClip(P); structTexUniforms(P, set);
  gl.uniform1i(P.u.uC, 1); gl.uniform1i(P.u.uG, 2); gl.uniform4fv(P.u.uGExt, MAP_EXT);
  gl.uniform1f(P.u.uGround, 0); gl.uniform1f(P.u.uBlend, 0); gl.uniform3f(P.u.uGOrg, 0, 0, 0); gl.uniform1f(P.u.uTint, STRUCT_MAP_TINT); gl.uniform1f(P.u.uSoft, set.tree || set.water ? 1 : 0); gl.uniform1f(P.u.uWaterSet, set.water ? 1 : 0); gl.uniform1f(P.u.uWaterA, structures.waterA ? 1 : 0); gl.uniform1f(P.u.uGrain, set.sky && !set.tree && !set.water ? 1 : 0);
  gl.uniform1i(P.u.uGC, SKYCLIP_UNIT); gl.uniform4fv(P.u.uGCExt, set.sky ? skyClip.ext : NO_WIN);
  let last = -1, drawn = 0, ground = 0, lastTile = null, lastMap = null;
  const now = performance.now(), blend = (set.sky && !SKY_MAP) || set.water ? 0 : ui.blend;      // îles du ciel : elles ont leur propre carte 2D (skyMapTile)
  const groups = set.groups, skip = set.skip;
  const minPx = (set.tree ? TREE_MIN_PX : STRUCT_MIN_PX) * (set.sky ? 1 : blur.lod);
  const noTex = structNoTex(set), lite = structLite(set), mfam = set.mfam, texBase = structTexReady(set) ? 1 : 0;
  let texNow = texBase;
  for (let i = 0; i < groups.length; i++) {
    const raw = skip[i], kind = raw === 6 ? 0 : raw, gnd = raw === 1 || (raw === 6 && !cutR);      // gnd : à la couleur du sol
    if (structures.bodyOnly && !(set.body && set.body[groups[i][0]])) continue;      // image de la roche coupée (coverPass) : les corps d'île seulement
    if (kind === 5 ? false : kind === 4 ? !structures.trees : kind === 3 || (kind ? cutR || (kind === 1 && !structures.rocks) || (kind === 2 && !structures.on) : !structures.on)) continue;
    const g = groups[i];
    const cx = g[3], cy = g[4] + set.y, cz = g[5], rad = g[6];
    const d = Math.max(1, Math.hypot(cx - eye[0], cy - eye[1], cz - eye[2]) - rad);
    if (g[7] / d * V.pxScale < minPx) continue;
    if (!boxVisible(cx - rad, cy - rad, cz - rad, cx + rad, cy + rad, cz + rad)) continue;
    const m = set.models[g[0]];
    if (g[0] !== last) {
      last = g[0]; gl.uniform3f(P.u.uMin, m[5], m[6], m[7]); gl.uniform3f(P.u.uSize, m[8], m[9], m[10]);
      gl.uniform1f(P.u.uBody, set.body && set.body[g[0]] ? 1 : 0);
    }
    if ((gnd ? 1 : 0) !== ground) { ground = gnd ? 1 : 0; gl.uniform1f(P.u.uGround, ground); }
    if (set.sky) {
      if (blend > 0 && !cutR) {
        const mt = skyMapTile(cx, cz, rad, d, now);
        if (mt !== lastMap || !mt) {
          lastMap = mt;
          if (mt) { gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, mt.tex); gl.uniform3f(P.u.uGOrg, mt.x0, mt.z0, mt.size); }
          else gl.uniform3f(P.u.uGOrg, 0, 0, 0);
          gl.uniform1f(P.u.uBlend, mt ? blend : 0);
        }
      }
    } else if (ground || (blend > 0 && !cutR)) {
      // tuile de sol la plus fine déjà chargée qui contient tout le groupe, et tuile de carte 2D correspondante
      let t = root, L = 0, tx = 0, tz = 0;
      for (;;) {
        const n = 2 << L, size = W / n, x = Math.floor((cx + W / 2) / size), z = Math.floor((cz + W / 2) / size), c = tiles.get(key(L + 1, x, z));
        if (!c || c.state !== 'ready' || cx - rad < c.x0 || cz - rad < c.z0 || cx + rad > c.x0 + size || cz + rad > c.z0 + size) break;
        t = c; L++; tx = x; tz = z;
      }
      if (t !== lastTile) {
        lastTile = t; t.used = frameNo;
        gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, t.cTex);
        gl.uniform3f(P.u.uCOrg, t.x0, t.z0, t.size);
        const mt = blend > 0 && mapTileFor(L, tx, tz, d, now) ? mapPick.cur : null;
        if (mt !== lastMap || !mt) {
          lastMap = mt;
          if (mt) { gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, mt.tex); gl.uniform3f(P.u.uGOrg, mt.x0, mt.z0, mt.size); }
          else gl.uniform3f(P.u.uGOrg, 0, 0, 0);
          gl.uniform1f(P.u.uBlend, mt ? blend : 0);
        }
      }
    }
    const o = g[1] * 48;
    gl.vertexAttribPointer(3, 4, gl.FLOAT, false, 48, o);
    gl.vertexAttribPointer(4, 4, gl.FLOAT, false, 48, o + 16);
    gl.vertexAttribPointer(5, 4, gl.FLOAT, false, 48, o + 32);
    let lv = structLevel(m, g[7] / d * V.pxScale, set, set.sky ? 1 : blur.lod);
    if (lite && !lv && m[14] && lite[mfam[g[0]]]) lv = 3;
    const tOn = noTex && noTex[mfam[g[0]]] ? 0 : texBase;
    if (tOn !== texNow) { texNow = tOn; gl.uniform1f(P.u.uTexOn, tOn); }
    gl.uniform1f(P.u.uFlat, set.water ? (m[14] ? 2 : 0) : lv && lv !== 3 && !gnd && !set.tree ? 1 : 0);
    if (lv === 3) gl.drawElementsInstanced(gl.TRIANGLES, m[14], gl.UNSIGNED_INT, (m[3] + m[4] + m[12] + m[13]) * 4, g[2]);
    else if (lv === 1) gl.drawElementsInstanced(gl.TRIANGLES, m[12], gl.UNSIGNED_INT, (m[3] + m[4]) * 4, g[2]);
    else if (lv) gl.drawElementsInstanced(gl.TRIANGLES, m[13], gl.UNSIGNED_INT, (m[3] + m[4] + m[12]) * 4, g[2]);
    else gl.drawElementsInstanced(gl.TRIANGLES, m[4], gl.UNSIGNED_INT, m[3] * 4, g[2]);
    drawn += g[2];
  }
  structures.drawn += drawn;
  gl.bindVertexArray(null);
  gl.enable(gl.CULL_FACE);
}

// Même dessin que drawStructSet, par lots (voir STRUCT_VS_MULTI). Trois sortes de lots : les constructions et les arbres
// (teinte de la carte 2D prise dans l'image du monde), les rochers lointains (couleur du sol et carte 2D prises dans les
// images du monde), les rochers proches (un lot par tuile de sol, pour garder la finesse des couleurs).
const STRUCT_FAR_PX = 3.5;     // un rocher passe à l'image du monde quand un de ses pixels y couvre moins que cela à l'écran
// structures.overPx : la repasse des rochers devant le sol n'est faite que là où son avance fait au moins cela à l'écran
// Version d'un modèle selon son rayon à l'écran : 0 complète, 1 lointaine, 2 moyenne (les arbres n'ont que la lointaine).
// Modèles détaillés (set.isHd) : 3 = palier, le niveau 1 du jeu (le modèle complet du jeu léger), tant que l'objet fait moins
// de HD_FULL_PX de rayon à l'écran ; le niveau 0 du jeu ne sert que de plus près, là où il se voit. Ainsi la vue d'ensemble
// coûte autant qu'avec le jeu léger.
function structLevel(m, size, set, k) {
  if (structures.full) return 0;
  if (set.tree) return m[12] && size < TREE_FAR_PX * k ? 1 : 0;
  return m[12] && size < STRUCT_LOW_PX * k ? 1 : m[13] && size < STRUCT_MID_PX * k ? 2 : set.isHd && m[14] && size < structures.hdPx * k ? 3 : 0;
}

function drawStructSetMulti(set, S) {
  const M = structures.multi, P = M.prog, eye = V.eye;
  gl.useProgram(P.p);
  gl.bindVertexArray(set.vao);
  gl.enable(gl.DEPTH_TEST);
  if (structures.waterA) { gl.depthMask(false); gl.enable(gl.BLEND); gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA); } else { gl.depthMask(true); gl.disable(gl.BLEND); }
  const cutR = under.on && !set.deep ? Math.max(8, cam.dist * 0.3) : 0;
  if (cutR) gl.enable(gl.CULL_FACE); else gl.disable(gl.CULL_FACE);
  gl.uniform3fv(P.u.uCutO, eye); gl.uniform4f(P.u.uCutD, V.f[0], V.f[1], V.f[2], cam.dist * 0.85); gl.uniform1f(P.u.uCutR, cutR);
  gl.uniform1i(P.u.uH, 3);
  if (cutR) cutGround(P, cutR);
  gl.uniformMatrix4fv(P.u.uVP, false, V.vp); gl.uniform1f(P.u.uYOff, set.y);
  gl.uniform3fv(P.u.uSun, S.dir); gl.uniform3fv(P.u.uSunCol, S.sun); gl.uniform3fv(P.u.uSkyCol, S.sky);
  gl.uniform3fv(P.u.uHaze, S.haze); gl.uniform3fv(P.u.uEye, eye); setClip(P); structTexUniforms(P, set);
  gl.uniform1i(P.u.uC, 1); gl.uniform1i(P.u.uG, 2); gl.uniform4fv(P.u.uGExt, MAP_EXT);
  gl.uniform1f(P.u.uTint, STRUCT_MAP_TINT); gl.uniform1f(P.u.uSoft, set.tree || set.water ? 1 : 0); gl.uniform1f(P.u.uWaterSet, set.water ? 1 : 0); gl.uniform1f(P.u.uWaterA, structures.waterA ? 1 : 0); gl.uniform1f(P.u.uGrain, set.sky && !set.tree && !set.water ? 1 : 0);
  gl.uniform1i(P.u.uGC, SKYCLIP_UNIT); gl.uniform4fv(P.u.uGCExt, set.sky ? skyClip.ext : NO_WIN);
  gl.uniform1i(P.u.uInst, 4); gl.uniform1i(P.u.uDraw, 5); gl.uniform1i(P.u.uListRow, set.recRows);
  const now = performance.now(), blend = (set.sky && !SKY_MAP) || set.water ? 0 : ui.blend;
  const groups = set.groups, skip = set.skip, models = set.models, px = V.pxScale;
  const lodK = set.sky ? 1 : blur.lod, minPx = (set.tree ? TREE_MIN_PX : STRUCT_MIN_PX) * lodK;
  // images du monde : carte 2D (îles : celle du ciel) et couleur du sol
  const mapDir = set.sky ? (SKY_MAP ? SKY_MAP.dir : null) : GMAP.dir;
  const mapAtlas = blend > 0 && mapDir ? structAtlas('g', mapDir, (x, z) => mapExists(3, x, z)) : null;
  const colAtlas = set.sky ? null : structAtlas('c', TER.data, (x, z) => index.has(key(3, x, z)));
  const tint = blend > 0 && !cutR ? mapAtlas : null;
  const farD = colAtlas && (blend <= 0 || mapAtlas) ? W / 8 / 256 * px / STRUCT_FAR_PX : Infinity;      // au-delà, les rochers lisent les images du monde
  const pits = set.deep ? pitClip.n : 0, pb = pitClip.boxes;
  if (set.tcEpoch !== tileEpoch) { set.tcache.fill(null); set.tcEpoch = tileEpoch; }
  const tcache = set.tcache, buckets = set.buckets, bmap = set.bmap;
  buckets.length = 0; bmap.clear();
  let flat = null, far = null, drawn = 0;
  const noTex = structNoTex(set), lite = structLite(set), mfam = set.mfam;
  // 1. groupes visibles, rangés par lot
  for (let i = 0; i < groups.length; i++) {
    const raw = skip[i], kind = raw === 6 ? 0 : raw, gnd = raw === 1 || (raw === 6 && !cutR);      // gnd : à la couleur du sol
    if (structures.bodyOnly && !(set.body && set.body[groups[i][0]])) continue;      // image de la roche coupée (coverPass) : les corps d'île seulement
    if (kind === 5 ? false : kind === 4 ? !structures.trees : kind === 3 || (kind ? cutR || (kind === 1 && !structures.rocks) || (kind === 2 && !structures.on) : !structures.on)) continue;
    const g = groups[i];
    const cx = g[3], cy = g[4] + set.y, cz = g[5], rad = g[6];
    const ex = cx - eye[0], ey = cy - eye[1], ez = cz - eye[2];      // (Math.hypot est plusieurs fois plus lent, et cette boucle passe sur tous les groupes à chaque image)
    const d = Math.max(1, Math.sqrt(ex * ex + ey * ey + ez * ez) - rad);
    const size = g[7] / d * px;
    if (size < minPx) continue;
    if (pits) {      // Profondeurs vues par un abîme : rien à dessiner ailleurs
      let inside = false;
      for (let q = 0; q < pits * 4 && !inside; q += 4) inside = cx + rad > pb[q] && cz + rad > pb[q + 1] && cx - rad < pb[q + 2] && cz - rad < pb[q + 3];
      if (!inside) continue;
    }
    if (!boxVisible(cx - rad, cy - rad, cz - rad, cx + rad, cy + rad, cz + rad)) continue;
    let b;
    if (!gnd) b = flat || (flat = { tile: null, gnd: 0, d, list: [], first: 0, n: 0 });
    else if (d > farD) { if (!far) far = { tile: null, gnd: 1, d, list: [], first: 0, n: 0 }; else if (d < far.d) far.d = d; b = far; }
    else {
      const tile = tcache[i] || (tcache[i] = structTile(cx, cz, rad));
      b = bmap.get(tile);
      if (!b) { b = { tile, gnd: 1, d, list: [], first: 0, n: 0 }; bmap.set(tile, b); buckets.push(b); }
      else if (d < b.d) b.d = d;
    }
    let lv = structLevel(models[g[0]], size, set, lodK);
    if (lite && !lv && models[g[0]][14] && lite[mfam[g[0]]]) lv = 3;      // famille sans modèles détaillés : le modèle du jeu léger
    b.list.push(i, lv);
    drawn += g[2];
  }
  structures.drawn += drawn;
  if (flat) buckets.push(flat);
  if (far) buckets.push(far);
  if (buckets.length) {
    // 2. un dessin par modèle dans chaque lot : nombre d'objets, puis leur liste
    const tb = set.table, il = set.ilist, counts = set.counts, offsets = set.offsets, ic = set.icounts;
    const kStamp = set.kStamp, kCnt = set.kCnt, kPos = set.kPos, ks = set.keys;
    let n = 0, lp = 0;
    for (const b of buckets) {
      b.first = n;
      const l = b.list, st = ++set.stampNo;
      ks.length = 0;
      for (let q = 0; q < l.length; q += 2) {
        const g = groups[l[q]], k = g[0] * 4 + l[q + 1];
        if (kStamp[k] !== st) { kStamp[k] = st; kCnt[k] = 0; ks.push(k); }
        kCnt[k] += g[2];
      }
      for (let j = 0; j < ks.length; j++) {
        const k = ks[j], m = models[k >> 2], low = k & 3;
        counts[n] = low === 1 ? m[12] : low === 2 ? m[13] : low ? m[14] : m[4]; offsets[n] = (low === 1 ? m[3] + m[4] : low === 2 ? m[3] + m[4] + m[12] : low ? m[3] + m[4] + m[12] + m[13] : m[3]) * 4; ic[n] = kCnt[k];
        const o = n * 12;
        tb[o] = lp; tb[o + 3] = noTex && noTex[mfam[k >> 2]] ? 1 : 0; tb[o + 2] = set.body && set.body[k >> 2] ? 1 : 0; tb[o + 1] = set.water ? (m[14] ? 2 : 0) : low && low !== 3 && !b.gnd && !set.tree ? 1 : 0; tb[o + 4] = m[5]; tb[o + 5] = m[6]; tb[o + 6] = m[7]; tb[o + 8] = m[8]; tb[o + 9] = m[9]; tb[o + 10] = m[10];
        kPos[k] = lp; lp += kCnt[k]; n++;
      }
      for (let q = 0; q < l.length; q += 2) {
        const g = groups[l[q]], k = g[0] * 4 + l[q + 1], f = g[1], c = g[2];
        let p = kPos[k];
        for (let j = 0; j < c; j++) il[p++] = f + j;
        kPos[k] = p;
      }
      b.n = n - b.first;
    }
    structures.draws += n;
    gl.activeTexture(gl.TEXTURE4); gl.bindTexture(gl.TEXTURE_2D, set.instTex);
    gl.activeTexture(gl.TEXTURE5); gl.bindTexture(gl.TEXTURE_2D, set.tableTex);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, STRUCT_TW, Math.ceil(n * 3 / STRUCT_TW), gl.RGBA, gl.FLOAT, tb, 0);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, set.recRows, STRUCT_TW, Math.ceil(lp / 4 / STRUCT_TW), gl.RGBA, gl.FLOAT, il, 0);
    // 3. un appel par lot
    const call = b => {
      let cT = null, gT = null;
      if (b.tile) {
        const info = b.tile.info;
        cT = b.tile; cT.used = frameNo;
        gT = blend > 0 && mapTileFor(info.L, info.x, info.z, b.d, now) ? mapPick.cur : null;
      } else if (b.gnd) { cT = colAtlas; gT = blend > 0 ? mapAtlas : null; }
      else gT = tint;
      if (cT) { gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, cT.cTex); gl.uniform3f(P.u.uCOrg, cT.x0, cT.z0, cT.size); }
      if (gT) { gl.activeTexture(gl.TEXTURE2); gl.bindTexture(gl.TEXTURE_2D, gT.tex); gl.uniform3f(P.u.uGOrg, gT.x0, gT.z0, gT.size); }
      else gl.uniform3f(P.u.uGOrg, 0, 0, 0);
      gl.uniform1f(P.u.uBlend, gT ? blend : 0);
      gl.uniform1f(P.u.uGround, b.gnd);
      gl.uniform1i(P.u.uDrawBase, b.first);
      M.ext.multiDrawElementsInstancedWEBGL(gl.TRIANGLES, counts, b.first, gl.UNSIGNED_INT, offsets, b.first, ic, b.first, b.n);
    };
    const rocks = !cutR && !set.sky && structures.over > 0 ? buckets.filter(b => b.gnd) : [];
    if (rocks.length) {
      // rochers d'abord : le bit 0x80 du pochoir note où l'un d'eux est devant le relief. Puis la repasse (voir STRUCT_OVER),
      // seulement là où le relief est devant et sans toucher à la profondeur ; enfin le reste, sur des profondeurs exactes.
      const capped = gl.isEnabled(gl.STENCIL_TEST);      // fenêtre du suivi de Link ouverte : rien sur sa coupe (pochoir à 1, voir underCap)
      gl.enable(gl.STENCIL_TEST); gl.stencilMask(0x80); gl.stencilOp(gl.KEEP, gl.KEEP, gl.REPLACE);
      if (capped) gl.stencilFunc(gl.EQUAL, 0x80, 0x01); else gl.stencilFunc(gl.ALWAYS, 0x80, 0xFF);
      rocks.forEach(call);
      gl.stencilOp(gl.KEEP, gl.KEEP, gl.KEEP); gl.stencilFunc(gl.EQUAL, 0, capped ? 0x81 : 0x80);
      gl.depthMask(false); gl.uniform1f(P.u.uOver, structures.over);
      if (structures.overCull) gl.enable(gl.CULL_FACE);
      // la repasse cache des déchirures de quelques mètres : de loin elles font moins de structures.overPx pixels à l'écran, et
      // redessiner tous les rochers pour elles coûtait 1,7 million de triangles par image en vue d'ensemble
      for (const b of rocks) if (structures.over / b.d * px >= structures.overPx) call(b);
      gl.disable(gl.CULL_FACE);
      gl.uniform1f(P.u.uOver, 0); gl.depthMask(true);
      gl.clear(gl.STENCIL_BUFFER_BIT); gl.stencilMask(0xFF);      // seul le bit 0x80 est effacé
      if (capped) gl.stencilFunc(gl.EQUAL, 0, 0xFF); else gl.disable(gl.STENCIL_TEST);
      for (const b of buckets) if (!b.gnd) call(b);
    } else buckets.forEach(call);
    gl.activeTexture(gl.TEXTURE0);
  }
  gl.bindVertexArray(null);
  gl.enable(gl.CULL_FACE);
}

// Vue sous le sol : altitude du relief sur une grille carrée qui couvre la percée, pour que le shader sache ce qui dépasse du sol.
const CUT_GRID = 64;
function cutGround(P, cutR) {
  const eye = V.eye, len = cam.dist + cutR, n = CUT_GRID;
  const ax = eye[0], az = eye[2], bx = ax + V.f[0] * len, bz = az + V.f[2] * len;
  const side = Math.max(Math.abs(bx - ax), Math.abs(bz - az)) + cutR * 2.5;
  const x0 = (ax + bx - side) / 2, z0 = (az + bz - side) / 2, step = side / (n - 1);
  const h = cutGround.data || (cutGround.data = new Float32Array(n * n));
  for (let j = 0, k = 0; j < n; j++) for (let i = 0; i < n; i++) h[k++] = surf(groundHeight(x0 + i * step, z0 + j * step) * ui.exag);
  gl.activeTexture(gl.TEXTURE3);
  if (!structures.hTex) {
    structures.hTex = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, structures.hTex);
    for (const p of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, p, gl.NEAREST);
    for (const p of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, p, gl.CLAMP_TO_EDGE);
  } else gl.bindTexture(gl.TEXTURE_2D, structures.hTex);
  gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.R32F, n, n, 0, gl.RED, gl.FLOAT, h);
  gl.activeTexture(gl.TEXTURE0);
  gl.uniform4f(P.u.uHExt, x0, z0, 1 / side, n);
  gl.uniform1f(P.u.uCutFull, len);
  gl.uniform1f(P.u.uHMargin, Math.max(2, cam.dist * 0.04));
}

(function () {
  const rocks = document.getElementById('rocks');
  if (rocks) {
    let was = null;
    try { was = localStorage.getItem('carte3d.rochers'); } catch (e) { /* stockage indisponible */ }
    if (was === '0') rocks.checked = false;
    structures.rocks = rocks.checked;
    rocks.addEventListener('change', () => {
      structures.rocks = rocks.checked;
      try { localStorage.setItem('carte3d.rochers', rocks.checked ? '1' : '0'); } catch (e) { /* idem */ }
      dirty = true;
    });
  }
  // cases « Arbres » et « Flou sous le ciel » (cette dernière n'a de sens que là où il y a un ciel)
  const check = (id, key, set) => {
    const b = document.getElementById(id);
    if (!b) return null;
    let v = null;
    try { v = localStorage.getItem(key); } catch (e) { /* stockage indisponible */ }
    if (v !== null) b.checked = v === '1';
    set(b.checked);
    b.addEventListener('change', () => {
      set(b.checked);
      try { localStorage.setItem(key, b.checked ? '1' : '0'); } catch (e) { /* idem */ }
      dirty = true;
    });
    return b;
  };
  check('trees', 'carte3d.arbres', v => { structures.trees = v; });
  check('hdModels', 'carte3d.hd.modeles', v => { structures.hd = v; hdStatus(); });
  const bTex = check('hdTex', 'carte3d.hd.textures', v => { structures.tex = v; texStatus(); });
  // Sous chacune des deux options, tant qu'elle est cochée : à quoi elle s'applique (constructions, rochers, arbres).
  const famRow = (box, key, arr, what, after) => {
    const host = box && box.closest('label');
    if (!host) return;
    const row = document.createElement('div');
    row.setAttribute('role', 'group'); row.setAttribute('aria-label', what);
    row.className = 'fam';      // une famille par ligne, en retrait sous l'option (style dans index.html)
    [['constructions', t('Constructions')], ['rochers', t('Rochers')], ['arbres', t('Arbres')], ['sol', t('Sol')]].forEach(([k, label], i) => {
      let v = null;
      try { v = localStorage.getItem(key + '.' + k); } catch (e) { /* stockage indisponible */ }
      arr[i] = v !== '0';
      const l = document.createElement('label');
      l.className = 'row check';
      l.title = what + t(' : ') + label.toLowerCase();
      l.innerHTML = '<span>' + label + '</span><input type="checkbox">';
      const b = l.querySelector('input');
      b.checked = arr[i];
      b.addEventListener('change', () => {
        arr[i] = b.checked;
        try { localStorage.setItem(key + '.' + k, b.checked ? '1' : '0'); } catch (e) { /* idem */ }
        after(); dirty = true;
      });
      row.appendChild(l);
    });
    const sync = () => { row.hidden = !box.checked; };
    box.addEventListener('change', sync); sync();
    host.after(row);
  };
  famRow(document.getElementById('hdModels'), 'carte3d.hd.modeles', structures.hdFam, t('Modèles détaillés'), hdStatus);
  famRow(bTex, 'carte3d.hd.textures', structures.texFam, t('Vraies textures'), texStatus);
  check('hdShadow', 'carte3d.hd.ombres', v => { shadow.on = v; });
  const soft = check('skyBlur', 'carte3d.flou', v => { blur.on = v; });
  if (soft && !(LAYER.isles || LAYER.stack)) soft.closest('label').style.display = 'none';
  const box = document.getElementById('structures');
  if (!box) return;
  let saved = null;
  try { saved = localStorage.getItem('carte3d.structures'); } catch (e) { /* stockage indisponible */ }
  if (saved === '0') box.checked = false;
  structures.on = box.checked;
  if (!structures.on) structStatus(t('masquées'));
  box.addEventListener('change', () => {
    structures.on = box.checked;
    try { localStorage.setItem('carte3d.structures', box.checked ? '1' : '0'); } catch (e) { /* idem */ }
    if (!box.checked) structStatus(t('masquées'));
    else structStatus(structCount());
    dirty = true;
  });
})();
