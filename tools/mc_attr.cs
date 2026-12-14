// Décodeur MeshCodec, formats d'attributs : portage de mc_AttributeStreamInfo.cpp et mc_AttributeCodec.cpp
// de https://github.com/dt-12345/MeshCodec (GPL-2.0).
using System;

public static unsafe class AttributeStreamInfo {
    static int AdjustToByte(int size) { return ((size + 7 > -1) ? (size + 7) : (size + 0xe)) >> 3; }
    static ElementType ToElementType(int size) { return (ElementType)(AdjustToByte(size) - 1); }
    static void Set(AttrStreamInfo* info, int i, ElementType t, int tables, int elements) { info[i].elementType = t; info[i].tableCount = tables; info[i].elementCount = elements; }

    // Famille de chaque format (113 formats) : la lettre renvoie aux fonctions FUN_71000xxxxx du code de référence.
    //  A e00, B e40, C b40, D b70, E 8b5b0, F 8b5e0, G 8fcb0, H 91450, I 914f0, J 8fd10, K 91590, L 92470, M 924d0, N 92520, O 94c10, P 94c50
    const string KIND = "AAAAAAA" + "BBBBBBB" + "CCCCCCCCCC" + "CCCC" + "DDDDDDDDDDDDDD" + "DDDD" + "DDDDDDDDDDDDDD" + "EEEEEEEEEEE" + "EEE"
                      + "FFFFFFFFFF" + "FFFF" + "GGGG" + "HI" + "JJJJ" + "HI" + "KKK" + "LL" + "MN" + "OOO" + "PPP";

    static int H(AttrStreamInfo* info, ref byte* pos, int componentCount, int vertexCount, bool three) {
        int e0 = (int)Meshopt.DecodeVByte(ref pos), e1 = (int)Meshopt.DecodeVByte(ref pos);
        int total = componentCount * vertexCount;
        Set(info, 0, ElementType.U8, 1, total);
        Set(info, 1, ElementType.U8, 1, e0);
        Set(info, 2, ElementType.U8, 1, total - e0);
        if (three) { Set(info, 3, ElementType.U8, 3, e1); Set(info, 4, ElementType.U8, 3, total - e1); }
        else { Set(info, 3, ElementType.U16, 1, e1); Set(info, 4, ElementType.U16, 1, total - e1); }
        return 5;
    }

    public static int Get(uint format, AttrStreamInfo* info, uint maxStreams, ref byte* pos, int componentCount, int componentBitSize, int vertexCount) {
        if (format >= KIND.Length) throw new Exception("MeshCodec : format d'attribut inconnu " + format);
        ElementType t = ToElementType(componentBitSize);
        int e;
        switch (KIND[(int)format]) {
            case 'A': Set(info, 0, t, 1, vertexCount); Set(info, 1, t, componentCount - 1, vertexCount); return 2;
            case 'B': e = (int)Meshopt.DecodeVByte(ref pos); Set(info, 0, t, 1, e); Set(info, 1, t, componentCount - 1, e); Set(info, 2, t, componentCount, vertexCount - e); return 3;
            case 'C': Set(info, 0, ElementType.U8, AdjustToByte(componentBitSize) * componentCount, vertexCount); return 1;
            case 'D': e = (int)Meshopt.DecodeVByte(ref pos); Set(info, 0, ElementType.U8, AdjustToByte(componentBitSize) * componentCount, e); Set(info, 1, ElementType.U8, AdjustToByte(componentBitSize) * componentCount, vertexCount - e); return 2;
            case 'E': Set(info, 0, t, componentCount, vertexCount); return 1;
            case 'F': e = (int)Meshopt.DecodeVByte(ref pos); Set(info, 0, t, componentCount, e); Set(info, 1, t, componentCount, vertexCount - e); return 2;
            case 'G': e = (int)Meshopt.DecodeVByte(ref pos); Set(info, 0, t, 3, e); Set(info, 1, t, 3, vertexCount - e); return 2;
            case 'H': return H(info, ref pos, componentCount, vertexCount, false);
            case 'I': return H(info, ref pos, componentCount, vertexCount, true);
            case 'J': { int e0 = (int)Meshopt.DecodeVByte(ref pos), e1 = (int)Meshopt.DecodeVByte(ref pos); Set(info, 0, t, 3, e0); Set(info, 1, t, 3, e1); Set(info, 2, t, 3, vertexCount - e0 - e1); return 3; }
            case 'K': Set(info, 0, t, 3, vertexCount); Set(info, 1, ElementType.U8, 1, vertexCount); return 2;
            case 'L': e = (int)Meshopt.DecodeVByte(ref pos); Set(info, 0, ElementType.U16, 2, e); Set(info, 1, ElementType.U16, 2, vertexCount - e); Set(info, 2, ElementType.U8, 1, vertexCount - e); return 3;
            case 'M': Set(info, 0, ElementType.U8, 1, (int)Meshopt.DecodeVByte(ref pos)); return H(info + 1, ref pos, componentCount, vertexCount, false) + 1;
            case 'N': Set(info, 0, ElementType.U8, 1, (int)Meshopt.DecodeVByte(ref pos)); return H(info + 1, ref pos, componentCount, vertexCount, true) + 1;
            case 'O': Set(info, 0, t, 2, vertexCount); Set(info, 1, t, 1, vertexCount); Set(info, 2, ElementType.U8, 1, vertexCount); return 3;
            default: e = (int)Meshopt.DecodeVByte(ref pos); Set(info, 0, t, 2, e); Set(info, 1, t, 1, e); Set(info, 2, ElementType.U8, 1, e); Set(info, 3, t, 3, vertexCount - e); return 4;
        }
    }
}

// mc_AttributeCodec.cpp. Les modèles (templates) C++ deviennent des paramètres ; chaque groupe de sommets
// contient des sommets codés (RawCount) suivis de sommets recopiés d'un endroit déjà décodé (CopyCount).
public static unsafe partial class AttributeCodec {
    static byte* Output(VertexStreamContext ctx, out uint stride) {
        stride = ctx.attrFlags[ctx.attrIndex] >> 0x18;
        return ctx.outputBuffer + (ctx.attrOffsets[ctx.attrIndex] + ctx.baseVertexIndex * stride);
    }
    // Recopie des sommets d'un groupe. mode : nombre d'octets, 30 = trois composantes de 10 bits, 2 = les 2 bits hauts d'un mot de 32.
    static void Copies(ref byte* output, VertexDecodeGroup* g, uint stride, int mode, bool byBits) {
        if (g->vertexCount <= 0xffff) return;
        uint back = g->backRefOffset;
        for (uint i = g->CopyCount; i != 0; --i) {
            if (byBits && mode == 30) *(uint*)output = *(uint*)(output - back) & 0x3fffffff;
            else if (byBits && mode == 2) *(uint*)output = (*(uint*)(output - back) & 0xc0000000) | (*(uint*)output & 0x3fffffff);
            else { byte* s = output - back; for (int k = 0; k < mode; k++) output[k] = s[k]; }
            output += stride;
        }
    }
    static void Copies(ref byte* output, VertexDecodeGroup* g, uint stride, int bitSize, int componentCount) {
        if (bitSize * componentCount == 0x1e) Copies(ref output, g, stride, 30, true);
        else Copies(ref output, g, stride, (bitSize >> 3) * componentCount, false);
    }

    // La première composante est déduite des autres : somme des composantes + 1 = valeur de base.
    static void DecodeInternalDeltas(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize, int componentCount, bool useTable) {
        byte* baseValueStream = inputStreams[0];
        byte* valueStream = inputStreams[1];
        byte* refBaseValueStream = useTable ? inputStreams[2] : null;
        uint stride; byte* output = Output(ctx, out stride);
        uint tableIndex = 0;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = useTable ? ctx.vertexBufferTable[tableIndex++] : 0;
                if (offset != 0) {
                    byte* prev = output - (offset >> 3) * stride;
                    if (bitSize == 8) {
                        for (int j = 0; j < componentCount; ++j) output[j] = (byte)(*refBaseValueStream++ + prev[j]);
                    } else if (bitSize == 10) {
                        uint base0 = ((ushort*)refBaseValueStream)[0], base1 = ((ushort*)refBaseValueStream)[1], base2 = ((ushort*)refBaseValueStream)[2];
                        uint value = *(uint*)prev;
                        *(uint*)output = ((value + base0) & 0x3ff) | ((value + base1 * 0x400) & 0xffc00) | ((value + base2 * 0x100000) & 0x3ff00000);
                        refBaseValueStream += 6;
                    } else {
                        for (int j = 0; j < componentCount; ++j) {
                            ((ushort*)output)[j] = (ushort)(*(ushort*)refBaseValueStream + ((ushort*)prev)[j]);
                            refBaseValueStream += 2;
                        }
                    }
                } else if (bitSize == 8) {
                    uint sum = 0;
                    for (int j = 1; j < componentCount; ++j) { byte value = *valueStream++; output[j] = value; sum += value; }
                    output[0] = (byte)(*baseValueStream++ + ~sum);
                } else if (bitSize == 10) {
                    uint value0 = ((ushort*)valueStream)[0], value1 = ((ushort*)valueStream)[1], bas = ((ushort*)baseValueStream)[0];
                    *(uint*)output = ((bas + ~(value0 + value1)) & 0x3ff) | (value0 << 10) | (value1 << 20);
                    valueStream += 4;
                    baseValueStream += 2;
                } else {
                    uint sum = 0;
                    for (int j = 1; j < componentCount; ++j) { ushort value = *(ushort*)valueStream; ((ushort*)output)[j] = value; sum += value; valueStream += 2; }
                    ((ushort*)output)[0] = (ushort)(*(ushort*)baseValueStream + ~sum);
                    baseValueStream += 2;
                }
                output += stride;
            }
            if (groups->vertexCount > 0xffff) {
                Copies(ref output, groups, stride, bitSize, componentCount);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    static void DecodeRaw(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize) {
        byte* valueStream = inputStreams[0];
        uint stride; byte* output = Output(ctx, out stride);
        int bytes = bitSize >> 3;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                if (bitSize == 2) {
                    *(uint*)output = (*(uint*)output & 0x3fffffff) | ((uint)(*valueStream++) << 0x1e);
                } else if (bitSize == 0x1e) {
                    ushort* v = (ushort*)valueStream;
                    *(uint*)output = (uint)v[0] | ((uint)v[1] << 10) | ((uint)v[2] << 20);
                    valueStream += 6;
                } else {
                    for (int k = 0; k < bytes; k++) output[k] = valueStream[k];
                    valueStream += bytes;
                }
                output += stride;
            }
            if (bitSize == 2 || bitSize == 0x1e) Copies(ref output, groups, stride, bitSize, true);
            else Copies(ref output, groups, stride, bytes, false);
            ++groups;
        }
    }

    // ---- Mots de 32 ou 64 bits dans lesquels l'attribut n'occupe que quelques bits (formats « CustomSize ») ----
    static ulong RdW(byte* p, bool wide) { return wide ? *(ulong*)p : *(uint*)p; }
    static void WrW(byte* p, bool wide, ulong v) { if (wide) *(ulong*)p = v; else *(uint*)p = (uint)v; }
    static ulong RdIn(ref byte* p, bool in16) { if (in16) { ulong v = *(ushort*)p; p += 2; return v; } return *p++; }
    static void CustomCopies(ref byte* output, VertexDecodeGroup* g, uint stride, int attrShift, ulong copyMask, ulong keepMask, bool wide) {
        if (g->vertexCount <= 0xffff) return;
        uint back = g->backRefOffset;
        for (uint i = g->CopyCount; i != 0; --i) {
            WrW(output, wide, (((RdW(output - back, wide) >> attrShift) & copyMask) << attrShift) | (RdW(output, wide) & keepMask));
            output += stride;
        }
    }
    static void CustomParams(VertexStreamContext ctx, out uint stride, out int attrShift, out int compShift, out int count, out ulong mask, out ulong copyMask, out ulong keepMask) {
        uint flags = ctx.attrFlags[ctx.attrIndex];
        stride = flags >> 0x18;
        attrShift = (int)(flags >> 0x10 & 0xff);          // position (en bits) de l'attribut dans le mot
        compShift = (int)(flags >> 0x8 & 0xff);           // taille (en bits) d'une composante
        count = (int)(flags & 7);
        mask = compShift >= 64 ? ulong.MaxValue : ~(ulong.MaxValue << compShift);
        int bits = compShift * count;
        copyMask = bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
        keepMask = ~(copyMask << attrShift);
    }

    static void DecodeRawCustomSize(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, bool in16, bool wide, bool useTable) {
        uint stride; int attrShift, compShift, count; ulong mask, copyMask, keepMask;
        CustomParams(ctx, out stride, out attrShift, out compShift, out count, out mask, out copyMask, out keepMask);
        byte* input = inputStreams[0];
        byte* refBaseValueStream = useTable ? inputStreams[1] : null;
        byte* output = ctx.outputBuffer + (ctx.attrOffsets[ctx.attrIndex] + ctx.baseVertexIndex * stride);
        uint tableIndex = 0;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = useTable ? ctx.vertexBufferTable[tableIndex++] : 0;
                ulong packed = 0;
                if (offset != 0) {
                    ulong value = RdW(output - (offset >> 3) * stride, wide) >> attrShift;
                    for (int j = 0; j < count; ++j)
                        packed |= (((value >> (compShift * j)) & mask) + RdIn(ref refBaseValueStream, in16) & mask) << (compShift * j);
                } else {
                    for (int j = 0; j < count; ++j) packed |= RdIn(ref input, in16) << (compShift * j);
                }
                WrW(output, wide, (packed << attrShift) | (RdW(output, wide) & keepMask));
                output += stride;
            }
            if (groups->vertexCount > 0xffff) {
                CustomCopies(ref output, groups, stride, attrShift, copyMask, keepMask, wide);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    static void CopiesBits(ref byte* output, VertexDecodeGroup* g, uint stride, int bitSize, int componentCount) {
        if (bitSize == 2) Copies(ref output, g, stride, 2, true);
        else if (bitSize == 10) Copies(ref output, g, stride, 30, true);
        else Copies(ref output, g, stride, (bitSize >> 3) * componentCount, false);
    }

    static void DecodeRawWithTable(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize, int componentCount) {
        byte* valueStream = inputStreams[0];
        byte* refBaseValueStream = inputStreams[1];
        uint stride; byte* output = Output(ctx, out stride);
        uint tableIndex = 0;
        int bytes = (bitSize >> 3) * componentCount;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = ctx.vertexBufferTable[tableIndex++];
                if (offset != 0) {
                    byte* prev = output - (offset >> 3) * stride;
                    if (bitSize == 2) {
                        *(uint*)output = (*(uint*)output & 0x3fffffff) | ((*(uint*)prev + (uint)(*refBaseValueStream++) * 0x40000000) & 0xc0000000);
                    } else if (bitSize == 8) {
                        for (int j = 0; j < componentCount; ++j) output[j] = (byte)(*refBaseValueStream++ + prev[j]);
                    } else if (bitSize == 10) {
                        uint base0 = ((ushort*)refBaseValueStream)[0], base1 = ((ushort*)refBaseValueStream)[1], base2 = ((ushort*)refBaseValueStream)[2];
                        uint value = *(uint*)prev;
                        *(uint*)output = ((value + base0) & 0x3ff) | ((value + base1 * 0x400) & 0xffc00) | ((value + base2 * 0x100000) & 0x3ff00000);
                        refBaseValueStream += 6;
                    } else if (bitSize == 16) {
                        for (int j = 0; j < componentCount; ++j) {
                            ((ushort*)output)[j] = (ushort)(*(ushort*)refBaseValueStream + ((ushort*)prev)[j]);
                            refBaseValueStream += 2;
                        }
                    } else {
                        for (int j = 0; j < componentCount; ++j) {
                            ((uint*)output)[j] = *(uint*)refBaseValueStream + ((uint*)prev)[j];
                            refBaseValueStream += 4;
                        }
                    }
                } else if (bitSize == 2) {
                    *(uint*)output = (*(uint*)output & 0x3fffffff) | ((uint)(*valueStream++) << 0x1e);
                } else if (bitSize == 10) {
                    ushort* v = (ushort*)valueStream;
                    *(uint*)output = (uint)v[0] | ((uint)v[1] << 10) | ((uint)v[2] << 20);
                    valueStream += 6;
                } else {
                    for (int k = 0; k < bytes; k++) output[k] = valueStream[k];
                    valueStream += bytes;
                }
                output += stride;
            }
            if (groups->vertexCount > 0xffff) {
                CopiesBits(ref output, groups, stride, bitSize, componentCount);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // ---- Formats « XOR » : le sommet de référence est repris avec des symétries (3 bits bas de l'entrée de table) ----
    // variant 1 : composante opposée (-x) ; variant 2 : composante complémentée (~x). Trois composantes de 8, 10 ou 16 bits.
    static void DecodeXOR12(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize, int variant) {
        byte* valueStream = inputStreams[0];
        byte* refBaseValueStream = inputStreams[1];
        uint stride; byte* output = Output(ctx, out stride);
        uint tableIndex = 0;
        int bytes = (bitSize >> 3) * 3;
        uint plus = variant == 1 ? 1u : 0u;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = ctx.vertexBufferTable[tableIndex++];
                if (offset != 0) {
                    byte* prev = output - (offset >> 3) * stride;
                    if (bitSize == 8) {
                        for (int j = 0; j < 3; ++j) {
                            uint v = (offset >> j) & 1;
                            output[j] = (byte)(*refBaseValueStream++ + (prev[j] ^ (0u - v)) + v * plus);
                        }
                    } else if (bitSize == 10) {
                        uint value = *(uint*)prev, res = 0;
                        for (int j = 0; j < 3; ++j) {
                            uint v = (offset >> j) & 1;
                            res |= ((((ushort*)refBaseValueStream)[j] + ((value >> (10 * j)) ^ (0u - v)) + v * plus) & 0x3ff) << (10 * j);
                        }
                        *(uint*)output = res;
                        refBaseValueStream += 6;
                    } else {
                        for (int j = 0; j < 3; ++j) {
                            uint v = (offset >> j) & 1;
                            ((ushort*)output)[j] = (ushort)(((ushort*)refBaseValueStream)[j] + (((ushort*)prev)[j] ^ (0u - v)) + v * plus);
                        }
                        refBaseValueStream += 6;
                    }
                } else if (bitSize == 10) {
                    ushort* s = (ushort*)valueStream;
                    *(uint*)output = (uint)s[0] | ((uint)s[1] << 10) | ((uint)s[2] << 20);
                    valueStream += 6;
                } else {
                    for (int k = 0; k < bytes; k++) output[k] = valueStream[k];
                    valueStream += bytes;
                }
                output += stride;
            }
            if (groups->vertexCount > 0xffff) {
                CopiesBits(ref output, groups, stride, bitSize, 3);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // Symétries d'une normale codée en octaèdre sur deux composantes : bit 0 = -x, bit 1 = -y, bit 2 = autre hémisphère
    // (x, y) -> (signe(x)·(lim - |y|), signe(y)·(lim - |x|)). Le code de référence écrit « ^ bit + bit », qui ne ferait rien
    // sur ces valeurs : c'est la négation (« ^ -bit + bit ») qui a un sens, on la reprend ici.
    static void OctFlip(ref int v0, ref int v1, uint offset, int lim) {
        if ((offset & 1) != 0) v0 = -v0;
        if ((offset & 2) != 0) v1 = -v1;
        if ((offset & 4) != 0) {
            int value = lim - (Math.Abs(v0) + Math.Abs(v1));
            v0 += v0 < 0 ? -value : value;
            v1 += v1 < 0 ? -value : value;
        }
    }
    // variant 3 : composantes signées ; variant 4 : composantes non signées (centrées sur le milieu). Deux composantes de 8 ou 16 bits.
    static void DecodeXOR34(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize, int variant) {
        byte* valueStream = inputStreams[0];
        byte* refBaseValueStream = inputStreams[1];
        uint stride; byte* output = Output(ctx, out stride);
        uint tableIndex = 0;
        int bytes = (bitSize >> 3) * 2;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = ctx.vertexBufferTable[tableIndex++];
                if (offset != 0) {
                    byte* prev = output - (offset >> 3) * stride;
                    int v0, v1;
                    if (bitSize == 8) {
                        if (variant == 3) { v0 = (sbyte)prev[0]; v1 = (sbyte)prev[1]; OctFlip(ref v0, ref v1, offset, 0x7f); }
                        else {
                            v0 = prev[0] * 2 - 0xff; v1 = prev[1] * 2 - 0xff; OctFlip(ref v0, ref v1, offset, 0x100);
                            v0 = (v0 >> 1) + 0x80; v1 = (v1 >> 1) + 0x80;
                        }
                        output[0] = (byte)(refBaseValueStream[0] + v0);
                        output[1] = (byte)(refBaseValueStream[1] + v1);
                        refBaseValueStream += 2;
                    } else {
                        if (variant == 3) { v0 = ((short*)prev)[0]; v1 = ((short*)prev)[1]; OctFlip(ref v0, ref v1, offset, 0x7fff); }
                        else {
                            v0 = ((ushort*)prev)[0] * 2 - 0xffff; v1 = ((ushort*)prev)[1] * 2 - 0xffff; OctFlip(ref v0, ref v1, offset, 0x10000);
                            v0 = (v0 >> 1) + 0x8000; v1 = (v1 >> 1) + 0x8000;
                        }
                        ((ushort*)output)[0] = (ushort)(((ushort*)refBaseValueStream)[0] + v0);
                        ((ushort*)output)[1] = (ushort)(((ushort*)refBaseValueStream)[1] + v1);
                        refBaseValueStream += 4;
                    }
                } else {
                    for (int k = 0; k < bytes; k++) output[k] = valueStream[k];
                    valueStream += bytes;
                }
                output += stride;
            }
            if (groups->vertexCount > 0xffff) {
                Copies(ref output, groups, stride, bytes, false);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // Trois flottants (16 ou 32 bits) : chaque bit bas inverse le signe d'une composante.
    static void DecodeXOR5(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize) {
        byte* valueStream = inputStreams[0];
        byte* refBaseValueStream = inputStreams[1];
        uint stride; byte* output = Output(ctx, out stride);
        uint tableIndex = 0;
        int bytes = (bitSize >> 3) * 3;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = ctx.vertexBufferTable[tableIndex++];
                if (offset != 0) {
                    byte* prev = output - (offset >> 3) * stride;
                    if (bitSize == 16) {
                        for (int j = 0; j < 3; ++j)
                            ((ushort*)output)[j] = (ushort)(((ushort*)refBaseValueStream)[j] + (((ushort*)prev)[j] ^ (((offset >> j) & 1) << 15)));
                        refBaseValueStream += 6;
                    } else {
                        for (int j = 0; j < 3; ++j)
                            ((uint*)output)[j] = ((uint*)refBaseValueStream)[j] + (((uint*)prev)[j] ^ (((offset >> j) & 1) << 31));
                        refBaseValueStream += 12;
                    }
                } else {
                    for (int k = 0; k < bytes; k++) output[k] = valueStream[k];
                    valueStream += bytes;
                }
                output += stride;
            }
            if (groups->vertexCount > 0xffff) {
                Copies(ref output, groups, stride, bytes, false);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // type2 : trois composantes dans un mot de 64 bits (complément) ; sinon deux composantes dans un mot de 32 bits (octaèdre).
    static void DecodeXORCustomSize(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, bool type2) {
        uint flags = ctx.attrFlags[ctx.attrIndex];
        uint stride = flags >> 0x18;
        int attrShift = (int)(flags >> 0x10 & 0xff);
        int compShift = (int)(flags >> 0x8 & 0xff);
        ulong compMask = ~(ulong.MaxValue << compShift);
        int bits = compShift * (type2 ? 3 : 2);
        ulong copyMask = bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
        ulong keepMask = ~(copyMask << attrShift);
        byte* valueStream = inputStreams[0];
        byte* refBaseValueStream = inputStreams[1];
        byte* output = ctx.outputBuffer + (ctx.attrOffsets[ctx.attrIndex] + ctx.baseVertexIndex * stride);
        uint tableIndex = 0;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = ctx.vertexBufferTable[tableIndex++];
                ulong packed = 0;
                if (offset != 0) {
                    byte* prev = output - (offset >> 3) * stride;
                    if (type2) {
                        ulong value = *(ulong*)prev >> attrShift;
                        for (int j = 0; j < 3; ++j) {
                            ulong v = (offset >> j) & 1;
                            packed |= (((((value >> (compShift * j)) & compMask) ^ (0UL - v)) & compMask) + ((ushort*)refBaseValueStream)[j] & compMask) << (compShift * j);
                        }
                        refBaseValueStream += 6;
                    } else {
                        int half = 1 << (compShift - 1);
                        uint value = *(uint*)prev >> attrShift;
                        int v0 = ((int)(value & compMask) - half) * 2 | 1;
                        int v1 = ((int)((value >> compShift) & compMask) - half) * 2 | 1;
                        OctFlip(ref v0, ref v1, offset, 1 << compShift);
                        int r0 = *refBaseValueStream++, r1 = *refBaseValueStream++;
                        packed = ((ulong)(uint)(half + (v0 >> 1) + r0) & compMask) | (((ulong)(uint)(half + (v1 >> 1) + r1) & compMask) << compShift);
                    }
                } else if (type2) {
                    ushort* s = (ushort*)valueStream;
                    packed = (ulong)s[0] | ((ulong)s[1] << compShift) | ((ulong)s[2] << (compShift * 2));
                    valueStream += 6;
                } else {
                    ulong a = *valueStream++, b = *valueStream++;
                    packed = a | (b << compShift);
                }
                WrW(output, type2, (packed << attrShift) | (RdW(output, type2) & keepMask));
                output += stride;
            }
            if (groups->vertexCount > 0xffff) {
                CustomCopies(ref output, groups, stride, attrShift, copyMask, keepMask, type2);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // ---- Formats « Deltas » : différence avec le sommet précédent (ou avec un sommet de référence donné par la table) ----
    static void DecodeDeltas(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize, int componentCount, bool useTable) {
        byte* valueStream = inputStreams[0];
        byte* refBaseValueStream = useTable ? inputStreams[1] : null;
        uint stride; byte* output = Output(ctx, out stride);
        uint tableIndex = 0;
        int bytes = (bitSize >> 3) * componentCount;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = useTable ? ctx.vertexBufferTable[tableIndex] : 0;
                if (offset == 0 && tableIndex == 0) {
                    if (bitSize == 2) {
                        *(uint*)output = (*(uint*)output & 0x3fffffff) | ((uint)(*valueStream++) << 0x1e);
                    } else if (bitSize == 10) {
                        ushort* s = (ushort*)valueStream;
                        *(uint*)output = (uint)s[0] | ((uint)s[1] << 10) | ((uint)s[2] << 20);
                        valueStream += 6;
                    } else {
                        for (int k = 0; k < bytes; k++) output[k] = valueStream[k];
                        valueStream += bytes;
                    }
                } else {
                    byte* prev = offset != 0 ? output - (offset >> 3) * stride : output - stride;
                    byte* src = offset != 0 ? refBaseValueStream : valueStream;
                    if (bitSize == 2) {
                        *(uint*)output = (((uint)(*src++) * 0x40000000 + *(uint*)prev) & 0xc0000000) | (*(uint*)output & 0x3fffffff);
                    } else if (bitSize == 8) {
                        for (int j = 0; j < componentCount; ++j) output[j] = (byte)(prev[j] + *src++);
                    } else if (bitSize == 10) {
                        uint value = *(uint*)prev;
                        ushort* s = (ushort*)src;
                        *(uint*)output = (((uint)s[0] + value) & 0x3ff) | (((uint)s[1] * 0x400 + value) & 0xffc00) | (((uint)s[2] * 0x100000 + value) & 0x3ff00000);
                        src += 6;
                    } else if (bitSize == 16) {
                        for (int j = 0; j < componentCount; ++j) { ((ushort*)output)[j] = (ushort)(((ushort*)prev)[j] + *(ushort*)src); src += 2; }
                    } else {
                        for (int j = 0; j < componentCount; ++j) { ((uint*)output)[j] = ((uint*)prev)[j] + *(uint*)src; src += 4; }
                    }
                    if (offset != 0) refBaseValueStream = src; else valueStream = src;
                }
                output += stride;
                ++tableIndex;
            }
            if (groups->vertexCount > 0xffff) {
                CopiesBits(ref output, groups, stride, bitSize, componentCount);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    static void DecodeDeltasCustomSize(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, bool in16, bool wide, bool useTable) {
        uint stride; int attrShift, compShift, count; ulong mask, copyMask, keepMask;
        CustomParams(ctx, out stride, out attrShift, out compShift, out count, out mask, out copyMask, out keepMask);
        byte* input = inputStreams[0];
        byte* refBaseValueStream = useTable ? inputStreams[1] : null;
        byte* output = ctx.outputBuffer + (ctx.attrOffsets[ctx.attrIndex] + ctx.baseVertexIndex * stride);
        uint tableIndex = 0;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = useTable ? ctx.vertexBufferTable[tableIndex] : 0;
                ulong packed = 0;
                if (offset == 0 && tableIndex == 0) {
                    for (int j = 0; j < count; ++j) packed |= RdIn(ref input, in16) << (compShift * j);
                } else {
                    ulong value = RdW(offset != 0 ? output - (offset >> 3) * stride : output - stride, wide) >> attrShift;
                    for (int j = 0; j < count; ++j) {
                        ulong add = offset != 0 ? RdIn(ref refBaseValueStream, in16) : RdIn(ref input, in16);
                        packed |= (((value >> (compShift * j)) & mask) + add & mask) << (compShift * j);
                    }
                }
                WrW(output, wide, (packed << attrShift) | (RdW(output, wide) & keepMask));
                output += stride;
                ++tableIndex;
            }
            if (groups->vertexCount > 0xffff) {
                CustomCopies(ref output, groups, stride, attrShift, copyMask, keepMask, wide);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // ---- Formats « Triangle » : prédiction par parallélogramme (v1 + v2 - v0) à partir du triangle voisin déjà décodé ----
    // indexBufferTable[n] : trois distances (en sommets) vers l'arrière, sur 22, 21 et 21 bits ; 0 = pas de triangle voisin.
    static void DecodeTriangleDeltas(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize, bool useTable) {
        byte* deltaValues = inputStreams[0];
        byte* trigDeltas = inputStreams[1];
        byte* refBaseValueStream = useTable ? inputStreams[2] : null;
        uint stride; byte* output = Output(ctx, out stride);
        uint tableIndex = 0;
        int bytes = bitSize == 10 ? 4 : (bitSize >> 3) * 3;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = useTable ? ctx.vertexBufferTable[tableIndex] : 0;
                ulong tri = offset != 0 ? 0 : ctx.indexBufferTable[tableIndex];
                if (offset != 0) {
                    byte* prev = output - (offset >> 3) * stride;
                    if (bitSize == 8) {
                        for (int j = 0; j < 3; ++j) output[j] = (byte)(*refBaseValueStream++ + (prev[j] ^ (0u - ((offset >> j) & 1))));
                    } else if (bitSize == 10) {
                        uint value = *(uint*)prev, res = 0;
                        for (int j = 0; j < 3; ++j)
                            res |= ((((ushort*)refBaseValueStream)[j] + ((value >> (10 * j)) ^ (0u - ((offset >> j) & 1)))) & 0x3ff) << (10 * j);
                        *(uint*)output = res;
                        refBaseValueStream += 6;
                    } else {
                        for (int j = 0; j < 3; ++j)
                            ((ushort*)output)[j] = (ushort)(((ushort*)refBaseValueStream)[j] + (((ushort*)prev)[j] ^ (0u - ((offset >> j) & 1))));
                        refBaseValueStream += 6;
                    }
                } else if ((tri & 0x3fffff) != 0) {
                    byte* p0 = output - (uint)(tri & 0x3fffff) * stride;
                    byte* p1 = output - (uint)(tri >> 0x16 & 0x1fffff) * stride;
                    byte* p2 = output - (uint)(tri >> 0x2b) * stride;
                    if (bitSize == 8) {
                        for (int j = 0; j < 3; ++j) output[j] = (byte)(*trigDeltas++ + p1[j] + p2[j] - p0[j]);
                    } else if (bitSize == 10) {
                        uint v0 = *(uint*)p0, v1 = *(uint*)p1, v2 = *(uint*)p2, res = 0;
                        for (int j = 0; j < 3; ++j) {
                            int s = 10 * j;
                            res |= ((((ushort*)trigDeltas)[j] + ((v1 >> s) & 0x3ff) + ((v2 >> s) & 0x3ff) - ((v0 >> s) & 0x3ff)) & 0x3ff) << s;
                        }
                        *(uint*)output = res;
                        trigDeltas += 6;
                    } else {
                        for (int j = 0; j < 3; ++j) {
                            ((ushort*)output)[j] = (ushort)(*(ushort*)trigDeltas + ((ushort*)p1)[j] + ((ushort*)p2)[j] - ((ushort*)p0)[j]);
                            trigDeltas += 2;
                        }
                    }
                } else {
                    bool first = tableIndex == 0;
                    byte* prev = output - stride;
                    if (bitSize == 8) {
                        for (int j = 0; j < 3; ++j) output[j] = (byte)(*deltaValues++ + (first ? 0 : prev[j]));
                    } else if (bitSize == 10) {
                        uint bas = first ? 0 : *(uint*)prev, res = 0;
                        for (int j = 0; j < 3; ++j) res |= ((((ushort*)deltaValues)[j] + ((bas >> (10 * j)) & 0x3ff)) & 0x3ff) << (10 * j);
                        *(uint*)output = res;
                        deltaValues += 6;
                    } else {
                        for (int j = 0; j < 3; ++j) {
                            ((ushort*)output)[j] = (ushort)(*(ushort*)deltaValues + (first ? 0 : ((ushort*)prev)[j]));
                            deltaValues += 2;
                        }
                    }
                }
                output += stride;
                ++tableIndex;
            }
            if (groups->vertexCount > 0xffff) {
                Copies(ref output, groups, stride, bytes, false);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // Trois composantes de compSize bits dans un mot de 64 bits ; flux de valeurs sur 16 bits.
    static void DecodeTriangleDeltasCustomSize(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, bool useTable) {
        ushort* deltaValues = (ushort*)inputStreams[0];
        ushort* trigDeltas = (ushort*)inputStreams[1];
        ushort* refBaseValueStream = useTable ? (ushort*)inputStreams[2] : null;
        uint flags = ctx.attrFlags[ctx.attrIndex];
        uint stride = flags >> 0x18;
        int attrShift = (int)(flags >> 0x10 & 0xff);
        int compSize = (int)(flags >> 8 & 0xff);
        ulong compMask = ~(ulong.MaxValue << compSize);
        ulong copyMask = compSize * 3 >= 64 ? ulong.MaxValue : ~(ulong.MaxValue << (compSize * 3));
        ulong keepMask = ~(copyMask << attrShift);
        byte* output = ctx.outputBuffer + (ctx.attrOffsets[ctx.attrIndex] + ctx.baseVertexIndex * stride);
        uint tableIndex = 0;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = useTable ? ctx.vertexBufferTable[tableIndex] : 0;
                ulong tri = offset != 0 ? 0 : ctx.indexBufferTable[tableIndex];
                ulong packed = 0;
                if (offset != 0) {
                    ulong value = *(ulong*)(output - (offset >> 3) * stride) >> attrShift;
                    for (int j = 0; j < 3; ++j) {
                        ulong v = (offset >> j) & 1;
                        packed |= (((((value >> (compSize * j)) & compMask) ^ (0UL - v)) & compMask) + refBaseValueStream[j] & compMask) << (compSize * j);
                    }
                    refBaseValueStream += 3;
                } else if ((tri & 0x3fffff) != 0) {
                    ulong v0 = *(ulong*)(output - (uint)(tri & 0x3fffff) * stride) >> attrShift;
                    ulong v1 = *(ulong*)(output - (uint)(tri >> 0x16 & 0x1fffff) * stride) >> attrShift;
                    ulong v2 = *(ulong*)(output - (uint)(tri >> 0x2b) * stride) >> attrShift;
                    for (int j = 0; j < 3; ++j) {
                        int s = compSize * j;
                        packed |= ((*trigDeltas++ + ((v1 >> s) & compMask) + ((v2 >> s) & compMask) - ((v0 >> s) & compMask)) & compMask) << s;
                    }
                } else {
                    ulong prev = tableIndex == 0 ? 0 : *(ulong*)(output - stride) >> attrShift;
                    for (int j = 0; j < 3; ++j) packed |= ((*deltaValues++ + ((prev >> (compSize * j)) & compMask)) & compMask) << (compSize * j);
                }
                *(ulong*)output = (packed << attrShift) | (*(ulong*)output & keepMask);
                output += stride;
                ++tableIndex;
            }
            if (groups->vertexCount > 0xffff) {
                CustomCopies(ref output, groups, stride, attrShift, copyMask, keepMask, true);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // ---- Flottants : demi-précision <-> simple précision (arrondi au plus proche pair, comme le processeur de la console) ----
    public static float HalfToFloat(ushort h) {
        uint s = (uint)(h & 0x8000) << 16, m = (uint)(h & 0x3ff), bits;
        int e = (h >> 10) & 0x1f;
        if (e == 0) {
            float f = m * (1f / 16777216f);
            return s != 0 ? -f : f;
        }
        if (e == 31) bits = s | 0x7f800000 | (m << 13);
        else bits = s | ((uint)(e + 112) << 23) | (m << 13);
        return *(float*)&bits;
    }
    public static ushort FloatToHalf(float f) {
        uint x = *(uint*)&f;
        uint sign = (x >> 16) & 0x8000, m = x & 0x7fffff;
        int e = (int)((x >> 23) & 0xff);
        if (e == 255) return (ushort)(sign | 0x7c00 | (m != 0 ? 0x200 | (m >> 13) : 0));
        int he = e - 112;
        if (he >= 31) return (ushort)(sign | 0x7c00);
        uint half, rem, mid;
        if (he <= 0) {
            if (he < -16 || e == 0) return (ushort)sign;
            m |= 0x800000;
            int shift = 14 - he;
            half = m >> shift; rem = m & ((1u << shift) - 1); mid = 1u << (shift - 1);
        } else {
            half = ((uint)he << 10) | (m >> 13); rem = m & 0x1fff; mid = 0x1000;
        }
        if (rem > mid || (rem == mid && (half & 1) != 0)) half++;
        return (ushort)(sign | half);
    }

    // Écrit des flottants à partir d'une valeur prédite : signe, exposant et mantisse sont corrigés séparément.
    // Flux : 0 = signe, 1 = exposant (signe inchangé), 2 = exposant (signe changé), 3 = écart de mantisse, 4 = mantisse entière.
    static void WriteHalfFloatDeltas(ushort* output, byte*[] st, int o, ushort* value, int count) {
        for (int i = 0; i < count; ++i) {
            byte sign = *st[o + 0]++;
            byte exponent = sign != 0 ? *st[o + 2]++ : *st[o + 1]++;
            bool cond = exponent + sign == 0;
            uint v;
            if (cond) { v = *(ushort*)st[o + 3]; st[o + 3] += 2; } else { v = *(ushort*)st[o + 4]; st[o + 4] += 2; }
            uint mantissa = cond ? (((0u - (v & 1)) ^ (v >> 1)) + value[i]) & 0x3ff : v;
            output[i] = (ushort)(((value[i] + (uint)exponent * 0x400) & 0x7c00) | ((value[i] & 0x8000u) ^ (((uint)sign << 15) & 0x8000)) | mantissa);
        }
    }
    static void WriteFloatDeltas(uint* output, byte*[] st, int o, uint* value, int count) {
        for (int i = 0; i < count; ++i) {
            byte sign = *st[o + 0]++;
            byte exponent = sign != 0 ? *st[o + 2]++ : *st[o + 1]++;
            bool cond = exponent + sign == 0;
            byte* p = cond ? st[o + 3] : st[o + 4];
            uint m = ((uint)p[0] << 16) | ((uint)p[1] << 8) | p[2];      // 3 octets, poids fort en tête
            if (cond) st[o + 3] += 3; else st[o + 4] += 3;
            uint mantissa = cond ? (((0u - (m & 1)) ^ (m >> 1)) + value[i]) & 0x7fffff : m;
            output[i] = ((value[i] + (uint)exponent * 0x800000) & 0x7f800000) | ((value[i] & 0x80000000) ^ ((uint)sign << 31)) | mantissa;
        }
    }

    static void DecodeTriangleFloatDeltas(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize, bool useTable) {
        uint stride; byte* output = Output(ctx, out stride);
        uint tableIndex = 0;
        int bytes = (bitSize >> 3) * 3;
        ushort* h = stackalloc ushort[4];
        uint* w = stackalloc uint[4];
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = useTable ? ctx.vertexBufferTable[tableIndex] : 0;
                ulong tri = offset != 0 ? 0 : ctx.indexBufferTable[tableIndex];
                if (offset != 0) {
                    byte* prev = output - (offset >> 3) * stride;
                    for (int j = 0; j < 3; ++j) {
                        if (bitSize == 16) h[j] = (ushort)(((ushort*)prev)[j] ^ (((offset >> j) & 1) << 15));
                        else w[j] = ((uint*)prev)[j] ^ (((offset >> j) & 1) << 31);
                    }
                } else if ((tri & 0x3fffff) != 0) {
                    byte* p0 = output - (uint)(tri & 0x3fffff) * stride;
                    byte* p1 = output - (uint)(tri >> 0x16 & 0x1fffff) * stride;
                    byte* p2 = output - (uint)(tri >> 0x2b) * stride;
                    for (int j = 0; j < 3; ++j) {
                        if (bitSize == 16) {
                            float t = (float)((float)(HalfToFloat(((ushort*)p1)[j]) + HalfToFloat(((ushort*)p2)[j])) - HalfToFloat(((ushort*)p0)[j]));
                            h[j] = FloatToHalf(t);
                        } else {
                            float t = (float)((float)(((float*)p1)[j] + ((float*)p2)[j]) - ((float*)p0)[j]);
                            w[j] = *(uint*)&t;
                        }
                    }
                } else if (tableIndex == 0) {
                    for (int j = 0; j < 3; ++j) { h[j] = 0; w[j] = 0; }
                } else {
                    byte* prev = output - stride;
                    for (int j = 0; j < 3; ++j) { if (bitSize == 16) h[j] = ((ushort*)prev)[j]; else w[j] = ((uint*)prev)[j]; }
                }
                if (bitSize == 16) WriteHalfFloatDeltas((ushort*)output, inputStreams, 0, h, 3);
                else WriteFloatDeltas((uint*)output, inputStreams, 0, w, 3);
                if (MeshCodec.Trace) Console.Error.WriteLine("  v" + tableIndex + (offset != 0 ? " ref -" + (offset >> 3) + " bits " + (offset & 7) : (tri & 0x3fffff) != 0 ? " tri -" + (tri & 0x3fffff) + " -" + (tri >> 0x16 & 0x1fffff) + " -" + (tri >> 0x2b) : tableIndex == 0 ? " premier" : " prec") + (bitSize == 16 ? " pred " + HalfToFloat(h[0]) + " " + HalfToFloat(h[1]) + " " + HalfToFloat(h[2]) + " -> " + HalfToFloat(((ushort*)output)[0]) + " " + HalfToFloat(((ushort*)output)[1]) + " " + HalfToFloat(((ushort*)output)[2]) : " pred " + *(float*)&w[0] + " " + *(float*)&w[1] + " " + *(float*)&w[2] + " -> " + ((float*)output)[0] + " " + ((float*)output)[1] + " " + ((float*)output)[2]));
                output += stride;
                ++tableIndex;
            }
            if (groups->vertexCount > 0xffff) {
                Copies(ref output, groups, stride, bytes, false);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // ---- Produit vectoriel : le vecteur (bitangente…) est prédit par le produit de deux autres attributs du même sommet ----
    static void ReadSnorm(byte* p, uint bitSize, float* v) {
        if (bitSize == 8) { v[0] = ((sbyte*)p)[0] / 127f; v[1] = ((sbyte*)p)[1] / 127f; v[2] = ((sbyte*)p)[2] / 127f; }
        else if (bitSize == 10) { int value = *(int*)p; v[0] = (value << 0x16 >> 0x16) / 511f; v[1] = (value << 0xc >> 0x16) / 511f; v[2] = (value << 2 >> 0x16) / 511f; }
        else { v[0] = ((short*)p)[0] / 32767f; v[1] = ((short*)p)[1] / 32767f; v[2] = ((short*)p)[2] / 32767f; }
    }
    static void DecodeCrossProduct(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize) {
        byte index0 = *ctx.decompContext.currentPos++;
        byte index1 = *ctx.decompContext.currentPos++;
        uint flags0 = ctx.attrFlags[index0], stride0 = flags0 >> 0x18, bitSize0 = flags0 >> 8 & 0xff;
        uint offset0 = ctx.attrOffsets[index0] + ctx.baseVertexIndex * stride0;
        uint flags1 = ctx.attrFlags[index1], stride1 = flags1 >> 0x18, bitSize1 = flags1 >> 8 & 0xff;
        uint offset1 = ctx.attrOffsets[index1] + ctx.baseVertexIndex * stride1;
        byte* baseValues = inputStreams[0];
        byte* flipValues = inputStreams[1];
        uint stride; byte* output = Output(ctx, out stride);
        float scale = bitSize == 8 ? 127f : bitSize == 10 ? 511f : 32767f;
        float* a = stackalloc float[3]; float* b = stackalloc float[3];
        int* c = stackalloc int[3];
        uint index = 0;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                ReadSnorm(ctx.outputBuffer + index * stride0 + offset0, bitSize0, a);
                ReadSnorm(ctx.outputBuffer + index * stride1 + offset1, bitSize1, b);
                float x = (float)((float)(a[1] * b[2]) - (float)(a[2] * b[1]));
                float y = (float)((float)(a[2] * b[0]) - (float)(a[0] * b[2]));
                float z = (float)((float)(a[0] * b[1]) - (float)(a[1] * b[0]));
                McFloat.Normalize(ref x, ref y, ref z);
                uint flip = *flipValues++;
                c[0] = (int)(x * scale); c[1] = (int)(y * scale); c[2] = (int)(z * scale);
                if (bitSize == 8) {
                    for (int j = 0; j < 3; ++j) output[j] = (byte)(*baseValues++ + ((uint)c[j] ^ (0u - flip)) + flip);
                } else if (bitSize == 10) {
                    uint res = 0;
                    for (int j = 0; j < 3; ++j) res |= ((((ushort*)baseValues)[j] + ((uint)c[j] ^ (0u - flip)) + flip) & 0x3ff) << (10 * j);
                    *(uint*)output = res;
                    baseValues += 6;
                } else {
                    for (int j = 0; j < 3; ++j) ((ushort*)output)[j] = (ushort)(((ushort*)baseValues)[j] + ((uint)c[j] ^ (0u - flip)) + flip);
                    baseValues += 6;
                }
                output += stride;
                ++index;
            }
            if (groups->vertexCount > 0xffff) {
                Copies(ref output, groups, stride, bitSize == 10 ? 4 : (bitSize >> 3) * 3, false);
                index += groups->CopyCount;
            }
            ++groups;
        }
    }

    // ---- Coordonnées de texture : prédites à partir des positions du triangle voisin (même rapport que dans l'espace) ----
    // kind : 0 = 8 bits, 1 = 3 x 10 bits, 2 = 16 bits entiers, 3 = demi-flottants, 4 = flottants.
    static void ReadVec(int kind, byte* p, float* v) {
        if (kind == 0) { v[0] = p[0]; v[1] = p[1]; v[2] = p[2]; }
        else if (kind == 1) { uint value = *(uint*)p; v[0] = value & 0x3ff; v[1] = (value >> 10) & 0x3ff; v[2] = (value >> 20) & 0x3ff; }
        else if (kind == 2) { v[0] = ((ushort*)p)[0]; v[1] = ((ushort*)p)[1]; v[2] = ((ushort*)p)[2]; }
        else if (kind == 3) { v[0] = HalfToFloat(((ushort*)p)[0]); v[1] = HalfToFloat(((ushort*)p)[1]); v[2] = HalfToFloat(((ushort*)p)[2]); }
        else { v[0] = ((float*)p)[0]; v[1] = ((float*)p)[1]; v[2] = ((float*)p)[2]; }
    }
    // tkind (type des coordonnées de texture) : 0 = s16, 1 = u16, 2 = demi-flottant, 3 = flottant.
    static float TexValue(int tkind, byte* p, int j) {
        if (tkind == 0) return ((short*)p)[j];
        if (tkind == 1) return ((ushort*)p)[j];
        if (tkind == 2) return HalfToFloat(((ushort*)p)[j]);
        return ((float*)p)[j];
    }
    static void DecodeTexCoords_(int kind, int tkind, bool flip, byte* output, uint stride, byte* refStream, uint refStreamStride, uint indexA, uint indexB, uint index, out float rx, out float ry) {
        float* a = stackalloc float[3]; float* b = stackalloc float[3]; float* c = stackalloc float[3];
        ReadVec(kind, refStream + index * refStreamStride - indexA * refStreamStride, a);
        ReadVec(kind, refStream + index * refStreamStride - indexB * refStreamStride, b);
        ReadVec(kind, refStream + index * refStreamStride, c);
        float bax = (float)(b[0] - a[0]), bay = (float)(b[1] - a[1]), baz = (float)(b[2] - a[2]);
        float cax = (float)(c[0] - a[0]), cay = (float)(c[1] - a[1]), caz = (float)(c[2] - a[2]);
        float squaredLen = McFloat.Dot(bax, bay, baz, bax, bay, baz);
        if (squaredLen < McFloat.Epsilon) squaredLen = McFloat.Epsilon;
        float ratio = (float)(McFloat.Dot(bax, bay, baz, cax, cay, caz) / squaredLen);
        float nx = (float)((float)(a[0] + (float)(bax * ratio)) - a[0]);
        float ny = (float)((float)(a[1] + (float)(bay * ratio)) - a[1]);
        float nz = (float)((float)(a[2] + (float)(baz * ratio)) - a[2]);
        byte* stream0 = output - indexA * stride;
        byte* stream1 = output - indexB * stride;
        float dist = (float)((float)(McFloat.Dot(cax, cay, caz, cax, cay, caz) - McFloat.Dot(nx, ny, nz, nx, ny, nz)) / squaredLen);
        if (!(dist > 0f)) dist = 0f;
        float s00 = TexValue(tkind, stream0, 0), s01 = TexValue(tkind, stream0, 1);
        float range0 = (float)(TexValue(tkind, stream1, 0) - s00);
        float range1 = (float)(TexValue(tkind, stream1, 1) - s01);
        float sd = (float)Math.Sqrt(dist);
        float value0 = (float)(sd * -range1), value1 = (float)(sd * range0);
        if (flip) { value0 = -value0; value1 = -value1; }
        rx = (float)((float)((float)(range0 * ratio) + s00) + value0);
        ry = (float)((float)((float)(range1 * ratio) + s01) + value1);
    }
    static int Rint(float f) {
        double r = Math.Round((double)f);            // au plus proche, pair en cas d'égalité
        if (!(r > -2147483648.0)) return int.MinValue;
        if (!(r < 2147483647.0)) return int.MaxValue;
        return (int)r;
    }
    static int TexKind(VertexStreamContext ctx, out uint flags, out uint offset) {
        uint v = (uint)ctx.decompContext.bitStream0.Read(5);
        flags = ctx.attrFlags[(v >> 1) & 0xf];
        offset = ctx.attrOffsets[(v >> 1) & 0xf];
        return (int)((flags >> 3 & 3) + ((v & 1) << 1));
    }

    static void DecodeTriangleTexCoords(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, bool signed) {
        uint flags, offset;
        int kind = TexKind(ctx, out flags, out offset);
        ushort* deltaValues = (ushort*)inputStreams[0];
        ushort* baseValues = (ushort*)inputStreams[1];
        byte* flipValues = inputStreams[2];
        uint stride = flags >> 0x18;
        uint vertStride; byte* output = Output(ctx, out vertStride);
        byte* refStream = ctx.outputBuffer + (offset + ctx.baseVertexIndex * stride);
        uint tableIndex = 0;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                ulong value = ctx.indexBufferTable[tableIndex];
                if (value != 0) {
                    float x, y;
                    DecodeTexCoords_(kind, signed ? 0 : 1, *flipValues != 0, output, vertStride, refStream, stride, (uint)(value >> 0x16 & 0x1fffff), (uint)(value >> 0x2b), tableIndex, out x, out y);
                    ((ushort*)output)[0] = (ushort)(Rint(x) + *baseValues++);
                    ((ushort*)output)[1] = (ushort)(Rint(y) + *baseValues++);
                    ++flipValues;
                } else if (tableIndex == 0) {
                    ((ushort*)output)[0] = *deltaValues++;
                    ((ushort*)output)[1] = *deltaValues++;
                } else {
                    for (int j = 0; j < 2; ++j) ((ushort*)output)[j] = (ushort)(((ushort*)(output - vertStride))[j] + *deltaValues++);
                }
                output += vertStride;
                ++tableIndex;
            }
            if (groups->vertexCount > 0xffff) {
                Copies(ref output, groups, vertStride, 4, false);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    static void DecodeTriangleTexCoordsFloat(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, bool half) {
        uint flags, offset;
        int kind = TexKind(ctx, out flags, out offset);
        byte* flipValues = inputStreams[0];
        uint stride = flags >> 0x18;
        uint vertStride; byte* output = Output(ctx, out vertStride);
        byte* refStream = ctx.outputBuffer + (offset + ctx.baseVertexIndex * stride);
        uint tableIndex = 0;
        ushort* h = stackalloc ushort[4];
        uint* w = stackalloc uint[4];
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                ulong value = ctx.indexBufferTable[tableIndex];
                if (value != 0) {
                    float x, y;
                    DecodeTexCoords_(kind, half ? 2 : 3, *flipValues != 0, output, vertStride, refStream, stride, (uint)(value >> 0x16 & 0x1fffff), (uint)(value >> 0x2b), tableIndex, out x, out y);
                    h[0] = FloatToHalf(x); h[1] = FloatToHalf(y);
                    w[0] = *(uint*)&x; w[1] = *(uint*)&y;
                    ++flipValues;
                } else if (tableIndex == 0) {
                    h[0] = h[1] = 0; w[0] = w[1] = 0;
                } else {
                    byte* prev = output - vertStride;
                    if (half) { h[0] = ((ushort*)prev)[0]; h[1] = ((ushort*)prev)[1]; } else { w[0] = ((uint*)prev)[0]; w[1] = ((uint*)prev)[1]; }
                }
                if (half) WriteHalfFloatDeltas((ushort*)output, inputStreams, 1, h, 2);
                else WriteFloatDeltas((uint*)output, inputStreams, 1, w, 2);
                output += vertStride;
                ++tableIndex;
            }
            if (groups->vertexCount > 0xffff) {
                Copies(ref output, groups, vertStride, half ? 4 : 8, false);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // ---- Vecteur unitaire : deux composantes sont lues, la troisième vaut ±racine(R² - x² - y²) plus une petite correction ----
    // La référence écrit R = 0x1ff aussi pour 16 bits (copie du cas 10 bits) ; la norme des vecteurs 16 bits est 0x7fff.
    public static int FixedDistance16Radius = 0x7fff;
    static void DecodeFixedDistance(VertexStreamContext ctx, VertexDecodeGroup* groups, uint numGroups, byte*[] inputStreams, int bitSize, bool useTable) {
        byte* valueStream = inputStreams[0];
        byte* addValues = inputStreams[1];
        byte* flipValues = inputStreams[2];
        byte* refBaseValueStream = useTable ? inputStreams[3] : null;
        uint stride; byte* output = Output(ctx, out stride);
        uint tableIndex = 0;
        for (; numGroups != 0; --numGroups) {
            for (uint i = groups->RawCount; i != 0; --i) {
                uint offset = useTable ? ctx.vertexBufferTable[tableIndex++] : 0;
                if (offset != 0) {
                    byte* prev = output - (offset >> 3) * stride;
                    if (bitSize == 8) {
                        for (int j = 0; j < 3; ++j) { uint v = (offset >> j) & 1; output[j] = (byte)(*refBaseValueStream++ + (prev[j] ^ (0u - v)) + v); }
                    } else if (bitSize == 10) {
                        uint value = *(uint*)prev, res = 0;
                        for (int j = 0; j < 3; ++j) {
                            uint v = (offset >> j) & 1;
                            res |= ((((ushort*)refBaseValueStream)[j] + ((value >> (10 * j)) ^ (0u - v)) + v) & 0x3ff) << (10 * j);
                        }
                        *(uint*)output = res;
                        refBaseValueStream += 6;
                    } else {
                        for (int j = 0; j < 3; ++j) {
                            uint v = (offset >> j) & 1;
                            ((ushort*)output)[j] = (ushort)(((ushort*)refBaseValueStream)[j] + (((ushort*)prev)[j] ^ (0u - v)) + v);
                        }
                        refBaseValueStream += 6;
                    }
                } else if (bitSize == 8) {
                    int value0 = (sbyte)(*valueStream++), value1 = (sbyte)(*valueStream++);
                    long sqrDist = 0x7f * 0x7f - (value0 * value0 + value1 * value1);
                    uint dist = (uint)(Rint((float)Math.Sqrt((float)(sqrDist < 0 ? 0 : sqrDist))) + *addValues++);
                    output[0] = (byte)value0;
                    output[1] = (byte)value1;
                    output[2] = (byte)(*flipValues++ == 1 ? 0u - dist : dist);
                } else if (bitSize == 10) {
                    uint raw0 = ((ushort*)valueStream)[0], raw1 = ((ushort*)valueStream)[1];
                    int value0 = (int)(raw0 << 0x16) >> 0x16, value1 = (int)(raw1 << 0x16) >> 0x16;
                    long sqrDist = 0x1ff * 0x1ff - (value0 * value0 + value1 * value1);
                    uint dist = (uint)(Rint((float)Math.Sqrt((float)(sqrDist < 0 ? 0 : sqrDist))) + *(ushort*)addValues);
                    *(uint*)output = (raw0 & 0x3ff) | ((raw1 & 0x3ff) << 10) | (((*flipValues++ == 1 ? 0u - dist : dist) & 0x3ff) << 20);
                    valueStream += 4;
                    addValues += 2;
                } else {
                    long value0 = ((short*)valueStream)[0], value1 = ((short*)valueStream)[1];
                    long sqrDist = (long)FixedDistance16Radius * FixedDistance16Radius - (value0 * value0 + value1 * value1);
                    uint dist = (uint)(Rint((float)Math.Sqrt((float)(sqrDist < 0 ? 0 : sqrDist))) + *(ushort*)addValues);
                    ((ushort*)output)[0] = (ushort)value0;
                    ((ushort*)output)[1] = (ushort)value1;
                    ((ushort*)output)[2] = (ushort)(*flipValues++ == 1 ? 0u - dist : dist);
                    valueStream += 4;
                    addValues += 2;
                }
                output += stride;
            }
            if (groups->vertexCount > 0xffff) {
                Copies(ref output, groups, stride, bitSize == 10 ? 4 : (bitSize >> 3) * 3, false);
                tableIndex += groups->CopyCount;
            }
            ++groups;
        }
    }

    // ---- Aiguillage : 113 formats (table sAttributeDecodeFunctions de la référence) ----
    static readonly int[] ID_BITS = { 8, 8, 8, 10, 16, 16, 16 }, ID_COUNT = { 2, 3, 4, 3, 2, 3, 4 };
    static readonly int[] RAW_BITS = { 2, 8, 16, 24, 32, 48, 64, 96, 128, 30 };
    static readonly int[] RT_BITS = { 2, 8, 8, 8, 8, 10, 16, 16, 16, 16, 32, 32, 32, 32 }, RT_COUNT = { 1, 1, 2, 3, 4, 3, 1, 2, 3, 4, 1, 2, 3, 4 };
    static readonly int[] B3 = { 8, 10, 16 };
    public static bool Decode(uint format, VertexStreamContext ctx, uint vertexCount, VertexDecodeGroup* groups, uint numGroups, byte*[] s, int streamsRemaining) {
        int f = (int)format;
        if (f < 14) DecodeInternalDeltas(ctx, groups, numGroups, s, ID_BITS[f % 7], ID_COUNT[f % 7], f >= 7);
        else if (f < 24) DecodeRaw(ctx, groups, numGroups, s, RAW_BITS[f - 14]);
        else if (f < 28) DecodeRawCustomSize(ctx, groups, numGroups, s, ((f - 24) & 1) != 0, (f - 24) >= 2, false);
        else if (f < 42) DecodeRawWithTable(ctx, groups, numGroups, s, RT_BITS[f - 28], RT_COUNT[f - 28]);
        else if (f < 46) DecodeRawCustomSize(ctx, groups, numGroups, s, ((f - 42) & 1) != 0, (f - 42) >= 2, true);
        else if (f < 49) DecodeXOR12(ctx, groups, numGroups, s, B3[f - 46], 1);
        else if (f < 52) DecodeXOR12(ctx, groups, numGroups, s, B3[f - 49], 2);
        else if (f == 52) DecodeXORCustomSize(ctx, groups, numGroups, s, true);
        else if (f < 55) DecodeXOR34(ctx, groups, numGroups, s, f == 53 ? 8 : 16, 3);
        else if (f < 57) DecodeXOR34(ctx, groups, numGroups, s, f == 55 ? 8 : 16, 4);
        else if (f == 57) DecodeXORCustomSize(ctx, groups, numGroups, s, false);
        else if (f < 60) DecodeXOR5(ctx, groups, numGroups, s, f == 58 ? 16 : 32);
        else if (f < 70) DecodeDeltas(ctx, groups, numGroups, s, RT_BITS[f - 60], RT_COUNT[f - 60], false);
        else if (f < 74) DecodeDeltasCustomSize(ctx, groups, numGroups, s, ((f - 70) & 1) != 0, (f - 70) >= 2, false);
        else if (f < 84) DecodeDeltas(ctx, groups, numGroups, s, RT_BITS[f - 74], RT_COUNT[f - 74], true);
        else if (f < 88) DecodeDeltasCustomSize(ctx, groups, numGroups, s, ((f - 84) & 1) != 0, (f - 84) >= 2, true);
        else if (f < 91) DecodeTriangleDeltas(ctx, groups, numGroups, s, B3[f - 88], false);
        else if (f == 91) DecodeTriangleDeltasCustomSize(ctx, groups, numGroups, s, false);
        else if (f < 94) DecodeTriangleFloatDeltas(ctx, groups, numGroups, s, f == 92 ? 16 : 32, false);
        else if (f < 97) DecodeTriangleDeltas(ctx, groups, numGroups, s, B3[f - 94], true);
        else if (f == 97) DecodeTriangleDeltasCustomSize(ctx, groups, numGroups, s, true);
        else if (f < 100) DecodeTriangleFloatDeltas(ctx, groups, numGroups, s, f == 98 ? 16 : 32, true);
        else if (f < 103) DecodeCrossProduct(ctx, groups, numGroups, s, B3[f - 100]);
        else if (f < 105) DecodeTriangleTexCoords(ctx, groups, numGroups, s, f == 103);
        else if (f < 107) DecodeTriangleTexCoordsFloat(ctx, groups, numGroups, s, f == 105);
        else if (f < 110) DecodeFixedDistance(ctx, groups, numGroups, s, B3[f - 107], false);
        else if (f < 113) DecodeFixedDistance(ctx, groups, numGroups, s, B3[f - 110], true);
        else return false;
        return true;
    }
}

// mc_Float.h : opérations en simple précision, dans l'ordre exact de la référence.
public static class McFloat {
    public const float Epsilon = 8f * 1.1920929e-7f;
    public static float Dot(float ax, float ay, float az, float bx, float by, float bz) {
        return (float)((float)((float)(ax * bx) + (float)(ay * by)) + (float)(az * bz));
    }
    public static void Normalize(ref float x, ref float y, ref float z) {
        float sq = Dot(x, y, z, x, y, z);
        if (!(sq > (float)(Epsilon * Epsilon))) return;
        float len = (float)Math.Sqrt(sq);
        if (len > 0f) { x = (float)(x / len); y = (float)(y / len); z = (float)(z / len); }
    }
}

public static unsafe partial class VertexCodec {
    // Bloc dont tous les sommets sont des recopies : seuls les bits de l'attribut sont repris du sommet d'origine.
    public static void DecodeBackrefs(VertexStreamContext ctx, uint vertexCount, VertexDecodeGroup* groups, uint numGroups) {
        uint flags = ctx.attrFlags[ctx.attrIndex];
        uint stride = flags >> 24, compSize = flags >> 8 & 0xff, compCount = flags & 7;
        int attrShift = (int)(flags >> 16 & 0xff);
        byte* output = ctx.outputBuffer + ctx.attrOffsets[ctx.attrIndex] + ctx.baseVertexIndex * stride;
        int bitSize = (int)(compSize * compCount), endOffset = bitSize + attrShift;
        bool bits = (compSize & 7) != 0 || attrShift != 0;
        ulong copyMask = bitSize >= 64 ? ulong.MaxValue : (1UL << bitSize) - 1;
        ulong field = copyMask << attrShift;
        int bytes = (int)((compSize >> 3) * compCount);
        for (; numGroups != 0; --numGroups, ++groups) {
            uint back = groups->backRefOffset;
            for (uint i = groups->CopyCount; i != 0; --i, output += stride) {
                byte* src = output - back;
                if (!bits) { for (int k = 0; k < bytes; k++) output[k] = src[k]; }
                else if (attrShift == 0 && compSize == 10) *(uint*)output = *(uint*)src & 0x3fffffff;
                else if (attrShift == 0x1e && compSize == 2) *(uint*)output = (*(uint*)src & 0xc0000000) | (*(uint*)output & 0x3fffffff);
                else if (endOffset <= 8) *output = (byte)((*src & field) | (*output & ~field));
                else if (endOffset <= 0x10) *(ushort*)output = (ushort)((*(ushort*)src & field) | (*(ushort*)output & ~field));
                else if (endOffset <= 0x20) *(uint*)output = (uint)((*(uint*)src & field) | (*(uint*)output & ~field));
                else *(ulong*)output = (*(ulong*)src & field) | (*(ulong*)output & ~field);
            }
        }
    }
}
