// Donneurs de quete : pour chaque quete du jeu (RSDB/Challenge), le personnage qui la propose, l'etat de la quete
// dans la partie (Enum « Step_<quete> » de la GameDataList : NotReady, Ready, etapes..., Complete) et la position
// fixe du personnage (placements Banc). La page (suivi.js) montre ceux dont la quete est « Ready » : c'est l'etat ou
// le jeu met un « ! » rouge au-dessus du personnage (quete proposee, pas encore acceptee).
//   quetes.exe <sortie.json>            (depuis carte-3d : quetes.exe site\data\quetes.json)
//   quetes.exe texte <mot>              (diagnostic : cles des textes francais contenant <mot>)
using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Collections.Generic;

public static class Quetes {
    public static uint Murmur(string s) {
        byte[] d = Encoding.UTF8.GetBytes(s); uint h = 0, c1 = 0xcc9e2d51, c2 = 0x1b873593; int n = d.Length / 4;
        for (int i = 0; i < n; i++) { uint k = BitConverter.ToUInt32(d, i * 4); k *= c1; k = (k << 15) | (k >> 17); k *= c2; h ^= k; h = (h << 13) | (h >> 19); h = h * 5 + 0xe6546b64; }
        uint t = 0; int r = d.Length & 3, o = n * 4;
        if (r >= 3) t ^= (uint)d[o + 2] << 16; if (r >= 2) t ^= (uint)d[o + 1] << 8; if (r >= 1) { t ^= d[o]; t *= c1; t = (t << 15) | (t >> 17); t *= c2; h ^= t; }
        h ^= (uint)d.Length; h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16; return h;
    }
    static string Esc(string s) { StringBuilder b = new StringBuilder(); foreach (char c in s) { if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 0x20) b.Append(' '); else b.Append(c); } return b.ToString(); }
    static string Base(object o) { string s = o as string ?? ""; int a = s.LastIndexOf('/') + 1, b = s.IndexOf('.', a); return b > a ? s.Substring(a, b - a) : s.Substring(a); }
    static string Clean(string v) { StringBuilder c = new StringBuilder(); foreach (char ch in v) if (ch == '\n') c.Append(' '); else if (ch >= 0x20 && ch != 0xFFFF && !(ch >= 0xE000 && ch <= 0xF8FF)) c.Append(ch); return System.Text.RegularExpressions.Regex.Replace(c.ToString(), "  +", " ").Trim(); }
    static object Get(BymlHash h, string k) { object v; return h.TryGetValue(k, out v) ? v : null; }

    static string lang = "EUfr";
    // fichier du romfs « <debut><numero><fin> » au plus grand numero de version (Product.140, .143...)
    static string Dernier(string debut, string fin) {
        string best = null; int bv = -1;
        foreach (string p in Rom.Index.Keys) {
            if (!p.StartsWith(debut) || !p.EndsWith(fin)) continue;
            int v; if (int.TryParse(p.Substring(debut.Length, p.Length - debut.Length - fin.Length), out v) && v > bv) { bv = v; best = p; }
        }
        if (best == null) throw new Exception("absent du romfs : " + debut + "*" + fin);
        return best;
    }
    public static int Main(string[] a) {
        CultureInfo ci = CultureInfo.InvariantCulture;
        Zstd.Init(); Rom.LoadIndex();
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            // langue des textes : quetes.exe <sortie.json> [langue, EUfr par defaut] ; texte <mot> [langue] ; valeurs <quete> [langue]
            bool mode = a[0] == "hash" || a[0] == "texte" || a[0] == "valeurs";
            lang = mode ? (a.Length > 2 ? a[2] : "EUfr") : (a.Length > 1 ? a[1] : "EUfr");
            // textes de la langue choisie : toutes les cles de tous les msbt
            Dictionary<string, string> fr = new Dictionary<string, string>();
            foreach (string p in Rom.Index.Keys) if (p.StartsWith("Mals/" + lang + ".")) foreach (KeyValuePair<string, byte[]> f in Sarc.Files(Zstd.Decompress(Rom.Read(fs, p)))) {
                if (!f.Key.EndsWith(".msbt")) continue;
                string file = f.Key.Substring(0, f.Key.Length - 5);
                foreach (KeyValuePair<string, string> t in Msbt.Parse(f.Value)) fr[file + ":" + t.Key] = t.Value;
            }
            if (a[0] == "hash") { for (int i = 1; i < a.Length; i++) Console.WriteLine(a[i] + " = " + Murmur(a[i])); return 0; }
            if (a[0] == "texte") { int n = 0; foreach (KeyValuePair<string, string> kv in fr) if (kv.Key.IndexOf(a[1], StringComparison.OrdinalIgnoreCase) >= 0) { Console.WriteLine(kv.Key + " = " + Clean(kv.Value).Replace("\n", " / ")); if (++n > 40) break; } return 0; }

            // etats des quetes : Enum de la GameDataList
            Dictionary<uint, List<object>> enums = new Dictionary<uint, List<object>>();
            BymlHash gd = Byml.Parse(Zstd.Decompress(Rom.Read(fs, Dernier("GameData/GameDataList.Product.", ".byml.zs")))) as BymlHash;
            foreach (object o in (List<object>)((BymlHash)gd["Data"])["Enum"]) { BymlHash e = (BymlHash)o; enums[Convert.ToUInt32(e["Hash"])] = (List<object>)Get(e, "RawValues"); }

            if (a[0] == "valeurs") { List<object> vv; if (enums.TryGetValue(Murmur("Step_" + a[1]), out vv)) foreach (object x in vv) Console.WriteLine(x); return 0; }
            // quetes
            List<object> rows = (List<object>)Byml.Parse(Zstd.Decompress(Rom.Read(fs, Dernier("RSDB/Challenge.Product.", ".rstbl.byml.zs"))));
            Dictionary<string, List<double[]>> want = new Dictionary<string, List<double[]>>(StringComparer.Ordinal);
            List<string[]> qs = new List<string[]>(); int noEnum = 0, noActor = 0;
            Dictionary<string, List<object>> steps = new Dictionary<string, List<object>>();
            foreach (object o in rows) {
                BymlHash r = (BymlHash)o;
                string name = Base(Get(r, "__RowId")), actor = Base(Get(r, "RequestActor")), loc = Base(Get(r, "RequestLocation")), cat = Get(r, "Category") as string ?? "";
                List<object> vals; uint h = Murmur("Step_" + name);      // etat de la quete : Enum « Step_<quete> »
                if (!enums.TryGetValue(h, out vals) || vals == null || !vals.Contains("Ready")) { noEnum++; continue; }
                if (actor.Length == 0 || !actor.StartsWith("Npc_")) { noActor++; continue; }
                qs.Add(new[] { name, actor, loc, cat, h.ToString(ci), Murmur("Ready").ToString(ci), Get(r, "IsListAdventureLog") is bool && !(bool)Get(r, "IsListAdventureLog") ? "0" : "1" });
                if (!want.ContainsKey(actor)) want[actor] = new List<double[]>();
                steps[name] = vals;
            }
            Console.WriteLine(rows.Count + " quetes, " + qs.Count + " avec un etat et un personnage (" + noEnum + " sans etat Ready, " + noActor + " sans personnage)");

            // positions fixes : placements du personnage dans les carres de la Surface, du Ciel, des Profondeurs et des grottes
            int files = 0;
            foreach (string p in Rom.Index.Keys) {
                bool ok = p.EndsWith(".bcett.byml.zs") && (p.StartsWith("Banc/MinusField/") && p.IndexOf('/', 16) < 0
                    || p.StartsWith("Banc/MainField/") && (p.IndexOf('/', 15) < 0 || p.StartsWith("Banc/MainField/Sky/") || p.StartsWith("Banc/MainField/Cave/")));
                if (!ok) continue; files++;
                BymlHash root = Byml.Parse(Zstd.Decompress(Rom.Read(fs, p))) as BymlHash; object ao;
                if (root == null || !root.TryGetValue("Actors", out ao)) continue;
                foreach (object o in (List<object>)ao) {
                    BymlHash ac = o as BymlHash; if (ac == null) continue; string g = Get(ac, "Gyaml") as string; List<double[]> l;
                    if (g == null || !want.TryGetValue(g, out l)) continue;
                    List<object> t = Get(ac, "Translate") as List<object>; if (t == null) continue;
                    l.Add(new[] { Convert.ToDouble(t[0]), Convert.ToDouble(t[1]), Convert.ToDouble(t[2]), p.StartsWith("Banc/MinusField/") ? 2 : p.StartsWith("Banc/MainField/Sky/") || Convert.ToDouble(t[1]) > 950 ? 0 : 1 });
                }
            }
            Console.WriteLine(files + " fichiers de placements lus");

            // titre francais : ChallengeMsg/Info_<quete>, cle Name
            // une entree par personnage : sa premiere position fixe, puis ses quetes [etat, titre]. Ecartees : les quetes
            // principales (Category Main : le jeu les donne par l'histoire, pas par un « ! ») et celles qui n'entrent pas
            // dans le journal (IsListAdventureLog false : mini-jeux)
            SortedDictionary<string, List<string[]>> byNpc = new SortedDictionary<string, List<string[]>>(StringComparer.Ordinal); int skipped = 0, nopos = 0;
            foreach (string[] q in qs) {
                if (q[3] == "Main" || q[6] == "0") { skipped++; continue; }
                List<string[]> l; if (!byNpc.TryGetValue(q[1], out l)) byNpc[q[1]] = l = new List<string[]>(); l.Add(q);
            }
            Dictionary<string, string> noms = new Dictionary<string, string>();
            string nf = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(a[0])), "noms.json");
            if (File.Exists(nf)) foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(nf, Encoding.UTF8), @"""(\w+)"":""([^""]*)""")) noms[m.Groups[1].Value] = m.Groups[2].Value;
            StringBuilder s = new StringBuilder("{\"ready\":" + Murmur("Ready").ToString(ci) + ",\"complete\":" + Murmur("Complete").ToString(ci) + ",\"notready\":" + Murmur("NotReady").ToString(ci) + ",\"p\":[\n"); int np = 0, nq = 0, nt = 0;
            foreach (KeyValuePair<string, List<string[]>> kv in byNpc) {
                List<double[]> pos = want[kv.Key]; if (pos.Count == 0) { nopos++; continue; }
                s.Append(np++ == 0 ? "" : ",\n").Append("[\"").Append(kv.Key).Append("\",").Append(pos[0][0].ToString("F1", ci)).Append(',').Append(pos[0][1].ToString("F1", ci)).Append(',').Append(pos[0][2].ToString("F1", ci)).Append(',').Append((int)pos[0][3]).Append(",\"");
                string nom = NomDe(kv.Key, noms, fr); if (nom.Length == 0) Console.WriteLine("sans nom : " + kv.Key);
                s.Append(Esc(nom)).Append("\",[");
                for (int i = 0; i < kv.Value.Count; i++) {
                    string[] q = kv.Value[i]; string t; if (fr.TryGetValue("ChallengeMsg/Info_" + q[0] + ":Name", out t)) t = Clean(t); else t = "";
                    // texte de chaque etape (valeur de l'etat : Step1, Search..., Complete), cle ChallengeMsg/Info_<quete>:<valeur>
                    s.Append(i == 0 ? "" : ",").Append('[').Append(q[4]).Append(",\"").Append(Esc(t)).Append("\",["); int ns = 0;
                    foreach (object v in steps[q[0]]) {
                        string vn = v as string, tx; if (vn == null || vn == "NotReady" || vn == "Ready") continue;
                        if (!fr.TryGetValue("ChallengeMsg/Info_" + q[0] + ":" + vn, out tx) || (tx = Clean(tx)).Length == 0) continue;
                        s.Append(ns++ == 0 ? "" : ",").Append('[').Append(Murmur(vn).ToString(ci)).Append(",\"").Append(Esc(tx)).Append("\"]"); nt++;
                    }
                    s.Append("]]"); nq++;
                }
                s.Append("]]");
            }
            s.Append("\n]}\n");
            File.WriteAllText(a[0], s.ToString(), new UTF8Encoding(false));
            Console.WriteLine(np + " personnages, " + nq + " quetes ecrites, " + nt + " textes d'etape (" + skipped + " principales ou hors journal ecartees, " + nopos + " personnages sans position fixe) -> " + a[0]);
        }
        return 0;
    }

    // Nom français d'un donneur (2026-12-08). Dans l'ordre :
    //   1. noms.json (« <acteur>_Name » des textes du jeu) ;
    //   2. une seule clé de noms.json qui prolonge l'acteur (Npc_Road_002 -> Npc_Road_002_Road = Bongo) ;
    //   3. même acteur sans son dernier suffixe, en gardant au moins deux parties après « Npc_ »
    //      (Npc_Orchestra_M_P_Road -> Npc_Orchestra_M_P = Nambour, Npc_Orchestra_M_00_FairySiza -> Maëstro) ;
    //   4. même famille numérotée, si elle n'a qu'un nom (Npc_Rito_Postman_012 -> Npc_Rito_Postman_001 = Penn) ;
    //   5. renvoi des textes StaticMsg/Reference « <acteur sans Npc_>_After » (Npc_ZoraFencer -> ZoraFencer_After = Yona :
    //      son « _Name » du jeu n'est qu'une balise vers ce texte) ;
    //   6. quelques acteurs sans nom dans les textes, nommés d'après le texte du jeu qui les désigne (DEDUITS, en français :
    //      seulement pour la langue EUfr).
    static readonly Dictionary<string, string> DEDUITS = new Dictionary<string, string> {
        { "Npc_Gaman03", "Mécahn" },
        { "Npc_Gaman02", "Exkah" },
        { "Npc_Gaman01", "Bagodet" },
        { "Npc_Gerudo_Queen_Young", "Riju" },
        { "Npc_Tulin_Sage", "Tulin" },
    };
    static string NomDe(string actor, Dictionary<string, string> noms, Dictionary<string, string> fr) {
        string n, t;
        if (noms.TryGetValue(actor, out n) && n.Length > 0) return n;
        var ext = new HashSet<string>(); foreach (var kv in noms) if (kv.Key.StartsWith(actor + "_") && kv.Value.Length > 0) ext.Add(kv.Value);
        if (ext.Count == 1) foreach (string e in ext) return e;
        for (string p = actor; p.LastIndexOf('_') > 4; ) {
            p = p.Substring(0, p.LastIndexOf('_'));
            if (p.Substring(4).IndexOf('_') < 0) break;
            if (noms.TryGetValue(p, out n) && n.Length > 0) return n;
        }
        string b = actor.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (b.Length < actor.Length) {
            var fam = new HashSet<string>();
            foreach (var kv in noms) if (kv.Key.Length > b.Length && kv.Key.StartsWith(b) && kv.Value.Length > 0) { bool dig = true; foreach (char c in kv.Key.Substring(b.Length)) dig &= char.IsDigit(c); if (dig) fam.Add(kv.Value); }
            if (fam.Count == 1) foreach (string e in fam) return e;
        }
        if (fr.TryGetValue("StaticMsg/Reference:" + actor.Substring(4) + "_After", out t) && (t = Clean(t)).Length > 0) return t;
        return lang == "EUfr" && DEDUITS.TryGetValue(actor, out n) ? n : "";
    }
}
