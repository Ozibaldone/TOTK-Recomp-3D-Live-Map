// Exporte l'intérieur des grottes (parois) pour la carte 3D.
// Chaque grotte du jeu est un octree (Cave/cave017/<grotte>/C.crbin) dont les mailles sont rangées dans des fichiers .chunk
// compressés par MeshCodec. Format décrit dans LISEZMOI.md, section « Grottes ».
// Usage : grottes.exe <dossier de sortie> [détail=1] [stats [grotte]] [poses=fichier]
//   poses : fichier écrit par « structures.exe … poses=fichier ». Le jeu range le maillage de certaines îles du ciel autour
//           de l'origine et le pose à sa place par un acteur du même nom : on applique cette pose aux sommets, sinon l'île
//           reste à l'origine (où le site l'ignore) et son sol manque sous ses rochers.
//   détail : nombre de niveaux au-dessus du plus fin (0 = maillage complet, 1 = quatre fois moins de triangles, ...)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

public static class Grottes {
    const string ROOT = "Cave/cave017/";
    static byte[] C;
    static uint U(int o) { return BitConverter.ToUInt32(C, o); }
    static float F(int o) { return BitConverter.ToSingle(C, o); }
    static readonly double[] ROCK = { 172, 160, 142 };
    static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
    const double POSE_MARGIN = 60;

    class Cave { public string Name; public double[] Min = new double[3], Size = new double[3]; public int V, I, Level; }

    public static int Main(string[] a) {
        if (a.Length < 1) { Console.WriteLine("Usage : grottes.exe <dossier de sortie> [détail=1] [stats [grotte]]"); return 1; }
        Dictionary<string, double[]> poses = new Dictionary<string, double[]>(); int posed = 0, poseDup = 0;
        { List<string> rest = new List<string>(); foreach (string s in a) { if (!s.StartsWith("poses=")) { rest.Add(s); continue; }
            foreach (string line in File.ReadAllLines(s.Substring(6))) { string[] q = line.Split('\t'); if (q.Length < 13) continue; double[] X = new double[12]; for (int i = 0; i < 12; i++) X[i] = double.Parse(q[i + 1], CultureInfo.InvariantCulture); if (poses.ContainsKey(q[0])) poseDup++; else poses[q[0]] = X; } }
          a = rest.ToArray(); }
        string outDir = a[0]; int detail = a.Length > 1 ? int.Parse(a[1]) : 1; bool stats = a.Length > 2 && a[2] == "stats"; string only = a.Length > 3 ? a[3] : null;
        Zstd.Init(); Rom.LoadIndex();
        // grotte -> dossier des morceaux
        SortedDictionary<string, string> caves = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Regex re = new Regex("^Cave/cave017/([^/]+)/(C[.]crbin[.][0-9a-f]+/)[0-9]+[.]chunk$");
        foreach (string p in Rom.Index.Keys) { Match m = re.Match(p); if (m.Success && !caves.ContainsKey(m.Groups[1].Value)) caves[m.Groups[1].Value] = ROOT + m.Groups[1].Value + "/" + m.Groups[2].Value; }
        if (!stats) Directory.CreateDirectory(outDir);
        List<Cave> done = new List<Cave>(); long totV = 0, totT = 0, bytes = 0; double worst = 0; string worstName = ""; int skipped = 0;
        int devN = 0, devBad = 0; int[] hist = new int[64], flags = new int[16]; Dictionary<uint, int> mats = new Dictionary<uint, int>();
        using (FileStream fs = Rom.Open()) {
            foreach (KeyValuePair<string, string> kv in caves) {
                if (only != null && kv.Key != only) continue;
                string crbin = ROOT + kv.Key + "/C.crbin";
                if (!Rom.Index.ContainsKey(crbin)) { skipped++; continue; }
                C = Rom.Read(fs, crbin);
                if (C.Length < 0xF0 || Encoding.ASCII.GetString(C, 0, 7) != "cave017") { skipped++; continue; }
                int oN = (int)U(0x68), nN = (int)U(0x6C), oCh = (int)U(0x70), oBox = (int)U(0x80), oFirst = (int)U(0x88), oE = (int)U(0x98), nE = (int)U(0x9C);
                double[] org = { F(0xB8), F(0xBC), F(0xC0) }; double cell = F(0xC4); int maxL = (int)U(0xC8);
                if (nN <= 0 || nE <= 0 || oE + 12 * nE > C.Length || oFirst + 16 * nN > C.Length) { skipped++; continue; }
                int target = Math.Max(0, maxL - detail);
                // noeuds retenus : ceux du niveau visé, ou les feuilles moins profondes
                bool[] isChild = new bool[nN];
                for (int n = 0; n < nN; n++) for (uint c = U(oCh + 8 * n); c < U(oCh + 8 * n + 4) && c < nN; c++) isChild[c] = true;
                List<int> pickd = new List<int>(); Stack<int> st = new Stack<int>();
                for (int n = nN - 1; n >= 0; n--) if (!isChild[n]) st.Push(n);
                while (st.Count > 0) {
                    int n = st.Pop(); int L = BitConverter.ToUInt16(C, oN + 8 * n + 6); uint c0 = U(oCh + 8 * n), c1 = U(oCh + 8 * n + 4);
                    if (L >= target || c1 <= c0) pickd.Add(n); else for (uint c = c0; c < c1 && c < nN; c++) st.Push((int)c);
                }
                Dictionary<int, byte[]> chunks = new Dictionary<int, byte[]>();
                List<double> pos = new List<double>(); List<uint> attr = new List<uint>(); List<int> idx = new List<int>();
                bool bad = false;
                foreach (int n in pickd) {
                    int L = BitConverter.ToUInt16(C, oN + 8 * n + 6);
                    double S = cell * Math.Pow(2, maxL - L), k = S / 4096.0; double[] o = new double[3];
                    for (int j = 0; j < 3; j++) o[j] = org[j] + (BitConverter.ToUInt16(C, oN + 8 * n + 2 * j)) * S - 2048 * k;
                    int e0 = (int)U(oFirst + 16 * n), e1 = n + 1 < nN ? (int)U(oFirst + 16 * (n + 1)) : nE;
                    // plages de triangles par fichier, fusionnées (chaque maille est listée deux fois : entière puis par matériau)
                    SortedDictionary<long, int> ranges = new SortedDictionary<long, int>();
                    for (int e = e0; e < e1 && e < nE; e++) {
                        int off = (int)U(oE + 12 * e), tri = (int)U(oE + 12 * e + 4); uint w = U(oE + 12 * e + 8); long key = ((long)(w >> 16) << 32) | (uint)off; int old;
                        flags[(w >> 12) & 15]++;
                        if (!ranges.TryGetValue(key, out old) || old < tri) ranges[key] = tri;
                    }
                    Dictionary<int, int> remap = new Dictionary<int, int>(); int curChunk = -1, endDone = 0; double[] mn = { 1e30, 1e30, 1e30 }, mx = { -1e30, -1e30, -1e30 };
                    foreach (KeyValuePair<long, int> r in ranges) {
                        int ch = (int)(r.Key >> 32), off = (int)(r.Key & 0xffffffff), end = off + 3 * r.Value;
                        if (ch != curChunk) { curChunk = ch; endDone = 0; remap.Clear(); }
                        if (off < endDone) off = endDone;      // partie déjà émise
                        if (end <= off) continue;
                        byte[] d;
                        if (!chunks.TryGetValue(ch, out d)) {
                            string cp = kv.Value + ch.ToString("D6") + ".chunk";
                            if (!Rom.Index.ContainsKey(cp)) { bad = true; break; }
                            int vs, isz; d = McFile.DecompressChunk(Rom.Read(fs, cp), out vs, out isz); chunks[ch] = d;
                        }
                        if (end * 2 > d.Length) { bad = true; break; }
                        for (int i = off; i < end; i++) {
                            int v = BitConverter.ToUInt16(d, 2 * i), nv;
                            if (!remap.TryGetValue(v, out nv)) {
                                if (v * 28 + 28 > d.Length) { bad = true; break; }
                                uint A = BitConverter.ToUInt32(d, v * 28), w1 = BitConverter.ToUInt32(d, v * 28 + 16), w2 = BitConverter.ToUInt32(d, v * 28 + 20), w3 = BitConverter.ToUInt32(d, v * 28 + 24);   // second bloc : la position propre au niveau (le premier est la position fondue vers le niveau parent)
                                double x = o[0] + ((w1 >> 6) & 0x1FFF) * k, y = o[1] + (w1 >> 19) * k, z = o[2] + (w2 & 0x1FFF) * k;
                                nv = pos.Count / 3; pos.Add(x); pos.Add(y); pos.Add(z); attr.Add(w3); remap[v] = nv;
                                mn[0] = Math.Min(mn[0], x); mn[1] = Math.Min(mn[1], y); mn[2] = Math.Min(mn[2], z); mx[0] = Math.Max(mx[0], x); mx[1] = Math.Max(mx[1], y); mx[2] = Math.Max(mx[2], z);
                                if (stats) { hist[(w3 >> 14) & 63]++; int c; mats.TryGetValue(A, out c); mats[A] = c + 1; }
                            }
                            idx.Add(nv);
                        }
                        if (bad) break;
                        endDone = end;
                    }
                    if (bad) break;
                    // contrôle : sur une feuille, les sommets doivent retomber dans la boîte du noeud donnée par le jeu
                    if (U(oCh + 8 * n + 4) <= U(oCh + 8 * n) && mn[0] < 1e29) {
                        double dev = 0;
                        for (int j = 0; j < 3; j++) { dev = Math.Max(dev, Math.Abs(mn[j] - F(oBox + 24 * n + 4 * j))); dev = Math.Max(dev, Math.Abs(mx[j] - F(oBox + 24 * n + 12 + 4 * j))); }
                        devN++; if (dev > 0.5) { devBad++; if (stats && devBad <= 12) Console.WriteLine("  ecart " + N(dev) + " " + kv.Key + " noeud " + n + " niveau " + L + " calc " + N(mn[0]) + " " + N(mn[1]) + " " + N(mn[2]) + " .. " + N(mx[0]) + " " + N(mx[1]) + " " + N(mx[2]) + " jeu " + N(F(oBox + 24 * n)) + " " + N(F(oBox + 24 * n + 4)) + " " + N(F(oBox + 24 * n + 8)) + " .. " + N(F(oBox + 24 * n + 12)) + " " + N(F(oBox + 24 * n + 16)) + " " + N(F(oBox + 24 * n + 20))); }
                        if (dev > worst) { worst = dev; worstName = kv.Key + " noeud " + n + " niveau " + L; }
                    }
                }
                if (bad || idx.Count == 0) { skipped++; Console.WriteLine("  ignorée : " + kv.Key); continue; }
                Cave cv = new Cave(); cv.Name = kv.Key; cv.V = pos.Count / 3; cv.I = idx.Count; cv.Level = target;
                double[] bmin = { 1e30, 1e30, 1e30 }, bmax = { -1e30, -1e30, -1e30 };
                for (int i = 0; i < pos.Count; i++) { int j = i % 3; if (pos[i] < bmin[j]) bmin[j] = pos[i]; if (pos[i] > bmax[j]) bmax[j] = pos[i]; }
                // Maillage rangé autour de l'origine (sa boîte la contient, à POSE_MARGIN près) : on le pose là où l'acteur du
                // même nom le met. Les autres sont déjà en coordonnées du monde, même quand un acteur porte leur nom : on n'y
                // touche pas (la Grande île céleste, par exemple, partirait 1 500 m trop haut).
                double[] X;
                if (poses.TryGetValue(kv.Key, out X) && bmin[0] < POSE_MARGIN && bmax[0] > -POSE_MARGIN && bmin[1] < POSE_MARGIN && bmax[1] > -POSE_MARGIN && bmin[2] < POSE_MARGIN && bmax[2] > -POSE_MARGIN && X[3] * X[3] + X[7] * X[7] + X[11] * X[11] > 1) {
                    for (int v = 0; v < pos.Count; v += 3) {
                        double x = pos[v], y = pos[v + 1], z = pos[v + 2];
                        pos[v] = X[0] * x + X[1] * y + X[2] * z + X[3]; pos[v + 1] = X[4] * x + X[5] * y + X[6] * z + X[7]; pos[v + 2] = X[8] * x + X[9] * y + X[10] * z + X[11];
                    }
                    double det = X[0] * (X[5] * X[10] - X[6] * X[9]) - X[1] * (X[4] * X[10] - X[6] * X[8]) + X[2] * (X[4] * X[9] - X[5] * X[8]);
                    if (det < 0) for (int t = 0; t + 2 < idx.Count; t += 3) { int w = idx[t + 1]; idx[t + 1] = idx[t + 2]; idx[t + 2] = w; }      // miroir : on rétablit le sens des triangles
                    for (int j = 0; j < 3; j++) { bmin[j] = 1e30; bmax[j] = -1e30; }
                    for (int i = 0; i < pos.Count; i++) { int j = i % 3; if (pos[i] < bmin[j]) bmin[j] = pos[i]; if (pos[i] > bmax[j]) bmax[j] = pos[i]; }
                    posed++; Console.WriteLine("  posée : " + kv.Key + " en " + N(X[3]) + " " + N(X[7]) + " " + N(X[11]));
                }
                for (int j = 0; j < 3; j++) { cv.Min[j] = bmin[j]; cv.Size[j] = Math.Max(bmax[j] - bmin[j], 0.01); }
                totV += cv.V; totT += cv.I / 3;
                if (!stats) {
                    // soudure des sommets confondus (les mailles du jeu ne partagent presque aucun sommet), une fois quantifiés sur 16 bits
                    Dictionary<long, int> weld = new Dictionary<long, int>(); int[] map = new int[cv.V]; List<ushort> qp = new List<ushort>(); List<uint> qa = new List<uint>();
                    for (int v = 0; v < cv.V; v++) {
                        long key = 0; int[] u = new int[3];
                        for (int j = 0; j < 3; j++) { u[j] = (int)Math.Round((pos[v * 3 + j] - cv.Min[j]) / cv.Size[j] * 65535.0); if (u[j] < 0) u[j] = 0; if (u[j] > 65535) u[j] = 65535; key = (key << 16) | (uint)u[j]; }
                        int w;
                        if (!weld.TryGetValue(key, out w)) { w = qa.Count; weld[key] = w; qp.Add((ushort)u[0]); qp.Add((ushort)u[1]); qp.Add((ushort)u[2]); qa.Add(attr[v]); }
                        map[v] = w;
                    }
                    List<int> tri = new List<int>();
                    for (int t = 0; t + 2 < idx.Count; t += 3) { int i0 = map[idx[t]], i1 = map[idx[t + 1]], i2 = map[idx[t + 2]]; if (i0 == i1 || i1 == i2 || i0 == i2) continue; tri.Add(i0); tri.Add(i1); tri.Add(i2); }
                    totV += qa.Count - cv.V; totT += tri.Count / 3 - cv.I / 3; cv.V = qa.Count; cv.I = tri.Count;
                    // normales : somme des normales de faces (pondérée par l'aire)
                    double[] nr = new double[cv.V * 3];
                    for (int t = 0; t + 2 < tri.Count; t += 3) {
                        int i0 = tri[t] * 3, i1 = tri[t + 1] * 3, i2 = tri[t + 2] * 3;
                        double ax = (qp[i1] - qp[i0]) * cv.Size[0], ay = (qp[i1 + 1] - qp[i0 + 1]) * cv.Size[1], az = (qp[i1 + 2] - qp[i0 + 2]) * cv.Size[2];
                        double bx = (qp[i2] - qp[i0]) * cv.Size[0], by = (qp[i2 + 1] - qp[i0 + 1]) * cv.Size[1], bz = (qp[i2 + 2] - qp[i0 + 2]) * cv.Size[2];
                        double nx = ay * bz - az * by, ny = az * bx - ax * bz, nz = ax * by - ay * bx;
                        nr[i0] += nx; nr[i0 + 1] += ny; nr[i0 + 2] += nz; nr[i1] += nx; nr[i1 + 1] += ny; nr[i1 + 2] += nz; nr[i2] += nx; nr[i2 + 1] += ny; nr[i2 + 2] += nz;
                    }
                    bool small = cv.V <= 65536; int isz2 = small ? 2 : 4;
                    byte[] ob = new byte[cv.V * 12 + cv.I * isz2];
                    for (int v = 0; v < cv.V; v++) {
                        int q = v * 12;
                        for (int j = 0; j < 3; j++) { ob[q + 2 * j] = (byte)qp[v * 3 + j]; ob[q + 2 * j + 1] = (byte)(qp[v * 3 + j] >> 8); }
                        double len = Math.Sqrt(nr[v * 3] * nr[v * 3] + nr[v * 3 + 1] * nr[v * 3 + 1] + nr[v * 3 + 2] * nr[v * 3 + 2]); if (len < 1e-12) len = 1;
                        for (int j = 0; j < 3; j++) ob[q + 6 + j] = (byte)(sbyte)Math.Round(nr[v * 3 + j] / len * 127.0);
                        // couleur : teinte de roche modulée par le champ d'occlusion du jeu (trois champs de 6 bits, 32 = pleine lumière)
                        uint w3 = qa[v];
                        for (int j = 0; j < 3; j++) { double f = Math.Min(((w3 >> (14 + 6 * j)) & 63) / 32.0, 1.0); ob[q + 9 + j] = (byte)Math.Round(ROCK[j] * (0.25 + 0.75 * f)); }
                    }
                    if (small) { int p = cv.V * 12; foreach (int i in tri) { ob[p++] = (byte)i; ob[p++] = (byte)(i >> 8); } }
                    else Buffer.BlockCopy(tri.ToArray(), 0, ob, cv.V * 12, cv.I * 4);
                    File.WriteAllBytes(Path.Combine(outDir, done.Count + ".bin"), ob); bytes += ob.Length;
                }
                done.Add(cv);
                if (stats && only != null) Console.WriteLine(cv.Name + " : niveau " + target + "/" + maxL + ", " + pickd.Count + " noeuds, " + cv.V + " sommets, " + cv.I / 3 + " triangles, boite " + N(cv.Min[0]) + " " + N(cv.Min[1]) + " " + N(cv.Min[2]) + " + " + N(cv.Size[0]) + " " + N(cv.Size[1]) + " " + N(cv.Size[2]));
            }
        }
        if (poses.Count > 0) Console.WriteLine(posed + " maillages posés par leur acteur (" + poses.Count + " poses lues, " + poseDup + " noms en double)");
        Console.WriteLine(done.Count + " grottes, " + skipped + " ignorées, " + totV + " sommets, " + totT + " triangles, " + (bytes >> 20) + " Mo");
        Console.WriteLine("écart maximal à la boîte du jeu (feuilles) : " + N(worst) + " m (" + worstName + ")");
        Console.WriteLine(devN + " feuilles contrôlées, " + devBad + " à plus de 0,5 m");
        if (stats) {
            StringBuilder sb = new StringBuilder("champ 6 bits (w3 >> 14) :"); for (int i = 0; i < 64; i++) sb.Append(" " + hist[i]); Console.WriteLine(sb);
            sb = new StringBuilder("drapeaux d'entrées :"); for (int i = 0; i < 16; i++) if (flags[i] > 0) sb.Append(" " + i.ToString("X") + "=" + flags[i]); Console.WriteLine(sb);
            List<KeyValuePair<uint, int>> l = new List<KeyValuePair<uint, int>>(mats); l.Sort((x, y) => y.Value.CompareTo(x.Value));
            sb = new StringBuilder(l.Count + " valeurs du mot A :"); for (int i = 0; i < Math.Min(30, l.Count); i++) sb.Append(" " + l[i].Key.ToString("X8") + "=" + l[i].Value); Console.WriteLine(sb);
            return 0;
        }
        StringBuilder js = new StringBuilder("{\"detail\":" + detail + ",\"grottes\":[\n");
        for (int i = 0; i < done.Count; i++) {
            Cave c = done[i];
            js.Append("[\"" + c.Name + "\"," + N(c.Min[0]) + "," + N(c.Min[1]) + "," + N(c.Min[2]) + "," + N(c.Size[0]) + "," + N(c.Size[1]) + "," + N(c.Size[2]) + "," + c.V + "," + c.I + "]" + (i + 1 < done.Count ? ",\n" : "\n"));
        }
        js.Append("]}\n");
        File.WriteAllText(Path.Combine(outDir, "grottes.json"), js.ToString(), new UTF8Encoding(false));
        return 0;
    }
}
