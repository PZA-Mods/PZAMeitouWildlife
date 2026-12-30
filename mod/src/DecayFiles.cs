// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// The files behind the husk and the rust, made at run time from the player's own install (the game's mesh and texture are read, a changed
// copy is written into the mod's cache folder; no game file ships and none is changed). The same code the offline stills use.
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace PZA.Wildlife.Meitou;

public static class HuskMesh
{
    /// <summary>A copy of an Ogre .mesh file with the first submesh's positions and normals changed to the husk of <paramref name="shape"/>; everything else is byte for byte as it was.</summary>
    public static byte[] Make(byte[] src, int shape)
    {
        var d = (byte[])src.Clone();
        var f = Find(d);
        var pos = new Vector3[f.Count];
        for (int i = 0; i < f.Count; i++) pos[i] = new Vector3(F(d, f.PosAt(i)), F(d, f.PosAt(i) + 4), F(d, f.PosAt(i) + 8));
        var group = new int[f.Count];
        var best = new float[f.Count];
        foreach (var (v, bone, w) in f.Bones)
            if ((uint)v < (uint)f.Count && w > best[v]) { best[v] = w; group[v] = bone; }
        var shaped = HuskCore.Shape(pos, group, shape);
        var normals = HuskCore.Normals(shaped, f.Indices);
        for (int i = 0; i < f.Count; i++)
        {
            Put(d, f.PosAt(i), shaped[i]);
            if (f.NormAt >= 0) Put(d, f.NormAt + i * f.Stride, normals[i]);
        }
        return d;
    }

    static float F(byte[] d, int at) => BitConverter.ToSingle(d, at);
    static void Put(byte[] d, int at, Vector3 v)
    {
        BitConverter.TryWriteBytes(d.AsSpan(at), v.X);
        BitConverter.TryWriteBytes(d.AsSpan(at + 4), v.Y);
        BitConverter.TryWriteBytes(d.AsSpan(at + 8), v.Z);
    }

    sealed class Found
    {
        public int Count, Stride, PosAt0, NormAt = -1;
        public int PosAt(int i) => PosAt0 + i * Stride;
        public List<int> Indices = [];
        public List<(int V, int Bone, float W)> Bones = [];
    }

    /// <summary>Walks the chunks to the first submesh's vertex buffer (position and normal in one source, 3 floats each) and its bone assignments.</summary>
    static Found Find(byte[] d)
    {
        int p = 0;
        ushort U16() { var v = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p)); p += 2; return v; }
        uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p)); p += 4; return v; }
        void Line() { while (d[p] != (byte)'\n') p++; p++; }
        if (U16() != 0x1000) throw new InvalidDataException("not an Ogre mesh");
        Line();
        if (U16() != 0x3000) throw new InvalidDataException("no mesh chunk");
        int meshEnd = p - 2 + (int)U32();
        p++;   // skeletally animated
        var r = new Found();
        while (p < meshEnd)
        {
            int start = p;
            ushort id = U16();
            int end = start + (int)U32();
            if (id == 0x4000)
            {
                Line();
                bool shared = d[p++] != 0;
                int n = (int)U32();
                bool wide = d[p++] != 0;
                for (int i = 0; i < n; i++)
                {
                    r.Indices.Add(wide ? (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p)) : BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p)));
                    p += wide ? 4 : 2;
                }
                if (shared) throw new InvalidDataException("shared geometry");
                int posOff = -1, normOff = -1, posSrc = -1, normSrc = -1;
                while (p < end)
                {
                    int s2 = p;
                    ushort c2 = U16();
                    int e2 = s2 + (int)U32();
                    if (c2 == 0x5000)
                    {
                        r.Count = (int)U32();
                        while (p < e2)
                        {
                            int s3 = p;
                            ushort c3 = U16();
                            int e3 = s3 + (int)U32();
                            if (c3 == 0x5100)
                            {
                                while (p < e3)
                                {
                                    p += 6;   // the element chunk's header
                                    ushort src = U16(), typ = U16(), sem = U16(), off = U16();
                                    p += 2;
                                    if (sem == 1 && typ == 2) { posSrc = src; posOff = off; }
                                    if (sem == 4 && typ == 2) { normSrc = src; normOff = off; }
                                }
                            }
                            else if (c3 == 0x5200)
                            {
                                ushort bind = U16(), size = U16();
                                p += 6;   // the data chunk's header
                                if (bind == posSrc) { r.Stride = size; r.PosAt0 = p + posOff; if (normSrc == posSrc && normOff >= 0) r.NormAt = p + normOff; }
                            }
                            p = e3;
                        }
                    }
                    else if (c2 == 0x4100)
                    {
                        int v = (int)U32();
                        int bone = U16();
                        float w = BitConverter.ToSingle(d, p);
                        r.Bones.Add((v, bone, w));
                    }
                    p = e2;
                }
                if (r.Stride <= 0 || posOff < 0 || r.Count <= 0) throw new InvalidDataException("no position buffer");
                return r;
            }
            p = end;
        }
        throw new InvalidDataException("no submesh");
    }
}

public static class RustTexture
{
    public const int MaxSize = 1024;

    /// <summary>The rusted copy of a DDS texture as an uncompressed BGRA DDS (the largest level up to 1024 px, no mip chain).</summary>
    public static byte[] Make(byte[] dds, int level)
    {
        var file = global::Meitou.Data.Textures.DdsReader.Read(dds);
        int at = 0;
        while (at + 1 < file.MipCount && Math.Max(file.Width >> at, file.Height >> at) > MaxSize) at++;
        var img = global::Meitou.Data.Textures.DdsDecoder.Decode(file, 0, at);
        var px = (byte[])img.Pixels.Clone();
        RustCore.Apply(px, img.Width, img.Height, level);
        return Dds(px, img.Width, img.Height);
    }

    public static byte[] Dds(byte[] rgba, int w, int h)
    {
        var ms = new MemoryStream();
        var bw = new BinaryWriter(ms, Encoding.ASCII);
        bw.Write(0x20534444u);
        bw.Write(124u);
        bw.Write(0x1007u);   // caps, height, width, pixel format
        bw.Write((uint)h);
        bw.Write((uint)w);
        bw.Write((uint)(w * 4));
        bw.Write(0u); bw.Write(1u);
        for (int i = 0; i < 11; i++) bw.Write(0u);
        bw.Write(32u); bw.Write(0x41u); bw.Write(0u); bw.Write(32u);   // pixel format: RGB + alpha, 32 bits
        bw.Write(0x00FF0000u); bw.Write(0x0000FF00u); bw.Write(0x000000FFu); bw.Write(0xFF000000u);
        bw.Write(0x1000u);   // caps: texture
        bw.Write(0u); bw.Write(0u); bw.Write(0u); bw.Write(0u);
        for (int i = 0; i < w * h; i++)
        {
            bw.Write(rgba[i * 4 + 2]); bw.Write(rgba[i * 4 + 1]); bw.Write(rgba[i * 4]); bw.Write(rgba[i * 4 + 3]);
        }
        bw.Flush();
        return ms.ToArray();
    }
}
