// Décodeur MeshCodec (maillages compressés de Tears of the Kingdom : .bfres.mc, .chunk).
// Portage en C# du décodeur de référence de dt-12345, https://github.com/dt-12345/MeshCodec (GPL-2.0) :
// mc_BitStream.h, mc_Zstd.cpp, mc_StackAllocator.cpp, mc_Codec.cpp, mc_MeshCodec.cpp.
// Ce fichier et les autres mc_*.cs restent donc sous GPL-2.0.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public unsafe struct BitStreamReader {
    public byte* s; public ulong rem; public uint off; public bool reverse;
    public BitStreamReader(byte* stream, bool rev) { s = stream; rem = 0; off = 0; reverse = rev; }

    public static ulong Swap(ulong v) {
        v = (v & 0x00000000FFFFFFFFUL) << 32 | (v & 0xFFFFFFFF00000000UL) >> 32;
        v = (v & 0x0000FFFF0000FFFFUL) << 16 | (v & 0xFFFF0000FFFF0000UL) >> 16;
        return (v & 0x00FF00FF00FF00FFUL) << 8 | (v & 0xFF00FF00FF00FF00UL) >> 8;
    }
    public static uint Swap32(uint v) {
        v = (v & 0x0000FFFFu) << 16 | (v & 0xFFFF0000u) >> 16;
        return (v & 0x00FF00FFu) << 8 | (v & 0xFF00FF00u) >> 8;
    }
    public static uint Clz(ulong v) { if (v == 0) return 0x20; uint n = 0; while ((v & 0x8000000000000000UL) == 0) { v <<= 1; n++; } return n; }
    public static uint Clz32(uint v) { if (v == 0) return 0x20; uint n = 0; while ((v & 0x80000000u) == 0) { v <<= 1; n++; } return n; }
    public static uint Popcount(uint v) {
        v -= (v >> 1 & 0x55555555);
        v = (v & 0x33333333) + (v >> 2 & 0x33333333);
        return ((v + (v >> 4)) & 0x0F0F0F0F) * 0x01010101 >> 0x18;
    }

    // toujours vers l'arrière
    public ulong Read(uint nbits) {
        ulong value = *(ulong*)s >> (int)(off & 0x3fu) | rem;
        s -= (off >> 3) ^ 7;
        off = (off | 0x38u) - nbits;
        rem = value << (int)nbits;
        return value >> (int)(0x40u - nbits);
    }
    // toujours vers l'avant
    public ulong ReadForwards(uint nbits) {
        ulong value = Swap(*(ulong*)s) >> (int)(off & 0x3fu) | rem;
        s += (off >> 3) ^ 7;
        off = (off | 0x38u) - nbits;
        rem = value << (int)nbits;
        return value >> (int)(0x40u - nbits);
    }
    public ulong ReadRaw() {
        ulong value = *(ulong*)s >> (int)(off & 0x3fu);
        s -= (off >> 3) ^ 7;
        return value;
    }
    public ulong ReadRawForwards() {
        ulong value = Swap(*(ulong*)s) >> (int)(off & 0x3fu);
        s += (off >> 3) ^ 7;
        return value;
    }
    public ulong ReadZeroes() {
        ulong value = *(ulong*)s >> (int)(off & 0x3fu) | rem;
        uint numZeroes = Clz(value);
        s -= (off >> 3) ^ 7;
        off = (off | 0x38u) - (numZeroes + 1);
        rem = value << (int)(numZeroes + 1);
        return numZeroes;
    }
    public ulong DirectionalRead(uint nbits) {
        ulong value = (reverse ? *(ulong*)s : Swap(*(ulong*)s)) >> (int)(off & 0x3fu) | rem;
        if (reverse) s -= (off >> 3) ^ 7; else s += (off >> 3) ^ 7;
        off = (off | 0x38u) - nbits;
        rem = value << (int)nbits;
        return value >> (int)(0x40u - nbits);
    }
}

public unsafe class DecompContext {
    public BitStreamReader bitStream0, bitStream1, bitStream2;
    public byte* currentPos;
}

public unsafe class StreamContext { public byte* stream; public ulong size; public ulong alignment; }

// Remplace le StackAllocator du jeu : mémoire native remise à zéro, avec une marge autour de chaque bloc
// (les lecteurs de bits lisent 8 octets d'un coup). Tout est libéré d'un coup par FreeAll.
public unsafe class StackAllocator {
    const int PAD = 32;
    HashSet<IntPtr> live = new HashSet<IntPtr>();
    public void* Alloc(ulong size, long alignment) {
        if (size == 0) return null;
        IntPtr p = Marshal.AllocHGlobal((IntPtr)((long)size + 2 * PAD));
        byte* b = (byte*)p; long n = (long)size + 2 * PAD;
        for (long i = 0; i < n; i++) b[i] = 0;
        live.Add(p);
        return b + PAD;
    }
    public void Free(void* ptr) {
        if (ptr == null) return;
        IntPtr p = (IntPtr)((byte*)ptr - PAD);
        if (live.Remove(p)) Marshal.FreeHGlobal(p);
    }
    public void FreeAll() { foreach (IntPtr p in live) Marshal.FreeHGlobal(p); live.Clear(); }
}

public unsafe class WorkBuffer { public byte* addr; public uint offset, capacity, size; }

public static unsafe class McZstd {
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr ZSTD_createDCtx();
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)] static extern UIntPtr ZSTD_freeDCtx(IntPtr ctx);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)] static extern UIntPtr ZSTD_decompressBegin(IntPtr ctx);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)] static extern UIntPtr ZSTD_decompressBlock(IntPtr ctx, void* dst, UIntPtr cap, void* src, UIntPtr n);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)] static extern UIntPtr ZSTD_insertBlock(IntPtr ctx, void* start, UIntPtr n);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)] static extern uint ZSTD_isError(UIntPtr code);
    [DllImport("libzstd", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr ZSTD_getErrorName(UIntPtr code);

    // Le décodeur du jeu remet à 1, 4, 8 les « décalages répétés » rangés dans le contexte zstd (dctx->entropy.rep).
    // La DLL ne l'expose pas : on écrit au même endroit, après avoir vérifié que c'est bien là (zstd 1.5.x, 64 bits).
    const int REP = 26684;
    static void ResetRep(IntPtr d) { int* r = (int*)((byte*)d + REP); r[0] = 1; r[1] = 4; r[2] = 8; }

    public static IntPtr SetupDCtx() {
        IntPtr d = ZSTD_createDCtx();
        int* r = (int*)((byte*)d + REP); r[0] = r[1] = r[2] = 0x55555555;
        ZSTD_decompressBegin(d);
        if (r[0] != 1 || r[1] != 4 || r[2] != 8) throw new Exception("libzstd : disposition du contexte inattendue (version differente de 1.5.x ?)");
        return d;
    }
    public static void FreeDCtx(IntPtr d) { if (d != IntPtr.Zero) ZSTD_freeDCtx(d); }
    static uint Check(UIntPtr r) {
        if (ZSTD_isError(r) != 0) throw new Exception("zstd (bloc) : " + Marshal.PtrToStringAnsi(ZSTD_getErrorName(r)));
        return (uint)r;
    }
    static void Copy(void* dst, void* src, uint n) { byte* d = (byte*)dst, s = (byte*)src; for (uint i = 0; i < n; i++) d[i] = s[i]; }

    public static void DecompressBlock(IntPtr dctx, void* dst, ulong dstSize, void* src, ulong srcSize, uint notCompressed) {
        ProcessBlock(dctx, dst, dstSize, src, srcSize, notCompressed);
    }
    public static void InsertUncompressedBlock(IntPtr dctx, void* dst, int size) {
        if (size != 0) Check(ZSTD_insertBlock(dctx, dst, (UIntPtr)(uint)size));
        ResetRep(dctx);
    }
    public static void InsertBlocks(IntPtr dctx, void* buf1, int bufSize1, void* buf2, int bufSize2) {
        if (bufSize1 != 0) Check(ZSTD_insertBlock(dctx, buf1, (UIntPtr)(uint)bufSize1));
        if (bufSize2 != 0) Check(ZSTD_insertBlock(dctx, buf2, (UIntPtr)(uint)bufSize2));
        ResetRep(dctx);
    }
    public static uint ProcessBlock(IntPtr dctx, void* dst, ulong dstSize, void* src, ulong srcSize, uint notCompressed) {
        if (notCompressed != 0) {
            Copy(dst, src, (uint)srcSize);
            return Check(ZSTD_insertBlock(dctx, dst, (UIntPtr)(uint)srcSize));
        }
        return Check(ZSTD_decompressBlock(dctx, dst, (UIntPtr)(uint)dstSize, src, (UIntPtr)(uint)srcSize));
    }
    public static uint DecompressIndexStream(IntPtr dctx, DecompContext ctx, ref byte* outBuf, WorkBuffer buffer, int numBlocks) {
        uint offset, size; byte* bas;
        if (buffer.offset + (uint)(numBlocks * 0x20000) > buffer.capacity) {
            buffer.size = buffer.offset;
            offset = 0; size = buffer.offset; bas = buffer.addr;
        } else {
            size = buffer.size; offset = buffer.offset; bas = outBuf;
        }
        InsertBlocks(dctx, buffer.addr + offset, (int)(size - offset), buffer.addr, (int)offset);
        for (int i = 0; i < numBlocks; ++i) {
            uint inSize = Meshopt.DecodeVByte(ref ctx.currentPos);
            offset += ProcessBlock(dctx, buffer.addr + offset, 0x20000, ctx.currentPos, inSize, (uint)ctx.bitStream0.Read(1));
            ctx.currentPos += inSize;
        }
        outBuf = bas;
        buffer.offset = offset;
        return (uint)(offset + (buffer.addr - bas));
    }
    public static void DecompressVertexStream(IntPtr dctx, void* dstv, int dstSize, DecompContext ctx, int maxBlockSize) {
        byte* dst = (byte*)dstv;
        uint isNotCompressed = (uint)ctx.bitStream0.Read(1);
        int dstCapacity = dstSize;
        if (dstSize > maxBlockSize) {
            while (dstCapacity > maxBlockSize) {
                if (isNotCompressed != 0) {
                    Copy(dst, ctx.currentPos, (uint)maxBlockSize);
                    Check(ZSTD_insertBlock(dctx, dst, (UIntPtr)(uint)maxBlockSize));
                    ctx.currentPos += maxBlockSize;
                } else {
                    uint blockSize = Meshopt.DecodeVByte(ref ctx.currentPos);
                    Check(ZSTD_decompressBlock(dctx, dst, (UIntPtr)(uint)maxBlockSize, ctx.currentPos, (UIntPtr)blockSize));
                    ctx.currentPos += blockSize;
                }
                dstCapacity -= maxBlockSize;
                dst += maxBlockSize;
                isNotCompressed = (uint)ctx.bitStream0.Read(1);
            }
        }
        if (isNotCompressed != 0) {
            Copy(dst, ctx.currentPos, (uint)dstCapacity);
            Check(ZSTD_insertBlock(dctx, dst, (UIntPtr)(uint)dstCapacity));
            ctx.currentPos += dstCapacity;
        } else {
            uint blockSize = Meshopt.DecodeVByte(ref ctx.currentPos);
            Check(ZSTD_decompressBlock(dctx, dst, (UIntPtr)(uint)dstCapacity, ctx.currentPos, (UIntPtr)blockSize));
            ctx.currentPos += blockSize;
        }
    }
}

public unsafe struct VertexInfoTableInfo { public uint _00, _04, _08, _0c; public uint* _10; }

// mc::MeshCodec (mc_Codec.cpp)
public unsafe class MeshCodec {
    StackAllocator mStackAllocator;
    byte*[] mEncodedAttributeStreams = new byte*[6];
    void*[] mAttributeStreamAllocations = new void*[6];
    VertexDecompContext mVertexDecompContext = new VertexDecompContext();
    byte* mVertexOutputBuffer;
    IntPtr mDCtx;
    uint mVerticesProcessed, mNumVertices, mMaxVertexCopyCount, mIndexBlockCountForUnencoded;
    int mUseVertexTable;
    VertexDecompressor mVertexDecompressor = new VertexDecompressor();
    VertexInfoTableInfo _148;
    uint mRemainingVertexSize, mCurrentVertexOffset;
    IndexDecompressor mIndexDecompressor = new IndexDecompressor();
    IndexStreamContext mIndexStreamContext = new IndexStreamContext();
    bool mHasIndexBuffer;
    public VertexStreamContext mVertexStreamContext = new VertexStreamContext();
    uint mStage;
    byte* mDummy;
    // Relevé : formats d'attribut rencontrés (pour savoir lesquels restent à porter)
    public static int[] FormatSeen = new int[128];
    public static int[] FormatMissing = new int[128];
    public static System.Collections.Generic.List<int> Log;      // diagnostic : (sommets, brut, attributs) par bloc
    public static bool Trace = Environment.GetEnvironmentVariable("MC_TRACE") != null;
    static void T(string s) { if (Trace) { Console.Error.WriteLine(s); Console.Error.Flush(); } }

    public void Initialize(StreamContext indexStream, StreamContext vertexStream, uint a3, StackAllocator allocator) {
        mStackAllocator = allocator;
        mIndexStreamContext.baseIndex = 0;
        mIndexStreamContext.indicesRemaining = 0;
        mIndexStreamContext.blocksRemaining = 0;
        mIndexStreamContext.streamCount = 0;
        mIndexStreamContext.indexFormat = IndexFormat.Invalid;
        mIndexStreamContext.encodingType = EncodingType.Invalid;
        mIndexStreamContext.blockCount = 0;
        mIndexStreamContext.rawCount = 0;
        mIndexStreamContext.indexOffset = 0;
        mIndexStreamContext.streamContext.stream = indexStream.stream;
        mIndexStreamContext.streamContext.size = indexStream.size;
        mIndexStreamContext.streamContext.alignment = indexStream.alignment;
        mHasIndexBuffer = false;

        mVertexDecompContext.groupMask = 0;
        mVertexDecompContext.groups = null;
        mVertexDecompContext.numGroups = 0;
        mVertexDecompContext.stage = 2;

        mVertexOutputBuffer = vertexStream.stream;
        mVertexStreamContext.outputBuffer = vertexStream.stream;
        mVertexStreamContext.vertexOutputSize = 0;
        mVertexStreamContext.vertexAlign = (uint)vertexStream.alignment - 1;
        mVertexStreamContext.attrCount = 0;
        mVertexStreamContext.totalVertexOutputSize = 0;

        mDCtx = McZstd.SetupDCtx();
        mVertexDecompressor.Initialize(a3, mDCtx, allocator);
        mIndexDecompressor.Initialize(a3, mDCtx, allocator);
        mDummy = (byte*)allocator.Alloc(64, 8);
        mStage = 0;
    }

    public void Finalize_() {
        mVertexDecompressor.Finalize_();
        mIndexDecompressor.Finalize_();
        McZstd.FreeDCtx(mDCtx); mDCtx = IntPtr.Zero;
    }

    public void Decompress(DecompContext ctx) {
        uint numBlocks = Meshopt.DecodeVByte(ref ctx.currentPos);
        VertexStreamContext vs = mVertexStreamContext;
        uint st = mStage;
        for (;;) {
            switch (st) {
            case 0: {
                if (numBlocks == 0) { mStage = 0; return; }
                --numBlocks;
                mHasIndexBuffer = mIndexStreamContext.ParseIndexHeader(ctx);
                uint vertexCount = Meshopt.DecodeVByte(ref ctx.currentPos);
                uint attrInfo = (uint)ctx.bitStream0.Read(5);
                uint attrCount = attrInfo & 0xf;
                bool rawAttrs = (attrInfo >> 4) != 0;       // attributs seulement compressés, pas encodés
                if (Log != null) { Log.Add((int)vertexCount); Log.Add(rawAttrs ? 1 : 0); Log.Add((int)attrCount); }
                T("etape 0 : sommets " + vertexCount + ", attributs " + attrCount + ", bruts " + rawAttrs + ", indices " + mHasIndexBuffer + " fmt " + mIndexStreamContext.indexFormat + " enc " + mIndexStreamContext.encodingType + " blocs " + mIndexStreamContext.blockCount + " n " + mIndexStreamContext.rawCount + " base " + mIndexStreamContext.baseIndex + " flux " + mIndexStreamContext.streamCount);
                uint outputOffset = vs.totalVertexOutputSize;
                if (attrCount != 0) {
                    uint stride = *ctx.currentPos++;
                    uint baseOffset = *ctx.currentPos++;
                    uint attrIdx = 0, attrBitSize = 0, byteOffset = 0, vtxBufIdx = 0, maxAttrSize = 0;
                    for (uint i = 0; i < attrCount; ++i) {
                        uint attrFlags = (uint)ctx.bitStream0.Read(11);
                        uint componentCount = (attrFlags & 3) + 1;
                        uint componentBitSize = (attrFlags >> 4 & 0x1f) + 1;
                        uint size = componentCount * componentBitSize;
                        uint unk = (uint)(-8 << (int)(attrFlags >> 9));
                        maxAttrSize = Math.Max(size, maxAttrSize);
                        uint vertOffset = byteOffset + (uint)((int)(unk & attrBitSize) >> 3);
                        vs.attrFlags[i] = (componentBitSize << 8) | ((attrBitSize & (~unk) & 0x3f) << 0x10) | componentCount | ((attrFlags >> 9) << 3) | (stride << 0x18);
                        vs.localAttrOffsets[i] = vertOffset;
                        vs.attrOffsets[i] = vertOffset + outputOffset;
                        if ((attrFlags >> 3 & 1) != 0) {            // début d'un nouveau tampon de sommets
                            vs.vertexBufferFlags[vtxBufIdx++] = stride | (baseOffset << 8) | (attrIdx << 0x10);
                            outputOffset += (baseOffset + vs.vertexAlign + stride * vertexCount) & ~vs.vertexAlign;
                            stride = *ctx.currentPos++;
                            baseOffset = *ctx.currentPos++;
                            attrBitSize = 0;
                            byteOffset = 0;
                        } else {                                    // même tampon que l'attribut précédent
                            attrBitSize += size;
                            uint bitOffset = ((int)(attrBitSize + 7) > -1) ? attrBitSize + 7 : attrBitSize + 0xe;
                            if ((attrFlags >> 2 & 1) != 0) {        // nouvel attribut
                                attrBitSize = 0;
                                byteOffset += (bitOffset >> 3);
                            }
                        }
                        ++attrIdx;
                    }
                    outputOffset += (baseOffset + vs.vertexAlign + stride * vertexCount) & ~vs.vertexAlign;
                    vs.vertexBufferFlags[vtxBufIdx] = stride | (baseOffset << 8) | ((attrCount - 1) << 0x10);
                    vs.attrCount = attrCount;
                    vs.maxAttrBitSize = maxAttrSize;
                } else {                                            // même format de sommet qu'au tour précédent
                    attrCount = vs.attrCount;
                    uint vtxBufIdx = 0, index = 0;
                    while (index < attrCount) {
                        uint vtxFlags = vs.vertexBufferFlags[vtxBufIdx++];
                        uint attrIndex = vtxFlags >> 0x10;
                        if (attrIndex >= index) {
                            for (uint b = index; b <= attrIndex; b++) vs.attrOffsets[b] = outputOffset + vs.localAttrOffsets[b];
                            index = attrIndex + 1;
                        }
                        outputOffset += ((vtxFlags >> 8 & 0xff) + vs.vertexAlign + (vtxFlags & 0xff) * vertexCount) & ~vs.vertexAlign;
                    }
                }

                vs.vertexOutputSize = outputOffset - vs.totalVertexOutputSize;
                vs.totalVertexOutputSize = outputOffset;
                int unk2 = vs.maxAttrBitSize < 0x60 ? 15 : 14;
                mMaxVertexCopyCount = 1u << unk2;
                mVerticesProcessed = 0;
                mNumVertices = vertexCount;
                mIndexBlockCountForUnencoded = (vertexCount + ~(0xFFFFFFFFu << unk2)) >> unk2;

                if (rawAttrs) {
                    mRemainingVertexSize = vs.vertexOutputSize;
                    mCurrentVertexOffset = vs.totalVertexOutputSize - vs.vertexOutputSize;
                    st = 1;
                } else {
                    mUseVertexTable = (int)ctx.bitStream0.Read(1);
                    if (mUseVertexTable == 1) {
                        _148._00 = 0;
                        _148._04 = 0;
                        uint maxPossibleVertCount = 1u << (int)Math.Min(0x20 - BitStreamReader.Clz32(vertexCount - 1), 0x10u);
                        _148._08 = maxPossibleVertCount;
                        _148._0c = maxPossibleVertCount - 1;
                        _148._10 = (uint*)mStackAllocator.Alloc(((ulong)maxPossibleVertCount * 4 + 7) & 0x7fffffff8UL, 8);
                    }
                    st = 3;
                }
                break;
            }
            case 1: {
                if (numBlocks == 0) { mStage = 1; return; }
                --numBlocks;
                if (mHasIndexBuffer && mIndexBlockCountForUnencoded > 0) {
                    mIndexStreamContext.Decompress(mIndexDecompressor, ctx, mNumVertices, null, 0, Math.Min(mMaxVertexCopyCount, mNumVertices), mStackAllocator);
                    uint copied = 0;
                    for (uint i = mIndexBlockCountForUnencoded - 1; i != 0; --i) {
                        copied += mMaxVertexCopyCount;
                        mIndexStreamContext.Decompress(mIndexDecompressor, ctx, mNumVertices, null, copied, Math.Min(mMaxVertexCopyCount, mNumVertices), mStackAllocator);
                    }
                }
                McZstd.InsertUncompressedBlock(mDCtx, mVertexOutputBuffer, (int)mCurrentVertexOffset);
                st = 2;
                break;
            }
            case 2: {
                while (mRemainingVertexSize != 0) {
                    if (numBlocks == 0) { mStage = 2; return; }
                    --numBlocks;
                    uint outSize = Math.Min(mRemainingVertexSize, 0x20000u);
                    uint notCompressed = (uint)ctx.bitStream0.Read(1);
                    uint inSize = notCompressed != 0 ? outSize : Meshopt.DecodeVByte(ref ctx.currentPos);
                    McZstd.DecompressBlock(mDCtx, mVertexOutputBuffer + mCurrentVertexOffset, outSize, ctx.currentPos, inSize, notCompressed);
                    ctx.currentPos += inSize;
                    mRemainingVertexSize -= outSize;
                    mCurrentVertexOffset += outSize;
                }
                st = 0;
                break;
            }
            case 3: {
                if (numBlocks == 0) { mStage = 3; return; }
                T("etape 3 : traites " + mVerticesProcessed + "/" + mNumVertices);
                ulong* tbl = null;
                uint vertexCount = Math.Min(mMaxVertexCopyCount, mNumVertices - mVerticesProcessed);
                if (ctx.bitStream0.DirectionalRead(1) != 0 && vertexCount != 0)
                    tbl = (ulong*)mStackAllocator.Alloc((ulong)vertexCount * 8, 8);
                --numBlocks;
                if (mHasIndexBuffer)
                    mIndexStreamContext.Decompress(mIndexDecompressor, ctx, mNumVertices, tbl, mVerticesProcessed, vertexCount, mStackAllocator);
                vs.indexBufferTable = tbl;
                st = 4;
                break;
            }
            case 4: {
                if (numBlocks == 0) { mStage = 4; return; }
                T("etape 4 : table de doublons " + mUseVertexTable);
                --numBlocks;
                uint* tbl = null;
                if (mUseVertexTable == 1) {
                    uint copyCount = Math.Min(mNumVertices - mVerticesProcessed, mMaxVertexCopyCount);
                    if (copyCount != 0) tbl = (uint*)mStackAllocator.Alloc(((ulong)copyCount * 4 + 7) & 0xfffffffffffffff8UL, 8);
                    AllocationSet allocations = new AllocationSet();
                    VertexDecodingStreamSet streams = new VertexDecodingStreamSet();
                    VertexDecodingStreamSizes streamSizes = new VertexDecodingStreamSizes();
                    VertexCodec.ReadVertexInfoTableBlock(ref streams, ref streamSizes, ref allocations, 4, ctx, mVertexDecompressor);
                    VertexCodec.DecodeVertexInfoTable(tbl, copyCount, ref streams, ref streamSizes, 4, ref _148, mVerticesProcessed);
                    mStackAllocator.Free(allocations.bitStream);
                    mStackAllocator.Free(allocations.backrefOffsetStream);
                    mStackAllocator.Free(allocations.backrefCountStream);
                    mStackAllocator.Free(allocations.vertexCountStream);
                }
                vs.vertexBufferTable = tbl;
                vs.decompContext = ctx;
                vs.baseVertexIndex = mVerticesProcessed;
                vs.outputBuffer = mVertexOutputBuffer;
                mVertexDecompContext.ReadVertexBlockGroup(ctx, mVertexDecompressor, vs.attrCount, mStackAllocator);
                vs.attrIndex = 0;
                st = 5;
                break;
            }
            case 5: {
                if (numBlocks == 0) { mStage = 5; return; }
                for (; vs.attrIndex < vs.attrCount; ++vs.attrIndex) {
                    if (numBlocks == 0) { mStage = 5; return; }
                    uint vertCount = Math.Min(mMaxVertexCopyCount, mNumVertices - mVerticesProcessed);
                    VertexDecodeGroup* groups = null;
                    uint groupCount = 0;
                    int count = mVertexDecompContext.ProcessVertexBlockGroup(ref groups, ref groupCount, ctx, mVertexDecompressor, vs, vertCount, mStackAllocator);
                    if (count == 0) {
                        VertexCodec.DecodeBackrefs(vs, vertCount, groups, groupCount);
                    } else {
                        uint attrFormat = (uint)ctx.bitStream0.Read(7);
                        uint attrFlags = vs.attrFlags[vs.attrIndex];
                        AttrStreamInfo* streamInfo = stackalloc AttrStreamInfo[6];
                        FormatSeen[attrFormat]++;
                        T("etape 5 : attribut " + vs.attrIndex + " format " + attrFormat + " drapeaux " + attrFlags.ToString("X") + " codes " + count + " groupes " + groupCount);
                        int streamCount = AttributeStreamInfo.Get(attrFormat, streamInfo, 6, ref ctx.currentPos, (int)(attrFlags & 7), (int)(attrFlags >> 8 & 0xff), count);
                        for (int i = 0; i < streamCount; ++i) {
                            if (streamInfo[i].elementCount == 0) {
                                mEncodedAttributeStreams[i] = mDummy;
                                mAttributeStreamAllocations[i] = null;
                            } else {
                                byte* stream;
                                mAttributeStreamAllocations[i] = mVertexDecompressor.ProcessBlock(out stream, streamInfo[i].elementType, streamInfo[i].tableCount, streamInfo[i].elementCount, 8, ctx);
                                mEncodedAttributeStreams[i] = stream;
                            }
                        }
                        if (!AttributeCodec.Decode(attrFormat, vs, vertCount, groups, groupCount, mEncodedAttributeStreams, streamCount)) FormatMissing[attrFormat]++;
                        for (int i = streamCount; i > 0; --i) mStackAllocator.Free(mAttributeStreamAllocations[i - 1]);
                    }
                    --numBlocks;
                    mVertexDecompContext.FinishGroupProcessing(mStackAllocator);
                }

                mVertexDecompContext.Reset(mStackAllocator);
                mVerticesProcessed += Math.Min(mNumVertices - mVerticesProcessed, mMaxVertexCopyCount);
                if (vs.vertexBufferTable != null) { mStackAllocator.Free(vs.vertexBufferTable); vs.vertexBufferTable = null; }
                if (vs.indexBufferTable != null) { mStackAllocator.Free(vs.indexBufferTable); vs.indexBufferTable = null; }
                if (mNumVertices == mVerticesProcessed) {
                    if (mUseVertexTable == 1 && _148._10 != null) { mStackAllocator.Free(_148._10); _148._10 = null; }
                    st = 0;
                } else st = 3;
                break;
            }
            default: throw new Exception("MeshCodec : etape inconnue");
            }
        }
    }
}

// mc_MeshCodec.cpp : fichiers .bfres.mc (MCPK + FMSH) et .chunk des grottes
public static unsafe class McFile {
    static uint U24(byte* p) { return (uint)(p[0] | p[1] << 8 | p[2] << 16); }

    // Décode la suite de trames MeshCodec placée à src (juste après l'en-tête de compression de 8 octets à hdr).
    static void Frames(byte* hdr, byte* src, long srcSize, StreamContext indexCtx, StreamContext vertexCtx, string what) {
        uint flags = (uint)(hdr[0] | hdr[1] << 8);
        uint codecType = flags & 3, a3 = flags >> 2;
        if (codecType != 2) throw new Exception(what + " : codec " + codecType + " non gere");
        if (a3 >= 0x400) throw new Exception(what + " : drapeaux de compression invalides");
        StackAllocator allocator = new StackAllocator();
        MeshCodec codec = new MeshCodec();
        try {
            codec.Initialize(indexCtx, vertexCtx, a3, allocator);
            uint streamOffset = U24(hdr + 2), frameEndOffset = U24(hdr + 5);
            long offset = 0;
            byte* pos = src;
            DecompContext ctx = new DecompContext();
            for (;;) {
                uint blockSize = streamOffset + frameEndOffset;
                if (blockSize == 0) break;
                if (offset + blockSize > srcSize) throw new Exception(what + " : trame hors du fichier");
                uint off0 = streamOffset, off1 = frameEndOffset;
                byte* p = pos;
                streamOffset = Meshopt.DecodeVByteReversed(ref p);
                frameEndOffset = Meshopt.DecodeVByteReversed(ref p);
                ctx.currentPos = p;
                ctx.bitStream0 = new BitStreamReader(pos + off0 - 8, true);
                ctx.bitStream1 = new BitStreamReader(pos + off0, false);
                ctx.bitStream2 = new BitStreamReader(pos + off0 + off1 - 8, true);
                codec.Decompress(ctx);
                offset += blockSize; pos += blockSize;
            }
            if (offset != srcSize) throw new Exception(what + " : " + (srcSize - offset) + " octets en trop apres les trames");
        } finally {
            codec.Finalize_();
            allocator.FreeAll();
        }
    }

    const int PAD = 64;
    static byte* Native(byte[] raw, out IntPtr handle) {
        handle = Marshal.AllocHGlobal(raw.Length + 2 * PAD);
        byte* b = (byte*)handle;
        for (int i = 0; i < PAD; i++) { b[i] = 0; b[PAD + raw.Length + i] = 0; }
        Marshal.Copy(raw, 0, (IntPtr)(b + PAD), raw.Length);
        return b + PAD;
    }

    // Fichier .bfres.mc complet -> BFRES suivi de ses tampons d'indices et de sommets.
    // bufferOffset reçoit la position du tampon d'indices dans le résultat (0 si le fichier n'a pas de maillage).
    public static byte[] DecompressMC(byte[] raw, out int indexOffset, out int vertexOffset, out int indexSize, out int vertexSize) {
        indexOffset = vertexOffset = indexSize = vertexSize = 0;
        if (raw.Length < 12 || raw[0] != 'M' || raw[1] != 'C' || raw[2] != 'P' || raw[3] != 'K') throw new Exception("pas un fichier MCPK");
        uint pflags = BitConverter.ToUInt32(raw, 8);
        int decompressedSize = (int)((pflags >> 5) << (int)(pflags & 0xf));
        int frame;
        byte[] head = Zstd.DecompressMagiclessFrame(raw, 12, decompressedSize, out frame);
        byte[] dst = new byte[decompressedSize + 0x10000];
        Buffer.BlockCopy(head, 0, dst, 0, head.Length);
        if (((dst[0xee] >> 3) & 1) == 0) { Array.Resize(ref dst, head.Length); return dst; }

        int fm = (12 + frame + 3) & ~3;
        if (fm + 0x22 > raw.Length || raw[fm] != 'F' || raw[fm + 1] != 'M' || raw[fm + 2] != 'S' || raw[fm + 3] != 'H') throw new Exception("section FMSH absente");
        uint fileSize = BitConverter.ToUInt32(dst, 0x1C);
        for (long i = fileSize; i < dst.Length; i++) dst[i] = 0;
        indexSize = (int)BitConverter.ToUInt32(raw, fm + 0x10);
        vertexSize = (int)BitConverter.ToUInt32(raw, fm + 0x14);
        uint indexAlign = raw[fm + 0x18], vertexAlign = raw[fm + 0x19];
        uint align = Math.Max(Math.Max(vertexAlign, indexAlign), 1u);
        uint sizeHeader = (fileSize + 7) & ~7u;
        uint output = (sizeHeader + 0x120 + align - 1) & ~(align - 1);
        BitConverter.GetBytes(output).CopyTo(dst, sizeHeader);
        BitConverter.GetBytes((uint)decompressedSize).CopyTo(dst, sizeHeader + 4);
        indexOffset = (int)output;
        vertexOffset = (int)((output + (uint)indexSize + vertexAlign - 1) & ~(Math.Max(vertexAlign, 1u) - 1));
        if ((long)vertexOffset + vertexSize > decompressedSize) throw new Exception("tampons plus grands que le fichier annonce");

        IntPtr hin; byte* src = Native(raw, out hin);
        try {
            fixed (byte* d = dst) {
                StreamContext ic = new StreamContext { stream = d + indexOffset, size = (ulong)indexSize, alignment = indexAlign };
                StreamContext vc = new StreamContext { stream = d + vertexOffset, size = (ulong)vertexSize, alignment = vertexAlign };
                Frames(src + fm + 0x1A, src + fm + 0x22, raw.Length - fm - 0x22, ic, vc, "FMSH");
            }
        } finally { Marshal.FreeHGlobal(hin); }
        Array.Resize(ref dst, decompressedSize);
        return dst;
    }

    // Fichier .chunk d'une grotte -> sommets (au début) puis indices.
    public static byte[] DecompressChunk(byte[] raw, out int vertexSize, out int indexSize) {
        if (raw.Length < 0x1c) throw new Exception("chunk trop court");
        vertexSize = (int)BitConverter.ToUInt32(raw, 4);
        indexSize = (int)BitConverter.ToUInt32(raw, 8);
        int decompressedSize = (int)BitConverter.ToUInt32(raw, 12);
        byte[] dst = new byte[decompressedSize + 0x10000];
        IntPtr hin; byte* src = Native(raw, out hin);
        try {
            fixed (byte* d = dst) {
                StreamContext ic = new StreamContext { stream = d + vertexSize, size = (ulong)indexSize, alignment = 2 };
                StreamContext vc = new StreamContext { stream = d, size = (ulong)vertexSize, alignment = 4 };
                Frames(src + 0x14, src + 0x1c, raw.Length - 0x1c, ic, vc, "chunk");
            }
        } finally { Marshal.FreeHGlobal(hin); }
        Array.Resize(ref dst, decompressedSize);
        return dst;
    }
}
