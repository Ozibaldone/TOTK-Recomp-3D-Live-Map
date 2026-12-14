// Noms francais des acteurs du jeu (ennemis, animaux, PNJ, objets), pour les entites montrees en direct sur la carte.
//   noms.exe <sortie.json> [langue, defaut EUfr]      (a lancer depuis carte-3d, comme les autres outils)
// Lit Mals/<langue>.Product.*.sarc.zs dans le romfs : chaque fichier ActorMsg/*.msbt donne « <Acteur>_Name » -> nom.
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

public static class Noms {
    static string Esc(string s) {
        StringBuilder b = new StringBuilder();
        foreach (char c in s) { if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 0x20) b.Append(' '); else b.Append(c); }
        return b.ToString();
    }
    public static int Main(string[] a) {
        string outPath = a[0], lang = a.Length > 1 ? a[1] : "EUfr";
        Zstd.Init(); Rom.LoadIndex();
        SortedDictionary<string, string> names = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            foreach (string p in Rom.Index.Keys) {
                if (!p.StartsWith("Mals/" + lang + ".")) continue;
                foreach (KeyValuePair<string, byte[]> f in Sarc.Files(Zstd.Decompress(Rom.Read(fs, p)))) {
                    if (!f.Key.StartsWith("ActorMsg/")) continue;
                    int n = 0;
                    foreach (KeyValuePair<string, string> t in Msbt.Parse(f.Value)) {
                        if (!t.Key.EndsWith("_Name")) continue;
                        string v = t.Value.Trim(); if (v.Length == 0 || v.IndexOf('\n') >= 0) continue;
                        // balises du jeu (pluriels, couleurs) : on ne garde que le texte lisible
                        StringBuilder clean = new StringBuilder(); foreach (char c in v) if (c >= 0x20 && c != 0xFFFF && !(c >= 0xE000 && c <= 0xF8FF)) clean.Append(c);
                        v = clean.ToString().Trim(); if (v.Length == 0) continue;
                        names[t.Key.Substring(0, t.Key.Length - 5)] = v; n++;
                    }
                    Console.WriteLine(f.Key + " : " + n + " noms");
                }
            }
        }
        StringBuilder o = new StringBuilder("{\n"); bool first = true;
        foreach (KeyValuePair<string, string> kv in names) { o.Append(first ? "" : ",\n").Append('"').Append(Esc(kv.Key)).Append("\":\"").Append(Esc(kv.Value)).Append('"'); first = false; }
        o.Append("\n}\n");
        File.WriteAllText(outPath, o.ToString(), new UTF8Encoding(false));
        Console.WriteLine(names.Count + " noms -> " + outPath);
        return 0;
    }
}
