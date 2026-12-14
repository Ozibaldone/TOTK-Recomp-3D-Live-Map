// Partie en direct : lit les drapeaux du jeu (progression, tampons, balises) dans la memoire de totk.exe, et y pose ou
// retire un tampon a la demande de la page. Compile avec serve.cs dans serveur.exe ; passe par Partie (partie.cs).
//
// Chemin (jeu 1.4.3, trouve avec tools/sonde.exe : modes « octets », « pointeurs », « donnees », « ecarts ») :
//   gestionnaire = [main + 0x3ad66b0]            main est charge a l'adresse fixe 0x7000000000
//   a gestionnaire + 8 : 12 blocs de 0x60 octets, un par type de drapeau, dans l'ordre de la sauvegarde
//     (0 Bool, 1 BoolArray, 2 Int, 3 IntArray, 4 Float, 5 FloatArray, 6 Enum, 7 EnumArray, 8 Vector2, 9 Vector2Array,
//      10 Vector3, 11 Vector3Array)
//     bloc + 0x08 nombre d'entrees, + 0x10 tableau des entrees, + 0x18 table de hachage, + 0x24 nombre de ses cases
//     table de hachage : cases de 8 octets { u32 hachage du nom, u32 indice de l'entree } ; case vide = hachage 0
//   entree Bool (0x18 octets)        : valeur en + 0x16
//   entree Enum (0x38)               : valeur (hachage du nom de la valeur) en + 0x1c
//   entree EnumArray (0x50)          : nombre en + 0x20, tableau des valeurs en + 0x28
//   entree Vector2Array / Vector3Array (0x48) : nombre en + 0x28, tableau en + 0x30
// Chaque valeur existe en deux exemplaires qui se suivent (Bool + 0x16 et + 0x17, tableaux + 0x28 et + 0x38...). Le premier
// est la valeur courante : c'est le seul que le jeu change en cours de partie (verifie avec « sonde.exe ecarts »), donc le
// seul lu et le seul ecrit ici.
//
// Ecriture : uniquement Tampon() et Balise(), uniquement les cases des tampons (16 octets au plus) ou des balises (16 octets
// au plus), et seulement apres avoir verifie que toutes les cases lues ont bien la forme attendue. Le reste ne fait que lire.
using System;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;

public static class Direct {
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr len, out IntPtr read);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr len, out IntPtr written);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    const long MAIN = 0x7000000000, MGR = MAIN + 0x3ad66b0;
    const int BOOL = 0, ENUM = 6, ENUM_ARRAY = 7, VEC2_ARRAY = 9, VEC3 = 10, VEC3_ARRAY = 11;
    static readonly object verrou = new object();
    static IntPtr h = IntPtr.Zero;
    static long lookAt, stamp;
    static string json = "", body = "";

    class Tab { public int Count, Slots; public long Ent, Hash; }
    class Cases { public long Type, Pos, Layer; public int N; }

    static byte[] Read(IntPtr hp, long addr, int n) {
        if (addr < 0x10000 || n <= 0 || n > 1 << 24) return null;
        byte[] b = new byte[n]; IntPtr got;
        return ReadProcessMemory(hp, (IntPtr)addr, b, (IntPtr)n, out got) && (int)got == n ? b : null;
    }

    static bool Attached() {
        uint code;
        if (h != IntPtr.Zero && !(GetExitCodeProcess(h, out code) && code == 259)) { CloseHandle(h); h = IntPtr.Zero; json = ""; body = ""; }
        long now = Stopwatch.GetTimestamp();
        if (h == IntPtr.Zero && now >= lookAt) {      // le jeu n'est cherche qu'une fois par seconde
            lookAt = now + Stopwatch.Frequency;
            Process[] ps = Process.GetProcessesByName("totk");
            if (ps.Length > 0) h = OpenProcess(0x1010, false, ps[0].Id);      // lecture de la memoire et rien d'autre
            foreach (Process p in ps) p.Dispose();
        }
        return h != IntPtr.Zero;
    }

    // Les 12 tables de drapeaux, ou null si la memoire n'a pas la forme attendue (autre version du jeu, jeu en train de demarrer).
    static Tab[] Tables(IntPtr hp) {
        byte[] q = Read(hp, MGR, 8); if (q == null) return null;
        byte[] tb = Read(hp, BitConverter.ToInt64(q, 0) + 8, 12 * 0x60); if (tb == null) return null;
        Tab[] t = new Tab[12];
        for (int i = 0; i < 12; i++) {
            Tab x = new Tab { Count = BitConverter.ToInt32(tb, i * 0x60 + 8), Ent = BitConverter.ToInt64(tb, i * 0x60 + 0x10), Hash = BitConverter.ToInt64(tb, i * 0x60 + 0x18), Slots = BitConverter.ToInt32(tb, i * 0x60 + 0x24) };
            if (x.Count < 1 || x.Count > 1 << 20 || x.Slots < x.Count || x.Slots > 4 * x.Count + 16 || x.Ent < 0x10000 || x.Hash < 0x10000) return null;
            t[i] = x;
        }
        return t[BOOL].Count < 1000 || t[ENUM].Count < 100 ? null : t;
    }

    // indice de l'entree d'un drapeau dans sa table (-1 : absent)
    static int Index(byte[] ht, uint hash, int count) {
        for (int s = 0; s + 8 <= ht.Length; s += 8) if (BitConverter.ToUInt32(ht, s) == hash) { int i = BitConverter.ToInt32(ht, s + 4); return i >= 0 && i < count ? i : -1; }
        return -1;
    }

    // adresse et longueur du tableau courant d'un drapeau tableau
    static bool Array(IntPtr hp, Tab t, byte[] ht, uint hash, int size, int at, out long addr, out int n) {
        addr = 0; n = 0;
        int i = Index(ht, hash, t.Count); if (i < 0) return false;
        byte[] e = Read(hp, t.Ent + (long)i * size, size); if (e == null) return false;
        n = BitConverter.ToInt32(e, at); addr = BitConverter.ToInt64(e, at + 8);
        return n > 0 && n <= 4096 && addr > 0x10000;
    }

    static Cases Stamps(IntPtr hp, Tab[] t) {
        byte[] h7 = Read(hp, t[ENUM_ARRAY].Hash, t[ENUM_ARRAY].Slots * 8), h9 = Read(hp, t[VEC2_ARRAY].Hash, t[VEC2_ARRAY].Slots * 8);
        if (h7 == null || h9 == null) return null;
        Cases c = new Cases(); int n1, n2, n3;
        if (!Array(hp, t[ENUM_ARRAY], h7, Partie.STAMP_TYPE, 0x50, 0x20, out c.Type, out n1) || !Array(hp, t[ENUM_ARRAY], h7, Partie.STAMP_LAYER, 0x50, 0x20, out c.Layer, out n2)
            || !Array(hp, t[VEC2_ARRAY], h9, Partie.STAMP_POS, 0x48, 0x28, out c.Pos, out n3)) return null;
        c.N = Math.Min(n1, Math.Min(n2, n3));
        return c;
    }

    static bool Sane(float v) { return !float.IsNaN(v) && Math.Abs(v) < 20000; }

    // Meme reponse que Partie.Json, lue dans le jeu ; null si le jeu ne tourne pas ou n'est pas lisible (on lit alors la
    // sauvegarde). enJeu : Link existe, donc une partie est chargee ; sinon (ecran titre, chargement) on garde la derniere lecture.
    public static string Json(string since, bool enJeu) {
        lock (verrou) {
            if (!Attached()) return null;
            if (enJeu) {
                string b = null;
                try { b = Body(); } catch (Exception) { b = null; }
                if (b != null && b != body) {
                    body = b; DateTime now = DateTime.UtcNow; stamp = now.Ticks / 10000L;
                    json = "{\"ok\":true,\"direct\":true,\"t\":" + stamp + ",\"date\":\"" + now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + "\",\"slot\":\"direct\"," + b + "}";
                }
            }
            if (json.Length == 0) return null;
            return since == stamp.ToString(CultureInfo.InvariantCulture) ? "{\"ok\":true,\"meme\":true,\"direct\":true,\"t\":" + stamp + "}" : json;
        }
    }

    static string Body() {
        CultureInfo ci = CultureInfo.InvariantCulture;
        Tab[] t = Tables(h); if (t == null) return null;
        // Bool vrais et Enum : la table de hachage donne le nom (hache) de chaque entree
        byte[] hb = Read(h, t[BOOL].Hash, t[BOOL].Slots * 8), eb = Read(h, t[BOOL].Ent, t[BOOL].Count * 0x18);
        byte[] he = Read(h, t[ENUM].Hash, t[ENUM].Slots * 8), ee = Read(h, t[ENUM].Ent, t[ENUM].Count * 0x38);
        if (hb == null || eb == null || he == null || ee == null) return null;
        StringBuilder b = new StringBuilder(), e = new StringBuilder();
        for (int s = 0; s + 8 <= hb.Length; s += 8) {
            uint hh = BitConverter.ToUInt32(hb, s); int i = BitConverter.ToInt32(hb, s + 4);
            if (hh != 0 && i >= 0 && i < t[BOOL].Count && eb[i * 0x18 + 0x16] != 0) b.Append(b.Length > 0 ? "," : "").Append(hh.ToString(ci));
        }
        for (int s = 0; s + 8 <= he.Length; s += 8) {
            uint hh = BitConverter.ToUInt32(he, s); int i = BitConverter.ToInt32(he, s + 4);
            if (hh != 0 && i >= 0 && i < t[ENUM].Count) e.Append(e.Length > 0 ? "," : "").Append('[').Append(hh.ToString(ci)).Append(',').Append(BitConverter.ToUInt32(ee, i * 0x38 + 0x1c).ToString(ci)).Append(']');
        }
        // tampons et balises
        StringBuilder st = new StringBuilder(), pn = new StringBuilder();
        Cases c = Stamps(h, t);
        if (c != null) {
            byte[] ty = Read(h, c.Type, c.N * 4), ly = Read(h, c.Layer, c.N * 4), ps = Read(h, c.Pos, c.N * 8);
            if (ty != null && ly != null && ps != null) for (int i = 0; i < c.N; i++) {
                int type = System.Array.IndexOf(Partie.STAMP, BitConverter.ToUInt32(ty, i * 4)), lay = System.Array.IndexOf(Partie.LAYER, BitConverter.ToUInt32(ly, i * 4));
                float x = BitConverter.ToSingle(ps, i * 8), z = BitConverter.ToSingle(ps, i * 8 + 4);
                if (type < 1 || !Sane(x) || !Sane(z)) continue;
                st.Append(st.Length > 0 ? "," : "").Append('[').Append(type).Append(',').Append(x.ToString("F1", ci)).Append(',').Append(z.ToString("F1", ci)).Append(',').Append(lay < 0 ? 1 : lay).Append(',').Append(i).Append(Partie.Haut(x, z, lay < 0 ? 1 : lay)).Append(']');
            }
        }
        byte[] h7 = Read(h, t[ENUM_ARRAY].Hash, t[ENUM_ARRAY].Slots * 8), h11 = Read(h, t[VEC3_ARRAY].Hash, t[VEC3_ARRAY].Slots * 8);
        long pt, pp; int nt, np;
        if (h7 != null && h11 != null && Array(h, t[ENUM_ARRAY], h7, Partie.PIN_TYPE, 0x50, 0x20, out pt, out nt) && Array(h, t[VEC3_ARRAY], h11, Partie.PIN_POS, 0x48, 0x28, out pp, out np)) {
            int n = Math.Min(nt, np); byte[] ty = Read(h, pt, n * 4), ps = Read(h, pp, n * 12);
            if (ty != null && ps != null) for (int i = 0; i < n; i++) {
                int type = System.Array.IndexOf(Partie.PIN, BitConverter.ToUInt32(ty, i * 4));
                float x = BitConverter.ToSingle(ps, i * 12), y = BitConverter.ToSingle(ps, i * 12 + 4), z = BitConverter.ToSingle(ps, i * 12 + 8);
                if (type < 1 || !Sane(x) || !Sane(y) || !Sane(z)) continue;
                pn.Append(pn.Length > 0 ? "," : "").Append('[').Append(type).Append(',').Append(x.ToString("F1", ci)).Append(',').Append(y.ToString("F1", ci)).Append(',').Append(z.ToString("F1", ci)).Append(',').Append(i).Append(']');
            }
        }
        return "\"b\":[" + b + "],\"e\":[" + e + "],\"tampons\":[" + st + "],\"balises\":[" + pn + "]";
    }

    // Les quatre dragons : le jeu tient a jour en continu, meme loin de Link, la position et la direction de chacun dans
    // des drapeaux Vector3 (Dragon_Fire_Pos, Dragon_Fire_Dir...). Une entree Vector3 fait 0x40 octets, la valeur courante
    // est en +0x24. Rend null si le jeu n'est pas lisible (on lit alors la sauvegarde).
    public static string Dragons() {
        lock (verrou) {
            if (!Attached()) return null;
            try {
                Tab[] t = Tables(h); if (t == null) return null;
                Tab v = t[VEC3];
                byte[] ht = Read(h, v.Hash, v.Slots * 8), en = Read(h, v.Ent, v.Count * 0x40);
                if (ht == null || en == null) return null;
                CultureInfo ci = CultureInfo.InvariantCulture;
                StringBuilder s = new StringBuilder("{\"ok\":true,\"direct\":true,\"d\":[");
                int n = 0;
                for (int k = 0; k < Partie.DRAGON.Length; k++) {
                    int ip = Index(ht, Partie.DRAGON_POS[k], v.Count), id = Index(ht, Partie.DRAGON_DIR[k], v.Count);
                    if (ip < 0) continue;
                    float[] f = new float[6];
                    for (int c = 0; c < 3; c++) { f[c] = BitConverter.ToSingle(en, ip * 0x40 + 0x24 + c * 4); f[3 + c] = id < 0 ? 0 : BitConverter.ToSingle(en, id * 0x40 + 0x24 + c * 4); }
                    string one = Partie.Dragon(k, f, ci); if (one == null) continue;
                    s.Append(n++ > 0 ? "," : "").Append(one);
                }
                return s.Append("]}").ToString();
            } catch (Exception) { return null; }
        }
    }

    static string Non(string raison) { return "{\"ok\":false,\"direct\":true,\"raison\":\"" + raison + "\"}"; }

    static bool Write(IntPtr hw, long addr, byte[] v) {
        IntPtr done;
        return WriteProcessMemory(hw, (IntPtr)addr, v, (IntPtr)v.Length, out done) && (int)done == v.Length;
    }

    // Pose ou retire un tampon dans la partie en cours (memes parametres que Partie.Tampon). enJeu : une partie est chargee.
    public static string Tampon(string op, int type, float x, float z, int niveau, int i, bool enJeu) {
        lock (verrou) {
            if (!enJeu) return Non("titre");
            IntPtr hw = IntPtr.Zero;
            try {
                Process[] ps = Process.GetProcessesByName("totk");
                if (ps.Length > 0) hw = OpenProcess(0x1038, false, ps[0].Id);      // lire et ecrire la memoire : ce droit n'est pris que le temps de cette demande
                foreach (Process p in ps) p.Dispose();
                if (hw == IntPtr.Zero) return Non("memoire");
                Tab[] t = Tables(hw); Cases c = t == null ? null : Stamps(hw, t);
                if (c == null || c.N < 1) return Non("memoire");
                byte[] ty = Read(hw, c.Type, c.N * 4), ly = Read(hw, c.Layer, c.N * 4), pos = Read(hw, c.Pos, c.N * 8);
                if (ty == null || ly == null || pos == null) return Non("memoire");
                // on n'ecrit que si toutes les cases lues sont bien des tampons : types et niveaux connus du jeu
                for (int k = 0; k < c.N; k++)
                    if (System.Array.IndexOf(Partie.STAMP, BitConverter.ToUInt32(ty, k * 4)) < 0 || System.Array.IndexOf(Partie.LAYER, BitConverter.ToUInt32(ly, k * 4)) < 0) return Non("memoire");
                if (op == "poser") {
                    if (type < 1 || type >= Partie.STAMP.Length || niveau < 0 || niveau > 2 || float.IsNaN(x) || float.IsNaN(z) || Math.Abs(x) > 6000 || Math.Abs(z) > 5000) return Non("demande");
                    i = -1;
                    for (int k = 0; k < c.N; k++) if (BitConverter.ToUInt32(ty, k * 4) == Partie.STAMP[0]) { i = k; break; }
                    if (i < 0) return Non("plein");
                    byte[] v = new byte[8]; BitConverter.GetBytes(x).CopyTo(v, 0); BitConverter.GetBytes(z).CopyTo(v, 4);
                    // la position et le niveau d'abord, le type en dernier : une case n'existe pour le jeu que par son type
                    if (!Write(hw, c.Pos + i * 8L, v) || !Write(hw, c.Layer + i * 4L, BitConverter.GetBytes(Partie.LAYER[niveau])) || !Write(hw, c.Type + i * 4L, BitConverter.GetBytes(Partie.STAMP[type]))) return Non("ecriture");
                } else if (op == "retirer") {
                    if (i < 0 || i >= c.N) return Non("demande");
                    if (BitConverter.ToUInt32(ty, i * 4) == Partie.STAMP[0] || Math.Abs(BitConverter.ToSingle(pos, i * 8) - x) > 0.2f || Math.Abs(BitConverter.ToSingle(pos, i * 8 + 4) - z) > 0.2f) return Non("change");
                    if (!Write(hw, c.Type + i * 4L, BitConverter.GetBytes(Partie.STAMP[0]))) return Non("ecriture");
                } else return Non("demande");
                // relecture : la case contient-elle ce qu'on vient d'y mettre ?
                byte[] back = Read(hw, c.Type + i * 4L, 4);
                if (back == null || BitConverter.ToUInt32(back, 0) != (op == "poser" ? Partie.STAMP[type] : Partie.STAMP[0])) return Non("ecriture");
                body = "";      // la prochaine lecture repart du jeu
                return "{\"ok\":true,\"direct\":true,\"i\":" + i + "}";
            } catch (Exception) { return Non("ecriture"); }
            finally { if (hw != IntPtr.Zero) CloseHandle(hw); }
        }
    }

    // Pose ou retire une balise dans la partie en cours (memes parametres que Partie.Balise). Les balises sont 6 cases
    // (MapPinData.Type, EnumArray : entree 0x50, nombre en + 0x20 ; MapPinData.Pos, Vector3Array : entree 0x48, nombre en
    // + 0x28) ; une case libre a le type Invalid (PIN[0]).
    public static string Balise(string op, int type, float x, float y, float z, int i, bool enJeu) {
        lock (verrou) {
            if (!enJeu) return Non("titre");
            IntPtr hw = IntPtr.Zero;
            try {
                Process[] ps = Process.GetProcessesByName("totk");
                if (ps.Length > 0) hw = OpenProcess(0x1038, false, ps[0].Id);      // lire et ecrire la memoire : le temps de cette demande
                foreach (Process p in ps) p.Dispose();
                if (hw == IntPtr.Zero) return Non("memoire");
                Tab[] t = Tables(hw); if (t == null) return Non("memoire");
                byte[] h7 = Read(hw, t[ENUM_ARRAY].Hash, t[ENUM_ARRAY].Slots * 8), h11 = Read(hw, t[VEC3_ARRAY].Hash, t[VEC3_ARRAY].Slots * 8);
                long pt, pp; int nt, np;
                if (h7 == null || h11 == null || !Array(hw, t[ENUM_ARRAY], h7, Partie.PIN_TYPE, 0x50, 0x20, out pt, out nt) || !Array(hw, t[VEC3_ARRAY], h11, Partie.PIN_POS, 0x48, 0x28, out pp, out np)) return Non("memoire");
                if (nt != np || nt < 1 || nt > 64) return Non("memoire");
                byte[] ty = Read(hw, pt, nt * 4), pos = Read(hw, pp, nt * 12);
                if (ty == null || pos == null) return Non("memoire");
                // on n'ecrit que si toutes les cases lues sont des balises : types connus du jeu
                for (int k = 0; k < nt; k++) if (System.Array.IndexOf(Partie.PIN, BitConverter.ToUInt32(ty, k * 4)) < 0) return Non("memoire");
                if (op == "poser") {
                    if (type < 1 || type >= Partie.PIN.Length || !Sane(x) || !Sane(y) || !Sane(z) || Math.Abs(x) > 6000 || Math.Abs(z) > 5000) return Non("demande");
                    i = -1;
                    for (int k = 0; k < nt; k++) if (BitConverter.ToUInt32(ty, k * 4) == Partie.PIN[0]) { i = k; break; }
                    if (i < 0) return Non("plein");
                    byte[] v = new byte[12]; BitConverter.GetBytes(x).CopyTo(v, 0); BitConverter.GetBytes(y).CopyTo(v, 4); BitConverter.GetBytes(z).CopyTo(v, 8);
                    if (!Write(hw, pp + i * 12L, v) || !Write(hw, pt + i * 4L, BitConverter.GetBytes(Partie.PIN[type]))) return Non("ecriture");      // la position d'abord, le type en dernier
                } else if (op == "retirer") {
                    if (i < 0 || i >= nt) return Non("demande");
                    if (BitConverter.ToUInt32(ty, i * 4) == Partie.PIN[0] || Math.Abs(BitConverter.ToSingle(pos, i * 12) - x) > 0.2f || Math.Abs(BitConverter.ToSingle(pos, i * 12 + 8) - z) > 0.2f) return Non("change");
                    if (!Write(hw, pt + i * 4L, BitConverter.GetBytes(Partie.PIN[0]))) return Non("ecriture");
                } else return Non("demande");
                byte[] back = Read(hw, pt + i * 4L, 4);
                if (back == null || BitConverter.ToUInt32(back, 0) != (op == "poser" ? Partie.PIN[type] : Partie.PIN[0])) return Non("ecriture");
                body = "";      // la prochaine lecture repart du jeu
                return "{\"ok\":true,\"direct\":true,\"i\":" + i + "}";
            } catch (Exception) { return Non("ecriture"); }
            finally { if (hw != IntPtr.Zero) CloseHandle(hw); }
        }
    }
}
