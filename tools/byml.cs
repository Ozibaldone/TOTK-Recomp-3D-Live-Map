// Lecteur BYML (versions 2 à 7, petit-boutiste) : fichiers .byml / .bgyml / .bcett du jeu.
using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

public class BymlHash : Dictionary<string, object> { }

public static class Byml {
    // Gros-boutiste (« BY », la liste des drapeaux GameData) ou petit-boutiste (« YB », tout le reste)
    static bool BE;
    static int I32(byte[] d, int o) { return BE ? (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3] : BitConverter.ToInt32(d, o); }
    static uint U32(byte[] d, int o) { return (uint)I32(d, o); }
    static ulong U64(byte[] d, int o) { return BE ? ((ulong)U32(d, o) << 32) | U32(d, o + 4) : BitConverter.ToUInt64(d, o); }
    static int U24(byte[] d, int o) { return BE ? (d[o] << 16) | (d[o + 1] << 8) | d[o + 2] : d[o] | (d[o + 1] << 8) | (d[o + 2] << 16); }
    static float F32(byte[] d, int o) { return BitConverter.ToSingle(BitConverter.GetBytes(I32(d, o)), 0); }

    public static object Parse(byte[] d) {
        if (d.Length >= 16 && d[0] == 'B' && d[1] == 'Y') BE = true;
        else if (d.Length < 16 || d[0] != 'Y' || d[1] != 'B') throw new Exception("pas un BYML");
        else BE = false;
        string[] keys = Strings(d, I32(d, 4)), strs = Strings(d, I32(d, 8));
        int root = I32(d, 12);
        if (root == 0) return null;
        return Container(d, root, keys, strs);
    }

    static string[] Strings(byte[] d, int off) {
        if (off == 0) return new string[0];
        int n = U24(d, off + 1);
        string[] s = new string[n];
        for (int i = 0; i < n; i++) {
            int p = off + I32(d, off + 4 + i * 4), q = p;
            while (d[q] != 0) q++;
            s[i] = Encoding.UTF8.GetString(d, p, q - p);
        }
        return s;
    }

    static object Container(byte[] d, int off, string[] keys, string[] strs) {
        int type = d[off], n = U24(d, off + 1);
        if (type == 0xC0) {
            List<object> a = new List<object>(n);
            int vals = off + 4 + ((n + 3) & ~3);
            for (int i = 0; i < n; i++) a.Add(Value(d, d[off + 4 + i], vals + i * 4, keys, strs));
            return a;
        }
        if (type == 0xC1) {
            BymlHash h = new BymlHash();
            for (int i = 0; i < n; i++) {
                int e = off + 4 + i * 8, k = U24(d, e);
                h[keys[k]] = Value(d, d[e + 3], e + 4, keys, strs);
            }
            return h;
        }
        if (type >= 0x20 && type <= 0x2F) {          // dictionnaire à clés u32
            BymlHash h = new BymlHash();
            for (int i = 0; i < n; i++) {
                int e = off + 4 + i * 8;
                h["#" + U32(d, e).ToString("x8")] = Value(d, d[off + 4 + n * 8 + i], e + 4, keys, strs);
            }
            return h;
        }
        if (type >= 0x30 && type <= 0x3F) {          // dictionnaire à clés u64
            BymlHash h = new BymlHash();
            for (int i = 0; i < n; i++) {
                int e = off + 4 + i * 12;
                h["#" + U64(d, e).ToString("x16")] = Value(d, d[off + 4 + n * 12 + i], e + 8, keys, strs);
            }
            return h;
        }
        throw new Exception("conteneur BYML inconnu 0x" + type.ToString("x"));
    }

    static object Value(byte[] d, int type, int at, string[] keys, string[] strs) {
        switch (type) {
            case 0xA0: return strs[I32(d, at)];
            case 0xA1: case 0xA2: return "<binaire>";
            case 0xD0: return I32(d, at) != 0;
            case 0xD1: return I32(d, at);
            case 0xD2: return F32(d, at);
            case 0xD3: return U32(d, at);
            case 0xD4: return (long)U64(d, I32(d, at));
            case 0xD5: return U64(d, I32(d, at));
            case 0xD6: return BitConverter.Int64BitsToDouble((long)U64(d, I32(d, at)));
            case 0xFF: return null;
            default: return Container(d, I32(d, at), keys, strs);
        }
    }

    public static void Json(object o, StringBuilder sb, int indent, int maxDepth) {
        string pad = new string(' ', indent * 2);
        BymlHash h = o as BymlHash; List<object> a = o as List<object>;
        if (h != null) {
            if (maxDepth == 0) { sb.Append("{…" + h.Count + "}"); return; }
            sb.Append("{\n"); int i = 0;
            foreach (KeyValuePair<string, object> kv in h) { sb.Append(pad).Append("  \"").Append(kv.Key).Append("\": "); Json(kv.Value, sb, indent + 1, maxDepth - 1); if (++i < h.Count) sb.Append(','); sb.Append('\n'); }
            sb.Append(pad).Append('}');
        } else if (a != null) {
            if (maxDepth == 0) { sb.Append("[…" + a.Count + "]"); return; }
            bool flat = a.Count <= 4 && (a.Count == 0 || !(a[0] is BymlHash) && !(a[0] is List<object>));
            sb.Append(flat ? "[" : "[\n");
            for (int i = 0; i < a.Count; i++) { if (!flat) sb.Append(pad).Append("  "); Json(a[i], sb, indent + 1, maxDepth - 1); if (i + 1 < a.Count) sb.Append(flat ? ", " : ","); if (!flat) sb.Append('\n'); }
            sb.Append(flat ? "]" : pad + "]");
        } else if (o == null) sb.Append("null");
        else if (o is string) sb.Append('"').Append(((string)o).Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
        else if (o is bool) sb.Append((bool)o ? "true" : "false");
        else if (o is float) sb.Append(((float)o).ToString("R", CultureInfo.InvariantCulture));
        else if (o is double) sb.Append(((double)o).ToString("R", CultureInfo.InvariantCulture));
        else sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture));
    }
}

public static class BymlDump {
    // byml <chemin romfs> <sortie.json> [profondeur max]
    public static int Main(string[] a) {
        Zstd.Init(); Rom.LoadIndex();
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            byte[] b = Rom.Read(fs, a[0]);
            if (a[0].EndsWith(".zs")) b = Zstd.Decompress(b);
            StringBuilder sb = new StringBuilder();
            Byml.Json(Byml.Parse(b), sb, 0, a.Length > 2 ? int.Parse(a[2]) : 99);
            File.WriteAllText(a[1], sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine(a[0] + " -> " + sb.Length + " caracteres");
        }
        return 0;
    }
}
