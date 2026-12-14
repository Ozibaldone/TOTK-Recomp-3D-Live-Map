// Progression de la partie : lit (sans jamais rien ecrire) la sauvegarde la plus recente du jeu.
// Compile avec serve.cs dans serveur.exe ; la carte interroge /partie.json?t=<derniere version recue>.
//
// Le jeu range ses sauvegardes dans <dossier du jeu>\profile\save\<compte>\slot_NN\progress.sav (une manuelle, cinq
// automatiques) ; la plus recente est lue. Format de progress.sav (jeu 1.4, verifie sur la liste GameDataList du jeu) :
//   0x00  u32 0x01020304, u32 version, u32 debut des donnees des tableaux
//   0x20  suite d'entrees de 8 octets { u32 hachage du nom du drapeau, u32 valeur ou adresse dans le fichier }
//         rangees par type ; une entree de hachage 0 ouvre la section suivante, sa valeur est le numero du type :
//         0 Bool, 1 BoolArray, 2 Int, 3 IntArray, 4 Float, 5 FloatArray, 6 Enum, 7 EnumArray, 8 Vector2, 9 Vector2Array,
//         10 Vector3, 11 Vector3Array...
//   hachage = MurmurHash3 32 bits (graine 0) du nom ; la valeur d'un Enum est le hachage du nom de sa valeur ;
//   un tableau = u32 nombre d'elements, puis les elements.
// Ce qui est renvoye : les hachages des Bool vrais (b), les Enum (e), les tampons et les balises poses sur la carte
// du jeu. C'est la page (reperes.js) qui sait quel drapeau va avec quel repere.
//
// Tampon() est la seule fonction qui ecrit : elle pose ou retire un tampon dans cette sauvegarde, a la demande de la
// page (POST /tampon), jamais d'elle-meme. Les tampons du jeu sont un tableau fixe de 300 cases (type, position, niveau) ;
// une case libre a le type Invalid. Seuls les octets de la case changent, apres copie du fichier dans work\sauvegardes\.
// Refuse si le jeu tourne : il garde la partie en memoire et reecrirait par-dessus.
using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Collections.Generic;
using System.Diagnostics;

public static class Partie {
    static readonly object verrou = new object();
    static string key = "", json = "";
    static long stamp;
    static string saved = "";        // derniere version de la sauvegarde deja copiee a l'abri (ou ecrite par nous)
    public static string Dossier;     // dossier des sauvegardes impose (essais) ; sinon celui du jeu

    // valeurs de MapData.IconData.StampData.Type, .Layer et MapPinData.Type, dans l'ordre du jeu (indice 0 = emplacement vide)
    internal static readonly uint[] STAMP = { 2117934662, 3003144307, 2668462369, 176638454, 1472007289, 3333041785, 1431376425, 183361113, 807932029, 1370537680, 2157122062 };
    internal static readonly uint[] LAYER = { 2970115128, 613744949, 4028849549 };      // Sky, Ground, Underground
    internal static readonly uint[] PIN = { 2117934662, 1847234945, 3801160378, 3225380472, 2090560987, 2131419734, 23488817 };
    internal const uint STAMP_TYPE = 0x14d7f4c4, STAMP_POS = 0xf24fc2e7, STAMP_LAYER = 0xd2025694, PIN_TYPE = 0x1b62aa42, PIN_POS = 0x5f93e70f, KEYS = 0xa3db7114;

    static string Newest(string root) {
        string dir = Dossier ?? Path.Combine(Chemins.Jeu, @"profile\save");
        if (!Directory.Exists(dir)) return null;
        string best = null; DateTime when = DateTime.MinValue;
        foreach (string acc in Directory.GetDirectories(dir))
            foreach (string slot in Directory.GetDirectories(acc, "slot_*")) {
                string f = Path.Combine(slot, "progress.sav");
                if (!File.Exists(f)) continue;
                DateTime t = File.GetLastWriteTimeUtc(f);
                if (t > when) { when = t; best = f; }
            }
        return best;
    }

    static uint U32(byte[] d, long o) { return o >= 0 && o + 4 <= d.Length ? BitConverter.ToUInt32(d, (int)o) : 0; }
    static float F32(byte[] d, long o) { return o >= 0 && o + 4 <= d.Length ? BitConverter.ToSingle(d, (int)o) : 0; }
    static bool Sane(float v) { return !float.IsNaN(v) && Math.Abs(v) < 20000; }

    // root : dossier du site (…\carte-3d\site\) ; since : version que la page a deja (rien de neuf -> reponse courte)
    // une partie est chargee dans le jeu en cours (Link existe)
    static bool EnJeu() { try { return Suivi.Json().Contains("\"link\":true"); } catch (Exception) { return false; } }

    public static string Json(string root, string since) {
        lock (hverrou) Charger(root);
        // jeu lance : la partie est lue en direct dans sa memoire (direct.cs) ; sinon, dans la sauvegarde
        if (Dossier == null) { string d = Direct.Json(since, EnJeu()); if (d != null) return d; }
        lock (verrou) {
            string file;
            try { file = Newest(root); } catch (Exception) { file = null; }
            if (file == null) return "{\"ok\":false}";
            FileInfo fi = new FileInfo(file);
            string k = file + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
            if (k != key) {
                byte[] d;
                try {
                    using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                        d = new byte[fs.Length]; int got = 0, n;
                        while (got < d.Length && (n = fs.Read(d, got, d.Length - got)) > 0) got += n;
                        if (got != d.Length) return json.Length > 0 ? json : "{\"ok\":false}";
                    }
                } catch (Exception) { return json.Length > 0 ? json : "{\"ok\":false}"; }      // le jeu est en train de l'ecrire : on garde la lecture precedente
                string j = Parse(d, file, fi.LastWriteTimeUtc);
                if (j == null) return json.Length > 0 ? json : "{\"ok\":false}";
                key = k; json = j;
            }
            if (since == stamp.ToString(CultureInfo.InvariantCulture)) return "{\"ok\":true,\"meme\":true,\"t\":" + stamp + "}";
            return json;
        }
    }

    static string Parse(byte[] d, string file, DateTime when) {
        if (d.Length < 0x40 || U32(d, 0) != 0x01020304) return null;
        long data = U32(d, 8);
        if (data < 0x28 || data > d.Length) return null;
        CultureInfo ci = CultureInfo.InvariantCulture;
        StringBuilder b = new StringBuilder(), e = new StringBuilder();
        Dictionary<uint, uint> at = new Dictionary<uint, uint>();
        uint section = 0; int bools = 0;
        for (long o = 0x20; o + 8 <= data; o += 8) {
            uint h = U32(d, o), v = U32(d, o + 4);
            if (h == 0) { section = v; continue; }
            if (h == KEYS) break;
            if (section == 0) { bools++; if (v != 0) b.Append(b.Length > 0 ? "," : "").Append(h.ToString(ci)); }
            else if (section == 6) e.Append(e.Length > 0 ? "," : "").Append('[').Append(h.ToString(ci)).Append(',').Append(v.ToString(ci)).Append(']');
            else if (h == STAMP_TYPE || h == STAMP_POS || h == STAMP_LAYER || h == PIN_TYPE || h == PIN_POS) at[h] = v;
        }
        if (bools < 1000) return null;      // pas une sauvegarde de progression lisible
        // tampons : type, position a plat (x, z), niveau ; balises : couleur, position (x, altitude, z)
        StringBuilder st = new StringBuilder(), pn = new StringBuilder();
        uint a, p, l;
        if (at.TryGetValue(STAMP_TYPE, out a) && at.TryGetValue(STAMP_POS, out p) && at.TryGetValue(STAMP_LAYER, out l)) {
            uint n = Math.Min(U32(d, a), Math.Min(U32(d, p), U32(d, l)));
            for (uint i = 0; i < n && i < 4096; i++) {
                int type = Array.IndexOf(STAMP, U32(d, a + 4 + i * 4)), lay = Array.IndexOf(LAYER, U32(d, l + 4 + i * 4));
                float x = F32(d, p + 4 + i * 8), z = F32(d, p + 8 + i * 8);
                if (type < 1 || !Sane(x) || !Sane(z)) continue;
                st.Append(st.Length > 0 ? "," : "").Append('[').Append(type).Append(',').Append(x.ToString("F1", ci)).Append(',').Append(z.ToString("F1", ci)).Append(',').Append(lay < 0 ? 1 : lay).Append(',').Append(i).Append(Haut(x, z, lay < 0 ? 1 : lay)).Append(']');
            }
        }
        if (at.TryGetValue(PIN_TYPE, out a) && at.TryGetValue(PIN_POS, out p)) {
            uint n = Math.Min(U32(d, a), U32(d, p));
            for (uint i = 0; i < n && i < 4096; i++) {
                int type = Array.IndexOf(PIN, U32(d, a + 4 + i * 4));
                float x = F32(d, p + 4 + i * 12), y = F32(d, p + 8 + i * 12), z = F32(d, p + 12 + i * 12);
                if (type < 1 || !Sane(x) || !Sane(y) || !Sane(z)) continue;
                pn.Append(pn.Length > 0 ? "," : "").Append('[').Append(type).Append(',').Append(x.ToString("F1", ci)).Append(',').Append(y.ToString("F1", ci)).Append(',').Append(z.ToString("F1", ci)).Append(',').Append(i).Append(']');
            }
        }
        stamp = when.Ticks / 10000L;
        return "{\"ok\":true,\"t\":" + stamp + ",\"date\":\"" + when.ToString("yyyy-MM-ddTHH:mm:ssZ", ci) + "\",\"slot\":\"" + Path.GetFileName(Path.GetDirectoryName(file))
            + "\",\"b\":[" + b + "],\"e\":[" + e + "],\"tampons\":[" + st + "],\"balises\":[" + pn + "]}";
    }
    // Adresses des trois tableaux des tampons dans une sauvegarde lue en entier ; n = nombre de cases.
    static bool Cases(byte[] d, out uint a, out uint p, out uint l, out uint n) {
        a = p = l = n = 0;
        if (d.Length < 0x40 || U32(d, 0) != 0x01020304) return false;
        long data = U32(d, 8);
        if (data < 0x28 || data > d.Length) return false;
        for (long o = 0x20; o + 8 <= data; o += 8) {
            uint h = U32(d, o), v = U32(d, o + 4);
            if (h == KEYS) break;
            if (h == STAMP_TYPE) a = v; else if (h == STAMP_POS) p = v; else if (h == STAMP_LAYER) l = v;
        }
        if (a == 0 || p == 0 || l == 0) return false;
        n = Math.Min(U32(d, a), Math.Min(U32(d, p), U32(d, l)));
        return n > 0 && n <= 4096 && a + 4 + n * 4L <= d.Length && p + 4 + n * 8L <= d.Length && l + 4 + n * 4L <= d.Length;
    }

    // ───── dragons ─────
    // Position et direction de chaque dragon : drapeaux Vector3 Dragon_Fire_Pos / _Dir, Dragon_Ice_, Dragon_Electric_ et,
    // pour le dragon blanc, Dragon_Light_Dir et un drapeau de position dont le nom n'est pas connu (hachage 0x0a5af3ab,
    // reconnu parce qu'il avance le long du rail du dragon blanc dans la direction Dragon_Light_Dir).
    internal static readonly string[] DRAGON = { "Enemy_Dragon_Fire", "Enemy_Dragon_Ice", "Enemy_Dragon_Electric", "Enemy_Dragon_Light_001" };
    internal static readonly uint[] DRAGON_POS = { 0x15f90c21, 0xf7acde09, 0x46172e30, 0x0a5af3ab }, DRAGON_DIR = { 0x7996892f, 0xfebfd4dd, 0x5b2cbfa9, 0xdc9a941c };
    static string dragonKey = "", dragonJson = "{\"ok\":false,\"d\":[]}";

    // un dragon pour la reponse : ["nom interne", x, altitude, z, dx, dy, dz] ; null si sa position n'est pas posee
    internal static string Dragon(int k, float[] f, CultureInfo ci) {
        for (int c = 0; c < 6; c++) if (!Sane(f[c])) return null;
        if (Math.Abs(f[0]) < 0.01f && Math.Abs(f[1]) < 0.01f && Math.Abs(f[2]) < 0.01f) return null;
        return "[\"" + DRAGON[k] + "\"," + f[0].ToString("F1", ci) + "," + f[1].ToString("F1", ci) + "," + f[2].ToString("F1", ci) + ","
            + f[3].ToString("F3", ci) + "," + f[4].ToString("F3", ci) + "," + f[5].ToString("F3", ci) + "]";
    }

    // Les dragons : en direct dans le jeu quand une partie y est chargee, sinon tels que la derniere sauvegarde les a laisses.
    public static string Dragons(string root) {
        if (Dossier == null && EnJeu()) { string d = Direct.Dragons(); if (d != null) return d; }
        lock (verrou) {
            string file;
            try { file = Newest(root); } catch (Exception) { file = null; }
            if (file == null) return "{\"ok\":false,\"d\":[]}";
            FileInfo fi = new FileInfo(file);
            string k = file + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
            if (k == dragonKey) return dragonJson;
            byte[] d;
            try {
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                    d = new byte[fs.Length]; int got = 0, n;
                    while (got < d.Length && (n = fs.Read(d, got, d.Length - got)) > 0) got += n;
                    if (got != d.Length) return dragonJson;
                }
            } catch (Exception) { return dragonJson; }      // le jeu est en train de l'ecrire : on garde la lecture precedente
            if (d.Length < 0x40 || U32(d, 0) != 0x01020304) return dragonJson;
            long data = U32(d, 8);
            if (data < 0x28 || data > d.Length) return dragonJson;
            Dictionary<uint, uint> at = new Dictionary<uint, uint>();
            uint section = 0;
            for (long o = 0x20; o + 8 <= data; o += 8) {
                uint h = U32(d, o), v = U32(d, o + 4);
                if (h == 0) { section = v; continue; }
                if (h == KEYS) break;
                if (section == 10) at[h] = v;
            }
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder s = new StringBuilder("{\"ok\":true,\"direct\":false,\"date\":\"" + fi.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", ci) + "\",\"d\":[");
            int count = 0;
            for (int i = 0; i < DRAGON.Length; i++) {
                uint p, q; if (!at.TryGetValue(DRAGON_POS[i], out p) || p + 12L > d.Length) continue;
                bool dir = at.TryGetValue(DRAGON_DIR[i], out q) && q + 12L <= d.Length;
                float[] f = new float[6];
                for (int c = 0; c < 3; c++) { f[c] = F32(d, p + c * 4); f[3 + c] = dir ? F32(d, q + c * 4) : 0; }
                string one = Dragon(i, f, ci); if (one == null) continue;
                s.Append(count++ > 0 ? "," : "").Append(one);
            }
            dragonKey = k; dragonJson = s.Append("]}").ToString();
            return dragonJson;
        }
    }

    static string Non(string raison) { return "{\"ok\":false,\"raison\":\"" + raison + "\"}"; }

    // Pose (op « poser » : type 1-10, x, z, niveau 0 ciel / 1 surface / 2 Profondeurs) ou retire (op « retirer » : case i,
    // dont x et z doivent encore etre ceux que la page a vus) un tampon dans la sauvegarde la plus recente.
    // y : altitude du point clique sur la carte (NaN : inconnue), retenue a part (voir « hauteur des tampons »)
    public static string Tampon(string root, string op, int type, float x, float z, int niveau, int i, float y) {
        string rep = Poser(root, op, type, x, z, niveau, i);
        if (rep.Contains("\"ok\":true")) {
            if (op == "poser") Retenir(root, x, z, niveau, y); else Retenir(root, x, z, -1, float.NaN);
            lock (verrou) key = "";      // la reponse gardee de partie.json ne porte pas encore cette hauteur
        }
        return rep;
    }

    // ───── hauteur des tampons poses depuis la carte ─────
    // Le jeu ne garde d'un tampon que sa position a plat et son niveau (Ciel, Surface, Profondeurs). Pour qu'un tampon
    // pose depuis la carte y reste a la hauteur du point clique (dans une grotte, sur un toit, sous une ile), cette
    // hauteur est notee ici, hors du jeu : work\tampons-hauteurs.txt, une ligne « x z niveau altitude » par tampon.
    static readonly object hverrou = new object();
    static Dictionary<string, float> hauteurs;
    static string hautFile;
    static string Cle(float x, float z, int niveau) { CultureInfo ci = CultureInfo.InvariantCulture; return x.ToString("F1", ci) + " " + z.ToString("F1", ci) + " " + niveau; }
    static void Charger(string root) {
        if (hauteurs != null) return;
        hauteurs = new Dictionary<string, float>();
        hautFile = Dossier != null ? Path.Combine(Dossier, "tampons-hauteurs.txt") : Path.Combine(Chemins.Work, "tampons-hauteurs.txt");
        try {
            if (File.Exists(hautFile)) foreach (string line in File.ReadAllLines(hautFile)) {
                int cut = line.LastIndexOf(' '); float v;
                if (cut > 0 && float.TryParse(line.Substring(cut + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && Sane(v)) hauteurs[line.Substring(0, cut)] = v;
            }
        } catch (Exception) { }
    }
    // note la hauteur du tampon pose (niveau 0 a 2), ou oublie celle du tampon retire (niveau -1 : quel que soit son niveau)
    static void Retenir(string root, float x, float z, int niveau, float y) {
        lock (hverrou) {
            Charger(root);
            bool changed = false;
            for (int l = 0; l < 3; l++) if (niveau < 0 || l == niveau) changed |= hauteurs.Remove(Cle(x, z, l));
            if (niveau >= 0 && !float.IsNaN(y) && Sane(y)) { hauteurs[Cle(x, z, niveau)] = y; changed = true; }
            if (!changed) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(hautFile));
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, float> e in hauteurs) lines.Add(e.Key + " " + e.Value.ToString("F1", CultureInfo.InvariantCulture));
                File.WriteAllLines(hautFile, lines.ToArray());
            } catch (Exception) { }
        }
    }
    // « ,altitude » a ajouter a un tampon de la reponse, ou rien si sa hauteur n'a pas ete retenue
    internal static string Haut(float x, float z, int niveau) {
        lock (hverrou) {
            float y;
            if (hauteurs == null || !hauteurs.TryGetValue(Cle(x, z, niveau), out y)) return "";
            return "," + y.ToString("F1", CultureInfo.InvariantCulture);
        }
    }

    static string Poser(string root, string op, int type, float x, float z, int niveau, int i) {
        lock (verrou) {
            try {
                // jeu lance : il garde la partie en memoire et recrirait la sauvegarde par-dessus, on ecrit donc chez lui (direct.cs)
                if (Dossier == null && Process.GetProcessesByName("totk").Length > 0) return Direct.Tampon(op, type, x, z, niveau, i, EnJeu());
                string file = Newest(root);
                if (file == null) return Non("sauvegarde");
                byte[] d = File.ReadAllBytes(file);
                uint a, p, l, n;
                if (!Cases(d, out a, out p, out l, out n)) return Non("format");
                List<KeyValuePair<long, byte[]>> ecrit = new List<KeyValuePair<long, byte[]>>();
                if (op == "poser") {
                    if (type < 1 || type >= STAMP.Length || niveau < 0 || niveau > 2 || float.IsNaN(x) || float.IsNaN(z) || Math.Abs(x) > 6000 || Math.Abs(z) > 5000) return Non("demande");
                    i = -1;
                    for (uint k = 0; k < n; k++) if (U32(d, a + 4 + k * 4) == STAMP[0]) { i = (int)k; break; }
                    if (i < 0) return Non("plein");
                    byte[] pos = new byte[8]; BitConverter.GetBytes(x).CopyTo(pos, 0); BitConverter.GetBytes(z).CopyTo(pos, 4);
                    // la position et le niveau d'abord, le type en dernier : une case n'existe pour le jeu que par son type
                    ecrit.Add(new KeyValuePair<long, byte[]>(p + 4 + i * 8L, pos));
                    ecrit.Add(new KeyValuePair<long, byte[]>(l + 4 + i * 4L, BitConverter.GetBytes(LAYER[niveau])));
                    ecrit.Add(new KeyValuePair<long, byte[]>(a + 4 + i * 4L, BitConverter.GetBytes(STAMP[type])));
                } else if (op == "retirer") {
                    if (i < 0 || i >= n) return Non("demande");
                    if (U32(d, a + 4 + i * 4L) == STAMP[0] || Math.Abs(F32(d, p + 4 + i * 8L) - x) > 0.2f || Math.Abs(F32(d, p + 8 + i * 8L) - z) > 0.2f) return Non("change");
                    ecrit.Add(new KeyValuePair<long, byte[]>(a + 4 + i * 4L, BitConverter.GetBytes(STAMP[0])));
                } else return Non("demande");
                // copie a l'abri de chaque version de la sauvegarde que nous n'avons pas ecrite nous-memes
                FileInfo fi = new FileInfo(file);
                string k0 = file + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
                if (k0 != saved) {
                    string abri = Path.Combine(Chemins.Work, "sauvegardes");
                    Directory.CreateDirectory(abri);
                    File.Copy(file, Path.Combine(abri, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Path.GetFileName(Path.GetDirectoryName(file)) + "-progress.sav"), true);
                    string[] old = Directory.GetFiles(abri, "*-progress.sav"); Array.Sort(old, StringComparer.Ordinal);
                    for (int q = 0; q < old.Length - 40; q++) File.Delete(old[q]);      // les 40 dernieres copies suffisent
                }
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) {
                    if (fs.Length != d.Length) return Non("change");
                    foreach (KeyValuePair<long, byte[]> w in ecrit) { fs.Seek(w.Key, SeekOrigin.Begin); fs.Write(w.Value, 0, w.Value.Length); }
                    fs.Flush(true);
                }
                fi.Refresh();
                saved = file + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
                key = "";      // la prochaine lecture repart du fichier
                return "{\"ok\":true,\"i\":" + i + ",\"slot\":\"" + Path.GetFileName(Path.GetDirectoryName(file)) + "\"}";
            } catch (Exception) { return Non("ecriture"); }
        }
    }

    // ───── balises (colonnes de lumiere de la longue-vue) ─────
    // MapPinData.Type (EnumArray) et MapPinData.Pos (Vector3Array) : 6 cases dans le jeu 1.4 (sa limite) ; case libre = type
    // Invalid (PIN[0]). Meme regles que les tampons : jeu lance -> sa memoire (Direct.Balise) ; sinon la sauvegarde la plus
    // recente, apres copie dans work\sauvegardes, en ne changeant que les octets de la case, et seulement si toutes les cases
    // lues ont la forme attendue.
    static bool PinCases(byte[] d, out uint a, out uint p, out uint n) {
        a = p = n = 0;
        if (d.Length < 0x40 || U32(d, 0) != 0x01020304) return false;
        long data = U32(d, 8);
        if (data < 0x28 || data > d.Length) return false;
        for (long o = 0x20; o + 8 <= data; o += 8) {
            uint h = U32(d, o), v = U32(d, o + 4);
            if (h == KEYS) break;
            if (h == PIN_TYPE) a = v; else if (h == PIN_POS) p = v;
        }
        if (a == 0 || p == 0) return false;
        n = U32(d, a);
        if (n < 1 || n > 64 || U32(d, p) != n || a + 4 + n * 4L > d.Length || p + 4 + n * 12L > d.Length) return false;
        for (uint k = 0; k < n; k++) if (Array.IndexOf(PIN, U32(d, a + 4 + k * 4)) < 0) return false;
        return true;
    }

    // op « poser » : type 1-6 (rouge, bleue, jaune, verte, violette, bleu clair), x, y (altitude), z ; op « retirer » : case i,
    // dont x et z doivent encore etre ceux que la page a vus
    public static string Balise(string root, string op, int type, float x, float y, float z, int i) {
        lock (verrou) {
            try {
                if (Dossier == null && Process.GetProcessesByName("totk").Length > 0) return Direct.Balise(op, type, x, y, z, i, EnJeu());
                string file = Newest(root);
                if (file == null) return Non("sauvegarde");
                byte[] d = File.ReadAllBytes(file);
                uint a, p, n;
                if (!PinCases(d, out a, out p, out n)) return Non("format");
                List<KeyValuePair<long, byte[]>> ecrit = new List<KeyValuePair<long, byte[]>>();
                if (op == "poser") {
                    if (type < 1 || type >= PIN.Length || !Sane(x) || !Sane(y) || !Sane(z) || Math.Abs(x) > 6000 || Math.Abs(z) > 5000) return Non("demande");
                    i = -1;
                    for (uint k = 0; k < n; k++) if (U32(d, a + 4 + k * 4) == PIN[0]) { i = (int)k; break; }
                    if (i < 0) return Non("plein");
                    byte[] pos = new byte[12]; BitConverter.GetBytes(x).CopyTo(pos, 0); BitConverter.GetBytes(y).CopyTo(pos, 4); BitConverter.GetBytes(z).CopyTo(pos, 8);
                    ecrit.Add(new KeyValuePair<long, byte[]>(p + 4 + i * 12L, pos));      // la position d'abord, le type en dernier
                    ecrit.Add(new KeyValuePair<long, byte[]>(a + 4 + i * 4L, BitConverter.GetBytes(PIN[type])));
                } else if (op == "retirer") {
                    if (i < 0 || i >= n) return Non("demande");
                    if (U32(d, a + 4 + i * 4L) == PIN[0] || Math.Abs(F32(d, p + 4 + i * 12L) - x) > 0.2f || Math.Abs(F32(d, p + 12 + i * 12L) - z) > 0.2f) return Non("change");
                    ecrit.Add(new KeyValuePair<long, byte[]>(a + 4 + i * 4L, BitConverter.GetBytes(PIN[0])));
                } else return Non("demande");
                FileInfo fi = new FileInfo(file);
                string k0 = file + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
                if (k0 != saved) {
                    string abri = Path.Combine(Chemins.Work, "sauvegardes");
                    Directory.CreateDirectory(abri);
                    File.Copy(file, Path.Combine(abri, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Path.GetFileName(Path.GetDirectoryName(file)) + "-progress.sav"), true);
                    string[] old = Directory.GetFiles(abri, "*-progress.sav"); Array.Sort(old, StringComparer.Ordinal);
                    for (int q = 0; q < old.Length - 40; q++) File.Delete(old[q]);
                }
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) {
                    if (fs.Length != d.Length) return Non("change");
                    foreach (KeyValuePair<long, byte[]> w in ecrit) { fs.Seek(w.Key, SeekOrigin.Begin); fs.Write(w.Value, 0, w.Value.Length); }
                    fs.Flush(true);
                }
                // relecture
                byte[] back = File.ReadAllBytes(file);
                if (U32(back, a + 4 + i * 4L) != (op == "poser" ? PIN[type] : PIN[0])) return Non("ecriture");
                fi.Refresh();
                saved = file + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
                key = "";
                return "{\"ok\":true,\"i\":" + i + ",\"slot\":\"" + Path.GetFileName(Path.GetDirectoryName(file)) + "\"}";
            } catch (Exception) { return Non("ecriture"); }
        }
    }
}
