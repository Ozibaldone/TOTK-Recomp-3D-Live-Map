// Sonde d'exploration : lit (sans rien ecrire) la memoire de totk.exe pour y trouver la position du joueur.
//   sonde.exe regions                 -> resume des zones de memoire
//   sonde.exe pres x y z [tol]        -> triplets de flottants proches de (x, y, z)
//   sonde.exe multi [min]             -> triplets plausibles les plus repetes
//   sonde.exe lire adresse [n]        -> n flottants a cette adresse
//   sonde.exe pointeurs adresse [avant] -> adresses qui contiennent un pointeur vers [adresse - avant, adresse]
using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static unsafe class Sonde {
    [StructLayout(LayoutKind.Sequential)]
    struct MBI { public IntPtr Base, AllocBase; public uint AllocProtect; public IntPtr Size; public uint State, Protect, Type; }
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualQueryEx(IntPtr h, IntPtr addr, out MBI m, IntPtr len);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr len, out IntPtr read);

    public struct Zone { public long Base, Size; public uint Protect, Type; }
    static IntPtr h;

    static List<Zone> Zones(bool writable) {
        var l = new List<Zone>(); long a = 0x10000; MBI m;
        while (a < 0x7fffffff0000 && VirtualQueryEx(h, (IntPtr)a, out m, (IntPtr)sizeof(MBI)) != IntPtr.Zero) {
            long size = (long)m.Size; uint p = m.Protect & 0xff;
            bool ok = m.State == 0x1000 && (m.Protect & 0x500) == 0 && p != 1 && p != 0;
            bool w = p == 4 || p == 8 || p == 0x40 || p == 0x80;
            if (ok && (w || !writable)) l.Add(new Zone { Base = (long)m.Base, Size = size, Protect = m.Protect, Type = m.Type });
            a = (long)m.Base + size;
        }
        return l;
    }

    delegate void Bloc(long addr, byte[] buf, int n);
    static void Parcourir(List<Zone> zs, Bloc f) {
        const int CH = 1 << 24; byte[] buf = new byte[CH + 16];
        foreach (Zone z in zs) for (long o = 0; o < z.Size; o += CH) {
            int n = (int)Math.Min(CH + 16, z.Size - o); IntPtr got;
            if (!ReadProcessMemory(h, (IntPtr)(z.Base + o), buf, (IntPtr)n, out got)) {
                n = (int)Math.Min(CH, z.Size - o);
                if (!ReadProcessMemory(h, (IntPtr)(z.Base + o), buf, (IntPtr)n, out got)) continue;
            }
            f(z.Base + o, buf, (int)got);
        }
    }

    static bool Plausible(float x, float y, float z) {
        if (!(x > -6000 && x < 6000 && z > -5000 && z < 5000 && y > -3500 && y < 3500)) return false;
        if (Math.Abs(x) < 2 || Math.Abs(z) < 2 || Math.Abs(y) < 2) return false;
        return x != (float)Math.Floor(x) && z != (float)Math.Floor(z) && y != (float)Math.Floor(y);
    }

    public static int Main(string[] a) {
        Process[] ps = Process.GetProcessesByName("totk");
        if (ps.Length == 0) { Console.WriteLine("totk.exe n'est pas lance"); return 1; }
        h = OpenProcess(0x0410, false, ps[0].Id);
        if (h == IntPtr.Zero) { Console.WriteLine("ouverture refusee"); return 1; }
        string mode = a.Length > 0 ? a[0] : "regions";
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        Stopwatch sw = Stopwatch.StartNew();
        if (mode == "regions") {
            var all = Zones(false); var by = new SortedDictionary<string, long[]>();
            foreach (Zone z in all) {
                string k = (z.Type == 0x1000000 ? "image " : z.Type == 0x40000 ? "mappe " : "prive ") + "prot " + z.Protect.ToString("x");
                long[] v; if (!by.TryGetValue(k, out v)) by[k] = v = new long[2]; v[0]++; v[1] += z.Size;
            }
            foreach (var kv in by) Console.WriteLine("{0,-22} {1,6} zones {2,10:F1} Mo", kv.Key, kv.Value[0], kv.Value[1] / 1048576.0);
            foreach (Zone z in all) if (z.Size >= 256 << 20 || z.Type == 0x1000000 && z.Size >= 16 << 20)
                Console.WriteLine("  {0:x12} {1,9:F1} Mo prot {2:x} type {3:x}", z.Base, z.Size / 1048576.0, z.Protect, z.Type);
        } else if (mode == "pas") {
            // x, y, z espaces de <pas> octets (matrice 3 x 4 rangee par lignes : pas 16) ; y a <toly> pres
            float X = float.Parse(a[1], ci), Y = float.Parse(a[2], ci), Z = float.Parse(a[3], ci); int st = int.Parse(a[4]);
            float tol = float.Parse(a[5], ci), toly = float.Parse(a[6], ci); int found = 0;
            Parcourir(Zones(false), (addr, buf, n) => {
                fixed (byte* p = buf) for (int i = 0; i + 2 * st + 4 <= n; i += 4) {
                    float fx = *(float*)(p + i); if (Math.Abs(fx - X) > tol) continue;
                    float fz = *(float*)(p + i + 2 * st), fy = *(float*)(p + i + st);
                    if (Math.Abs(fz - Z) <= tol && Math.Abs(fy - Y) <= toly && found++ < 4000)
                        Console.WriteLine("{0:x12}  {1} {2} {3}", addr + i, fx.ToString("F3", ci), fy.ToString("F3", ci), fz.ToString("F3", ci));
                }
            });
            Console.WriteLine(found + " trouves");
        } else if (mode == "double") {
            double X = double.Parse(a[1], ci), Y = double.Parse(a[2], ci), Z = double.Parse(a[3], ci), tol = double.Parse(a[4], ci), toly = double.Parse(a[5], ci); int found = 0;
            Parcourir(Zones(false), (addr, buf, n) => {
                fixed (byte* p = buf) for (int i = 0; i + 24 <= n; i += 8) {
                    double* d = (double*)(p + i);
                    if (Math.Abs(d[0] - X) <= tol && Math.Abs(d[2] - Z) <= tol && Math.Abs(d[1] - Y) <= toly && found++ < 4000)
                        Console.WriteLine("{0:x12}  {1:F3} {2:F3} {3:F3}", addr + i, d[0], d[1], d[2]);
                }
            });
            Console.WriteLine(found + " trouves");
        } else if (mode == "pres") {
            float X = float.Parse(a[1], ci), Y = float.Parse(a[2], ci), Z = float.Parse(a[3], ci), tol = a.Length > 4 ? float.Parse(a[4], ci) : 0.06f;
            int found = 0;
            Parcourir(Zones(a.Length > 5), (addr, buf, n) => {
                fixed (byte* p = buf) for (int i = 0; i + 12 <= n; i += 4) {
                    float* f = (float*)(p + i);
                    if (Math.Abs(f[0] - X) <= tol && Math.Abs(f[1] - Y) <= tol && Math.Abs(f[2] - Z) <= tol) {
                        if (found++ < 4000) Console.WriteLine("{0:x12}  {1} {2} {3}", addr + i, f[0].ToString("F3", ci), f[1].ToString("F3", ci), f[2].ToString("F3", ci));
                    }
                }
            });
            Console.WriteLine(found + " triplets");
        } else if (mode == "multi") {
            int min = a.Length > 1 ? int.Parse(a[1]) : 8;
            var count = new Dictionary<ulong, int>(); var first = new Dictionary<ulong, long>(); long total = 0;
            Parcourir(Zones(true), (addr, buf, n) => {
                fixed (byte* p = buf) for (int i = 0; i + 12 <= n; i += 4) {
                    float* f = (float*)(p + i);
                    if (!Plausible(f[0], f[1], f[2])) continue;
                    uint* u = (uint*)f; total++;
                    ulong k = ((ulong)u[0] * 0x9E3779B97F4A7C15UL) ^ ((ulong)u[1] * 0xC2B2AE3D27D4EB4FUL) ^ ((ulong)u[2] * 0x165667B19E3779F9UL);
                    int c; count.TryGetValue(k, out c); count[k] = c + 1; if (c == 0) first[k] = addr + i;
                }
            });
            var top = new List<KeyValuePair<ulong, int>>(); foreach (var kv in count) if (kv.Value >= min) top.Add(kv);
            top.Sort((p, q) => q.Value.CompareTo(p.Value));
            Console.WriteLine(total + " triplets plausibles, " + count.Count + " distincts, " + top.Count + " repetes au moins " + min + " fois");
            byte[] b = new byte[12]; IntPtr got;
            for (int i = 0; i < top.Count && i < 60; i++) {
                long ad = first[top[i].Key]; ReadProcessMemory(h, (IntPtr)ad, b, (IntPtr)12, out got);
                Console.WriteLine("{0,6} x  {1,10:F2} {2,10:F2} {3,10:F2}   (1re adresse {4:x12})", top[i].Value, BitConverter.ToSingle(b, 0), BitConverter.ToSingle(b, 4), BitConverter.ToSingle(b, 8), ad);
            }
        } else if (mode == "lire") {
            long ad = Convert.ToInt64(a[1], 16); int n = a.Length > 2 ? int.Parse(a[2]) : 12; byte[] b = new byte[n * 4]; IntPtr got;
            if (!ReadProcessMemory(h, (IntPtr)ad, b, (IntPtr)b.Length, out got)) { Console.WriteLine("illisible"); return 1; }
            for (int i = 0; i < n; i++) Console.WriteLine("{0:x12}  {1:x8}  {2}", ad + i * 4, BitConverter.ToUInt32(b, i * 4), BitConverter.ToSingle(b, i * 4).ToString("G7", ci));
        } else if (mode == "chaine") {
            // remonte les pointeurs depuis les copies de la position jusqu'aux donnees fixes du jeu (main, subsdk0, sdk)
            float X = float.Parse(a[1], ci), Y = float.Parse(a[2], ci), Z = float.Parse(a[3], ci);
            long maxOff = a.Length > 4 ? Convert.ToInt64(a[4], 16) : 0x400; int depth = a.Length > 5 ? int.Parse(a[5]) : 4;
            var zs = Zones(true); var targets = new List<long>();
            Parcourir(zs, (addr, buf, n) => {
                fixed (byte* p = buf) for (int i = 0; i + 12 <= n; i += 4) {
                    float* f = (float*)(p + i);
                    if (Math.Abs(f[0] - X) <= 0.01f && Math.Abs(f[1] - Y) <= 0.01f && Math.Abs(f[2] - Z) <= 0.01f) targets.Add(addr + i);
                }
            });
            Console.WriteLine(targets.Count + " copies de la position");
            // parent[adresse] = (cible, decalage) : adresse contient un pointeur vers cible - decalage
            var parent = new Dictionary<long, long[]>(); var level = targets;
            for (int d = 1; d <= depth && level.Count > 0; d++) {
                long[] T = level.ToArray(); Array.Sort(T); long lo = T[0] - maxOff, hi = T[T.Length - 1];
                var next = new List<long>(); int fixes = 0;
                Parcourir(zs, (addr, buf, n) => {
                    fixed (byte* p = buf) for (int i = 0; i + 8 <= n; i += 8) {
                        long v = *(long*)(p + i);
                        if (v < lo || v > hi) continue;
                        int k = Array.BinarySearch(T, v); if (k < 0) k = -k - 1;
                        if (k >= T.Length || T[k] - v > maxOff) continue;
                        long holder = addr + i; if (parent.ContainsKey(holder)) continue;
                        parent[holder] = new long[] { T[k], T[k] - v, d };
                        if (holder >= 0x7000000000 && holder < 0x7006000000) {
                            fixes++; string s = ""; long c = holder; long[] q;
                            while (parent.TryGetValue(c, out q)) { s += " -> [" + (c >= 0x7000000000 && c < 0x7006000000 ? "main+" + (c - 0x7000000000).ToString("x") : c.ToString("x")) + "] +" + q[1].ToString("x"); c = q[0]; }
                            if (fixes <= 40) Console.WriteLine("niveau " + d + " :" + s + " = " + c.ToString("x"));
                        } else if (next.Count < 200000) next.Add(holder);
                    }
                });
                Console.WriteLine("niveau " + d + " : " + next.Count + " pointeurs en tas, " + fixes + " fixes");
                level = next;
            }
        } else if (mode == "suivre") {
            // sonde.exe suivre secondes pointeur decalage [decalage...] : affiche les triplets quand ils changent
            int secs = int.Parse(a[1]); long ptr = Convert.ToInt64(a[2], 16); byte[] b = new byte[16]; IntPtr got; string prev = "";
            while (sw.ElapsedMilliseconds < secs * 1000) {
                string s = "";
                if (ReadProcessMemory(h, (IntPtr)ptr, b, (IntPtr)8, out got)) {
                    long p = BitConverter.ToInt64(b, 0);
                    for (int i = 3; i < a.Length; i++) {
                        if (!ReadProcessMemory(h, (IntPtr)(p + Convert.ToInt64(a[i], 16)), b, (IntPtr)12, out got)) { s += " | ?"; continue; }
                        s += " | " + BitConverter.ToSingle(b, 0).ToString("F2", ci) + " " + BitConverter.ToSingle(b, 4).ToString("F2", ci) + " " + BitConverter.ToSingle(b, 8).ToString("F2", ci);
                    }
                } else s = " pointeur illisible";
                if (s != prev) { Console.WriteLine((sw.ElapsedMilliseconds / 1000.0).ToString("F1", ci) + " s" + s); prev = s; }
                System.Threading.Thread.Sleep(250);
            }
        } else if (mode == "exe") {
            // sonde.exe exe fichier texte [avant] [apres] : ou le code du programme utilise-t-il ce texte ? (lecture du fichier seulement)
            byte[] d = File.ReadAllBytes(a[1]); byte[] t = System.Text.Encoding.ASCII.GetBytes(a[2]);
            int before = a.Length > 3 ? int.Parse(a[3]) : 400, after = a.Length > 4 ? int.Parse(a[4]) : 200;
            int pe = BitConverter.ToInt32(d, 0x3c), ns = BitConverter.ToUInt16(d, pe + 6), opt = BitConverter.ToUInt16(d, pe + 20), st = pe + 24 + opt;
            var secs = new List<int[]>();   // rva, taille, position dans le fichier, executable
            for (int i = 0; i < ns; i++) { int o = st + i * 40; secs.Add(new int[] { BitConverter.ToInt32(d, o + 12), BitConverter.ToInt32(d, o + 16), BitConverter.ToInt32(d, o + 20), (BitConverter.ToUInt32(d, o + 36) & 0x20000000) != 0 ? 1 : 0 });
                Console.WriteLine("section {0} rva {1:x} taille {2:x} fichier {3:x}{4}", System.Text.Encoding.ASCII.GetString(d, o, 8).TrimEnd('\0'), secs[i][0], secs[i][1], secs[i][2], secs[i][3] == 1 ? " code" : ""); }
            if (a[2].StartsWith("@")) {   // @rva : simple vidage du code a cet endroit
                long r0 = Convert.ToInt64(a[2].Substring(1), 16);
                foreach (int[] s in secs) if (r0 >= s[0] && r0 < s[0] + s[1]) {
                    int j0 = (int)(r0 - s[0] + s[2]), j1 = Math.Min(d.Length, j0 + before);
                    for (int j = j0; j < j1; j += 16) { string line = (j - s[2] + s[0]).ToString("x8") + " "; for (int k = j; k < j + 16 && k < j1; k++) line += " " + d[k].ToString("x2"); Console.WriteLine(line); }
                    for (int j = j0; j + 8 <= j1; j++) if (d[j + 4] == 0x70 && d[j + 5] == 0 && d[j + 6] == 0 && d[j + 7] == 0 && d[j + 3] < 8)
                        Console.WriteLine("  adresse du jeu a {0:x} : main+{1:x}", j - s[2] + s[0], BitConverter.ToUInt32(d, j));
                }
                return 0;
            }
            int at = -1;
            for (int i = 0; i + t.Length <= d.Length && at < 0; i++) { int k = 0; while (k < t.Length && d[i + k] == t[k]) k++; if (k == t.Length) at = i; }
            if (at < 0) { Console.WriteLine("texte absent"); return 1; }
            while (at > 0 && d[at - 1] >= 0x20 && d[at - 1] < 0x7f) at--;
            long rva = -1; foreach (int[] s in secs) if (at >= s[2] && at < s[2] + s[1]) rva = at - s[2] + s[0];
            Console.WriteLine("texte a la position {0:x} du fichier, rva {1:x}", at, rva);
            foreach (int[] s in secs) if (s[3] == 1) fixed (byte* p = d) {
                for (int i = s[2]; i + 4 <= s[2] + s[1] && i + 4 <= d.Length; i++) {
                    long r = i - s[2] + s[0];
                    if (r + 4 + *(int*)(p + i) != rva) continue;
                    Console.WriteLine("reference au rva {0:x}", r);
                    int a0 = Math.Max(s[2], i - before), a1 = Math.Min(d.Length, i + after);
                    for (int j = a0; j < a1; j += 16) { string line = (j - s[2] + s[0]).ToString("x8") + " "; for (int k = j; k < j + 16 && k < a1; k++) line += " " + d[k].ToString("x2"); Console.WriteLine(line); }
                    for (int j = a0; j + 8 <= a1; j++) if (d[j + 4] == 0x70 && d[j + 5] == 0 && d[j + 6] == 0 && d[j + 7] == 0 && d[j + 3] < 8)
                        Console.WriteLine("  adresse du jeu a {0:x} : main+{1:x}", j - s[2] + s[0], BitConverter.ToUInt32(d, j));
                }
            }
        } else if (mode == "joueur") {
            // le chemin que suit le jeu lui-meme (version 1.4.3) pour ecrire « the player at » dans son journal
            byte[] b = new byte[16]; IntPtr got;
            Func<long, long> P = ad => ad != 0 && ReadProcessMemory(h, (IntPtr)ad, b, (IntPtr)8, out got) ? BitConverter.ToInt64(b, 0) : 0;
            Func<long, int> I = ad => ad != 0 && ReadProcessMemory(h, (IntPtr)ad, b, (IntPtr)4, out got) ? BitConverter.ToInt32(b, 0) : 0;
            long p0 = P(0x7003add238), p1 = P(p0 + 0x1e8); int n = I(p1 + 0x50); long p2 = P(p1 + 0x58), p3 = P(p2 + 0x68); int m = I(p3 + 0x20); long p4 = P(p3 + 0x28);
            Console.WriteLine("p0 {0:x} p1 {1:x} n {2} p2 {3:x} p3 {4:x} m {5} p4 {6:x}", p0, p1, n, p2, p3, m, p4);
            for (int i = 0; i < m && i < 64; i++) {
                long q = P(p4 + 8 + i * 0x70), actor = P(q + 0x40), name = P(actor + 0x218); if (name == 0) continue;
                byte[] s = new byte[32]; ReadProcessMemory(h, (IntPtr)name, s, (IntPtr)32, out got); int len = Array.IndexOf(s, (byte)0); if (len < 0) len = 32;
                byte[] f = new byte[12]; ReadProcessMemory(h, (IntPtr)(actor + 0x2b4), f, (IntPtr)12, out got);
                Console.WriteLine("{0,2} acteur {1:x} {2,-24} {3} {4} {5}", i, actor, System.Text.Encoding.ASCII.GetString(s, 0, len), BitConverter.ToSingle(f, 0).ToString("F3", ci), BitConverter.ToSingle(f, 4).ToString("F3", ci), BitConverter.ToSingle(f, 8).ToString("F3", ci));
            }
        } else if (mode == "listes") {
            // sonde.exe listes [detail] : toutes les listes d'acteurs voisines de celle du joueur (meme chemin, autre rang)
            byte[] b = new byte[16]; IntPtr got; bool detail = a.Length > 1;
            Func<long, long> P = ad => ad > 0x10000 && ReadProcessMemory(h, (IntPtr)ad, b, (IntPtr)8, out got) ? BitConverter.ToInt64(b, 0) : 0;
            Func<long, int> I = ad => ad > 0x10000 && ReadProcessMemory(h, (IntPtr)ad, b, (IntPtr)4, out got) ? BitConverter.ToInt32(b, 0) : 0;
            long p1 = P(P(0x7003add238) + 0x1e8); int n = I(p1 + 0x50); long p2 = P(p1 + 0x58); int total = 0;
            var kinds = new SortedDictionary<string, int>();
            for (int li = 0; li < n && li < 256; li++) {
                long p3 = P(p2 + li * 8); int m = I(p3 + 0x20); long p4 = P(p3 + 0x28); if (p3 == 0 || m <= 0 || m > 20000) { Console.WriteLine("liste {0,2} : vide ou illisible (m {1})", li, m); continue; }
                int named = 0; string sample = "";
                for (int i = 0; i < m; i++) {
                    long actor = P(P(p4 + 8 + i * 0x70) + 0x40), name = P(actor + 0x218); if (name == 0) continue;
                    byte[] s = new byte[48]; if (!ReadProcessMemory(h, (IntPtr)name, s, (IntPtr)48, out got)) continue;
                    int len = Array.IndexOf(s, (byte)0); if (len <= 0) continue; bool ok = true; for (int k = 0; k < len; k++) if (s[k] < 0x20 || s[k] > 0x7e) ok = false; if (!ok) continue;
                    string nm = System.Text.Encoding.ASCII.GetString(s, 0, len); named++; total++;
                    int c; kinds.TryGetValue(nm, out c); kinds[nm] = c + 1;
                    byte[] f = new byte[12]; ReadProcessMemory(h, (IntPtr)(actor + 0x2b4), f, (IntPtr)12, out got);
                    if (detail) Console.WriteLine("  {0,2}/{1,-4} {2,-40} {3,9:F1} {4,9:F1} {5,9:F1}", li, i, nm, BitConverter.ToSingle(f, 0), BitConverter.ToSingle(f, 4), BitConverter.ToSingle(f, 8));
                    else if (named <= 4) sample += " " + nm;
                }
                if (!detail) Console.WriteLine("liste {0,2} : {1,4} elements, {2,4} acteurs nommes :{3}", li, m, named, sample);
            }
            Console.WriteLine(total + " acteurs, " + kinds.Count + " sortes");
            if (!detail) { var top = new List<KeyValuePair<string, int>>(kinds); top.Sort((x, y) => y.Value.CompareTo(x.Value)); for (int i = 0; i < top.Count && i < 60; i++) Console.Write(top[i].Key + " x" + top[i].Value + "  "); Console.WriteLine(); }
        } else if (mode == "table") {
            // sonde.exe table adresse pas avant apres [detail] : lit une table de pointeurs d'acteurs (un tous les « pas » octets)
            long at = Convert.ToInt64(a[1], 16), pas = Convert.ToInt64(a[2], 16); int before = int.Parse(a[3]), after = int.Parse(a[4]); bool detail = a.Length > 5;
            byte[] b = new byte[16]; IntPtr got; int found = 0; var kinds = new SortedDictionary<string, int>();
            for (int i = -before; i <= after; i++) {
                long e = at + i * pas;
                if (!ReadProcessMemory(h, (IntPtr)e, b, (IntPtr)16, out got)) { if (detail) Console.WriteLine("{0,5} illisible", i); continue; }
                long actor = BitConverter.ToInt64(b, 0), id = BitConverter.ToInt64(b, 8); string nm = "";
                if (actor > 0x10000 && ReadProcessMemory(h, (IntPtr)(actor + 0x218), b, (IntPtr)8, out got)) {
                    long name = BitConverter.ToInt64(b, 0); byte[] s = new byte[48];
                    if (name > 0x10000 && ReadProcessMemory(h, (IntPtr)name, s, (IntPtr)48, out got)) { int len = Array.IndexOf(s, (byte)0); bool ok = len > 0; for (int k = 0; k < len; k++) if (s[k] < 0x20 || s[k] > 0x7e) ok = false; if (ok) nm = System.Text.Encoding.ASCII.GetString(s, 0, len); }
                }
                if (nm != "") { found++; int c; kinds.TryGetValue(nm, out c); kinds[nm] = c + 1; }
                if (detail) {
                    byte[] f = new byte[12]; if (nm != "") ReadProcessMemory(h, (IntPtr)(actor + 0x2b4), f, (IntPtr)12, out got);
                    Console.WriteLine("{0,5} {1:x12} id {2,-8:x} {3,-44} {4,9:F1} {5,9:F1} {6,9:F1}", i, actor, id, nm, BitConverter.ToSingle(f, 0), BitConverter.ToSingle(f, 4), BitConverter.ToSingle(f, 8));
                }
            }
            Console.WriteLine(found + " acteurs nommes, " + kinds.Count + " sortes");
            if (!detail) { var top = new List<KeyValuePair<string, int>>(kinds); top.Sort((x, y) => y.Value.CompareTo(x.Value)); foreach (var kv in top) Console.Write(kv.Key + " x" + kv.Value + "  "); Console.WriteLine(); }
        } else if (mode == "tableau") {
            // sonde.exe tableau fenetre min a1 a2 ... : endroits ou des pointeurs vers plusieurs de ces adresses se cotoient
            long win = Convert.ToInt64(a[1], 16); int min = int.Parse(a[2]);
            var T = new List<long>(); for (int i = 3; i < a.Length; i++) T.Add(Convert.ToInt64(a[i], 16));
            long lo = long.MaxValue, hi = 0; foreach (long t in T) { lo = Math.Min(lo, t); hi = Math.Max(hi, t); }
            var hits = new List<long[]>();
            Parcourir(Zones(false), (addr, buf, n) => {
                fixed (byte* p = buf) for (int i = 0; i + 8 <= n; i += 8) {
                    long v = *(long*)(p + i); if (v < lo || v > hi) continue;
                    int k = T.IndexOf(v); if (k >= 0) hits.Add(new long[] { addr + i, k });
                }
            });
            hits.Sort((x, y) => x[0].CompareTo(y[0]));
            Console.WriteLine(hits.Count + " pointeurs");
            for (int i = 0; i < hits.Count; ) {
                int j = i; var seen = new HashSet<long>();
                while (j < hits.Count && hits[j][0] - hits[i][0] <= win) { seen.Add(hits[j][1]); j++; }
                if (seen.Count >= min) {
                    string s = hits[i][0].ToString("x") + " :";
                    for (int k = i; k < j && k < i + 24; k++) s += " +" + (hits[k][0] - hits[i][0]).ToString("x") + "=" + hits[k][1];
                    Console.WriteLine(s); i = j;
                } else i++;
            }
        } else if (mode == "pointeurs") {
            long ad = Convert.ToInt64(a[1], 16), back = a.Length > 2 ? Convert.ToInt64(a[2], 16) : 0; int found = 0;
            Parcourir(Zones(false), (addr, buf, n) => {
                fixed (byte* p = buf) for (int i = 0; i + 8 <= n; i += 8) {
                    long v = *(long*)(p + i);
                    if (v <= ad && v >= ad - back && found++ < 200) Console.WriteLine("{0:x12} -> {1:x12} (+{2:x})", addr + i, v, ad - v);
                }
            });
            Console.WriteLine(found + " pointeurs");
        } else if (mode == "octets") {
            // sonde.exe octets <hexa> [pas] : cherche une suite d'octets dans la memoire inscriptible (pas : alignement, 4 par defaut)
            string hx = a[1]; byte[] pat = new byte[hx.Length / 2]; for (int i = 0; i < pat.Length; i++) pat[i] = Convert.ToByte(hx.Substring(i * 2, 2), 16);
            int step = a.Length > 2 ? int.Parse(a[2]) : 4, found = 0;
            Parcourir(Zones(true), (addr, buf, n) => {
                for (int i = 0; i + pat.Length <= n && i < (1 << 24); i += step) {
                    if (buf[i] != pat[0] || buf[i + 1] != pat[1]) continue;
                    int k = 2; while (k < pat.Length && buf[i + k] == pat[k]) k++;
                    if (k == pat.Length && found++ < 200) Console.WriteLine("{0:x12}", addr + i);
                }
            });
            Console.WriteLine(found + " fois");
        } else if (mode == "donnees") {
            // sonde.exe donnees [type hachage] : tables des drapeaux du jeu (GameData). Le gestionnaire est pointe par main + 0x3ad66b0 ;
            // a +8 commencent 12 blocs de 0x60 octets, un par type (0 Bool ... 11 Vector3Array) : +8 nombre, +0x10 entrees, +0x18 table
            // de hachage { u32 hachage, u32 indice }, +0x24 nombre de cases de cette table.
            byte[] q = new byte[8]; IntPtr got;
            if (!ReadProcessMemory(h, (IntPtr)(0x7000000000 + 0x3ad66b0), q, (IntPtr)8, out got)) { Console.WriteLine("illisible"); return 1; }
            long mgr = BitConverter.ToInt64(q, 0); Console.WriteLine("gestionnaire {0:x}", mgr);
            byte[] tb = new byte[12 * 0x60]; ReadProcessMemory(h, (IntPtr)(mgr + 8), tb, (IntPtr)tb.Length, out got);
            int want = a.Length > 2 ? int.Parse(a[1]) : -1; uint wh = a.Length > 2 ? Convert.ToUInt32(a[2], 16) : 0;
            for (int ty = 0; ty < 12; ty++) {
                int cnt = BitConverter.ToInt32(tb, ty * 0x60 + 8), slots = BitConverter.ToInt32(tb, ty * 0x60 + 0x24); long ent = BitConverter.ToInt64(tb, ty * 0x60 + 0x10), hs = BitConverter.ToInt64(tb, ty * 0x60 + 0x18);
                // taille d une entree : distance jusqu au retour du meme pointeur de table virtuelle
                byte[] e = new byte[0x200]; ReadProcessMemory(h, (IntPtr)ent, e, (IntPtr)e.Length, out got); long v0 = BitConverter.ToInt64(e, 0); int size = 0;
                for (int o = 8; o + 8 <= e.Length; o += 8) if (BitConverter.ToInt64(e, o) == v0) { size = o; break; }
                Console.WriteLine("type {0,2} : {1,6} entrees a {2:x} (taille 0x{3:x}), hachage a {4:x} ({5} cases)", ty, cnt, ent, size, hs, slots);
                if (ty != want || slots <= 0 || slots > 1 << 22) continue;
                byte[] ht = new byte[slots * 8]; ReadProcessMemory(h, (IntPtr)hs, ht, (IntPtr)ht.Length, out got);
                for (int s = 0; s < slots; s++) if (BitConverter.ToUInt32(ht, s * 8) == wh) {
                    int idx = BitConverter.ToInt32(ht, s * 8 + 4); long ea = ent + (long)idx * (size > 0 ? size : 0x60); Console.WriteLine("  indice {0} -> entree {1:x}", idx, ea);
                    byte[] b = new byte[size > 0 ? size : 0x60]; ReadProcessMemory(h, (IntPtr)ea, b, (IntPtr)b.Length, out got);
                    for (int i = 0; i < b.Length; i += 16) { var sb = new System.Text.StringBuilder(); for (int k = 0; k < 16 && i + k < b.Length; k++) sb.Append(b[i + k].ToString("x2")).Append(k % 4 == 3 ? "  " : " "); Console.WriteLine("  +{0:x2}  {1}", i, sb); }
                }
            }
        } else if (mode == "ecarts") {
            // sonde.exe ecarts : drapeaux simples dont les deux exemplaires de la valeur different (Bool, Int, Float, Enum)
            byte[] q = new byte[8]; IntPtr got; ReadProcessMemory(h, (IntPtr)(0x7000000000 + 0x3ad66b0), q, (IntPtr)8, out got);
            long mgr = BitConverter.ToInt64(q, 0); byte[] tb = new byte[12 * 0x60]; ReadProcessMemory(h, (IntPtr)(mgr + 8), tb, (IntPtr)tb.Length, out got);
            int[] types = { 0, 2, 4, 6 }, sizes = { 0x18, 0x28, 0x28, 0x38 }, offA = { 0x16, 0x1c, 0x1c, 0x1c }, offB = { 0x17, 0x20, 0x20, 0x20 }, len = { 1, 4, 4, 4 };
            for (int k = 0; k < 4; k++) {
                int ty = types[k], cnt = BitConverter.ToInt32(tb, ty * 0x60 + 8), slots = BitConverter.ToInt32(tb, ty * 0x60 + 0x24); long ent = BitConverter.ToInt64(tb, ty * 0x60 + 0x10), hs = BitConverter.ToInt64(tb, ty * 0x60 + 0x18);
                byte[] e = new byte[cnt * sizes[k]]; ReadProcessMemory(h, (IntPtr)ent, e, (IntPtr)e.Length, out got);
                byte[] ht = new byte[slots * 8]; ReadProcessMemory(h, (IntPtr)hs, ht, (IntPtr)ht.Length, out got);
                var name = new Dictionary<int, uint>(); for (int s = 0; s < slots; s++) { uint hh = BitConverter.ToUInt32(ht, s * 8); if (hh != 0) name[BitConverter.ToInt32(ht, s * 8 + 4)] = hh; }
                int diff = 0;
                for (int i = 0; i < cnt; i++) { bool same = true; for (int b = 0; b < len[k]; b++) if (e[i * sizes[k] + offA[k] + b] != e[i * sizes[k] + offB[k] + b]) same = false;
                    if (!same && diff++ < 12) { uint hh; name.TryGetValue(i, out hh); Console.WriteLine("  type {0} indice {1} hachage {2:x8} : A {3} B {4}  drapeaux {5:x}", ty, i, hh, len[k] == 1 ? e[i * sizes[k] + offA[k]] : BitConverter.ToUInt32(e, i * sizes[k] + offA[k]), len[k] == 1 ? e[i * sizes[k] + offB[k]] : BitConverter.ToUInt32(e, i * sizes[k] + offB[k]), BitConverter.ToUInt32(e, i * sizes[k] + 8)); } }
                Console.WriteLine("type {0} : {1} entrees, {2} avec A different de B", ty, cnt, diff);
            }
        } else if (mode == "vide") {
            // sonde.exe vide <adresse> [octets] : vidage hexadecimal
            long ad = Convert.ToInt64(a[1], 16); int n = a.Length > 2 ? int.Parse(a[2]) : 128; byte[] b = new byte[n]; IntPtr got;
            if (!ReadProcessMemory(h, (IntPtr)ad, b, (IntPtr)b.Length, out got)) { Console.WriteLine("illisible"); return 1; }
            for (int i = 0; i < n; i += 16) { var sb = new System.Text.StringBuilder(); for (int k = 0; k < 16 && i + k < n; k++) sb.Append(b[i + k].ToString("x2")).Append(k % 4 == 3 ? "  " : " "); Console.WriteLine("{0:x12}  {1}", ad + i, sb); }
        }
        Console.Error.WriteLine(sw.ElapsedMilliseconds + " ms");
        return 0;
    }
}
