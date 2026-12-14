// Suivi de Link en direct : lit (sans jamais rien ecrire) la position du joueur dans la memoire de totk.exe.
// Compile avec serve.cs dans serveur.exe ; la carte interroge /suivi.json.
//
// Le chemin suivi est celui que le jeu emploie lui-meme pour ecrire « the player at ... » dans son journal
// (fonction lue dans totk.exe, version 1.4.3 du jeu) :
//   p0 = [main + 0x3add238]         main est charge a l'adresse fixe 0x7000000000 (logs\totk.log : « loaded main at »)
//   p1 = [p0 + 0x1e8]               nombre de listes en p1 + 0x50 (14 a 256)
//   p2 = [p1 + 0x58]  p3 = [p2 + 0x68]
//   nombre d'acteurs en p3 + 0x20 (1 a 64), tableau p4 = [p3 + 0x28], un element tous les 0x70 a partir de p4 + 8
//   acteur = [[element] + 0x40]     son nom est la chaine pointee en acteur + 0x218 ; on cherche « Player »
//   position (x, altitude, z) en acteur + 0x2b4, matrice d'orientation 3 x 3 juste apres, en acteur + 0x2c0
using System;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;

public static class Suivi {
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr len, out IntPtr read);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    const long MAIN = 0x7000000000;
    // la meme liste a une autre place selon la version du jeu : 1.4.3, puis les deux autres que connait totk.exe
    static readonly long[] ROOTS = { MAIN + 0x3add238, MAIN + 0x3add238 + 0xc4b300, MAIN + 0x3add238 + 0xb53830 };
    static readonly object verrou = new object();
    static readonly byte[] buf = new byte[48];
    static IntPtr h = IntPtr.Zero;
    static long actor, camera, lookAt;
    static readonly byte[] PLAYER = { (byte)'P', (byte)'l', (byte)'a', (byte)'y', (byte)'e', (byte)'r', 0 };
    static readonly byte[] CAMERA = System.Text.Encoding.ASCII.GetBytes("PlayerCamera\0");

    static bool Read(long addr, int n) {
        IntPtr got;
        return addr > 0x10000 && ReadProcessMemory(h, (IntPtr)addr, buf, (IntPtr)n, out got) && (int)got == n;
    }
    static long Ptr(long addr) { return Read(addr, 8) ? BitConverter.ToInt64(buf, 0) : 0; }
    static int Int(long addr) { return Read(addr, 4) ? BitConverter.ToInt32(buf, 0) : 0; }
    static bool Is(long a, byte[] who) {
        long name = Ptr(a + 0x218);
        if (name == 0 || !Read(name, who.Length)) return false;
        for (int i = 0; i < who.Length; i++) if (buf[i] != who[i]) return false;
        return true;
    }
    static long Find(byte[] who) {
        foreach (long root in ROOTS) {
            long p1 = Ptr(Ptr(root) + 0x1e8); if (p1 == 0) continue;
            int n = Int(p1 + 0x50); if (n < 14 || n > 256) continue;
            long p3 = Ptr(Ptr(p1 + 0x58) + 0x68); if (p3 == 0) continue;
            int m = Int(p3 + 0x20); if (m < 1 || m > 64) continue;
            long p4 = Ptr(p3 + 0x28); if (p4 == 0) continue;
            for (int i = 0; i < m; i++) {
                long a = Ptr(Ptr(p4 + 8 + i * 0x70) + 0x40);
                if (a != 0 && Is(a, who)) return a;
            }
        }
        return 0;
    }

    static bool Attached() {
        uint code;
        if (h != IntPtr.Zero && !(GetExitCodeProcess(h, out code) && code == 259)) { CloseHandle(h); h = IntPtr.Zero; actor = 0; camera = 0; }
        long now = Stopwatch.GetTimestamp();
        if (h == IntPtr.Zero && now >= lookAt) {      // le jeu n'est cherche qu'une fois par seconde
            lookAt = now + Stopwatch.Frequency;
            Process[] ps = Process.GetProcessesByName("totk");
            if (ps.Length > 0) h = OpenProcess(0x1010, false, ps[0].Id);      // lecture de la memoire et rien d'autre
            foreach (Process p in ps) p.Dispose();
        }
        return h != IntPtr.Zero;
    }

    // ───── toutes les entites du jeu ─────
    // La table de tous les acteurs en vie : leur nombre en main + 0x3ad6db0, l'adresse du tableau juste apres (+8) ; un element tous les 0x60 octets, l'acteur en +0x40, son numero (unique tant qu'il vit) en +0x48.
    // Trouvee avec « sonde.exe tableau » : la seule table ou les pointeurs vers les acteurs connus se suivent a pas regulier.
    const long TABLE = MAIN + 0x3ad6db0;
    // Une arme ou un materiau est « porte » s'il est a moins de HELD m (a plat) de Link ou d'un ennemi ; HELD_UP : la marge
    // en hauteur, plus large, car la position d'un acteur est a ses pieds et l'arme est dans son dos ou dans sa main.
    const float HELD = 2f, HELD_UP = 3f;
    class Known { public long Id; public string Name; public char Cat; }
    static Dictionary<long, Known> known = new Dictionary<long, Known>();
    static byte[] table = new byte[0];

    // Fruits et fleurs a effet (fleur bombe, champi fumigene, fleur de confusion...) : leur nom interne n'a pas de prefixe.
    // Sur pied, deux d'entre eux portent un autre nom (dont une faute du jeu) : Plain() les ramene au nom de l'objet.
    static readonly string[] FRUITS = { "BombFruit", "ConfusionFruit", "ElectricalFruit", "FireFruit", "IceFruit", "LightFruit", "SmokeFruit", "WaterFruit",
        "LightBall_Small", "LightBall_Large" };      // graines lumos : sur leur plante l'acteur s'appelle LightBallBud_Small / _Large
    static string Plain(string n) {
        return n == "SmokeFuit_Static" ? "SmokeFruit" : n == "ConfusionFruit_Static" ? "ConfusionFruit"
            : n == "LightBallBud_Small" ? "LightBall_Small" : n == "LightBallBud_Large" ? "LightBall_Large" : n;
    }
    // Nom interne d'un acteur ; vide s'il n'est pas lisible
    static string NameOf(long a) {
        long name = Ptr(a + 0x218);
        if (name == 0 || !Read(name, 48)) return "";
        int len = Array.IndexOf(buf, (byte)0, 0, 48); if (len <= 0) return "";
        for (int c = 0; c < len; c++) if (buf[c] < 0x21 || buf[c] > 0x7e || buf[c] == '"' || buf[c] == 0x5c) return "";
        return Encoding.ASCII.GetString(buf, 0, len);
    }
    // Diagnostic (acteurs.json) : tous les noms d'acteurs en vie et leur nombre, pour voir ce que Classify ecarte.
    public static string Acteurs() {
        lock (verrou) {
            if (!Attached()) return "{\"jeu\":false,\"a\":{}}";
            int count = Int(TABLE); long arr = Ptr(TABLE + 8);
            if (count < 1 || count > 16384 || arr == 0) return "{\"jeu\":true,\"a\":{}}";
            byte[] t = new byte[count * 0x60]; IntPtr got;
            if (!ReadProcessMemory(h, (IntPtr)arr, t, (IntPtr)t.Length, out got) || (int)got != t.Length) return "{\"jeu\":true,\"a\":{}}";
            SortedDictionary<string, int> all = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++) {
                long a = BitConverter.ToInt64(t, i * 0x60 + 0x40);
                if (a < 0x10000) continue;
                string n = NameOf(a); if (n.Length == 0) continue;
                int c; all.TryGetValue(n, out c); all[n] = c + 1;
            }
            StringBuilder s = new StringBuilder("{\"jeu\":true,\"a\":{"); bool first = true;
            foreach (KeyValuePair<string, int> e in all) { s.Append(first ? "" : ",").Append('"').Append(e.Key).Append("\":").Append(e.Value); first = false; }
            // « pre » : fiches de pre-acteur actives autour de Link (dessinees sans vrai acteur), pas ramassees
            SortedDictionary<string, int> pre = new SortedDictionary<string, int>(StringComparer.Ordinal); PreScan(pre);
            s.Append("},\"pre\":{"); first = true;
            foreach (KeyValuePair<string, int> e in pre) { s.Append(first ? "" : ",").Append('"').Append(e.Key).Append("\":").Append(e.Value); first = false; }
            return s.Append("}}").ToString();
        }
    }

    // ───── pre-acteurs : les esprits des Profondeurs ─────
    // Un esprit (MinusRupee_00 / _01 / _02) n'est presque jamais un acteur de la table ci-dessus : son acteur demande le
    // « PreActorRenderer » (PreActorSetting de son pack), le jeu le dessine donc a partir d'une simple fiche de placement
    // et ne cree le vrai acteur qu'au moment ou Link arrive dessus. Les fiches sont lues ici :
    //   objet = [main + 0x3ad74b8] ; nombre de reserves en objet + 0xa8, leur tableau en [objet + 0xb0], des en-tetes
    //   a pas irregulier : capacite (8 octets), adresse des fiches, nombre de fiches en +0x10 (repete en +0x14), puis en
    //   +0x20 et +0x28 l'adresse de ce meme +0x20 (liste vide) : c'est a cela qu'on reconnait un en-tete. Une reserve par
    //   carre de carte charge (4 autour de Link) ; un nombre a 0 = reserve liberee, ses fiches sont perimees.
    //   fiche (0x100 octets) : +0x14 drapeaux (bit 0x1000 = dans la zone active autour de Link, vue jusqu'a 730 m) ;
    //   +0x18 -> descripteur, nom interne en descripteur + 0x14 ; +0x40 position ; +0x88 identifiant de placement
    //   (le « Hash » des fichiers Banc/MinusField) ; +0x98 etat : 0x2850 au repos, 0x3850 dessine (moins de 220 m),
    //   0x4008b050 vrai acteur cree, 0x8b2d1 / 0x8b251 ramasse (bit 1 ; deduit des grappes videes sur le chemin de
    //   Link, encore marquees a 490 m de lui, pas d'un ramassage vu en direct). Chaque placement du romfs a sa fiche,
    //   ramasse ou non (150 sur 150 a moins de 400 m de Link).
    // Trouve le 2026-12-07 avec tools/diag/pre.cs (reserves, veille) et tools/diag/esprits.cs (placements du romfs).
    const long PRE = MAIN + 0x3ad74b8;
    class PreEnt { public string Name; public uint Id; public float X, Y, Z; }
    static byte[] preHead = new byte[0], preBuf = new byte[0];
    static List<PreEnt> preList = new List<PreEnt>(); static long preAt;      // refait une fois par seconde : ces objets ne bougent pas
    static bool ReadBig(long addr, byte[] dst, int n) { IntPtr got; return addr > 0x10000 && ReadProcessMemory(h, (IntPtr)addr, dst, (IntPtr)n, out got) && (int)got == n; }
    // esprits, et fruits / fleurs / graines lumos encore sur pied (BombFruit, ConfusionFruit_Static, SmokeFuit_Static...)
    static bool PreWanted(string n) { return n.StartsWith("MinusRupee_") || Array.IndexOf(FRUITS, Plain(n)) >= 0; }
    // Fiches actives et pas ramassees ; counts (diagnostic) : nombre par nom interne, tous noms confondus
    static List<PreEnt> PreScan(SortedDictionary<string, int> counts) {
        List<PreEnt> res = new List<PreEnt>();
        long obj = Ptr(PRE); if (obj == 0) return res;
        int np = Int(obj + 0xa8); long mgr = Ptr(obj + 0xb0); if (np < 1 || np > 64 || mgr == 0) return res;
        int hl = np * 0x68; if (preHead.Length != hl) preHead = new byte[hl];
        if (!ReadBig(mgr, preHead, hl)) return res;
        Dictionary<long, string> names = new Dictionary<long, string>();
        for (int o = 0; o + 0x30 <= hl; o += 8) {
            long cap = BitConverter.ToInt64(preHead, o), arr = BitConverter.ToInt64(preHead, o + 8); uint cnt = BitConverter.ToUInt32(preHead, o + 0x10);
            if (cap < 16 || cap > 20000 || arr < 0x10000 || cnt == 0 || cnt > cap || cnt != BitConverter.ToUInt32(preHead, o + 0x14)
                || BitConverter.ToInt64(preHead, o + 0x20) != mgr + o + 0x20 || BitConverter.ToInt64(preHead, o + 0x28) != mgr + o + 0x20) continue;
            int len = (int)cnt * 0x100; if (preBuf.Length < len) preBuf = new byte[len];
            if (!ReadBig(arr, preBuf, len)) continue;
            for (int q = 0; q < len; q += 0x100) {
                if ((BitConverter.ToUInt32(preBuf, q + 0x14) & 0x1000) == 0 || (BitConverter.ToUInt32(preBuf, q + 0x98) & 1) != 0) continue;      // hors de la zone active, ou ramasse
                long info = BitConverter.ToInt64(preBuf, q + 0x18); if (info < 0x10000) continue;
                string nm;
                if (!names.TryGetValue(info, out nm)) {
                    nm = "";
                    if (Read(info + 0x14, 48)) { int l = Array.IndexOf(buf, (byte)0, 0, 48); bool ok = l > 0; for (int c = 0; ok && c < l; c++) if (buf[c] < 0x21 || buf[c] > 0x7e || buf[c] == '"' || buf[c] == 0x5c) ok = false; if (ok) nm = Encoding.ASCII.GetString(buf, 0, l); }
                    names[info] = nm;
                }
                if (nm.Length == 0) continue;
                if (counts != null) { int c; counts.TryGetValue(nm, out c); counts[nm] = c + 1; }
                if (!PreWanted(nm)) continue;
                float x = BitConverter.ToSingle(preBuf, q + 0x40), y = BitConverter.ToSingle(preBuf, q + 0x44), z = BitConverter.ToSingle(preBuf, q + 0x48);
                if (!Sane(x) || !Sane(y) || !Sane(z) || (Math.Abs(x) < 0.01f && Math.Abs(z) < 0.01f)) continue;
                res.Add(new PreEnt { Name = Plain(nm), Id = BitConverter.ToUInt32(preBuf, q + 0x88), X = x, Y = y, Z = z });
            }
        }
        return res;
    }

    // Sortes montrees sur la carte : e ennemi, n personnage, k korogu, a animal, o objet a ramasser ; '-' : pas montre
    static char Classify(string n) {
        if (n.StartsWith("Enemy_")) return n.EndsWith("_Dummy") ? '-' : 'e';
        if (n.StartsWith("Npc_HiddenKorok")) return 'k';
        // Korogu a emmener et l'ami qui l'attend (avec ou sans sac a dos) ; pas les acteurs techniques KorokCarryProgressKeeper, KorokCarry_EventStarter
        if (n.StartsWith("KorokCarryPassenger") || n.StartsWith("KorokCarry_Destination")) return n.EndsWith("_Backpack") || n.EndsWith("_BP") ? '-' : 'k';      // le sac a dos est un acteur a part, pose au meme endroit
        if (n.StartsWith("Npc_")) return 'n';
        if (n.StartsWith("Animal_")) return 'a';
        if (n.StartsWith("GameRomHorse")) return n.Contains("Reins") || n.Contains("Saddle") ? '-' : 'a';
        if (n.StartsWith("TBox_")) return 'o';
        if (n == "FldObj_ShootingStar") return 'o';      // etoile filante qui tombe (au sol elle devient Item_Ore_J) : son faisceau est dessine par suivi.js
        // w : arme ou materiau, garde seulement si personne ne le porte (arme en main, materiau fusionne a une arme)
        if (n.StartsWith("Item_")) return 'w';
        if (n.StartsWith("Weapon_")) return n.Contains("Sheath") || n.Contains("Quiver") ? '-' : 'w';
        if (Array.IndexOf(FRUITS, n) >= 0) return 'w';
        return '-';
    }

    public static string Entites() {
        lock (verrou) {
            if (!Attached()) return "{\"jeu\":false,\"e\":[]}";
            int count = Int(TABLE); long arr = Ptr(TABLE + 8);
            if (count < 1 || count > 16384 || arr == 0) return "{\"jeu\":true,\"e\":[]}";
            if (table.Length != count * 0x60) table = new byte[count * 0x60];
            IntPtr got;
            if (!ReadProcessMemory(h, (IntPtr)arr, table, (IntPtr)table.Length, out got) || (int)got != table.Length) return "{\"jeu\":true,\"e\":[]}";
            Dictionary<long, Known> next = new Dictionary<long, Known>();
            List<Known> shown = new List<Known>(); List<float[]> pos = new List<float[]>();
            List<float[]> holders = new List<float[]>();      // Link et les ennemis : une arme ou un materiau tout pres d'eux est porte, pas a ramasser
            for (int i = 0; i < count; i++) {
                long a = BitConverter.ToInt64(table, i * 0x60 + 0x40), id = BitConverter.ToInt64(table, i * 0x60 + 0x48);
                if (a < 0x10000) continue;
                Known k;
                if (!known.TryGetValue(a, out k) || k.Id != id) {
                    k = new Known { Id = id, Name = "", Cat = '-' };
                    string nm = Plain(NameOf(a));
                    if (nm.Length > 0) { k.Name = nm; k.Cat = nm == "Player" ? 'p' : Classify(nm); }
                }
                next[a] = k;
                if (k.Cat == '-' || !Read(a + 0x2b4, 12)) continue;
                float x = BitConverter.ToSingle(buf, 0), y = BitConverter.ToSingle(buf, 4), z = BitConverter.ToSingle(buf, 8);
                if (!Sane(x) || !Sane(y) || !Sane(z) || (Math.Abs(x) < 0.01f && Math.Abs(z) < 0.01f)) continue;      // pas encore place
                float[] p = { x, y, z };
                if (k.Cat == 'p' || k.Cat == 'e') holders.Add(p);
                if (k.Cat != 'p') { shown.Add(k); pos.Add(p); }
            }
            known = next;
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder s = new StringBuilder("{\"jeu\":true,\"e\":[");
            bool first = true;
            for (int i = 0; i < shown.Count; i++) {
                Known k = shown[i]; float[] p = pos[i]; char cat = k.Cat;
                if (cat == 'w') {
                    bool held = false;
                    foreach (float[] q in holders) if (Math.Abs(q[0] - p[0]) < HELD && Math.Abs(q[2] - p[2]) < HELD && Math.Abs(q[1] - p[1]) < HELD_UP) { held = true; break; }
                    if (held) continue;
                    cat = 'o';
                }
                s.Append(first ? "" : ",").Append("[\"").Append(cat).Append("\",\"").Append(k.Name).Append("\",").Append((k.Id & 0xffffffffL).ToString(ci)).Append(',')
                    .Append(p[0].ToString("F1", ci)).Append(',').Append(p[1].ToString("F1", ci)).Append(',').Append(p[2].ToString("F1", ci)).Append(']');
                first = false;
            }
            // esprits et fruits sur pied (fiches de pre-acteur, voir PreScan), relus une fois par seconde
            long tick = Stopwatch.GetTimestamp();
            if (tick >= preAt) { preAt = tick + Stopwatch.Frequency; preList = PreScan(null); }
            foreach (PreEnt e in preList) {
                // le vrai acteur existe deja (fruit tout pres de Link, ou dans sa main) : c'est lui qu'on montre, ou qu'on tait
                bool dup = false;
                for (int i = 0; i < shown.Count && !dup; i++) { float[] p = pos[i]; dup = shown[i].Name == e.Name && Math.Abs(p[0] - e.X) < 2 && Math.Abs(p[1] - e.Y) < 2 && Math.Abs(p[2] - e.Z) < 2; }
                if (dup) continue;
                s.Append(first ? "" : ",").Append("[\"o\",\"").Append(e.Name).Append("\",").Append(e.Id.ToString(ci)).Append(',')
                    .Append(e.X.ToString("F1", ci)).Append(',').Append(e.Y.ToString("F1", ci)).Append(',').Append(e.Z.ToString("F1", ci)).Append(']');
                first = false;
            }
            return s.Append("]}").ToString();
        }
    }

    static bool Sane(float v) { return !float.IsNaN(v) && Math.Abs(v) < 20000; }

    // {"jeu":false} : totk.exe ne tourne pas ; {"jeu":true,"link":false} : pas de partie en cours (ecran-titre, chargement)
    public static string Json() {
        lock (verrou) {
            if (!Attached()) return "{\"jeu\":false}";
            if (actor == 0 || !Is(actor, PLAYER)) actor = Find(PLAYER);
            if (actor == 0 || !Read(actor + 0x2b4, 48)) { actor = 0; return "{\"jeu\":true,\"link\":false}"; }
            float x = BitConverter.ToSingle(buf, 0), y = BitConverter.ToSingle(buf, 4), z = BitConverter.ToSingle(buf, 8);
            // troisieme colonne de la matrice d'orientation : la direction vers laquelle Link est tourne
            float fx = BitConverter.ToSingle(buf, 12 + 2 * 4), fz = BitConverter.ToSingle(buf, 12 + 8 * 4);
            if (!Sane(x) || !Sane(y) || !Sane(z)) return "{\"jeu\":true,\"link\":false}";
            if (!Sane(fx) || !Sane(fz)) { fx = 0; fz = 0; }
            CultureInfo ci = CultureInfo.InvariantCulture;
            string s = "{\"jeu\":true,\"link\":true,\"x\":" + x.ToString("F2", ci) + ",\"y\":" + y.ToString("F2", ci) + ",\"z\":" + z.ToString("F2", ci)
                + ",\"fx\":" + fx.ToString("F3", ci) + ",\"fz\":" + fz.ToString("F3", ci);
            // camera du jeu (acteur « PlayerCamera » de la meme liste) : sa position, et son regard, qui est l'oppose de la
            // troisieme colonne de sa matrice d'orientation
            if (camera == 0 || !Is(camera, CAMERA)) camera = Find(CAMERA);
            if (camera != 0 && Read(camera + 0x2b4, 48)) {
                float cx = BitConverter.ToSingle(buf, 0), cy = BitConverter.ToSingle(buf, 4), cz = BitConverter.ToSingle(buf, 8);
                float vx = -BitConverter.ToSingle(buf, 12 + 2 * 4), vy = -BitConverter.ToSingle(buf, 12 + 5 * 4), vz = -BitConverter.ToSingle(buf, 12 + 8 * 4);
                double l = Math.Sqrt(vx * vx + vy * vy + vz * vz);
                if (Sane(cx) && Sane(cy) && Sane(cz) && l > 0.5 && l < 2)
                    s += ",\"cx\":" + cx.ToString("F2", ci) + ",\"cy\":" + cy.ToString("F2", ci) + ",\"cz\":" + cz.ToString("F2", ci)
                        + ",\"vx\":" + (vx / l).ToString("F4", ci) + ",\"vy\":" + (vy / l).ToString("F4", ci) + ",\"vz\":" + (vz / l).ToString("F4", ci);
            }
            return s + "}";
        }
    }
}

// ───── teleportation vers un sanctuaire ou une tour (accord de l'utilisateur du 2026-12-08) ─────
// Seule ecriture dans la memoire du jeu de ce fichier : la position du corps physique de Link, rien d'autre.
// Trouve en 2026-12 (version 1.4.3, voir tools/diag/tele.cs) : l'acteur Player recopie a chaque image la position de son corps
// physique, rangee en doubles (x, y, z du centre, 0,9 m au-dessus des pieds) en corps + 0x390, avec
//   corps = [[[main + 0x3a27be0] + 0x148] + 0x150]   (corrige le 2026-12-08 au soir : c'est un tableau de fiches de 0x80 octets,
//   le centre en fiche + 0x10 ; la place de Link y change quand le jeu recharge la zone, on le cherche donc dans tout le tableau)
// Ecrire la position de l'acteur (acteur + 0x2b4) ne sert a rien : elle est remplacee a l'image suivante.
// Avant d'ecrire on verifie : partie lue en direct, destination debloquee (drapeau IsVisitLocation.<id>), x et z du corps egaux a
// ceux de l'acteur a 5 cm pres et centre 0,5 a 1,5 m au-dessus des pieds. Link est ensuite tenu au point d'arrivee 2,5 s,
// le temps que le jeu charge le terrain autour, puis relu.
public static class Teleport {
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr len, out IntPtr read);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr len, out IntPtr written);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    const long MAIN = 0x7000000000, BODY_ROOT = MAIN + 0x3a27be0, PLAYER_ROOT = MAIN + 0x3add238;
    const double CENTER = 0.9;
    const int HOLD_MS = 2500;
    static readonly object verrou = new object();
    static Dictionary<string, double[]> dest;

    static byte[] Read(IntPtr h, long a, int n) {
        if (a < 0x10000) return null;
        byte[] b = new byte[n]; IntPtr got;
        return ReadProcessMemory(h, (IntPtr)a, b, (IntPtr)n, out got) && (int)got == n ? b : null;
    }
    static long Ptr(IntPtr h, long a) { byte[] b = Read(h, a, 8); return b == null ? 0 : BitConverter.ToInt64(b, 0); }
    static int Int(IntPtr h, long a) { byte[] b = Read(h, a, 4); return b == null ? 0 : BitConverter.ToInt32(b, 0); }
    static long Player(IntPtr h) {
        long p1 = Ptr(h, Ptr(h, PLAYER_ROOT) + 0x1e8); if (p1 == 0) return 0;
        int n = Int(h, p1 + 0x50); if (n < 14 || n > 256) return 0;
        long p3 = Ptr(h, Ptr(h, p1 + 0x58) + 0x68); if (p3 == 0) return 0;
        int m = Int(h, p3 + 0x20); if (m < 1 || m > 64) return 0;
        long p4 = Ptr(h, p3 + 0x28); if (p4 == 0) return 0;
        for (int i = 0; i < m; i++) {
            long a = Ptr(h, Ptr(h, p4 + 8 + i * 0x70) + 0x40); if (a == 0) continue;
            byte[] nm = Read(h, Ptr(h, a + 0x218), 7);
            if (nm != null && Encoding.ASCII.GetString(nm) == "Player\0") return a;
        }
        return 0;
    }
    public static uint Murmur(string s) {
        byte[] d = Encoding.UTF8.GetBytes(s); uint hh = 0; int i = 0, n = d.Length & ~3;
        Func<uint, uint> mix = v => { v *= 0xcc9e2d51; v = (v << 15) | (v >> 17); return v * 0x1b873593; };
        for (; i < n; i += 4) { hh ^= mix(BitConverter.ToUInt32(d, i)); hh = (hh << 13) | (hh >> 19); hh = hh * 5 + 0xe6546b64; }
        uint k = 0; int r = d.Length & 3;
        if (r == 3) k ^= (uint)d[i + 2] << 16; if (r >= 2) k ^= (uint)d[i + 1] << 8; if (r >= 1) { k ^= d[i]; hh ^= mix(k); }
        hh ^= (uint)d.Length; hh ^= hh >> 16; hh *= 0x85ebca6b; hh ^= hh >> 13; hh *= 0xc2b2ae35; hh ^= hh >> 16; return hh;
    }
    static string Non(string why) { return "{\"ok\":false,\"raison\":\"" + why + "\"}"; }

    // id : « Dungeon011 », « Tower07 »... (identifiants de site/data/arrivees.json, ceux des reperes)
    public static string Aller(string root, string id) {
        lock (verrou) {
            if (dest == null) {
                var dd = new Dictionary<string, double[]>();
                string f = System.IO.Path.Combine(Serve.DataRoot ?? System.IO.Path.Combine(root, "data"), "arrivees.json");
                if (!System.IO.File.Exists(f)) return Non("arrivees.json absent");
                foreach (System.Text.RegularExpressions.Match mm in System.Text.RegularExpressions.Regex.Matches(System.IO.File.ReadAllText(f), "\"(\\w+)\":\\[([-0-9.]+),([-0-9.]+),([-0-9.]+)\\]"))
                    dd[mm.Groups[1].Value] = new[] { double.Parse(mm.Groups[2].Value, CultureInfo.InvariantCulture), double.Parse(mm.Groups[3].Value, CultureInfo.InvariantCulture), double.Parse(mm.Groups[4].Value, CultureInfo.InvariantCulture) };
                dest = dd;
            }
            double[] to;
            if (id == null || !dest.TryGetValue(id, out to)) return Non("destination inconnue");
            // debloquee ? drapeaux lus en direct dans le jeu (la sauvegarde ne compte pas ici)
            string partie = Partie.Json(root, "");
            if (partie.IndexOf("\"direct\":true", StringComparison.Ordinal) < 0) return Non("jeu non lu en direct");
            System.Text.RegularExpressions.Match bm = System.Text.RegularExpressions.Regex.Match(partie, "\"b\":\\[([0-9,]*)\\]");
            string want = Murmur("IsVisitLocation." + id).ToString(CultureInfo.InvariantCulture);
            if (!bm.Success || Array.IndexOf(bm.Groups[1].Value.Split(','), want) < 0) return Non("destination pas encore debloquee");

            Process[] ps = Process.GetProcessesByName("totk");
            if (ps.Length == 0) return Non("jeu absent");
            IntPtr h = OpenProcess(0x1038, false, ps[0].Id);      // lire et ecrire la memoire : le temps de cette demande seulement
            foreach (Process p in ps) p.Dispose();
            if (h == IntPtr.Zero) return Non("acces refuse");
            try {
                long pl = Player(h); byte[] f = pl == 0 ? null : Read(h, pl + 0x2b4, 12);
                if (f == null) return Non("pas de Link");
                float fx = BitConverter.ToSingle(f, 0), fy = BitConverter.ToSingle(f, 4), fz = BitConverter.ToSingle(f, 8);
                // [[main + 0x3a27be0] + 0x148] + 0x150 : tableau des corps physiques (fiches de 0x80 octets, nombre en + 0x158).
                // Le corps de Link n'y a pas une place fixe (elle change quand le jeu recharge la zone) : on garde les fiches dont
                // le centre (doubles en fiche + 0x10) tombe sur Link (x, z a 5 cm pres, 0,5 a 1,5 m au-dessus des pieds), 1 a 8 fiches.
                long world = Ptr(h, Ptr(h, BODY_ROOT) + 0x148);
                long arr = world == 0 ? 0 : Ptr(h, world + 0x150); int cnt = world == 0 ? 0 : Int(h, world + 0x158);
                if (arr == 0 || cnt < 1 || cnt > 0x8000) return Non("corps physique introuvable");
                byte[] all = Read(h, arr, cnt * 0x80);
                if (all == null) return Non("corps physique introuvable");
                var bodies = new List<long>(); var offs = new List<double[]>();
                for (int k = 0; k < cnt; k++) {
                    int o = k * 0x80 + 0x10;
                    double cx = BitConverter.ToDouble(all, o), cy = BitConverter.ToDouble(all, o + 8), cz = BitConverter.ToDouble(all, o + 16);
                    if (Math.Abs(cx - fx) < 0.05 && Math.Abs(cz - fz) < 0.05 && cy - fy > 0.5 && cy - fy < 1.5) { bodies.Add(arr + o); offs.Add(new[] { cx - fx, cy - fy, cz - fz }); }
                }
                if (bodies.Count < 1 || bodies.Count > 8) return Non("corps physique pas reconnu");
                // chaque fiche garde son petit ecart au point des pieds ; arrivee 5 cm au-dessus du sol
                var ws = new List<byte[]>();
                foreach (double[] d in offs) {
                    byte[] w = new byte[24];
                    BitConverter.GetBytes(to[0] + d[0]).CopyTo(w, 0); BitConverter.GetBytes(to[1] + 0.05 + d[1]).CopyTo(w, 8); BitConverter.GetBytes(to[2] + d[2]).CopyTo(w, 16);
                    ws.Add(w);
                }
                Stopwatch sw = Stopwatch.StartNew(); IntPtr done;
                do {
                    for (int i = 0; i < bodies.Count; i++)
                        if (!WriteProcessMemory(h, (IntPtr)bodies[i], ws[i], (IntPtr)24, out done)) return Non("ecriture refusee");
                    System.Threading.Thread.Sleep(5);
                } while (sw.ElapsedMilliseconds < HOLD_MS);
                System.Threading.Thread.Sleep(300);
                f = Read(h, pl + 0x2b4, 12);
                if (f == null) return Non("Link illisible apres le trajet");
                float ax = BitConverter.ToSingle(f, 0), ay = BitConverter.ToSingle(f, 4), az = BitConverter.ToSingle(f, 8);
                bool there = Math.Abs(ax - to[0]) < 3 && Math.Abs(az - to[2]) < 3 && Math.Abs(ay - to[1]) < 5;
                CultureInfo ci = CultureInfo.InvariantCulture;
                return "{\"ok\":" + (there ? "true" : "false") + (there ? "" : ",\"raison\":\"Link n'est pas reste au point d'arrivee\"") +
                    ",\"x\":" + ax.ToString("F2", ci) + ",\"y\":" + ay.ToString("F2", ci) + ",\"z\":" + az.ToString("F2", ci) + "}";
            } finally { CloseHandle(h); }
        }
    }
}
