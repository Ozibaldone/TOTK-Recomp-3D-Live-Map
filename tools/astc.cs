// Décodeur ASTC (LDR, blocs 2D de toute taille) + lecture des textures Switch (BNTX, TXTG).
// Écrit d'après la spécification Khronos ; aucune bibliothèque externe.
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

public static class Astc {
    // ───────── lecture de bits ─────────
    struct Block {
        public ulong Lo, Hi;
        public int Bits(int pos, int n) {
            if (n == 0) return 0;
            ulong v;
            if (pos >= 64) v = Hi >> (pos - 64);
            else if (pos == 0) v = Lo;
            else v = (Lo >> pos) | (Hi << (64 - pos));
            return (int)(v & ((1UL << n) - 1));
        }
        public Block Reversed() {
            Block r; r.Lo = Rev(Hi); r.Hi = Rev(Lo); return r;
        }
        static ulong Rev(ulong v) {
            v = ((v >> 1) & 0x5555555555555555UL) | ((v & 0x5555555555555555UL) << 1);
            v = ((v >> 2) & 0x3333333333333333UL) | ((v & 0x3333333333333333UL) << 2);
            v = ((v >> 4) & 0x0F0F0F0F0F0F0F0FUL) | ((v & 0x0F0F0F0F0F0F0F0FUL) << 4);
            v = ((v >> 8) & 0x00FF00FF00FF00FFUL) | ((v & 0x00FF00FF00FF00FFUL) << 8);
            v = ((v >> 16) & 0x0000FFFF0000FFFFUL) | ((v & 0x0000FFFF0000FFFFUL) << 16);
            return (v >> 32) | (v << 32);
        }
    }

    // ───────── suites d'entiers (BISE) ─────────
    // Une plage = (trits, quints, bits) ; nombre de niveaux = 3^t * 5^q * 2^b.
    static int IseBits(int n, int t, int q, int b) {
        if (t == 1) return (8 * n + 4) / 5 + n * b;
        if (q == 1) return (7 * n + 2) / 3 + n * b;
        return n * b;
    }

    // Décode n valeurs ; pour chaque valeur : m[i] = bits de poids faible, d[i] = trit ou quint.
    static void IseDecode(Block bl, int pos, int n, int t, int q, int b, int[] m, int[] d) {
        if (t == 1) {
            int[] tb = { 2, 2, 1, 2, 1 }, ts = { 0, 2, 4, 5, 7 };
            int T = 0;
            for (int i = 0; i < n; i++) {
                int k = i % 5;
                if (k == 0) T = 0;
                m[i] = bl.Bits(pos, b); pos += b;
                T |= bl.Bits(pos, tb[k]) << ts[k]; pos += tb[k];
                if (k == 4 || i == n - 1) {
                    int t0, t1, t2, t3, t4, C;
                    if (((T >> 2) & 7) == 7) { C = (((T >> 5) & 7) << 2) | (T & 3); t4 = 2; t3 = 2; }
                    else {
                        C = T & 0x1F;
                        if (((T >> 5) & 3) == 3) { t4 = 2; t3 = (T >> 7) & 1; }
                        else { t4 = (T >> 7) & 1; t3 = (T >> 5) & 3; }
                    }
                    if ((C & 3) == 3) { t2 = 2; t1 = (C >> 4) & 1; t0 = (((C >> 3) & 1) << 1) | (((C >> 2) & 1) & ~((C >> 3) & 1)); }
                    else if (((C >> 2) & 3) == 3) { t2 = 2; t1 = 2; t0 = C & 3; }
                    else { t2 = (C >> 4) & 1; t1 = (C >> 2) & 3; t0 = (((C >> 1) & 1) << 1) | ((C & 1) & ~((C >> 1) & 1)); }
                    int g = i - k;
                    d[g] = t0; if (g + 1 < n) d[g + 1] = t1; if (g + 2 < n) d[g + 2] = t2; if (g + 3 < n) d[g + 3] = t3; if (g + 4 < n) d[g + 4] = t4;
                }
            }
        } else if (q == 1) {
            int[] qb = { 3, 2, 2 }, qs = { 0, 3, 5 };
            int Q = 0;
            for (int i = 0; i < n; i++) {
                int k = i % 3;
                if (k == 0) Q = 0;
                m[i] = bl.Bits(pos, b); pos += b;
                Q |= bl.Bits(pos, qb[k]) << qs[k]; pos += qb[k];
                if (k == 2 || i == n - 1) {
                    int q0, q1, q2, C;
                    if (((Q >> 1) & 3) == 3 && ((Q >> 5) & 3) == 0) {
                        int n0 = (~Q) & 1;
                        q2 = ((Q & 1) << 2) | ((((Q >> 4) & 1) & n0) << 1) | (((Q >> 3) & 1) & n0);
                        q1 = 4; q0 = 4;
                    } else {
                        if (((Q >> 1) & 3) == 3) { q2 = 4; C = (((Q >> 3) & 3) << 3) | (((~(Q >> 5)) & 3) << 1) | (Q & 1); }
                        else { q2 = (Q >> 5) & 3; C = Q & 0x1F; }
                        if ((C & 7) == 5) { q1 = 4; q0 = (C >> 3) & 3; }
                        else { q1 = (C >> 3) & 3; q0 = C & 7; }
                    }
                    int g = i - k;
                    d[g] = q0; if (g + 1 < n) d[g + 1] = q1; if (g + 2 < n) d[g + 2] = q2;
                }
            }
        } else {
            for (int i = 0; i < n; i++) { m[i] = bl.Bits(pos, b); pos += b; d[i] = 0; }
        }
    }

    // ───────── déquantification ─────────
    static int UnqColor(int m, int d, int t, int q, int b) {
        if (t == 0 && q == 0) {
            // réplication de bits vers 8 bits
            int v = m << (8 - b), s = b;
            while (s < 8) { v |= v >> s; s *= 2; }
            return v & 255;
        }
        int a = m & 1, A = a != 0 ? 0x1FF : 0, B = 0, C = 0;
        int bb = (m >> 1) & 1, c = (m >> 2) & 1, dd = (m >> 3) & 1, e = (m >> 4) & 1, f = (m >> 5) & 1;
        if (t == 1) {
            switch (b) {
                case 1: C = 204; B = 0; break;
                case 2: C = 93; B = (bb << 8) | (bb << 4) | (bb << 2) | (bb << 1); break;
                case 3: C = 44; B = (c << 8) | (bb << 7) | (c << 3) | (bb << 2) | (c << 1) | bb; break;
                case 4: C = 22; B = (dd << 8) | (c << 7) | (bb << 6) | (dd << 2) | (c << 1) | bb; break;
                case 5: C = 11; B = (e << 8) | (dd << 7) | (c << 6) | (bb << 5) | (e << 1) | dd; break;
                case 6: C = 5; B = (f << 8) | (e << 7) | (dd << 6) | (c << 5) | (bb << 4) | f; break;
            }
        } else {
            switch (b) {
                case 1: C = 113; B = 0; break;
                case 2: C = 54; B = (bb << 8) | (bb << 3) | (bb << 2); break;
                case 3: C = 26; B = (c << 8) | (bb << 7) | (c << 2) | (bb << 1) | c; break;
                case 4: C = 13; B = (dd << 8) | (c << 7) | (bb << 6) | (dd << 1) | c; break;
                case 5: C = 6; B = (e << 8) | (dd << 7) | (c << 6) | (bb << 5) | e; break;
            }
        }
        int T = d * C + B;
        T ^= A;
        return (A & 0x80) | (T >> 2);
    }

    static int UnqWeight(int m, int d, int t, int q, int b) {
        int r;
        if (t == 0 && q == 0) {
            int v = m << (6 - b), s = b;
            while (s < 6) { v |= v >> s; s *= 2; }
            r = v & 63;
        } else if (b == 0) {
            r = t == 1 ? new int[] { 0, 32, 63 }[d] : new int[] { 0, 16, 32, 47, 63 }[d];
        } else {
            int a = m & 1, A = a != 0 ? 0x7F : 0, B = 0, C = 0, bb = (m >> 1) & 1, c = (m >> 2) & 1;
            if (t == 1) {
                switch (b) {
                    case 1: C = 50; break;
                    case 2: C = 23; B = (bb << 6) | (bb << 2) | bb; break;
                    case 3: C = 11; B = (c << 6) | (bb << 5) | (c << 1) | bb; break;
                }
            } else {
                switch (b) {
                    case 1: C = 28; break;
                    case 2: C = 11; B = (bb << 6) | (bb << 1); break;
                }
            }
            int T = d * C + B;
            T ^= A;
            r = (A & 0x20) | (T >> 2);
        }
        if (r > 32) r++;
        return r;
    }

    // plages de poids : indice = (R - 2) + 6 * H
    static readonly int[][] WeightRanges = {
        new[]{0,0,1}, new[]{1,0,0}, new[]{0,0,2}, new[]{0,1,0}, new[]{1,0,1}, new[]{0,0,3},
        new[]{0,1,1}, new[]{1,0,2}, new[]{0,0,4}, new[]{0,1,2}, new[]{1,0,3}, new[]{0,0,5} };
    // plages de couleur, de la plus fine à la plus grossière
    static readonly int[][] ColorRanges = {
        new[]{0,0,8}, new[]{1,0,6}, new[]{0,1,5}, new[]{0,0,7}, new[]{1,0,5}, new[]{0,1,4}, new[]{0,0,6}, new[]{1,0,4}, new[]{0,1,3},
        new[]{0,0,5}, new[]{1,0,3}, new[]{0,1,2}, new[]{0,0,4}, new[]{1,0,2}, new[]{0,1,1}, new[]{0,0,3}, new[]{1,0,1} };

    // ───────── partitions ─────────
    static uint Hash52(uint p) {
        p ^= p >> 15; p -= p << 17; p += p << 7; p += p << 4; p ^= p >> 5; p += p << 16; p ^= p >> 7; p ^= p >> 3; p ^= p << 6; p ^= p >> 17;
        return p;
    }
    static int SelectPartition(int seed, int x, int y, int count, bool small) {
        if (small) { x <<= 1; y <<= 1; }
        seed += (count - 1) * 1024;
        uint r = Hash52((uint)seed);
        int s1 = (int)(r & 0xF), s2 = (int)((r >> 4) & 0xF), s3 = (int)((r >> 8) & 0xF), s4 = (int)((r >> 12) & 0xF);
        int s5 = (int)((r >> 16) & 0xF), s6 = (int)((r >> 20) & 0xF), s7 = (int)((r >> 24) & 0xF), s8 = (int)((r >> 28) & 0xF);
        s1 *= s1; s2 *= s2; s3 *= s3; s4 *= s4; s5 *= s5; s6 *= s6; s7 *= s7; s8 *= s8;
        int sh1, sh2;
        if ((seed & 1) != 0) { sh1 = (seed & 2) != 0 ? 4 : 5; sh2 = count == 3 ? 6 : 5; }
        else { sh1 = count == 3 ? 6 : 5; sh2 = (seed & 2) != 0 ? 4 : 5; }
        s1 >>= sh1; s2 >>= sh2; s3 >>= sh1; s4 >>= sh2; s5 >>= sh1; s6 >>= sh2; s7 >>= sh1; s8 >>= sh2;
        int a = (int)((uint)(s1 * x + s2 * y) + (r >> 14)) & 0x3F;
        int b = (int)((uint)(s3 * x + s4 * y) + (r >> 10)) & 0x3F;
        int c = (int)((uint)(s5 * x + s6 * y) + (r >> 6)) & 0x3F;
        int d = (int)((uint)(s7 * x + s8 * y) + (r >> 2)) & 0x3F;
        if (count < 4) d = 0;
        if (count < 3) c = 0;
        if (a >= b && a >= c && a >= d) return 0;
        if (b >= c && b >= d) return 1;
        if (c >= d) return 2;
        return 3;
    }

    // ───────── extrémités de couleur ─────────
    static void Bts(ref int a, ref int b) {
        b >>= 1; b |= a & 0x80; a >>= 1; a &= 0x3F; if ((a & 0x20) != 0) a -= 0x40;
    }
    static int Cl(int v) { return v < 0 ? 0 : v > 255 ? 255 : v; }
    static void Set(int[] e, int o, int r, int g, int b, int a) { e[o] = Cl(r); e[o + 1] = Cl(g); e[o + 2] = Cl(b); e[o + 3] = Cl(a); }
    static void SetBc(int[] e, int o, int r, int g, int b, int a) { Set(e, o, (r + b) >> 1, (g + b) >> 1, b, a); }

    // v = valeurs déquantifiées à partir de l'indice vo ; e = 8 entiers (RGBA bas, RGBA haut). Renvoie false si mode HDR.
    static bool Endpoints(int cem, int[] v, int vo, int[] e) {
        int v0 = v[vo], v1 = v[vo + 1], v2 = 0, v3 = 0, v4 = 0, v5 = 0, v6 = 0, v7 = 0;
        int n = (cem / 4 + 1) * 2;
        if (n > 2) { v2 = v[vo + 2]; v3 = v[vo + 3]; }
        if (n > 4) { v4 = v[vo + 4]; v5 = v[vo + 5]; }
        if (n > 6) { v6 = v[vo + 6]; v7 = v[vo + 7]; }
        switch (cem) {
            case 0: Set(e, 0, v0, v0, v0, 255); Set(e, 4, v1, v1, v1, 255); return true;
            case 1: { int l0 = (v0 >> 2) | (v1 & 0xC0), l1 = l0 + (v1 & 0x3F); if (l1 > 255) l1 = 255; Set(e, 0, l0, l0, l0, 255); Set(e, 4, l1, l1, l1, 255); return true; }
            case 4: Set(e, 0, v0, v0, v0, v2); Set(e, 4, v1, v1, v1, v3); return true;
            case 5: Bts(ref v1, ref v0); Bts(ref v3, ref v2); Set(e, 0, v0, v0, v0, v2); Set(e, 4, v0 + v1, v0 + v1, v0 + v1, v2 + v3); return true;
            case 6: Set(e, 0, (v0 * v3) >> 8, (v1 * v3) >> 8, (v2 * v3) >> 8, 255); Set(e, 4, v0, v1, v2, 255); return true;
            case 8:
                if (v1 + v3 + v5 >= v0 + v2 + v4) { Set(e, 0, v0, v2, v4, 255); Set(e, 4, v1, v3, v5, 255); }
                else { SetBc(e, 0, v1, v3, v5, 255); SetBc(e, 4, v0, v2, v4, 255); }
                return true;
            case 9:
                Bts(ref v1, ref v0); Bts(ref v3, ref v2); Bts(ref v5, ref v4);
                if (v1 + v3 + v5 >= 0) { Set(e, 0, v0, v2, v4, 255); Set(e, 4, v0 + v1, v2 + v3, v4 + v5, 255); }
                else { SetBc(e, 0, v0 + v1, v2 + v3, v4 + v5, 255); SetBc(e, 4, v0, v2, v4, 255); }
                return true;
            case 10: Set(e, 0, (v0 * v3) >> 8, (v1 * v3) >> 8, (v2 * v3) >> 8, v4); Set(e, 4, v0, v1, v2, v5); return true;
            case 12:
                if (v1 + v3 + v5 >= v0 + v2 + v4) { Set(e, 0, v0, v2, v4, v6); Set(e, 4, v1, v3, v5, v7); }
                else { SetBc(e, 0, v1, v3, v5, v7); SetBc(e, 4, v0, v2, v4, v6); }
                return true;
            case 13:
                Bts(ref v1, ref v0); Bts(ref v3, ref v2); Bts(ref v5, ref v4); Bts(ref v7, ref v6);
                if (v1 + v3 + v5 >= 0) { Set(e, 0, v0, v2, v4, v6); Set(e, 4, v0 + v1, v2 + v3, v4 + v5, v6 + v7); }
                else { SetBc(e, 0, v0 + v1, v2 + v3, v4 + v5, v6 + v7); SetBc(e, 4, v0, v2, v4, v6); }
                return true;
        }
        return false;   // modes HDR
    }

    public static int Errors;   // blocs illisibles rencontrés (affichés en magenta)

    static void Fill(byte[] o, int bw, int bh, int r, int g, int b, int a) {
        for (int i = 0; i < bw * bh; i++) { o[i * 4] = (byte)r; o[i * 4 + 1] = (byte)g; o[i * 4 + 2] = (byte)b; o[i * 4 + 3] = (byte)a; }
    }

    // Décode un bloc de 16 octets vers o (bw*bh pixels RGBA).
    public static void DecodeBlock(byte[] src, int so, int bw, int bh, byte[] o) {
        Block bl; bl.Lo = BitConverter.ToUInt64(src, so); bl.Hi = BitConverter.ToUInt64(src, so + 8);
        int mode = bl.Bits(0, 11);
        if ((mode & 0x1FF) == 0x1FC) {      // couleur unie
            if ((mode & 0x200) != 0) { Fill(o, bw, bh, 255, 0, 255, 255); System.Threading.Interlocked.Increment(ref Errors); return; }
            Fill(o, bw, bh, src[so + 9], src[so + 11], src[so + 13], src[so + 15]);
            return;
        }
        int W, H, R, D = (mode >> 10) & 1, P = (mode >> 9) & 1;
        if ((mode & 3) != 0) {
            R = ((mode >> 4) & 1) | ((mode & 3) << 1);
            int A = (mode >> 5) & 3, B = (mode >> 7) & 3;
            switch ((mode >> 2) & 3) {
                case 0: W = B + 4; H = A + 2; break;
                case 1: W = B + 8; H = A + 2; break;
                case 2: W = A + 2; H = B + 8; break;
                default: if ((B & 2) == 0) { W = A + 2; H = (B & 1) + 6; } else { W = (B & 1) + 2; H = A + 2; } break;
            }
        } else {
            R = ((mode >> 4) & 1) | (((mode >> 2) & 3) << 1);
            int A = (mode >> 5) & 3;
            switch ((mode >> 7) & 3) {
                case 0: W = 12; H = A + 2; break;
                case 1: W = A + 2; H = 12; break;
                case 2: W = A + 6; H = ((mode >> 9) & 3) + 6; D = 0; P = 0; break;
                default:
                    if (A == 0) { W = 6; H = 10; } else if (A == 1) { W = 10; H = 6; } else { W = 0; H = 0; }
                    break;
            }
        }
        bool bad = R < 2 || W == 0 || W > bw || H > bh;
        int[] wr = bad ? null : WeightRanges[(R - 2) + 6 * P];
        int nW = W * H * (D + 1);
        int wBits = bad ? 0 : IseBits(nW, wr[0], wr[1], wr[2]);
        int parts = bl.Bits(11, 2) + 1;
        if (bad || nW > 64 || wBits < 24 || wBits > 96 || (D == 1 && parts == 4)) { Fill(o, bw, bh, 255, 0, 255, 255); System.Threading.Interlocked.Increment(ref Errors); return; }

        int[] cem = new int[4];
        int seed = 0, cpos, extra = 0;
        if (parts == 1) { cem[0] = bl.Bits(13, 4); cpos = 17; }
        else {
            seed = bl.Bits(13, 10);
            int sel = bl.Bits(23, 2);
            cpos = 29;
            if (sel == 0) { int c = bl.Bits(25, 4); for (int i = 0; i < parts; i++) cem[i] = c; }
            else {
                extra = 3 * parts - 4;
                int tmp = bl.Bits(25, 4) | (bl.Bits(128 - wBits - 2 * D - extra, extra) << 4);
                int[] cb = new int[4];
                for (int i = 0; i < parts; i++) { cb[i] = tmp & 1; tmp >>= 1; }
                for (int i = 0; i < parts; i++) { cem[i] = ((sel - 1 + cb[i]) << 2) | (tmp & 3); tmp >>= 2; }
            }
        }
        int ccs = D == 1 ? bl.Bits(128 - wBits - 2, 2) : -1;
        int nC = 0;
        for (int i = 0; i < parts; i++) nC += (cem[i] / 4 + 1) * 2;
        int avail = 128 - wBits - cpos - 2 * D - extra;
        int[] cr = null;
        if (nC <= 18) foreach (int[] c in ColorRanges) if (IseBits(nC, c[0], c[1], c[2]) <= avail) { cr = c; break; }
        if (cr == null) { Fill(o, bw, bh, 255, 0, 255, 255); System.Threading.Interlocked.Increment(ref Errors); return; }

        int[] m = new int[64], d = new int[64];
        IseDecode(bl, cpos, nC, cr[0], cr[1], cr[2], m, d);
        int[] cv = new int[18];
        for (int i = 0; i < nC; i++) cv[i] = UnqColor(m[i], d[i], cr[0], cr[1], cr[2]);
        int[] ep = new int[32]; int vo = 0;
        for (int i = 0; i < parts; i++) {
            int[] e = new int[8];
            if (!Endpoints(cem[i], cv, vo, e)) { Fill(o, bw, bh, 255, 0, 255, 255); System.Threading.Interlocked.Increment(ref Errors); return; }
            Array.Copy(e, 0, ep, i * 8, 8);
            vo += (cem[i] / 4 + 1) * 2;
        }

        IseDecode(bl.Reversed(), 0, nW, wr[0], wr[1], wr[2], m, d);
        int[] wt = new int[64];
        for (int i = 0; i < nW; i++) wt[i] = UnqWeight(m[i], d[i], wr[0], wr[1], wr[2]);

        int Ds = (1024 + bw / 2) / (bw - 1), Dt = (1024 + bh / 2) / (bh - 1);
        bool small = bw * bh < 31;
        int step = D + 1;
        for (int t = 0; t < bh; t++) for (int s = 0; s < bw; s++) {
            int gs = (Ds * s * (W - 1) + 32) >> 6, gt = (Dt * t * (H - 1) + 32) >> 6;
            int js = gs >> 4, fs = gs & 15, jt = gt >> 4, ft = gt & 15;
            int w11 = (fs * ft + 8) >> 4, w10 = ft - w11, w01 = fs - w11, w00 = 16 - fs - ft + w11;
            int v0 = js + jt * W;
            int wa = 0, wb = 0;
            for (int pl = 0; pl <= D; pl++) {
                int sum = wt[v0 * step + pl] * w00 + 8;
                if (w01 != 0) sum += wt[(v0 + 1) * step + pl] * w01;
                if (w10 != 0) sum += wt[(v0 + W) * step + pl] * w10;
                if (w11 != 0) sum += wt[(v0 + W + 1) * step + pl] * w11;
                if (pl == 0) wa = sum >> 4; else wb = sum >> 4;
            }
            int p = parts == 1 ? 0 : SelectPartition(seed, s, t, parts, small);
            int oo = (t * bw + s) * 4;
            for (int ch = 0; ch < 4; ch++) {
                int w = (D == 1 && ch == ccs) ? wb : wa;
                int c0 = ep[p * 8 + ch], c1 = ep[p * 8 + 4 + ch];
                c0 = (c0 << 8) | c0; c1 = (c1 << 8) | c1;
                o[oo + ch] = (byte)(((c0 * (64 - w) + c1 * w + 32) >> 6) >> 8);
            }
        }
    }

    // Décode une surface entière (blocs rangés ligne par ligne) vers RGBA 8 bits.
    public static byte[] Decode(byte[] data, int offset, int width, int height, int bw, int bh) {
        byte[] img = new byte[width * height * 4], blk = new byte[bw * bh * 4];
        int nx = (width + bw - 1) / bw, ny = (height + bh - 1) / bh;
        for (int by = 0; by < ny; by++) for (int bx = 0; bx < nx; bx++) {
            DecodeBlock(data, offset + (by * nx + bx) * 16, bw, bh, blk);
            int cw = Math.Min(bw, width - bx * bw), chh = Math.Min(bh, height - by * bh);
            for (int y = 0; y < chh; y++) Buffer.BlockCopy(blk, y * bw * 4, img, ((by * bh + y) * width + bx * bw) * 4, cw * 4);
        }
        return img;
    }
}

// Image décodée.
public class Tex { public int W, H; public byte[] Rgba; public bool Srgb; }

public static class SwitchTex {
    static int RoundUp(int v, int a) { return (v + a - 1) / a * a; }

    // Disposition « block linear » du Tegra X1 : renvoie la surface remise en lignes (bpp octets par élément).
    public static byte[] Deswizzle(byte[] d, int off, int wBlocks, int hBlocks, int bpp, int blockHeightLog2) {
        int bhh = 1 << blockHeightLog2;
        byte[] r = new byte[wBlocks * hBlocks * bpp];
        int gobsW = (wBlocks * bpp + 63) / 64;
        for (int y = 0; y < hBlocks; y++) for (int x = 0; x < wBlocks; x++) {
            int xb = x * bpp;
            int gob = (y / (8 * bhh)) * 512 * bhh * gobsW + (xb / 64) * 512 * bhh + (y % (8 * bhh) / 8) * 512;
            int addr = gob + ((xb % 64) / 32) * 256 + ((y % 8) / 2) * 64 + ((xb % 32) / 16) * 32 + (y % 2) * 16 + (xb % 16);
            if (off + addr + bpp <= d.Length) Buffer.BlockCopy(d, off + addr, r, (y * wBlocks + x) * bpp, bpp);
        }
        return r;
    }

    static readonly int[][] AstcDims = { new[]{4,4}, new[]{5,4}, new[]{5,5}, new[]{6,5}, new[]{6,6}, new[]{8,5}, new[]{8,6}, new[]{8,8},
        new[]{10,5}, new[]{10,6}, new[]{10,8}, new[]{10,10}, new[]{12,10}, new[]{12,12} };

    // Première texture d'un fichier BNTX (déjà décompressé), niveau de mip 0.
    public static Tex Bntx(byte[] d) {
        if (Encoding.ASCII.GetString(d, 0, 4) != "BNTX") throw new Exception("pas un BNTX");
        return BntxAt(d, BitConverter.ToInt64(d, (int)BitConverter.ToInt64(d, 0x28)));
    }

    // Toutes les textures d'un BNTX : nom -> adresse de son bloc BRTI (à passer à BntxAt).
    public static Dictionary<string, long> BntxNames(byte[] d) {
        if (Encoding.ASCII.GetString(d, 0, 4) != "BNTX") throw new Exception("pas un BNTX");
        Dictionary<string, long> res = new Dictionary<string, long>();
        int count = BitConverter.ToInt32(d, 0x24); long infos = BitConverter.ToInt64(d, 0x28);
        for (int i = 0; i < count; i++) {
            long b = BitConverter.ToInt64(d, (int)infos + i * 8), na = BitConverter.ToInt64(d, (int)b + 0x60);
            res[Encoding.ASCII.GetString(d, (int)na + 2, BitConverter.ToUInt16(d, (int)na))] = b;
        }
        return res;
    }

    // Blocs BC4 (un canal, 8 octets par bloc de 4 x 4) vers un plan de w x h octets.
    static void Bc4(byte[] s, int so, int stride, int wb, int hb, byte[] o, int w, int h, int oo, int ostep) {
        int[] p = new int[8];
        for (int by = 0; by < hb; by++) for (int bx = 0; bx < wb; bx++) {
            int a = so + (by * wb + bx) * stride;
            p[0] = s[a]; p[1] = s[a + 1];
            if (p[0] > p[1]) for (int i = 1; i < 7; i++) p[i + 1] = ((7 - i) * p[0] + i * p[1]) / 7;
            else { for (int i = 1; i < 5; i++) p[i + 1] = ((5 - i) * p[0] + i * p[1]) / 5; p[6] = 0; p[7] = 255; }
            ulong bits = 0; for (int i = 0; i < 6; i++) bits |= (ulong)s[a + 2 + i] << (8 * i);
            for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) {
                int px = bx * 4 + x, py = by * 4 + y;
                if (px < w && py < h) o[(py * w + px) * ostep + oo] = (byte)p[(int)(bits >> (3 * (y * 4 + x))) & 7];
            }
        }
    }

    // Couleurs d'un bloc BC1 (8 octets) dans o (RGBA) ; bc3 : toujours 4 couleurs, alpha traité à part.
    public static void Bc1(byte[] s, int so, int stride, int wb, int hb, byte[] o, int w, int h, bool bc3) {
        byte[] c = new byte[16];
        for (int by = 0; by < hb; by++) for (int bx = 0; bx < wb; bx++) {
            int a = so + (by * wb + bx) * stride;
            int c0 = s[a] | s[a + 1] << 8, c1 = s[a + 2] | s[a + 3] << 8;
            for (int k = 0; k < 2; k++) { int v = k == 0 ? c0 : c1; c[k * 4] = (byte)((v >> 11) * 255 / 31); c[k * 4 + 1] = (byte)((v >> 5 & 63) * 255 / 63); c[k * 4 + 2] = (byte)((v & 31) * 255 / 31); c[k * 4 + 3] = 255; }
            bool four = bc3 || c0 > c1;
            for (int ch = 0; ch < 3; ch++) {
                c[8 + ch] = (byte)(four ? (2 * c[ch] + c[4 + ch]) / 3 : (c[ch] + c[4 + ch]) / 2);
                c[12 + ch] = (byte)(four ? (c[ch] + 2 * c[4 + ch]) / 3 : 0);
            }
            c[11] = 255; c[15] = (byte)(four ? 255 : 0);
            uint bits = BitConverter.ToUInt32(s, a + 4);
            for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) {
                int px = bx * 4 + x, py = by * 4 + y; if (px >= w || py >= h) continue;
                int i = (int)(bits >> (2 * (y * 4 + x))) & 3, oo = (py * w + px) * 4;
                o[oo] = c[i * 4]; o[oo + 1] = c[i * 4 + 1]; o[oo + 2] = c[i * 4 + 2]; if (!bc3) o[oo + 3] = c[i * 4 + 3];
            }
        }
    }

    // Texture d'un BNTX à partir de son bloc BRTI, niveau de mip 0, sélecteurs de canaux appliqués.
    public static Tex BntxAt(byte[] d, long b) {
        int fmt = BitConverter.ToInt32(d, (int)b + 0x1C) >> 8;
        int w = BitConverter.ToInt32(d, (int)b + 0x24), h = BitConverter.ToInt32(d, (int)b + 0x28), bhl = BitConverter.ToInt32(d, (int)b + 0x34);
        uint sel = BitConverter.ToUInt32(d, (int)b + 0x58);
        int mip0 = (int)BitConverter.ToInt64(d, (int)BitConverter.ToInt64(d, (int)b + 0x70));
        Tex t = new Tex(); t.W = w; t.H = h; t.Srgb = (BitConverter.ToInt32(d, (int)b + 0x1C) & 0xFF) == 6;
        int wb = (w + 3) / 4, hb = (h + 3) / 4;
        byte[] px = new byte[w * h * 4];
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        if (fmt >= 0x2D && fmt <= 0x3A) {
            int[] dim = AstcDims[fmt - 0x2D];
            int awb = (w + dim[0] - 1) / dim[0], ahb = (h + dim[1] - 1) / dim[1];
            px = Astc.Decode(Deswizzle(d, mip0, awb, ahb, 16, bhl), 0, w, h, dim[0], dim[1]);
        }
        else if (fmt == 0x1D) Bc4(Deswizzle(d, mip0, wb, hb, 8, bhl), 0, 8, wb, hb, px, w, h, 0, 4);
        else if (fmt == 0x1E) { byte[] l = Deswizzle(d, mip0, wb, hb, 16, bhl); Bc4(l, 0, 16, wb, hb, px, w, h, 0, 4); Bc4(l, 8, 16, wb, hb, px, w, h, 1, 4); }
        else if (fmt == 0x1A) Bc1(Deswizzle(d, mip0, wb, hb, 8, bhl), 0, 8, wb, hb, px, w, h, false);
        else if (fmt == 0x1C) { byte[] l = Deswizzle(d, mip0, wb, hb, 16, bhl); Bc1(l, 8, 16, wb, hb, px, w, h, true); Bc4(l, 0, 16, wb, hb, px, w, h, 3, 4); }
        else if (fmt == 0x02 || fmt == 0x09 || fmt == 0x0B) {
            int n = fmt == 0x02 ? 1 : fmt == 0x09 ? 2 : 4;
            byte[] l = Deswizzle(d, mip0, w, h, n, bhl);
            for (int i = 0; i < w * h; i++) for (int c = 0; c < n; c++) px[i * 4 + c] = l[i * n + c];
        }
        else throw new Exception("format BNTX non géré : 0x" + fmt.ToString("X"));
        // sélecteurs : 0 = zéro, 1 = un, 2 = rouge, 3 = vert, 4 = bleu, 5 = alpha
        if (sel != 0x05040302) {
            byte[] o = new byte[px.Length];
            for (int i = 0; i < w * h; i++) for (int c = 0; c < 4; c++) {
                int s = (int)(sel >> (8 * c)) & 0xFF;
                o[i * 4 + c] = s == 0 ? (byte)0 : s == 1 ? (byte)255 : px[i * 4 + s - 2];
            }
            px = o;
        }
        t.Rgba = px;
        return t;
    }
}
