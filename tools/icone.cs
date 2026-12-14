// Dessine l'icône de l'application et écrit le .ico multi-tailles (16 à 256 px) : trois plaques empilées pour les trois
// couches de la carte (ciel, Surface, Profondeurs) et un point doré pour Link. Dessin original, sans image du jeu.
//   csc -r:System.Drawing.dll -out:icone.exe icone.cs   puis   icone.exe app.ico
// app.ico sert à l'exe du lanceur (-win32icon, <ApplicationIcon>), à l'installateur (vpk --icon), à l'icône de la zone
// de notification (reprise de l'exe) et, copié en site\favicon.ico, à l'onglet et à la fenêtre d'application.
// L'icône est déjà dans le dépôt : cet outil ne sert que pour la redessiner.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;

public static class Icone {
    static GraphicsPath Arrondi(float x, float y, float w, float h, float r) {
        var p = new GraphicsPath(); float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    static PointF[] Losange(float cx, float cy, float rx, float ry) {
        return new[] { new PointF(cx, cy - ry), new PointF(cx + rx, cy), new PointF(cx, cy + ry), new PointF(cx - rx, cy) };
    }
    // une plaque : le dessus (losange) et sa tranche, plus sombre, en dessous
    static void Plaque(Graphics g, float cy, Color dessus, Color tranche) {
        const float cx = 512, rx = 372, ry = 164, ep = 56;
        using (var b = new SolidBrush(tranche))
            g.FillPolygon(b, new[] { new PointF(cx - rx, cy), new PointF(cx, cy + ry), new PointF(cx + rx, cy), new PointF(cx + rx, cy + ep), new PointF(cx, cy + ry + ep), new PointF(cx - rx, cy + ep) });
        using (var b = new SolidBrush(dessus)) g.FillPolygon(b, Losange(cx, cy, rx, ry));
    }
    static Bitmap Dessin() {
        var bmp = new Bitmap(1024, 1024, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
            using (GraphicsPath fond = Arrondi(32, 32, 960, 960, 220))
            using (var b = new LinearGradientBrush(new Point(0, 0), new Point(0, 1024), Color.FromArgb(22, 52, 60), Color.FromArgb(10, 24, 30)))
                g.FillPath(b, fond);
            Plaque(g, 672, Color.FromArgb(124, 92, 190), Color.FromArgb(70, 50, 120));       // Profondeurs
            Plaque(g, 496, Color.FromArgb(92, 178, 104), Color.FromArgb(48, 110, 66));       // Surface
            Plaque(g, 320, Color.FromArgb(214, 238, 246), Color.FromArgb(132, 176, 196));    // ciel
            using (var b = new SolidBrush(Color.FromArgb(18, 40, 46))) g.FillEllipse(b, 512 - 78, 300 - 78, 156, 156);
            using (var b = new SolidBrush(Color.FromArgb(246, 200, 76))) g.FillEllipse(b, 512 - 54, 300 - 54, 108, 108);
        }
        return bmp;
    }
    static Bitmap Taille(Bitmap src, int n) {
        var b = new Bitmap(n, n, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b)) {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(src, new Rectangle(0, 0, n, n), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia); }
        }
        return b;
    }
    // une image du .ico : PNG à partir de 128 px, sinon DIB 32 bits (BGRA de bas en haut) suivi de son masque vide
    static byte[] Image(Bitmap b) {
        int n = b.Width;
        using (var ms = new MemoryStream()) {
            if (n >= 128) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); }
            var w = new BinaryWriter(ms);
            w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = n - 1; y >= 0; y--) for (int x = 0; x < n; x++) { Color c = b.GetPixel(x, y); w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A); }
            int ligne = ((n + 31) / 32) * 4;
            w.Write(new byte[ligne * n]);
            return ms.ToArray();
        }
    }
    public static int Main(string[] a) {
        string sortie = a.Length > 0 ? a[0] : "app.ico";
        int[] tailles = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var images = new List<byte[]>();
        using (Bitmap src = Dessin()) {
            foreach (int n in tailles) using (Bitmap b = Taille(src, n)) images.Add(Image(b));
            if (a.Length > 1) using (Bitmap b = Taille(src, 256)) b.Save(a[1], ImageFormat.Png);      // aperçu
        }
        using (var w = new BinaryWriter(File.Create(sortie))) {
            w.Write((short)0); w.Write((short)1); w.Write((short)tailles.Length);
            int pos = 6 + 16 * tailles.Length;
            for (int i = 0; i < tailles.Length; i++) {
                int n = tailles[i];
                w.Write((byte)(n == 256 ? 0 : n)); w.Write((byte)(n == 256 ? 0 : n)); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32); w.Write(images[i].Length); w.Write(pos);
                pos += images[i].Length;
            }
            foreach (byte[] im in images) w.Write(im);
        }
        Console.WriteLine(sortie + " : " + tailles.Length + " tailles");
        return 0;
    }
}
