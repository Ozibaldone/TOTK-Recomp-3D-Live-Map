// Exporte les structures (bâtiments, ruines, ponts, rochers posés…) : modèles 3D et emplacements.
//   structures.exe <dossier de sortie> [niveau de détail, défaut 1] [taille minimale en m, défaut 1.5] [surface | ciel | profondeurs] [arbres] [stats]
// Avec « arbres », seuls les arbres sont exportés (dans un dossier à part : site/data/…/arbres), feuillage compris.
// Chaque modèle d'arbre est suivi d'une version simplifiée (Proxy) pour les vues lointaines : son nombre d'indices est le 13e champ.
// Sorties : modeles.bin (sommets de 12 octets puis indices u32), instances.bin (matrices 3 x 4), structures.json ;
// pour le ciel, en plus, hauteurs.bin : altitude du dessus des îles (grille 1024 x 1024 sur 16 km, u16 en décimètres, 0 = vide).
// Compiler avec export.cs (lecture du relief : classe Terrain).
using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

public static class Structures {
    class Model { public byte[] Ub; public int Id, V0, VN, I0, IN, PN, PN2, PN3; public double[] Min = new double[3], Size = new double[3], C = new double[3]; public double R; public string Name; public bool Empty, Fade; public double[] Foot; public float[] Pos; public int[] Idx; public byte[] Vb, Ib; }
    class Inst { public Model M; public double[] T; public float[] X = new float[12]; public double Reach, Size; }

    static readonly string[] INCLUDE = { "FldObj_", "TwnObj", "DgnObj_", "Obj_", "SpObj_", "MinusObj_", "CaveObj_", "SkyObj_", "CaveEntrance", "UnitedActor", "RBox_" };      // RBox_ : générateurs d'artéfacts
    static readonly Regex EXCLUDE = new Regex("^MinusObj_(Plant_|TreeGeneralleaf|GiganticPlant|RootsMushroom)|^Obj_(Tree|Plant|Tumbleweed|Mushroom|Grass|Flower|Bush|Ivy|Liana|Fern|WaterPlant|Weed|Leaf|Cactus)|CornFlower|DamagePlant|CaveObj_Decoration|Korok|EnemyTrace|Pinecone|RedMoon|_Far$|Effect|PointLight|LightSource|LightShaft|LightBom|Smoke|Fog|FirePillar|Flame|Lensflare|Water(Plane|Fall|fall|Grass|Plant|Tap)|BaseWater|SludgeFall|HotWater|Cloud|Mist|Aurora|SpiderWeb|Spiderweb|Insect|Navi|Shadow|Collision|Occlud");
    static readonly Regex SKIP_MAT = new Regex("Seal|Decal|Shadow|^Mt_Glow|Lensflare|Occlu|_Nuki|(?<!Dungeon)Water|Effect|Smoke|Fog|Cloud|Mist|SpiderWeb|Spiderweb|Ivy|Leaf|Leaves|WildGrass|Treeleaf|Moss_.*Alpha|Proxy");
    // Mode « arbres » : seulement les arbres (écartés de l'export normal), feuillage compris, vers un dossier à part.
    static readonly Regex TREE = new Regex("^(Obj_Tree|Obj_PlantTree|MinusObj_Tree|MinusObj_GiganticPlant|TwnObj_.*TreePalm)");
    static readonly Regex TREE_NOT = new Regex("_Far$|Collision|Korok");
    static readonly Regex SKIP_MAT_TREE = new Regex("Seal|Decal|Shadow|^Mt_Glow|Lensflare|Occlu|_Nuki|Water|Effect|Smoke|Fog|Cloud|Mist|SpiderWeb|Spiderweb|Proxy");
    static bool trees;
    // Mode « eau » : seulement les plans d'eau et les cascades posés comme des objets (écartés de l'export normal), vers un dossier à part.
    // « BaseWater » : la surface des lacs des îles du ciel et des bassins du domaine Zora. Les variantes « Dirty » (eau souillée
    // avant une quête) doublent au même endroit la variante propre : on ne garde que celle-ci.
    // Les pierres flottantes « WaterFallStone » du Plateau du Prélude céleste et les filets d'eau qui en tombent par trois sont
    // dans les données mais pas dans le jeu tel qu'on le parcourt (vérifié par l'utilisateur sur place) : les pierres sont
    // écartées (EXCLUDE) et, en mode « eau », toute cascade posée à moins de STONE_R m d'une pierre l'est aussi (DropStoneFalls).
    // Chaque pierre porte aussi un petit carré d'eau (FldObj_WaterPlane_A_01, 8 m de portée, posé à moins d'un mètre de son
    // axe) : sans la pierre il flottait seul dans le ciel. Il part avec elle ; les étangs, bien plus grands, restent.
    static List<double[]> stones = new List<double[]>(); const double STONE_R = 22, STONE_POOL_R = 3, STONE_POOL_MAX = 12;
    static void DropStoneFalls() {
        Regex fall = new Regex("Fall|fall"); int n = insts.Count;
        if (Environment.GetEnvironmentVariable("PIERRES") != null) foreach (Inst I in insts) { if (fall.IsMatch(I.M.Name)) continue; double best = 1e9, by = 0; foreach (double[] s in stones) { double dx = I.T[0] - s[0], dz = I.T[2] - s[1], d = Math.Sqrt(dx * dx + dz * dz); if (d < best) { best = d; by = I.T[1] - s[2]; } } if (best < 60) Console.WriteLine("  plan " + I.M.Name + " x=" + I.T[0].ToString("F0") + " y=" + I.T[1].ToString("F0") + " z=" + I.T[2].ToString("F0") + " portee=" + I.Reach.ToString("F1") + " pierre a " + best.ToString("F1") + " m, dy=" + by.ToString("F1")); }
        insts.RemoveAll(I => { bool f = fall.IsMatch(I.M.Name); if (!f && I.Reach >= STONE_POOL_MAX) return false; double r = f ? STONE_R : STONE_POOL_R; foreach (double[] s in stones) { double dx = I.T[0] - s[0], dz = I.T[2] - s[1]; if (dx * dx + dz * dz < r * r) return true; } return false; });
        Console.WriteLine("pierres flottantes : " + stones.Count + ", " + (n - insts.Count) + " cascades, ecumes et carres d'eau retires avec elles");
    }
    static readonly Regex WATER = new Regex("Water(Plane|Fall(?!Stone)|fall)|SludgeFall|BaseWater");
    static readonly Regex WATER_NOT = new Regex("_Far$|Collision|Dirty|Dummy");
    static readonly Regex SKIP_MAT_WATER = new Regex("Seal|Decal|Shadow|Lensflare|Occlu|Proxy|^(?!.*([Ww]ater|Sludge))");      // ne garde que l'eau (pas les rochers du modèle)
    // Couleur de l'eau : écume au pied des cascades, chute, plan d'eau.
    // Des teintes proches de celles des rivières du relief : trop claires, les cascades juraient avec elles.
    static int WaterColor(string mat, string model) {
        if (model.IndexOf("BaseWater") >= 0 || model.IndexOf("WaterPlane") >= 0) return 0x3A86AE;
        if (mat.IndexOf("Bottom") >= 0 || model.IndexOf("Bottom") >= 0 || model.IndexOf("Seal") >= 0) return 0x7DB7D6;
        if (mat.IndexOf("Fall") >= 0 || mat.IndexOf("fall") >= 0 || mat.IndexOf("Sludge") >= 0) return 0x6AA9CC;
        return 0x3A86AE;
    }
    // Cascades qui finissent dans le vide (bord d'une île, château d'Hyrule) : dans le jeu elles se dissipent en brume, ici
    // leur bas coupé net se voyait. On les reconnaît à ce que rien ne les reçoit : ni le sol, ni une écume ou un plan d'eau
    // posé à leur pied. Elles passent sur une copie du modèle marquée « fondu » (mêmes sommets, champ 14 du modèle), que le
    // site efface vers le bas.
    static void FadeFalls() {
        Regex fall = new Regex("Fall|fall"), foot = new Regex("Bottom|Seal|Plane|BaseWater");
        List<Inst> land = new List<Inst>(); Dictionary<Model, Model> twin = new Dictionary<Model, Model>(); int falls = 0, faded = 0;
        foreach (Inst I in insts) if (foot.IsMatch(I.M.Name)) land.Add(I);
        foreach (Inst I in insts) {
            Model m = I.M; float[] X = I.X;
            if (foot.IsMatch(m.Name) || !fall.IsMatch(m.Name) || m.Foot == null) continue;
            double h = m.Size[1] * Math.Sqrt(X[1] * X[1] + X[5] * X[5] + X[9] * X[9]);
            if (h < 12) continue;
            falls++;
            double fx = X[0] * m.Foot[0] + X[1] * m.Foot[1] + X[2] * m.Foot[2] + X[3], fy = X[4] * m.Foot[0] + X[5] * m.Foot[1] + X[6] * m.Foot[2] + X[7], fz = X[8] * m.Foot[0] + X[9] * m.Foot[1] + X[10] * m.Foot[2] + X[11];
            bool lands = fy - Ground(fx, fz) < 25;
            foreach (Inst J in land) {
                if (lands) break;
                double dx = J.T[0] - fx, dz = J.T[2] - fz, dy = fy - J.T[1];
                if (dx * dx + dz * dz < (J.Reach + 6) * (J.Reach + 6) && dy < 12 && dy > -0.35 * h - 10) lands = true;
            }
            if (lands) continue;
            Model t;
            if (!twin.TryGetValue(m, out t)) {
                t = new Model(); t.Name = m.Name; t.V0 = m.V0; t.VN = m.VN; t.I0 = m.I0; t.IN = m.IN; t.PN = m.PN; t.PN2 = m.PN2; t.Min = m.Min; t.Size = m.Size; t.C = m.C; t.R = m.R; t.Fade = true;
                t.Id = modelList.Count; modelList.Add(t); twin[m] = t;
            }
            I.M = t; faded++;
        }
        Console.WriteLine("cascades : " + falls + ", dont " + faded + " finissent dans le vide (fondu)");
    }
    static bool water, statsOn;
    static Dictionary<string, int> keptMat = new Dictionary<string, int>(); static Dictionary<string, string> keptModel = new Dictionary<string, string>();
    // Couleur d'un matériau d'arbre : le feuillage d'après l'espèce (nom du modèle), le reste comme du bois.
    static readonly Regex WOODY = new Regex("Bark|Trunk|Wood|Stump|Root|Section|Ring|Branch(?!.*Leaf)", RegexOptions.IgnoreCase);
    static readonly Regex LEAFY = new Regex("Leaf|Leaves|Needle|Frond|Flower|Blossom|Fruit|Ivy|Moss|Grass|Tropical|Plant", RegexOptions.IgnoreCase);
    static bool TreeLeaf(string mat) { return LEAFY.IsMatch(mat) && !WOODY.IsMatch(mat) || mat.IndexOf("Leafbranch", StringComparison.OrdinalIgnoreCase) >= 0; }

    // Arbre vu de loin : une forme de révolution (K tranches, N côtés) qui épouse un nuage de points, fermée aux deux bouts.
    // pc : part des points d'une tranche à l'intérieur du rayon retenu. Les sommets sont ajoutés au modèle, les indices à pidx.
    static void Lathe(List<float> pos, List<sbyte> nrm, List<int> col, List<int> pidx, List<double[]> pts, int color, int K, int N, double pc) {
        if (pts.Count < 3) return;
        double cx = 0, cz = 0, y0 = 1e30, y1 = -1e30;
        foreach (double[] p in pts) { cx += p[0]; cz += p[2]; y0 = Math.Min(y0, p[1]); y1 = Math.Max(y1, p[1]); }
        cx /= pts.Count; cz /= pts.Count;
        if (y1 - y0 < 1e-3) return;
        double band = (y1 - y0) / K; double[] rad = new double[K + 1];
        for (int i = 0; i <= K; i++) {
            double yc = y0 + band * i; List<double> rs = new List<double>();
            foreach (double[] p in pts) if (Math.Abs(p[1] - yc) <= band * 0.6) rs.Add(Math.Sqrt((p[0] - cx) * (p[0] - cx) + (p[2] - cz) * (p[2] - cz)));
            if (rs.Count == 0) { rad[i] = -1; continue; }
            rs.Sort(); rad[i] = rs[Math.Min(rs.Count - 1, (int)(rs.Count * pc))];
        }
        for (int i = 0; i <= K; i++) if (rad[i] < 0) rad[i] = i > 0 ? rad[i - 1] : 0;
        int b = pos.Count / 3;
        for (int i = 0; i <= K; i++) for (int j = 0; j < N; j++) {
            double a = 2 * Math.PI * j / N, ca = Math.Cos(a), sa = Math.Sin(a);
            double slope = (rad[Math.Max(i - 1, 0)] - rad[Math.Min(i + 1, K)]) / (2 * band), l = Math.Sqrt(1 + slope * slope);
            pos.Add((float)(cx + ca * rad[i])); pos.Add((float)(y0 + band * i)); pos.Add((float)(cz + sa * rad[i]));
            nrm.Add((sbyte)Math.Round(ca / l * 127)); nrm.Add((sbyte)Math.Round(slope / l * 127)); nrm.Add((sbyte)Math.Round(sa / l * 127));
            col.Add(color);
        }
        pos.Add((float)cx); pos.Add((float)y0); pos.Add((float)cz); nrm.Add(0); nrm.Add(-127); nrm.Add(0); col.Add(color);
        pos.Add((float)cx); pos.Add((float)y1); pos.Add((float)cz); nrm.Add(0); nrm.Add(127); nrm.Add(0); col.Add(color);
        int lo = b + (K + 1) * N, hi = lo + 1;
        for (int j = 0; j < N; j++) {
            int j1 = (j + 1) % N;
            for (int i = 0; i < K; i++) {
                int p00 = b + i * N + j, p01 = b + i * N + j1, p10 = p00 + N, p11 = p01 + N;
                pidx.Add(p00); pidx.Add(p10); pidx.Add(p01); pidx.Add(p01); pidx.Add(p10); pidx.Add(p11);
            }
            pidx.Add(lo); pidx.Add(b + j); pidx.Add(b + j1);
            pidx.Add(hi); pidx.Add(b + K * N + j1); pidx.Add(b + K * N + j);
        }
    }
    // Version simplifiée d'un arbre (une soixantaine de triangles) : un houppier qui épouse le feuillage, un tronc à 4 pans.
    // Version allégée d'un modèle pour les vues lointaines : les sommets d'une même case d'une grille (N cases sur le plus
    // long côté, 2 au moins sur les autres) sont fondus en un seul, les triangles aplatis ou en double sont retirés.
    // N'ajoute rien et rend 0 si le résultat dépasse `max` triangles ; sinon rend le nombre de triangles.
    static int Cluster(List<float> pos, List<sbyte> nrm, List<int> col, List<int> idx, int nv, double[] mn, double[] size, int N, int max, List<int> pidx) {
        double big = Math.Max(size[0], Math.Max(size[1], size[2]));
        int[] n = new int[3];
        for (int k = 0; k < 3; k++) n[k] = Math.Max(2, Math.Min(N, (int)Math.Ceiling(N * size[k] / big)));
        Dictionary<int, int> cell = new Dictionary<int, int>(); List<double[]> acc = new List<double[]>(); int[] vc = new int[nv];
        for (int i = 0; i < nv; i++) {
            int key = 0;
            for (int k = 0; k < 3; k++) { int c = (int)((pos[i * 3 + k] - mn[k]) / size[k] * n[k]); if (c >= n[k]) c = n[k] - 1; if (c < 0) c = 0; key = key * 64 + c; }
            int id; if (!cell.TryGetValue(key, out id)) { id = acc.Count; cell[key] = id; acc.Add(new double[17]); }
            double[] a = acc[id];
            for (int k = 0; k < 3; k++) a[k] += pos[i * 3 + k];
            a[9]++; vc[i] = id;
        }
        // Normale et couleur : seulement les faces tournées vers l'extérieur (sinon l'intérieur d'une cabane annule l'éclairage
        // et assombrit la couleur). L'extérieur se juge depuis le centre du modèle, pris au quart de sa hauteur.
        double[] ctr = { mn[0] + size[0] / 2, mn[1] + size[1] / 4, mn[2] + size[2] / 2 };
        for (int i = 0; i < nv; i++) {
            double[] a = acc[vc[i]]; double dot = 0;
            for (int k = 0; k < 3; k++) dot += (a[k] / a[9] - ctr[k]) * nrm[i * 3 + k];
            int r = (col[i] >> 16) & 255, g = (col[i] >> 8) & 255, bl = col[i] & 255;
            a[11] += r; a[12] += g; a[13] += bl;
            if (dot < 0) continue;
            for (int k = 0; k < 3; k++) a[3 + k] += nrm[i * 3 + k];
            a[6] += r; a[7] += g; a[8] += bl; a[10]++;
        }
        foreach (double[] a in acc) {      // normale de chaque case, vers l'extérieur à défaut
            double l = Math.Sqrt(a[3] * a[3] + a[4] * a[4] + a[5] * a[5]);
            if (l < 1e-6) { for (int k = 0; k < 3; k++) a[3 + k] = a[k] / a[9] - ctr[k]; l = Math.Sqrt(a[3] * a[3] + a[4] * a[4] + a[5] * a[5]); }
            if (l < 1e-6) { a[14] = 0; a[15] = 1; a[16] = 0; } else for (int k = 0; k < 3; k++) a[14 + k] = a[3 + k] / l;
        }
        HashSet<long> seen = new HashSet<long>(); List<int> tri = new List<int>(); long M = acc.Count + 1;
        for (int i = 0; i + 2 < idx.Count; i += 3) {
            int a = vc[idx[i]], b = vc[idx[i + 1]], c = vc[idx[i + 2]];
            if (a == b || b == c || a == c) continue;
            int lo = Math.Min(a, Math.Min(b, c)), hi = Math.Max(a, Math.Max(b, c)), mid = a + b + c - lo - hi;
            if (!seen.Add((lo * M + mid) * M + hi)) continue;
            // sens du triangle accordé aux normales : le dessin retourne la normale des faces vues de dos
            double[] A = acc[a], B = acc[b], C = acc[c]; double[] u = new double[3], v = new double[3];
            for (int k = 0; k < 3; k++) { u[k] = B[k] / B[9] - A[k] / A[9]; v[k] = C[k] / C[9] - A[k] / A[9]; }
            double gx = u[1] * v[2] - u[2] * v[1], gy = u[2] * v[0] - u[0] * v[2], gz = u[0] * v[1] - u[1] * v[0];
            if (gx * (A[14] + B[14] + C[14]) + gy * (A[15] + B[15] + C[15]) + gz * (A[16] + B[16] + C[16]) < 0) { int t = b; b = c; c = t; }
            tri.Add(a); tri.Add(b); tri.Add(c);
        }
        if (tri.Count == 0 || tri.Count / 3 > max) return 0;
        int[] at = new int[acc.Count]; for (int i = 0; i < at.Length; i++) at[i] = -1;
        foreach (int t in tri) {
            if (at[t] < 0) {
                double[] a = acc[t]; at[t] = pos.Count / 3;
                for (int k = 0; k < 3; k++) pos.Add((float)(a[k] / a[9]));
                for (int k = 0; k < 3; k++) nrm.Add((sbyte)Math.Round(a[14 + k] * 127));
                double cn = a[10] > 0 ? a[10] : a[9]; int co = a[10] > 0 ? 6 : 11;
                col.Add(((int)Math.Round(a[co] / cn) << 16) | ((int)Math.Round(a[co + 1] / cn) << 8) | (int)Math.Round(a[co + 2] / cn));
            }
            pidx.Add(at[t]);
        }
        return tri.Count / 3;
    }

    static void Proxy(List<float> pos, List<sbyte> nrm, List<int> col, List<bool> leaf, List<int> pidx) {
        int nv = pos.Count / 3; List<double[]> L = new List<double[]>(), Wd = new List<double[]>();
        long[] lc = new long[3], wc = new long[3];
        for (int i = 0; i < nv; i++) {
            double[] p = { pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2] };
            if (leaf[i]) { L.Add(p); for (int k = 0; k < 3; k++) lc[k] += (col[i] >> (16 - 8 * k)) & 255; }
            else { Wd.Add(p); for (int k = 0; k < 3; k++) wc[k] += (col[i] >> (16 - 8 * k)) & 255; }
        }
        int lcol = L.Count > 0 ? (int)(lc[0] / L.Count) << 16 | (int)(lc[1] / L.Count) << 8 | (int)(lc[2] / L.Count) : 0;
        int wcol = Wd.Count > 0 ? (int)(wc[0] / Wd.Count) << 16 | (int)(wc[1] / Wd.Count) << 8 | (int)(wc[2] / Wd.Count) : 0;
        if (L.Count < 3) { Lathe(pos, nrm, col, pidx, Wd, wcol, 4, 6, 0.8); return; }      // arbre mort, souche, cactus : une seule forme
        Lathe(pos, nrm, col, pidx, L, lcol, 4, 6, 0.8);
        double y0 = 1e30, y1 = -1e30; foreach (double[] p in L) { y0 = Math.Min(y0, p[1]); y1 = Math.Max(y1, p[1]); }
        double top = y0 + 0.3 * (y1 - y0); List<double[]> T = new List<double[]>();
        foreach (double[] p in Wd) if (p[1] < top) T.Add(p);
        Lathe(pos, nrm, col, pidx, T, wcol, 1, 4, 0.5);
    }
    static int TreeColor(string mat, string model) {
        string k = model + " " + mat;
        bool leaf = TreeLeaf(mat);
        if (mat.Contains("Coral")) return 0xD08A80;
        if (!leaf) {
            if (k.Contains("Burned")) return 0x2E2A28;
            if (k.Contains("Ghost")) return 0x8A8F92;
            if (k.Contains("Birch")) return 0xCFCABB;
            if (k.Contains("Snow")) return 0x8E8A84;
            if (k.Contains("Palm") || k.Contains("Baobab")) return 0x7A6648;
            if (k.Contains("Cactus")) return 0x5E8A4A;
            if (k.Contains("Minus") || k.Contains("Gigantic")) return 0x4A4452;
            return 0x5E4630;
        }
        if (k.Contains("Snow")) return 0xC4D2CC;
        if (k.Contains("Maple")) return 0xB85A2A;
        if (k.Contains("Cherry") || k.Contains("Ume")) return 0xE0A4B6;
        if (k.Contains("Dead") || k.Contains("Burned") || k.Contains("Wither")) return 0x7A6A48;
        if (k.Contains("Ghost")) return 0x9AA6A0;
        if (k.Contains("Birch")) return 0x8FA648;
        if (k.Contains("Coniferous") || k.Contains("Pine")) return 0x2F5A38;
        if (k.Contains("Palm") || k.Contains("Tropical") || k.Contains("Banana") || k.Contains("Jungle")) return 0x4A8A3A;
        if (k.Contains("Minus") || k.Contains("Gigantic")) return 0x3E5A6A;
        if (k.Contains("Sky")) return 0xB8A848;
        if (k.Contains("Chemical")) return 0x6A7A3A;
        return 0x4C7A36;
    }
    // Ne sont écartés que les calques (« Seal », « Decal »), les effets, l'eau et le feuillage : les noms contenant « Grass », « Sky », « Spider », « Light »…
    // désignent presque toujours de la matière pleine (dessus herbeux des falaises, roche céleste, murs), et les écarter trouait les modèles.

    // Couleur d'un matériau d'après son nom (pas de textures dans la carte) : sRGB 0-255.
    static readonly string[] PAL_KEY = {
        "YellowOcher", "SkyTemple", "MarbleWhite", "SkyBase", "SkyRock", "SkyIsland", "BlackGrass", "Glass", "Snow", "Ice", "Lava", "Magma", "Gold", "Copper", "Bronze", "Rust", "Iron", "Metal", "Steel", "Roof", "Tile", "Brick", "Plaster", "Stucco", "WhiteWall", "Cloth", "Fabric", "Tent", "Flag", "Carpet", "Rope",
        "Bark", "Trunk", "Wood", "Log", "Plank", "Board", "Bamboo", "Straw", "Thatch", "Hay", "Sand", "Desert", "Gerudo", "Soil", "Mud", "Dirt", "Ground", "Earth", "Moss", "Plant", "Bone", "Zonau", "Zonai", "Sheikah", "Shrine",
        "Crystal", "Ore", "Coral", "DeathMt", "Volcano", "Goron", "Zora", "Rito", "Cliff", "Rock", "Stone", "Ruin", "Wall", "Pillar", "Floor", "Concrete", "Marble", "Grass", "Tree" };
    static readonly int[] PAL_RGB = {
        0xC4A86E, 0xD6D0BC, 0xD8D3C4, 0xB9A982, 0xB3A47E, 0xB9A982, 0x4E4E40, 0x9FB8C4, 0xE8EEF2, 0xBFE0EE, 0xD2491C, 0xD2491C, 0xC9A23A, 0xB0703C, 0x8C6A3C, 0x7A4A30, 0x6E6E72, 0x7C7F86, 0x7C7F86, 0x8A4A3A, 0x9A6A54, 0x9C5E48, 0xD8CFBC, 0xD8CFBC, 0xDAD4C6, 0xB89A78, 0xB89A78, 0xC8B48C, 0xB84A3C, 0x9A4038, 0x8E7650,
        0x5E4630, 0x5E4630, 0x8A6844, 0x7A5A3A, 0x94704A, 0x94704A, 0x9AA060, 0xC2A860, 0xB89C58, 0xC2A860, 0xCDB98A, 0xCDB98A, 0xC8A878, 0x6E5A44, 0x5E5040, 0x6E5A44, 0x74684E, 0x74684E, 0x5E7A44, 0x5A7C42, 0xD8D0B8, 0x8FA089, 0x8FA089, 0x6A7480, 0x6A8A90,
        0x8FD0D8, 0x70788C, 0xD08A80, 0x5A4A44, 0x5A4A44, 0x8A6A50, 0x7FA0B0, 0xC0A888, 0x857C70, 0x8A8378, 0x938D82, 0x9A9486, 0xA29C90, 0x9E988C, 0x8E8A80, 0x9A9A96, 0xCFCBC2, 0x5E8040, 0x5E4630 };
    // Couleur d'un matériau : la moyenne de sa texture de couleur (textures.cs) ; à défaut, la palette par nom ci-dessus.
    static bool palette;      // « palette » : anciennes couleurs, sans lire les textures
    static int texHit, texMiss; static Dictionary<string, int> missTex = new Dictionary<string, int>();
    static int TexColor(FileStream fs, string alb, string mat) {
        // la roche des îles du ciel garde sa palette ocre : ses textures sont grises (c'est la lumière du jeu qui la dore)
        if (!palette) for (int i = 0; i < SKY_KEYS; i++) if (mat.IndexOf(PAL_KEY[i], StringComparison.OrdinalIgnoreCase) >= 0) { texMiss++; return PAL_RGB[i]; }
        int c = palette || alb == "" ? -1 : TexGo.Average(fs, alb);
        if (c < 0) { texMiss++; if (alb != "") { int n; missTex.TryGetValue(alb, out n); missTex[alb] = n + 1; } return Color(mat); }
        texHit++;
        // La moyenne brute est sombre et terne : dans le jeu c'est l'éclairage qui la relève. On l'éclaircit et on ravive sa teinte.
        double r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255, gain = Math.Max(1, Math.Min(TEX_GAIN, 232 / Math.Max(1, Math.Max(r, Math.Max(g, b)))));
        r *= gain; g *= gain; b *= gain;
        double l = 0.30 * r + 0.59 * g + 0.11 * b;
        r = Math.Max(0, Math.Min(255, l + (r - l) * TEX_SAT)); g = Math.Max(0, Math.Min(255, l + (g - l) * TEX_SAT)); b = Math.Max(0, Math.Min(255, l + (b - l) * TEX_SAT));
        return ((int)Math.Round(r) << 16) | ((int)Math.Round(g) << 8) | (int)Math.Round(b);
    }
    const int SKY_KEYS = 6;      // premières clés de PAL_KEY : la roche et la pierre des îles du ciel
    const double TEX_GAIN = 1.7, TEX_SAT = 1.25;
    static int Color(string mat) {
        for (int i = 0; i < PAL_KEY.Length; i++) if (mat.IndexOf(PAL_KEY[i], StringComparison.OrdinalIgnoreCase) >= 0) return PAL_RGB[i];
        return 0x9A958A;
    }

    static Dictionary<string, string> modelFile = new Dictionary<string, string>();
    static Dictionary<string, Model> models = new Dictionary<string, Model>();      // par fichier de modèle
    static List<Model> modelList = new List<Model>();
    static Dictionary<string, string> actorModel = new Dictionary<string, string>();
    static FileStream vOut, iOut, uOut; static int vTotal, iTotal, lod = 1; static long trisAll;

    // Option « tex=<dossier> » (case « Vraies textures ») : l'export écrit aussi uv.bin, 12 octets par sommet dans l'ordre de
    // modeles.bin (u, v en float32, couche de la texture en u16, 2 octets libres), et tient à jour <dossier>/liste.txt, la
    // liste des textures de couleur rencontrées, commune à tous les exports : la couche est le rang dans cette liste
    // (65535 = pas de texture : versions allégées, texture absente ou de format non lu). Voir Atlas pour le tableau.
    static HashSet<string> cutSet = new HashSet<string>();      // textures de feuillage (decoupe.txt) : leur transparence est gardée
    const int SEAL_COVER = 50;          // % d'opacité moyenne de la texture à partir duquel un calque fondu est une nappe
    static Dictionary<string, int> coverOf = new Dictionary<string, int>();
    // Opacité moyenne (0 à 100) de la texture de couleur d'un matériau ; -1 si elle ne se lit pas.
    static int Cover(FileStream fs, string alb) {
        int c;
        if (alb == "") return -1;
        if (coverOf.TryGetValue(alb, out c)) return c;
        c = -1;
        try { int w, h; byte[] px = TexGo.Pixels(fs, alb, 32, out w, out h, true); if (px != null && w * h > 0) { long s = 0; for (int i = 3; i < w * h * 4; i += 4) s += px[i]; c = (int)(s * 100 / (255L * w * h)); } } catch (Exception) { }
        coverOf[alb] = c;
        return c;
    }
    const double SEAL_LIFT = 0.03;      // m : de combien un calque gardé est poussé le long de sa normale
    static int liftCount;
    static string texDir; static List<string> texList = new List<string>(); static Dictionary<string, int> texIdx = new Dictionary<string, int>();
    static int Layer(FileStream fs, string alb) {
        if (texDir == null || alb == "") return 65535;
        int i;
        if (texIdx.TryGetValue(alb, out i)) return i;
        i = TexGo.Average(fs, alb) < 0 || texList.Count >= 65000 ? 65535 : texList.Count;
        if (i != 65535) texList.Add(alb);
        texIdx[alb] = i; return i;
    }

    // « structures.exe <dossier des textures> <côté> atlas [apercu] » : écrit <dossier>/textures.bin, toutes les textures de
    // liste.txt ramenées à un carré de <côté> pixels et compressées en BC1 avec leurs mips (jusqu'à 4 pixels) :
    // « TXA1 », côté, nombre de couches, nombre de mips, puis mip par mip toutes les couches à la suite.
    // Chaque texture est divisée par sa couleur moyenne (0,5 = la moyenne) : à l'affichage elle module la couleur du
    // matériau déjà réglée par TexColor, au lieu de la remplacer. « apercu » écrit aussi apercu.png (100 textures, pour vérifier).
    static int Atlas(string dir, int T, bool preview) {
        Zstd.Init(); Rom.LoadIndex();
        string[] names = File.ReadAllLines(Path.Combine(dir, "liste.txt"));
        int levels = 0; for (int s = T; s >= 4; s >>= 1) levels++;
        long[] off = new long[levels]; long total = 16;
        for (int l = 0; l < levels; l++) { off[l] = total; total += (long)names.Length * ((T >> l) * (T >> l) / 2); }
        int bad = 0; const int PV = 96; int pvStep = Math.Max(1, names.Length / 100);
        // Feuillages (decoupe.txt, noté par l'export des arbres) : la transparence est gardée, en BC1 « à trou » (bloc à trois
        // teintes + vide). D'un mip au suivant le seuil est choisi pour garder la même part de pixels pleins qu'au mip 0,
        // sinon les feuillages s'éclaircissent de loin.
        HashSet<string> cut = new HashSet<string>(); string cf = Path.Combine(dir, "decoupe.txt");
        if (File.Exists(cf)) foreach (string s in File.ReadAllLines(cf)) if (s != "") cut.Add(s);
        int nCut = 0; System.Drawing.Bitmap bmpCut = preview ? new System.Drawing.Bitmap(PV * 10, PV * 10) : null;
        System.Drawing.Bitmap bmp = preview ? new System.Drawing.Bitmap(PV * 10, PV * 10) : null;
        using (FileStream fs = Rom.Open()) using (FileStream o = new FileStream(Path.Combine(dir, "textures.bin"), FileMode.Create)) {
            Rom.LoadDicts(fs);
            o.SetLength(total);
            byte[] head = new byte[16]; head[0] = (byte)'T'; head[1] = (byte)'X'; head[2] = (byte)'A'; head[3] = (byte)'1';
            Buffer.BlockCopy(BitConverter.GetBytes(T), 0, head, 4, 4); Buffer.BlockCopy(BitConverter.GetBytes(names.Length), 0, head, 8, 4); Buffer.BlockCopy(BitConverter.GetBytes(levels), 0, head, 12, 4);
            o.Write(head, 0, 16);
            for (int i = 0; i < names.Length; i++) {
                int w = 0, h = 0; byte[] src = null;
                try { src = TexGo.Pixels(fs, names[i], T, out w, out h, cut.Contains(names[i])); } catch (Exception e) { Console.Error.WriteLine(names[i] + " : " + e.Message); }
                float[] img = new float[T * T * 3], alp = null;
                if (src != null && cut.Contains(names[i])) {
                    int tr = 0; for (int k = 3; k < src.Length; k += 4) if (src[k] < 128) tr++;
                    double part = tr / (src.Length / 4.0);
                    if (part > 0.02 && part < 0.98) alp = new float[T * T];
                    else Console.WriteLine("  sans découpe : " + names[i] + " (" + (part * 100).ToString("F0") + " % de vide)");
                }
                if (src == null) { bad++; for (int k = 0; k < img.Length; k++) img[k] = 0.5f; }
                else {
                    // Noir pur = vide : fond des textures découpées (brins de paille, franges) dont le masque est ailleurs. Dessiné
                    // tel quel, il faisait des taches noires sur les toits de chaume ; ces pixels prennent la couleur du matériau.
                    if (alp == null) for (int k = 0; k + 3 < src.Length; k += 4) if (src[k] <= 8 && src[k + 1] <= 8 && src[k + 2] <= 8) src[k + 3] = 0;
                    double[] sum = new double[4];
                    for (int k = 0; k + 3 < src.Length; k += 4) { double a = src[k + 3] / 255.0 + 0.001; sum[0] += src[k] * a; sum[1] += src[k + 1] * a; sum[2] += src[k + 2] * a; sum[3] += a; }
                    double[] avg = { Math.Max(4, sum[0] / sum[3]), Math.Max(4, sum[1] / sum[3]), Math.Max(4, sum[2] / sum[3]) };
                    for (int y = 0; y < T; y++) {
                        int y0 = y * h / T, y1 = Math.Max(y0 + 1, (y + 1) * h / T);
                        for (int x = 0; x < T; x++) {
                            int x0 = x * w / T, x1 = Math.Max(x0 + 1, (x + 1) * w / T);
                            double r = 0, g = 0, b = 0, a = 0;
                            for (int yy = y0; yy < y1; yy++) for (int xx = x0; xx < x1; xx++) { int k = (yy * w + xx) * 4; double q = src[k + 3] / 255.0; r += src[k] * q; g += src[k + 1] * q; b += src[k + 2] * q; a += q; }
                            int d = (y * T + x) * 3;
                            if (alp != null) {
                                alp[y * T + x] = (float)(a / ((y1 - y0) * (x1 - x0)));
                                if (bmpCut != null && nCut < 100 && x * PV / T != (x + 1) * PV / T && y * PV / T != (y + 1) * PV / T) {
                                    double q = alp[y * T + x] >= 0.5 ? 1 : 0, aa = Math.Max(a, 1e-6);
                                    bmpCut.SetPixel(nCut % 10 * PV + x * PV / T, nCut / 10 * PV + y * PV / T, System.Drawing.Color.FromArgb((int)(Math.Min(255, r / aa) * q + 255 * (1 - q)), (int)(Math.Min(255, g / aa) * q), (int)(Math.Min(255, b / aa) * q + 255 * (1 - q))));
                                }
                            }
                            if (a < 0.05 * (y1 - y0) * (x1 - x0)) { img[d] = img[d + 1] = img[d + 2] = 0.5f; r = avg[0]; g = avg[1]; b = avg[2]; a = 1; }      // pixel vide : la moyenne
                            else { img[d] = (float)Math.Min(1, r / a / avg[0] * 0.5); img[d + 1] = (float)Math.Min(1, g / a / avg[1] * 0.5); img[d + 2] = (float)Math.Min(1, b / a / avg[2] * 0.5); }
                            if (bmp != null && i % pvStep == 0 && i / pvStep < 100 && x * PV / T != (x + 1) * PV / T && y * PV / T != (y + 1) * PV / T) {
                                int t = i / pvStep;
                                bmp.SetPixel(t % 10 * PV + x * PV / T, t / 10 * PV + y * PV / T, System.Drawing.Color.FromArgb((int)Math.Min(255, r / a), (int)Math.Min(255, g / a), (int)Math.Min(255, b / a)));
                            }
                        }
                    }
                }
                double cover = 0; if (alp != null) { nCut++; for (int k = 0; k < alp.Length; k++) if (alp[k] >= 0.5f) cover++; cover /= alp.Length; }
                for (int l = 0; l < levels; l++) {
                    int Sz = T >> l; bool[] hole = null;
                    if (alp != null) {
                        float th = 0.5f;
                        if (l > 0) { float[] so = (float[])alp.Clone(); Array.Sort(so); th = Math.Max(0.04f, so[Math.Min(so.Length - 1, Math.Max(0, (int)Math.Round((1 - cover) * so.Length)))]); }
                        hole = new bool[Sz * Sz]; for (int k = 0; k < hole.Length; k++) hole[k] = alp[k] < th;
                    }
                    byte[] blk = Bc1Encode(img, Sz, hole);
                    o.Position = off[l] + (long)i * (Sz * Sz / 2); o.Write(blk, 0, blk.Length);
                    if (l + 1 < levels) {
                        int H2 = Sz / 2; float[] nx = new float[H2 * H2 * 3];
                        for (int y = 0; y < H2; y++) for (int x = 0; x < H2; x++) for (int c = 0; c < 3; c++)
                            nx[(y * H2 + x) * 3 + c] = (img[(2 * y * Sz + 2 * x) * 3 + c] + img[(2 * y * Sz + 2 * x + 1) * 3 + c] + img[((2 * y + 1) * Sz + 2 * x) * 3 + c] + img[((2 * y + 1) * Sz + 2 * x + 1) * 3 + c]) * 0.25f;
                        img = nx;
                        if (alp != null) {
                            float[] na = new float[H2 * H2];
                            for (int y = 0; y < H2; y++) for (int x = 0; x < H2; x++) na[y * H2 + x] = (alp[2 * y * Sz + 2 * x] + alp[2 * y * Sz + 2 * x + 1] + alp[(2 * y + 1) * Sz + 2 * x] + alp[(2 * y + 1) * Sz + 2 * x + 1]) * 0.25f;
                            alp = na;
                        }
                    }
                }
            }
        }
        if (bmp != null) bmp.Save(Path.Combine(dir, "apercu.png"), System.Drawing.Imaging.ImageFormat.Png);
        if (bmpCut != null) bmpCut.Save(Path.Combine(dir, "decoupe.png"), System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine(names.Length + " textures de " + T + " px, " + levels + " mips, " + (total >> 20) + " Mo ; " + bad + " illisibles (gris) ; " + nCut + " feuillages découpés");
        return 0;
    }
    static int To565(double r, double g, double b) { return ((int)Math.Round(Math.Max(0, Math.Min(255, r)) * 31 / 255) << 11) | ((int)Math.Round(Math.Max(0, Math.Min(255, g)) * 63 / 255) << 5) | (int)Math.Round(Math.Max(0, Math.Min(255, b)) * 31 / 255); }
    // Compression BC1 simple : dans chaque bloc de 4 x 4, les deux couleurs extrêmes sont les coins de la boîte des couleurs
    // (coins choisis selon le sens où les canaux varient ensemble), chaque pixel prend la plus proche des quatre teintes.
    // hole (facultatif) : pixels vides. Un bloc qui en contient passe en mode « trois teintes + vide » (c0 <= c1, indice 3
    // = transparent) ; les autres blocs restent opaques, y compris ceux d'une seule teinte (c0 = c1, indices à 0).
    static byte[] Bc1Encode(float[] img, int S, bool[] hole = null) {
        int nb = S / 4; byte[] o = new byte[nb * nb * 8]; double[] px = new double[48];
        for (int by = 0; by < nb; by++) for (int bx = 0; bx < nb; bx++) {
            int holes = 0; if (hole != null) for (int k = 0; k < 16; k++) if (hole[(by * 4 + k / 4) * S + bx * 4 + k % 4]) holes++;
            if (holes > 0) {
                int o2 = (by * nb + bx) * 8; uint b2 = 0; int e0 = 0, e1 = 0;
                if (holes == 16) b2 = 0xFFFFFFFF;
                else {
                    double[] lo = { 255, 255, 255 }, hi = { 0, 0, 0 };
                    for (int k = 0; k < 16; k++) { int pi = (by * 4 + k / 4) * S + bx * 4 + k % 4; if (hole[pi]) continue; for (int c = 0; c < 3; c++) { double v = img[pi * 3 + c] * 255; if (v < lo[c]) lo[c] = v; if (v > hi[c]) hi[c] = v; } }
                    e0 = To565(lo[0], lo[1], lo[2]); e1 = To565(hi[0], hi[1], hi[2]);
                    if (e0 > e1) { int tt = e0; e0 = e1; e1 = tt; }
                    double[] q = new double[9];
                    q[0] = (e0 >> 11) * 255.0 / 31; q[1] = ((e0 >> 5) & 63) * 255.0 / 63; q[2] = (e0 & 31) * 255.0 / 31;
                    q[3] = (e1 >> 11) * 255.0 / 31; q[4] = ((e1 >> 5) & 63) * 255.0 / 63; q[5] = (e1 & 31) * 255.0 / 31;
                    for (int c = 0; c < 3; c++) q[6 + c] = (q[c] + q[3 + c]) / 2;
                    for (int k = 0; k < 16; k++) {
                        int pi = (by * 4 + k / 4) * S + bx * 4 + k % 4, best = 3;
                        if (!hole[pi]) { double bd = 1e30; for (int j = 0; j < 3; j++) { double dr = img[pi * 3] * 255 - q[j * 3], dg = img[pi * 3 + 1] * 255 - q[j * 3 + 1], db = img[pi * 3 + 2] * 255 - q[j * 3 + 2], dd = dr * dr + dg * dg + db * db; if (dd < bd) { bd = dd; best = j; } } }
                        b2 |= (uint)best << (2 * k);
                    }
                }
                o[o2] = (byte)e0; o[o2 + 1] = (byte)(e0 >> 8); o[o2 + 2] = (byte)e1; o[o2 + 3] = (byte)(e1 >> 8);
                o[o2 + 4] = (byte)b2; o[o2 + 5] = (byte)(b2 >> 8); o[o2 + 6] = (byte)(b2 >> 16); o[o2 + 7] = (byte)(b2 >> 24);
                continue;
            }
            double[] mn = { 255, 255, 255 }, mx = { 0, 0, 0 }, mean = new double[3];
            for (int k = 0; k < 16; k++) for (int c = 0; c < 3; c++) {
                double v = img[((by * 4 + k / 4) * S + bx * 4 + k % 4) * 3 + c] * 255; px[k * 3 + c] = v; mean[c] += v / 16;
                if (v < mn[c]) mn[c] = v; if (v > mx[c]) mx[c] = v;
            }
            int big = mx[0] - mn[0] >= mx[1] - mn[1] && mx[0] - mn[0] >= mx[2] - mn[2] ? 0 : mx[1] - mn[1] >= mx[2] - mn[2] ? 1 : 2;
            double[] a = new double[3], b = new double[3];
            for (int c = 0; c < 3; c++) {
                double cov = 0; for (int k = 0; k < 16; k++) cov += (px[k * 3 + c] - mean[c]) * (px[k * 3 + big] - mean[big]);
                double inset = (mx[c] - mn[c]) / 16;
                if (cov >= 0) { a[c] = mx[c] - inset; b[c] = mn[c] + inset; } else { a[c] = mn[c] + inset; b[c] = mx[c] - inset; }
            }
            int c0 = To565(a[0], a[1], a[2]), c1 = To565(b[0], b[1], b[2]);
            if (c0 < c1) { int t = c0; c0 = c1; c1 = t; }
            uint bits = 0;
            if (c0 != c1) {
                double[] p = new double[12];
                p[0] = (c0 >> 11) * 255.0 / 31; p[1] = ((c0 >> 5) & 63) * 255.0 / 63; p[2] = (c0 & 31) * 255.0 / 31;
                p[3] = (c1 >> 11) * 255.0 / 31; p[4] = ((c1 >> 5) & 63) * 255.0 / 63; p[5] = (c1 & 31) * 255.0 / 31;
                for (int c = 0; c < 3; c++) { p[6 + c] = (2 * p[c] + p[3 + c]) / 3; p[9 + c] = (p[c] + 2 * p[3 + c]) / 3; }
                for (int k = 0; k < 16; k++) {
                    int best = 0; double bd = 1e30;
                    for (int q = 0; q < 4; q++) { double dr = px[k * 3] - p[q * 3], dg = px[k * 3 + 1] - p[q * 3 + 1], db = px[k * 3 + 2] - p[q * 3 + 2], dd = dr * dr + dg * dg + db * db; if (dd < bd) { bd = dd; best = q; } }
                    bits |= (uint)best << (2 * k);
                }
            }
            int oo = (by * nb + bx) * 8;
            o[oo] = (byte)c0; o[oo + 1] = (byte)(c0 >> 8); o[oo + 2] = (byte)c1; o[oo + 3] = (byte)(c1 >> 8);
            o[oo + 4] = (byte)bits; o[oo + 5] = (byte)(bits >> 8); o[oo + 6] = (byte)(bits >> 16); o[oo + 7] = (byte)(bits >> 24);
        }
        return o;
    }

    // Fichier de modèle d'un acteur : Component/ModelInfo de son paquet (FmdbName, ModelProjectName), sinon le modèle du même nom.
    static string ModelOf(FileStream fs, string actor) {
        string r;
        if (actorModel.TryGetValue(actor, out r)) return r;
        r = null;
        string pack = "Pack/Actor/" + actor + ".pack.zs";
        if (Rom.Index.ContainsKey(pack)) {
            try {
                foreach (KeyValuePair<string, byte[]> kv in Sarc.Files(Zstd.Decompress(Rom.Read(fs, pack)))) {
                    if (!kv.Key.StartsWith("Component/ModelInfo/")) continue;
                    BymlHash h = Byml.Parse(kv.Value) as BymlHash; object f, p;
                    if (h != null && h.TryGetValue("FmdbName", out f) && h.TryGetValue("ModelProjectName", out p)) {
                        string path = "Model/" + p + "." + f + ".bfres.mc";
                        if (Rom.Index.ContainsKey(path)) r = path;
                    }
                }
            } catch (Exception) { }
        }
        if (r == null) modelFile.TryGetValue(actor, out r);
        actorModel[actor] = r;
        return r;
    }

    static Model Load(FileStream fs, string path) {
        Model m;
        if (models.TryGetValue(path, out m)) return m;
        m = new Model(); m.Name = path.Substring(6, path.Length - 6 - 9); m.Empty = true;
        models[path] = m;
        try {
            int io, vo, isz, vsz;
            byte[] d = McFile.DecompressMC(Rom.Read(fs, path), out io, out vo, out isz, out vsz);
            Bfres B = new Bfres(d, io);
            List<float> pos = new List<float>(); List<sbyte> nrm = new List<sbyte>(); List<int> col = new List<int>(); List<int> idx = new List<int>(); List<bool> lf = new List<bool>(); List<int> pidx = new List<int>(), pidx2 = new List<int>(), idx1 = new List<int>(); List<float> uvs = new List<float>(); List<int> lay = new List<int>(); float[] tu = new float[4];
            bool both = lod == 0 && !trees && !water;      // export détaillé : on garde aussi le niveau 1 du jeu, comme palier (voir PN3)
            float[] o = new float[4], n = new float[4], w = new float[4];
            foreach (BfModel M in B.Models) foreach (BfShape S in M.Shapes) {
                string mat = S.Material < M.Materials.Count ? M.Materials[S.Material] : "";
                if (S.Meshes.Count == 0) continue;
                if (dbgModel != null && m.Name.Contains(dbgModel)) Console.WriteLine("  forme : " + mat + "  " + S.Meshes[0].Count / 3 + " triangles, niveaux " + string.Join("/", S.Meshes.ConvertAll(q => (q.Count / 3).ToString()).ToArray()) + ", os " + S.Bone + " influences " + S.SkinCount + ", prim " + S.Meshes[0].Prim + ((trees ? SKIP_MAT_TREE : water ? SKIP_MAT_WATER : SKIP_MAT).IsMatch(mat) ? "  [materiau ecarte]" : "") + "  couleur " + Color(mat).ToString("X6"));
                if ((trees ? SKIP_MAT_TREE : water ? SKIP_MAT_WATER : SKIP_MAT).IsMatch(mat)) { int sk; skipMat.TryGetValue(mat, out sk); skipMat[mat] = sk + S.Meshes[0].Count / 3; if (!skipModel.ContainsKey(mat)) skipModel[mat] = m.Name; continue; }
                // calques marqués par le jeu lui-même (BfModel.Seal) : même sort que ceux reconnus à leur nom
                // (BfModel.Seal). Les calques fondus (fissures, coulures, peintures : leur forme n'est que dans la transparence de
                // leur texture) sont écartés ; les autres (neige, mousse, toiles, bois) sont gardés mais décollés de leur support
                // (SEAL_LIFT, plus bas), sans quoi les deux surfaces confondues clignotent dès que la caméra bouge.
                // Parmi les fondus, ceux dont la texture est presque partout opaque (SEAL_COVER) sont des nappes : gardés aussi.
                int sealKind = !water && S.Material < M.Seal.Count ? M.Seal[S.Material] : 0;
                int cover = sealKind == 2 ? Cover(fs, S.Material < M.Albedo.Count ? M.Albedo[S.Material] : "") : 0;
                bool lift = sealKind == 1 || (sealKind == 2 && cover >= SEAL_COVER);
                if (sealKind == 2 && !lift) { string kk = "(calque fondu du jeu, opaque a " + cover + " %) " + mat; int sk; skipMat.TryGetValue(kk, out sk); skipMat[kk] = sk + S.Meshes[0].Count / 3; if (!skipModel.ContainsKey(kk)) skipModel[kk] = m.Name; continue; }
                if (!trees && !water && !palette && S.Material < M.Albedo.Count && M.Albedo[S.Material] != "") {
                    // Texture de couleur toute noire : image découpée par un masque rangé ailleurs (brins de paille des toits de
                    // Cocorico…). Sans le masque la forme sortait en carrés noirs pleins : on l'écarte.
                    int avg = TexGo.Average(fs, M.Albedo[S.Material]);
                    if (avg >= 0 && ((avg >> 16) & 255) <= 12 && ((avg >> 8) & 255) <= 12 && (avg & 255) <= 12) { string kk = "(texture noire) " + mat + " <" + M.Albedo[S.Material] + ">"; int sk; skipMat.TryGetValue(kk, out sk); skipMat[kk] = sk + S.Meshes[0].Count / 3; if (!skipModel.ContainsKey(kk)) skipModel[kk] = m.Name; continue; }
                }
                BfVtx V = M.Vtx[S.Vtx]; BfAttr P = V.Find("_p0"), N = V.Find("_n0"), I = V.Find("_i0");
                BfMesh X = S.Meshes[Math.Min(lod, S.Meshes.Count - 1)];
                if (trees || statsOn) { int km; keptMat.TryGetValue(mat, out km); keptMat[mat] = km + X.Count / 3; if (!keptModel.ContainsKey(mat)) keptModel[mat] = m.Name; }
                if (P == null || X.Prim != 3) { int sk; string kk = P == null ? "(sans position)" : "(primitive " + X.Prim + ")"; skipMat.TryGetValue(kk, out sk); skipMat[kk] = sk + X.Count / 3; if (!skipModel.ContainsKey(kk)) skipModel[kk] = m.Name; continue; }
                int color = trees ? TreeColor(mat, m.Name) : water ? WaterColor(mat, m.Name) : TexColor(fs, S.Material < M.Albedo.Count ? M.Albedo[S.Material] : "", mat); bool leafMat = trees && TreeLeaf(mat);
                BfAttr U = texDir == null ? null : V.Find("_u0"); int layer = U == null ? 65535 : Layer(fs, S.Material < M.Albedo.Count ? M.Albedo[S.Material] : "");
                if (leafMat && layer != 65535) cutSet.Add(M.Albedo[S.Material]);      // feuillage : texture à découper (voir Atlas)
                double[] bone = S.SkinCount == 0 && S.Bone < M.Bones.Count ? M.Bones[S.Bone].World : null;
                Dictionary<int, int> map = new Dictionary<int, int>();
                for (int pass = 0; pass < (both ? 2 : 1); pass++) {
                BfMesh Y = pass == 0 || S.Meshes.Count < 2 || S.Meshes[1].Prim != 3 ? X : S.Meshes[1]; List<int> dst = pass == 0 ? idx : idx1;
                for (int i = 0; i + 2 < Y.Count; i += 3) {
                    for (int k = 0; k < 3; k++) {
                        int ix = B.Index(Y, i + k) + Y.First, id;
                        if (!map.TryGetValue(ix, out id)) {
                            id = pos.Count / 3; map[ix] = id;
                            B.Read(V, P, ix, o);
                            n[0] = 0; n[1] = 1; n[2] = 0; if (N != null) B.Read(V, N, ix, n);
                            double[] t = bone;
                            if (S.SkinCount == 1 && I != null && B.Read(V, I, ix, w) > 0) { int mi = (int)w[0]; if (mi < M.MatrixToBone.Length && M.MatrixToBone[mi] < M.Bones.Count) t = M.Bones[M.MatrixToBone[mi]].World; }
                            double x = o[0], y = o[1], z = o[2], nx = n[0], ny = n[1], nz = n[2];
                            if (t != null) {
                                double tx = t[0] * x + t[1] * y + t[2] * z + t[3], ty = t[4] * x + t[5] * y + t[6] * z + t[7], tz = t[8] * x + t[9] * y + t[10] * z + t[11];
                                double mx = t[0] * nx + t[1] * ny + t[2] * nz, my = t[4] * nx + t[5] * ny + t[6] * nz, mz = t[8] * nx + t[9] * ny + t[10] * nz;
                                x = tx; y = ty; z = tz; nx = mx; ny = my; nz = mz;
                            }
                            double l = Math.Sqrt(nx * nx + ny * ny + nz * nz); if (l < 1e-9) { nx = 0; ny = 1; nz = 0; l = 1; }
                            if (lift) { x += nx / l * SEAL_LIFT; y += ny / l * SEAL_LIFT; z += nz / l * SEAL_LIFT; liftCount++; }
                            pos.Add((float)x); pos.Add((float)y); pos.Add((float)z);
                            nrm.Add((sbyte)Math.Round(nx / l * 127)); nrm.Add((sbyte)Math.Round(ny / l * 127)); nrm.Add((sbyte)Math.Round(nz / l * 127));
                            col.Add(color); lf.Add(leafMat);
                            if (texDir != null) {
                                tu[0] = tu[1] = 0; if (layer != 65535) B.Read(V, U, ix, tu);
                                if (float.IsNaN(tu[0]) || float.IsInfinity(tu[0]) || float.IsNaN(tu[1]) || float.IsInfinity(tu[1])) tu[0] = tu[1] = 0;
                                uvs.Add(tu[0]); uvs.Add(tu[1]); lay.Add(layer);
                            }
                        }
                        dst.Add(id);
                    }
                }
                }
            }
            int nv = pos.Count / 3;
            if (nv == 0 || idx.Count == 0) return m;
            double[] mn = { 1e30, 1e30, 1e30 }, mx2 = { -1e30, -1e30, -1e30 };
            for (int i = 0; i < pos.Count; i++) { int k = i % 3; if (float.IsNaN(pos[i]) || float.IsInfinity(pos[i])) return m; if (pos[i] < mn[k]) mn[k] = pos[i]; if (pos[i] > mx2[k]) mx2[k] = pos[i]; }
            double r2 = 0;
            for (int k = 0; k < 3; k++) { m.Min[k] = mn[k]; m.Size[k] = Math.Max(mx2[k] - mn[k], 1e-6); m.C[k] = (mn[k] + mx2[k]) / 2; r2 += (mx2[k] - mn[k]) * (mx2[k] - mn[k]) / 4; }
            if (carte == "ciel") { m.Pos = pos.ToArray(); m.Idx = idx.ToArray(); }
            if (water) {      // pied du modèle : centre de ses sommets les plus bas (voir FadeFalls)
                double[] f = new double[3]; int nf = 0;
                for (int i = 0; i < nv; i++) if (pos[i * 3 + 1] < mn[1] + 0.04 * m.Size[1] + 0.01) { for (int k = 0; k < 3; k++) f[k] += pos[i * 3 + k]; nf++; }
                if (nf > 0) { for (int k = 0; k < 3; k++) f[k] /= nf; m.Foot = f; }
            }
            if (trees) { Proxy(pos, nrm, col, lf, pidx); nv = pos.Count / 3; }      // sommets de la version simplifiée, à la suite
            if (idx1.Count > idx.Count * 0.8) idx1.Clear();      // palier inutile : presque autant de triangles que le modèle complet
            // deux versions allégées : moyenne (grille de 8), puis lointaine (grille de 4). Dans l'export détaillé elles partent
            // du niveau 1 du jeu, pour être les mêmes que celles de l'export léger (parties du niveau 0, elles pesaient moitié plus).
            List<int> src = idx1.Count > 0 ? idx1 : idx;
            if (!trees && !water && src.Count >= 240) {
                int full = src.Count / 3, mid = Cluster(pos, nrm, col, src, nv, mn, m.Size, 8, full / 2, pidx2);
                Cluster(pos, nrm, col, src, nv, mn, m.Size, 4, (mid > 0 ? mid : full) / 2, pidx);
                nv = pos.Count / 3;
            }
            m.R = Math.Sqrt(r2); m.Empty = false; m.VN = nv; m.IN = idx.Count; m.PN = pidx.Count; m.PN2 = pidx2.Count; m.PN3 = idx1.Count; m.Id = -1;
            {
                byte[] vb = new byte[nv * 12];
                for (int i = 0; i < nv; i++) {
                    for (int k = 0; k < 3; k++) {
                        int q = (int)Math.Round((pos[i * 3 + k] - m.Min[k]) / m.Size[k] * 65535); if (q < 0) q = 0; if (q > 65535) q = 65535;
                        vb[i * 12 + 2 * k] = (byte)q; vb[i * 12 + 2 * k + 1] = (byte)(q >> 8);
                        vb[i * 12 + 6 + k] = (byte)nrm[i * 3 + k];
                    }
                    vb[i * 12 + 9] = (byte)(col[i] >> 16); vb[i * 12 + 10] = (byte)(col[i] >> 8); vb[i * 12 + 11] = (byte)col[i];
                }
                idx.AddRange(pidx); idx.AddRange(pidx2); idx.AddRange(idx1);
                byte[] ib = new byte[idx.Count * 4];
                for (int i = 0; i < idx.Count; i++) { int v = idx[i]; ib[i * 4] = (byte)v; ib[i * 4 + 1] = (byte)(v >> 8); ib[i * 4 + 2] = (byte)(v >> 16); ib[i * 4 + 3] = (byte)(v >> 24); }
                m.Vb = vb; m.Ib = ib;
                if (texDir != null) {      // les sommets des versions allégées, ajoutés après coup, n'ont pas de texture
                    byte[] ub = new byte[nv * 12];
                    for (int i = 0; i < nv; i++) {
                        int L = i < lay.Count ? lay[i] : 65535;
                        if (i < lay.Count) { Buffer.BlockCopy(BitConverter.GetBytes(uvs[i * 2]), 0, ub, i * 12, 4); Buffer.BlockCopy(BitConverter.GetBytes(uvs[i * 2 + 1]), 0, ub, i * 12 + 4, 4); }
                        ub[i * 12 + 8] = (byte)L; ub[i * 12 + 9] = (byte)(L >> 8);
                    }
                    m.Ub = ub;
                }
            }
        } catch (Exception e) { Console.Error.WriteLine(path + " : " + e.Message); }
        return m;
    }

    // Un modèle n'est écrit dans modeles.bin qu'à son premier objet gardé (les modèles du ciel ne pèsent pas sur la Surface).
    static void Use(Model m) {
        if (m.Id >= 0) return;
        m.V0 = vTotal; m.I0 = iTotal;
        if (vOut != null) { vOut.Write(m.Vb, 0, m.Vb.Length); iOut.Write(m.Ib, 0, m.Ib.Length); }
        if (uOut != null) uOut.Write(m.Ub, 0, m.Ub.Length);
        m.Vb = null; m.Ib = null; m.Ub = null;
        vTotal += m.VN; iTotal += m.IN + m.PN + m.PN2 + m.PN3; m.Id = modelList.Count; modelList.Add(m);
    }

    static double[] Vec(BymlHash h, string k, double def) {
        object v; double[] r = { def, def, def };
        if (h.TryGetValue(k, out v)) { List<object> l = v as List<object>; if (l != null && l.Count >= 3) for (int i = 0; i < 3; i++) r[i] = Convert.ToDouble(l[i], CultureInfo.InvariantCulture); }
        return r;
    }
    static string N(double v) { return ((float)v).ToString("R", CultureInfo.InvariantCulture); }

    static List<Inst> insts = new List<Inst>();
    static Dictionary<string, int> seen = new Dictionary<string, int>(), noModel = new Dictionary<string, int>(), seenM = new Dictionary<string, int>();
    static HashSet<string> placed = new HashSet<string>();
    static Dictionary<string, int> exclName = new Dictionary<string, int>();
    static Dictionary<string, int> skipMat = new Dictionary<string, int>(); static Dictionary<string, string> skipModel = new Dictionary<string, string>();
    const double SKY_Y = 1050, SKY_LOW = 600, SKY_GAP = 200;
    static string carte = "surface"; static double yOff = 0;
    // Relief de la Surface (niveau 4 : un point tous les 3,9 m), pour reconnaître les îles célestes basses.
    const int GN = 4096; static float[] ground;
    static void LoadGround(FileStream fs) {
        ground = new float[GN * GN]; int n = 0;
        Regex re = new Regex("^TerrainArc/MainField/([0-9A-F])([0-9A-F]{8})[.]hght[.]ta[.]zs$");
        foreach (string p in new List<string>(Rom.Index.Keys)) {
            Match m = re.Match(p); if (!m.Success || Convert.ToInt32(m.Groups[1].Value, 16) > 4) continue;
            foreach (KeyValuePair<string, byte[]> kv in Sarc.Files(Zstd.Decompress(Rom.Read(fs, p)))) {
                string id = kv.Key.Substring(0, 10); if (Convert.ToInt32(id.Substring(1, 1), 16) != 4) continue;
                uint idx = Convert.ToUInt32(id.Substring(2), 16); int tx = 0, tz = 0;
                for (int b = 0; b < 16; b++) { tx |= (int)((idx >> (2 * b)) & 1) << b; tz |= (int)((idx >> (2 * b + 1)) & 1) << b; }
                ushort[] h = Terrain.Height(kv.Value); n++;
                for (int y = 0; y < 256; y++) for (int x = 0; x < 256; x++) ground[(tz * 256 + y) * GN + tx * 256 + x] = h[(y + 2) * 260 + x + 2] * (800f / 65536f);
            }
        }
        if (n < 100) throw new Exception("relief : seulement " + n + " tuiles de niveau 4");      // la mer du bord du monde n'a pas de tuile fine : altitude 0
    }
    static double Ground(double x, double z) {
        int i = (int)((x + 8000) / 16000 * GN), j = (int)((z + 8000) / 16000 * GN);
        if (i < 0 || j < 0 || i >= GN || j >= GN) return 0;
        return ground[j * GN + i];
    }
    // Un objet est « dans le ciel » au-dessus de SKY_Y, ou bien haut au-dessus du relief (îles célestes basses) ;
    // le château d'Hyrule, soulevé au-dessus de son gouffre, reste à la Surface.
    static bool IsSky(double x, double y, double z) {
        if (y > SKY_Y) return true;
        if (y < SKY_LOW || y - Ground(x, z) < SKY_GAP) return false;
        return Math.Abs(x + 254) > 600 || Math.Abs(z + 1012) > 600;
    }
    static string dbgModel;      // « modele=nom » : liste les formes et matériaux des modèles dont le nom contient ce texte (diagnostic)
    static bool dump;      // « detail » : avec pres=, écrit aussi toutes les propriétés de chaque acteur
    static string Dump(object o) {
        BymlHash h = o as BymlHash; List<object> l = o as List<object>;
        if (h != null) { StringBuilder sb = new StringBuilder("{"); foreach (KeyValuePair<string, object> kv in h) sb.Append(kv.Key).Append('=').Append(Dump(kv.Value)).Append(' '); return sb.Append('}').ToString(); }
        if (l != null) { StringBuilder sb = new StringBuilder("["); foreach (object x in l) sb.Append(Dump(x)).Append(' '); return sb.Append(']').ToString(); }
        return o == null ? "null" : Convert.ToString(o, CultureInfo.InvariantCulture);
    }
    static double nearX, nearZ, nearR;      // « pres=x,z,r » : liste tous les acteurs autour d'un point (diagnostic)
    // « poses=fichier » : écrit la pose (matrice 3 x 4, par lignes) de chaque acteur qui porte le nom d'un maillage de grotte
    // ou d'île (SkyIsland_*, Cave_*). grottes.exe s'en sert pour poser les maillages que le jeu range autour de l'origine.
    static string posesFile;
    static int small, mergedFiles, mergedObjs, dups, sky; static double minSize = 1.5;

    // Matrice 3 x 4 d'un acteur : rotation x échelle, puis translation.
    static double[] Mat(BymlHash h) {
        double[] T = Vec(h, "Translate", 0), R = Vec(h, "Rotate", 0), S = Vec(h, "Scale", 1), X = new double[12];
        double cx = Math.Cos(R[0]), sx = Math.Sin(R[0]), cy = Math.Cos(R[1]), sy = Math.Sin(R[1]), cz = Math.Cos(R[2]), sz = Math.Sin(R[2]);
        double[] r = { cy * cz, sx * sy * cz - cx * sz, cx * sy * cz + sx * sz, cy * sz, sx * sy * sz + cx * cz, cx * sy * sz - sx * cz, -sy, sx * cy, cx * cy };
        for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) X[i * 4 + j] = r[i * 3 + j] * S[j]; X[i * 4 + 3] = T[i]; }
        return X;
    }
    static double[] Mul(double[] A, double[] B) {
        double[] X = new double[12];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 4; j++) X[i * 4 + j] = A[i * 4] * B[j] + A[i * 4 + 1] * B[4 + j] + A[i * 4 + 2] * B[8 + j] + (j == 3 ? A[i * 4 + 3] : 0);
        return X;
    }

    // Pose les acteurs d'une liste. Les acteurs « MergedActor… » renvoient à un autre fichier (Dynamic/BancPath) dont les
    // acteurs sont placés par rapport à eux : c'est là que sont rangés le corps du château d'Hyrule et d'autres ensembles.
    static void Place(FileStream fs, List<object> actors, double[] P, int depth) {
        foreach (object ob in actors) {
            BymlHash h = ob as BymlHash; object go;
            if (h == null || !h.TryGetValue("Gyaml", out go)) continue;
            string g = (string)go;
            if (posesFile != null && (g.StartsWith("SkyIsland_") || g.StartsWith("Cave_"))) { double[] X0 = Mat(h); if (P != null) X0 = Mul(P, X0); StringBuilder pl = new StringBuilder(g); for (int q = 0; q < 12; q++) pl.Append("\t" + X0[q].ToString("R", CultureInfo.InvariantCulture)); File.AppendAllText(posesFile, pl + "\n"); }
            if (nearR > 0) { double[] X0 = Mat(h); if (P != null) X0 = Mul(P, X0); if (Math.Abs(X0[3] - nearX) < nearR && Math.Abs(X0[11] - nearZ) < nearR) { bool inc0 = false; foreach (string s in INCLUDE) if (g.StartsWith(s)) inc0 = true; string mp0 = inc0 ? ModelOf(fs, g) : null; Console.WriteLine("  pres : " + g + "  x=" + X0[3].ToString("F0") + " y=" + X0[7].ToString("F0") + " z=" + X0[11].ToString("F0") + (inc0 ? "" : "  [prefixe non retenu]") + (inc0 && EXCLUDE.IsMatch(g) ? "  [ecarte]" : "") + (TREE.IsMatch(g) ? "  [arbre]" : "") + "  modele=" + (mp0 ?? "aucun") + (dump ? "  " + Dump(h) : "")); } }
            if (g.StartsWith("MergedActor")) {
                object dy, bp; BymlHash d;
                if (depth < 3 && h.TryGetValue("Dynamic", out dy) && (d = dy as BymlHash) != null && d.TryGetValue("BancPath", out bp)) {
                    string mp = (string)bp + ".zs";
                    if (Rom.Index.ContainsKey(mp)) {
                        try {
                            BymlHash mr = Byml.Parse(Zstd.Decompress(Rom.Read(fs, mp))) as BymlHash; object mo;
                            if (mr != null && mr.TryGetValue("Actors", out mo)) { mergedFiles++; double[] X0 = Mat(h); Place(fs, (List<object>)mo, P == null ? X0 : Mul(P, X0), depth + 1); }
                        } catch (Exception e) { Console.Error.WriteLine(mp + " : " + e.Message); }
                    }
                }
                continue;
            }
            bool inc = false; foreach (string s in INCLUDE) if (g.StartsWith(s)) { inc = true; break; }
            if (trees) { if (!TREE.IsMatch(g) || TREE_NOT.IsMatch(g)) continue; }
            else if (water) {
                if (g.IndexOf("WaterFallStone") >= 0 && !g.EndsWith("_Far")) { double[] X0 = Mat(h); if (P != null) X0 = Mul(P, X0); stones.Add(new double[] { X0[3], X0[11], X0[7] }); }
                if (!inc || !WATER.IsMatch(g) || WATER_NOT.IsMatch(g)) continue;
            }
            else {
                if (inc && EXCLUDE.IsMatch(g)) { int xc; exclName.TryGetValue(g, out xc); exclName[g] = xc + 1; }
                if (!inc || EXCLUDE.IsMatch(g)) continue;
            }
            string path = ModelOf(fs, g);
            if (path == null) { int c; noModel.TryGetValue(g, out c); noModel[g] = c + 1; continue; }
            Model m = Load(fs, path);
            if (m.Empty) continue;
            double[] X = Mat(h); if (P != null) X = Mul(P, X);
            double smax = 0; for (int j = 0; j < 3; j++) smax = Math.Max(smax, Math.Sqrt(X[j] * X[j] + X[4 + j] * X[4 + j] + X[8 + j] * X[8 + j]));
            if (m.R * smax < minSize) { small++; continue; }
            X[7] += yOff;
            if (m.R * smax > 3000 || m.Name.StartsWith("Dm_")) { sky++; continue; }      // décors de cinématique (lune de sang)
            if (carte != "profondeurs" && IsSky(X[3], X[7], X[11]) != (carte == "ciel")) { sky++; continue; }      // temples et îles du ciel : sur leur propre carte
            // un même objet posé deux fois au même endroit (états « avant / après » d'une quête) n'est gardé qu'une fois
            string key = m.Name + ":" + Math.Round(X[3] * 20) + ":" + Math.Round(X[7] * 20) + ":" + Math.Round(X[11] * 20) ; for (int q = 0; q < 11; q++) if (q != 3 && q != 7) key += ":" + Math.Round(X[q] * 50);
            if (!placed.Add(key)) { dups++; continue; }
            Use(m);
            Inst I = new Inst(); I.M = m; I.T = new double[] { X[3], X[7], X[11] };
            for (int i = 0; i < 12; i++) I.X[i] = (float)X[i];
            I.Size = m.R * smax; I.Reach = (Math.Sqrt(m.C[0] * m.C[0] + m.C[1] * m.C[1] + m.C[2] * m.C[2]) + m.R) * smax;
            insts.Add(I);
            if (depth > 0) { mergedObjs++; int nm; seenM.TryGetValue(g, out nm); seenM[g] = nm + 1; }
            int n; seen.TryGetValue(g, out n); seen[g] = n + 1;
            trisAll += m.IN / 3;
        }
    }

    // Altitude du dessus des îles célestes : les faces tournées vers le haut de chaque objet, échantillonnées tous les 6 m au plus.
    const int HN = 1024;
    static void Heights(string outDir) {
        ushort[] H = new ushort[HN * HN];
        foreach (Inst I in insts) {
            Model m = I.M; float[] X = I.X; int nv = m.Pos.Length / 3;
            double[] w = new double[nv * 3];
            for (int i = 0; i < nv; i++) {
                double x = m.Pos[i * 3], y = m.Pos[i * 3 + 1], z = m.Pos[i * 3 + 2];
                for (int k = 0; k < 3; k++) w[i * 3 + k] = X[k * 4] * x + X[k * 4 + 1] * y + X[k * 4 + 2] * z + X[k * 4 + 3];
            }
            for (int t = 0; t + 2 < m.Idx.Length; t += 3) {
                int a = m.Idx[t] * 3, b = m.Idx[t + 1] * 3, c = m.Idx[t + 2] * 3;
                double ux = w[b] - w[a], uy = w[b + 1] - w[a + 1], uz = w[b + 2] - w[a + 2], vx = w[c] - w[a], vy = w[c + 1] - w[a + 1], vz = w[c + 2] - w[a + 2];
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (nl < 1e-9 || Math.Abs(ny) < 0.6 * nl) continue;
                double e = Math.Max(Math.Sqrt(ux * ux + uz * uz), Math.Sqrt(vx * vx + vz * vz));
                int div = Math.Max(1, Math.Min(64, (int)Math.Ceiling(e / 6)));
                for (int i = 0; i <= div; i++) for (int j = 0; j <= div - i; j++) {
                    double s = (double)i / div, r = (double)j / div;
                    double px = w[a] + ux * s + vx * r, py = w[a + 1] + uy * s + vy * r, pz = w[a + 2] + uz * s + vz * r;
                    int gx = (int)((px + 8000) / 16000 * HN), gz = (int)((pz + 8000) / 16000 * HN);
                    if (gx < 0 || gz < 0 || gx >= HN || gz >= HN || py <= 0) continue;
                    int q = (int)Math.Round(py * 10); if (q > 65535) q = 65535;
                    if (q > H[gz * HN + gx]) H[gz * HN + gx] = (ushort)q;
                }
            }
        }
        byte[] o = new byte[HN * HN * 2]; Buffer.BlockCopy(H, 0, o, 0, o.Length);
        File.WriteAllBytes(Path.Combine(outDir, "hauteurs.bin"), o);
    }

    public static int Main(string[] a) {
        string outDir = a[0];
        if (a.Length > 2 && a[2] == "atlas") return Atlas(a[0], int.Parse(a[1]), a.Length > 3 && a[3] == "apercu");
        if (a.Length > 1) lod = int.Parse(a[1]);
        if (a.Length > 2) minSize = double.Parse(a[2], CultureInfo.InvariantCulture);
        bool stats = false;
        for (int i = 3; i < a.Length; i++) { if (a[i] == "stats") stats = statsOn = true; else if (a[i] == "arbres") trees = true; else if (a[i] == "eau") water = true; else if (a[i] == "palette") palette = true; else if (a[i] == "detail") dump = true; else if (a[i].StartsWith("modele=")) dbgModel = a[i].Substring(7); else if (a[i].StartsWith("tex=")) texDir = a[i].Substring(4); else if (a[i].StartsWith("poses=")) { posesFile = a[i].Substring(6); File.WriteAllText(posesFile, ""); } else if (a[i].StartsWith("pres=")) { string[] q = a[i].Substring(5).Split(','); nearX = double.Parse(q[0], CultureInfo.InvariantCulture); nearZ = double.Parse(q[1], CultureInfo.InvariantCulture); nearR = double.Parse(q[2], CultureInfo.InvariantCulture); } else carte = a[i]; }
        if (carte != "surface" && carte != "ciel" && carte != "profondeurs") { Console.WriteLine("carte inconnue : " + carte); return 1; }
        if (carte == "profondeurs") yOff = 1300;      // même repère que les tuiles de relief des Profondeurs (altitude du jeu + 1300)
        Zstd.Init(); Rom.LoadIndex();
        foreach (string p in Rom.Index.Keys) if (p.StartsWith("Model/") && p.EndsWith(".bfres.mc")) { string f = p.Substring(6, p.Length - 6 - 9); int dot = f.IndexOf('.'); if (dot > 0) modelFile[f.Substring(dot + 1)] = p; }
        Directory.CreateDirectory(outDir);
        if (water) texDir = null;
        if (texDir != null) {
            Directory.CreateDirectory(texDir);
            string lf0 = Path.Combine(texDir, "liste.txt");
            if (File.Exists(lf0)) foreach (string s in File.ReadAllLines(lf0)) if (s != "") { texIdx[s] = texList.Count; texList.Add(s); }
            string cf0 = Path.Combine(texDir, "decoupe.txt");
            if (File.Exists(cf0)) foreach (string s in File.ReadAllLines(cf0)) if (s != "") cutSet.Add(s);
        }
        if (!stats) { vOut = new FileStream(Path.Combine(outDir, "sommets.tmp"), FileMode.Create); iOut = new FileStream(Path.Combine(outDir, "indices.tmp"), FileMode.Create); if (texDir != null) uOut = new FileStream(Path.Combine(outDir, "uv.bin"), FileMode.Create); }
        Regex re = new Regex(carte == "profondeurs" ? "^Banc/MinusField/(([A-J]-[1-8]_(Static|Dynamic))|LargeDungeon/.*)[.]bcett[.]byml[.]zs$"
            : carte == "ciel" ? "^Banc/MainField/(([A-J]-[1-8]_(Static|Dynamic))|Sky/.*|LargeDungeon/.*)[.]bcett[.]byml[.]zs$"
            : "^Banc/MainField/(([A-J]-[1-8]_(Static|Dynamic))|Castle/.*|LargeDungeon/.*)[.]bcett[.]byml[.]zs$");
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            if (carte != "profondeurs") LoadGround(fs);
            foreach (string p in new List<string>(Rom.Index.Keys)) {
                if (!re.IsMatch(p)) continue;
                BymlHash root = Byml.Parse(Zstd.Decompress(Rom.Read(fs, p))) as BymlHash; object ao;
                if (root == null || !root.TryGetValue("Actors", out ao)) continue;
                Place(fs, (List<object>)ao, null, 0);
            }
        }
        if (water) { DropStoneFalls(); FadeFalls(); }
        if (carte == "ciel" && !stats && !trees && !water) Heights(outDir);
        Console.WriteLine(insts.Count + " objets, " + modelList.Count + " modeles, " + vTotal + " sommets, " + iTotal / 3 + " triangles de modeles, " + trisAll + " triangles poses ; " + small + " trop petits, " + noModel.Count + " noms sans modele ; " + mergedObjs + " objets venus de " + mergedFiles + " fichiers fusionnes, " + dups + " doublons, " + sky + " dans le ciel");
        { long f = 0, l1 = 0, l2 = 0, l3 = 0; int n1 = 0, n2 = 0, n3 = 0; foreach (Model q in modelList) { f += q.IN / 3; l1 += q.PN / 3; l2 += q.PN2 / 3; l3 += q.PN3 / 3; if (q.PN > 0) n1++; if (q.PN2 > 0) n2++; if (q.PN3 > 0) n3++; }
          if (n3 > 0) Console.WriteLine("palier du jeu (niveau 1) : " + n3 + " modeles, " + l3 + " triangles");
          if (!trees) Console.WriteLine("versions allegees : " + n2 + " modeles en version moyenne (" + l2 + " triangles), " + n1 + " en version lointaine (" + l1 + " triangles), pour " + f + " triangles de modeles complets"); }
        if (!trees && !water) Console.WriteLine("couleurs : " + texHit + " formes colorees par leur texture, " + texMiss + " par la palette");
        if (texDir != null) Console.WriteLine("textures : " + texList.Count + " dans la liste commune");
        Console.WriteLine("calques gardes et decolles de " + SEAL_LIFT + " m : " + liftCount + " sommets");
        if (stats && !trees && !water) {
            List<KeyValuePair<string, int>> lm = new List<KeyValuePair<string, int>>(missTex); lm.Sort((x, y) => y.Value.CompareTo(x.Value));
            Console.WriteLine("textures de couleur illisibles ou absentes (" + lm.Count + ") :"); for (int i = 0; i < lm.Count && i < 40; i++) Console.WriteLine("  " + lm[i].Value + " " + lm[i].Key);
            foreach (KeyValuePair<int, int> kv in TexGo.Unread) Console.WriteLine("  format " + kv.Key.ToString("X3") + " non lu : " + kv.Value + " textures");
        }
        if (stats) {
            List<KeyValuePair<string, int>> l = new List<KeyValuePair<string, int>>(seen); l.Sort((x, y) => y.Value.CompareTo(x.Value));
            StringBuilder sb = new StringBuilder("plus frequents :"); for (int i = 0; i < Math.Min(60, l.Count); i++) sb.Append(" " + l[i].Key + "=" + l[i].Value); Console.WriteLine(sb);
            l = new List<KeyValuePair<string, int>>(noModel); l.Sort((x, y) => y.Value.CompareTo(x.Value));
            l = new List<KeyValuePair<string, int>>(seenM); l.Sort((x, y) => y.Value.CompareTo(x.Value));
            l = new List<KeyValuePair<string, int>>(exclName); l.Sort((x, y) => y.Value.CompareTo(x.Value));
            if (trees || statsOn) { List<KeyValuePair<string, int>> lk = new List<KeyValuePair<string, int>>(keptMat); lk.Sort((x, y) => y.Value.CompareTo(x.Value)); Console.WriteLine("materiaux gardes (triangles, premier modele, couleur) :"); foreach (KeyValuePair<string, int> kv in lk) Console.WriteLine("  " + kv.Value + " " + kv.Key + "  [" + keptModel[kv.Key] + "] " + TreeColor(kv.Key, keptModel[kv.Key]).ToString("X6")); }
            Console.WriteLine("noms ecartes :"); for (int i = 0; i < l.Count; i++) Console.WriteLine("  " + l[i].Value + " " + l[i].Key);
            l = new List<KeyValuePair<string, int>>(skipMat); l.Sort((x, y) => y.Value.CompareTo(x.Value));
            Console.WriteLine("materiaux ecartes (triangles, premier modele) :"); for (int i = 0; i < l.Count; i++) Console.WriteLine("  " + l[i].Value + " " + l[i].Key + "  [" + skipModel[l[i].Key] + "]");
            l = new List<KeyValuePair<string, int>>(seenM); l.Sort((x, y) => y.Value.CompareTo(x.Value));
            sb = new StringBuilder("fusionnes :"); for (int i = 0; i < Math.Min(60, l.Count); i++) sb.Append(" " + l[i].Key + "=" + l[i].Value); Console.WriteLine(sb);
            l = new List<KeyValuePair<string, int>>(noModel); l.Sort((x, y) => y.Value.CompareTo(x.Value));
            sb = new StringBuilder("sans modele :"); for (int i = 0; i < Math.Min(40, l.Count); i++) sb.Append(" " + l[i].Key + "=" + l[i].Value); Console.WriteLine(sb);
            return 0;
        }
        vOut.Close(); iOut.Close();
        if (uOut != null) {
            uOut.Close(); File.WriteAllLines(Path.Combine(texDir, "liste.txt"), texList.ToArray());
            List<string> cl = new List<string>(cutSet); cl.Sort(StringComparer.Ordinal); File.WriteAllLines(Path.Combine(texDir, "decoupe.txt"), cl.ToArray());
        }

        // Regroupement par case de 500 m puis par modèle : un appel de dessin instancié par groupe.
        const double CELL = 500;
        insts.Sort((x, y) => {
            int cx0 = (int)Math.Floor(x.T[0] / CELL), cz0 = (int)Math.Floor(x.T[2] / CELL), cx1 = (int)Math.Floor(y.T[0] / CELL), cz1 = (int)Math.Floor(y.T[2] / CELL);
            if (cz0 != cz1) return cz0.CompareTo(cz1); if (cx0 != cx1) return cx0.CompareTo(cx1); return x.M.Id.CompareTo(y.M.Id);
        });
        StringBuilder js = new StringBuilder();
        js.Append("{\"sommets\":").Append(vTotal).Append(",\"indices\":").Append(iTotal).Append(",\"objets\":").Append(insts.Count).Append(",\"lod\":").Append(lod).Append(texDir != null ? ",\"uv\":1" : "").Append(",\n\"modeles\":[");
        for (int i = 0; i < modelList.Count; i++) {
            Model m = modelList[i];
            js.Append(i > 0 ? ",\n" : "\n").Append("[\"").Append(m.Name).Append("\",").Append(m.V0).Append(',').Append(m.VN).Append(',').Append(m.I0).Append(',').Append(m.IN);
            for (int k = 0; k < 3; k++) js.Append(',').Append(N(m.Min[k]));
            for (int k = 0; k < 3; k++) js.Append(',').Append(N(m.Size[k]));
            js.Append(',').Append(N(m.R));
            js.Append(',').Append(m.PN);      // indices de la version simplifiée (lointaine), à la suite de ceux du modèle
            if (!trees) js.Append(',').Append(m.PN2);      // puis ceux de la version moyenne
            if (!trees && !water) js.Append(',').Append(m.PN3);      // puis, dans l'export détaillé, ceux du niveau 1 du jeu (palier entre le complet et la version moyenne)
            if (water) js.Append(',').Append(m.Fade ? 1 : 0);      // cascade qui se dissipe vers le bas
            js.Append(']');
        }
        js.Append("],\n\"groupes\":[");
        using (FileStream io = new FileStream(Path.Combine(outDir, "instances.bin"), FileMode.Create)) {
            byte[] buf = new byte[48]; int first = 0, groups = 0;
            for (int i = 0; i <= insts.Count; i++) {
                if (i < insts.Count) { Buffer.BlockCopy(insts[i].X, 0, buf, 0, 48); io.Write(buf, 0, 48); }
                bool cut = i == insts.Count || (i > first && (insts[i].M != insts[first].M || Math.Floor(insts[i].T[0] / CELL) != Math.Floor(insts[first].T[0] / CELL) || Math.Floor(insts[i].T[2] / CELL) != Math.Floor(insts[first].T[2] / CELL)));
                if (!cut || i == first) continue;
                // sphère englobante du groupe et plus grande taille d'objet (pour décider s'il vaut d'être dessiné)
                double[] lo = { 1e30, 1e30, 1e30 }, hi = { -1e30, -1e30, -1e30 }; double reach = 0, size = 0;
                for (int k = first; k < i; k++) { reach = Math.Max(reach, insts[k].Reach); size = Math.Max(size, insts[k].Size); for (int c = 0; c < 3; c++) { lo[c] = Math.Min(lo[c], insts[k].T[c]); hi[c] = Math.Max(hi[c], insts[k].T[c]); } }
                double rad = Math.Sqrt((hi[0] - lo[0]) * (hi[0] - lo[0]) + (hi[1] - lo[1]) * (hi[1] - lo[1]) + (hi[2] - lo[2]) * (hi[2] - lo[2])) / 2 + reach;
                js.Append(groups++ > 0 ? ",\n" : "\n").Append('[').Append(insts[first].M.Id).Append(',').Append(first).Append(',').Append(i - first).Append(',')
                  .Append(N((lo[0] + hi[0]) / 2)).Append(',').Append(N((lo[1] + hi[1]) / 2)).Append(',').Append(N((lo[2] + hi[2]) / 2)).Append(',').Append(N(rad)).Append(',').Append(N(size)).Append(']');
                first = i;
            }
            Console.WriteLine(groups + " groupes");
        }
        js.Append("]}\n");
        File.WriteAllText(Path.Combine(outDir, "structures.json"), js.ToString());
        using (FileStream o = new FileStream(Path.Combine(outDir, "modeles.bin"), FileMode.Create)) {
            foreach (string f in new string[] { "sommets.tmp", "indices.tmp" }) { string p = Path.Combine(outDir, f); byte[] b = File.ReadAllBytes(p); o.Write(b, 0, b.Length); File.Delete(p); }
        }
        return 0;
    }
}
