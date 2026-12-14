// arrivees.exe <sortie.json> : point d'arrivee du voyage rapide de chaque sanctuaire et de chaque tour, lu dans le romfs
// (Banc/MainField, Surface et Ciel). Sert a la teleportation (Suivi.Teleporter, route /teleporter du serveur).
//   sanctuaire : acteur DgnObj_ZonauShrineEntrance_A_01 (Dynamic.DungeonIndexStr = « Dungeon011 »...), point
//                DgnObj_WarpPoint_Zonau_A_01 le plus proche (a moins de 15 m)
//   tour       : LocationMarker ou LocationArea dont Dynamic.Location commence par « Tower », point DgnObj_WarpPoint_A_01 le plus proche (a moins de 40 m)
// Sortie : {"Dungeon011":[x,y,z],"Tower07":[x,y,z],...} (pieds de Link a l'arrivee)
using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Collections.Generic;

public static class Arrivees {
    class P { public string Id; public float X, Y, Z; }

    public static int Main(string[] a) {
        var ci = CultureInfo.InvariantCulture;
        var places = new List<P>(); var shrineWarps = new List<P>(); var towerWarps = new List<P>();
        Zstd.Init(); Rom.LoadIndex();
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            foreach (string p in Rom.Index.Keys) {
                if (!p.StartsWith("Banc/MainField/") || !p.EndsWith(".bcett.byml.zs")) continue;
                BymlHash root = Byml.Parse(Zstd.Decompress(Rom.Read(fs, p))) as BymlHash; object ao;
                if (root == null || !root.TryGetValue("Actors", out ao)) continue;
                foreach (object o in (List<object>)ao) {
                    BymlHash h = (BymlHash)o; string g = (string)h["Gyaml"]; object tv, dyn, v;
                    bool shrine = g == "DgnObj_ZonauShrineEntrance_A_01", marker = g == "LocationMarker" || g == "LocationArea";
                    bool sw = g == "DgnObj_WarpPoint_Zonau_A_01", tw = g == "DgnObj_WarpPoint_A_01";
                    if (!(shrine || marker || sw || tw) || !h.TryGetValue("Translate", out tv)) continue;
                    List<object> t = (List<object>)tv;
                    P q = new P { X = Convert.ToSingle(t[0]), Y = Convert.ToSingle(t[1]), Z = Convert.ToSingle(t[2]) };
                    if (sw) { shrineWarps.Add(q); continue; }
                    if (tw) { towerWarps.Add(q); continue; }
                    if (!h.TryGetValue("Dynamic", out dyn)) continue;
                    BymlHash d = (BymlHash)dyn;
                    if (shrine && d.TryGetValue("DungeonIndexStr", out v)) q.Id = v as string;
                    else if (marker && d.TryGetValue("Location", out v) && (v as string ?? "").StartsWith("Tower")) q.Id = v as string;
                    if (!string.IsNullOrEmpty(q.Id)) places.Add(q);
                }
            }
        }
        var sb = new StringBuilder("{"); int n = 0, miss = 0; var seen = new HashSet<string>();
        foreach (P q in places) {
            if (!seen.Add(q.Id)) continue;
            bool tower = q.Id.StartsWith("Tower");
            P best = null; double bd = tower ? 40 : 15;
            foreach (P w in tower ? towerWarps : shrineWarps) { double dd = Math.Sqrt((w.X - q.X) * (w.X - q.X) + (w.Z - q.Z) * (w.Z - q.Z)); if (dd < bd && Math.Abs(w.Y - q.Y) < 40) { bd = dd; best = w; } }
            if (best == null) { Console.WriteLine("sans point d'arrivee : " + q.Id); miss++; continue; }
            sb.Append(n++ == 0 ? "\n" : ",\n").Append('"').Append(q.Id).Append("\":[").Append(best.X.ToString("F2", ci)).Append(',')
              .Append(best.Y.ToString("F2", ci)).Append(',').Append(best.Z.ToString("F2", ci)).Append(']');
        }
        File.WriteAllText(a[0], sb.Append("\n}\n").ToString());
        Console.WriteLine("{0} arrivees ecrites, {1} sans point", n, miss);
        return 0;
    }
}
