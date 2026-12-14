// Décodeur MeshCodec, partie sommets : portage de mc_VertexCodec.h, mc_VertexDecompressor.cpp
// (et, plus bas, mc_VertexCodec.cpp et mc_VertexDecompContext.cpp) de https://github.com/dt-12345/MeshCodec (GPL-2.0).
using System;

public enum ElementType : uint { U8 = 0, U16 = 1 }

public unsafe struct AttrStreamInfo { public ElementType elementType; public int tableCount; public int elementCount; }

public unsafe struct AllocationSet { public void* vertexCountStream, backrefCountStream, backrefOffsetStream, bitStream; }
public unsafe struct VertexDecodingStreamSet { public byte* vertexCountStream, backrefCountStream, backrefOffsetStream, bitStream; }
public struct VertexDecodingStreamSizes { public int vertexCountStreamSize, backrefCountStreamSize, backrefOffsetStreamSize, bitStreamSize; }
public struct VertexDecodeGroup {
    public uint vertexCount, backRefOffset;
    public uint RawCount { get { return vertexCount & 0xffff; } }
    public uint CopyCount { get { return vertexCount >> 0x10; } }
}

public unsafe class VertexStreamContext {
    public uint attrIndex;
    public ulong* indexBufferTable;       // renvoie aux triangles déjà décodés
    public uint* vertexBufferTable;       // renvoie aux sommets déjà décodés
    public byte* outputBuffer;
    public DecompContext decompContext;
    public uint[] attrFlags = new uint[16];
    public uint[] attrOffsets = new uint[16];
    public uint baseVertexIndex, vertexAlign, attrCount, totalVertexOutputSize, vertexOutputSize, maxAttrBitSize;
    public uint[] vertexBufferFlags = new uint[16];
    public uint[] localAttrOffsets = new uint[16];
}

// Table de décodage d'un flux d'octets : 0 = rANS à 4 états, 1 = codes préfixes lus sur 3 flux de bits, 2 = valeur répétée.
public unsafe class DecodingContext {
    public uint encoding, maxIndexBitSize, repeatEncodingValue;
    public ulong* indexMasks;             // 4 états rANS (Encoding1Struct)
    public uint _20;
    public ushort* decodingTable;         // 0x1800 entrées
    public void* work;                    // mémoire de travail de GenDecodingTable
}

public unsafe class BufferView { public byte* ptr; public uint offset; }

public static unsafe partial class VertexCodec {
    public static readonly uint[,] cVertexGroupEncodingTable = {
        { 1, 0 }, { 1, 2 }, { 1, 4 }, { 1, 6 }, { 2, 8 }, { 2, 0xc }, { 3, 0x10 }, { 3, 0x18 },
        { 4, 0x20 }, { 5, 0x30 }, { 6, 0x50 }, { 7, 0x90 }, { 8, 0x110 }, { 9, 0x210 }, { 0xa, 0x410 },
        { 0xb, 0x810 }, { 0xc, 0x1010 }, { 0xd, 0x2010 }, { 0xe, 0x4010 }, { 0xf, 0x8010 }, { 0x10, 0x10010 },
        { 0x12, 0x20010 }, { 0x14, 0x60010 }, { 0x18, 0x160010 }, { 0x1c, 0x116010 }, { 0, 0x11160010 },
    };

    static void W(void* p, bool u16, long i, uint v) { if (u16) ((ushort*)p)[i] = (ushort)v; else ((byte*)p)[i] = (byte)v; }

    static void DecodeFunction0(DecodingContext d, void* output, int count, int elementSize, bool u16, BufferView buffer) {
        ushort* tbl = d.decodingTable; uint bitSize = d.maxIndexBitSize;
        byte* inStream = buffer.ptr + buffer.offset;
        uint unk = d._20 & 0xf;
        if (unk != 0xf) {
            unk ^= 0xf;
            while (unk != 0) {
                byte b = *inStream++;
                uint nbytes = (uint)(b & 0xf);
                ulong value = (ulong)(b >> 4);
                if (nbytes != 0) {
                    if (nbytes > 3) {
                        for (int i = (b & 3) - (int)nbytes; i != 0; i += 4) {
                            value = (value << 0x10) | (uint)(inStream[0] << 8) | inStream[1];
                            value = (value << 0x10) | (uint)(inStream[2] << 8) | inStream[3];
                            inStream += 4;
                        }
                    }
                    for (int i = b & 3; i != 0; --i) value = (value << 8) | *inStream++;
                }
                uint low = unk & (uint)(-(int)unk);
                d.indexMasks[BitStreamReader.Clz32(low) ^ 0x1f] = value + 0x80000000UL;
                unk = low ^ unk;
            }
            d._20 |= 0xf;
        }
        uint mask = ~(0xFFFFFFFFu << (int)(bitSize & 0x1f));
        int sh = (int)(bitSize & 0x3f);
        uint* inStream32 = (uint*)inStream;
        uint* src = (uint*)tbl;
        long pos = 0;
        ulong* v = d.indexMasks;
        if (count > 3) {
            for (uint i = (uint)count >> 2; i != 0; --i) {
                for (int k = 0; k < 4; k++) {
                    uint index = (uint)v[k] & mask;
                    uint value = src[index];
                    W(output, u16, pos + (long)elementSize * k, tbl[0x1000 + index]);
                    v[k] = (v[k] >> sh) * (ulong)(value >> 0x10) + (ulong)(value & 0xffff);
                }
                for (int k = 0; k < 4; k++) if ((v[k] >> 0x1f) == 0) v[k] = *inStream32++ | (v[k] << 0x20);
                pos += (long)elementSize * 4;
            }
        }
        for (int k = 0; k < (count & 3); k++) {
            uint index = (uint)v[k] & mask;
            uint value = src[index];
            W(output, u16, pos, tbl[0x1000 + index]);
            pos += elementSize;
            ulong n = (v[k] >> sh) * (ulong)(value >> 0x10) + (ulong)(value & 0xffff);
            if ((n >> 0x1f) == 0) n = *inStream32++ | (n << 0x20);
            v[k] = n;
        }
        buffer.offset = (uint)((byte*)inStream32 - buffer.ptr);
    }

    static void DecodeFunction1(void* dst, bool u16, uint size, uint count, DecompContext ctx, uint* src, uint bitSize) {
        int shift = (int)((0x40u - bitSize) & 0x3f);
        long offset1 = (long)size * 3;
        uint off0 = ctx.bitStream0.off, off1 = ctx.bitStream1.off, off2 = ctx.bitStream2.off;
        ulong rem0 = ctx.bitStream0.rem, rem1 = ctx.bitStream1.rem, rem2 = ctx.bitStream2.rem;
        long o = 0;
        for (uint i = count / 0xc; i != 0; --i) {
            ulong value0 = rem0 | ctx.bitStream0.ReadRaw();
            ulong value1 = rem1 | ctx.bitStream1.ReadRawForwards();
            ulong value2 = rem2 | ctx.bitStream2.ReadRaw();
            uint s0 = 0, s1 = 0, s2 = 0;
            for (int r = 0; r < 4; r++) {
                uint v0 = src[(uint)(value0 >> shift)], v1 = src[(uint)(value1 >> shift)], v2 = src[(uint)(value2 >> shift)];
                W(dst, u16, o, v0); v0 >>= 0x10; value0 <<= (int)(v0 & 0x3f); s0 += v0;
                W(dst, u16, o + size, v1); v1 >>= 0x10; value1 <<= (int)(v1 & 0x3f); s1 += v1;
                W(dst, u16, o + 2L * size, v2); v2 >>= 0x10; value2 <<= (int)(v2 & 0x3f); s2 += v2;
                o += offset1;
            }
            off0 = (off0 | 0x38) - s0; off1 = (off1 | 0x38) - s1; off2 = (off2 | 0x38) - s2;
            ctx.bitStream0.off = off0; ctx.bitStream1.off = off1; ctx.bitStream2.off = off2;
            rem0 = value0; rem1 = value1; rem2 = value2;
        }
        uint remaining = count % 0xc;
        if (remaining != 0) {
            ulong value0 = rem0 | ctx.bitStream0.ReadRaw();
            ulong value1 = rem1 | ctx.bitStream1.ReadRawForwards();
            ulong value2 = rem2 | ctx.bitStream2.ReadRaw();
            off0 |= 0x38; off1 |= 0x38; off2 |= 0x38;
            for (; remaining > 3; remaining -= 3) {
                uint v0 = src[(uint)(value0 >> shift)], v1 = src[(uint)(value1 >> shift)], v2 = src[(uint)(value2 >> shift)];
                W(dst, u16, o, v0); v0 >>= 0x10; value0 <<= (int)(v0 & 0x3f); off0 -= v0;
                W(dst, u16, o + size, v1); v1 >>= 0x10; value1 <<= (int)(v1 & 0x3f); off1 -= v1;
                W(dst, u16, o + 2L * size, v2); v2 >>= 0x10; value2 <<= (int)(v2 & 0x3f); off2 -= v2;
                o += offset1;
            }
            {
                uint v = src[(uint)(value0 >> shift)];
                W(dst, u16, o, v); v >>= 0x10; value0 <<= (int)(v & 0x3f); off0 -= v;
            }
            if (remaining > 1) {
                uint v = src[(uint)(value1 >> shift)];
                W(dst, u16, o + size, v); v >>= 0x10; value1 <<= (int)(v & 0x3f); off1 -= v;
            }
            if (remaining > 2) {
                uint v = src[(uint)(value2 >> shift)];
                W(dst, u16, o + 2L * size, v); v >>= 0x10; value2 <<= (int)(v & 0x3f); off2 -= v;
            }
            rem0 = value0; rem1 = value1; rem2 = value2;
        }
        ctx.bitStream0.off = off0; ctx.bitStream1.off = off1; ctx.bitStream2.off = off2;
        ctx.bitStream0.rem = rem0; ctx.bitStream1.rem = rem1; ctx.bitStream2.rem = rem2;
    }

    static void DecodeFunction2(void* dst, bool u16, uint value, uint count, uint stride) {
        for (uint i = 0; i < count; i++) W(dst, u16, (long)i * stride, value);
    }

    public static void DecodeTable(void* dst, bool u16, int size, int count, DecodingContext d, BufferView view, DecompContext ctx) {
        switch (d.encoding) {
            case 0: DecodeFunction0(d, dst, count, size, u16, view); break;
            case 1: DecodeFunction1(dst, u16, (uint)size, (uint)count, ctx, (uint*)d.decodingTable, d.maxIndexBitSize); break;
            case 2: DecodeFunction2(dst, u16, d.repeatEncodingValue, (uint)count, (uint)size); break;
            default: throw new Exception("MeshCodec : encodage de flux inconnu " + d.encoding);
        }
    }

    public static void DecodeByteStream(void* dst, bool u16, int totalSize, int tblCount, uint elementSize, DecodingContext d, DecompContext ctx) {
        BufferView view = new BufferView();
        view.offset = 0;
        view.ptr = ctx.currentPos;
        if (tblCount < 1) return;
        uint bytesPerTable = u16 ? (uint)(totalSize >> 1 & 0x7fffffff) / (uint)tblCount : (uint)(totalSize / tblCount);
        int es = (int)(elementSize & 0x1f);
        uint alignAdd = ~(0xFFFFFFFFu << es);
        int index = 0;
        uint size = 0;
        int unit = u16 ? 2 : 1;
        while (index < tblCount) {
            GenDecodingTable(d, ctx);
            uint bitOffset = ctx.bitStream0.off;
            ulong remainder = ctx.bitStream0.rem;
            ulong value = ctx.bitStream0.ReadRaw() | remainder;
            int nbits = (int)(BitStreamReader.Clz(value) << 1 | 1);
            ctx.bitStream0.off = (bitOffset | 0x38) - (uint)nbits;
            ctx.bitStream0.rem = value << nbits;
            int remaining = (int)(value >> (0x40 - nbits));
            do {
                int tblSize = remaining << es;
                int remainingSubTblSize = (int)((bytesPerTable - size + alignAdd) >> es);
                uint offset = (uint)index + size * (uint)tblCount;
                uint elementCount = remainingSubTblSize > remaining ? (uint)tblSize : (bytesPerTable - size);
                if (remaining >= remainingSubTblSize) ++index;
                size = remainingSubTblSize > remaining ? (size + (uint)tblSize) : 0;
                remaining -= (int)((elementCount + alignAdd) >> es);
                DecodeTable((byte*)dst + (long)offset * unit, u16, tblCount, (int)elementCount, d, view, ctx);
            } while (remaining > 0);
        }
        ctx.currentPos = view.ptr + view.offset;
    }
}

// mc_VertexDecompressor.cpp
public unsafe class VertexDecompressor {
    IntPtr mDCtx;
    byte* mBuffer;
    uint mOffset, mBufferSize;
    DecodingContext mDecodingContext;
    StackAllocator mStackAllocator;

    public void Initialize(uint a3, IntPtr dctx, StackAllocator allocator) {
        mDCtx = dctx;
        mBuffer = (byte*)allocator.Alloc(0x80000, 8);
        mOffset = 0;
        mBufferSize = 0x80000;
        mDecodingContext = new DecodingContext();
        mDecodingContext.indexMasks = (ulong*)allocator.Alloc(4 * 8, 8);
        mDecodingContext.decodingTable = (ushort*)allocator.Alloc(0x1800 * 2 + 64, 8);
        mDecodingContext.work = allocator.Alloc(0x4000, 8);
        mStackAllocator = allocator;
        mDecodingContext._20 = 0;
    }
    public void Finalize_() { }      // tout est rendu par StackAllocator.FreeAll

    public void* ProcessBlock(out byte* dst, ElementType elementType, int tableCount, int elementCount, uint baseOutSize, DecompContext ctx) {
        int streamSize = elementCount * tableCount;
        int outputSize = streamSize << (int)((uint)elementType & 0x1f);
        bool u16 = elementType == ElementType.U16;
        int unit = u16 ? 2 : 1;
        byte* output;
        void* allocation;
        switch ((uint)ctx.bitStream0.Read(2)) {
            case 0: {       // suite de tables de décodage, chacune pouvant alimenter plusieurs flux de sortie
                output = (byte*)mStackAllocator.Alloc((ulong)((baseOutSize + (uint)outputSize + 0xf) & 0xfffffff0), 0x10);
                allocation = output;
                uint elementSize = (uint)((streamSize > -1 ? streamSize : streamSize + 0xf) >> 4);
                if (elementSize < 2) elementSize = 1;
                int temp = 0x20 - (int)BitStreamReader.Clz32(elementSize - 1);
                elementSize = temp >= 5 ? (uint)temp : 4;
                elementSize = streamSize < 0x4000 ? elementSize : 10;
                VertexCodec.DecodeByteStream(output, u16, outputSize, tableCount, elementSize, mDecodingContext, ctx);
                break;
            }
            case 1: {       // suite de tables de décodage, une seule sortie par table
                output = (byte*)mStackAllocator.Alloc((ulong)((baseOutSize + (uint)outputSize + 0xf) & 0xfffffff0), 0x10);
                allocation = output;
                BufferView view = new BufferView();
                view.ptr = ctx.currentPos;
                view.offset = 0;
                byte* outPtr = output;
                if (streamSize > 0x7ffff) {
                    for (uint i = (uint)(streamSize - 0x40000) >> 0x12; i != 0; --i) {
                        VertexCodec.GenDecodingTable(mDecodingContext, ctx);
                        VertexCodec.DecodeTable(outPtr, u16, 1, 0x40000, mDecodingContext, view, ctx);
                        outPtr += 0x40000 * unit;
                        streamSize -= 0x40000;
                    }
                }
                VertexCodec.GenDecodingTable(mDecodingContext, ctx);
                VertexCodec.DecodeTable(outPtr, u16, 1, streamSize, mDecodingContext, view, ctx);
                ctx.currentPos = view.ptr + view.offset;
                break;
            }
            case 2: {       // flux compressé par zstd
                allocation = null;
                uint offset = mOffset;
                McZstd.InsertBlocks(mDCtx, mBuffer + offset, (int)(mBufferSize - offset), mBuffer, (int)offset);
                if (offset + (uint)outputSize > 0x80000) {
                    mBufferSize = offset;
                    offset = 0;
                }
                McZstd.DecompressVertexStream(mDCtx, mBuffer + offset, outputSize, ctx, 0x20000);
                mOffset = offset + (uint)outputSize;
                output = mBuffer + offset;
                break;
            }
            default: {      // flux ni compressé ni encodé
                allocation = null;
                output = ctx.currentPos;
                ctx.currentPos += outputSize;
                break;
            }
        }
        dst = output;
        return allocation;
    }
}

// mc_VertexCodec.cpp : construction des tables de décodage
public static unsafe partial class VertexCodec {
    static uint Unzigzag(uint v) { return (uint)(-(int)(v & 1)) ^ (v >> 1); }
    static uint Clz(ulong v) { return BitStreamReader.Clz(v); }
    static uint Clz32(uint v) { return BitStreamReader.Clz32(v); }

    static ulong GenDecodingTableShifts_(ushort* dst, uint count, DecompContext ctx, uint a4, uint a5, ulong bitInfo) {
        uint bitOffset = ctx.bitStream0.off;
        ulong remainder = ctx.bitStream0.rem;
        int unkValue = 0;
        uint unk = a4 << 10;
        uint bits = (uint)(bitInfo & 0xffffffff);
        uint shift = (uint)(bitInfo >> 0x20);
        while (count != 0) {
            --count;
            ulong value = ctx.bitStream0.ReadRaw() | remainder;
            uint uVar2 = unk >> 10;
            uint nbits = uVar2 + Clz(value) * 2 + 1;
            bitOffset = (bitOffset | 0x38) - nbits;
            ctx.bitStream0.off = bitOffset;
            remainder = value << (int)nbits;
            uint raw = (uint)((-1 << (int)(uVar2 & 0x1f)) + unkValue) + (uint)(value >> (int)(0x40 - nbits));
            bits += Unzigzag(raw);
            shift -= bits;
            *dst++ = (ushort)bits;
            if (count == 0) break;
            unkValue = 0;
            unk = Math.Min(0x8000 - 0x400 * Clz32(shift), (unk * (0x10 - a5) + (0x8000 - 0x400 * Clz32(raw)) * a5) >> 4);
            if ((raw >> (int)(uVar2 & 0x1f)) != 0) continue;
            value = ctx.bitStream0.ReadRaw() | remainder;
            nbits = 0x20 - Clz32(count);
            uint i;
            if (Clz(value) >= nbits) {
                remainder = value << (int)nbits;
                bitOffset = (bitOffset | 0x38) - nbits;
                i = count;
                count = 0;
            } else {
                nbits = Clz(value) << 1 | 1;
                remainder = value << (int)nbits;
                bitOffset = (bitOffset | 0x38) - nbits;
                i = (uint)(value >> (int)(0x40 - nbits)) - 1;
                count -= i;
            }
            ctx.bitStream0.off = bitOffset;
            for (; i != 0; --i) {
                value = ctx.bitStream0.ReadRaw() | remainder;
                nbits = unk >> 10;
                remainder = value << (int)(nbits & 0x3f);
                bitOffset = (bitOffset | 0x38) - nbits;
                ctx.bitStream0.off = bitOffset;
                raw = (uint)((value >> 1) >> (int)(0x3f - nbits));
                bits += Unzigzag(raw);
                shift -= bits;
                *dst++ = (ushort)bits;
                unk = Math.Min(0x8000 - 0x400 * Clz32(shift), (unk * (0x10 - a5) + (0x8000 - 0x400 * Clz32(raw)) * a5) >> 4);
            }
            unkValue = 1 << (int)(unk >> 10);
        }
        ctx.bitStream0.off = bitOffset;
        ctx.bitStream0.rem = remainder;
        return bits | (ulong)shift << 0x20;
    }

    static ulong GenDecodingTableValues_(ushort* dst, uint count, DecompContext ctx, uint a4, uint a5, uint bas) {
        uint bitOffset = ctx.bitStream0.off;
        ulong remainder = ctx.bitStream0.rem;
        int unkValue = 0;
        uint unk = a4 << 10;
        while (count != 0) {
            --count;
            ulong value = ctx.bitStream0.ReadRaw() | remainder;
            uint uVar3 = unk >> 10;
            uint nbits = uVar3 + Clz(value) * 2 + 1;
            remainder = value << (int)nbits;
            bitOffset = (bitOffset | 0x38) - nbits;
            ctx.bitStream0.off = bitOffset;
            uint raw = (uint)((-1 << (int)(uVar3 & 0x1f)) + unkValue) + (uint)(value >> (int)(0x40 - nbits));
            bas += raw;
            *dst = (ushort)bas;
            ++bas;
            ++dst;
            if (count == 0) break;
            unkValue = 0;
            unk = (unk * (0x10 - a5) + (0x8000 - Clz32(raw) * 0x400) * a5) >> 4;
            if ((raw >> (int)(uVar3 & 0x1f)) != 0) continue;
            value = ctx.bitStream0.ReadRaw() | remainder;
            nbits = 0x20 - Clz32(count);
            uint i;
            if (Clz(value) >= nbits) {
                remainder = value << (int)(nbits & 0x3f);
                bitOffset = (bitOffset | 0x38) - nbits;
                i = count;
                count = 0;
            } else {
                nbits = Clz(value) << 1 | 1;
                remainder = value << (int)(nbits & 0x3f);
                bitOffset = (bitOffset | 0x38) - nbits;
                i = (uint)(value >> (int)(0x40 - nbits)) - 1;
                count -= i;
            }
            ctx.bitStream0.off = bitOffset;
            for (; i != 0; --i) {
                value = ctx.bitStream0.ReadRaw() | remainder;
                nbits = unk >> 10;
                remainder = value << (int)(nbits & 0x3f);
                bitOffset = (bitOffset | 0x38) - nbits;
                ctx.bitStream0.off = bitOffset;
                raw = (uint)((value >> 1) >> (int)(0x3f - nbits));
                bas += raw;
                *dst = (ushort)bas;
                ++bas;
                ++dst;
                unk = (unk * (0x10 - a5) + (0x8000 - Clz32(raw) * 0x400) * a5) >> 4;
            }
            unkValue = 1 << (int)(unk >> 10 & 0x1f);
        }
        ctx.bitStream0.off = bitOffset;
        ctx.bitStream0.rem = remainder;
        return bas;
    }

    // Encodage 0 (rANS) : pour chaque symbole, sa fréquence ; la table donne (rang dans le symbole, fréquence) puis le symbole.
    static void GenDecodingTable0(ushort* dst, int count0, int maxIndexBitSize, DecompContext ctx) {
        ushort* values = dst + (0x1800 - count0);
        ushort* shifts = dst + (0x1000 - count0);
        if (count0 < 0xb) {
            uint bitOffset = ctx.bitStream0.off;
            ulong remainder = ctx.bitStream0.rem;
            uint unk0 = 0, accumulator = 0;
            for (int i = 0; i < count0; ++i) {
                ulong value = ctx.bitStream0.ReadRaw() | remainder;
                uint nbits = (unk0 >> 10) + Clz(value) * 2 + 1;
                remainder = value << (int)(nbits & 0x3f);
                bitOffset = (bitOffset | 0x38) - nbits;
                uint delta = (uint)(-1 << (int)(unk0 >> 10 & 0x1f)) + (uint)(value >> (int)(0x40 - nbits));
                accumulator += delta;
                values[i] = (ushort)accumulator;
                ++accumulator;
                unk0 = (unk0 * 0xc - Clz32(delta) * 0x1000 + 0x20000) >> 4;
                ctx.bitStream0.off = bitOffset;
                ctx.bitStream0.rem = remainder;
            }
        } else {
            GenDecodingTableValues_(values, (uint)count0, ctx, 0, 3, 0);
        }
        uint unk = count0 < 0xb ? 0xfu : 0xeu;
        int max = 1 << maxIndexBitSize;
        int someCount = count0 != 0 ? max / count0 : 0;
        if (maxIndexBitSize < 4) maxIndexBitSize = 3;
        GenDecodingTableShifts_(shifts, (uint)(count0 - 1), ctx, (uint)(maxIndexBitSize - 2), unk, (uint)someCount | ((ulong)(uint)max << 0x20));
        ushort* out0 = dst;
        ushort* out1 = dst + 0x1000;
        for (int i = 0; i < count0 - 1; ++i) {
            ushort shift = *shifts++;
            ushort value = *values++;
            for (uint j = 0; j < shift; j++) { out0[0] = (ushort)j; out0[1] = shift; out0 += 2; *out1++ = value; }
            max -= shift;
        }
        ushort last = *values;
        for (int j = 0; j < max; j++) { out0[0] = (ushort)j; out0[1] = (ushort)max; out0 += 2; *out1++ = last; }
    }

    // Encodage 1 (codes préfixes) : nombre de symboles par longueur de code, puis les symboles ; la table donne (longueur, symbole).
    static void GenDecodingTable1(ushort* dst, DecompContext ctx, int count0, int maxIndexBitSize) {
        uint shiftIndex = (uint)(0x800 - maxIndexBitSize);
        uint valueIndex = (uint)(0x800 - count0);
        uint bitOffset = ctx.bitStream0.off | 0x38;
        ulong remainder = ctx.bitStream0.ReadRaw() | ctx.bitStream0.rem;
        int bitsRemaining = count0;
        ushort* o = dst;
        uint endIndex;
        if (maxIndexBitSize < 2) {
            endIndex = shiftIndex;
        } else {
            for (int i = 0; i != maxIndexBitSize - 1; ++i) {
                if (bitOffset < 10) {
                    remainder |= ctx.bitStream0.ReadRaw();
                    bitOffset |= 0x38;
                    ctx.bitStream0.off = bitOffset;
                }
                uint mask = 0xFFFFFFFFu << (i + 1);
                int max = bitsRemaining - 1;
                mask = max < (int)(~mask) ? (uint)max : ~mask;
                uint nbits = 0x20 - Clz32(mask);
                uint value = nbits == 0 ? 0 : (uint)(remainder >> (int)(0x40 - nbits));
                remainder <<= (int)(nbits & 0x3f);
                bitOffset -= (nbits & 0x3f);
                ctx.bitStream0.off = bitOffset;
                o[(shiftIndex + i) * 2 + 1] = (ushort)value;
                bitsRemaining -= (int)value;
            }
            endIndex = 0x7ff;
        }
        ctx.bitStream0.off = bitOffset;
        o[endIndex * 2 + 1] = (ushort)bitsRemaining;
        ushort* shiftBuffer = dst + shiftIndex * 2;
        ushort* valueBuffer = dst + valueIndex * 2;
        uint unk = 0, indexBits = 0;
        int accumulator = 0;
        for (uint i = (uint)count0; i != 0; --i) {
            if (indexBits == 0) {
                while (indexBits == 0) {
                    indexBits = shiftBuffer[1];
                    shiftBuffer += 2;
                }
                accumulator = 0;
            }
            remainder |= ctx.bitStream0.ReadRaw();
            uint nbits = (unk >> 10) + Clz(remainder) * 2 + 1;
            uint delta = (uint)(-1 << (int)(unk >> 10 & 0x1f)) + (uint)(remainder >> (int)(0x40 - nbits));
            remainder <<= (int)nbits;
            bitOffset = (bitOffset | 0x38) - nbits;
            ctx.bitStream0.off = bitOffset;
            accumulator += (int)delta;
            *valueBuffer = (ushort)accumulator;
            valueBuffer += 2;
            ++accumulator;
            --indexBits;
            unk = (unk * 0xc - Clz32(delta) * 0x1000 + 0x20000) >> 4;
        }
        // propagation des valeurs au reste de la table
        uint bas = 0, remainingShift;
        uint* outBuf = (uint*)dst;
        if (maxIndexBitSize < 2) {
            remainingShift = o[shiftIndex * 2 + 1];
        } else {
            uint valueCount = 1u << ((maxIndexBitSize - 1) & 0x1f);
            for (int i = 1; i != maxIndexBitSize; ++i) {
                uint v = o[shiftIndex * 2 + 1];
                if (v != 0) {
                    if (valueCount == 0) {
                        valueIndex += v;
                    } else {
                        for (uint n = 0; n < v; n++) {
                            for (uint j = 0; j < valueCount; j++) outBuf[bas + j] = ((uint)i << 0x10) | o[valueIndex * 2];
                            ++valueIndex;
                            bas += valueCount;
                        }
                    }
                }
                ++shiftIndex;
                valueCount >>= 1;
            }
            remainingShift = o[0xfff];
        }
        for (uint n = 0; n < remainingShift; n++) {
            outBuf[bas++] = ((uint)maxIndexBitSize << 0x10) | o[valueIndex * 2];
            ++valueIndex;
        }
        ctx.bitStream0.off = bitOffset;
        ctx.bitStream0.rem = remainder;
    }

    public static void GenDecodingTable(DecodingContext d, DecompContext ctx) {
        ulong remainder = ctx.bitStream0.rem;
        uint bitOffset = ctx.bitStream0.off | 0x38;
        ulong value = ctx.bitStream0.ReadRaw() | remainder;
        uint bitCount;
        if ((value >> 0x3f) != 0) {
            bitOffset -= 9;
            remainder = value << 9;
            bitCount = (uint)(((value >> 0x3b) & 0xf) | ((value >> 0x33) & 0x70)) + 0x11;
            if (((value >> 0x3a) & 1) != 0) {
                bitCount += (uint)((value >> 0x2d) & 0x180) + 0x80;
                bitOffset -= 3;
                remainder <<= 3;
                if (((value >> 0x36) & 1) != 0) {
                    bitCount += (uint)((value >> 0x24) & 0xfe00) + 0x200;
                    bitOffset -= 7;
                    remainder <<= 7;
                }
            }
        } else {
            bitOffset -= 5;
            uint count = (uint)((value >> 0x3b) & 0xf);
            remainder = value << 5;
            if (count == 0) {           // valeur répétée, lue comme un entier à longueur variable
                uint repeatValue = 0;
                do {
                    value = remainder;
                    remainder <<= 8;
                    repeatValue = (uint)((value >> 0x38) & 0x7f) | repeatValue << 7;
                    bitOffset -= 8;
                } while ((value >> 0x3f) != 0);
                d.repeatEncodingValue = repeatValue;
                d.encoding = 2;
                ctx.bitStream0.off = bitOffset;
                ctx.bitStream0.rem = remainder;
                return;
            }
            bitCount = count + 1;
        }
        d.encoding = (uint)(remainder >> 0x3f);
        d.maxIndexBitSize = (uint)((remainder >> 0x3b) & 0xf);
        ctx.bitStream0.off = bitOffset - 5;
        ctx.bitStream0.rem = remainder << 5;
        if (d.encoding == 0) GenDecodingTable0(d.decodingTable, (int)bitCount, (int)d.maxIndexBitSize, ctx);
        else GenDecodingTable1(d.decodingTable, ctx, (int)bitCount, (int)d.maxIndexBitSize);
    }
}

// mc_VertexDecompContext.cpp : découpage d'un bloc de sommets en groupes (sommets codés + sommets recopiés)
public unsafe class VertexDecompContext {
    public VertexDecodeGroup* groups;
    public uint numGroups;
    public uint stage;              // 0 = groupes lus d'avance pour tous les attributs, 1 = lus attribut par attribut, 2 = invalide
    public uint groupMask;
    VertexDecodingStreamSizes blockSizes;
    AllocationSet allocations;
    VertexDecodingStreamSet decodeStreams;
    BitStreamReader bitStream;
    VertexDecodeGroup* currentGroup;
    byte* dummy;

    void Ensure(StackAllocator allocator) {
        if (dummy == null) { dummy = (byte*)allocator.Alloc(64, 8); currentGroup = (VertexDecodeGroup*)allocator.Alloc(16, 8); }
    }
    void ReadStreams(DecompContext ctx, VertexDecompressor decompressor) {
        allocations = new AllocationSet();
        byte* s;
        if (blockSizes.vertexCountStreamSize < 1) decodeStreams.vertexCountStream = dummy;
        else { allocations.vertexCountStream = decompressor.ProcessBlock(out s, ElementType.U8, 1, blockSizes.vertexCountStreamSize, 0, ctx); decodeStreams.vertexCountStream = s; }
        if (blockSizes.backrefCountStreamSize < 1) decodeStreams.backrefCountStream = dummy;
        else { allocations.backrefCountStream = decompressor.ProcessBlock(out s, ElementType.U8, 1, blockSizes.backrefCountStreamSize, 0, ctx); decodeStreams.backrefCountStream = s; }
        if (blockSizes.backrefOffsetStreamSize < 1) decodeStreams.backrefOffsetStream = dummy;
        else { allocations.backrefOffsetStream = decompressor.ProcessBlock(out s, ElementType.U16, 1, blockSizes.backrefOffsetStreamSize, 0, ctx); decodeStreams.backrefOffsetStream = s; }
        if (blockSizes.bitStreamSize < 1) decodeStreams.bitStream = dummy;
        else { allocations.bitStream = decompressor.ProcessBlock(out s, ElementType.U8, 1, blockSizes.bitStreamSize, 0xf, ctx); decodeStreams.bitStream = s; }
        bitStream = new BitStreamReader(decodeStreams.bitStream, false);
    }
    void FreeStreams(StackAllocator allocator) {
        allocator.Free(allocations.bitStream);
        allocator.Free(allocations.backrefOffsetStream);
        allocator.Free(allocations.backrefCountStream);
        allocator.Free(allocations.vertexCountStream);
        allocations = new AllocationSet();
    }

    public void ReadVertexBlockGroup(DecompContext ctx, VertexDecompressor decompressor, uint attrCount, StackAllocator allocator) {
        Ensure(allocator);
        groupMask = (uint)ctx.bitStream0.Read(attrCount);
        if (groupMask == 0) { stage = 1; return; }
        stage = (uint)ctx.bitStream0.Read(1);
        if (stage == 1) return;
        uint count = BitStreamReader.Popcount(groupMask);
        blockSizes.vertexCountStreamSize = (int)Meshopt.DecodeVByte(ref ctx.currentPos);
        blockSizes.bitStreamSize = (int)Meshopt.DecodeVByte(ref ctx.currentPos);
        blockSizes.backrefCountStreamSize = blockSizes.vertexCountStreamSize - (int)count;
        blockSizes.backrefOffsetStreamSize = blockSizes.vertexCountStreamSize - (int)ctx.bitStream0.Read(0x20 - BitStreamReader.Clz32(count));
        ReadStreams(ctx, decompressor);
    }

    public int ProcessVertexBlockGroup(ref VertexDecodeGroup* outGroups, ref uint groupCount, DecompContext ctx, VertexDecompressor decompressor,
                                       VertexStreamContext streamCtx, uint vertexCount, StackAllocator allocator) {
        Ensure(allocator);
        uint oldMask = groupMask;
        groupMask >>= 1;
        if ((oldMask & 1) == 0) {
            currentGroup->vertexCount = vertexCount;
            currentGroup->backRefOffset = 0;
            outGroups = currentGroup;
            groupCount = 1;
            return (int)vertexCount;
        }
        uint attrFlags = streamCtx.attrFlags[streamCtx.attrIndex];
        uint unk = attrFlags >> 3 & 3;
        uint sizeBytes = (((attrFlags >> 8 & 0xff) + 7) >> 3) * (attrFlags & 7);
        uint format = sizeBytes > 5 ? 1u : (sizeBytes < 3 ? 3u : 2u);
        if (stage == 0) {
            if (oldMask < 2) {
                numGroups = (uint)blockSizes.vertexCountStreamSize;
            } else {
                numGroups = Meshopt.DecodeVByte(ref ctx.currentPos);
                blockSizes.vertexCountStreamSize -= (int)numGroups;
            }
            groups = (VertexDecodeGroup*)allocator.Alloc((ulong)Math.Max(numGroups, 1u) * 8, 8);
            uint vertCount = VertexCodec.Parse(groups, (int)numGroups, ref decodeStreams, ref bitStream, attrFlags >> 0x18, unk, format, vertexCount);
            outGroups = groups;
            groupCount = numGroups;
            return (int)vertCount;
        } else {
            if (stage != 1) return 0;
            blockSizes.vertexCountStreamSize = (int)Meshopt.DecodeVByte(ref ctx.currentPos);
            numGroups = (uint)blockSizes.vertexCountStreamSize;
            blockSizes.bitStreamSize = (int)Meshopt.DecodeVByte(ref ctx.currentPos);
            blockSizes.backrefCountStreamSize = blockSizes.vertexCountStreamSize - 1;
            blockSizes.backrefOffsetStreamSize = blockSizes.vertexCountStreamSize - (int)ctx.bitStream0.Read(1);
            groups = (VertexDecodeGroup*)allocator.Alloc((ulong)Math.Max(numGroups, 1u) * 8, 8);
            ReadStreams(ctx, decompressor);
            uint vertCount = VertexCodec.Parse(groups, (int)numGroups, ref decodeStreams, ref bitStream, attrFlags >> 0x18, unk, format, vertexCount);
            FreeStreams(allocator);
            outGroups = groups;
            groupCount = numGroups;
            return (int)vertCount;
        }
    }

    public void FinishGroupProcessing(StackAllocator allocator) {
        if ((stage == 0 || stage == 1) && groups != null) {
            allocator.Free(groups);
            groups = null;
            numGroups = 0;
        }
    }
    public void Reset(StackAllocator allocator) {
        if (stage == 0) FreeStreams(allocator);
        stage = 2;
        groupMask = 0;
    }
}

public static unsafe partial class VertexCodec {
    // Nombre codé sur un octet : direct sous 0x10, sinon base + bits supplémentaires lus dans le flux de bits.
    static uint Coded(byte codepoint, ref BitStreamReader bits) {
        if (codepoint <= 0xf) return codepoint;
        uint n = cVertexGroupEncodingTable[codepoint - 0x10, 0];
        return cVertexGroupEncodingTable[codepoint - 0x10, 1] + (n == 0 ? 0 : (uint)bits.ReadForwards(n)) + 0x10;
    }

    public static void ReadVertexInfoTableBlock(ref VertexDecodingStreamSet streams, ref VertexDecodingStreamSizes sizes, ref AllocationSet allocations, uint a4, DecompContext ctx, VertexDecompressor decompressor) {
        int count = (int)Meshopt.DecodeVByte(ref ctx.currentPos);
        streams = new VertexDecodingStreamSet(); allocations = new AllocationSet();
        if (count < 1) {
            sizes.vertexCountStreamSize = 0;
            sizes.backrefCountStreamSize = count;
            sizes.backrefOffsetStreamSize = count;
            sizes.bitStreamSize = 0;
        } else {
            sizes.vertexCountStreamSize = (int)Meshopt.DecodeVByte(ref ctx.currentPos);
            sizes.backrefCountStreamSize = count;
            sizes.backrefOffsetStreamSize = count;
            sizes.bitStreamSize = (int)Meshopt.DecodeVByte(ref ctx.currentPos);
        }
        byte* s;
        if (sizes.vertexCountStreamSize >= 1) { allocations.vertexCountStream = decompressor.ProcessBlock(out s, ElementType.U8, 1, sizes.vertexCountStreamSize, 0, ctx); streams.vertexCountStream = s; }
        if (sizes.backrefCountStreamSize >= 1) { allocations.backrefCountStream = decompressor.ProcessBlock(out s, ElementType.U8, 1, sizes.backrefCountStreamSize, 0, ctx); streams.backrefCountStream = s; }
        if (sizes.backrefOffsetStreamSize >= 1) { allocations.backrefOffsetStream = decompressor.ProcessBlock(out s, ElementType.U8, 1, sizes.backrefOffsetStreamSize, 0, ctx); streams.backrefOffsetStream = s; }
        if (sizes.bitStreamSize >= 1) { allocations.bitStream = decompressor.ProcessBlock(out s, ElementType.U8, 1, sizes.bitStreamSize, 0xf, ctx); streams.bitStream = s; }
    }

    // Table des sommets doublons : tbl[i] != 0 renvoie à un sommet identique déjà décodé.
    public static void DecodeVertexInfoTable(uint* tbl, uint numVertices, ref VertexDecodingStreamSet inputStreams, ref VertexDecodingStreamSizes inputStreamSizes, uint a5, ref VertexInfoTableInfo a6, uint baseVertex) {
        uint backRefOffsetCount = (uint)inputStreamSizes.backrefOffsetStreamSize;
        if (backRefOffsetCount == 0 || inputStreamSizes.backrefOffsetStreamSize < 0) {
            for (uint i = 0; i < numVertices; i++) tbl[i] = 0;
            return;
        }
        uint indexAccumulator = a6._00, unkCounter = a6._04;
        int copied = 0;
        byte* vertexCountStream = inputStreams.vertexCountStream;
        byte* indexStream = inputStreams.backrefCountStream;
        byte* fifoIndexStream = inputStreams.backrefOffsetStream;
        BitStreamReader reader = new BitStreamReader(inputStreams.bitStream, false);
        int lastIndex = -1;
        uint mask = a6._0c;
        for (uint i = backRefOffsetCount; i != 0; --i) {
            int index = (int)Coded(*indexStream++, ref reader);
            int packedValue = (int)Coded(*fifoIndexStream++, ref reader);
            index += lastIndex;
            lastIndex = index;
            int unkIndexValue = (-(packedValue & 1) ^ (packedValue >> 1)) + (int)indexAccumulator;
            unkIndexValue += (int)(unkCounter + 1) & (unkIndexValue >> 0x1f);
            indexAccumulator = (uint)unkIndexValue - ((int)unkCounter >= unkIndexValue ? 0 : unkCounter + 1);
            uint fifoIndex = indexAccumulator & mask;
            if (indexAccumulator == unkCounter) {
                a6._10[fifoIndex] = (uint)((index + (int)baseVertex) * -8) | (*vertexCountStream++);
                ++unkCounter;
            } else {
                for (; copied < index && copied < (int)numVertices; copied++) tbl[copied] = 0;
                copied = index + 1;
                if ((uint)index < numVertices) tbl[index] = a6._10[fifoIndex] + (uint)((index + (int)baseVertex) * 8);
                a6._10[fifoIndex] = (uint)((index + (int)baseVertex) * -8);
            }
        }
        for (; copied < (int)numVertices; copied++) tbl[copied] = 0;
        a6._00 = indexAccumulator;
        a6._04 = unkCounter;
    }

    public static uint Parse(VertexDecodeGroup* groups, int count, ref VertexDecodingStreamSet inputStreams, ref BitStreamReader bitStream, uint stride, uint a6, uint format, uint totalVertexCount) {
        byte* vertexCountStream = inputStreams.vertexCountStream;
        byte* backrefCountStream = inputStreams.backrefCountStream;
        ushort* backrefOffsetStream = (ushort*)inputStreams.backrefOffsetStream;
        VertexDecodeGroup* baseGroup = groups - 1;
        int totalRemaining = 0, vertexCount = 0;
        uint advanceIndex = 0;
        for (int i = count; i > 1; --i) {
            uint vertCount = Coded(*vertexCountStream++, ref bitStream);
            uint backrefs = Coded(*backrefCountStream++, ref bitStream);
            ushort codepointo = *backrefOffsetStream++;
            uint backrefIndex = codepointo;
            int backrefOffset;
            if (codepointo > 2) {
                uint nbits = (uint)(codepointo - 3) & 0x1f;
                ulong value = bitStream.ReadForwards(nbits);
                backrefOffset = (int)((ulong)(uint)(((codepointo - 3) >> 5) << (int)a6) + ((nbits == 0 ? 0 : value) + (ulong)(~(0xFFFFFFFFu << (int)nbits))) * stride);
                baseGroup += advanceIndex + 1;
                advanceIndex = 0;
            } else {
                if (vertCount == 0) ++backrefIndex;
                backrefOffset = (int)(baseGroup - backrefIndex)->backRefOffset;
                if (backrefIndex != 0) { baseGroup += advanceIndex + 1; advanceIndex = 0; }
                else advanceIndex = advanceIndex + 1;
            }
            groups->vertexCount = vertCount | (backrefs + format) << 0x10;
            groups->backRefOffset = (uint)backrefOffset;
            ++groups;
            totalRemaining += (int)(vertCount + backrefs + format);
            vertexCount += (int)vertCount;
        }
        uint lastCount = Coded(*vertexCountStream++, ref bitStream);
        uint backrefCount = 0, lastOffset = 0;
        if (lastCount + (uint)totalRemaining < totalVertexCount) {
            backrefCount = totalVertexCount - (lastCount + (uint)totalRemaining);
            ushort codepointo = *backrefOffsetStream++;
            uint backrefIndex = codepointo;
            if (codepointo < 3) {
                if (lastCount == 0) ++backrefIndex;
                lastOffset = (baseGroup - backrefIndex)->backRefOffset;
            } else {
                uint nbits = (uint)(codepointo - 3) & 0x1f;
                ulong value = bitStream.ReadForwards(nbits);
                lastOffset = (uint)((ulong)(uint)(((codepointo - 3) >> 5) << (int)a6) + ((nbits == 0 ? 0 : value) + (ulong)(~(0xFFFFFFFFu << (int)nbits))) * stride);
            }
        }
        groups->vertexCount = lastCount | backrefCount << 0x10;
        groups->backRefOffset = lastOffset;
        inputStreams.vertexCountStream = vertexCountStream;
        inputStreams.backrefCountStream = backrefCountStream;
        inputStreams.backrefOffsetStream = (byte*)backrefOffsetStream;
        return lastCount + (uint)vertexCount;
    }
}
