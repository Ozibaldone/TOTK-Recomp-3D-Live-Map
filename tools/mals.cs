using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
public static class Msbt {
    // Renvoie label -> texte (balises de mise en forme retirees).
    public static Dictionary<string, string> Parse(byte[] d) {
        Dictionary<string, string> res = new Dictionary<string, string>();
        if (Encoding.ASCII.GetString(d, 0, 8) != "MsgStdBn") return res;
        List<KeyValuePair<string, int>> labels = new List<KeyValuePair<string, int>>(); List<string> texts = new List<string>();
        int pos = 0x20;
        while (pos + 16 <= d.Length) {
            string tag = Encoding.ASCII.GetString(d, pos, 4); int size = BitConverter.ToInt32(d, pos + 4), body = pos + 16;
            if (tag == "LBL1") {
                int groups = BitConverter.ToInt32(d, body);
                for (int g = 0; g < groups; g++) {
                    int n = BitConverter.ToInt32(d, body + 4 + g * 8), o = body + BitConverter.ToInt32(d, body + 8 + g * 8);
                    for (int i = 0; i < n; i++) { int len = d[o]; labels.Add(new KeyValuePair<string, int>(Encoding.ASCII.GetString(d, o + 1, len), BitConverter.ToInt32(d, o + 1 + len))); o += len + 5; }
                }
            } else if (tag == "TXT2") {
                int n = BitConverter.ToInt32(d, body);
                for (int i = 0; i < n; i++) {
                    int o = body + BitConverter.ToInt32(d, body + 4 + i * 4), end = i + 1 < n ? body + BitConverter.ToInt32(d, body + 8 + i * 4) : body + size;
                    StringBuilder sb = new StringBuilder();
                    while (o + 1 < end) {
                        char c = (char)BitConverter.ToUInt16(d, o); o += 2;
                        if (c == 0) break;
                        if (c == 0x0E) { int ps = BitConverter.ToUInt16(d, o + 4); o += 6 + ps; continue; }
                        if (c == 0x0F) { o += 4; continue; }
                        sb.Append(c);
                    }
                    texts.Add(sb.ToString());
                }
            }
            pos = body + ((size + 15) & ~15);
        }
        foreach (KeyValuePair<string, int> kv in labels) if (kv.Value < texts.Count) res[kv.Key] = texts[kv.Value];
        return res;
    }
}
public static class MalsDump {
    public static int Main(string[] a) {
        Zstd.Init(); Rom.LoadIndex();
        using (FileStream fs = Rom.Open()) {
            Rom.LoadDicts(fs);
            Dictionary<string, byte[]> files = Sarc.Files(Zstd.Decompress(Rom.Read(fs, a[0])));
            foreach (KeyValuePair<string, byte[]> kv in files) {
                if (a.Length > 1 && kv.Key.Contains(a[1])) {
                    foreach (KeyValuePair<string, string> t in Msbt.Parse(kv.Value)) Console.WriteLine(kv.Key + "\t" + t.Key + "\t" + t.Value.Replace("\n", " / "));
                } else if (a.Length == 1) Console.WriteLine(kv.Key + "\t" + kv.Value.Length);
            }
        }
        return 0;
    }
}
