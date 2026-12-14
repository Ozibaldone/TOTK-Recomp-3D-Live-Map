// Modèles 3D des quatre dragons, pour les dessiner sur la carte à la place d'une icône.
//   dragon3d.exe <dossier de sortie> [dossier où écrire les textures en PNG, pour les regarder]
//
// Le jeu a deux modèles par dragon : le modèle complet (Model/Enemy_Dragon…) et un modèle « de loin », léger, celui qu'on
// voit depuis l'autre bout de la carte. C'est ce dernier qu'on sort ici :
//   Model/Enemy_Dragon_Far.Enemy_Dragon_Far            Ordrac, Nedrac et Rordrac : le même corps, une paire de cornes par
//                                                      dragon (Horn_Model, Ice_Horn_Model, Thunder_Horn_Model) et une
//                                                      texture par dragon (TexToGo/Far_Enemy_Dragon_<Fire|Ice|Thunder>_Body_Alb,
//                                                      le modèle lui-même ne nomme qu'une texture vide, Far_Dummy_Body_Alb)
//   Model/Enemy_Dragon_Light.Enemy_Dragon_Light_Far    le dragon blanc
// Le modèle est au repos, tout droit : la tête à l'origine, qui regarde vers +Z, le corps le long de -Z sur 353 m, +Y en
// haut. C'est la page (site/dragons.js) qui le courbe le long du rail que suit le dragon.
// Les formes à peau souple (4 os par sommet) sont déjà dans le repère du modèle ; les formes rigides (yeux, cornes) sont
// dans celui de leur os : on leur applique sa matrice.
// Couleur : celle de la texture au point du sommet (les textures « de loin » font 128 x 64 pixels, un sommet y tombe sur
// une tache de couleur franche), éclaircie comme le sont les structures (structures.cs, TexColor).
//
// Sortie, un fichier par dragon, <nom de l'acteur>.bin, petit-boutiste :
//   "DRG1", u32 sommets, u32 indices
//   float32 x, y, z par sommet (mètres, repère du modèle)
//   int8 nx, ny, nz, 0 par sommet (normale * 127)
//   uint8 r, v, b, 255 par sommet
//   uint16 par indice (triangles)
using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;

public static class Dragon3d {
    const double GAIN = 1.7, SAT = 1.25;      // comme TEX_GAIN et TEX_SAT de structures.cs

    class Tex { public int W, H; public byte[] Px; }
    static readonly Dictionary<string, Tex> texs = new Dictionary<string, Tex>();
    static string pngDir;

    // Niveau 0 d'une texture TexToGo, en RGBA ; null si elle manque ou si son format n'est pas lu.
    static Tex Load(FileStream fs, string name) {
        Tex t;
        if (texs.TryGetValue(name, out t)) return t;
        texs[name] = null;
        string path = "TexToGo/" + name + ".txtg";
        if (!Rom.Index.ContainsKey(path)) return null;
        byte[] d = Rom.Read(fs, path);
        int hdr = BitConverter.ToUInt16(d, 0), w = BitConverter.ToUInt16(d, 8), h = BitConverter.ToUInt16(d, 0xA), depth = BitConverter.ToUInt16(d, 0xC), mips = d[0xE];
        int kind = TexGo.Kind(BitConverter.ToUInt16(d, 0x3C));
        if (kind != 1 && kind != 3) return null;
        int n = mips * Math.Max(1, depth), pos = hdr + n * 12;
        for (int s = 0; s < n; s++) {
            int layer = BitConverter.ToUInt16(d, hdr + s * 4), mip = d[hdr + s * 4 + 2], size = BitConverter.ToInt32(d, hdr + n * 4 + s * 8);
            if (layer == 0 && mip == 0) {
                byte[] z = new byte[size]; Buffer.BlockCopy(d, pos, z, 0, size);
                byte[] raw = Zstd.Decompress(z);
                int wb = (w + 3) / 4, hb = (h + 3) / 4, bpp = kind == 1 ? 8 : 16, bhl = 0;
                while ((8 << bhl) < hb && bhl < 4) bhl++;      // hauteur des blocs du rangement « block linear »
                byte[] lin = SwitchTex.Deswizzle(raw, 0, wb, hb, bpp, bhl);
                t = new Tex { W = w, H = h, Px = new byte[w * h * 4] };
                for (int i = 3; i < t.Px.Length; i += 4) t.Px[i] = 255;
                SwitchTex.Bc1(lin, kind == 3 ? 8 : 0, bpp, wb, hb, t.Px, w, h, kind == 3);
                texs[name] = t;
                if (pngDir != null) Png(t, Path.Combine(pngDir, name + ".png"));
                return t;
            }
            pos += size;
        }
        return null;
    }

    static void Png(Tex t, string path) {
        int k = Math.Max(1, 768 / t.W);      // agrandie, pixels nets : ces textures sont minuscules
        using (System.Drawing.Bitmap bm = new System.Drawing.Bitmap(t.W * k, t.H * k)) {
            for (int y = 0; y < t.H * k; y++) for (int x = 0; x < t.W * k; x++) { int p = (y / k * t.W + x / k) * 4; bm.SetPixel(x, y, System.Drawing.Color.FromArgb(255, t.Px[p], t.Px[p + 1], t.Px[p + 2])); }
            bm.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    // Couleur de la texture en (u, v), entre les quatre pixels voisins ; la texture se répète.
    static void Sample(Tex t, double u, double v, double[] c) {
        double x = (u - Math.Floor(u)) * t.W - 0.5, y = (v - Math.Floor(v)) * t.H - 0.5;
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y); double fx = x - x0, fy = y - y0;
        for (int k = 0; k < 3; k++) c[k] = 0;
        for (int j = 0; j < 2; j++) for (int i = 0; i < 2; i++) {
            int px = ((x0 + i) % t.W + t.W) % t.W, py = ((y0 + j) % t.H + t.H) % t.H; double wgt = (i == 0 ? 1 - fx : fx) * (j == 0 ? 1 - fy : fy);
            for (int k = 0; k < 3; k++) c[k] += t.Px[(py * t.W + px) * 4 + k] * wgt;
        }
    }

    // Éclaircit et ravive : dans le jeu c'est l'éclairage qui relève ces textures sombres.
    static void Lift(double[] c, double gain) {
        for (int k = 0; k < 3; k++) c[k] *= gain;
        double l = 0.30 * c[0] + 0.59 * c[1] + 0.11 * c[2];
        for (int k = 0; k < 3; k++) c[k] = Math.Max(0, Math.Min(255, l + (c[k] - l) * SAT));
    }

    class Spec { public string Actor, File, Element, Horn, Full; }

    // Texture du modèle complet : le mip d'au moins 1024 px de petit côté (2048 x 1024 pour le corps), avec sa transparence.
    // Écrite en PNG dans le dossier de sortie ; cut = elle est surtout faite de vide (pupille : pixels à écarter). L'alpha de
    // la texture du corps n'est pas une découpe (18 % « de vide ») : c'est le masque d'une seconde couche d'écailles, et la
    // couleur sous ce masque est la teinte de fond du dragon (brun-rouge, bleu…). On la garde donc pleine.
    // Emc : la texture de lueur du même nom (« _Emc », en gris), que la page teinte de la couleur du dragon.
    class Tex2 { public Tex T; public string File, Emc; public bool Cut; public int Id; public int Fill = -2; public double FillPart; }
    // Couleur de fond d'une texture dépliée : la plus fréquente (sur 15 bits), et la part de l'image qu'elle occupe.
    static void FillOf(Tex2 t) {
        if (t.Fill != -2) return;
        Dictionary<int, int> h = new Dictionary<int, int>(); byte[] px = t.T.Px; int best = -1, bn = 0;
        for (int i = 0; i < px.Length; i += 4) { int k = (px[i] >> 3) << 10 | (px[i + 1] >> 3) << 5 | px[i + 2] >> 3, n; h.TryGetValue(k, out n); h[k] = ++n; if (n > bn) { bn = n; best = k; } }
        t.Fill = best; t.FillPart = bn / (px.Length / 4.0);
    }
    static double Fold(double u, bool mirror) { if (!mirror) return u - Math.Floor(u); double f = u - 2 * Math.Floor(u / 2); return f > 1 ? 2 - f : f; }
    // Un point de la texture tombe-t-il sur le fond (ou, texture à trous, dans un trou) ?
    static bool OnFill(Tex2 t, double u, double v, bool mirror) {
        int x = Math.Min(t.T.W - 1, (int)(Fold(u, mirror) * t.T.W)), y = Math.Min(t.T.H - 1, (int)(Fold(v, mirror) * t.T.H)), p = (y * t.T.W + x) * 4; byte[] px = t.T.Px;
        return (t.Cut && px[p + 3] < 128) || ((px[p] >> 3) << 10 | (px[p + 1] >> 3) << 5 | px[p + 2] >> 3) == t.Fill;
    }
    static readonly Dictionary<string, Tex2> texs2 = new Dictionary<string, Tex2>();
    static Tex2 Load2(FileStream fs, string name, string outDir) {
        Tex2 t;
        if (texs2.TryGetValue(name, out t)) return t;
        texs2[name] = null;
        int w, h; byte[] px = null;
        try { px = TexGo.Pixels(fs, name, 1024, out w, out h, true); } catch (Exception e) { Console.WriteLine("  " + name + " : " + e.Message); w = h = 0; }
        if (px == null) return null;
        int holes = 0; for (int i = 3; i < px.Length; i += 4) if (px[i] < 128) holes++;
        double part = holes / (px.Length / 4.0);
        t = new Tex2 { T = new Tex { W = w, H = h, Px = px }, File = name + ".png", Cut = part > 0.5 && part < 0.99 };
        if (pngDir != null && t.Cut) {      // pour regarder la découpe : l'alpha seul, réduit
            int k = Math.Max(1, w / 512);
            using (System.Drawing.Bitmap bm = new System.Drawing.Bitmap(w / k, h / k)) {
                for (int y = 0; y < h / k; y++) for (int x = 0; x < w / k; x++) { int v = px[(y * k * w + x * k) * 4 + 3]; bm.SetPixel(x, y, System.Drawing.Color.FromArgb(255, v, v, v)); }
                bm.Save(Path.Combine(pngDir, name + ".alpha.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        if (!t.Cut) for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        using (System.Drawing.Bitmap bm = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
            System.Drawing.Imaging.BitmapData bd = bm.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            byte[] row = new byte[w * 4];
            for (int y = 0; y < h; y++) {
                for (int x = 0; x < w; x++) { int p = (y * w + x) * 4; row[x * 4] = px[p + 2]; row[x * 4 + 1] = px[p + 1]; row[x * 4 + 2] = px[p]; row[x * 4 + 3] = px[p + 3]; }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), w * 4);
            }
            bm.UnlockBits(bd);
            bm.Save(Path.Combine(outDir, t.File), System.Drawing.Imaging.ImageFormat.Png);
        }
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  texture {0} : {1} x {2}, {3:F0} % de vide{4}", name, w, h, part * 100, t.Cut ? ", découpée" : ""));
        texs2[name] = t; return t;
    }

    // Modèle complet d'un dragon (cases « Modèles détaillés » / « Vraies textures ») : <acteur>.hd.bin et <acteur>.hd.json.
    //   bin : "DRG2", u32 sommets, u32 indices ; puis par sommet float32 x, y, z ; int8 nx, ny, nz, 0 ; uint8 r, v, b, 255
    //         (couleur de la texture au sommet, pour le dessin sans textures) ; float32 u, v ; enfin uint32 par indice
    //   json : {"tex":[{"f":fichier PNG,"cut":0|1,"e":fichier PNG de la lueur (facultatif)}…],"lueur":[r,v,b],
    //           "groupes":[[texture ou -1, premier indice, nombre]…]}
    // ---- Pattes repliées ----
    // Le modèle est livré au repos, pattes tendues droit vers le bas ; en vol, le jeu les replie par une animation
    // qu'on ne lit pas. On les couche donc nous-mêmes vers l'arrière : chaque épaule (Arm_x_1) bascule autour de l'axe
    // transversal, le poignet et la base des doigts un peu plus, et chaque sommet suit ses os selon ses poids
    // (_i0 / _w0), ce qui garde l'attache au corps continue. Rend, par os, le déplacement à appliquer (null = aucun).
    const double FOLD_ARM = 58, FOLD_WRIST = 22, FOLD_FINGER = 14, FOLD_YAW = 7;
    static double[][] FoldLegs(BfModel M) {
        int n = M.Bones.Count; double[][] D = new double[n][]; bool[] done = new bool[n]; bool any = false;
        for (int b = 0; b < n; b++) if (FoldBone(M, b, D, done) != null) any = true;
        return any ? D : null;
    }
    static double[] FoldBone(BfModel M, int b, double[][] D, bool[] done) {
        if (done[b]) return D[b];
        done[b] = true;
        BfBone bo = M.Bones[b]; string nm = bo.Name ?? "";
        double[] par = bo.Parent >= 0 && bo.Parent < M.Bones.Count && bo.Parent != b ? FoldBone(M, bo.Parent, D, done) : null;
        double a = 0, yaw = 0;
        if (bo.World != null && (nm.EndsWith("_L") || nm.EndsWith("_R"))) {
            // une paire sur deux un peu plus couchée, pour que les trois paires ne soient pas des copies
            if (nm.StartsWith("Arm_") && nm.Length == 9 && nm[6] == '1') { a = FOLD_ARM + (nm[4] == 'B' ? 7 : 0); yaw = nm.EndsWith("_L") ? -FOLD_YAW : FOLD_YAW; }
            else if (nm.StartsWith("Wrist_")) a = FOLD_WRIST;
            else if (nm.StartsWith("Finger_") && nm.Contains("_1_")) a = FOLD_FINGER;
        }
        if (a == 0) return D[b] = par;
        double ca = Math.Cos(a * Math.PI / 180), sa = Math.Sin(a * Math.PI / 180), cb = Math.Cos(yaw * Math.PI / 180), sb = Math.Sin(yaw * Math.PI / 180);
        // R = Ry(lacet) · Rx(bascule) : « vers le bas » part vers l'arrière (−Z), puis s'écarte un peu du flanc
        double[] R = { cb, sb * sa, sb * ca, 0, ca, -sa, -sb, cb * sa, cb * ca };
        double jx = bo.World[3], jy = bo.World[7], jz = bo.World[11];
        double[] L = { R[0], R[1], R[2], jx - (R[0] * jx + R[1] * jy + R[2] * jz), R[3], R[4], R[5], jy - (R[3] * jx + R[4] * jy + R[5] * jz), R[6], R[7], R[8], jz - (R[6] * jx + R[7] * jy + R[8] * jz) };
        if (par == null) return D[b] = L;
        double[] m = new double[12];
        for (int r = 0; r < 3; r++) {
            for (int k = 0; k < 3; k++) m[r * 4 + k] = par[r * 4] * L[k] + par[r * 4 + 1] * L[4 + k] + par[r * 4 + 2] * L[8 + k];
            m[r * 4 + 3] = par[r * 4] * L[3] + par[r * 4 + 1] * L[7] + par[r * 4 + 2] * L[11] + par[r * 4 + 3];
        }
        return D[b] = m;
    }
    static readonly double[] IDENT = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 };
    // p = x, y, z, nx, ny, nz d'un sommet déjà placé dans le modèle ; bi, bw : tampons de lecture
    static void Skin(double[][] D, Bfres B, BfModel M, BfShape S, BfVtx V, BfAttr I, BfAttr W, int i, float[] bi, float[] bw, double[] p, double[] m) {
        if (D == null) return;
        bool moved = false; double tot = 0;
        for (int k = 0; k < 12; k++) m[k] = 0;
        if (S.SkinCount == 0) { if (S.Bone < D.Length && D[S.Bone] != null) { Array.Copy(D[S.Bone], m, 12); moved = true; tot = 1; } }
        else {
            int ni = I != null ? B.Read(V, I, i, bi) : 0, nw = S.SkinCount > 1 && W != null ? B.Read(V, W, i, bw) : 0;
            int cnt = Math.Min(S.SkinCount, ni);
            for (int k = 0; k < cnt; k++) {
                double wt = S.SkinCount == 1 || nw == 0 ? (k == 0 ? 1 : 0) : (k < nw ? bw[k] : 0);
                if (wt <= 0) continue;
                int mi = (int)bi[k]; int bn = mi < M.MatrixToBone.Length ? M.MatrixToBone[mi] : -1;
                double[] d = bn >= 0 && bn < D.Length && D[bn] != null ? D[bn] : IDENT;
                if (d != IDENT) moved = true;
                for (int q = 0; q < 12; q++) m[q] += wt * d[q];
                tot += wt;
            }
        }
        if (!moved || tot < 1e-6) return;
        for (int q = 0; q < 12; q++) m[q] /= tot;
        double x = p[0], y = p[1], z = p[2], nx = p[3], ny = p[4], nz = p[5];
        p[0] = m[0] * x + m[1] * y + m[2] * z + m[3]; p[1] = m[4] * x + m[5] * y + m[6] * z + m[7]; p[2] = m[8] * x + m[9] * y + m[10] * z + m[11];
        p[3] = m[0] * nx + m[1] * ny + m[2] * nz; p[4] = m[4] * nx + m[5] * ny + m[6] * nz; p[5] = m[8] * nx + m[9] * ny + m[10] * nz;
    }

    static void Full(FileStream fs, Spec sp, string outDir) {
        CultureInfo ci = CultureInfo.InvariantCulture;
        int io, vo, isz, vsz;
        byte[] d = McFile.DecompressMC(Rom.Read(fs, sp.Full), out io, out vo, out isz, out vsz);
        Bfres B = new Bfres(d, io); BfModel M = B.Models[0];
        List<float> pos = new List<float>(), uv = new List<float>(); List<sbyte> nrm = new List<sbyte>(); List<byte> col = new List<byte>();
        List<Tex2> used = new List<Tex2>(); Dictionary<int, List<int>> byTex = new Dictionary<int, List<int>>();
        float[] o = new float[4], w = new float[4], skw = new float[4]; double[] c = new double[3], pv = new double[6], pm = new double[12];
        double[][] fold = FoldLegs(M);
        foreach (BfShape S in M.Shapes) {
            if (sp.Horn != null && S.Name.Contains("Horn_Model") && !S.Name.StartsWith(sp.Horn)) continue;
            BfVtx V = M.Vtx[S.Vtx]; BfAttr P = V.Find("_p0"), N = V.Find("_n0"), I = V.Find("_i0"), U = V.Find("_u0"), W = V.Find("_w0");
            if (P == null || S.Meshes.Count == 0 || S.Meshes[0].Prim != 3) continue;
            string alb = S.Material < M.Albedo.Count ? M.Albedo[S.Material] : "";
            if (sp.Element != null) alb = alb.Replace("Dummy_Body", "Enemy_Dragon_" + sp.Element + "_Body").Replace("Dummy_Eye", "Enemy_Dragon_Eye_" + sp.Element);
            // les piquants du dos ont leur propre texture (le matériau le dit par ses autres textures, « _Horn_Nrm », « _Horn_Emc »)
            string mat = S.Material < M.Materials.Count ? M.Materials[S.Material] : "", smp = S.Material < M.Samplers.Count ? M.Samplers[S.Material] : "";
            if (sp.Element != null && mat == "Mt_HornBody") alb = "Enemy_Dragon_" + sp.Element + "_Horn_Alb";
            Tex2 T = alb == "" ? null : Load2(fs, alb, outDir);
            // Quel jeu de coordonnées de texture ? Chaque forme en a deux ou trois et le fichier ne dit pas simplement lequel va
            // avec la texture de couleur. On essaie chacun, répété ou en miroir, et on garde celui dont les triangles tombent
            // le moins sur le fond de la texture ; à égalité, le second jeu si le matériau a deux textures de couleur, sinon le premier.
            bool mirror = false;
            if (T != null) {
                FillOf(T);
                BfMesh X1 = S.Meshes[0]; double bestScore = 9; string log = ""; float[] ta = new float[4], tb = new float[4], tc = new float[4];
                List<BfAttr> cands = new List<BfAttr>(); foreach (BfAttr A in V.Attrs) if (A.Name.StartsWith("_u")) cands.Add(A);
                if (smp.Contains("_a1=")) { BfAttr u1 = V.Find("_u1"); if (u1 != null) { cands.Remove(u1); cands.Insert(0, u1); } }
                foreach (BfAttr A in cands) for (int mi = 0; mi < 2; mi++) {
                    int bad = 0, tot = 0;
                    for (int i = 0; i + 2 < X1.Count; i += 3) {
                        B.Read(V, A, B.Index(X1, i) + X1.First, ta); B.Read(V, A, B.Index(X1, i + 1) + X1.First, tb); B.Read(V, A, B.Index(X1, i + 2) + X1.First, tc);
                        // quatre points par triangle : le centre et un point vers chaque sommet
                        for (int q = 0; q < 4; q++) {
                            double wa = q == 1 ? 0.6 : q == 0 ? 1 / 3.0 : 0.2, wb = q == 2 ? 0.6 : q == 0 ? 1 / 3.0 : 0.2, wc = 1 - wa - wb;
                            tot++; if (OnFill(T, ta[0] * wa + tb[0] * wb + tc[0] * wc, ta[1] * wa + tb[1] * wb + tc[1] * wc, mi == 1)) bad++;
                        }
                    }
                    double score = tot == 0 ? 1 : bad / (double)tot;
                    log += string.Format(ci, " {0}{1} {2:P1}", A.Name, mi == 1 ? "m" : "", score);
                    if (score < bestScore - 0.004) { bestScore = score; U = A; mirror = mi == 1; }
                }
                Console.WriteLine(string.Format(ci, "  {0} : {1} (fond {2:P0}) |{3} -> {4}{5}", S.Name, alb, T.FillPart, log, U == null ? "?" : U.Name, mirror ? " en miroir" : ""));
            }
            if (T == null) Console.WriteLine("  " + S.Name + " : texture " + alb + " illisible, gris");
            else if (!used.Contains(T)) {
                T.Id = used.Count; used.Add(T);
                if (alb.EndsWith("_Alb")) {
                    Tex2 E = Load2(fs, alb.Substring(0, alb.Length - 3) + "Emc", outDir);
                    // Nedrac et Rordrac n'ont pas de lueur à eux : le corps est le même modèle, ils prennent le masque d'Ordrac
                    if (E == null && sp.Element != null && alb.EndsWith("_Body_Alb")) E = Load2(fs, "Enemy_Dragon_Fire_Body_Emc", outDir);
                    if (E == null && sp.Element != null && alb.EndsWith("_Horn_Alb")) E = Load2(fs, "Enemy_Dragon_Fire_Horn_Emc", outDir);
                    if (E != null) T.Emc = E.File;
                }
            }
            double[] rigid = S.SkinCount == 0 && S.Bone < M.Bones.Count ? M.Bones[S.Bone].World : null;
            int first = pos.Count / 3;
            for (int i = 0; i < V.Count; i++) {
                B.Read(V, P, i, o); double x = o[0], y = o[1], z = o[2];
                double nx = 0, ny = 1, nz = 0;
                if (N != null && B.Read(V, N, i, o) >= 3) { nx = o[0]; ny = o[1]; nz = o[2]; }
                double[] t = rigid;
                if (S.SkinCount == 1 && I != null && B.Read(V, I, i, w) > 0) { int mi = (int)w[0]; if (mi < M.MatrixToBone.Length && M.MatrixToBone[mi] < M.Bones.Count) t = M.Bones[M.MatrixToBone[mi]].World; }
                if (t != null) {
                    double X = t[0] * x + t[1] * y + t[2] * z + t[3], Y = t[4] * x + t[5] * y + t[6] * z + t[7], Z = t[8] * x + t[9] * y + t[10] * z + t[11];
                    double NX = t[0] * nx + t[1] * ny + t[2] * nz, NY = t[4] * nx + t[5] * ny + t[6] * nz, NZ = t[8] * nx + t[9] * ny + t[10] * nz;
                    x = X; y = Y; z = Z; nx = NX; ny = NY; nz = NZ;
                }
                if (fold != null) { pv[0] = x; pv[1] = y; pv[2] = z; pv[3] = nx; pv[4] = ny; pv[5] = nz; Skin(fold, B, M, S, V, I, W, i, w, skw, pv, pm); x = pv[0]; y = pv[1]; z = pv[2]; nx = pv[3]; ny = pv[4]; nz = pv[5]; }
                double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz); if (nl < 1e-6) { nx = 0; ny = 1; nz = 0; nl = 1; }
                pos.Add((float)x); pos.Add((float)y); pos.Add((float)z);
                nrm.Add((sbyte)Math.Round(nx / nl * 127)); nrm.Add((sbyte)Math.Round(ny / nl * 127)); nrm.Add((sbyte)Math.Round(nz / nl * 127)); nrm.Add(0);
                double tu = 0, tv = 0;
                if (U != null && B.Read(V, U, i, o) >= 2 && !float.IsNaN(o[0]) && !float.IsNaN(o[1])) { tu = o[0]; tv = o[1]; }
                if (T != null) Sample(T.T, Fold(tu, mirror), Fold(tv, mirror), c); else { c[0] = c[1] = c[2] = 110; }
                Lift(c, GAIN);
                col.Add((byte)Math.Round(c[0])); col.Add((byte)Math.Round(c[1])); col.Add((byte)Math.Round(c[2])); col.Add(255);
                uv.Add((float)tu); uv.Add((float)tv);
            }
            BfMesh X0 = S.Meshes[0]; int key = T == null ? -1 : T.Id * 2 + (mirror ? 1 : 0);
            List<int> li; if (!byTex.TryGetValue(key, out li)) byTex[key] = li = new List<int>();
            for (int i = 0; i + 2 < X0.Count; i += 3) for (int k = 0; k < 3; k++) li.Add(first + B.Index(X0, i + k) + X0.First);
        }
        List<int> idx = new List<int>(); System.Text.StringBuilder js = new System.Text.StringBuilder("{\"tex\":[");
        for (int i = 0; i < used.Count; i++) js.Append(i > 0 ? "," : "").Append("{\"f\":\"").Append(used[i].File).Append("\",\"cut\":").Append(used[i].Cut ? 1 : 0).Append(used[i].Emc != null ? ",\"e\":\"" + used[i].Emc + "\"" : "").Append('}');
        js.Append("],\"lueur\":[").Append(sp.Element == "Fire" ? "1,0.40,0.10" : sp.Element == "Ice" ? "0.50,0.85,1" : sp.Element == "Thunder" ? "0.80,1,0.35" : "1,0.90,0.60").Append("],\"groupes\":[");
        List<int> keys = new List<int>(byTex.Keys); keys.Sort(); bool firstG = true;
        foreach (int k in keys) { js.Append(firstG ? "" : ",").Append('[').Append(k < 0 ? -1 : k >> 1).Append(',').Append(idx.Count).Append(',').Append(byTex[k].Count).Append(',').Append(k < 0 ? 0 : k & 1).Append(']'); firstG = false; idx.AddRange(byTex[k]); }
        js.Append("]}");
        File.WriteAllText(Path.Combine(outDir, sp.Actor + ".hd.json"), js.ToString());
        string outPath = Path.Combine(outDir, sp.Actor + ".hd.bin");
        using (BinaryWriter bw = new BinaryWriter(File.Create(outPath))) {
            bw.Write(new byte[] { (byte)'D', (byte)'R', (byte)'G', (byte)'2' }); bw.Write(pos.Count / 3); bw.Write(idx.Count);
            foreach (float f in pos) bw.Write(f);
            foreach (sbyte s in nrm) bw.Write(s);
            foreach (byte b in col) bw.Write(b);
            foreach (float f in uv) bw.Write(f);
            foreach (int u in idx) bw.Write(u);
        }
        Console.WriteLine(string.Format(ci, "{0} (complet) : {1} sommets, {2} triangles, {3} textures, {4} octets", sp.Actor, pos.Count / 3, idx.Count / 3, used.Count, new FileInfo(outPath).Length));
    }

    public static int Main(string[] a) {
        if (a.Length < 1) { Console.WriteLine("usage : dragon3d <dossier de sortie> [dossier png]"); return 1; }
        pngDir = a.Length > 1 ? a[1] : null;
        Zstd.Init(); Rom.LoadIndex();
        if (a[0] == "tex" && a.Length > 2) {      // dragon3d.exe tex <dossier> <texture>… : les écrit en PNG, pour les regarder
            using (FileStream fs = Rom.Open()) { Rom.LoadDicts(fs); Directory.CreateDirectory(a[1]); for (int i = 2; i < a.Length; i++) if (Load2(fs, a[i], a[1]) == null) Console.WriteLine(a[i] + " : illisible"); }
            return 0;
        }
        if (a[0] == "info") {      // formes des modèles complets : nom, matériau, texture, sommets, triangles par niveau, étendue
            using (FileStream fs = Rom.Open()) {
                Rom.LoadDicts(fs);
                foreach (string file in new[] { "Model/Enemy_Dragon.Enemy_Dragon.bfres.mc", "Model/Enemy_Dragon_Light.Enemy_Dragon_Light.bfres.mc" }) {
                    int io, vo, isz, vsz;
                    byte[] d = McFile.DecompressMC(Rom.Read(fs, file), out io, out vo, out isz, out vsz);
                    Bfres B = new Bfres(d, io);
                    Console.WriteLine(file + " : " + B.Models.Count + " modele(s)");
                    foreach (BfModel M in B.Models) {
                        Console.WriteLine(" modele : " + M.Shapes.Count + " formes, " + M.Bones.Count + " os");
                        if (a.Length > 1 && a[1] == "os") {      // le squelette : os, parent, position au repos
                            for (int bi = 0; bi < M.Bones.Count; bi++) { BfBone b = M.Bones[bi]; if (b.World == null) continue;
                                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  os {0} {1} < {2} ({3:F1}, {4:F1}, {5:F1})", bi, b.Name, b.Parent >= 0 && b.Parent < M.Bones.Count ? M.Bones[b.Parent].Name : "-", b.World[3], b.World[7], b.World[11])); }
                            continue;
                        }
                        float[] o = new float[4];
                        foreach (BfShape S in M.Shapes) {
                            BfVtx V = M.Vtx[S.Vtx]; BfAttr P = V.Find("_p0");
                            double[] mn = { 1e9, 1e9, 1e9 }, mx = { -1e9, -1e9, -1e9 };
                            double[] rg = S.SkinCount == 0 && S.Bone < M.Bones.Count ? M.Bones[S.Bone].World : null;
                            if (P != null) for (int i = 0; i < V.Count; i++) { B.Read(V, P, i, o); double x = o[0], y = o[1], z = o[2]; if (rg != null) { double X = rg[0] * x + rg[1] * y + rg[2] * z + rg[3], Y = rg[4] * x + rg[5] * y + rg[6] * z + rg[7], Z = rg[8] * x + rg[9] * y + rg[10] * z + rg[11]; x = X; y = Y; z = Z; } double[] q = { x, y, z }; for (int k = 0; k < 3; k++) { if (q[k] < mn[k]) mn[k] = q[k]; if (q[k] > mx[k]) mx[k] = q[k]; } }
                            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0} | {1} | {2} | {3} sommets, niveaux {4}, peau {5} | x {6:F0}..{7:F0} y {8:F0}..{9:F0} z {10:F0}..{11:F0}",
                                S.Name, S.Material < M.Materials.Count ? M.Materials[S.Material] : "?", S.Material < M.Albedo.Count ? M.Albedo[S.Material] : "?", V.Count,
                                string.Join("/", S.Meshes.ConvertAll(q => (q.Count / 3).ToString()).ToArray()), S.SkinCount, mn[0], mx[0], mn[1], mx[1], mn[2], mx[2]));
                            // échantillonneurs du matériau, puis l'étendue de chaque jeu de coordonnées de texture
                            string extra = "      " + (S.Material < M.Samplers.Count ? M.Samplers[S.Material] : "") + " |";
                            foreach (BfAttr A in V.Attrs) {
                                if (!A.Name.StartsWith("_u")) { extra += " " + A.Name; continue; }
                                double u0 = 1e9, u1 = -1e9, v0 = 1e9, v1 = -1e9;
                                for (int i = 0; i < V.Count; i++) { B.Read(V, A, i, o); if (o[0] < u0) u0 = o[0]; if (o[0] > u1) u1 = o[0]; if (o[1] < v0) v0 = o[1]; if (o[1] > v1) v1 = o[1]; }
                                extra += string.Format(CultureInfo.InvariantCulture, " {0}[fmt {1:X}] u {2:F2}..{3:F2} v {4:F2}..{5:F2}", A.Name, A.Format, u0, u1, v0, v1);
                            }
                            Console.WriteLine(extra);
                        }
                    }
                }
            }
            return 0;
        }
        Directory.CreateDirectory(a[0]);
        Spec[] specs = {
            new Spec { Actor = "Enemy_Dragon_Fire", File = "Model/Enemy_Dragon_Far.Enemy_Dragon_Far.bfres.mc", Element = "Fire", Horn = "Horn_Model", Full = "Model/Enemy_Dragon.Enemy_Dragon.bfres.mc" },
            new Spec { Actor = "Enemy_Dragon_Ice", File = "Model/Enemy_Dragon_Far.Enemy_Dragon_Far.bfres.mc", Element = "Ice", Horn = "Ice_Horn_Model", Full = "Model/Enemy_Dragon.Enemy_Dragon.bfres.mc" },
            new Spec { Actor = "Enemy_Dragon_Electric", File = "Model/Enemy_Dragon_Far.Enemy_Dragon_Far.bfres.mc", Element = "Thunder", Horn = "Thunder_Horn_Model", Full = "Model/Enemy_Dragon.Enemy_Dragon.bfres.mc" },
            new Spec { Actor = "Enemy_Dragon_Light_001", File = "Model/Enemy_Dragon_Light.Enemy_Dragon_Light_Far.bfres.mc", Full = "Model/Enemy_Dragon_Light.Enemy_Dragon_Light.bfres.mc" },
        };
        CultureInfo ci = CultureInfo.InvariantCulture;
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            foreach (Spec sp in specs) {
                int io, vo, isz, vsz;
                byte[] d = McFile.DecompressMC(Rom.Read(fs, sp.File), out io, out vo, out isz, out vsz);
                Bfres B = new Bfres(d, io); BfModel M = B.Models[0];
                List<float> pos = new List<float>(); List<sbyte> nrm = new List<sbyte>(); List<byte> col = new List<byte>(); List<ushort> idx = new List<ushort>();
                float[] o = new float[4], w = new float[4], skw = new float[4]; double[] c = new double[3], pv = new double[6], pm = new double[12];
        double[][] fold = FoldLegs(M);
                double[] mn = { 1e9, 1e9, 1e9 }, mx = { -1e9, -1e9, -1e9 };
                // gain commun au dragon : le même pour toutes ses textures, pour garder leurs écarts de clarté
                double gain = GAIN;
                foreach (BfShape S in M.Shapes) {
                    // les cornes des deux autres dragons sont dans le même modèle
                    if (sp.Horn != null && S.Name.Contains("Horn_Model") && !S.Name.StartsWith(sp.Horn)) continue;
                    BfVtx V = M.Vtx[S.Vtx]; BfAttr P = V.Find("_p0"), N = V.Find("_n0"), I = V.Find("_i0"), U = V.Find("_u0"), W = V.Find("_w0");
                    if (P == null || S.Meshes.Count == 0) continue;
                    string alb = S.Material < M.Albedo.Count ? M.Albedo[S.Material] : "";
                    if (sp.Element != null) alb = alb.Replace("Far_Dummy_Body", "Far_Enemy_Dragon_" + sp.Element + "_Body").Replace("Far_Dummy_Eye", "Far_Enemy_Dragon_Eye_" + sp.Element);
                    Tex T = alb == "" ? null : Load(fs, alb);
                    if (T == null) Console.WriteLine("  " + S.Name + " : texture " + alb + " illisible, gris");
                    double[] rigid = S.SkinCount == 0 && S.Bone < M.Bones.Count ? M.Bones[S.Bone].World : null;
                    int first = pos.Count / 3; double sx0 = 1e9, sx1 = -1e9;
                    if (first + V.Count > 65535) throw new Exception("trop de sommets pour des indices sur 16 bits");
                    for (int i = 0; i < V.Count; i++) {
                        B.Read(V, P, i, o); double x = o[0], y = o[1], z = o[2];
                        double nx = 0, ny = 1, nz = 0;
                        if (N != null && B.Read(V, N, i, o) >= 3) { nx = o[0]; ny = o[1]; nz = o[2]; }
                        double[] t = rigid;
                        if (S.SkinCount == 1 && I != null && B.Read(V, I, i, w) > 0) { int mi = (int)w[0]; if (mi < M.MatrixToBone.Length && M.MatrixToBone[mi] < M.Bones.Count) t = M.Bones[M.MatrixToBone[mi]].World; }
                        if (t != null) {
                            double X = t[0] * x + t[1] * y + t[2] * z + t[3], Y = t[4] * x + t[5] * y + t[6] * z + t[7], Z = t[8] * x + t[9] * y + t[10] * z + t[11];
                            double NX = t[0] * nx + t[1] * ny + t[2] * nz, NY = t[4] * nx + t[5] * ny + t[6] * nz, NZ = t[8] * nx + t[9] * ny + t[10] * nz;
                            x = X; y = Y; z = Z; nx = NX; ny = NY; nz = NZ;
                        }
                        if (fold != null) { pv[0] = x; pv[1] = y; pv[2] = z; pv[3] = nx; pv[4] = ny; pv[5] = nz; Skin(fold, B, M, S, V, I, W, i, w, skw, pv, pm); x = pv[0]; y = pv[1]; z = pv[2]; nx = pv[3]; ny = pv[4]; nz = pv[5]; }
                        double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz); if (nl < 1e-6) { nx = 0; ny = 1; nz = 0; nl = 1; }
                        pos.Add((float)x); pos.Add((float)y); pos.Add((float)z);
                        nrm.Add((sbyte)Math.Round(nx / nl * 127)); nrm.Add((sbyte)Math.Round(ny / nl * 127)); nrm.Add((sbyte)Math.Round(nz / nl * 127)); nrm.Add(0);
                        if (T != null && U != null && B.Read(V, U, i, o) >= 2) Sample(T, o[0], o[1], c); else { c[0] = c[1] = c[2] = 110; }
                        Lift(c, gain);
                        col.Add((byte)Math.Round(c[0])); col.Add((byte)Math.Round(c[1])); col.Add((byte)Math.Round(c[2])); col.Add(255);
                        if (x < mn[0]) mn[0] = x; if (x > mx[0]) mx[0] = x; if (y < mn[1]) mn[1] = y; if (y > mx[1]) mx[1] = y; if (z < mn[2]) mn[2] = z; if (z > mx[2]) mx[2] = z;
                        if (x < sx0) sx0 = x; if (x > sx1) sx1 = x;
                    }
                    BfMesh X0 = S.Meshes[0];
                    for (int i = 0; i + 2 < X0.Count; i += 3) for (int k = 0; k < 3; k++) idx.Add((ushort)(first + B.Index(X0, i + k) + X0.First));
                    Console.WriteLine(string.Format(ci, "  {0} : {1} sommets, {2} triangles, x {3:F1}..{4:F1}, texture {5}", S.Name, V.Count, X0.Count / 3, sx0, sx1, alb));
                }
                string outPath = Path.Combine(a[0], sp.Actor + ".bin");
                using (BinaryWriter bw = new BinaryWriter(File.Create(outPath))) {
                    bw.Write(new byte[] { (byte)'D', (byte)'R', (byte)'G', (byte)'1' }); bw.Write(pos.Count / 3); bw.Write(idx.Count);
                    foreach (float f in pos) bw.Write(f);
                    foreach (sbyte s in nrm) bw.Write(s);
                    foreach (byte b in col) bw.Write(b);
                    foreach (ushort u in idx) bw.Write(u);
                }
                Console.WriteLine(string.Format(ci, "{0} : {1} sommets, {2} triangles, x {3:F1}..{4:F1}, y {5:F1}..{6:F1}, z {7:F1}..{8:F1}, {9} octets",
                    sp.Actor, pos.Count / 3, idx.Count / 3, mn[0], mx[0], mn[1], mx[1], mn[2], mx[2], new FileInfo(outPath).Length));
            }
            foreach (Spec sp in specs) Full(fs, sp, a[0]);
        }
        return 0;
    }
}
