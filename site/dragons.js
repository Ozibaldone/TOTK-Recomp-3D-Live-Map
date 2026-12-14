// Les dragons en 3D : leur vrai modèle, posé dans la scène à l'endroit où ils volent.
//
// tools/dragon3d.exe sort le modèle « de loin » de chaque dragon (data/dragons/<acteur>.bin), au repos : tout droit, la
// tête à l'origine qui regarde vers +Z, le corps le long de -Z sur 353 m, +Y en haut. Le jeu ne donne que la position et
// la direction de la tête (dragons.json, voir suivi.js) ; le corps, lui, suit le rail derrière elle. On courbe donc le
// modèle ici : une « échine » de points pris sur le rail, de 24 m devant la tête à 360 m derrière, et chaque sommet est
// reposé autour du point de l'échine qui est à sa distance de la tête. C'est la carte graphique qui le fait (l'échine lui
// est donnée dans une petite texture) : déplacer un dragon ne coûte que les 97 points de l'échine. Le jeu n'est lu qu'une
// fois par seconde ; entre deux lectures la tête glisse le long du rail (voir « le glissement »).
// La même échine sert à dire si Link marche sur un dragon (under) : il n'est alors pas « en l'air ».
//
// suivi.js tient la liste des dragons (update) ; app.js les dessine dans render() (draw).
'use strict';
const dragons3d = (function () {
  const S0 = -24, STEP = 4, K = 96;      // échine : distance à la tête du premier point (m, vers l'arrière), pas, nombre de pas
  const RAIL_MAX = 400;                  // au-delà de cette distance au rail (m), le dragon est dessiné tout droit
  const RIDE = 24;                       // distance à l'échine (m) en deçà de laquelle Link est sur le dragon
  const SLICE_GAP = 150;                 // hauteur au-dessus de la coupe horizontale (m) à partir de laquelle le dragon n'est plus dessiné
  const DEEP_Y = -150;                   // tête plus bas : le dragon est dans les Profondeurs, éclairé comme elles
  const VS = `#version 300 es
precision highp float;
layout(location = 0) in vec3 aPos;      // sommet au repos : x de côté, y en haut, -z = distance derrière la tête
layout(location = 1) in vec3 aNrm;
layout(location = 2) in vec3 aCol;
layout(location = 3) in vec2 aUV;
uniform mat4 uVP;
uniform sampler2D uSpine;               // l'échine : une colonne par point ; lignes : position, côté, haut, avant
out vec3 vN, vCol, vWorld;
out vec2 vUV;
vec3 row(int k, int r, float b) { return mix(texelFetch(uSpine, ivec2(k, r), 0).xyz, texelFetch(uSpine, ivec2(k + 1, r), 0).xyz, b); }
void main() {
  float f = clamp((-aPos.z - (${S0.toFixed(1)})) / ${STEP.toFixed(1)}, 0.0, ${K.toFixed(1)} - 1e-4);
  int k = int(f); float b = f - float(k);
  vec3 X = row(k, 1, b), U = row(k, 2, b), p = row(k, 0, b) + X * aPos.x + U * aPos.y;
  vWorld = p; vN = X * aNrm.x + U * aNrm.y + row(k, 3, b) * aNrm.z; vCol = aCol; vUV = aUV; gl_Position = uVP * vec4(p, 1.0);
}`;
  // même lumière que les structures (structures.js)
  const FS = `#version 300 es
precision highp float;
uniform vec3 uSun, uSunCol, uSkyCol, uHaze, uEye;
uniform sampler2D uTex;            // modèle complet, « Vraies textures » : la texture du groupe dessiné
uniform vec3 uTexOn;               // x : 1 = texture ; y : 1 = texture à trous (pupille), pixels vides écartés ; z : 1 = texture posée en miroir
uniform sampler2D uEmc;            // sa texture de lueur (en gris)
uniform vec3 uGlow;                // couleur de la lueur du dragon ; nulle = pas de lueur
in vec3 vN, vCol, vWorld;
in vec2 vUV;
out vec4 frag;
void main() {
  vec3 alb = vCol;
  vec2 uv = uTexOn.z > 0.5 ? 1.0 - abs(mod(vUV, 2.0) - 1.0) : vUV;
  if (uTexOn.x > 0.5) {
    vec4 t = texture(uTex, uv);
    if (uTexOn.y > 0.5 && t.a < 0.5) discard;
    // même éclaircissement que les couleurs par sommet (GAIN et SAT de dragon3d.cs)
    alb = t.rgb * 1.3; float l = dot(alb, vec3(0.30, 0.59, 0.11)); alb = clamp(l + (alb - l) * 1.15, 0.0, 1.0);
  }
  vec3 n = normalize(vN);
  if (!gl_FrontFacing) n = -n;      // crinière, nageoires : des plans vus des deux côtés
  float nl = max(dot(n, uSun), 0.0);
  vec3 col = alb * (uSkyCol * (0.46 + 0.22 * n.y) + uSunCol * nl * 0.95);
  col = col / (1.0 + 0.30 * col) * 1.18;
  // lueur : dans le jeu les cornes, les piquants et le dessin des écailles brillent de la couleur du dragon
  if (uGlow.r + uGlow.g + uGlow.b > 0.0) col = mix(col, uGlow, 0.85 * smoothstep(0.12, 0.85, dot(texture(uEmc, uv).rgb, vec3(0.3333))));
  col = mix(uHaze, col, exp(-distance(vWorld, uEye) * 0.000014));
  frag = vec4(col, 1.0);
}`;
  // ───── les trajets : chaque rail en pointillé, par-dessus toute la scène
  // Ils étaient tracés sur le calque 2D des entités : un pointillé de plusieurs milliers de pixels, deux fois par rail et à
  // chaque image, y coûtait 2 ms (mesuré : 100 images par seconde au lieu de 126). Ici chaque tronçon du
  // rail est un petit rectangle que la carte graphique étire entre ses deux bouts ; le pointillé est calculé par pixel.
  //   aQ : coin du rectangle (x : 0 = début du tronçon, 1 = fin ; y : côté) ; aA, aB : les deux bouts (position du jeu,
  //   distance parcourue depuis le début du rail)
  const LVS = `#version 300 es
precision highp float;
layout(location = 0) in vec2 aQ;
layout(location = 1) in vec4 aA;
layout(location = 2) in vec4 aB;
uniform mat4 uVP;
uniform vec2 uView;                    // taille de l'image (px)
uniform vec2 uY;                       // altitude du jeu -> scène : base, exagération
uniform float uHalf;                   // demi-largeur du trait, liseré compris (px)
out float vAcross, vS;
void main() {
  vec4 a = uVP * vec4(aA.x, (aA.y - uY.x) * uY.y, aA.z, 1.0), b = uVP * vec4(aB.x, (aB.y - uY.x) * uY.y, aB.z, 1.0);
  float sa = aA.w, sb = aB.w;
  const float NEAR = 0.5;
  vAcross = 0.0; vS = 0.0;
  if (a.w < NEAR && b.w < NEAR) { gl_Position = vec4(2.0, 2.0, 2.0, 1.0); return; }      // tout entier derrière l'oeil
  // un bout derrière l'oeil : on le ramène juste devant
  if (a.w < NEAR) { float t = (NEAR - a.w) / (b.w - a.w); a = mix(a, b, t); sa = mix(sa, sb, t); }
  else if (b.w < NEAR) { float t = (NEAR - b.w) / (a.w - b.w); b = mix(b, a, t); sb = mix(sb, sa, t); }
  vec2 hv = uView * 0.5, pa = a.xy / a.w * hv, pb = b.xy / b.w * hv, d = pb - pa;
  float l = length(d);
  d = l > 1e-4 ? d / l : vec2(1.0, 0.0);
  bool first = aQ.x < 0.5;
  vec4 c = first ? a : b;
  vec2 p = (first ? pa : pb) + vec2(-d.y, d.x) * aQ.y * uHalf;
  gl_Position = vec4(p / hv * c.w, 0.0, c.w);      // jamais rogné en profondeur : le trajet se voit à travers tout
  vAcross = aQ.y * uHalf; vS = first ? sa : sb;
}`;
  // Pointillé : sa période en mètres double par paliers avec la distance, pour rester entre uDash / 2 et uDash pixels à l'écran.
  const LFS = `#version 300 es
precision highp float;
uniform vec3 uCol;
uniform float uCore, uHalf;            // demi-largeur de la couleur, du trait entier (px)
uniform vec2 uAlpha;                   // opacité du liseré sombre, de la couleur
uniform float uPx, uDash;              // pixels par mètre à 1 m de l'oeil ; période visée du pointillé (px)
uniform vec4 uDisc;                    // rond de la loupe (px) ; w : 0 = sans effet, 1 = on ne dessine que dedans, 2 = que dehors
in float vAcross, vS;
out vec4 frag;
void main() {
  if (uDisc.w > 0.5 && (uDisc.w < 1.5) == (distance(gl_FragCoord.xy, uDisc.xy) > uDisc.z)) discard;
  float w = max(1.0 / gl_FragCoord.w, 0.01);
  float per = uDash / uPx * exp2(floor(log2(w))), f = fract(vS / per);
  float dash = clamp(min(f, 0.6 - f) * per * uPx / w + 0.5, 0.0, 1.0);
  float x = abs(vAcross), core = 1.0 - smoothstep(uCore - 0.6, uCore + 0.6, x);
  float a = mix(uAlpha.x, uAlpha.y, core) * (1.0 - smoothstep(uHalf - 1.0, uHalf, x)) * dash;
  if (a < 0.004) discard;
  frag = vec4(mix(vec3(0.031, 0.055, 0.051), uCol, core), a);
}`;
  let progL = null, quad = null, railList = [];
  function railMesh(r) {
    if (r.gl) return r.gl;
    prep(r);
    const p = r.pts, n = r.n, m = r.m, data = new Float32Array(m * 8);
    for (let i = 0; i < m; i++) {
      const a = i * 3, b = ((i + 1) % n) * 3, o = i * 8;
      data[o] = p[a]; data[o + 1] = p[a + 1]; data[o + 2] = p[a + 2]; data[o + 3] = r.cum[i];
      data[o + 4] = p[b]; data[o + 5] = p[b + 1]; data[o + 6] = p[b + 2]; data[o + 7] = r.cum[i + 1];
    }
    if (!quad) { quad = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, quad); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([0, -1, 0, 1, 1, -1, 1, 1]), gl.STATIC_DRAW); }
    const vao = gl.createVertexArray(); gl.bindVertexArray(vao);
    gl.bindBuffer(gl.ARRAY_BUFFER, quad); gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    const inst = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, inst); gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
    for (let k = 1; k <= 2; k++) { gl.enableVertexAttribArray(k); gl.vertexAttribPointer(k, 4, gl.FLOAT, false, 32, (k - 1) * 16); gl.vertexAttribDivisor(k, 1); }
    gl.bindVertexArray(null);
    return r.gl = { vao, n: m };
  }

  const all = new Map();      // acteur -> { name, show, key, spine, mesh, state, stale, c }
  let prog = null;
  const wy = y => (y - LAYER.base) * ui.exag;

  // ───── le rail : une ligne brisée (data/dragons.json), lue comme une courbe lisse
  function prep(r) {
    if (r.cum) return;
    const p = r.pts, n = p.length / 3, m = r.ferme ? n : n - 1, cum = new Float64Array(m + 1);
    for (let i = 0; i < m; i++) { const a = i * 3, b = ((i + 1) % n) * 3; cum[i + 1] = cum[i] + Math.hypot(p[b] - p[a], p[b + 1] - p[a + 1], p[b + 2] - p[a + 2]); }
    r.cum = cum; r.n = n; r.m = m; r.len = cum[m];
  }
  // Point du rail le plus proche : [distance parcourue depuis le début du rail, écart au rail].
  function project(r, x, y, z) {
    const p = r.pts, n = r.n;
    let best = 0, near = Infinity;
    for (let i = 0; i < r.m; i++) {
      const a = i * 3, b = ((i + 1) % n) * 3, ex = p[b] - p[a], ey = p[b + 1] - p[a + 1], ez = p[b + 2] - p[a + 2], l2 = ex * ex + ey * ey + ez * ez;
      const t = l2 > 0 ? Math.max(0, Math.min(1, ((x - p[a]) * ex + (y - p[a + 1]) * ey + (z - p[a + 2]) * ez) / l2)) : 0;
      const d = (p[a] + ex * t - x) ** 2 + (p[a + 1] + ey * t - y) ** 2 + (p[a + 2] + ez * t - z) ** 2;
      if (d < near) { near = d; best = r.cum[i] + t * (r.cum[i + 1] - r.cum[i]); }
    }
    return [best, Math.sqrt(near)];
  }
  // Point du rail à la distance a de son début (courbe de Catmull-Rom entre ses points) ; un rail ouvert est prolongé tout droit.
  function at(r, a, out) {
    const p = r.pts, n = r.n, cum = r.cum;
    let ext = 0;
    if (r.ferme) a = ((a % r.len) + r.len) % r.len; else if (a < 0) { ext = a; a = 0; } else if (a > r.len) { ext = a - r.len; a = r.len; }
    let lo = 0, hi = r.m - 1;
    while (lo < hi) { const mid = (lo + hi + 1) >> 1; if (cum[mid] <= a) lo = mid; else hi = mid - 1; }
    const t = Math.max(0, Math.min(1, (a - cum[lo]) / Math.max(1e-6, cum[lo + 1] - cum[lo]))), t2 = t * t, t3 = t2 * t;
    const idx = j => (r.ferme ? ((j % n) + n) % n : Math.max(0, Math.min(n - 1, j))) * 3;
    const i0 = idx(lo - 1), i1 = idx(lo), i2 = idx(lo + 1), i3 = idx(lo + 2);
    for (let c = 0; c < 3; c++) {
      const a0 = p[i0 + c], a1 = p[i1 + c], a2 = p[i2 + c], a3 = p[i3 + c];
      out[c] = 0.5 * (2 * a1 + (a2 - a0) * t + (2 * a0 - 5 * a1 + 4 * a2 - a3) * t2 + (3 * a1 - a0 - 3 * a2 + a3) * t3);
    }
    if (ext) { const l = Math.hypot(p[i2] - p[i1], p[i2 + 1] - p[i1 + 1], p[i2 + 2] - p[i1 + 2]) || 1; for (let c = 0; c < 3; c++) out[c] += (p[i2 + c] - p[i1 + c]) / l * ext; }
  }

  // ───── l'échine : K + 1 points, chacun avec son repère (T vers l'avant, U vers le haut, X sur le côté), en coordonnées de la scène
  // La pose : où est la tête. Sur son rail : la distance parcourue depuis le début du rail (s), le sens de marche et
  // l'écart de la tête au rail ; sans rail, ou trop loin de lui : la position et la direction du jeu, corps tout droit.
  function poseOf(o) {
    const r = o.rail, q = [0, 0, 0], dl = Math.hypot(o.dx, o.dy, o.dz);
    const pose = { rail: null, s: 0, sgn: 1, off: [0, 0, 0], x: o.x, y: o.y, z: o.z, dir: dl > 0.01 ? [o.dx / dl, o.dy / dl, o.dz / dl] : [1, 0, 0] };
    if (r && r.pts.length >= 6) {
      prep(r);
      const [a, gap] = project(r, o.x, o.y, o.z);
      if (gap < RAIL_MAX) {
        pose.rail = r; pose.s = a;
        at(r, a, q); pose.off = [o.x - q[0], o.y - q[1], o.z - q[2]];      // la tête reste exactement où le jeu la donne
        // sens de marche : celui que donne le jeu, à défaut celui des points du rail
        const f = [0, 0, 0]; at(r, a + 3, f); at(r, a - 3, q);
        if (dl > 0.01 && (f[0] - q[0]) * o.dx + (f[1] - q[1]) * o.dy + (f[2] - q[2]) * o.dz < 0) pose.sgn = -1;
      }
    }
    return pose;
  }
  let spineVer = 0;
  // o : une pose ; sp : une échine à réécrire (pour ne rien allouer à chaque image)
  function spineOf(o, sp) {
    if (!sp) sp = { P: new Float32Array(3 * (K + 1)), T: new Float32Array(3 * (K + 1)), U: new Float32Array(3 * (K + 1)), X: new Float32Array(3 * (K + 1)), c: [0, 0, 0] };
    sp.ver = ++spineVer;
    const P = sp.P, T = sp.T, U = sp.U, X = sp.X, q = [0, 0, 0], r = o.rail, rail = !!r, s0 = o.s, sgn = o.sgn, off = o.off, dir = o.dir;
    for (let k = 0; k <= K; k++) {
      const s = S0 + k * STEP;      // distance derrière la tête
      if (rail) { at(r, s0 - sgn * s, q); P[k * 3] = q[0] + off[0]; P[k * 3 + 1] = wy(q[1] + off[1]); P[k * 3 + 2] = q[2] + off[2]; }
      else { P[k * 3] = o.x - dir[0] * s; P[k * 3 + 1] = wy(o.y - dir[1] * s); P[k * 3 + 2] = o.z - dir[2] * s; }
    }
    let ux = 0, uy = 1, uz = 0;
    for (let k = 0; k <= K; k++) {
      const a = Math.max(0, k - 1) * 3, b = Math.min(K, k + 1) * 3;
      let tx = P[a] - P[b], ty = P[a + 1] - P[b + 1], tz = P[a + 2] - P[b + 2];
      const tl = Math.hypot(tx, ty, tz) || 1;
      tx /= tl; ty /= tl; tz /= tl;
      // le haut : celui du point précédent, redressé contre l'avant, et tiré vers le haut du monde (le dragon ne vrille pas)
      let d = ux * tx + uy * ty + uz * tz;
      ux -= tx * d; uy -= ty * d; uz -= tz * d;
      let l = Math.hypot(ux, uy, uz);
      if (l < 1e-3) { ux = Math.abs(ty) < 0.9 ? 0 : 1; uy = Math.abs(ty) < 0.9 ? 1 : 0; uz = 0; d = ux * tx + uy * ty; ux -= tx * d; uy -= ty * d; uz -= tz * d; l = Math.hypot(ux, uy, uz); }
      ux /= l; uy /= l; uz /= l;
      const wx = -tx * ty, wyy = 1 - ty * ty, wz = -tz * ty, wl = Math.hypot(wx, wyy, wz);
      if (wl > 0.35) { ux += 0.3 * wx / wl; uy += 0.3 * wyy / wl; uz += 0.3 * wz / wl; l = Math.hypot(ux, uy, uz); ux /= l; uy /= l; uz /= l; }
      const i = k * 3;
      T[i] = tx; T[i + 1] = ty; T[i + 2] = tz; U[i] = ux; U[i + 1] = uy; U[i + 2] = uz;
      X[i] = uy * tz - uz * ty; X[i + 1] = uz * tx - ux * tz; X[i + 2] = ux * ty - uy * tx;      // +X du modèle = haut x avant
    }
    const mid = (K >> 1) * 3;
    sp.c = [P[mid], P[mid + 1], P[mid + 2]];
    sp.low = Infinity;      // son point le plus bas
    for (let k = 0; k <= K; k++) sp.low = Math.min(sp.low, P[k * 3 + 1]);
    return sp;
  }

  // ───── le modèle
  function load(d) {
    d.state = 'loading';
    fetch('data/dragons/' + d.name + '.bin').then(r => { if (!r.ok) throw new Error(r.status); return r.arrayBuffer(); }).then(buf => {
      const h = new Uint32Array(buf, 0, 3), n = h[1], ni = h[2];
      if (h[0] !== 0x31475244 || 12 + n * 20 + ni * 2 > buf.byteLength) throw new Error('fichier inattendu');      // "DRG1"
      const m = { n, ni };
      m.vao = gl.createVertexArray(); gl.bindVertexArray(m.vao);
      const bp = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, bp); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(buf, 12, n * 3), gl.STATIC_DRAW);
      gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 0, 0);
      const bn = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, bn); gl.bufferData(gl.ARRAY_BUFFER, new Int8Array(buf, 12 + n * 12, n * 4), gl.STATIC_DRAW);
      gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 3, gl.BYTE, true, 4, 0);
      const bc = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, bc); gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array(buf, 12 + n * 16, n * 4), gl.STATIC_DRAW);
      gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 3, gl.UNSIGNED_BYTE, true, 4, 0);
      const bi = gl.createBuffer(); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, bi); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array(buf, 12 + n * 20, ni), gl.STATIC_DRAW);
      gl.bindVertexArray(null);
      d.mesh = m; d.state = 'ready'; dirty = true;
      if (api.onReady) api.onReady(d.name);
    }).catch(e => { d.state = 'failed'; console.warn('dragon ' + d.name + ' : ' + e.message); if (api.onReady) api.onReady(d.name); });
  }
  // Modèle complet du jeu (« Modèles détaillés » ou « Vraies textures ») : <acteur>.hd.bin et .hd.json de dragon3d.exe,
  // même repère que le modèle de loin, des indices sur 32 bits, des coordonnées de texture, et ses triangles rangés par
  // texture (groupes). Les textures (PNG) sont chargées à part ; un groupe sans la sienne garde ses couleurs par sommet.
  const TEX_UNIT = 12;
  function loadHd(d) {
    d.hdState = 'loading';
    const base = 'data/dragons/';
    Promise.all([fetch(base + d.name + '.hd.bin').then(r => { if (!r.ok) throw new Error(r.status); return r.arrayBuffer(); }),
                 fetch(base + d.name + '.hd.json').then(r => { if (!r.ok) throw new Error(r.status); return r.json(); })]).then(([buf, J]) => {
      const h = new Uint32Array(buf, 0, 3), n = h[1], ni = h[2];
      if (h[0] !== 0x32475244 || 12 + n * 28 + ni * 4 > buf.byteLength) throw new Error('fichier inattendu');      // "DRG2"
      const m = { n, ni, groups: J.groupes, tex: [], emc: [], glow: J.lueur || [0, 0, 0], cut: J.tex.map(x => !!x.cut) };
      m.vao = gl.createVertexArray(); gl.bindVertexArray(m.vao);
      const bp = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, bp); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(buf, 12, n * 3), gl.STATIC_DRAW);
      gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 0, 0);
      const bn = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, bn); gl.bufferData(gl.ARRAY_BUFFER, new Int8Array(buf, 12 + n * 12, n * 4), gl.STATIC_DRAW);
      gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 3, gl.BYTE, true, 4, 0);
      const bc = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, bc); gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array(buf, 12 + n * 16, n * 4), gl.STATIC_DRAW);
      gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 3, gl.UNSIGNED_BYTE, true, 4, 0);
      const bu = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, bu); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(buf, 12 + n * 20, n * 2), gl.STATIC_DRAW);
      gl.enableVertexAttribArray(3); gl.vertexAttribPointer(3, 2, gl.FLOAT, false, 0, 0);
      const bi = gl.createBuffer(); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, bi); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint32Array(buf, 12 + n * 28, ni), gl.STATIC_DRAW);
      gl.bindVertexArray(null);
      const an = gl.getExtension('EXT_texture_filter_anisotropic');
      const jobs = []; J.tex.forEach((x, i) => { jobs.push([x.f, m.tex, i]); if (x.e) jobs.push([x.e, m.emc, i]); });
      jobs.forEach(([file, into, i]) => {
        const img = new Image();
        img.onload = () => {
          const tx = gl.createTexture();
          gl.activeTexture(gl.TEXTURE0 + TEX_UNIT); gl.bindTexture(gl.TEXTURE_2D, tx);
          gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false); gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
          gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, img);
          gl.generateMipmap(gl.TEXTURE_2D);
          gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
          gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.REPEAT);
          if (an) gl.texParameterf(gl.TEXTURE_2D, an.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(8, gl.getParameter(an.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
          gl.activeTexture(gl.TEXTURE0);
          into[i] = tx; dirty = true;
        };
        img.src = base + file;
      });
      d.hd = m; d.hdState = 'ready'; dirty = true;
    }).catch(e => { d.hdState = 'failed'; console.warn('dragon ' + d.name + ' (modèle complet) : ' + e.message); });
  }
  const wantHd = () => typeof structures === 'object' && (structures.hd || structures.tex);
  // ───── l'échine sur la carte graphique : une texture de K + 1 colonnes et 4 lignes (position, côté, haut, avant) que le
  // programme des sommets lit pour courber le modèle. Elle n'est renvoyée que quand l'échine a changé.
  const SPINE_UNIT = 14;
  function spineTex(d) {
    const sp = d.spine;
    gl.activeTexture(gl.TEXTURE0 + SPINE_UNIT);
    if (!d.spTex) {
      d.spTex = gl.createTexture(); d.spData = new Float32Array((K + 1) * 16); d.spSent = -1;
      gl.bindTexture(gl.TEXTURE_2D, d.spTex);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, K + 1, 4, 0, gl.RGBA, gl.FLOAT, null);
      for (const p of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, p, gl.NEAREST);
      for (const p of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, p, gl.CLAMP_TO_EDGE);
    } else gl.bindTexture(gl.TEXTURE_2D, d.spTex);
    if (d.spSent !== sp.ver) {
      const D = d.spData, rows = [sp.P, sp.X, sp.U, sp.T];
      for (let r = 0; r < 4; r++) for (let k = 0; k <= K; k++) { const o = (r * (K + 1) + k) * 4, i = k * 3; D[o] = rows[r][i]; D[o + 1] = rows[r][i + 1]; D[o + 2] = rows[r][i + 2]; }
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
      gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, K + 1, 4, gl.RGBA, gl.FLOAT, D);
      d.spSent = sp.ver;
    }
    gl.activeTexture(gl.TEXTURE0);
  }

  // ───── le glissement : le jeu ne donne la tête qu'une fois par seconde. Entre deux lectures elle glisse de l'endroit où
  // elle est dessinée jusqu'à la nouvelle position, le long du rail, en autant de temps qu'il s'en est écoulé entre les deux
  // lectures ; si la suivante tarde, elle continue sur sa lancée (GLIDE_OVER fois ce temps au plus) au lieu de s'arrêter net.
  // Un saut de plus de GLIDE_MAX mètres, ou un changement de rail, pose le dragon d'un coup.
  const GLIDE_MAX = 150, GLIDE_OVER = 0.6;
  const wrapS = (r, ds) => r.ferme ? ds - Math.round(ds / r.len) * r.len : ds;
  function mixPose(a, b, u) {      // u dépasse 1 pendant la lancée
    const v = Math.min(1, u), p = { rail: b.rail, s: b.s, sgn: b.sgn, off: b.off, x: b.x, y: b.y, z: b.z, dir: b.dir };
    if (b.rail) { p.s = a.s + wrapS(b.rail, b.s - a.s) * u; p.off = [0, 1, 2].map(c => a.off[c] + (b.off[c] - a.off[c]) * v); }
    else { p.x = a.x + (b.x - a.x) * u; p.y = a.y + (b.y - a.y) * u; p.z = a.z + (b.z - a.z) * u; }
    return p;
  }
  // Avance le glissement du dragon d ; rend vrai tant qu'il bouge encore.
  function animate(d, now) {
    const g = d.glide;
    if (!g) return false;
    const u = (now - g.t0) / g.dur, end = 1 + GLIDE_OVER;
    d.shown = mixPose(g.from, g.to, Math.min(u, end));
    d.spine = spineOf(d.shown, d.spine);
    if (u >= end) { d.glide = null; return false; }
    return true;
  }

  const api = {
    onReady: null,      // appelé quand un modèle est chargé (ou manque) : suivi.js redessine ses étiquettes
    // list : [{ name, x, y, z, dx, dy, dz, rail, show }] (mètres du jeu ; rail : un des rails de data/dragons.json, ou null)
    update(list) {
      const seen = new Set();
      for (const o of list) {
        seen.add(o.name);
        let d = all.get(o.name);
        if (!d) { d = { name: o.name, show: false, key: '', spine: null, mesh: null, state: 'idle', hd: null, hdState: 'idle' }; all.set(o.name, d); }
        const key = [o.x, o.y, o.z, o.dx, o.dy, o.dz, o.rail ? o.rail.nom : '', ui.exag].join(' ');
        if (key !== d.key) {
          d.key = key;
          const now = performance.now();
          animate(d, now);      // là où il est dessiné en ce moment
          const pose = poseOf(o), prev = d.shown;
          let ds = Infinity;
          if (prev && d.tSample && d.exag === ui.exag && prev.rail === pose.rail) ds = pose.rail ? Math.abs(wrapS(pose.rail, pose.s - prev.s)) : Math.hypot(pose.x - prev.x, pose.y - prev.y, pose.z - prev.z);
          if (ds > 0.01 && ds < GLIDE_MAX) d.glide = { from: prev, to: pose, t0: now, dur: Math.max(300, Math.min(2500, now - d.tSample)) };
          else { d.glide = null; d.shown = pose; d.spine = spineOf(pose, d.spine); }
          d.tSample = now; d.exag = ui.exag;
          dirtyDyn = true;      // nouvelle position lue dans le jeu : seul le dragon change
        }
        if (d.show !== !!o.show) { d.show = !!o.show; dirty = true; }
        if (d.show && d.state === 'idle') load(d);
      }
      for (const [name, d] of all) if (!seen.has(name) && d.show) { d.show = false; d.spine = null; d.key = ''; d.glide = null; d.shown = null; d.tSample = 0; dirty = true; }
    },
    // Le modèle de ce dragon est-il dessiné ? (sinon suivi.js garde son icône)
    ready: name => { const d = all.get(name); return !!d && d.state === 'ready'; },
    // Où la tête de ce dragon est dessinée en ce moment (elle glisse entre deux lectures du jeu) : [x, y de la scène, z], ou null.
    head(name) { const d = all.get(name), k = Math.round(-S0 / STEP) * 3; return d && d.spine ? [d.spine.P[k], d.spine.P[k + 1], d.spine.P[k + 2]] : null; },
    // Link marche-t-il sur un dragon ? Rend son acteur, ou null. (x, y, z en mètres du jeu)
    under(x, y, z) {
      const py = wy(y);
      for (const d of all.values()) {
        const sp = d.spine;
        if (!sp) continue;
        const P = sp.P;
        if (Math.hypot(x - sp.c[0], py - sp.c[1], z - sp.c[2]) > 260) continue;
        for (let k = 0; k < K; k++) {
          const a = k * 3, ex = P[a + 3] - P[a], ey = P[a + 4] - P[a + 1], ez = P[a + 5] - P[a + 2], l2 = ex * ex + ey * ey + ez * ez;
          const t = l2 > 0 ? Math.max(0, Math.min(1, ((x - P[a]) * ex + (py - P[a + 1]) * ey + (z - P[a + 2]) * ez) / l2)) : 0;
          if (Math.hypot(P[a] + ex * t - x, P[a + 1] + ey * t - py, P[a + 2] + ez * t - z) < RIDE * ui.exag) return d.name;
        }
      }
      return null;
    },
    // Trajets à dessiner : [{ rail (de data/dragons.json), col ('#rrggbb'), bold (dragon survolé) }]
    setRails(list) {
      railList = list.filter(i => i.rail && i.rail.pts.length >= 6).map(i => ({ rail: i.rail, bold: !!i.bold, col: [1, 3, 5].map(k => parseInt(i.col.slice(k, k + 2), 16) / 255) }));
      dirty = true;
    },
    // Dessine les trajets, par-dessus ce qui est déjà dans l'image. disc : le rond de la loupe ([x, y, rayon] en pixels)
    // avec mode 1 pour ne dessiner que dedans, 2 que dehors ; null : partout.
    lines(disc, mode) {
      if (!railList.length) return;
      if (!progL) progL = program(LVS, LFS);
      const cull = gl.isEnabled(gl.CULL_FACE), dpr = canvas.width / Math.max(1, canvas.clientWidth), u = progL.u;
      gl.useProgram(progL.p);
      gl.disable(gl.DEPTH_TEST); gl.depthMask(false); gl.disable(gl.CULL_FACE);
      gl.enable(gl.BLEND); gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
      gl.uniformMatrix4fv(u.uVP, false, V.vp); gl.uniform2f(u.uView, canvas.width, canvas.height); gl.uniform2f(u.uY, LAYER.base, ui.exag);
      gl.uniform1f(u.uPx, V.pxScale); gl.uniform1f(u.uDash, 24 * dpr);
      if (disc) gl.uniform4f(u.uDisc, disc[0], disc[1], disc[2], mode); else gl.uniform4f(u.uDisc, 0, 0, 0, 0);
      for (const it of railList) {
        const m = railMesh(it.rail);
        gl.uniform3fv(u.uCol, it.col);
        gl.uniform1f(u.uCore, (it.bold ? 1.6 : 1.1) * dpr); gl.uniform1f(u.uHalf, (it.bold ? 2.6 : 2.0) * dpr + 0.5);
        gl.uniform2f(u.uAlpha, it.bold ? 0.75 : 0.5, it.bold ? 1 : 0.9);
        gl.bindVertexArray(m.vao);
        gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, m.n);
      }
      gl.bindVertexArray(null);
      gl.disable(gl.BLEND); gl.enable(gl.DEPTH_TEST); gl.depthMask(true);
      if (cull) gl.enable(gl.CULL_FACE);
    },
    // S : lumière du jour ; SD : lumière des Profondeurs (voir sunState dans app.js)
    draw(S, SD) {
      let any = false;
      const now = performance.now();
      for (const d of all.values()) {
        const moving = animate(d, now);
        if (!d.show || !d.mesh || !d.spine) continue;
        const c = d.spine.c;
        // coupe horizontale : un dragon n'est jamais tranché (il serait creux) ; il disparaît en entier, comme les îles du
        // ciel, quand il vole bien au-dessus d'elle
        if (slice.on && d.spine.low > slice.h + SLICE_GAP * ui.exag) continue;
        if (!boxVisible(c[0] - 230, c[1] - 230, c[2] - 230, c[0] + 230, c[1] + 230, c[2] + 230)) continue;
        if (!any) {
          any = true;
          if (!prog) prog = program(VS, FS);
          gl.useProgram(prog.p);
          gl.enable(gl.DEPTH_TEST); gl.depthMask(true); gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE);
          gl.uniformMatrix4fv(prog.u.uVP, false, V.vp); gl.uniform3fv(prog.u.uEye, V.eye);
          gl.uniform1i(prog.u.uTex, TEX_UNIT); gl.uniform1i(prog.u.uEmc, TEX_UNIT + 1); gl.uniform1i(prog.u.uSpine, SPINE_UNIT); gl.uniform3f(prog.u.uTexOn, 0, 0, 0); gl.uniform3f(prog.u.uGlow, 0, 0, 0);
        }
        const hd = wantHd();
        if (hd && d.hdState === 'idle') loadHd(d);
        const m = hd && d.hd ? d.hd : d.mesh;
        spineTex(d);
        if (moving) dirtyDyn = true;      // il glisse encore : une image de plus, mais lui seul a bougé (image fixe, voir app.js)
        const L = d.spine.P[-S0 / STEP * 3 + 1] < wy(DEEP_Y) && SD ? SD : S;
        gl.uniform3fv(prog.u.uSun, L.dir); gl.uniform3fv(prog.u.uSunCol, L.sun); gl.uniform3fv(prog.u.uSkyCol, L.sky); gl.uniform3fv(prog.u.uHaze, L.haze);
        gl.bindVertexArray(m.vao);
        if (m.groups) {
          const tex = structures.tex;
          gl.activeTexture(gl.TEXTURE0 + TEX_UNIT);
          for (const [t, first, count, mir] of m.groups) {
            const tx = tex && t >= 0 ? m.tex[t] : null, em = tx ? m.emc[t] : null;
            if (tx) gl.bindTexture(gl.TEXTURE_2D, tx);
            if (em) { gl.activeTexture(gl.TEXTURE0 + TEX_UNIT + 1); gl.bindTexture(gl.TEXTURE_2D, em); gl.activeTexture(gl.TEXTURE0 + TEX_UNIT); }
            gl.uniform3f(prog.u.uTexOn, tx ? 1 : 0, tx && m.cut[t] ? 1 : 0, mir ? 1 : 0);
            if (em) gl.uniform3fv(prog.u.uGlow, m.glow); else gl.uniform3f(prog.u.uGlow, 0, 0, 0);
            gl.drawElements(gl.TRIANGLES, count, gl.UNSIGNED_INT, first * 4);
          }
          gl.uniform3f(prog.u.uTexOn, 0, 0, 0); gl.uniform3f(prog.u.uGlow, 0, 0, 0);
          gl.activeTexture(gl.TEXTURE0);
        } else gl.drawElements(gl.TRIANGLES, m.ni, gl.UNSIGNED_SHORT, 0);
      }
      if (any) { gl.bindVertexArray(null); gl.enable(gl.CULL_FACE); }
    }
  };
  return api;
})();
