// Korogus à emmener : les 100 paires du jeu (le Korogu à porter, l'ami qui l'attend) et le gardien de leur état.
//   korogus.exe <sortie.json>
//
// Chaque paire est faite de trois acteurs des fichiers Banc/MainField/... :
//   KorokCarryProgressKeeper   le gardien, pose au point de depart ; son drapeau KorokCarryProgress.<Hash> (Enum
//                              NotClear / Clear) dit si le Korogu a ete amene
//   KorokCarryPassenger_*      le Korogu a porter, a son point de depart
//   KorokCarry_Destination     l'ami qui attend
// Les deux Korogus designent leur gardien dans leurs liens (Links[].Dst = Hash du gardien).
// Une fois la paire reunie, le jeu garde quand meme l'acteur du Korogu a porter a son point de depart, sans le montrer :
// la carte se sert de cette liste pour ne plus l'afficher (site/suivi.js).
// Sortie : { "paires": [ ["<Hash du gardien>", x, y, z du depart, x, y, z de l'ami], ... ] } (metres du jeu)
using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Collections.Generic;

public static class Korogus {
    class Pair { public float[] From, To; }

    static float[] Pos(BymlHash h) {
        object tv; if (!h.TryGetValue("Translate", out tv)) return null;
        List<object> t = (List<object>)tv;
        return new float[] { Convert.ToSingle(t[0], CultureInfo.InvariantCulture), Convert.ToSingle(t[1], CultureInfo.InvariantCulture), Convert.ToSingle(t[2], CultureInfo.InvariantCulture) };
    }

    public static int Main(string[] a) {
        if (a.Length < 1) { Console.WriteLine("usage : korogus <sortie.json>"); return 1; }
        Zstd.Init(); Rom.LoadIndex();
        SortedDictionary<ulong, Pair> pairs = new SortedDictionary<ulong, Pair>();
        List<KeyValuePair<BymlHash, bool>> koroks = new List<KeyValuePair<BymlHash, bool>>();      // acteur, vrai = le Korogu a porter
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            foreach (string p in Rom.Index.Keys) {
                if (!p.StartsWith("Banc/MainField/") || !p.EndsWith(".bcett.byml.zs")) continue;
                BymlHash root = Byml.Parse(Zstd.Decompress(Rom.Read(fs, p))) as BymlHash; object ao;
                if (root == null || !root.TryGetValue("Actors", out ao)) continue;
                foreach (object o in (List<object>)ao) {
                    BymlHash h = (BymlHash)o; string g = (string)h["Gyaml"];
                    if (g == "KorokCarryProgressKeeper") pairs[Convert.ToUInt64(h["Hash"])] = new Pair();
                    else if (g.StartsWith("KorokCarryPassenger") && !g.EndsWith("_Backpack") && !g.EndsWith("_BP")) koroks.Add(new KeyValuePair<BymlHash, bool>(h, true));
                    else if (g == "KorokCarry_Destination") koroks.Add(new KeyValuePair<BymlHash, bool>(h, false));
                }
            }
        }
        foreach (KeyValuePair<BymlHash, bool> k in koroks) {
            object lo; float[] pos = Pos(k.Key);
            if (pos == null || !k.Key.TryGetValue("Links", out lo)) continue;
            foreach (object l in (List<object>)lo) {
                Pair pr;
                if (!pairs.TryGetValue(Convert.ToUInt64(((BymlHash)l)["Dst"]), out pr)) continue;
                if (k.Value) pr.From = pos; else pr.To = pos;
            }
        }
        CultureInfo ci = CultureInfo.InvariantCulture;
        StringBuilder sb = new StringBuilder("{\"paires\":[\n"); int n = 0, bad = 0; double far = 0;
        foreach (KeyValuePair<ulong, Pair> e in pairs) {
            Pair p = e.Value;
            if (p.From == null || p.To == null) { bad++; continue; }
            far = Math.Max(far, Math.Sqrt((p.From[0] - p.To[0]) * (p.From[0] - p.To[0]) + (p.From[2] - p.To[2]) * (p.From[2] - p.To[2])));
            sb.Append(n++ > 0 ? ",\n" : "").Append("[\"").Append(e.Key.ToString(ci)).Append('"');
            foreach (float v in p.From) sb.Append(',').Append(v.ToString("F1", ci));
            foreach (float v in p.To) sb.Append(',').Append(v.ToString("F1", ci));
            sb.Append(']');
        }
        sb.Append("\n]}\n");
        File.WriteAllText(a[0], sb.ToString(), new UTF8Encoding(false));
        Console.WriteLine(n + " paires, " + bad + " incompletes ; plus long trajet a plat : " + Math.Round(far) + " m");
        return 0;
    }
}
