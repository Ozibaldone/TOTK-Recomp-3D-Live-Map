// Exporte les reperes de la carte (lieux nommes, sanctuaires, tours, relais, puits, grottes, gouffres...)
//   reperes.exe <champ> <sortie.json> [langue, defaut EUfr] [surface | ciel | profondeurs] [stats]
//   ciel : champ MainField, seuls les reperes des iles celestes ; profondeurs : champ MinusField, altitudes + 1300 (repere des tuiles)
using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

public static class Reperes {
    class Mark { public string Loc, Kind, File; public float X, Y, Z; public List<string> More; }

    // Icône du jeu quand la catégorie ne suffit pas à la choisir (boutiques, temples) : 6e champ du repère.
    static string Icon(string k, string c, string loc) {
        string i = null;
        if (k == "shop") i = c == "ShopArmor" ? "shop-armor" : c == "ShopDye" ? "shop-dye" : c == "ShopInn" ? "shop-inn" : c == "ShopJewelry" ? "shop-jewelry" : "shop-general";
        else if (k == "dungeon") i = loc.EndsWith("HyruleCastle") ? "castle" : loc.EndsWith("Thunder") ? "temple-thunder" : loc.EndsWith("Water") ? "temple-water" : loc.EndsWith("Wind") ? "temple-wind"
            : loc.EndsWith("Fire") ? "temple-fire" : loc.EndsWith("Spirit") ? "temple-spirit" : "castle";
        return i == null ? ",0" : ",\"" + i + "\"";
    }
    // Détail d'un repère (contenu d'un générateur) : dernier champ, une liste de textes
    static string More(Mark m) {
        if (m.More == null || m.More.Count == 0) return "";
        List<string> q = new List<string>(); foreach (string s in m.More) q.Add("\"" + s.Replace("\"", "'") + "\"");
        return ",[" + string.Join(",", q.ToArray()) + "]";
    }

    // Hachage des noms de drapeaux du jeu (MurmurHash3 32 bits, graine 0) : le même que dans GameDataList et les sauvegardes
    public static uint Mm3(string s) {
        byte[] d = Encoding.UTF8.GetBytes(s); uint h = 0; int n = d.Length / 4;
        for (int i = 0; i < n; i++) { uint k = BitConverter.ToUInt32(d, i * 4); k *= 0xcc9e2d51; k = (k << 15) | (k >> 17); k *= 0x1b873593; h ^= k; h = (h << 13) | (h >> 19); h = h * 5 + 0xe6546b64; }
        uint t = 0; int r = d.Length & 3, o = n * 4;
        if (r == 3) t ^= (uint)d[o + 2] << 16; if (r >= 2) t ^= (uint)d[o + 1] << 8;
        if (r >= 1) { t ^= d[o]; t *= 0xcc9e2d51; t = (t << 15) | (t >> 17); t *= 0x1b873593; h ^= t; }
        h ^= (uint)d.Length; h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16; return h;
    }

    public static int Main(string[] a) {
        string field = a[0], outPath = a[1], lang = a.Length > 2 ? a[2] : "EUfr";
        bool stats = false; string carte = "surface";
        for (int i = 3; i < a.Length; i++) { if (a[i] == "stats") stats = true; else carte = a[i]; }
        float yOff = carte == "profondeurs" ? 1300 : 0;
        Zstd.Init(); Rom.LoadIndex();
        List<Mark> marks = new List<Mark>();
        Dictionary<string, string> cat = new Dictionary<string, string>(), names = new Dictionary<string, string>(), ovr = new Dictionary<string, string>(), actorNames = new Dictionary<string, string>();
        string boxName = "Générateur";
        HashSet<uint> flags = new HashSet<uint>(); HashSet<ulong> keys = new HashSet<ulong>();
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            foreach (string p in Rom.Index.Keys) {
                if (p.StartsWith("GameData/GameDataList.Product.") && p.EndsWith(".byml.zs")) {
                    // drapeaux de progression que le jeu connaît : sert à savoir quels repères ont un état « visité » ou « gemme obtenue »
                    foreach (KeyValuePair<string, object> kv in (BymlHash)((BymlHash)Byml.Parse(Zstd.Decompress(Rom.Read(fs, p))))["Data"])
                        foreach (object o in (List<object>)kv.Value) { object hv = ((BymlHash)o)["Hash"]; if (kv.Key == "Bool64bitKey") keys.Add(Convert.ToUInt64(hv)); else flags.Add(Convert.ToUInt32(hv)); }
                } else if (p.StartsWith("RSDB/Location.Product.")) {
                    foreach (object o in (List<object>)Byml.Parse(Zstd.Decompress(Rom.Read(fs, p)))) {
                        BymlHash h = (BymlHash)o; string id = Path.GetFileName((string)h["__RowId"]); id = id.Substring(0, id.IndexOf('.'));
                        cat[id] = h.ContainsKey("Category") ? (string)h["Category"] : "";
                        if (h.ContainsKey("OverrideIconType")) ovr[id] = (string)h["OverrideIconType"];
                    }
                } else if (p.StartsWith("Mals/" + lang + ".")) {
                    Dictionary<string, byte[]> files = Sarc.Files(Zstd.Decompress(Rom.Read(fs, p)));
                    names = Msbt.Parse(files["LocationMsg/Location.msbt"]);
                    // noms des artéfacts soneaux (contenu des générateurs) et titre de leur fiche sur la carte du jeu
                    foreach (KeyValuePair<string, byte[]> mf in files) {
                        if (mf.Key.StartsWith("ActorMsg/") && mf.Key.EndsWith(".msbt")) { foreach (KeyValuePair<string, string> kv in Msbt.Parse(mf.Value)) if (kv.Key.EndsWith("_Name") && kv.Key.Contains("_Capsule_")) actorNames[kv.Key.Substring(0, kv.Key.Length - 5)] = kv.Value.Trim(); }
                        else if (mf.Key == "LayoutMsg/AppMap_00.msbt") { string bn; if (Msbt.Parse(mf.Value).TryGetValue("Pa_RecycleBox_00-T_HeadlineR_00", out bn) && bn.Trim() != "") boxName = bn.Trim(); }
                    }
                }
            }
            Regex re = new Regex("^Banc/" + Regex.Escape(field) + "/" + (stats || carte != "surface" ? "" : "(?!Sky/)") + ".*[.]bcett[.]byml[.]zs$");
            foreach (string p in Rom.Index.Keys) {
                if (!re.IsMatch(p)) continue;
                BymlHash root = Byml.Parse(Zstd.Decompress(Rom.Read(fs, p))) as BymlHash;
                object ao; if (root == null || !root.TryGetValue("Actors", out ao)) continue;
                foreach (object o in (List<object>)ao) {
                    BymlHash h = (BymlHash)o; string g = (string)h["Gyaml"];
                    bool shrine = g.StartsWith("DgnObj_ZonauShrineEntrance_A_01");
                    // Korogus : les cachés (drapeau IsAppearKorok.<identifiant>) et ceux à emmener (KorokCarryProgress.<identifiant du gardien>)
                    bool korok = g == "Npc_HiddenKorokGround" || g == "Npc_HiddenKorokFly", carry = g == "KorokCarryProgressKeeper";
                    if (korok || carry) {
                        object hv, tv; if (!h.TryGetValue("Hash", out hv) || !h.TryGetValue("Translate", out tv)) continue;
                        List<object> kt = (List<object>)tv; Mark km = new Mark(); km.Kind = "Korok"; km.File = p;
                        km.Loc = (korok ? "IsAppearKorok." : "KorokCarryProgress.") + Convert.ToUInt64(hv).ToString(CultureInfo.InvariantCulture);
                        km.X = Convert.ToSingle(kt[0]); km.Y = Convert.ToSingle(kt[1]) + yOff; km.Z = Convert.ToSingle(kt[2]);
                        if (carte == "ciel" && !stats && km.Y < 850 && !p.Contains("/Sky/")) continue;
                        marks.Add(km); continue;
                    }
                    if (g != "LocationMarker" && g != "LocationArea" && g != "DeepHoleArea" && !shrine) continue;
                    object dyn, tr; string loc = null;
                    if (h.TryGetValue("Dynamic", out dyn)) {
                        BymlHash d = (BymlHash)dyn; object v;
                        if (d.TryGetValue("Location", out v)) loc = v as string;
                        if (shrine && d.TryGetValue("DungeonIndexStr", out v)) loc = v as string;
                    }
                    if (!h.TryGetValue("Translate", out tr)) continue;
                    List<object> t = (List<object>)tr;
                    Mark m = new Mark(); m.Loc = loc ?? ""; m.Kind = shrine ? "Shrine" : g; m.File = p;
                    m.X = Convert.ToSingle(t[0]); m.Y = Convert.ToSingle(t[1]) + yOff; m.Z = Convert.ToSingle(t[2]);
                    if (carte == "ciel" && !stats && m.Y < 850 && !p.Contains("/Sky/")) continue;
                    marks.Add(m);
                }
            }
            // Générateurs d'artéfacts soneaux : un fichier à part par champ (clé = identifiant de l'acteur, contenu, position)
            string rb = "Banc/" + field + "/RecycleBox/" + field + ".recyclebox.byml.zs";
            if (Rom.Index.ContainsKey(rb)) {
                BymlHash boxes = Byml.Parse(Zstd.Decompress(Rom.Read(fs, rb))) as BymlHash;
                if (boxes != null) foreach (KeyValuePair<string, object> kv in boxes) {
                    BymlHash b = (BymlHash)kv.Value; List<object> t = (List<object>)b["Trans"];
                    Mark m = new Mark(); m.Loc = "RecycleBox_" + kv.Key; m.Kind = "RecycleBox"; m.File = rb; m.More = new List<string>();
                    m.X = Convert.ToSingle(t[0]); m.Y = Convert.ToSingle(t[1]) + yOff; m.Z = Convert.ToSingle(t[2]);
                    if (carte == "ciel" ? m.Y < 850 : carte == "surface" && m.Y >= 850) continue;
                    object co; if (b.TryGetValue("Contents", out co)) foreach (object c in (List<object>)co) { string n; m.More.Add(actorNames.TryGetValue((string)c, out n) ? n : (string)c); }
                    marks.Add(m);
                }
            }
        }
        // Un repere par lieu : entree du sanctuaire > marqueur de carte > zone.
        string[] order = { "Shrine", "LocationMarker", "LocationArea", "RecycleBox", "Korok" };
        Dictionary<string, Mark> best = new Dictionary<string, Mark>();
        foreach (string kind in order) foreach (Mark m in marks) if (m.Kind == kind && m.Loc != "" && !best.ContainsKey(m.Loc)) best[m.Loc] = m;
        if (stats) {
            Dictionary<string, int> cc = new Dictionary<string, int>();
            foreach (KeyValuePair<string, Mark> kv in best) { string c0; cat.TryGetValue(kv.Key, out c0); string nm; c0 = (c0 ?? "(aucune)") + (names.TryGetValue(kv.Key, out nm) && nm.Trim() != "" ? "" : " sans nom") + (kv.Value.Y > 850 || kv.Value.File.Contains("/Sky/") ? " [ciel]" : ""); int n0; cc.TryGetValue(c0, out n0); cc[c0] = n0 + 1; }
            foreach (KeyValuePair<string, int> kv in cc) Console.WriteLine("  " + kv.Value + "\t" + kv.Key);
            Dictionary<string, int> gy = new Dictionary<string, int>();
            foreach (Mark m in marks) { string k0 = m.Kind + (m.Loc == "" ? " sans lieu" : ""); int n0; gy.TryGetValue(k0, out n0); gy[k0] = n0 + 1; }
            foreach (KeyValuePair<string, int> kv in gy) Console.WriteLine("  acteurs " + kv.Value + "\t" + kv.Key);
        }
        string[] cats = { "shrine", "tower", "stable", "city", "dungeon", "well", "cave", "chasm", "tear", "shop", "place1", "place2", "place3", "root", "gacha", "smelt", "battery", "korok" };
        List<string> rows = new List<string>(); int[] counts = new int[cats.Length], tracked = new int[cats.Length];
        List<string> locs = new List<string>(best.Keys); locs.Sort(StringComparer.Ordinal);
        foreach (string loc in locs) {
            Mark m = best[loc]; string c; cat.TryGetValue(loc, out c); c = c ?? ""; string ov; ovr.TryGetValue(loc, out ov);
            string k = m.Kind == "Korok" ? "korok" : m.Kind == "RecycleBox" ? "gacha" : ov == "SmeltShop" ? "smelt" : ov == "BatteryExchangeShop" ? "battery" : loc.StartsWith("DeepHole_") ? "chasm" : c == "Shrine" ? "shrine" : c == "Tower" ? "tower" : c == "Stable" ? "stable" : c == "City" ? "city" : c == "Dungeon" ? "dungeon"
                : c == "CaveEntranceWell" ? "well" : c.StartsWith("CaveEntrance") ? "cave" : c == "DragonTears" ? "tear" : c == "CheckPoint" ? "root" : c == "SkyArchipelago" ? "place1" : c.StartsWith("Shop") ? "shop"
                : c.StartsWith("SpotBig") ? "place1" : c.StartsWith("SpotMiddle") ? "place2" : c.StartsWith("SpotSmall") ? "place3" : null;
            if (k == null) continue;
            string name; if (k == "gacha") name = boxName; else if (k == "korok") name = loc.StartsWith("IsAppear") ? "Korogu" : "Korogu à emmener"; else if (!names.TryGetValue(loc, out name) || name.Trim() == "") { if (k != "tear") continue; name = "Géoglyphe"; }
            int ci = Array.IndexOf(cats, k); counts[ci]++;
            // état lisible dans la sauvegarde : 1 = drapeau « lieu visité », 2 = « gemme de la grotte obtenue », 4 = le repère porte lui-même le nom de son drapeau, 8 = clé 64 bits
            int fl = (flags.Contains(Mm3("IsVisitLocation." + loc)) ? 1 : 0) | (flags.Contains(Mm3("IsGetCaveMasterMedal." + loc)) ? 2 : 0) | (k == "korok" && flags.Contains(Mm3(loc)) ? 4 : 0);
            ulong key; if (k == "gacha" && ulong.TryParse(loc.Substring(loc.IndexOf('_') + 1), out key) && keys.Contains(key)) fl |= 8;
            if (fl != 0) tracked[ci]++;
            rows.Add("[" + ci + ",\"" + name.Trim().Replace("\n", " ").Replace("\"", "'") + "\"," + m.X.ToString("F1", CultureInfo.InvariantCulture) + "," + m.Y.ToString("F1", CultureInfo.InvariantCulture) + "," + m.Z.ToString("F1", CultureInfo.InvariantCulture) + Icon(k, c, loc) + ",\"" + loc + "\"," + fl + More(m) + "]");
        }
        File.WriteAllText(outPath, "{\"categories\":[\"" + string.Join("\",\"", cats) + "\"],\"marks\":[\n" + string.Join(",\n", rows.ToArray()) + "\n]}", new UTF8Encoding(false));
        for (int i = 0; i < cats.Length; i++) Console.WriteLine(cats[i] + "\t" + counts[i] + "\t" + tracked[i] + " suivis");
        Console.WriteLine("total\t" + rows.Count);
        return 0;
    }
}
