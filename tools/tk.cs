using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public static class Zstd {
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool SetDllDirectory(string p);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)]
    static extern UIntPtr ZSTD_decompress(byte[] dst, UIntPtr cap, byte[] src, UIntPtr n);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)]
    static extern ulong ZSTD_getFrameContentSize(byte[] src, UIntPtr n);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)]
    static extern UIntPtr ZSTD_findFrameCompressedSize(byte[] src, UIntPtr n);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)]
    static extern uint ZSTD_isError(UIntPtr code);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr ZSTD_getErrorName(UIntPtr code);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr ZSTD_createDCtx();
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)]
    static extern UIntPtr ZSTD_decompress_usingDict(IntPtr ctx, byte[] dst, UIntPtr cap, byte[] src, UIntPtr n, byte[] dict, UIntPtr dn);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint ZSTD_getDictID_fromFrame(byte[] src, UIntPtr n);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)]
    public static extern uint ZSTD_getDictID_fromDict(byte[] dict, UIntPtr n);

    [ThreadStatic] static IntPtr ctx;
    public static Dictionary<uint, byte[]> Dicts = new Dictionary<uint, byte[]>();

    // libzstd.dll (1.5.x) : à côté des outils, sinon celle de Git for Windows (installé : prérequis de la carte).
    // Ordre : variable TOTK_ZSTD (dossier), tools\, Git for Windows (registre, git.exe du PATH, Program Files).
    static bool ready;
    public static void Init() {
        if (ready) return;
        string d = Chemins.Zstd();
        if (d != null) { SetDllDirectory(d); ready = true; return; }
        Console.Error.WriteLine("libzstd.dll introuvable. Installe Git for Windows (https://git-scm.com/download/win), qui la fournit,");
        Console.Error.WriteLine("ou copie une libzstd.dll 64 bits (1.5.x) dans " + Path.Combine(Chemins.Projet, "tools") + ".");
        Environment.Exit(3);
    }
    public static uint DictId(byte[] src) { return ZSTD_getDictID_fromFrame(src, (UIntPtr)src.Length); }
    public static byte[] Decompress(byte[] src) {
        ulong sz = ZSTD_getFrameContentSize(src, (UIntPtr)src.Length);
        if (sz > (ulong)int.MaxValue) throw new Exception("unknown content size " + sz);
        byte[] dst = new byte[(int)sz];
        uint id = DictId(src);
        UIntPtr r;
        if (id != 0) {
            byte[] d;
            if (!Dicts.TryGetValue(id, out d)) throw new Exception("missing dict " + id);
            if (ctx == IntPtr.Zero) ctx = ZSTD_createDCtx();
            r = ZSTD_decompress_usingDict(ctx, dst, (UIntPtr)dst.Length, src, (UIntPtr)src.Length, d, (UIntPtr)d.Length);
        } else {
            r = ZSTD_decompress(dst, (UIntPtr)dst.Length, src, (UIntPtr)src.Length);
        }
        if (ZSTD_isError(r) != 0) throw new Exception("zstd: " + Marshal.PtrToStringAnsi(ZSTD_getErrorName(r)));
        if ((int)r != dst.Length) Array.Resize(ref dst, (int)r);
        return dst;
    }
    // Trame zstd privee de son nombre magique (fichiers .mc) ; la taille decompressee est donnee par l'appelant.
    public static byte[] DecompressMagicless(byte[] src, int offset, int capacity) {
        int frame;
        return DecompressMagiclessFrame(src, offset, capacity, out frame);
    }
    // Idem, et rend dans frame le nombre d'octets de src occupés par la trame (ce qui suit est la section FMSH).
    public static byte[] DecompressMagiclessFrame(byte[] src, int offset, int capacity, out int frame) {
        byte[] s = new byte[src.Length - offset + 4];
        s[0] = 0x28; s[1] = 0xB5; s[2] = 0x2F; s[3] = 0xFD;
        Buffer.BlockCopy(src, offset, s, 4, src.Length - offset);
        byte[] dst = new byte[capacity];
        UIntPtr fsz = ZSTD_findFrameCompressedSize(s, (UIntPtr)s.Length);      // le fichier peut porter des octets apres la trame
        if (ZSTD_isError(fsz) != 0) throw new Exception("zstd: " + Marshal.PtrToStringAnsi(ZSTD_getErrorName(fsz)));
        frame = (int)fsz - 4;
        UIntPtr r = ZSTD_decompress(dst, (UIntPtr)dst.Length, s, fsz);
        if (ZSTD_isError(r) != 0) throw new Exception("zstd: " + Marshal.PtrToStringAnsi(ZSTD_getErrorName(r)));
        if ((int)r != dst.Length) Array.Resize(ref dst, (int)r);
        return dst;
    }
}

public class Entry { public string Path; public long Offset; public int Size; }

public static class Rom {
    public static string Root = Chemins.Jeu;      // dossier du jeu (chemins.cs : TOTK_JEU, local.ini, ou le dossier qui contient la carte)
    public static string Work = Chemins.Work;
    public static Dictionary<string, Entry> Index = new Dictionary<string, Entry>();

    // The full index.json is 43 MB; keep a small TSV with only what the map needs.
    public static void LoadIndex() {
        Chemins.VerifierJeu(); Directory.CreateDirectory(Work);
        string tsv = System.IO.Path.Combine(Work, "index-terrain.tsv");
        if (!File.Exists(tsv)) {
            string json = File.ReadAllText(System.IO.Path.Combine(Root, @"romfs\index.json"));
            Regex re = new Regex("\"path\":\\s*\"([^\"]+)\",\\s*\"offset\":\\s*(\\d+),\\s*\"size\":\\s*(\\d+)");
            StringBuilder sb = new StringBuilder();
            foreach (Match m in re.Matches(json)) {
                string p = m.Groups[1].Value;
                if (!p.StartsWith("Sound/") && !p.StartsWith("Voice/"))
                    sb.Append(p).Append('\t').Append(m.Groups[2].Value).Append('\t').Append(m.Groups[3].Value).Append('\n');
            }
            File.WriteAllText(tsv, sb.ToString());
        }
        foreach (string line in File.ReadAllLines(tsv)) {
            string[] f = line.Split('\t');
            if (f.Length < 3) continue;
            Entry e = new Entry(); e.Path = f[0]; e.Offset = long.Parse(f[1]); e.Size = int.Parse(f[2]);
            Index[e.Path] = e;
        }
    }
    public static FileStream Open() {
        return new FileStream(System.IO.Path.Combine(Root, @"romfs\romfs.bin"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
    }
    public static byte[] Read(FileStream fs, string path) {
        Entry e = Index[path];
        byte[] b = new byte[e.Size];
        fs.Position = e.Offset;
        int got = 0;
        while (got < b.Length) { int n = fs.Read(b, got, b.Length - got); if (n <= 0) throw new EndOfStreamException(); got += n; }
        return b;
    }
    // Loads the zstd dictionaries shipped in Pack/ZsDic.pack.zs (a SARC).
    public static void LoadDicts(FileStream fs) {
        if (!Index.ContainsKey("Pack/ZsDic.pack.zs")) return;
        byte[] sarc = Zstd.Decompress(Read(fs, "Pack/ZsDic.pack.zs"));
        foreach (KeyValuePair<string, byte[]> kv in Sarc.Files(sarc)) {
            uint id = Zstd.ZSTD_getDictID_fromDict(kv.Value, (UIntPtr)kv.Value.Length);
            Zstd.Dicts[id] = kv.Value;
        }
    }
}

public static class Sarc {
    public static Dictionary<string, byte[]> Files(byte[] d) {
        Dictionary<string, byte[]> res = new Dictionary<string, byte[]>();
        if (Encoding.ASCII.GetString(d, 0, 4) != "SARC") throw new Exception("not a SARC");
        int dataOff = BitConverter.ToInt32(d, 0x0C);
        int sfat = BitConverter.ToUInt16(d, 4);
        int count = BitConverter.ToUInt16(d, sfat + 6);
        int nodes = sfat + 12;
        int sfnt = nodes + count * 16 + 8;
        for (int i = 0; i < count; i++) {
            int n = nodes + i * 16;
            uint attr = BitConverter.ToUInt32(d, n + 4);
            int start = BitConverter.ToInt32(d, n + 8), end = BitConverter.ToInt32(d, n + 12);
            string name = "file" + i;
            if ((attr & 0x01000000) != 0) {
                int p = sfnt + (int)(attr & 0xFFFF) * 4, q = p;
                while (d[q] != 0) q++;
                name = Encoding.ASCII.GetString(d, p, q - p);
            }
            byte[] f = new byte[end - start];
            Buffer.BlockCopy(d, dataOff + start, f, 0, f.Length);
            res[name] = f;
        }
        return res;
    }
}

public static class Program {
    public static int Main(string[] a) {
        Zstd.Init();
        Rom.LoadIndex();
        string cmd = a.Length > 0 ? a[0] : "";
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            if (cmd == "list") {
                Regex re = new Regex(a[1]);
                foreach (Entry e in Rom.Index.Values) if (re.IsMatch(e.Path)) Console.WriteLine(e.Path + "\t" + e.Offset + "\t" + e.Size);
            } else if (cmd == "get") {
                // get <romfs path> <out file> : extracts and, for .zs, decompresses
                byte[] b = Rom.Read(fs, a[1]);
                if (a[1].EndsWith(".zs")) { Console.WriteLine("dictId=" + Zstd.DictId(b)); b = Zstd.Decompress(b); }
                File.WriteAllBytes(a[2], b);
                Console.WriteLine(a[1] + " -> " + b.Length + " bytes");
            } else if (cmd == "dicts") {
                foreach (KeyValuePair<uint, byte[]> kv in Zstd.Dicts) Console.WriteLine(kv.Key + "\t" + kv.Value.Length);
            } else { Console.WriteLine("usage: tk list <regex> | get <path> <out> | dicts"); return 1; }
        }
        return 0;
    }
}
