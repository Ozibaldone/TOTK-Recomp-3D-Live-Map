// Exporte le maillage des Profondeurs (rochers lisses, parois) pour la carte 3D.
// Le relief des Profondeurs (TerrainArc/MinusField) n'est qu'un fond brut : les gros rochers marbrés, les parois et le
// plafond sont dans un maillage à part, Cave/cave017/MinusField/Full (C.crbin version 3 + fichiers .quad).
// Format décrit dans LISEZMOI.md, section « Grottes », « Maillage des Profondeurs ».
// Usage : profondeurs.exe <dossier de sortie> [tolérance=0.3] [stats]
//   tolérance : écart admis (m) quand un carreau de 4 x 4 mailles est remplacé par 2 x 2 mailles ou par une seule
// Sortie au format des grottes (grottes.json + <n>.bin, voir grottes.cs) : un morceau par carré de BLOCK m, nommé
// Cave_MinusField_<x>_<z>, que site/grottes.js charge à la demande comme une grotte.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

public static class Profondeurs {
    const string ROOT = "Cave/cave017/MinusField/Full/";
    const double SHIFT_Y = -200;        // le maillage est rangé 200 m plus haut que le jeu ne l'affiche
    const double BLOCK = 250;           // côté d'un morceau (m) : celui d'une tuile de relief de niveau 6
    const double DOWN = -0.25;          // un carreau dont la normale descend sous cette valeur est un plafond : écarté
    static readonly double[] ROCK = { 126, 120, 138 };
    const double LOW = 45, FLAT = -0.9;  // ... sauf s'il est à moins de LOW m du relief (surplomb, dessous de rocher) et pas franchement à plat
    const double CUT_Y = -250.5;        // dessus des murs du relief (WALL_TOP de export.cs, -251 m) : la carte rase le maillage à cette hauteur (grottes.js), ce qui est entièrement au-dessus est écarté
    const int PILLAR_MAX = 4000;        // m2 : au-dela, une masse de roche coupee n'est plus un pilier (voir Sections)
    const double COVER = 0.75;         // un carreau entièrement sous le relief, ou à moins de cette hauteur au-dessus, est écarté
    static readonly int[,] EDGE = { { 0, 4 }, { 4, 24 }, { 24, 20 }, { 20, 0 } };      // les quatre bords, dans le sens du tour
    static byte[] C;
    static uint U(int o) { return BitConverter.ToUInt32(C, o); }
    static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

    class Block { public int X, Z; public List<float> P = new List<float>(); public List<int> I = new List<int>(); }

    // Relief brut des Profondeurs (TerrainArc/MinusField), ramené sur une grille de 8192 points (1,95 m) : sert à écarter les
    // carreaux que ce relief recouvre ou double. 0 = pas de donnée, valeurs < 4096 = mur.
    const int G = 8192; static ushort[] H;
    static void LoadRelief(FileStream fs) {
        H = new ushort[G * G];
        Regex re = new Regex("^TerrainArc/MinusField/[0-9A-F]{9}[.]hght[.]ta[.]zs$");
        List<KeyValuePair<string, byte[]>> tiles = new List<KeyValuePair<string, byte[]>>();
        foreach (string p in new List<string>(Rom.Index.Keys)) { if (!re.IsMatch(p)) continue; foreach (KeyValuePair<string, byte[]> kv in Sarc.Files(Zstd.Decompress(Rom.Read(fs, p)))) if (Convert.ToInt32(kv.Key.Substring(1, 1), 16) <= 5) tiles.Add(kv); }
        tiles.Sort((p, r) => string.CompareOrdinal(p.Key.Substring(1, 1), r.Key.Substring(1, 1)));
        foreach (KeyValuePair<string, byte[]> kv in tiles) {
            int L = Convert.ToInt32(kv.Key.Substring(1, 1), 16), X = 0, Z = 0; uint idx = Convert.ToUInt32(kv.Key.Substring(2, 8), 16);
            for (int b = 0; b < 16; b++) { X |= (int)((idx >> (2 * b)) & 1) << b; Z |= (int)((idx >> (2 * b + 1)) & 1) << b; }
            ushort[] h = Terrain.Height(kv.Value); int span = G >> L, sh = 5 - L;
            for (int z = 0; z < span; z++) for (int x = 0; x < span; x++) H[(Z * span + z) * G + X * span + x] = h[((z >> sh) + 2) * 260 + (x >> sh) + 2];
        }
    }
    // altitude du relief en (x, z) ; NaN sans donnée, +infini dans un mur
    static double Relief(double x, double z) {
        int i = (int)Math.Floor((x + 8000) / 16000 * G), j = (int)Math.Floor((z + 8000) / 16000 * G); if (i < 0 || j < 0 || i >= G || j >= G) return double.NaN;
        ushort v = H[j * G + i]; return v == 0 ? double.NaN : v < 4096 ? double.PositiveInfinity : v * 1100.0 / 65536 - 1300;
    }

    // Roche coupee : cases de 1 m ou le plan de coupe passe dans la roche. On descend a la verticale depuis le plan et on
    // compte les faces du maillage traversees : +1 pour un sol (on entre dans la roche), -1 pour un dessous (on en sort).
    // Dans le vide le compte finit a 1 (le sol), dans la roche a 0 : dessous de pilier penche puis sol, ou rien du tout au
    // coeur d'un pilier droit. Une case qui traverse un dessous marque 0x2000 (la voute, les grands evasements) n'est jamais
    // de la roche pour la carte : la voute descend souvent sous le plan, et fermee elle cacherait les salles.
    // grottes.js pose la face de coupe pleine sur ces cases ; partout ailleurs on voit le sol.
    const int CG = 16000;
    static sbyte[] CNT; static uint[] MRK, TCH;
    static void Cover(double[] a, double[] b, double[] c, bool marked) {
        double[][] tri = { a, b, c }; double[] ox = new double[4], oz = new double[4]; int m = 0;
        for (int i = 0; i < 3; i++) { double[] p = tri[i], q = tri[(i + 1) % 3]; bool pi = p[1] + SHIFT_Y <= CUT_Y, qi = q[1] + SHIFT_Y <= CUT_Y;
            if (pi) { ox[m] = p[0]; oz[m++] = p[2]; }
            if (pi != qi) { double t = (CUT_Y - SHIFT_Y - p[1]) / (q[1] - p[1]); ox[m] = p[0] + (q[0] - p[0]) * t; oz[m++] = p[2] + (q[2] - p[2]) * t; } }
        for (int i = 1; i + 1 < m; i++) Fill(ox[0] + 8000, oz[0] + 8000, ox[i] + 8000, oz[i] + 8000, ox[i + 1] + 8000, oz[i + 1] + 8000, marked);
    }
    static void Fill(double ax, double az, double bx, double bz, double cx, double cz, bool marked) {
        double area = (bx - ax) * (cz - az) - (bz - az) * (cx - ax); if (Math.Abs(area) < 1e-9) return; double sg = area > 0 ? 1 : -1;
        bool floor = area < 0;      // normale vers le haut (sens du tour du carreau)
        int x0 = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)) - 1)), x1 = Math.Min(CG - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
        int z0 = Math.Max(0, (int)Math.Floor(Math.Min(az, Math.Min(bz, cz)) - 1)), z1 = Math.Min(CG - 1, (int)Math.Ceiling(Math.Max(az, Math.Max(bz, cz))));
        // point de mesure un rien a cote du centre de la case : les bords des carreaux tombent souvent pile sur un demi-metre
        for (int z = z0; z <= z1; z++) { double pz = z + 0.5 + 0.00713;
            for (int x = x0; x <= x1; x++) { double px = x + 0.5 + 0.01371;
                if (((bx - ax) * (pz - az) - (bz - az) * (px - ax)) * sg < 0 || ((cx - bx) * (pz - bz) - (cz - bz) * (px - bx)) * sg < 0 || ((ax - cx) * (pz - cz) - (az - cz) * (px - cx)) * sg < 0) continue;
                long k = (long)z * CG + x; TCH[k >> 5] |= 1u << (int)(k & 31);
                if (floor) { if (CNT[k] < 100) CNT[k]++; } else { if (CNT[k] > -100) CNT[k]--; if (marked) MRK[k >> 5] |= 1u << (int)(k & 31); } } }
    }
    static bool Bare(int x, int z, bool core) { if (x < 0 || z < 0 || x >= CG || z >= CG) return false; long k = (long)z * CG + x; return core ? CNT[k] == 1 || CNT[k] == 3 : CNT[k] != 0; }      // apres Sections()
    // Tri des cases de roche coupee. « Coeur » : aucune face du maillage dessous, donc aucun sol a montrer (pilier droit,
    // mur). « Penchee » : il y a un sol plus bas, a la verticale (pilier penche, mais aussi pied des parois, qui s'evasent
    // vers la voute tout autour des salles). Une case penchee n'est gardee que dans une petite masse isolee, de moins de
    // amax m2 coeur compris : un pilier. Les grands aplats ne se posent donc jamais au-dessus d'un sol.
    static void Sections(int amax) {
        int N = CG * CG; int[] hn = new int[6]; long[] ha = new long[6]; int[] lim = { 300, 1000, 3000, 10000, 100000, int.MaxValue };
        for (int k = 0; k < N; k++) { bool rock = CNT[k] <= 0 && (MRK[k >> 5] >> (k & 31) & 1) == 0; CNT[k] = (sbyte)(!rock ? 0 : (TCH[k >> 5] >> (k & 31) & 1) != 0 ? 2 : 1); }
        List<int> comp = new List<int>(); int[] step = { -1, 1, -CG, CG };
        for (int k0 = 0; k0 < N; k0++) {
            if (CNT[k0] != 2) continue;
            comp.Clear(); comp.Add(k0); CNT[k0] = 4; int lean = 0;
            for (int h = 0; h < comp.Count; h++) { int k = comp[h], x = k % CG, z = k / CG; if (CNT[k] == 4) lean++;
                for (int d = 0; d < 4; d++) { if ((d == 0 && x == 0) || (d == 1 && x == CG - 1) || (d == 2 && z == 0) || (d == 3 && z == CG - 1)) continue;
                    int n = k + step[d]; if (CNT[n] == 1) { CNT[n] = 3; comp.Add(n); } else if (CNT[n] == 2) { CNT[n] = 4; comp.Add(n); } } }
            int b = 0; while (comp.Count >= lim[b]) b++; hn[b]++; ha[b] += lean;
            if (comp.Count >= amax) foreach (int k in comp) if (CNT[k] == 4) CNT[k] = 0;
        }
        string[] nm = { "< 300 m2", "300-1000", "1000-3000", "3000-10000", "10000-100000", "> 100000" };
        StringBuilder sb = new StringBuilder("  roche coupee au-dessus d'un sol, par taille de la masse :"); for (int b = 0; b < 6; b++) sb.Append(" " + nm[b] + " = " + hn[b] + " masses, " + ha[b] + " m2 ;"); Console.WriteLine(sb);
    }
    static double Dist(double[] a, double x, double y, double z) { return Math.Sqrt((a[0] - x) * (a[0] - x) + (a[1] - y) * (a[1] - y) + (a[2] - z) * (a[2] - z)); }
    // écart maximal entre les 25 points d'un carreau et sa version à n x n mailles (n = 1 ou 2)
    static double Err(double[][] P, int n) {
        int st = 4 / n; double worst = 0;
        for (int j = 0; j < 5; j++) for (int i = 0; i < 5; i++) {
            if (i % st == 0 && j % st == 0) continue;
            int i0 = Math.Min(i / st * st, 4 - st), j0 = Math.Min(j / st * st, 4 - st); double u = (i - i0) / (double)st, v = (j - j0) / (double)st;
            double[] a = P[j0 * 5 + i0], b = P[j0 * 5 + i0 + st], c = P[(j0 + st) * 5 + i0], d = P[(j0 + st) * 5 + i0 + st];
            double x = (a[0] * (1 - u) + b[0] * u) * (1 - v) + (c[0] * (1 - u) + d[0] * u) * v, y = (a[1] * (1 - u) + b[1] * u) * (1 - v) + (c[1] * (1 - u) + d[1] * u) * v, z = (a[2] * (1 - u) + b[2] * u) * (1 - v) + (c[2] * (1 - u) + d[2] * u) * v;
            worst = Math.Max(worst, Dist(P[j * 5 + i], x, y, z));
        }
        return worst;
    }

    public static int Main(string[] a) {
        if (a.Length < 1) { Console.WriteLine("Usage : profondeurs.exe <dossier de sortie> [tolérance=0.3] [stats]"); return 1; }
        string outDir = a[0]; double tol = a.Length > 1 && a[1] != "stats" ? double.Parse(a[1], CultureInfo.InvariantCulture) : 0.3; bool stats = a[a.Length - 1] == "stats";
        // pres=x,z,r : avec stats, détaille ce que deviennent les carreaux à moins de r m du point (gardés, écartés et pourquoi)
        double nx0 = 0, nz0 = 0, nr0 = -1; foreach (string s in a) if (s.StartsWith("pres=")) { string[] q = s.Substring(5).Split(','); nx0 = double.Parse(q[0], CultureInfo.InvariantCulture); nz0 = double.Parse(q[1], CultureInfo.InvariantCulture); nr0 = double.Parse(q[2], CultureInfo.InvariantCulture); stats = true; }
        SortedDictionary<string, int> why = new SortedDictionary<string, int>();
        Dictionary<int, int> strad = new Dictionary<int, int>();      // carreaux gardes a cheval sur la coupe, hors murs du relief, par carre de 250 m
        Zstd.Init(); Rom.LoadIndex();
        string dir = null; Regex re = new Regex("^" + Regex.Escape(ROOT) + "(C[.]crbin[.][0-9a-f]+/)[0-9]+[.]quad$");
        foreach (string p in Rom.Index.Keys) { Match m = re.Match(p); if (m.Success) { dir = ROOT + m.Groups[1].Value; break; } }
        if (dir == null) { Console.WriteLine("maillage des Profondeurs introuvable dans l'index"); return 1; }
        Dictionary<long, Block> blocks = new Dictionary<long, Block>();
        long quads = 0, kept = 0, ceil = 0, dup = 0, outBox = 0, pts = 0; long[] lev = new long[5]; long under = 0, tris = 0, low = 0; int[] ring = new int[9]; long[,] hg = new long[2, 11]; long[,] cls = new long[2, 3]; int shortFiles = 0;
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            LoadRelief(fs);
            C = Rom.Read(fs, ROOT + "C.crbin");
            if (U(0xE8) != 3) { Console.WriteLine("C.crbin : version " + U(0xE8) + " inattendue (3 attendue)"); return 1; }
            int n = (int)U(0xF8), oN = (int)U(0xF4), o2 = (int)U(0x104), o3 = (int)U(0x10C), oB = (int)U(0x124), o7 = (int)U(0x12C);
            double[] org = { BitConverter.ToSingle(C, 0x13C), BitConverter.ToSingle(C, 0x140), BitConverter.ToSingle(C, 0x144) };
            // Les noeuds des niveaux 3, 4 et 5 désignent les mêmes carreaux : on les prend par les noeuds de niveau 3 (cases de
            // 128 m), dont la case sert aussi de repère aux points.
            List<int[]> jobs = new List<int[]>();      // fichier, noeud, entrée
            for (int i = 0; i < n; i++) {
                if (BitConverter.ToUInt16(C, oN + i * 8 + 6) != 3 || C[o3 + i] != 1) continue;
                for (int e = (int)U(o2 + i * 8); e < (int)U(o2 + i * 8 + 4); e++) jobs.Add(new int[] { BitConverter.ToUInt16(C, o7 + e * 6) & 0x1fff, i, e });
            }
            jobs.Sort((p, r) => p[0] != r[0] ? p[0].CompareTo(r[0]) : p[2].CompareTo(r[2]));
            int cur = -1; byte[] d = null; bool[] seen = null; double[][] P = new double[25][]; for (int k = 0; k < 25; k++) P[k] = new double[3];
            foreach (int[] j in jobs) {
                if (j[0] != cur) {
                    cur = j[0]; byte[] r = Rom.Read(fs, dir + cur.ToString("D6") + ".quad"); byte[] z = new byte[r.Length - 4]; Buffer.BlockCopy(r, 4, z, 0, z.Length);
                    d = Zstd.Decompress(z); seen = new bool[4096];
                    if (d.Length != 0xEC000) shortFiles++;
                }
                if (d.Length != 0xEC000) continue;
                int i = j[1], e = j[2], q = oN + i * 8, b = oB + i * 24;
                int fl = BitConverter.ToUInt16(C, o7 + e * 6), off = BitConverter.ToUInt16(C, o7 + e * 6 + 2), cnt = BitConverter.ToUInt16(C, o7 + e * 6 + 4);
                double[] ctr = new double[3]; for (int t = 0; t < 3; t++) ctr[t] = org[t] + 128.0 * BitConverter.ToUInt16(C, q + 2 * t) + 64;
                for (int k = 0; k < cnt && off + k < 4096; k++) {
                    int qd = off + k; quads++;
                    if (seen[qd]) { dup++; continue; }
                    seen[qd] = true;
                    // fiche du carreau : origine sur une grille de 4 m (6 bits par axe, 32 = centre de la case) et exposant s
                    uint rc = BitConverter.ToUInt32(d, 0x64000 + qd * 8); int s = (int)((rc >> 18) & 31);
                    double lx = (int)(rc & 63) - 32, ly = (int)((rc >> 6) & 63) - 32, lz = (int)((rc >> 12) & 63) - 32, kx = 4.0 / (8192 >> s), ky = 4.0 / (4096 >> s);
                    for (int p = 0; p < 25; p++) {
                        uint v = BitConverter.ToUInt32(d, 0x6C000 + (qd * 25 + p) * 4); int x = (int)(v & 2047), y = (int)((v >> 11) & 1023), zz = (int)(v >> 21);
                        if (x > 1023) x -= 2048; if (y > 511) y -= 1024; if (zz > 1023) zz -= 2048;
                        double[] w = P[p]; w[0] = ctr[0] + 4 * lx + x * kx; w[1] = ctr[1] + 4 * ly + y * ky; w[2] = ctr[2] + 4 * lz + zz * kx;
                        pts++;
                        if (w[0] < BitConverter.ToSingle(C, b) - 0.5 || w[0] > BitConverter.ToSingle(C, b + 12) + 0.5 || w[1] < BitConverter.ToSingle(C, b + 4) - 0.5 || w[1] > BitConverter.ToSingle(C, b + 16) + 0.5 || w[2] < BitConverter.ToSingle(C, b + 8) - 0.5 || w[2] > BitConverter.ToSingle(C, b + 20) + 0.5) outBox++;
                    }
                    // normale moyenne : produit des diagonales (sens du jeu : vue de l'intérieur, donc vers le haut pour un sol)
                    double ax = P[24][0] - P[0][0], ay = P[24][1] - P[0][1], az = P[24][2] - P[0][2], bx = P[20][0] - P[4][0], by = P[20][1] - P[4][1], bz = P[20][2] - P[4][2];
                    double nx = ay * bz - az * by, ny = az * bx - ax * bz, nz = ax * by - ay * bx, nl = Math.Sqrt(nx * nx + ny * ny + nz * nz); ny = nl > 1e-9 ? ny / nl : 0;
                    cls[fl >= 0x2000 ? 1 : 0, ny > 0.5 ? 0 : ny >= DOWN ? 1 : 2]++;
                    // plafond : tourné vers le bas et haut au-dessus du relief (ou marqué 0x2000 : la voûte). Les dessous de rochers et
                    // les surplombs proches du sol restent : vus de biais, ce sont eux qui ferment le bord d'un rocher.
                    bool near = nr0 > 0 && Math.Abs(P[12][0] - nx0) < nr0 && Math.Abs(P[12][2] - nz0) < nr0;
                    { bool high = true; for (int p = 0; p < 25 && high; p++) if (P[p][1] + SHIFT_Y <= CUT_Y) high = false;
                      double g0 = Relief(P[12][0], P[12][2]); if (high) { ceil++;
                        if (near) { double dyy = P[12][1] + SHIFT_Y - g0; string wk = "ecarte plafond : " + (fl >= 0x2000 ? "marque" : ny < FLAT ? "a plat" : "haut") + ", " + (double.IsNaN(dyy) || double.IsInfinity(dyy) ? "relief mur" : dyy < 45 ? "< 45 m du relief" : dyy < 90 ? "45-90 m" : dyy < 150 ? "90-150 m" : "> 150 m") + ", ny " + (ny < -0.9 ? "< -0.9" : ny < -0.6 ? "-0.9..-0.6" : "-0.6..-0.25"); int c; why.TryGetValue(wk, out c); why[wk] = c + 1; }
                        continue; } if (ny < DOWN) low++; }
                    { double g = Relief(P[12][0], P[12][2]), dy = P[12][1] + SHIFT_Y - g; int c = ny > 0.5 ? 0 : 1;
                      int h = double.IsNaN(g) ? 0 : double.IsPositiveInfinity(g) ? 1 : dy < -5 ? 2 : dy < -1 ? 3 : dy < -0.3 ? 4 : dy < 0.3 ? 5 : dy < 1 ? 6 : dy < 3 ? 7 : dy < 10 ? 8 : dy < 40 ? 9 : 10; hg[c, h]++; }
                    // recouvert : tout le carreau est sous le relief déjà affiché, ou à fleur (le maillage double le relief là où le sol est nu)
                    bool covered = true;
                    for (int p = 0; p < 25 && covered; p++) { double g = Relief(P[p][0], P[p][2]); if (!(P[p][1] + SHIFT_Y <= g + COVER) || double.IsPositiveInfinity(g)) covered = false; }
                    bool hid = covered;      // pas ecrit (le relief le montre deja), mais il compte pour le coeur de roche
                    if (covered) { under++; if (near) { int c; why.TryGetValue("ecarte : sous le relief", out c); why["ecarte : sous le relief"] = c + 1; } }
                    { bool up = false, dn = false, wl = false; for (int p = 0; p < 25; p++) { if (P[p][1] + SHIFT_Y > CUT_Y) up = true; else dn = true; if (double.IsPositiveInfinity(Relief(P[p][0], P[p][2]))) wl = true; }
                      if (up && dn && !wl) { int kb = (int)Math.Floor((P[12][0] + 8000) / 250) * 1000 + (int)Math.Floor((P[12][2] + 8000) / 250); int cb; strad.TryGetValue(kb, out cb); strad[kb] = cb + 1; } }
                    if (near) { double wa = Math.Sqrt(Math.Pow(P[2][0]-P[22][0],2)+Math.Pow(P[2][1]-P[22][1],2)+Math.Pow(P[2][2]-P[22][2],2)), wb = Math.Sqrt(Math.Pow(P[10][0]-P[14][0],2)+Math.Pow(P[10][1]-P[14][1],2)+Math.Pow(P[10][2]-P[14][2],2)); double ra = Math.Min(wa, wb) / Math.Max(Math.Max(wa, wb), 1e-9), big = Math.Max(wa, wb);
                      string wq = "forme : " + (fl >= 0x2000 ? "marque, " : "") + (ra < 0.05 ? "lame < 1/20" : ra < 0.15 ? "lame < 1/7" : ra < 0.4 ? "allonge" : "carre") + ", long " + (big < 8 ? "< 8 m" : big < 24 ? "8-24 m" : big < 48 ? "24-48 m" : "> 48 m"); int cq; why.TryGetValue(wq, out cq); why[wq] = cq + 1; }
                    if (near) { int nq = 0; double lo = 1e9; for (int p = 0; p < 25; p++) { double yy = P[p][1] + SHIFT_Y; if (yy <= CUT_Y) nq++; if (yy < lo) lo = yy; }
                      string wk = nq < 25 ? "garde, a cheval sur la coupe, " + (fl >= 0x2000 ? "marque, " : "") + (ny > 0.5 ? "sol" : ny >= DOWN ? "paroi" : "surplomb") + ", s " + s + ", " + (nq <= 3 ? "1-3" : nq <= 8 ? "4-8" : nq <= 15 ? "9-15" : "16-24") + " points dessous, creux " + (CUT_Y - lo < 2 ? "< 2 m" : CUT_Y - lo < 6 ? "2-6 m" : CUT_Y - lo < 15 ? "6-15 m" : "> 15 m")
                        : "garde, " + (fl >= 0x2000 ? "marque, " : "") + (ny > 0.5 ? "sol" : ny >= DOWN ? "paroi" : "surplomb") + ", s " + s; int c; why.TryGetValue(wk, out c); why[wk] = c + 1; }
                    // Allègement : un carreau presque plan devient 2 triangles ; sinon un éventail autour de son point central, chaque
                    // bord étant coupé en deux s'il est courbe. La décision d'un bord ne dépend que de ses 5 points, que les deux
                    // carreaux voisins partagent : ils coupent donc le bord au même endroit, sans fente.
                    bool[] split = new bool[4]; int ns = 0;
                    for (int ed = 0; ed < 4; ed++) { int e0 = EDGE[ed, 0], e4 = EDGE[ed, 1], stp = (e4 - e0) / 4;
                        for (int t = 1; t < 4; t++) { double f = t / 4.0; if (Dist(P[e0 + t * stp], P[e0][0] + (P[e4][0] - P[e0][0]) * f, P[e0][1] + (P[e4][1] - P[e0][1]) * f, P[e0][2] + (P[e4][2] - P[e0][2]) * f) > tol) split[ed] = true; }
                        if (split[ed]) ns++; }
                    bool fan = ns > 0 || Err(P, 1) > tol;
                    if (!hid) { lev[fan ? 1 + ns / 2 + (ns > 0 ? 1 : 0) : 0]++; kept++; tris += fan ? 4 + ns : 2; }
                    if (stats) continue;
                    int nb = 0;
                    if (fan) { ring[nb++] = 12; for (int ed = 0; ed < 4; ed++) { ring[nb++] = EDGE[ed, 0]; if (split[ed]) ring[nb++] = (EDGE[ed, 0] + EDGE[ed, 1]) / 2; } }
                    else { ring[nb++] = 0; ring[nb++] = 4; ring[nb++] = 24; ring[nb++] = 20; }
                    if (CNT == null) { CNT = new sbyte[(long)CG * CG]; MRK = new uint[(long)CG * CG / 32]; TCH = new uint[(long)CG * CG / 32]; }
                    for (int t = 1; t + (fan ? 0 : 1) < nb; t++) Cover(P[ring[0]], P[ring[t]], P[ring[t + 1 < nb ? t + 1 : 1]], fl >= 0x2000);
                    if (hid) continue;      // sous le relief : il compte pour le coeur de roche, mais n'est pas ecrit
                    long key = ((long)Math.Floor((P[12][0] + 8000) / BLOCK) << 32) | (uint)(long)Math.Floor((P[12][2] + 8000) / BLOCK);
                    Block B; if (!blocks.TryGetValue(key, out B)) { B = new Block(); B.X = (int)(key >> 32); B.Z = (int)(key & 0xffffffff); blocks[key] = B; }
                    int v0 = B.P.Count / 3; List<int> BI = B.I;
                    for (int t = 0; t < nb; t++) { double[] w = P[ring[t]]; B.P.Add((float)w[0]); B.P.Add((float)(w[1] + SHIFT_Y)); B.P.Add((float)w[2]); }
                    if (fan) for (int t = 1; t < nb; t++) { BI.Add(v0); BI.Add(v0 + t); BI.Add(v0 + (t + 1 < nb ? t + 1 : 1)); }
                    else { BI.Add(v0); BI.Add(v0 + 1); BI.Add(v0 + 2); BI.Add(v0); BI.Add(v0 + 2); BI.Add(v0 + 3); }
                }
            }
        }
        Console.WriteLine(quads + " carreaux lus (" + dup + " en double, " + shortFiles + " fichiers d'un autre format), " + (100.0 * (pts - outBox) / Math.Max(1, pts)).ToString("F3", CultureInfo.InvariantCulture) + " % des points dans la boîte de leur noeud");
        for (int f = 0; f < 2; f++) Console.WriteLine("  " + (f == 0 ? "ordinaires" : "marqués 0x2000") + " : " + cls[f, 0] + " sols, " + cls[f, 1] + " parois, " + cls[f, 2] + " plafonds");
        Console.WriteLine(kept + " carreaux gardés (" + ceil + " plafonds et " + under + " carreaux recouverts par le relief écartés, " + low + " surplombs gardés) : " + lev[0] + " plans, " + lev[1] + " en éventail, " + (lev[2] + lev[3] + lev[4]) + " en éventail à bords coupés, soit " + tris + " triangles (tolérance " + N(tol) + " m)");
        { string[] nm = { "hors relief", "dans un mur", "< -5 m", "-5..-1", "-1..-0.3", "-0.3..0.3", "0.3..1", "1..3", "3..10", "10..40", "> 40 m" };
          for (int c = 0; c < 2; c++) { StringBuilder sb = new StringBuilder("  " + (c == 0 ? "sols" : "parois") + " par rapport au relief :"); for (int h = 0; h < 11; h++) sb.Append(" " + nm[h] + " = " + hg[c, h] + " ;"); Console.WriteLine(sb); } }
        foreach (KeyValuePair<string, int> kv in why) Console.WriteLine("  pres : " + kv.Key + " = " + kv.Value);
        { List<KeyValuePair<int, int>> ls = new List<KeyValuePair<int, int>>(strad); ls.Sort((qa, qb) => qb.Value - qa.Value); int tot = 0; foreach (KeyValuePair<int, int> kv in ls) tot += kv.Value;
          Console.WriteLine("  a cheval sur la coupe, hors murs : " + tot + " carreaux dans " + ls.Count + " carres");
          for (int i = 0; i < ls.Count && i < 14; i++) Console.WriteLine("    carre centre (" + ((ls[i].Key / 1000) * 250 - 8000 + 125) + ", " + ((ls[i].Key % 1000) * 250 - 8000 + 125) + ") : " + ls[i].Value); }
        if (stats) return 0;
        Directory.CreateDirectory(outDir);
        if (CNT == null) { CNT = new sbyte[(long)CG * CG]; MRK = new uint[(long)CG * CG / 32]; TCH = new uint[(long)CG * CG / 32]; }
        Sections(PILLAR_MAX);
        foreach (string f in Directory.GetFiles(outDir, "*.bin")) File.Delete(f); foreach (string f in Directory.GetFiles(outDir, "*.c")) File.Delete(f);
        List<Block> list = new List<Block>(blocks.Values); list.Sort((p, r) => p.Z != r.Z ? p.Z.CompareTo(r.Z) : p.X.CompareTo(r.X));
        StringBuilder js = new StringBuilder("{\"tolerance\":" + N(tol) + ",\"cote\":" + N(BLOCK) + ",\"grottes\":[\n"); long totV = 0, totT = 0, totC = 0, bytes = 0; int done = 0;
        foreach (Block B in list) {
            int nv = B.P.Count / 3; double[] mn = { 1e30, 1e30, 1e30 }, mx = { -1e30, -1e30, -1e30 }, size = new double[3];
            for (int i = 0; i < B.P.Count; i++) { int t = i % 3; if (B.P[i] < mn[t]) mn[t] = B.P[i]; if (B.P[i] > mx[t]) mx[t] = B.P[i]; }
            for (int t = 0; t < 3; t++) size[t] = Math.Max(mx[t] - mn[t], 0.01);
            // soudure des sommets confondus, une fois quantifiés sur 16 bits (les carreaux voisins partagent leurs bords)
            Dictionary<long, int> weld = new Dictionary<long, int>(); int[] map = new int[nv]; List<ushort> qp = new List<ushort>();
            for (int v = 0; v < nv; v++) {
                long key = 0; int[] u = new int[3];
                for (int t = 0; t < 3; t++) { u[t] = (int)Math.Round((B.P[v * 3 + t] - mn[t]) / size[t] * 65535.0); if (u[t] < 0) u[t] = 0; if (u[t] > 65535) u[t] = 65535; key = (key << 16) | (uint)u[t]; }
                int w; if (!weld.TryGetValue(key, out w)) { w = qp.Count / 3; weld[key] = w; qp.Add((ushort)u[0]); qp.Add((ushort)u[1]); qp.Add((ushort)u[2]); }
                map[v] = w;
            }
            List<int> tri = new List<int>();
            for (int t = 0; t + 2 < B.I.Count; t += 3) { int i0 = map[B.I[t]], i1 = map[B.I[t + 1]], i2 = map[B.I[t + 2]]; if (i0 == i1 || i1 == i2 || i0 == i2) continue; tri.Add(i0); tri.Add(i1); tri.Add(i2); }
            if (tri.Count == 0) continue;
            int V = qp.Count / 3; double[] nr = new double[V * 3];
            for (int t = 0; t + 2 < tri.Count; t += 3) {
                int i0 = tri[t] * 3, i1 = tri[t + 1] * 3, i2 = tri[t + 2] * 3;
                double ax = (qp[i1] - qp[i0]) * size[0], ay = (qp[i1 + 1] - qp[i0 + 1]) * size[1], az = (qp[i1 + 2] - qp[i0 + 2]) * size[2];
                double bx = (qp[i2] - qp[i0]) * size[0], by = (qp[i2 + 1] - qp[i0 + 1]) * size[1], bz = (qp[i2 + 2] - qp[i0 + 2]) * size[2];
                double nx = ay * bz - az * by, ny = az * bx - ax * bz, nz = ax * by - ay * bx;
                nr[i0] += nx; nr[i0 + 1] += ny; nr[i0 + 2] += nz; nr[i1] += nx; nr[i1 + 1] += ny; nr[i1 + 2] += nz; nr[i2] += nx; nr[i2 + 1] += ny; nr[i2 + 2] += nz;
            }
            bool small = V <= 65536; byte[] ob = new byte[V * 12 + tri.Count * (small ? 2 : 4)];
            for (int v = 0; v < V; v++) {
                int q = v * 12;
                for (int t = 0; t < 3; t++) { ob[q + 2 * t] = (byte)qp[v * 3 + t]; ob[q + 2 * t + 1] = (byte)(qp[v * 3 + t] >> 8); }
                double len = Math.Sqrt(nr[v * 3] * nr[v * 3] + nr[v * 3 + 1] * nr[v * 3 + 1] + nr[v * 3 + 2] * nr[v * 3 + 2]); if (len < 1e-12) len = 1;
                for (int t = 0; t < 3; t++) { ob[q + 6 + t] = (byte)(sbyte)Math.Round(nr[v * 3 + t] / len * 127.0); ob[q + 9 + t] = (byte)ROCK[t]; }
            }
            if (small) { int p = V * 12; foreach (int i in tri) { ob[p++] = (byte)i; ob[p++] = (byte)(i >> 8); } }
            else Buffer.BlockCopy(tri.ToArray(), 0, ob, V * 12, tri.Count * 4);
            // roche coupee du carre de 250 m, avec une case de bord : deux plans de 252 x 252 bits, toute la roche puis les
            // coeurs seuls (les seuls valables quand la coupe descend plus bas). On retire d'abord les miettes (fentes d'une
            // case entre deux triangles), puis on deborde d'un metre pour que l'aplat rejoigne le bord de la roche.
            int nc = 0;
            { const int WN = 258, PL = (252 * 252 + 7) / 8; bool[] c0 = new bool[WN * WN], c1 = new bool[WN * WN]; int wx = (int)(B.X * BLOCK) - 4, wz = (int)(B.Z * BLOCK) - 4;
              byte[] cb = new byte[2 * PL];
              for (int pl = 0; pl < 2; pl++) {
                for (int j = 0; j < WN; j++) for (int i = 0; i < WN; i++) c0[j * WN + i] = Bare(wx + i, wz + j, pl == 1);
                for (int pass = 0; pass < 3; pass++) { bool grow = pass > 0;
                    for (int j = 0; j < WN; j++) for (int i = 0; i < WN; i++) { bool r = !grow;
                        for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++) { int ii = i + di, jj = j + dj; bool v = ii >= 0 && jj >= 0 && ii < WN && jj < WN && c0[jj * WN + ii]; if (grow) r |= v; else r &= v; }
                        c1[j * WN + i] = r; }
                    bool[] sw = c0; c0 = c1; c1 = sw; }
                for (int j = 0; j < 252; j++) for (int i = 0; i < 252; i++) if (c0[(j + 3) * WN + i + 3]) { int k = j * 252 + i; cb[pl * PL + (k >> 3)] |= (byte)(1 << (k & 7)); if (pl == 0 && i > 0 && j > 0 && i < 251 && j < 251) nc++; } }
              if (nc > 0) { File.WriteAllBytes(Path.Combine(outDir, done + ".c"), cb); bytes += cb.Length; totC += nc; } }
            File.WriteAllBytes(Path.Combine(outDir, done + ".bin"), ob); bytes += ob.Length; totV += V; totT += tri.Count / 3;
            js.Append((done > 0 ? ",\n" : "") + "[\"Cave_MinusField_" + B.X + "_" + B.Z + "\"," + N(mn[0]) + "," + N(mn[1]) + "," + N(mn[2]) + "," + N(size[0]) + "," + N(size[1]) + "," + N(size[2]) + "," + V + "," + tri.Count + "," + nc + "]");
            done++;
        }
        js.Append("\n]}\n");
        File.WriteAllText(Path.Combine(outDir, "grottes.json"), js.ToString(), new UTF8Encoding(false));
        Console.WriteLine(done + " morceaux, " + totV + " sommets, " + totT + " triangles, " + totC + " m2 de roche coupee, " + (bytes >> 20) + " Mo");
        return 0;
    }
}
