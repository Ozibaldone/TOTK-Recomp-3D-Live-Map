// Trajets des dragons : lit les rails que suivent les quatre dragons du jeu et les sort pour la carte.
//   dragons.exe <sortie.json>
//
// Tout est dans un seul fichier du jeu, Banc/MainField/DeepHole/Set_DragonRail_Static.bcett.byml :
//   Actors : Enemy_Dragon_Fire (Ordrac), _Ice (Nedrac), _Electric (Rordrac), _Light_001 (dragon blanc), chacun avec la
//            liste des rails qu'il peut suivre (Rails[].Dst = Hash du rail)
//   Rails  : des courbes de Bezier. Chaque point a sa position (Translate) et deux poignees : Control0 du cote du point
//            precedent, Control1 du cote du suivant (absentes : la position elle-meme). IsClosed : le rail boucle.
//            NextDistance est la longueur du troncon jusqu'au point suivant : elle sert ici a verifier la lecture.
// Les trois dragons des elements ont un rail chacun, qui passe par les abimes entre la Surface et les Profondeurs. Le
// dragon blanc en a cinq : un haut, un bas, un autour de l'ile du Prelude, et deux raccords ; le jeu en ouvre un a la
// fois (drapeaux IsEnabled_HighRail_For_DragonLight, _LowRail_, _FirstIslandRail_).
// Sortie : { "rails": [ { "nom", "qui", "ferme", "long" (metres), "pts": [x, y, z, x, y, z, ...] (metres du jeu) } ] }
using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Collections.Generic;

public static class Dragons {
    const string FILE = "Banc/MainField/DeepHole/Set_DragonRail_Static.bcett.byml.zs";
    const double STEP = 30;      // longueur visee d'un segment de la ligne sortie, en metres

    static double[] Vec(BymlHash h, string key, double[] or) {
        object o; if (!h.TryGetValue(key, out o)) return or;
        List<object> l = (List<object>)o;
        return new double[] { Convert.ToDouble(l[0], CultureInfo.InvariantCulture), Convert.ToDouble(l[1], CultureInfo.InvariantCulture), Convert.ToDouble(l[2], CultureInfo.InvariantCulture) };
    }
    static double[] Bezier(double[] a, double[] b, double[] c, double[] d, double t) {
        double u = 1 - t, k0 = u * u * u, k1 = 3 * u * u * t, k2 = 3 * u * t * t, k3 = t * t * t; double[] r = new double[3];
        for (int i = 0; i < 3; i++) r[i] = k0 * a[i] + k1 * b[i] + k2 * c[i] + k3 * d[i];
        return r;
    }
    static double Dist(double[] a, double[] b) { return Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2])); }

    public static int Main(string[] a) {
        if (a.Length < 1) { Console.WriteLine("usage : dragons <sortie.json>"); return 1; }
        Zstd.Init(); Rom.LoadIndex();
        BymlHash root;
        using (FileStream fs = Rom.Open()) { Rom.LoadDicts(fs); root = (BymlHash)Byml.Parse(Zstd.Decompress(Rom.Read(fs, FILE))); }
        // quel dragon suit quel rail
        Dictionary<ulong, string> who = new Dictionary<ulong, string>();
        foreach (object o in (List<object>)root["Actors"]) {
            BymlHash h = (BymlHash)o; string g = (string)h["Gyaml"]; object rl;
            if (!g.StartsWith("Enemy_Dragon_") || !h.TryGetValue("Rails", out rl)) continue;
            foreach (object r in (List<object>)rl) who[Convert.ToUInt64(((BymlHash)r)["Dst"])] = g;
        }
        CultureInfo ci = CultureInfo.InvariantCulture;
        StringBuilder sb = new StringBuilder("{\"rails\":[");
        int n = 0; double worst = 0;
        foreach (object o in (List<object>)root["Rails"]) {
            BymlHash h = (BymlHash)o; string g;
            if (!who.TryGetValue(Convert.ToUInt64(h["Hash"]), out g)) continue;
            List<object> pts = (List<object>)h["Points"];
            bool closed = h.ContainsKey("IsClosed") && Convert.ToBoolean(h["IsClosed"]);
            string name = h.ContainsKey("Dynamic") && ((BymlHash)h["Dynamic"]).ContainsKey("UniqueName") ? (string)((BymlHash)h["Dynamic"])["UniqueName"] : g;
            StringBuilder p = new StringBuilder(); double total = 0; int count = 0;
            int segs = closed ? pts.Count : pts.Count - 1;
            for (int i = 0; i < segs; i++) {
                BymlHash p0 = (BymlHash)pts[i], p1 = (BymlHash)pts[(i + 1) % pts.Count];
                double[] t0 = Vec(p0, "Translate", null), t1 = Vec(p1, "Translate", null), c0 = Vec(p0, "Control1", t0), c1 = Vec(p1, "Control0", t1);
                // longueur du troncon, mesuree finement, comparee a celle que donne le jeu
                double len = 0; double[] prev = t0;
                for (int k = 1; k <= 200; k++) { double[] q = Bezier(t0, c0, c1, t1, k / 200.0); len += Dist(prev, q); prev = q; }
                object nd;
                if (p0.TryGetValue("NextDistance", out nd)) worst = Math.Max(worst, Math.Abs(len - Convert.ToDouble(nd, ci)));
                total += len;
                int steps = Math.Max(1, Math.Min(64, (int)Math.Ceiling(len / STEP)));
                for (int k = i == 0 ? 0 : 1; k <= steps; k++) {
                    if (closed && i == segs - 1 && k == steps) break;      // le dernier point d'une boucle est le premier
                    double[] q = Bezier(t0, c0, c1, t1, k / (double)steps);
                    p.Append(count++ > 0 ? "," : "").Append(q[0].ToString("F1", ci)).Append(',').Append(q[1].ToString("F1", ci)).Append(',').Append(q[2].ToString("F1", ci));
                }
            }
            sb.Append(n++ > 0 ? ",\n" : "\n").Append("{\"nom\":\"").Append(name).Append("\",\"qui\":\"").Append(g).Append("\",\"ferme\":").Append(closed ? "true" : "false")
              .Append(",\"long\":").Append(Math.Round(total).ToString(ci)).Append(",\"pts\":[").Append(p).Append("]}");
            Console.WriteLine(name + " (" + g + ") : " + pts.Count + " points du jeu, " + count + " sortis, " + Math.Round(total) + " m" + (closed ? ", boucle" : ""));
        }
        sb.Append("\n]}\n");
        File.WriteAllText(a[0], sb.ToString(), new UTF8Encoding(false));
        Console.WriteLine(n + " rails ; plus grand ecart avec les longueurs du jeu : " + worst.ToString("F2", ci) + " m");
        return 0;
    }
}
