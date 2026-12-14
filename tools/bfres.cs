// Lecture d'un BFRES version 10 (modèles de TotK) une fois ses tampons décodés par McFile.DecompressMC.
// Ne lit que ce qui sert à la carte : squelette, tampons de sommets, formes et leurs maillages (niveaux de détail).
using System;
using System.Collections.Generic;
using System.Text;

public class BfAttr { public string Name; public int Format, Offset, Buffer; }
public class BfVtx { public int Count; public List<BfAttr> Attrs = new List<BfAttr>(); public int[] BufPos, Stride, Size; public int Influence;
    public BfAttr Find(string n) { foreach (BfAttr a in Attrs) if (a.Name == n) return a; return null; } }
public class BfMesh { public int Offset, Format, Count, First, Prim; }
public class BfShape { public string Name; public int Vtx, Material, Bone, SkinCount; public List<BfMesh> Meshes = new List<BfMesh>(); public float[] Box = new float[6]; public int SkinIdx; }
public class BfBone { public string Name; public int Parent; public uint Flags; public float[] S = new float[3], R = new float[4], T = new float[3]; public double[] World; }
public class BfModel { public string Name; public List<BfVtx> Vtx = new List<BfVtx>(); public List<BfShape> Shapes = new List<BfShape>();
    public List<BfBone> Bones = new List<BfBone>(); public List<string> Materials = new List<string>(), Albedo = new List<string>(), Samplers = new List<string>(); public List<int> Seal = new List<int>(); public int[] MatrixToBone = new int[0]; }

public class Bfres {
    public byte[] D; public int Base;
    public List<BfModel> Models = new List<BfModel>();

    int U16(int o) { return BitConverter.ToUInt16(D, o); }
    int I32(int o) { return BitConverter.ToInt32(D, o); }
    float F(int o) { return BitConverter.ToSingle(D, o); }
    string Str(int o) { if (o <= 0 || o + 2 > D.Length) return ""; int n = U16(o); return Encoding.UTF8.GetString(D, o + 2, n); }

    // d : fichier décodé ; bufferBase : début des tampons (décalage du tampon d'indices rendu par DecompressMC).
    public Bfres(byte[] d, int bufferBase) {
        D = d; Base = bufferBase;
        if (d[0] != 'F' || d[1] != 'R' || d[2] != 'E' || d[3] != 'S') throw new Exception("pas un BFRES");
        int arr = I32(0x28), count = U16(0xDC);
        for (int m = 0; m < count; m++) {
            int o = arr + m * 0x88;
            if (d[o] != 'F' || d[o + 1] != 'M' || d[o + 2] != 'D' || d[o + 3] != 'L') throw new Exception("FMDL attendu en " + o.ToString("X"));
            BfModel M = new BfModel(); M.Name = Str(I32(o + 8));
            int skl = I32(o + 0x18), vArr = I32(o + 0x20), sArr = I32(o + 0x28), mArr = I32(o + 0x38);
            int nV = U16(o + 0x68), nS = U16(o + 0x6A), nM = U16(o + 0x6C);
            if (skl != 0) {
                int bArr = I32(skl + 0x10), nB = U16(skl + 0x38), nSmooth = U16(skl + 0x3A), nRigid = U16(skl + 0x3C), m2b = I32(skl + 0x18);
                for (int b = 0; b < nB; b++) {
                    int q = bArr + b * 0x58; BfBone B = new BfBone();
                    B.Name = Str(I32(q)); B.Parent = (short)U16(q + 0x22); B.Flags = (uint)I32(q + 0x2C);
                    for (int k = 0; k < 3; k++) { B.S[k] = F(q + 0x30 + 4 * k); B.T[k] = F(q + 0x4C + 4 * k); }
                    for (int k = 0; k < 4; k++) B.R[k] = F(q + 0x3C + 4 * k);
                    M.Bones.Add(B);
                }
                if (m2b != 0) { M.MatrixToBone = new int[nSmooth + nRigid]; for (int k = 0; k < M.MatrixToBone.Length; k++) M.MatrixToBone[k] = U16(m2b + 2 * k); }
                foreach (BfBone B in M.Bones) World(M, B, 0);
            }
            for (int v = 0; v < nV; v++) {
                int q = vArr + v * 0x58; BfVtx V = new BfVtx();
                int aArr = I32(q + 8), sizes = I32(q + 0x30), strides = I32(q + 0x38), nA = D[q + 0x4C], nBuf = D[q + 0x4D];
                V.Count = I32(q + 0x50); V.Influence = D[q + 0x54];
                for (int a = 0; a < nA; a++) {
                    int r = aArr + a * 0x10; BfAttr A = new BfAttr();
                    A.Name = Str(I32(r)); A.Format = (D[r + 8] << 8) | D[r + 9]; A.Offset = U16(r + 0xC); A.Buffer = U16(r + 0xE);
                    V.Attrs.Add(A);
                }
                V.BufPos = new int[nBuf]; V.Stride = new int[nBuf]; V.Size = new int[nBuf];
                int pos = Base + I32(q + 0x48);
                for (int b = 0; b < nBuf; b++) {
                    V.Size[b] = I32(sizes + b * 0x10); V.Stride[b] = I32(strides + b * 0x10);
                    V.BufPos[b] = pos; pos = (pos + V.Size[b] + 7) & ~7;
                }
                M.Vtx.Add(V);
            }
            for (int s = 0; s < nS; s++) {
                int q = sArr + s * 0x60; BfShape S = new BfShape();
                S.Name = Str(I32(q + 8)); S.Vtx = (I32(q + 0x10) - vArr) / 0x58;
                S.Material = U16(q + 0x52); S.Bone = U16(q + 0x54); S.SkinCount = D[q + 0x5A];
                int mesh = I32(q + 0x18), nMesh = D[q + 0x5B], box = I32(q + 0x38);
                for (int k = 0; k < nMesh; k++) {
                    int r = mesh + k * 0x38; BfMesh X = new BfMesh();
                    X.Offset = Base + I32(r + 0x20); X.Prim = I32(r + 0x24); X.Format = I32(r + 0x28); X.Count = I32(r + 0x2C); X.First = I32(r + 0x30);
                    S.Meshes.Add(X);
                }
                if (box != 0) for (int k = 0; k < 6; k++) S.Box[k] = F(box + 4 * k);
                M.Shapes.Add(S);
            }
            for (int k = 0; k < nM; k++) {
                int q = mArr + k * 0xB0;
                M.Materials.Add(Str(I32(q + 8)));
                // Texture de couleur du matériau : celle de l'échantillonneur « _a0 » (les noms de textures, en +0x20, sont dans
                // l'ordre des échantillonneurs du dictionnaire en +0x38 ; leur nombre est en +0xA3), sinon la première « _Alb ».
                int nT = D[q + 0xA3], tArr = I32(q + 0x20), dict = I32(q + 0x38); string alb = "";
                if (tArr > 0 && dict > 0) {
                    int nd = I32(dict + 4);
                    for (int t = 0; t < nd && t < nT; t++) if (Str(I32(dict + 8 + (t + 1) * 16 + 8)) == "_a0") alb = Str(I32(tArr + t * 8));
                }
                if (alb == "" && tArr > 0) for (int t = 0; t < nT && alb == ""; t++) { string tn = Str(I32(tArr + t * 8)); if (tn.EndsWith("_Alb")) alb = tn; }
                M.Albedo.Add(alb);
                // tous les échantillonneurs du matériau, « nom=texture » (pour dragon3d.exe info)
                string all = "";
                if (tArr > 0 && dict > 0) { int nd = I32(dict + 4); for (int t = 0; t < nd && t < nT; t++) all += (t > 0 ? " " : "") + Str(I32(dict + 8 + (t + 1) * 16 + 8)) + "=" + Str(I32(tArr + t * 8)); }
                M.Samplers.Add(all);
                // Infos de rendu du matériau (+0x40 : pointeurs de chaînes, dans l'ordre fixé par le shader). La troisième vaut
                // « seal » pour les calques que le jeu plaque sur une autre surface (fissures, coulures, peintures…) et
                // « no_setting » sinon : dessinés comme le reste, ces calques se battent en profondeur avec leur support.
                // Plus loin vient le mode de rendu : « opaque », « mask » (découpé), « translucent » (fondu) ou « custom ».
                // Seal : 0 = pas un calque, 1 = calque opaque ou découpé, 2 = calque fondu.
                int rv = I32(q + 0x40); bool seal = false, fade = false;
                if (rv > 0) for (int t = 0; t < 24 && rv + t * 8 + 8 <= D.Length; t++) {
                    int sp = I32(rv + t * 8); if (sp <= 0 || sp + 2 > D.Length) break;
                    int sl = U16(sp); if (sl == 0 || sl > 64 || sp + 2 + sl > D.Length) break;
                    string sv = System.Text.Encoding.ASCII.GetString(D, sp + 2, sl);
                    if (sv == "seal") seal = true; else if (sv == "translucent") fade = true;
                }
                M.Seal.Add(!seal ? 0 : fade ? 2 : 1);
            }
            Models.Add(M);
        }
    }

    // Matrice monde d'un os (3 x 4, lignes), composée avec celle de son parent.
    static double[] World(BfModel M, BfBone B, int depth) {
        if (B.World != null) return B.World;
        double[] r = new double[9];
        if ((B.Flags & 0x1000) != 0) {      // angles d'Euler XYZ (rotation X puis Y puis Z)
            double cx = Math.Cos(B.R[0]), sx = Math.Sin(B.R[0]), cy = Math.Cos(B.R[1]), sy = Math.Sin(B.R[1]), cz = Math.Cos(B.R[2]), sz = Math.Sin(B.R[2]);
            r[0] = cy * cz; r[1] = sx * sy * cz - cx * sz; r[2] = cx * sy * cz + sx * sz;
            r[3] = cy * sz; r[4] = sx * sy * sz + cx * cz; r[5] = cx * sy * sz - sx * cz;
            r[6] = -sy;     r[7] = sx * cy;                r[8] = cx * cy;
        } else {
            double x = B.R[0], y = B.R[1], z = B.R[2], w = B.R[3];
            r[0] = 1 - 2 * (y * y + z * z); r[1] = 2 * (x * y - z * w); r[2] = 2 * (x * z + y * w);
            r[3] = 2 * (x * y + z * w); r[4] = 1 - 2 * (x * x + z * z); r[5] = 2 * (y * z - x * w);
            r[6] = 2 * (x * z - y * w); r[7] = 2 * (y * z + x * w); r[8] = 1 - 2 * (x * x + y * y);
        }
        double[] l = new double[12];
        for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) l[i * 4 + j] = r[i * 3 + j] * B.S[j]; l[i * 4 + 3] = B.T[i]; }
        if (B.Parent >= 0 && B.Parent < M.Bones.Count && depth < 64) l = Mul(World(M, M.Bones[B.Parent], depth + 1), l);
        B.World = l;
        return l;
    }
    public static double[] Mul(double[] a, double[] b) {
        double[] c = new double[12];
        for (int i = 0; i < 3; i++) {
            for (int j = 0; j < 4; j++) c[i * 4 + j] = a[i * 4] * b[j] + a[i * 4 + 1] * b[4 + j] + a[i * 4 + 2] * b[8 + j];
            c[i * 4 + 3] += a[i * 4 + 3];
        }
        return c;
    }

    // Demi-flottant -> flottant.
    public static float Half(int h) {
        int e = (h >> 10) & 0x1f, m = h & 0x3ff; double v;
        if (e == 0) v = m / 16777216.0; else if (e == 31) v = m == 0 ? double.PositiveInfinity : double.NaN; else v = (1 + m / 1024.0) * Math.Pow(2, e - 15);
        return (float)((h & 0x8000) != 0 ? -v : v);
    }
    // Lit jusqu'à 4 composantes d'un attribut pour le sommet i. Rend le nombre de composantes, 0 si le format est inconnu.
    public int Read(BfVtx V, BfAttr A, int i, float[] o) {
        int p = V.BufPos[A.Buffer] + i * V.Stride[A.Buffer] + A.Offset;
        switch (A.Format) {
            case 0x0515: for (int k = 0; k < 4; k++) o[k] = Half(U16(p + 2 * k)); return 4;
            case 0x0512: for (int k = 0; k < 2; k++) o[k] = Half(U16(p + 2 * k)); return 2;
            case 0x0518: for (int k = 0; k < 3; k++) o[k] = F(p + 4 * k); return 3;
            case 0x0519: for (int k = 0; k < 4; k++) o[k] = F(p + 4 * k); return 4;
            case 0x0517: for (int k = 0; k < 2; k++) o[k] = F(p + 4 * k); return 2;
            case 0x020E: { int v = I32(p); o[0] = (v << 22 >> 22) / 511f; o[1] = (v << 12 >> 22) / 511f; o[2] = (v << 2 >> 22) / 511f; o[3] = v >> 30; return 4; }
            case 0x010E: { uint v = (uint)I32(p); o[0] = (v & 0x3ff) / 1023f; o[1] = ((v >> 10) & 0x3ff) / 1023f; o[2] = ((v >> 20) & 0x3ff) / 1023f; o[3] = (v >> 30) / 3f; return 4; }
            case 0x020B: for (int k = 0; k < 4; k++) o[k] = (sbyte)D[p + k] / 127f; return 4;
            case 0x010B: for (int k = 0; k < 4; k++) o[k] = D[p + k] / 255f; return 4;
            case 0x030B: for (int k = 0; k < 4; k++) o[k] = D[p + k]; return 4;
            case 0x0109: for (int k = 0; k < 2; k++) o[k] = D[p + k] / 255f; return 2;
            case 0x0309: for (int k = 0; k < 2; k++) o[k] = D[p + k]; return 2;
            case 0x0102: o[0] = D[p] / 255f; return 1;
            case 0x0302: o[0] = D[p]; return 1;
            case 0x0112: for (int k = 0; k < 2; k++) o[k] = U16(p + 2 * k) / 65535f; return 2;
            case 0x0212: for (int k = 0; k < 2; k++) o[k] = (short)U16(p + 2 * k) / 32767f; return 2;
            case 0x0115: for (int k = 0; k < 4; k++) o[k] = U16(p + 2 * k) / 65535f; return 4;
            case 0x0215: for (int k = 0; k < 4; k++) o[k] = (short)U16(p + 2 * k) / 32767f; return 4;
            case 0x0315: for (int k = 0; k < 4; k++) o[k] = U16(p + 2 * k); return 4;
        }
        return 0;
    }
    public int Index(BfMesh X, int i) {
        if (X.Format == 1) return U16(X.Offset + 2 * i);
        if (X.Format == 2) return I32(X.Offset + 4 * i);
        return D[X.Offset + i];
    }
}
