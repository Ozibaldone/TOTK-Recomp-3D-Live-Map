// Textures du jeu (TexToGo/*.txtg) : couleur moyenne d'une texture, pour colorer les matériaux sans les textures elles-mêmes.
//   textures.exe stats                : formats rencontrés parmi les textures d'albédo (diagnostic)
//   textures.exe fmat <nom de modèle> : contenu brut des matériaux d'un fichier de modèle (diagnostic)
//   textures.exe moyenne <nom>        : couleur moyenne d'une texture
//
// Format .txtg : en-tête de 0x50 octets (« 6PK0 » en 4 ; largeur, hauteur, profondeur en 8, 0xA, 0xC ; nombre de mips en 0xE ;
// format en 0x3C), puis une entrée de 4 octets par surface (couche, mip), puis 8 octets par surface (taille compressée,
// drapeau), puis les surfaces, chacune compressée en zstd et rangée en « block linear » comme toutes les textures de la Switch.
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

public static class TexGo {
    // format -> 1 = BC1, 3 = BC3, 4 = ASTC 4x4, 8 = ASTC 8x8, 0 = pas une couleur lisible ici (BC4, BC5, BC7…)
    public static int Kind(int fmt) {
        switch (fmt >> 8) {
            // octet de poids fort : famille de compression (vérifié par la taille du mip 0 : 0,5 octet par pixel pour 2 et 3,
            // 1 pour 5). 6 = BC4 et 7 = BC5 n'ont pas de couleur ; la famille 1 (armures, glace : 65 textures) n'est pas lue.
            case 0x2: case 0x3: return 1;
            case 0x5: return 3;
            default: return 0;
        }
    }
    static readonly Dictionary<string, int> cache = new Dictionary<string, int>();
    public static Dictionary<int, int> Unread = new Dictionary<int, int>();      // formats non lus -> nombre de textures

    // Couleur moyenne (0xRRGGBB) de TexToGo/<name>.txtg, ou -1 si elle manque ou si son format n'est pas lu.
    // On décode le plus petit mip qui garde au moins 4 pixels de côté : le jeu l'a déjà calculé comme une moyenne.
    public static int Average(FileStream fs, string name) {
        int r;
        if (cache.TryGetValue(name, out r)) return r;
        r = -1;
        string path = "TexToGo/" + name + ".txtg";
        if (Rom.Index.ContainsKey(path)) {
            try { r = Read(Rom.Read(fs, path)); } catch (Exception e) { Console.Error.WriteLine(path + " : " + e.Message); }
        }
        cache[name] = r;
        return r;
    }

    public static int Read(byte[] d) {
        if (d.Length < 0x50 || d[4] != '6' || d[5] != 'P' || d[6] != 'K' || d[7] != '0') throw new Exception("pas un TXTG");
        int hdr = BitConverter.ToUInt16(d, 0), w = BitConverter.ToUInt16(d, 8), h = BitConverter.ToUInt16(d, 0xA), depth = BitConverter.ToUInt16(d, 0xC), mips = d[0xE];
        int fmt = BitConverter.ToUInt16(d, 0x3C), kind = Kind(fmt);
        if (kind == 0) { int c; Unread.TryGetValue(fmt, out c); Unread[fmt] = c + 1; return -1; }
        int n = mips * Math.Max(1, depth), want = 0;
        for (int m = 0; m < mips; m++) if (Math.Max(w >> m, h >> m) >= 4) want = m;
        int pos = hdr + n * 12;
        for (int s = 0; s < n; s++) {
            int layer = BitConverter.ToUInt16(d, hdr + s * 4), mip = d[hdr + s * 4 + 2], size = BitConverter.ToInt32(d, hdr + n * 4 + s * 8);
            if (layer == 0 && mip == want) {
                byte[] z = new byte[size]; Buffer.BlockCopy(d, pos, z, 0, size);
                return Mean(Zstd.Decompress(z), Math.Max(1, w >> mip), Math.Max(1, h >> mip), kind);
            }
            pos += size;
        }
        return -1;
    }

    // Pixels RGBA du plus petit mip d'au moins « side » pixels de côté (le mip 0 à défaut) ; null si la texture manque ou
    // si son format n'est pas lu. Chaque mip est rangé à part, avec la hauteur de bloc qui va à sa taille.
    // Bloc alpha de BC3, ou BC4 : deux valeurs extrêmes et 16 indices de 3 bits.
    static void Alpha8(byte[] lin, int a, int[] v, out ulong bits) {
        v[0] = lin[a]; v[1] = lin[a + 1];
        if (v[0] > v[1]) for (int k = 2; k < 8; k++) v[k] = ((8 - k) * v[0] + (k - 1) * v[1]) / 7;
        else { for (int k = 2; k < 6; k++) v[k] = ((6 - k) * v[0] + (k - 1) * v[1]) / 5; v[6] = 0; v[7] = 255; }
        bits = 0; for (int k = 0; k < 6; k++) bits |= (ulong)lin[a + 2 + k] << (8 * k);
    }
    // Masque à un canal (BC4, famille 6 : les « _Msk » qui découpent les feuillages dont la couleur est en BC1) ; null sinon.
    public static byte[] Mask(FileStream fs, string name, int side, out int ow, out int oh) {
        ow = oh = 0;
        string path = "TexToGo/" + name + ".txtg";
        if (!Rom.Index.ContainsKey(path)) return null;
        byte[] d = Rom.Read(fs, path);
        if (d.Length < 0x50 || d[4] != '6' || d[5] != 'P' || d[6] != 'K' || d[7] != '0') return null;
        int hdr = BitConverter.ToUInt16(d, 0), w = BitConverter.ToUInt16(d, 8), h = BitConverter.ToUInt16(d, 0xA), depth = BitConverter.ToUInt16(d, 0xC), mips = d[0xE];
        if ((BitConverter.ToUInt16(d, 0x3C) >> 8) != 6) return null;
        int n = mips * Math.Max(1, depth), want = 0;
        for (int m = 0; m < mips; m++) if (Math.Min(w >> m, h >> m) >= side) want = m;
        int pos = hdr + n * 12; int[] v = new int[8];
        for (int s = 0; s < n; s++) {
            int layer = BitConverter.ToUInt16(d, hdr + s * 4), mip = d[hdr + s * 4 + 2], size = BitConverter.ToInt32(d, hdr + n * 4 + s * 8);
            if (layer == 0 && mip == want) {
                byte[] z = new byte[size]; Buffer.BlockCopy(d, pos, z, 0, size);
                byte[] raw = Zstd.Decompress(z);
                int mw = Math.Max(1, w >> mip), mh = Math.Max(1, h >> mip), wb = (mw + 3) / 4, hb = (mh + 3) / 4, bhl = 0;
                while ((8 << bhl) < hb && bhl < 4) bhl++;
                byte[] lin = SwitchTex.Deswizzle(raw, 0, wb, hb, 8, bhl);
                byte[] o = new byte[mw * mh];
                for (int by = 0; by < hb; by++) for (int bx = 0; bx < wb; bx++) {
                    ulong bits; Alpha8(lin, (by * wb + bx) * 8, v, out bits);
                    for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) { int qx = bx * 4 + x, qy = by * 4 + y; if (qx < mw && qy < mh) o[qy * mw + qx] = (byte)v[(int)(bits >> (3 * (y * 4 + x))) & 7]; }
                }
                ow = mw; oh = mh; return o;
            }
            pos += size;
        }
        return null;
    }
    // alpha : lire aussi la transparence (feuillages) : le canal alpha des textures BC3 et, pour une couleur en BC1 sans
    // trou, le masque « _Msk » du même nom. Sans cela l'alpha reste à 255, comme pour les constructions, où ce canal sert
    // souvent à autre chose qu'à la découpe.
    public static byte[] Pixels(FileStream fs, string name, int side, out int ow, out int oh, bool alpha = false) {
        ow = oh = 0;
        string path = "TexToGo/" + name + ".txtg";
        if (!Rom.Index.ContainsKey(path)) return null;
        byte[] d = Rom.Read(fs, path);
        if (d.Length < 0x50 || d[4] != '6' || d[5] != 'P' || d[6] != 'K' || d[7] != '0') return null;
        int hdr = BitConverter.ToUInt16(d, 0), w = BitConverter.ToUInt16(d, 8), h = BitConverter.ToUInt16(d, 0xA), depth = BitConverter.ToUInt16(d, 0xC), mips = d[0xE];
        int kind = Kind(BitConverter.ToUInt16(d, 0x3C));
        if (kind != 1 && kind != 3) return null;
        int n = mips * Math.Max(1, depth), want = 0;
        for (int m = 0; m < mips; m++) if (Math.Min(w >> m, h >> m) >= side) want = m;
        int pos = hdr + n * 12;
        for (int s = 0; s < n; s++) {
            int layer = BitConverter.ToUInt16(d, hdr + s * 4), mip = d[hdr + s * 4 + 2], size = BitConverter.ToInt32(d, hdr + n * 4 + s * 8);
            if (layer == 0 && mip == want) {
                byte[] z = new byte[size]; Buffer.BlockCopy(d, pos, z, 0, size);
                byte[] raw = Zstd.Decompress(z);
                int mw = Math.Max(1, w >> mip), mh = Math.Max(1, h >> mip), wb = (mw + 3) / 4, hb = (mh + 3) / 4, bpp = kind == 1 ? 8 : 16, bhl = 0;
                while ((8 << bhl) < hb && bhl < 4) bhl++;
                byte[] lin = SwitchTex.Deswizzle(raw, 0, wb, hb, bpp, bhl);
                byte[] px = new byte[mw * mh * 4]; for (int i = 3; i < px.Length; i += 4) px[i] = 255;
                SwitchTex.Bc1(lin, kind == 3 ? 8 : 0, bpp, wb, hb, px, mw, mh, kind == 3);
                if (alpha && kind == 1 && name.EndsWith("_Alb")) {
                    bool any = false; for (int i = 3; i < px.Length && !any; i += 4) any = px[i] < 128;
                    int kw = 0, kh = 0; byte[] msk = any ? null : Mask(fs, name.Substring(0, name.Length - 3) + "Msk", side, out kw, out kh);
                    if (msk != null) for (int y = 0; y < mh; y++) for (int x = 0; x < mw; x++) px[(y * mw + x) * 4 + 3] = msk[Math.Min(kh - 1, y * kh / mh) * kw + Math.Min(kw - 1, x * kw / mw)];
                }
                if (alpha && kind == 3) {
                    int[] v = new int[8];
                    for (int by = 0; by < hb; by++) for (int bx = 0; bx < wb; bx++) {
                        int a = (by * wb + bx) * 16; ulong bits; Alpha8(lin, a, v, out bits);
                        for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) {
                            int qx = bx * 4 + x, qy = by * 4 + y; if (qx >= mw || qy >= mh) continue;
                            px[(qy * mw + qx) * 4 + 3] = (byte)v[(int)(bits >> (3 * (y * 4 + x))) & 7];
                        }
                    }
                }
                ow = mw; oh = mh; return px;
            }
            pos += size;
        }
        return null;
    }

    // Une couche d'une texture en tableau ASTC 8×8, au plus petit mip d'au moins « side » pixels ; RGBA
    public static byte[] Layer(byte[] d, int layer, int side, out int ow, out int oh) {
        ow = oh = 0;
        int hdr = BitConverter.ToUInt16(d, 0), w = BitConverter.ToUInt16(d, 8), h = BitConverter.ToUInt16(d, 0xA), depth = BitConverter.ToUInt16(d, 0xC), mips = d[0xE];
        int n = mips * Math.Max(1, depth), want = 0;
        for (int m = 0; m < mips; m++) if (Math.Min(w >> m, h >> m) >= side) want = m;
        int pos = hdr + n * 12;
        for (int s = 0; s < n; s++) {
            int l = BitConverter.ToUInt16(d, hdr + s * 4), mip = d[hdr + s * 4 + 2], size = BitConverter.ToInt32(d, hdr + n * 4 + s * 8);
            if (l == layer && mip == want) {
                byte[] z = new byte[size]; Buffer.BlockCopy(d, pos, z, 0, size);
                byte[] raw = Zstd.Decompress(z);
                int mw = Math.Max(1, w >> mip), mh = Math.Max(1, h >> mip), wb = (mw + 7) / 8, hb = (mh + 7) / 8, bhl = 0;
                while ((8 << bhl) < hb && bhl < 4) bhl++;
                ow = mw; oh = mh;
                return Astc.Decode(SwitchTex.Deswizzle(raw, 0, wb, hb, 16, bhl), 0, mw, mh, 8, 8);
            }
            pos += size;
        }
        return null;
    }
    public static void SavePng(string path, int w, int h, byte[] rgba) {
        using (System.Drawing.Bitmap bm = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
            System.Drawing.Imaging.BitmapData bd = bm.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            byte[] row = new byte[w * 4];
            for (int y = 0; y < h; y++) {
                for (int x = 0; x < w; x++) { int i = (y * w + x) * 4; row[x * 4] = rgba[i + 2]; row[x * 4 + 1] = rgba[i + 1]; row[x * 4 + 2] = rgba[i]; row[x * 4 + 3] = 255; }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), w * 4);
            }
            bm.UnlockBits(bd);
            bm.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static int Mean(byte[] raw, int w, int h, int kind) {
        int bw = kind == 8 ? 8 : 4, wb = (w + bw - 1) / bw, hb = (h + bw - 1) / bw, bpp = kind == 1 ? 8 : 16;
        byte[] lin = SwitchTex.Deswizzle(raw, 0, wb, hb, bpp, 0);
        byte[] px;
        if (kind == 1 || kind == 3) {
            px = new byte[w * h * 4]; for (int i = 3; i < px.Length; i += 4) px[i] = 255;
            SwitchTex.Bc1(lin, kind == 3 ? 8 : 0, bpp, wb, hb, px, w, h, kind == 3);
        } else px = Astc.Decode(lin, 0, w, h, bw, bw);
        // moyenne pondérée par l'alpha (feuillages, grilles : les pixels vides ne comptent pas)
        double r = 0, g = 0, b = 0, a = 0;
        for (int i = 0; i + 3 < px.Length; i += 4) { double k = px[i + 3] / 255.0 + 0.001; r += px[i] * k; g += px[i + 1] * k; b += px[i + 2] * k; a += k; }
        if (a <= 0) return -1;
        return ((int)Math.Round(r / a) << 16) | ((int)Math.Round(g / a) << 8) | (int)Math.Round(b / a);
    }
}

public static class Textures {
    public static int Main(string[] a) {
        Zstd.Init(); Rom.LoadIndex();
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            if (a.Length > 0 && a[0] == "stats") {
                Dictionary<string, int> n = new Dictionary<string, int>(); Dictionary<string, string> ex = new Dictionary<string, string>();
                int seen = 0;
                foreach (KeyValuePair<string, Entry> kv in Rom.Index) {
                    if (!kv.Key.StartsWith("TexToGo/") || !kv.Key.EndsWith("_Alb.txtg")) continue;
                    byte[] hd = new byte[0x200]; fs.Position = kv.Value.Offset; fs.Read(hd, 0, Math.Min(hd.Length, kv.Value.Size));
                    int w = BitConverter.ToUInt16(hd, 8), h = BitConverter.ToUInt16(hd, 0xA), depth = BitConverter.ToUInt16(hd, 0xC), mips = hd[0xE], fmt = BitConverter.ToUInt16(hd, 0x3C);
                    string key = fmt.ToString("X3") + (depth > 1 ? " couches" : "");
                    if (seen++ % 40 == 0) {      // un échantillon : octets par pixel du mip 0, pour vérifier la table des formats
                        byte[] d = Rom.Read(fs, kv.Key); int hdr = BitConverter.ToUInt16(d, 0), cnt = mips * Math.Max(1, depth), size = BitConverter.ToInt32(d, hdr + cnt * 4);
                        byte[] z = new byte[size]; Buffer.BlockCopy(d, hdr + cnt * 12, z, 0, size);
                        try { key += " " + ((double)Zstd.Decompress(z).Length / (w * h)).ToString("F2") + " o/px"; } catch (Exception e) { key += " (" + e.Message + ")"; }
                    }
                    int c; n.TryGetValue(key, out c); n[key] = c + 1; if (!ex.ContainsKey(key)) ex[key] = kv.Key + " " + w + "x" + h + " mips " + mips;
                }
                List<string> ks = new List<string>(n.Keys); ks.Sort();
                foreach (string k in ks) Console.WriteLine(k + " : " + n[k] + "   " + ex[k]);
                return 0;
            }
            // Matériaux du sol (TexToGo/MaterialAlb.txtg, 121 couches en ASTC 8×8) :
            //   materiaux <png> [côté=64]            toutes les couches côte à côte (11 par ligne, la couche 0 en haut à gauche)
            //   materiau <couche> <png> [côté=512]   une couche
            if (a.Length > 1 && a[0] == "sol") {      // toutes les couches de MaterialAlb, en RVB brut, à la suite : le sol texturé de la version HD
                byte[] d = Rom.Read(fs, "TexToGo/MaterialAlb.txtg");
                int depth = BitConverter.ToUInt16(d, 0xC), side = a.Length > 2 ? int.Parse(a[2]) : 512;
                using (FileStream o = new FileStream(a[1], FileMode.Create)) {
                    byte[] rgb = new byte[side * side * 3];
                    for (int l = 0; l < depth; l++) {
                        int w, h; byte[] px = TexGo.Layer(d, l, side, out w, out h);
                        if (px == null || w != side || h != side) { Console.WriteLine("couche " + l + " illisible ou de taille " + w + " x " + h); return 1; }
                        for (int i = 0; i < side * side; i++) { rgb[i * 3] = px[i * 4]; rgb[i * 3 + 1] = px[i * 4 + 1]; rgb[i * 3 + 2] = px[i * 4 + 2]; }
                        o.Write(rgb, 0, rgb.Length);
                    }
                }
                Console.WriteLine(depth + " couches de " + side + " x " + side + " -> " + a[1]);
                return 0;
            }
            if (a.Length > 1 && (a[0] == "materiaux" || a[0] == "materiau")) {
                byte[] d = Rom.Read(fs, "TexToGo/MaterialAlb.txtg");
                int depth = BitConverter.ToUInt16(d, 0xC);
                if (a[0] == "materiau") {
                    int w, h; byte[] px = TexGo.Layer(d, int.Parse(a[1]), a.Length > 3 ? int.Parse(a[3]) : 512, out w, out h);
                    if (px == null) { Console.WriteLine("couche illisible"); return 1; }
                    TexGo.SavePng(a[2], w, h, px);
                    double r = 0, g = 0, b = 0; for (int i = 0; i < px.Length; i += 4) { r += px[i]; g += px[i + 1]; b += px[i + 2]; }
                    int np = px.Length / 4;
                    Console.WriteLine("couche " + a[1] + " : " + w + " x " + h + ", moyenne " + (int)(r / np) + " " + (int)(g / np) + " " + (int)(b / np));
                    return 0;
                }
                int side = a.Length > 2 ? int.Parse(a[2]) : 64, cols = 11, rows = (depth + cols - 1) / cols;
                byte[] sheet = new byte[cols * side * rows * side * 4];
                for (int l = 0; l < depth; l++) {
                    int w, h; byte[] px = TexGo.Layer(d, l, side, out w, out h); if (px == null) continue;
                    for (int y = 0; y < side; y++) for (int x = 0; x < side; x++)
                        Buffer.BlockCopy(px, (Math.Min(h - 1, y * h / side) * w + Math.Min(w - 1, x * w / side)) * 4, sheet, (((l / cols) * side + y) * cols * side + (l % cols) * side + x) * 4, 4);
                }
                TexGo.SavePng(a[1], cols * side, rows * side, sheet);
                Console.WriteLine(depth + " couches, " + cols + " par ligne");
                return 0;
            }
            if (a.Length > 1 && a[0] == "moyenne") {
                int c = TexGo.Average(fs, a[1]);
                Console.WriteLine(a[1] + " : " + (c < 0 ? "illisible" : c.ToString("X6")));
                return 0;
            }
            if (a.Length > 1 && a[0] == "info") {      // format, taille et part de pixels transparents des textures dont le nom contient le texte
                foreach (KeyValuePair<string, Entry> kv in Rom.Index) {
                    if (!kv.Key.StartsWith("TexToGo/") || !kv.Key.Contains(a[1])) continue;
                    byte[] d = Rom.Read(fs, kv.Key);
                    int w = BitConverter.ToUInt16(d, 8), h = BitConverter.ToUInt16(d, 0xA), depth = BitConverter.ToUInt16(d, 0xC), mips = d[0xE], fmt = BitConverter.ToUInt16(d, 0x3C);
                    string nm = kv.Key.Substring(8, kv.Key.Length - 8 - 5); int pw, ph; string al = "";
                    byte[] px = null; try { px = TexGo.Pixels(fs, nm, 64, out pw, out ph, true); } catch (Exception e) { al = e.Message; }
                    if (px != null) { int tr = 0, mid = 0; for (int i = 3; i < px.Length; i += 4) { if (px[i] < 128) tr++; if (px[i] > 16 && px[i] < 240) mid++; } al = "vide " + (100 * tr / (px.Length / 4)) + " %, alpha intermédiaire " + (100 * mid / (px.Length / 4)) + " %"; }
                    Console.WriteLine(nm + " : format " + fmt.ToString("X3") + ", " + w + "x" + h + ", couches " + depth + ", mips " + mips + ", canaux " + BitConverter.ToString(d, 0x30, 16) + " ; " + al);
                }
                return 0;
            }
            if (a.Length > 1 && a[0] == "fmat") {
                foreach (KeyValuePair<string, Entry> kv in Rom.Index) {
                    if (!kv.Key.StartsWith("Model/") || !kv.Key.Contains(a[1]) || !kv.Key.EndsWith(".bfres.mc")) continue;
                    int io, vo, isz, vsz;
                    byte[] d = McFile.DecompressMC(Rom.Read(fs, kv.Key), out io, out vo, out isz, out vsz);
                    Console.WriteLine(kv.Key + "  (" + d.Length + " octets)");
                    int arr = BitConverter.ToInt32(d, 0x28), count = BitConverter.ToUInt16(d, 0xDC);
                    for (int m = 0; m < count; m++) {
                        int o = arr + m * 0x88, mArr = BitConverter.ToInt32(d, o + 0x38), nM = BitConverter.ToUInt16(d, o + 0x6C);
                        for (int k = 0; k < nM; k++) {
                            int q0 = mArr + k * 0xB0, nt = d[q0 + 0xA3], ns = d[q0 + 0xA2], ta = BitConverter.ToInt32(d, q0 + 0x20), sd = BitConverter.ToInt32(d, q0 + 0x38);
                            StringBuilder sb = new StringBuilder(" " + Str(d, BitConverter.ToInt32(d, q0 + 8)) + " : ");
                            for (int t = 0; t < nt; t++) sb.Append(Str(d, BitConverter.ToInt32(d, ta + t * 8))).Append(t + 1 < nt ? ", " : "");
                            sb.Append("   | echantillonneurs (" + ns + ") :");
                            if (sd > 0) { int dc = BitConverter.ToInt32(d, sd + 4); for (int t = 1; t <= dc && t < 20; t++) sb.Append(" " + Str(d, BitConverter.ToInt32(d, sd + 8 + t * 16 + 8))); }
                            Console.WriteLine(sb.ToString());
                        }
                        for (int k = 0; k < Math.Min(nM, 0); k++) {
                            int q = mArr + k * 0xB0;
                            Console.WriteLine(" materiau " + k + " en " + q.ToString("X") + " : " + Str(d, BitConverter.ToInt32(d, q + 8)));
                            for (int f = 0; f < 0xB0; f += 8) {
                                long v = BitConverter.ToInt64(d, q + f);
                                string note = "";
                                if (v > 0x40 && v < d.Length - 16) {
                                    note = "  -> texte « " + Printable(Str(d, (int)v)) + " »";
                                    long p0 = BitConverter.ToInt64(d, (int)v);
                                    if (p0 > 0x40 && p0 < d.Length - 16) { note += "  -> [0] « " + Printable(Str(d, (int)p0)) + " »"; long p1 = BitConverter.ToInt64(d, (int)v + 8); if (p1 > 0x40 && p1 < d.Length - 16) note += " [1] « " + Printable(Str(d, (int)p1)) + " »"; }
                                }
                                Console.WriteLine("   +" + f.ToString("X2") + " " + v.ToString("X16") + note);
                            }
                        }
                    }
                    break;
                }
                return 0;
            }
        }
        Console.WriteLine("usage : textures.exe stats | fmat <modele> | moyenne <texture> | info <texte du nom> | materiaux <png> [cote] | materiau <couche> <png> [cote]");
        return 1;
    }
    static string Str(byte[] d, int o) { if (o <= 0 || o + 2 > d.Length) return ""; int n = BitConverter.ToUInt16(d, o); if (n > 200 || o + 2 + n > d.Length) return ""; return Encoding.UTF8.GetString(d, o + 2, n); }
    static string Printable(string s) { foreach (char c in s) if (c < 32 || c > 126) return ""; return s; }
}
