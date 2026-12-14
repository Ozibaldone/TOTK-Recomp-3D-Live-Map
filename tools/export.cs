// Exporte le terrain de TotK (TerrainArc/<champ>) en tuiles PNG pour le viewer web.
//   export.exe <champ> <dossier de sortie> <niveau max> [palette.txt]
// Par tuile (quadtree du jeu, niveau L, colonne x, ligne z) :
//   h/L/x_z.png : altitude 260x260, R = octet fort, G = octet faible (u16 * 800/65536 = metres)
//   c/L/x_z.png : couleur du sol 260x260 (melange des 2 materiaux de la tuile, palette tiree de MaterialAlb)
//   w/L/x_z.png : eau 68x68, R/G = altitude de la surface, B = type d'eau (255 = pas d'eau)
using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

public static class Png {
    static uint[] crcTable;
    static uint Crc(byte[] d, int off, int len, uint crc) {
        if (crcTable == null) { uint[] t = new uint[256]; for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[n] = c; } crcTable = t; }
        for (int i = 0; i < len; i++) crc = crcTable[(crc ^ d[off + i]) & 255] ^ (crc >> 8);
        return crc;
    }
    static void Chunk(Stream s, string type, byte[] data) {
        byte[] t = Encoding.ASCII.GetBytes(type);
        WriteBE(s, (uint)data.Length); s.Write(t, 0, 4); s.Write(data, 0, data.Length);
        uint c = Crc(t, 0, 4, 0xFFFFFFFFu); c = Crc(data, 0, data.Length, c);
        WriteBE(s, c ^ 0xFFFFFFFFu);
    }
    static void WriteBE(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
    // RGB 8 bits, filtre Sub. Pas de chunk gAMA/sRGB : le navigateur rend les octets tels quels.
    // Avec alpha (un octet par pixel), l'image est écrite en RVBA.
    public static void Write(string path, int w, int h, byte[] rgb, byte[] alpha = null) {
        int ch = alpha == null ? 3 : 4;
        if (alpha != null) { byte[] q = new byte[w * h * 4]; for (int i = 0; i < w * h; i++) { q[i * 4] = rgb[i * 3]; q[i * 4 + 1] = rgb[i * 3 + 1]; q[i * 4 + 2] = rgb[i * 3 + 2]; q[i * 4 + 3] = alpha[i]; } rgb = q; }
        int stride = w * ch;
        byte[] raw = new byte[h * (stride + 1)];
        for (int y = 0; y < h; y++) {
            int o = y * (stride + 1), s = y * stride;
            raw[o] = 1;
            for (int i = 0; i < stride; i++) raw[o + 1 + i] = (byte)(rgb[s + i] - (i >= ch ? rgb[s + i - ch] : 0));
        }
        uint a = 1, b = 0;
        for (int i = 0; i < raw.Length; i++) { a = (a + raw[i]) % 65521; b = (b + a) % 65521; }
        MemoryStream z = new MemoryStream();
        z.WriteByte(0x78); z.WriteByte(0xDA);
        using (DeflateStream ds = new DeflateStream(z, CompressionLevel.Optimal, true)) ds.Write(raw, 0, raw.Length);
        WriteBE(z, (b << 16) | a);
        using (FileStream f = new FileStream(path, FileMode.Create, FileAccess.Write)) {
            byte[] sig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            f.Write(sig, 0, 8);
            byte[] ihdr = { (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h, 8, (byte)(ch == 4 ? 6 : 2), 0, 0, 0 };
            Chunk(f, "IHDR", ihdr); Chunk(f, "IDAT", z.ToArray()); Chunk(f, "IEND", new byte[0]);
        }
    }
}

public static class Terrain {
    public const int N = 260;   // 256 echantillons + 2 de bordure de chaque cote
    public const int WN = 68;   // eau : 64 + 2 de bordure de chaque cote

    // .hght : deux plans de 4 bits puis un plan de 8 bits ; chaque ligne est codee en differences depuis 0.
    public static ushort[] Height(byte[] d) {
        ushort[] h = new ushort[N * N];
        int o2 = N * N / 2, oB = N * N;
        for (int y = 0; y < N; y++) {
            int acc = 0;
            for (int x = 0; x < N; x++) {
                int i = y * N + x, b1 = d[i >> 1], b2 = d[o2 + (i >> 1)];
                int n1 = (i & 1) == 0 ? (b1 >> 4) : (b1 & 15), n2 = (i & 1) == 0 ? (b2 >> 4) : (b2 & 15);
                acc += ((sbyte)d[oB + i]) * 256 + 16 * (n2 - 7) + (n1 - 8);
                h[i] = (ushort)acc;
            }
        }
        // Le fond des gouffres (altitude 0) descend parfois d'un cran sous 0 et reboucle vers 65535.
        for (int pass = 0; pass < 4; pass++) {
            bool changed = false;
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) {
                int i = y * N + x; if (h[i] < 0xFC00) continue;
                if ((x > 0 && h[i - 1] < 0x800) || (x < N - 1 && h[i + 1] < 0x800) || (y > 0 && h[i - N] < 0x800) || (y < N - 1 && h[i + N] < 0x800)) { h[i] = 0; changed = true; }
            }
            if (!changed) break;
        }
        return h;
    }
    // .mate : 4 plans de 8 bits (materiau A, materiau B, poids de B, inutilise), lignes codees en differences.
    public static byte[][] Mate(byte[] d) {
        byte[][] p = new byte[3][];
        for (int k = 0; k < 3; k++) {
            p[k] = new byte[N * N];
            for (int y = 0; y < N; y++) { int acc = 0; for (int x = 0; x < N; x++) { acc = (acc + d[k * N * N + y * N + x]) & 255; p[k][y * N + x] = (byte)acc; } }
        }
        return p;
    }
    // Aux bords du monde la bordure vaut 0 : on y recopie le dernier echantillon reel.
    public static void FixEdges<T>(T[] a, int n, int b, int ch, int x, int z, int level) {
        int last = (1 << level) - 1;
        for (int y = 0; y < n; y++) for (int k = 0; k < b; k++) for (int c = 0; c < ch; c++) {
            if (x == 0) a[(y * n + k) * ch + c] = a[(y * n + b) * ch + c];
            if (x == last) a[(y * n + n - 1 - k) * ch + c] = a[(y * n + n - 1 - b) * ch + c];
        }
        for (int xx = 0; xx < n; xx++) for (int k = 0; k < b; k++) for (int c = 0; c < ch; c++) {
            if (z == 0) a[(k * n + xx) * ch + c] = a[(b * n + xx) * ch + c];
            if (z == last) a[((n - 1 - k) * n + xx) * ch + c] = a[((n - 1 - b) * n + xx) * ch + c];
        }
    }
}

public static class Export {
    class TileInfo { public int L, X, Z, Min, Max, Water; public bool Hole; }  // Water : 0 = pas de fichier (herite du parent), 1 = eau, 2 = fichier present mais sec

    static void Demorton(uint idx, out int x, out int z) {
        x = 0; z = 0;
        for (int b = 0; b < 16; b++) { x |= (int)((idx >> (2 * b)) & 1) << b; z |= (int)((idx >> (2 * b + 1)) & 1) << b; }
    }

    static int matTiles;
    public static int Main(string[] a) {
        if (a.Length < 3) { Console.WriteLine("usage: export <champ> <sortie> <niveau max> [stats | materiaux]"); return 1; }
        string field = a[0], outDir = a[1]; int maxLevel = int.Parse(a[2]);
        // Profondeurs : l'altitude du jeu vaut u16 * 1100 / 65536 - 1300 (mesure sur les objets poses au sol), contre u16 * 800 / 65536 a la Surface.
        // Les murs infranchissables (sous les lacs de la Surface) y sont ranges comme des fosses a l'altitude 0 : on les remonte en plateau sombre.
        bool minus = field == "MinusField"; double range = minus ? 1100.0 : 800.0;
        const int WALL_BELOW = 4096, WALL_TOP = 62500, WALL_RGB = 0x2A2630;
        // "materiaux" : n'ecrit que m/L/x_z.png (materiau A, materiau B, poids de B par point), pour le sol texture de la
        // version HD ; les niveaux sous MAT_MIN ne servent pas (les textures ne se voient que de pres).
        bool matOnly = a.Length > 3 && a[3] == "materiaux"; const int MAT_MIN = 4;
        bool stats = a.Length > 3 && a[3] == "stats"; long[] use = new long[128];      // "stats" : part de chaque materiau dans le champ
        Zstd.Init(); Rom.LoadIndex();
        int[] pal = new int[256];
        for (int i = 0; i < 256; i++) pal[i] = 0x3A3632;
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            LoadPalette(fs, pal);
        }
        Regex re = new Regex("^TerrainArc/" + Regex.Escape(field) + "/([0-9A-F])([0-9A-F]{8})\\.hght\\.ta\\.zs$");
        List<string> archives = new List<string>();
        foreach (string p in Rom.Index.Keys) { Match m = re.Match(p); if (m.Success && Convert.ToInt32(m.Groups[1].Value, 16) <= maxLevel) archives.Add(p); }
        if (matOnly) { for (int l = MAT_MIN; l <= maxLevel; l++) Directory.CreateDirectory(Path.Combine(outDir, "m", l.ToString())); }
        else for (int l = 0; l <= maxLevel; l++) foreach (string k in new string[] { "h", "c", "w" }) Directory.CreateDirectory(Path.Combine(outDir, k, l.ToString()));
        ConcurrentBag<TileInfo> tiles = new ConcurrentBag<TileInfo>();
        int done = 0; DateTime t0 = DateTime.Now;
        Parallel.ForEach(archives, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) },
            () => Rom.Open(),
            (path, state, fs) => {
                Dictionary<string, byte[]> hs = Sarc.Files(Zstd.Decompress(Rom.Read(fs, path)));
                string mp = path.Replace(".hght.", ".mate."), wp = path.Replace(".hght.", ".water.extm.");
                Dictionary<string, byte[]> ms = Rom.Index.ContainsKey(mp) ? Sarc.Files(Zstd.Decompress(Rom.Read(fs, mp))) : new Dictionary<string, byte[]>();
                Dictionary<string, byte[]> ws = Rom.Index.ContainsKey(wp) ? Sarc.Files(Zstd.Decompress(Rom.Read(fs, wp))) : new Dictionary<string, byte[]>();
                foreach (KeyValuePair<string, byte[]> kv in hs) {
                    string id = kv.Key.Substring(0, 10);
                    TileInfo ti = new TileInfo(); ti.L = Convert.ToInt32(id.Substring(1, 1), 16);
                    Demorton(Convert.ToUInt32(id.Substring(2), 16), out ti.X, out ti.Z);
                    string name = ti.X + "_" + ti.Z + ".png";
                    int N = Terrain.N;
                    if (matOnly) {
                        byte[] mm;
                        if (ti.L >= MAT_MIN && ms.TryGetValue(id + ".mate", out mm)) {
                            byte[][] pm = Terrain.Mate(mm); byte[] o = new byte[N * N * 3];
                            for (int i = 0; i < N * N; i++) { o[i * 3] = (byte)(pm[0][i] & 127); o[i * 3 + 1] = (byte)(pm[1][i] & 127); o[i * 3 + 2] = pm[2][i]; }
                            Terrain.FixEdges(o, N, 2, 3, ti.X, ti.Z, ti.L);
                            Png.Write(Path.Combine(outDir, "m", ti.L.ToString(), name), N, N, o);
                            System.Threading.Interlocked.Increment(ref matTiles);
                        }
                        continue;
                    }
                    ushort[] h = Terrain.Height(kv.Value);
                    Terrain.FixEdges(h, N, 2, 1, ti.X, ti.Z, ti.L);
                    bool[] wall = null;
                    if (minus) { wall = new bool[N * N]; for (int i = 0; i < N * N; i++) if (h[i] < WALL_BELOW) { wall[i] = true; h[i] = (ushort)WALL_TOP; } }
                    byte[] rgb = new byte[N * N * 3]; int mn = 65535, mx = 0;
                    for (int i = 0; i < N * N; i++) { rgb[i * 3] = (byte)(h[i] >> 8); rgb[i * 3 + 1] = (byte)h[i]; if (h[i] < mn) mn = h[i]; if (h[i] > mx) mx = h[i]; }
                    ti.Min = mn; ti.Max = mx;
                    Png.Write(Path.Combine(outDir, "h", ti.L.ToString(), name), N, N, rgb);
                    byte[] md;
                    if (ms.TryGetValue(id + ".mate", out md)) {
                        byte[][] p = Terrain.Mate(md);
                        // Le bit 7 d'un indice de matériau marque un trou du relief (abîme, bouche de grotte, puits) : alpha 0.
                        byte[] alpha = null;
                        for (int i = 0; i < N * N; i++) if (((p[0][i] | p[1][i]) & 128) != 0 && (wall == null || !wall[i])) { if (alpha == null) { alpha = new byte[N * N]; for (int j = 0; j < N * N; j++) alpha[j] = 255; } alpha[i] = 0; }
                        ti.Hole = alpha != null;
                        if (stats && ti.L == maxLevel) {
                            long[] loc = new long[128];
                            for (int i = 0; i < N * N; i++) if (wall == null || !wall[i]) { loc[p[0][i] & 127] += 255 - p[2][i]; loc[p[1][i] & 127] += p[2][i]; }
                            lock (use) for (int i = 0; i < 128; i++) use[i] += loc[i];
                        }
                        for (int i = 0; i < N * N; i++) {
                            int c0 = pal[p[0][i] & 127], c1 = pal[p[1][i] & 127], w = p[2][i];
                            if (wall != null && wall[i]) { c0 = c1 = WALL_RGB; }
                            rgb[i * 3] = (byte)((((c0 >> 16) & 255) * (255 - w) + ((c1 >> 16) & 255) * w + 127) / 255);
                            rgb[i * 3 + 1] = (byte)((((c0 >> 8) & 255) * (255 - w) + ((c1 >> 8) & 255) * w + 127) / 255);
                            rgb[i * 3 + 2] = (byte)(((c0 & 255) * (255 - w) + (c1 & 255) * w + 127) / 255);
                        }
                        Terrain.FixEdges(rgb, N, 2, 3, ti.X, ti.Z, ti.L);
                        Png.Write(Path.Combine(outDir, "c", ti.L.ToString(), name), N, N, rgb, alpha);
                    }
                    byte[] wd;
                    if (ws.TryGetValue(id + ".water.extm", out wd)) {
                        int W = Terrain.WN; int[] wh = new int[W * W]; byte[] wm = new byte[W * W]; bool any = false;
                        for (int i = 0; i < W * W; i++) { wh[i] = wd[i * 8] | (wd[i * 8 + 1] << 8); wm[i] = wd[i * 8 + 7]; if (wh[i] <= 16) { wh[i] = 0; wm[i] = 255; } else any = true; }
                        ti.Water = 2;
                        if (any) {
                            // Etend l'eau de 2 cases dans les zones seches pour que la surface ne plonge pas vers 0 au rivage.
                            for (int pass = 0; pass < 2; pass++) {
                                int[] nh = (int[])wh.Clone(); byte[] nm = (byte[])wm.Clone();
                                for (int y = 0; y < W; y++) for (int x = 0; x < W; x++) {
                                    int i = y * W + x; if (wh[i] != 0) continue;
                                    int best = 0; byte bm = 255;
                                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) {
                                        int xx = x + dx, yy = y + dy; if (xx < 0 || yy < 0 || xx >= W || yy >= W) continue;
                                        int j = yy * W + xx; if (wh[j] > best) { best = wh[j]; bm = wm[j]; }
                                    }
                                    nh[i] = best; nm[i] = bm;
                                }
                                wh = nh; wm = nm;
                            }
                            byte[] wrgb = new byte[W * W * 3];
                            for (int i = 0; i < W * W; i++) { wrgb[i * 3] = (byte)(wh[i] >> 8); wrgb[i * 3 + 1] = (byte)wh[i]; wrgb[i * 3 + 2] = wm[i]; }
                            Png.Write(Path.Combine(outDir, "w", ti.L.ToString(), name), W, W, wrgb);
                            ti.Water = 1;
                        }
                    }
                    tiles.Add(ti);
                }
                int d = System.Threading.Interlocked.Increment(ref done);
                if (d % 100 == 0) Console.WriteLine(d + "/" + archives.Count + " archives  " + (DateTime.Now - t0).TotalSeconds.ToString("F0") + " s");
                return fs;
            },
            fs => fs.Dispose());

        if (matOnly) { Console.WriteLine(matTiles + " tuiles de materiaux"); return 0; }
        // manifest : par niveau, liste a plat [x, z, min, max, eau, ...]
        List<TileInfo> all = new List<TileInfo>(tiles);
        all.Sort((p, q) => p.L != q.L ? p.L.CompareTo(q.L) : p.Z != q.Z ? p.Z.CompareTo(q.Z) : p.X.CompareTo(q.X));
        HashSet<long> set = new HashSet<long>(); foreach (TileInfo t in all) set.Add(((long)t.L << 40) | ((long)t.X << 20) | (long)t.Z);
        int orphans = 0; foreach (TileInfo t in all) if (t.L > 0 && !set.Contains(((long)(t.L - 1) << 40) | ((long)(t.X >> 1) << 20) | (long)(t.Z >> 1))) orphans++;
        StringBuilder sb = new StringBuilder();
        sb.Append("{\"field\":\"" + field + "\",\"worldSize\":16000,\"tileSamples\":256,\"border\":2,\"waterSamples\":64,\"heightScale\":" + (range / 65536.0).ToString("R", CultureInfo.InvariantCulture) + ",\"maxLevel\":" + maxLevel + ",\"levels\":[");
        for (int l = 0; l <= maxLevel; l++) {
            if (l > 0) sb.Append(',');
            sb.Append('['); bool first = true;
            foreach (TileInfo t in all) { if (t.L != l) continue; if (!first) sb.Append(','); first = false; sb.Append(t.X).Append(',').Append(t.Z).Append(',').Append(t.Min).Append(',').Append(t.Max).Append(',').Append(t.Water); }
            sb.Append(']');
        }
        sb.Append("],\n\"trous\":["); { bool first = true; foreach (TileInfo t in all) { if (!t.Hole) continue; if (!first) sb.Append(','); first = false; sb.Append(t.L).Append(',').Append(t.X).Append(',').Append(t.Z); } }
        sb.Append("]}");
        File.WriteAllText(Path.Combine(outDir, "manifest.json"), sb.ToString());
        if (stats) {
            long tot = 0; foreach (long u in use) tot += u;
            for (int i = 0; i < 128; i++) if (use[i] * 500 > tot) Console.WriteLine("materiau " + i + " : " + (use[i] * 100.0 / tot).ToString("F1") + " %  #" + pal[i].ToString("X6"));
        }
        Console.WriteLine("termine : " + all.Count + " tuiles, " + orphans + " sans parent, " + (DateTime.Now - t0).TotalSeconds.ToString("F0") + " s");
        return 0;
    }

    // Couleur moyenne de chaque materiau = mip 1x1 de TexToGo/MaterialAlb.txtg (blocs ASTC "void extent").
    static void LoadPalette(FileStream fs, int[] pal) {
        byte[] d = Rom.Read(fs, "TexToGo/MaterialAlb.txtg");
        int hdr = BitConverter.ToUInt16(d, 0), depth = BitConverter.ToUInt16(d, 12), mips = d[14];
        int n = depth * mips, t2 = hdr + n * 4, pos = t2 + n * 8;
        for (int i = 0; i < n; i++) {
            int arr = BitConverter.ToUInt16(d, hdr + i * 4), mip = d[hdr + i * 4 + 2], size = BitConverter.ToInt32(d, t2 + i * 8);
            if (mip == mips - 1) {
                byte[] c = new byte[size]; Buffer.BlockCopy(d, pos, c, 0, size);
                byte[] raw = Zstd.Decompress(c);
                if (raw.Length >= 16 && raw[0] == 0xFC && raw[1] == 0xFD && arr < 256) pal[arr] = (raw[9] << 16) | (raw[11] << 8) | raw[13];
            }
            pos += size;
        }
    }
}
