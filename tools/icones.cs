// Icônes du jeu pour les entités montrées en direct sur la carte (ennemis, animaux, objets, armes, chevaux, coffres,
// personnages principaux).
//   icones.exe <dossier de sortie> <liste.json> [taille, défaut 64]     (à lancer depuis carte-3d, comme les autres outils)
//   icones.exe essai <chemin dans le romfs> <sortie.png>                (une image en taille réelle, pour regarder)
// Sources, dans le romfs (textures BNTX compressées) :
//   UI/Tex/PictureBook/<Acteur>_Icon     vignette de l'encyclopédie (photo carrée)            -> sorte "p"
//   UI/Tex/Icon/<Acteur>                 icône de l'inventaire (fond transparent)             -> sorte "i"
//   UI/Tex/CharaDirectory/<Acteur>_Icon  portrait du répertoire des personnages               -> sorte "c"
// Une image par acteur, <Acteur>.png ; la liste dit lesquels en ont une et de quelle sorte : {"Acteur":"p", …}.
using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class Icones {
    static Bitmap ToBitmap(Tex t) {
        Bitmap bmp = new Bitmap(t.W, t.H, PixelFormat.Format32bppArgb);
        BitmapData bd = bmp.LockBits(new Rectangle(0, 0, t.W, t.H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        byte[] row = new byte[t.W * 4];
        for (int y = 0; y < t.H; y++) {
            for (int x = 0; x < t.W; x++) {
                int s = (y * t.W + x) * 4;
                row[x * 4] = t.Rgba[s + 2]; row[x * 4 + 1] = t.Rgba[s + 1]; row[x * 4 + 2] = t.Rgba[s]; row[x * 4 + 3] = t.Rgba[s + 3];
            }
            Marshal.Copy(row, 0, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), row.Length);
        }
        bmp.UnlockBits(bd);
        return bmp;
    }
    // Réduit à size × size en gardant les proportions (l'image est centrée, le reste transparent).
    static Bitmap Shrink(Bitmap src, int size) {
        Bitmap dst = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(dst))
        using (ImageAttributes ia = new ImageAttributes()) {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.CompositingQuality = CompositingQuality.HighQuality;
            ia.SetWrapMode(WrapMode.TileFlipXY);
            double k = Math.Min((double)size / src.Width, (double)size / src.Height);
            int w = Math.Max(1, (int)Math.Round(src.Width * k)), h = Math.Max(1, (int)Math.Round(src.Height * k));
            g.DrawImage(src, new Rectangle((size - w) / 2, (size - h) / 2, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
        }
        return dst;
    }

    public static int Main(string[] a) {
        Zstd.Init(); Rom.LoadIndex();
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            if (a[0] == "essai") {
                Tex t = SwitchTex.Bntx(Zstd.Decompress(Rom.Read(fs, a[1])));
                using (Bitmap b = ToBitmap(t)) b.Save(a[2], ImageFormat.Png);
                Console.WriteLine(a[1] + " : " + t.W + " x " + t.H);
                return 0;
            }
            string outDir = a[0], listPath = a[1]; int size = a.Length > 2 ? int.Parse(a[2]) : 64;
            Directory.CreateDirectory(outDir);
            // acteur -> (sorte, chemin) ; l'ordre des sources donne la préférence
            SortedDictionary<string, string[]> pick = new SortedDictionary<string, string[]>(StringComparer.Ordinal);
            string[][] sources = {
                new[] { "i", "UI/Tex/Icon/", ".bntx.zs" },
                new[] { "p", "UI/Tex/PictureBook/", "_Icon.bntx.zs" },
                new[] { "c", "UI/Tex/CharaDirectory/", "_Icon.bntx.zs" } };
            string[] wanted = { "Enemy_", "Animal_", "Item_", "Weapon_", "GameRomHorse", "TBox_", "Npc_", "Dm_Npc_",
                "BombFruit", "ConfusionFruit", "ElectricalFruit", "FireFruit", "IceFruit", "LightFruit", "SmokeFruit", "WaterFruit", "LightBall_", "MinusRupee_" };      // fruits et fleurs à effet, graines lumos, esprits des Profondeurs : pas de préfixe
            foreach (string[] s in sources) foreach (string p in Rom.Index.Keys) {
                if (!p.StartsWith(s[1]) || !p.EndsWith(s[2])) continue;
                string n = p.Substring(s[1].Length, p.Length - s[1].Length - s[2].Length);
                bool ok = false; foreach (string w in wanted) if (n.StartsWith(w)) ok = true;
                if (!ok || n.Contains("Reins") || n.Contains("Saddle") || pick.ContainsKey(n)) continue;
                pick[n] = new[] { s[0], p };
            }
            StringBuilder o = new StringBuilder("{"); int done = 0, bad = 0; long bytes = 0;
            foreach (KeyValuePair<string, string[]> kv in pick) {
                try {
                    Tex t = SwitchTex.Bntx(Zstd.Decompress(Rom.Read(fs, kv.Value[1])));
                    string f = Path.Combine(outDir, kv.Key + ".png");
                    using (Bitmap b = ToBitmap(t)) {
                        // portrait du répertoire : une bande large, le visage à gauche ; on en garde le carré autour du visage
                        Bitmap sq = kv.Value[0] == "c" && b.Width > b.Height ? b.Clone(new Rectangle(Math.Min(b.Width - b.Height, b.Height * 3 / 8), 0, b.Height, b.Height), b.PixelFormat) : null;
                        using (Bitmap sm = Shrink(sq ?? b, size)) sm.Save(f, ImageFormat.Png);
                        if (sq != null) sq.Dispose();
                    }
                    bytes += new FileInfo(f).Length;
                    o.Append(done == 0 ? "" : ",").Append(done % 8 == 0 ? "\n" : "").Append('"').Append(kv.Key).Append("\":\"").Append(kv.Value[0]).Append('"');
                    done++;
                } catch (Exception e) { bad++; Console.WriteLine(kv.Value[1] + " : " + e.Message); }
            }
            o.Append("\n}\n");
            File.WriteAllText(listPath, o.ToString(), new UTF8Encoding(false));
            Console.WriteLine(done + " icônes (" + (bytes / 1024) + " Ko), " + bad + " illisibles -> " + outDir);
        }
        return 0;
    }
}
