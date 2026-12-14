// Exporte la carte 2D du jeu pour le viewer web (JPEG, via System.Drawing livre avec Windows).
//   images.exe icones <dossier>               : les icones de la carte du jeu, recomposees en PNG (+ icones.json)
//   images.exe donneurs <dossier>             : seulement les icones des donneurs de quetes (quest, quest-now, quest-done)
//   images.exe carte <G|S|U> <dossier>        : la carte 2D du jeu (G = Surface, S = ciel, U = Profondeurs),
//                                               redecoupee sur le quadtree du relief : <dossier>/L/x_z.jpg, 375 x 375
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public static class Images {
    static ImageCodecInfo jpegCodec;

    // rgb : 3 octets par pixel, ligne par ligne
    static void SaveJpeg(string path, int w, int h, byte[] rgb, long quality) {
        if (jpegCodec == null) foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders()) if (c.FormatID == ImageFormat.Jpeg.Guid) jpegCodec = c;
        using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb)) {
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            byte[] row = new byte[bd.Stride];
            for (int y = 0; y < h; y++) {
                for (int x = 0; x < w; x++) { int s = (y * w + x) * 3; row[x * 3] = rgb[s + 2]; row[x * 3 + 1] = rgb[s + 1]; row[x * 3 + 2] = rgb[s]; }
                Marshal.Copy(row, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), bd.Stride);
            }
            bmp.UnlockBits(bd);
            using (EncoderParameters ep = new EncoderParameters(1)) {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                bmp.Save(path, jpegCodec, ep);
            }
        }
    }

    // ───────── carte 2D ─────────
    // UI/Map/MainField/<G|S|U>_<col>-<ligne>_<niveau>_<drapeaux>[_A|_B].bntx.zs : 12 x 10 tuiles de 1000 m,
    // 3000 x 3000 px au niveau 00 (ASTC 12x12). Un drapeau par region de tour : T = region revelee.
    const int TS = 375;          // taille d'une tuile exportee ; 375 px pour 125 m au niveau 7 = resolution d'origine
    const int MAXL = 7;

    static string Variant(string prefix) {
        string best = null; int bestParts = 0;
        if (Rom.Index.ContainsKey(prefix + ".bntx.zs")) return prefix + ".bntx.zs";      // Profondeurs : pas de variante par region
        foreach (string p in Rom.Index.Keys) if (p.StartsWith(prefix + "_")) {
            string s = p.Substring(prefix.Length + 1); s = s.Substring(0, s.IndexOf('.'));
            if (s.Split('_')[0].Replace("T", "") != "") continue;        // toutes les regions revelees
            // variante A avant B ; quand une tuile a deux lettres (T_A_A…), la version à une seule lettre est un fond uni : on prend la plus longue
            int parts = s.Split('_').Length;
            if (best == null || parts > bestParts || (parts == bestParts && string.CompareOrdinal(p, best) < 0)) { best = p; bestParts = parts; }
        }
        return best;
    }

    // moyenne par carres de f x f pixels d'une zone de src (RGBA ou RGB), vers une tuile TS x TS en RGB
    static byte[] Box(byte[] src, int sw, int ch, int x0, int y0, int f) {
        byte[] o = new byte[TS * TS * 3];
        for (int y = 0; y < TS; y++) for (int x = 0; x < TS; x++) for (int c = 0; c < 3; c++) {
            int sum = 0;
            for (int j = 0; j < f; j++) { int row = ((y0 + y * f + j) * sw + x0 + x * f) * ch + c; for (int i = 0; i < f; i++) sum += src[row + i * ch]; }
            o[(y * TS + x) * 3 + c] = (byte)((sum + f * f / 2) / (f * f));
        }
        return o;
    }

    static int Carte(string layer, string outDir) {
        for (int l = 0; l <= MAXL; l++) Directory.CreateDirectory(Path.Combine(outDir, l.ToString()));
        List<int[]> cells = new List<int[]>();
        for (int cy = 0; cy < 10; cy++) for (int cx = 0; cx < 12; cx++) cells.Add(new[] { cx, cy });
        // mosaique de toute la carte a 375 px par km (niveau 4), pour fabriquer les niveaux 3 a 0
        int MW = 12 * TS, MH = 10 * TS;
        byte[] mosaic = new byte[MW * MH * 3];
        int written = 0, missing = 0; DateTime t0 = DateTime.Now;
        Parallel.ForEach(cells, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(8, Environment.ProcessorCount - 1)) },
            () => Rom.Open(),
            (cell, state, fs) => {
                int cx = cell[0], cy = cell[1];
                string p = Variant(string.Format("UI/Map/MainField/{0}_{1:00}-{2:00}_00", layer, cx, cy));
                if (p == null) { System.Threading.Interlocked.Increment(ref missing); return fs; }
                Tex t = SwitchTex.Bntx(Zstd.Decompress(Rom.Read(fs, p)));
                if (t.W != 3000 || t.H != 3000) throw new Exception(p + " : taille inattendue " + t.W + " x " + t.H);
                // la tuile source couvre exactement une tuile de niveau 4 du relief : colonne cx + 2, ligne cy + 3
                for (int l = MAXL; l >= 4; l--) {
                    int k = 1 << (l - 4), f = 8 / k;
                    for (int j = 0; j < k; j++) for (int i = 0; i < k; i++) {
                        byte[] o = Box(t.Rgba, 3000, 4, i * TS * f, j * TS * f, f);
                        SaveJpeg(Path.Combine(outDir, l.ToString(), ((cx + 2) * k + i) + "_" + ((cy + 3) * k + j) + ".jpg"), TS, TS, o, 86);
                        System.Threading.Interlocked.Increment(ref written);
                        if (l == 4) for (int y = 0; y < TS; y++) Buffer.BlockCopy(o, y * TS * 3, mosaic, ((cy * TS + y) * MW + cx * TS) * 3, TS * 3);
                    }
                }
                return fs;
            },
            fs => fs.Dispose());
        // niveaux 3 a 0 : la carte (12 x 10 km) est centree dans le monde du relief (16 x 16 km)
        byte[] fill = { mosaic[0], mosaic[1], mosaic[2] };
        for (int l = 3; l >= 0; l--) {
            int f = 1 << (4 - l), span = TS * f;                 // pixels de mosaique couverts par une tuile
            for (int z = 0; z < (1 << l); z++) for (int x = 0; x < (1 << l); x++) {
                int mx0 = x * span - 2 * TS, my0 = z * span - 3 * TS;   // origine de la tuile dans la mosaique
                if (mx0 >= MW || my0 >= MH || mx0 + span <= 0 || my0 + span <= 0) continue;
                byte[] o = new byte[TS * TS * 3];
                for (int y = 0; y < TS; y++) for (int xx = 0; xx < TS; xx++) {
                    int r = 0, g = 0, b = 0;
                    for (int j = 0; j < f; j++) for (int i = 0; i < f; i++) {
                        int sx = mx0 + xx * f + i, sy = my0 + y * f + j;
                        if (sx < 0 || sy < 0 || sx >= MW || sy >= MH) { r += fill[0]; g += fill[1]; b += fill[2]; }
                        else { int s = (sy * MW + sx) * 3; r += mosaic[s]; g += mosaic[s + 1]; b += mosaic[s + 2]; }
                    }
                    int oo = (y * TS + xx) * 3, n = f * f;
                    o[oo] = (byte)(r / n); o[oo + 1] = (byte)(g / n); o[oo + 2] = (byte)(b / n);
                }
                SaveJpeg(Path.Combine(outDir, l.ToString(), x + "_" + z + ".jpg"), TS, TS, o, 86);
                written++;
            }
        }
        File.WriteAllText(Path.Combine(outDir, "carte.json"), "{\"tileSize\":" + TS + ",\"maxLevel\":" + MAXL + ",\"x0\":-6000,\"z0\":-5000,\"x1\":6000,\"z1\":5000}");
        Console.WriteLine("termine : " + written + " tuiles, " + missing + " tuiles source absentes, " + Astc.Errors + " blocs illisibles, " + (DateTime.Now - t0).TotalSeconds.ToString("F0") + " s");
        return 0;
    }

    // ───────── icônes de la carte ─────────
    // Les icônes du jeu sont des masques (BC4) ou des dessins noir et blanc (ASTC) rangés dans
    // UI/LayoutArchive/Common...blarc.zs (timg/__Combined.bntx) ; les mises en page blyt/PaMapIcon*.bflyt et leurs
    // animations donnent l'empilement, les tailles et les couleurs (couleur = mix(noir, blanc, texture), en linéaire).
    // Chaque icône est recomposée ici dans son état « tout découvert », sans les halos animés.
    class Layer {
        public string Tex; public float Size; public int Alpha; public int[] Black, White;
        public Layer(string tex, float size, int alpha, int[] black, int[] white) { Tex = tex; Size = size; Alpha = alpha; Black = black; White = white; }
    }

    static void SavePng(string path, int w, int h, byte[] rgba) {
        using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            byte[] row = new byte[bd.Stride];
            for (int y = 0; y < h; y++) {
                for (int x = 0; x < w; x++) { int s = (y * w + x) * 4; row[x * 4] = rgba[s + 2]; row[x * 4 + 1] = rgba[s + 1]; row[x * 4 + 2] = rgba[s]; row[x * 4 + 3] = rgba[s + 3]; }
                Marshal.Copy(row, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), bd.Stride);
            }
            bmp.UnlockBits(bd);
            bmp.Save(path, ImageFormat.Png);
        }
    }

    static double ToLin(double v) { return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
    static double ToSrgb(double v) { return v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055; }

    static int Icones(string outDir) {
        Directory.CreateDirectory(outDir);
        byte[] bn;
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            string arc = null;
            foreach (string p in Rom.Index.Keys) if (p.StartsWith("UI/LayoutArchive/Common.Product.")) arc = p;
            bn = Sarc.Files(Zstd.Decompress(Rom.Read(fs, arc)))["timg/__Combined.bntx"];
        }
        Dictionary<string, long> names = SwitchTex.BntxNames(bn);
        int[] K = { 0, 0, 0 }, W = { 255, 255, 255 }, BLUE = { 0, 150, 255 }, TEAR = { 255, 252, 198 };
        int[] GOLD0 = { 111, 66, 16 }, GOLD1 = { 150, 120, 40 }, STAMP0 = { 30, 20, 8 }, STAMP1 = { 90, 60, 10 };
        // nom -> échelle d'affichage dans le jeu (icône non sélectionnée) puis couches, de l'arrière vers l'avant
        Dictionary<string, object[]> specs = new Dictionary<string, object[]>();
        specs["shrine"] = new object[] { 0.75f, new Layer("Nt_MapDungeonNew_02^w", 54 * 1.05f, 200, K, K), new Layer("MapIconDungeon_L_Frame^s", 54, 255, K, BLUE), new Layer("MapIconDungeon_L_Icon^s", 54, 255, K, BLUE) };
        specs["tower"] = new object[] { 0.75f, new Layer("MapIconTower_01^s", 84, 255, K, K), new Layer("MapIconTower_00^s", 84, 255, K, BLUE), new Layer("MapIconTower_02^s", 84, 255, K, BLUE) };
        specs["tear"] = new object[] { 0.5f, new Layer("MapIconDragonTearsSh_00^s", 80 * 1.05f, 200, K, K), new Layer("MapIconDragonTears_00^s", 80, 255, K, TEAR) };
        int[] ROOT = { 255, 205, 110 };
        specs["root"] = new object[] { 0.75f, new Layer("MapIconArrivalPoint_L_FrameIcon^s", 54 * 1.08f, 200, K, K), new Layer("MapIconArrivalPoint_L_FrameIcon^s", 54, 255, K, ROOT) };      // racine de lumière (Profondeurs)
        string[][] build = { new[] { "village", "MapIconBuildingVillage" }, new[] { "stable", "MapIconBuildingStableInn" }, new[] { "shop-armor", "MapIconShopArmor" }, new[] { "shop-dye", "MapIconShopDyeing" },
            new[] { "shop-general", "MapIconShopGeneral" }, new[] { "shop-inn", "MapIconShopInn" }, new[] { "shop-jewelry", "MapIconShopJewelery" } };
        foreach (string[] b in build)
            specs[b[0]] = new object[] { 1f, new Layer("MapIconImportantShopSh_58x58^s", b[0].StartsWith("shop") ? 58 * 0.8f : 58, b[0].StartsWith("shop") ? 100 : 150, K, K), new Layer(b[1] + "_58x58^w", 58 * 0.65f, 255, GOLD0, GOLD1) };
        string[][] caves = { new[] { "well", "S" }, new[] { "cave", "M" }, new[] { "chasm", "L" } };
        foreach (string[] c in caves) specs[c[0]] = new object[] { 1f, new Layer("MapIconCave" + c[1] + "_72x72^w", 38, 255, STAMP0, STAMP1) };
        string[][] temples = { new[] { "wind", "Rito" }, new[] { "fire", "Golon" }, new[] { "water", "Zola" }, new[] { "thunder", "Geldo" }, new[] { "spirit", "Laumi" } };
        foreach (string[] t in temples) {
            string n = "MapIconDungeonLarge_L_" + t[1];
            specs["temple-" + t[0]] = new object[] { 0.9f, new Layer(n + "Sh^s", 90, 200, K, K), new Layer(n + "_f^s", 90, 255, K, BLUE), new Layer(n + "Icon^s", 90, 200, K, W) };
        }
        specs["castle"] = new object[] { 0.9f, new Layer("MapIconDungeonLargeCastle_B^s", 90, 200, K, K), new Layer("MapIconDungeonLargeCastle^s", 90, 255, K, BLUE), new Layer("MapIconDungeonLargeCastle^s", 90, 150, K, W) };

        // générateur d'artéfacts, golem raffineur, générateur de cellules
        int[] PALE = { 232, 255, 236 };
        specs["gacha"] = new object[] { 0.72f, new Layer("MapIconRecycleBoxSh_00^s", 58, 255, K, K), new Layer("MapIconRecycleBox_00^w", 58, 255, K, PALE) };      // 0.72 : de la taille d'un sanctuaire sur la carte
        specs["smelt"] = new object[] { 1f, new Layer("MapIconImportantShopSh_58x58^s", 58, 150, K, K), new Layer("MapIconShopGeneral_58x58^w", 58 * 0.65f, 255, GOLD0, GOLD1) };      // le pot des boutiques, sur le grand fond doré
        specs["battery"] = new object[] { 1f, new Layer("MapIconImportantShopSh_58x58^s", 58, 150, K, K), new Layer("MapIconImportantShopEnergy_58x58^w", 58 * 0.65f, 255, GOLD0, GOLD1) };
        int[] LEAF0 = { 46, 58, 14 }, LEAF1 = { 238, 232, 140 };
        specs["korok"] = new object[] { 0.6f, new Layer("MapIconKorok^w", 40, 255, LEAF0, LEAF1) };
        // tampons et balises que le joueur pose sur la carte du jeu (ordre des valeurs de MapData.IconData.StampData.Type et MapPinData.Type)
        int[] CREAM = { 250, 240, 205 };
        string[] stamps = { "Weapon", "Cuisine", "Human", "Square", "Heart", "Star", "TreasureBox", "Skull", "Leaf", "Ore" };
        for (int si = 0; si < stamps.Length; si++) specs["stamp-" + (si + 1)] = new object[] { 1f, new Layer("MapIcon" + stamps[si] + "_72x72^w", 38, 255, STAMP0, CREAM) };
        int[][] pinCol = { new[] { 232, 62, 52 }, new[] { 58, 118, 238 }, new[] { 244, 204, 48 }, new[] { 70, 196, 92 }, new[] { 168, 92, 226 }, new[] { 92, 206, 244 } };
        for (int pi = 0; pi < 6; pi++) specs["pin-" + (pi + 1)] = new object[] { 1f, new Layer("MapPinIconSmall" + pi + "Sh_00^s", 44, 255, K, K), new Layer("MapPinIconSmall" + pi + "Sh_00^s", 44, 255, K, K), new Layer("MapPinIconSmall" + pi + "_00^s", 44, 255, pinCol[pi], pinCol[pi]),
            new Layer("MapPinIconSmall" + pi + "_00^s", 44, 255, pinCol[pi], pinCol[pi]), new Layer("MapPinIconSmall" + pi + "_00^s", 44, 255, pinCol[pi], pinCol[pi]) };      // le dessin est un masque à demi transparent : empilé pour être lisible sur la carte
        // donneurs de quête (repères) : l'icône des quêtes de la carte du jeu, rouge s'il y a une quête à proposer, dorée s'il n'y a que de l'en-cours
        // donneurs de quêtes : pas de texture du jeu, voir Donneurs() plus bas
        const int SS = 4, OUT = 96;      // suréchantillonnage (pixels par unité de mise en page), taille des PNG
        List<string> json = new List<string>();
        foreach (KeyValuePair<string, object[]> kv in specs) {
            float maxSize = 0;
            for (int i = 1; i < kv.Value.Length; i++) maxSize = Math.Max(maxSize, ((Layer)kv.Value[i]).Size);
            int n = (int)Math.Ceiling(maxSize) * SS;
            double[] acc = new double[n * n * 4];           // RGBA linéaire prémultiplié
            for (int li = 1; li < kv.Value.Length; li++) {
                Layer L = (Layer)kv.Value[li];
                if (!names.ContainsKey(L.Tex)) throw new Exception("texture absente : " + L.Tex);
                Tex t = SwitchTex.BntxAt(bn, names[L.Tex]);
                double[] src = new double[t.W * t.H * 4];
                for (int i = 0; i < t.W * t.H; i++) {
                    for (int c = 0; c < 3; c++) { double v = t.Rgba[i * 4 + c] / 255.0; src[i * 4 + c] = t.Srgb ? ToLin(v) : v; }
                    src[i * 4 + 3] = t.Rgba[i * 4 + 3] / 255.0;
                }
                double half = L.Size * SS / 2.0;
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) {
                    double u = (x + 0.5 - n / 2.0 + half) / (2 * half) * t.W - 0.5, v = (y + 0.5 - n / 2.0 + half) / (2 * half) * t.H - 0.5;
                    if (u < -1 || v < -1 || u > t.W || v > t.H) continue;
                    int x0 = (int)Math.Floor(u), y0 = (int)Math.Floor(v); double fx = u - x0, fy = v - y0;
                    double[] s = new double[4];
                    for (int j = 0; j < 2; j++) for (int i = 0; i < 2; i++) {
                        int px = x0 + i, py = y0 + j; if (px < 0 || py < 0 || px >= t.W || py >= t.H) continue;
                        double wgt = (i == 0 ? 1 - fx : fx) * (j == 0 ? 1 - fy : fy), a = src[(py * t.W + px) * 4 + 3];
                        for (int c = 0; c < 3; c++) s[c] += wgt * a * (L.Black[c] / 255.0 + (L.White[c] - L.Black[c]) / 255.0 * src[(py * t.W + px) * 4 + c]);
                        s[3] += wgt * a;
                    }
                    double k = L.Alpha / 255.0; int o = (y * n + x) * 4;
                    for (int c = 0; c < 4; c++) acc[o + c] = s[c] * k + acc[o + c] * (1 - s[3] * k);
                }
            }
            // recadrage carré autour du centre, puis réduction
            int ext = 1;
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (acc[(y * n + x) * 4 + 3] > 0.02) ext = Math.Max(ext, Math.Max(Math.Abs(2 * x + 1 - n), Math.Abs(2 * y + 1 - n)));
            double side = Math.Min(n, ext + 2 * SS);        // en pixels suréchantillonnés
            byte[] png = new byte[OUT * OUT * 4];
            for (int y = 0; y < OUT; y++) for (int x = 0; x < OUT; x++) {
                double ax0 = n / 2.0 - side / 2 + x * side / OUT, ay0 = n / 2.0 - side / 2 + y * side / OUT, st = side / OUT;
                double[] s = new double[4]; int cnt = 0;
                for (int j = 0; j < 4; j++) for (int i = 0; i < 4; i++) {
                    int px = (int)Math.Floor(ax0 + (i + 0.5) * st / 4), py = (int)Math.Floor(ay0 + (j + 0.5) * st / 4); cnt++;
                    if (px < 0 || py < 0 || px >= n || py >= n) continue;
                    for (int c = 0; c < 4; c++) s[c] += acc[(py * n + px) * 4 + c];
                }
                double al = s[3] / cnt; int o = (y * OUT + x) * 4;
                for (int c = 0; c < 3; c++) png[o + c] = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, ToSrgb(al > 1e-6 ? s[c] / cnt / al : 0))));
                png[o + 3] = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, al)));
            }
            SavePng(Path.Combine(outDir, kv.Key + ".png"), OUT, OUT, png);
            // taille à l'écran du jeu, en unités de mise en page (1 unité = 1 pixel en 1080p)
            json.Add("\"" + kv.Key + "\":" + (side / SS * (float)kv.Value[0]).ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
        }
        Donneurs(outDir, json);
        File.WriteAllText(Path.Combine(outDir, "icones.json"), "{" + string.Join(",", json.ToArray()) + "}");
        Console.WriteLine("termine : " + specs.Count + " icones");
        return 0;
    }

    // Repère « donneur de quêtes » (2026-12-08) : le point bleu des personnages (#6ab8ff, bord sombre) avec le rond rouge
    // « ! » en haut à gauche, comme quand les donneurs étaient des entités (suivi.js). quest = au moins une quête à
    // proposer (point bleu et « ! ») ; quest-now = quêtes en cours seulement (point bleu, fin anneau doré, pas de « ! ») ;
    // quest-done = toutes les quêtes faites (point bleu, fin anneau vert, pas de « ! »).
    // Mise en page pour un petit affichage (2026-12-08) : à 16 px, le point fait 5 px de rayon et le « ! » 3,7 px, comme la
    // pastille des entités de près ; reperes.js règle la taille à chaque image selon la distance (questSize).
    const float QUEST_UNITS = 30f;      // côté du PNG à l'écran du jeu, en unités de mise en page
    static void Donneurs(string outDir, List<string> json) {
        foreach (string id in new[] { "quest", "quest-now", "quest-done" }) {
            using (Bitmap bmp = new Bitmap(96, 96, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                float R = 30, cx = 50, cy = 52, q = 22, bx = cx - R * 0.75f, by = cy - R * 0.85f;
                Color dark = Color.FromArgb(230, 8, 14, 13);
                using (Pen edge = new Pen(dark, 6f)) {
                    if (id != "quest") using (Pen ring = new Pen(id == "quest-now" ? Color.FromArgb(255, 236, 200, 110) : Color.FromArgb(255, 60, 196, 126), 5f)) g.DrawEllipse(ring, cx - R - 6, cy - R - 6, 2 * R + 12, 2 * R + 12);
                    using (Brush blue = new SolidBrush(Color.FromArgb(255, 0x6a, 0xb8, 0xff))) g.FillEllipse(blue, cx - R, cy - R, 2 * R, 2 * R);
                    g.DrawEllipse(edge, cx - R, cy - R, 2 * R, 2 * R);
                    if (id == "quest") using (Brush red = new SolidBrush(Color.FromArgb(255, 0xe8, 0x40, 0x2f))) { g.FillEllipse(red, bx - q, by - q, 2 * q, 2 * q); g.DrawEllipse(edge, bx - q, by - q, 2 * q, 2 * q); }
                }
                if (id == "quest") using (Brush w = new SolidBrush(Color.White)) {
                    g.FillRectangle(w, bx - q * 0.16f, by - q * 0.62f, q * 0.32f, q * 0.78f);
                    g.FillRectangle(w, bx - q * 0.16f, by + q * 0.32f, q * 0.32f, q * 0.3f);
                }
                bmp.Save(Path.Combine(outDir, id + ".png"), ImageFormat.Png);
            }
            json.RemoveAll(e => e.StartsWith("\"" + id + "\":"));
            json.Add("\"" + id + "\":" + QUEST_UNITS.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public static int Main(string[] a) {
        if (a.Length == 2 && a[0] == "donneurs") {      // seulement quest.png, quest-now.png et quest-done.png, et leurs tailles dans <dossier>/icones.json
            string jp = Path.Combine(a[1], "icones.json");
            List<string> js = new List<string>();
            if (File.Exists(jp)) { string t = File.ReadAllText(jp).Trim().TrimStart('{').TrimEnd('}'); if (t.Length > 0) js.AddRange(t.Split(',')); }
            Donneurs(a[1], js);
            File.WriteAllText(jp, "{" + string.Join(",", js.ToArray()) + "}");
            Console.WriteLine("quest.png, quest-now.png, quest-done.png : " + QUEST_UNITS + " unites");
            return 0;
        }
        Zstd.Init(); Rom.LoadIndex();
        if (a.Length == 3 && a[0] == "carte") return Carte(a[1], a[2]);
        if (a.Length == 2 && a[0] == "icones") return Icones(a[1]);
        if (a.Length == 3 && a[0] == "tuile") {      // une tuile source de la carte, réduite à 375 px, pour comparer ses variantes
            Zstd.Init(); Rom.LoadIndex();
            using (FileStream fs = Rom.Open()) { Rom.LoadDicts(fs); Tex t = SwitchTex.Bntx(Zstd.Decompress(Rom.Read(fs, a[1]))); SaveJpeg(a[2], TS, TS, Box(t.Rgba, 3000, 4, 0, 0, 8), 86); }
            return 0;
        }
        if (a.Length == 2 && a[0] == "noms") {      // liste les textures d'interface dont le nom contient a[1]
            Zstd.Init(); Rom.LoadIndex();
            using (FileStream fs = Rom.Open()) {
                Rom.LoadDicts(fs);
                foreach (string p in Rom.Index.Keys) if (p.StartsWith("UI/LayoutArchive/Common.Product."))
                    foreach (string n in SwitchTex.BntxNames(Sarc.Files(Zstd.Decompress(Rom.Read(fs, p)))["timg/__Combined.bntx"]).Keys) if (n.IndexOf(a[1], StringComparison.OrdinalIgnoreCase) >= 0) Console.WriteLine(n);
            }
            return 0;
        }
        Console.WriteLine("usage: images carte <G|S|U> <dossier>   ou   images icones <dossier>");
        return 1;
    }
}
