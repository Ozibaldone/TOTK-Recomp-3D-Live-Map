// Décodeur MeshCodec, partie indices : portage de mc_IndexCodec.h, mc_IndexStreamContext.cpp et
// mc_IndexDecompressor.cpp de https://github.com/dt-12345/MeshCodec (GPL-2.0).
using System;

public static unsafe class Meshopt {
    // Nintendo inverse l'ordre des octets par rapport à meshoptimizer : le premier octet est le plus significatif.
    public static uint DecodeVByte(ref byte* data) {
        byte lead = *data++;
        if (lead < 0x80) return lead;
        uint result = (uint)(lead & 0x7f);
        for (;;) {
            byte group = *data++;
            result = (uint)(group & 0x7f) | result << 7;
            if (group < 0x80) break;
        }
        return result;
    }
    // Variante d'origine (octet le moins significatif d'abord), utilisée pour la taille des trames.
    public static uint DecodeVByteReversed(ref byte* data) {
        byte lead = *data++;
        if (lead < 0x80) return lead;
        uint result = (uint)(lead & 0x7f);
        int shift = 7;
        for (;;) {
            byte group = *data++;
            result += (uint)(group & 0x7f) << shift;
            shift += 7;
            if (group < 0x80) break;
        }
        return result;
    }
}

public enum IndexFormat : uint { U32 = 0, U16 = 1, Invalid = 3 }
public enum EncodingType : uint { _00 = 0, _01 = 1, _02 = 2, _03 = 3, Invalid = 4 }

public unsafe class IndexStreamContext {
    public IndexFormat indexFormat;
    public EncodingType encodingType;
    public uint blockCount, rawCount, baseIndex, indicesRemaining, blocksRemaining, streamCount;
    public StreamContext streamContext = new StreamContext();
    public uint indexOffset;
    public static int PostProcessUsed;          // relevé : nombre de tampons passés par PostProcessIndexBuffer

    public bool ParseIndexHeader(DecompContext ctx) {
        uint count = Meshopt.DecodeVByte(ref ctx.currentPos);
        if (count != 0) {
            byte h = *ctx.currentPos++;
            indexFormat = (IndexFormat)(h & 0xf);
            encodingType = (EncodingType)(h >> 4);
            blockCount = Meshopt.DecodeVByte(ref ctx.currentPos);
            rawCount = Meshopt.DecodeVByte(ref ctx.currentPos);
            baseIndex = Meshopt.DecodeVByte(ref ctx.currentPos);
            blocksRemaining = blockCount;
            streamCount = count;
            indicesRemaining = rawCount >> (encodingType == EncodingType._01 ? 1 : 0);
        }
        return count != 0;
    }

    static uint Run(EncodingType t, IndexDecompressor d, void* dst, IndexFormat f, uint count, uint baseIndex, ulong* decodeBuf, uint numCopied, uint remaining) {
        switch (t) {
            case EncodingType._00: case EncodingType._01: return d.Decompress1(dst, f, count, baseIndex, decodeBuf, numCopied, remaining);
            case EncodingType._03: return d.Decompress3(dst, f, count, baseIndex, decodeBuf, numCopied, remaining);
            default: return d.Decompress2(dst, f, count, baseIndex, decodeBuf, numCopied, remaining);
        }
    }

    static uint Get(void* b, bool u16, long i) { return u16 ? ((ushort*)b)[i] : ((uint*)b)[i]; }
    static void Set(void* b, bool u16, long i, uint v) { if (u16) ((ushort*)b)[i] = (ushort)v; else ((uint*)b)[i] = v; }

    // Encodage 1 : la moitié du tampon est décodée, puis chaque triangle est doublé et complété par le sommet
    // du triangle voisin (triangles avec adjacence). Le code de référence est incomplet ici (boucles sans
    // avancement) : la logique ci-dessous en est la reconstitution.
    static bool Match(void* outBuf, bool u16, uint* swapTargets, int* occurrences, uint* occurrenceBases, uint key, uint want, uint slot, uint give) {
        int count = occurrences[key];
        uint bas = occurrenceBases[key];
        for (int j = 0; j < count; j++) {
            if (swapTargets[(bas + j) * 2 + 1] == want) {
                uint pos = swapTargets[(bas + j) * 2];
                Set(outBuf, u16, slot, Get(outBuf, u16, pos));
                Set(outBuf, u16, pos, give);
                if (j != count - 1) { swapTargets[(bas + j) * 2] = swapTargets[(bas + count - 1) * 2]; swapTargets[(bas + j) * 2 + 1] = swapTargets[(bas + count - 1) * 2 + 1]; }
                occurrences[key]--;
                return true;
            }
        }
        return false;
    }
    static void PostProcessIndexBuffer(void* outBuf, void* inBuf, int indexCount, IndexFormat format, StackAllocator allocator) {
        PostProcessUsed++;
        bool u16 = format == IndexFormat.U16;
        uint indices = (uint)(indexCount < 0 ? indexCount + 1 : indexCount) >> 1;
        if (indices == 0) return;
        uint min = Get(inBuf, u16, 0), max = min;
        for (uint i = 1; i < indices; i++) { uint v = Get(inBuf, u16, i); if (v < min) min = v; if (v > max) max = v; }
        uint uniqueCount = max - min + 1;
        int* occurrences = (int*)allocator.Alloc((ulong)uniqueCount * 4 + 8, 8);
        uint* occurrenceBases = (uint*)allocator.Alloc((ulong)uniqueCount * 4 + 8, 8);
        uint* swapTargets = (uint*)allocator.Alloc((ulong)indices * 8 + 8, 8);     // paires (position, valeur)
        for (uint i = 0; i < indices; i++) occurrences[Get(inBuf, u16, i) - min]++;
        uint sum = 0;
        for (uint i = 0; i < uniqueCount; i++) { occurrenceBases[i] = sum; sum += (uint)occurrences[i]; occurrences[i] = 0; }

        uint inIndex = indices, outIndex = (uint)indexCount;
        for (int t = indexCount / 6; t != 0; --t, inIndex -= 3, outIndex -= 6) {
            uint val0 = Get(inBuf, u16, inIndex - 3), val1 = Get(inBuf, u16, inIndex - 2), val2 = Get(inBuf, u16, inIndex - 1);
            Set(outBuf, u16, outIndex - 6, val0); Set(outBuf, u16, outIndex - 5, val2); Set(outBuf, u16, outIndex - 4, val1);
            Set(outBuf, u16, outIndex - 3, val0); Set(outBuf, u16, outIndex - 2, val2); Set(outBuf, u16, outIndex - 1, val1);
            uint index0 = val0 - min, index1 = val1 - min, index2 = val2 - min, slot = outIndex - 3;
            if (!Match(outBuf, u16, swapTargets, occurrences, occurrenceBases, index2, index1, slot, val0)) {
                uint e = (uint)occurrences[index1] + occurrenceBases[index1];
                swapTargets[e * 2] = slot; swapTargets[e * 2 + 1] = index2; occurrences[index1]++;
            }
            if (!Match(outBuf, u16, swapTargets, occurrences, occurrenceBases, index0, index2, slot, val1)) {
                uint e = (uint)occurrences[index2] + occurrenceBases[index2];
                swapTargets[e * 2] = slot; swapTargets[e * 2 + 1] = index0; occurrences[index2]++;
            }
            if (!Match(outBuf, u16, swapTargets, occurrences, occurrenceBases, index1, index0, slot, val2)) {
                uint e = (uint)occurrences[index0] + occurrenceBases[index0];
                swapTargets[e * 2] = slot; swapTargets[e * 2 + 1] = index1; occurrences[index0]++;
            }
        }
        allocator.Free(occurrences); allocator.Free(occurrenceBases); allocator.Free(swapTargets);
    }

    public void Decompress(IndexDecompressor decompressor, DecompContext ctx, uint numVertices, ulong* decodeBuf, uint verticesCopied, uint copyCount, StackAllocator allocator) {
        if (decodeBuf != null) for (uint i = 0; i < copyCount; i++) decodeBuf[i] = 0;
        if (streamCount == 0) return;

        decompressor.SetContext(ctx);
        decompressor.SetVertexCount(numVertices);
        if (verticesCopied == 0) decompressor.SetBaseIndex(0);

        uint offset = indexOffset, numBlocks = blocksRemaining, streams = streamCount;
        uint remaining = Run(encodingType, decompressor, streamContext.stream + offset, indexFormat, indicesRemaining, baseIndex, decodeBuf, verticesCopied, copyCount);
        offset += (indicesRemaining - remaining) << (int)indexFormat;
        while (remaining == 0) {
            if (encodingType == EncodingType._01) {
                uint size = (rawCount >> 1) << (int)indexFormat;
                byte* ptr = streamContext.stream + offset - size;
                offset += size;
                PostProcessIndexBuffer(ptr, ptr, (int)rawCount, indexFormat, allocator);
            }
            if (numBlocks == 1) {
                --streams;
                uint al = (uint)streamContext.alignment;
                if (al > 1) offset = (al + offset - 1) & ~(al - 1);
                if (streams == 0) { remaining = 0; numBlocks = 0; break; }
                byte h = *ctx.currentPos++;                 // nouvel en-tête d'indices
                indexFormat = (IndexFormat)(h & 0xf);
                encodingType = (EncodingType)(h >> 4);
                blockCount = Meshopt.DecodeVByte(ref ctx.currentPos);
                numBlocks = blockCount;
            } else {
                --numBlocks;
            }
            rawCount = Meshopt.DecodeVByte(ref ctx.currentPos);
            baseIndex = Meshopt.DecodeVByte(ref ctx.currentPos);
            remaining = Run(encodingType, decompressor, streamContext.stream + offset, indexFormat, rawCount, baseIndex, decodeBuf, verticesCopied, copyCount);
            offset += (rawCount - remaining) << (int)indexFormat;
        }
        indicesRemaining = remaining;
        blocksRemaining = numBlocks;
        streamCount = streams;
        indexOffset = offset;
    }
}

public unsafe class IndexDecompressor {
    IntPtr mDCtx;
    DecompContext mDecompContext;
    WorkBuffer mWorkBuffer0 = new WorkBuffer(), mWorkBuffer1 = new WorkBuffer();
    byte* mInputStream0, mInputStream1;
    int mTrianglesRemaining;
    uint mNumVertices, mBaseIndex;
    StackAllocator mStackAllocator;

    public void Initialize(uint a3, IntPtr dctx, StackAllocator allocator) {
        mStackAllocator = allocator;
        mDCtx = dctx;
        mDecompContext = null;
        mWorkBuffer0.addr = (byte*)allocator.Alloc(0x60010, 8);
        mWorkBuffer0.offset = 0; mWorkBuffer0.capacity = 0x60000; mWorkBuffer0.size = 0x60000;
        mTrianglesRemaining = 0;
        mWorkBuffer1.addr = (byte*)allocator.Alloc(0x20010, 8);
        mWorkBuffer1.offset = 0; mWorkBuffer1.capacity = 0x20000; mWorkBuffer1.size = 0x20000;
        mNumVertices = 0;
        mBaseIndex = 0;
        mInputStream0 = mWorkBuffer0.addr;
        mInputStream1 = mWorkBuffer1.addr;
    }
    public void Finalize_() {
        mDCtx = IntPtr.Zero;
        if (mStackAllocator == null) return;
        mStackAllocator.Free(mWorkBuffer1.addr);
        mStackAllocator.Free(mWorkBuffer0.addr);
    }
    public void SetContext(DecompContext ctx) { mDecompContext = ctx; }
    public void SetVertexCount(uint count) { mNumVertices = count; }
    public void SetBaseIndex(uint idx) { mBaseIndex = idx; }

    static int Blocks(int n) { int s = n + 0x1ffff; return ((s > -1) ? s : n + 0x3fffe) >> 0x11; }

    public uint Decompress1(void* dst, IndexFormat indexFormat, uint count, uint baseIndex, ulong* tblBuf, uint numCopied, uint remaining) {
        DecompContext ctx = mDecompContext;
        uint indexCount = (mNumVertices > numCopied + remaining) ? Meshopt.DecodeVByte(ref ctx.currentPos) * 3 : count;
        uint bas = Math.Max(baseIndex, mBaseIndex);
        if (indexCount == 0) { mBaseIndex = bas; return count - indexCount; }
        int totalTrigs = (int)(indexCount / 3);
        int trigs = totalTrigs - mTrianglesRemaining;
        if (trigs != 0 && totalTrigs >= mTrianglesRemaining) {
            mTrianglesRemaining = (int)McZstd.DecompressIndexStream(mDCtx, ctx, ref mInputStream0, mWorkBuffer0, Blocks(trigs)) - totalTrigs;
        } else {
            mTrianglesRemaining -= totalTrigs;
        }
        uint compressedBlocks = (uint)ctx.bitStream0.ReadZeroes();
        if (compressedBlocks != 0) McZstd.DecompressIndexStream(mDCtx, ctx, ref mInputStream1, mWorkBuffer1, (int)compressedBlocks);

        uint indicesProcessed;
        if (tblBuf != null) {
            uint idxCount = baseIndex >= numCopied ? baseIndex - numCopied : 0;
            uint copied = numCopied >= baseIndex ? numCopied - baseIndex : 0;
            indicesProcessed = IndexCodec.DecodeIndexBuffer0_WithTable(dst, (int)indexCount, bas - baseIndex,
                tblBuf + ((long)baseIndex - (long)numCopied), copied, remaining - idxCount, ref mInputStream0, ref mInputStream1, indexFormat);
        } else {
            indicesProcessed = IndexCodec.DecodeIndexBuffer0_WithoutTable(dst, (int)indexCount, bas - baseIndex, ref mInputStream0, ref mInputStream1, indexFormat);
        }
        mBaseIndex = baseIndex + indicesProcessed;
        return count - indexCount;
    }

    public uint Decompress2(void* dst, IndexFormat indexFormat, uint count, uint baseIndex, ulong* decodeBuf, uint numCopied, uint remaining) {
        DecompContext ctx = mDecompContext;
        int indexCount = (int)((mNumVertices > numCopied + remaining) ? Meshopt.DecodeVByte(ref ctx.currentPos) : count);
        uint indicesProcessed = Math.Max(baseIndex, mBaseIndex);
        if (indexCount != 0) {
            int triangles = mTrianglesRemaining;
            if (indexCount > triangles)
                triangles = (int)McZstd.DecompressIndexStream(mDCtx, ctx, ref mInputStream0, mWorkBuffer0, Blocks(indexCount - triangles));
            mTrianglesRemaining = triangles - indexCount;
            uint compressedBlocks = (uint)ctx.bitStream0.ReadZeroes();
            if (compressedBlocks != 0) McZstd.DecompressIndexStream(mDCtx, ctx, ref mInputStream1, mWorkBuffer1, (int)compressedBlocks);
            indicesProcessed = IndexCodec.DecodeIndexBuffer2(dst, indexFormat, indexCount, baseIndex, decodeBuf, numCopied, remaining, indicesProcessed, ref mInputStream0, ref mInputStream1);
        }
        mBaseIndex = indicesProcessed;
        return count - (uint)indexCount;
    }

    public uint Decompress3(void* dst, IndexFormat indexFormat, uint count, uint baseIndex, ulong* decodeBuf, uint numCopied, uint remaining) {
        DecompContext ctx = mDecompContext;
        int indexCount = (int)((mNumVertices > numCopied + remaining) ? Meshopt.DecodeVByte(ref ctx.currentPos) : count);
        uint indicesProcessed = Math.Max(baseIndex, mBaseIndex);
        if (indexCount != 0) {
            int triangles = mTrianglesRemaining;
            if (indexCount > triangles)
                triangles = (int)McZstd.DecompressIndexStream(mDCtx, ctx, ref mInputStream0, mWorkBuffer0, Blocks(indexCount - triangles));
            mTrianglesRemaining = triangles - indexCount;
            uint compressedBlocks = (uint)ctx.bitStream0.ReadZeroes();
            if (compressedBlocks != 0) McZstd.DecompressIndexStream(mDCtx, ctx, ref mInputStream1, mWorkBuffer1, (int)compressedBlocks);
            indicesProcessed = IndexCodec.DecodeIndexBuffer3(dst, indexFormat, indexCount, baseIndex, compressedBlocks, decodeBuf, numCopied, indicesProcessed, ref mInputStream0, ref mInputStream1);
        }
        mBaseIndex = indicesProcessed;
        return count - (uint)indexCount;
    }
}

// mc_IndexCodec.cpp : variante Nintendo du codec d'indices de meshoptimizer (MIT, Arseny Kapoulkine).
// Les branches U16/U32 et avec/sans table du code de référence sont fusionnées ici.
public static unsafe class IndexCodec {
    static readonly byte[] kCodeAuxEncodingTable = { 0x00, 0x76, 0x87, 0x56, 0x67, 0x78, 0xa9, 0x86, 0x65, 0x89, 0x68, 0x98, 0x01, 0x69, 0, 0 };
    public static int[] TypeUsed = new int[4];      // relevé : 0 triangles, 2 bandes, 3 points

    static uint DecodeVByteFixed(ref byte* data) {
        uint raw = *(uint*)data;
        uint result = raw & 0x7f;
        ++data;
        if ((raw >> 7 & 1) != 0) {
            ++data;
            result |= raw >> 1 & 0x3f80;
            if ((raw >> 0xf & 1) != 0) {
                ++data;
                result |= raw >> 2 & 0x3fc000;
            }
        }
        return result;
    }
    static uint DecodeIndexFixed(ref byte* data, uint last) {
        uint v = DecodeVByteFixed(ref data);
        uint d = (v >> 1) ^ (uint)(-(int)(v & 1));
        return last + d;
    }
    static uint DecodeIndex(ref byte* data, uint last) {
        uint v = Meshopt.DecodeVByte(ref data);
        uint d = (v >> 1) ^ (uint)(-(int)(v & 1));
        return last + d;
    }

    public static uint DecodeIndexBuffer0_WithoutTable(void* dst, int indexCount, uint baseIndex, ref byte* src0, ref byte* src1, IndexFormat format) {
        return DecodeIndexBuffer0_WithTable(dst, indexCount, baseIndex, null, 0, 0, ref src0, ref src1, format);
    }

    // tbl[sommet] reçoit, pour le plus grand indice d'un triangle, l'écart avec ses deux voisins (22 bits chacun) :
    // le décodeur de sommets s'en sert pour prédire un sommet à partir du triangle qui l'introduit.
    public static uint DecodeIndexBuffer0_WithTable(void* dst, int indexCount, uint baseIndex, ulong* tbl, uint copied, uint remaining, ref byte* src0, ref byte* src1, IndexFormat format) {
        TypeUsed[0]++;
        bool u16 = format == IndexFormat.U16;
        uint* fifo = stackalloc uint[64];           // 16 groupes de 4 : a, b, c d'un triangle, puis une case de la file de sommets
        for (int i = 0; i < 64; i++) fifo[i] = 0;
        uint to = 0, vo = 0;                         // positions dans les deux files
        uint next = baseIndex, last = baseIndex;
        ushort* o16 = (ushort*)dst; uint* o32 = (uint*)dst;
        if (indexCount > 2) {
            for (uint i = (uint)indexCount / 3; i != 0; --i) {
                byte codetri = *src0++;
                uint a, b, c;
                if (codetri < 0xf0) {
                    uint fe = (uint)(codetri >> 4), fec = (uint)(codetri & 0xf);
                    uint e = ((to - 1 - fe) & 0xf) * 4;
                    a = fifo[e]; b = fifo[e + 1];
                    uint unk = fifo[e + 2];
                    if (fec == 0xf) {
                        c = DecodeIndexFixed(ref src1, last);
                        last = c;
                        fifo[vo * 4 + 3] = c; vo = (vo + 1) & 0xf;
                    } else {
                        uint cf = fifo[((vo - 1 - fec) & 0xf) * 4 + 3];
                        c = (fec == 0) ? next : cf;
                        uint fec0 = fec == 0 ? 1u : 0u;
                        next += fec0;
                        fifo[vo * 4 + 3] = c; vo = (vo + fec0) & 0xf;
                    }
                    fifo[to * 4] = c; fifo[to * 4 + 1] = b; fifo[to * 4 + 2] = a; to = (to + 1) & 0xf;
                    fifo[to * 4] = a; fifo[to * 4 + 1] = c; fifo[to * 4 + 2] = b; to = (to + 1) & 0xf;
                    if (tbl != null) {
                        uint maxAB = Math.Max(a, b), max = Math.Max(maxAB, c);
                        if (max >= copied && max - copied < remaining && (tbl[max] & 0x3fffff) == 0) {
                            if (maxAB > c) tbl[max] = (ulong)(max - (max != a ? a : c)) << 0x2b | (ulong)(max - (max != a ? c : b)) << 0x16;
                            else tbl[max] = (ulong)(max >= unk ? max - unk : 0) | (ulong)(max - a) << 0x16 | (ulong)(max - b) << 0x2b;
                        }
                    }
                } else {
                    if (codetri < 0xfe) {
                        byte codeaux = kCodeAuxEncodingTable[codetri & 0xf];
                        a = next++;
                        uint feb = (uint)(codeaux >> 4), fec = (uint)(codeaux & 0xf);
                        uint feb0 = 0xd001u >> (codetri & 0xf) & 1;
                        uint bf = fifo[((vo - feb) & 0xf) * 4 + 3];
                        b = (feb0 != 0) ? next : bf;
                        next += feb0;
                        uint cf = fifo[((vo - fec) & 0xf) * 4 + 3];
                        c = (fec == 0) ? next : cf;
                        uint fec0 = fec == 0 ? 1u : 0u;
                        next += fec0;
                        fifo[vo * 4 + 3] = a; vo = (vo + 1) & 0xf;
                        fifo[vo * 4 + 3] = b; vo = (vo + feb0) & 0xf;
                        fifo[vo * 4 + 3] = c; vo = (vo + fec0) & 0xf;
                    } else {
                        byte codeaux = *src1++;
                        if (codeaux == 0) { next = 0; last = 0; }
                        bool fea = codetri == 0xfe;
                        uint feb = (uint)(codeaux >> 4), fec = (uint)(codeaux & 0xf);
                        a = codeaux != 0 ? next : 0;
                        if (fea) next++;
                        b = (feb == 0) ? next++ : fifo[((vo - feb) & 0xf) * 4 + 3];
                        c = (fec == 0) ? next++ : fifo[((vo - fec) & 0xf) * 4 + 3];
                        if (!fea) last = a = DecodeIndexFixed(ref src1, last);
                        if (feb == 0xf) last = b = DecodeIndexFixed(ref src1, last);
                        if (fec == 0xf) last = c = DecodeIndexFixed(ref src1, last);
                        fifo[vo * 4 + 3] = a; vo = (vo + 1) & 0xf;
                        fifo[vo * 4 + 3] = b; vo = (vo + ((feb == 0 || feb == 0xf) ? 1u : 0u)) & 0xf;
                        fifo[vo * 4 + 3] = c; vo = (vo + ((fec == 0 || fec == 0xf) ? 1u : 0u)) & 0xf;
                    }
                    fifo[to * 4] = b; fifo[to * 4 + 1] = a; fifo[to * 4 + 2] = c; to = (to + 1) & 0xf;
                    fifo[to * 4] = c; fifo[to * 4 + 1] = b; fifo[to * 4 + 2] = a; to = (to + 1) & 0xf;
                    fifo[to * 4] = a; fifo[to * 4 + 1] = c; fifo[to * 4 + 2] = b; to = (to + 1) & 0xf;
                    if (tbl != null) {
                        uint maxBC = Math.Max(b, c), max = Math.Max(maxBC, a);
                        if (max >= copied && max - copied < remaining && (tbl[max] & 0x3fffff) == 0) {
                            if (maxBC >= a) tbl[max] = (ulong)(max - (c >= b ? b : a)) << 0x2b | (ulong)(max - (c >= b ? a : c)) << 0x16;
                            else tbl[max] = (ulong)(max - c) << 0x2b | (ulong)(max - b) << 0x16;
                        }
                    }
                }
                if (u16) { o16[0] = (ushort)a; o16[1] = (ushort)b; o16[2] = (ushort)c; o16 += 3; }
                else { o32[0] = a; o32[1] = b; o32[2] = c; o32 += 3; }
            }
        }
        return next;
    }

    // Une valeur d'indice des encodages 2 et 3 : nouvelle (0), rappelée de la file (1 à 0x40) ou codée en delta.
    static uint Value(ref byte* src0, ref byte* src1, uint* fifo, ref uint vo, ref uint current) {
        byte code = *src0++;
        uint value;
        if (code == 0) {
            value = current++;
            fifo[vo] = value; vo = (vo + 1) & 0x3f;
        } else if (code < 0x41) {
            value = fifo[(vo - code) & 0x3f];
        } else {
            value = DecodeIndex(ref src1, current);
            fifo[vo] = value; vo = (vo + 1) & 0x3f;
        }
        return value;
    }
    static void Tbl(ulong* tbl, uint tblCount, uint idx, ulong v, bool onlyIfEmpty) {
        if (idx >= tblCount) return;
        if (onlyIfEmpty && (tbl[idx] & 0x3fffff) != 0) return;
        tbl[idx] = v;
    }
    static void TblPair(ulong* tbl, uint tblCount, uint bas, uint copied, uint value, uint v0, uint v1) {
        uint maxAB = Math.Max(value, v0), max = Math.Max(maxAB, v1);
        uint val0 = (maxAB >= v1) ? ((value >= v0) ? v1 : value) : v0;
        uint val1 = (maxAB >= v1) ? ((value >= v0) ? v0 : v1) : value;
        if (Math.Min(val0, val1) >= copied) Tbl(tbl, tblCount, bas + max, (ulong)(max - val0) << 0x2b | (ulong)(max - val1) << 0x16, true);
    }

    // Encodage 2 (bande de triangles). Le code de référence gère mal la file de sommets dans cette fonction
    // (position ignorée, mauvaise valeur poussée) : on reprend ici la logique de l'encodage 3, qui est cohérente.
    public static uint DecodeIndexBuffer2(void* dst, IndexFormat indexFormat, int indexCount, uint baseIndex, ulong* tbl, uint a6, uint tblCount, uint start, ref byte* src0, ref byte* src1) {
        TypeUsed[2]++;
        bool u16 = indexFormat == IndexFormat.U16;
        uint* fifo = stackalloc uint[64];
        for (int i = 0; i < 64; i++) fifo[i] = 0;
        uint vo = 0;
        uint current = start - baseIndex;
        ushort* o16 = (ushort*)dst; uint* o32 = (uint*)dst;
        uint copied = a6 - baseIndex, bas = baseIndex - a6;

        uint a = Value(ref src0, ref src1, fifo, ref vo, ref current);
        uint b = Value(ref src0, ref src1, fifo, ref vo, ref current);
        uint c = Value(ref src0, ref src1, fifo, ref vo, ref current);
        if (u16) { o16[0] = (ushort)a; o16[1] = (ushort)b; o16[2] = (ushort)c; } else { o32[0] = a; o32[1] = b; o32[2] = c; }
        current = (a != 0 || b != 1 || c != 2) ? current : 3;
        ulong unk = 0;
        if (tbl != null) {
            unk = (1UL << (int)((a & 0xf) << 2)) + (1UL << (int)((b & 0xf) << 2)) + (1UL << (int)((c & 0xf) << 2));
            if ((unk & 0x6666666666666666UL) == 0) {
                uint maxAC = Math.Max(a, c), max = Math.Max(maxAC, b);
                uint val0 = (maxAC >= b) ? ((c >= a) ? c : b) : c;
                uint val1 = (maxAC >= b) ? ((c >= a) ? a : b) : a;
                if (Math.Min(val1, val0) >= copied) Tbl(tbl, tblCount, bas + max, (ulong)(max - val1) << 0x2b | (ulong)(max - val0) << 0x16, false);
            }
        }
        if (indexCount < 4) return baseIndex + current;
        uint flip = 0;
        for (int i = 3; i < indexCount; ++i) {
            uint value = Value(ref src0, ref src1, fifo, ref vo, ref current);
            if (u16) o16[i] = (ushort)value; else o32[i] = value;
            if (tbl == null) continue;
            unk += 1UL << (int)((value & 0xf) << 2);
            uint v0 = u16 ? o16[i - 1 - flip] : o32[i - 1 - flip];
            uint v1 = u16 ? o16[i - 1 - (flip ^ 1)] : o32[i - 1 - (flip ^ 1)];
            uint v2 = u16 ? o16[i - 3] : o32[i - 3];
            bool unkCond = (unk & 0xeeeeeeeeeeeeeeeeUL) != 0;
            unk -= 1UL << (int)((v2 & 0xf) << 2);
            if ((unkCond || v0 >= value || v1 > value) || (!unkCond && value >= v0 && (unkCond || value != v0) && value == v1)
                || v2 > value || ((((!unkCond && value >= v0 && (unkCond || value != v0)) && value >= v1)
                && (unkCond || !(value >= v0) || value == v0 || value != v1)) && value == v2)) {
                if (!unkCond) TblPair(tbl, tblCount, bas, copied, value, v0, v1);
            } else {
                uint uVar2 = Math.Min(Math.Min(v0, v1), v2);
                if (copied > uVar2) {
                    if (!unkCond) TblPair(tbl, tblCount, bas, copied, value, v0, v1);
                } else {
                    Tbl(tbl, tblCount, bas + value, (ulong)(value - v2) | (ulong)(value - v0) << 0x16 | (ulong)(value - v1) << 0x2b, false);
                }
            }
            flip ^= 1;
        }
        return baseIndex + current;
    }

    // Encodage 3 (liste de points ou d'indices isolés)
    public static uint DecodeIndexBuffer3(void* dst, IndexFormat indexFormat, int indexCount, uint baseIndex, uint a5, ulong* decodeBuf, uint numCopied, uint start, ref byte* src0, ref byte* src1) {
        TypeUsed[3]++;
        bool u16 = indexFormat == IndexFormat.U16;
        uint* fifo = stackalloc uint[64];
        for (int i = 0; i < 64; i++) fifo[i] = 0;
        uint vo = 0;
        uint current = start - baseIndex;
        ushort* o16 = (ushort*)dst; uint* o32 = (uint*)dst;
        for (int i = 0; i < indexCount; ++i) {
            uint value = Value(ref src0, ref src1, fifo, ref vo, ref current);
            if (u16) o16[i] = (ushort)value; else o32[i] = value;
        }
        return baseIndex + current;
    }
}
