using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MapImporter;

/// <summary>A picture in a big map, stored the way the graphics card keeps it (BC1 or BC3, with all smaller sizes).</summary>
internal sealed class BlockPicture
{
    public string Name;
    public bool Alpha, Clamp;
    public int Width, Height, Mips, Length;
    public long At;
}

internal sealed class BlockLook
{
    public string Name;
    public int Picture;
    public bool Holes;
    public float Cutoff;
}

/// <summary>Where a part of a block lies in the file.</summary>
internal struct BlockPart
{
    public long At;
    public int Length, Meshes;
}

/// <summary>One square of the map: everything in it (Near), what is solid (Solid), its outer walls (Middle) and their simplest form (Far).</summary>
internal sealed class Block
{
    public int X, Z;
    /// <summary>For the tool only: how much of the ground's picture lies outside the square.</summary>
    public float SoilRim = 0f;
    public BlockPart Near, Solid, Middle, Far;
}

/// <summary>A mesh of a block, unpacked: corners in metres, ready to be handed to the game.</summary>
internal sealed class BlockMesh
{
    public int Look, Corners, Indices;
    public float[] Points, Normals, Uvs; // 3, 3 and 2 numbers a corner; solid parts only have points
    public int[] Triangles;
    public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
}

/// <summary>
/// A map too big to be loaded at once (.blocks): cut into squares that are read one by one. Has nothing of the game in it,
/// so that the tool which writes these files can use it too.
/// </summary>
internal sealed class BlockFile
{
    public const uint Magic = 0x4B4C4250; // "PBLK"
    public const int Version = 1;

    public string Path, Name;
    public float StartX, StartY, StartZ, StartYaw, SunYaw;
    public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
    public float Size, OriginX, OriginZ;
    public readonly List<BlockPicture> Pictures = new();
    public readonly List<BlockLook> Looks = new();
    public readonly List<Block> Blocks = new();

    public static BlockFile Open(string path)
    {
        using var f = File.OpenRead(path);
        using var r = new BinaryReader(f, Encoding.UTF8);
        if (f.Length < 24 || r.ReadUInt32() != Magic) throw new InvalidDataException("this is no .blocks map");
        int version = r.ReadInt32();
        if (version != Version) throw new InvalidDataException($"the .blocks map is of version {version}, this mod reads version {Version}");
        long at = r.ReadInt64();
        if (at < 24 || at >= f.Length) throw new InvalidDataException("the .blocks map isn't complete");
        f.Position = at;
        var b = new BlockFile { Path = path, Name = r.ReadString() };
        b.StartX = r.ReadSingle(); b.StartY = r.ReadSingle(); b.StartZ = r.ReadSingle(); b.StartYaw = r.ReadSingle(); b.SunYaw = r.ReadSingle();
        b.MinX = r.ReadSingle(); b.MinY = r.ReadSingle(); b.MinZ = r.ReadSingle(); b.MaxX = r.ReadSingle(); b.MaxY = r.ReadSingle(); b.MaxZ = r.ReadSingle();
        b.Size = r.ReadSingle(); b.OriginX = r.ReadSingle(); b.OriginZ = r.ReadSingle();
        for (int i = 0, n = r.ReadInt32(); i < n; i++)
            b.Pictures.Add(new BlockPicture { Name = r.ReadString(), Alpha = r.ReadBoolean(), Clamp = r.ReadBoolean(), Width = r.ReadInt32(), Height = r.ReadInt32(), Mips = r.ReadInt32(), At = r.ReadInt64(), Length = r.ReadInt32() });
        for (int i = 0, n = r.ReadInt32(); i < n; i++)
            b.Looks.Add(new BlockLook { Name = r.ReadString(), Picture = r.ReadInt32(), Holes = r.ReadBoolean(), Cutoff = r.ReadSingle() });
        for (int i = 0, n = r.ReadInt32(); i < n; i++)
            b.Blocks.Add(new Block { X = r.ReadInt32(), Z = r.ReadInt32(), Near = Part(r), Solid = Part(r), Middle = Part(r), Far = Part(r) });
        return b;
    }

    /// <summary>The list of contents, written last: where it starts belongs into the file's first bytes.</summary>
    public void WriteContents(BinaryWriter w)
    {
        w.Write(Name);
        foreach (float v in new[] { StartX, StartY, StartZ, StartYaw, SunYaw, MinX, MinY, MinZ, MaxX, MaxY, MaxZ, Size, OriginX, OriginZ }) w.Write(v);
        w.Write(Pictures.Count);
        foreach (var p in Pictures) { w.Write(p.Name); w.Write(p.Alpha); w.Write(p.Clamp); w.Write(p.Width); w.Write(p.Height); w.Write(p.Mips); w.Write(p.At); w.Write(p.Length); }
        w.Write(Looks.Count);
        foreach (var l in Looks) { w.Write(l.Name); w.Write(l.Picture); w.Write(l.Holes); w.Write(l.Cutoff); }
        w.Write(Blocks.Count);
        foreach (var b in Blocks)
        {
            w.Write(b.X); w.Write(b.Z);
            foreach (var p in new[] { b.Near, b.Solid, b.Middle, b.Far }) { w.Write(p.At); w.Write(p.Length); w.Write(p.Meshes); }
        }
    }

    private static BlockPart Part(BinaryReader r) => new() { At = r.ReadInt64(), Length = r.ReadInt32(), Meshes = r.ReadInt32() };

    /// <summary>Reads bytes of the file. Every caller opens it for itself, so that several can read at the same time.</summary>
    public byte[] Bytes(long at, int length)
    {
        var data = new byte[length];
        using var f = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        f.Position = at;
        for (int have = 0; have < length;)
        {
            int n = f.Read(data, have, length - have);
            if (n <= 0) throw new EndOfStreamException("the .blocks map ends too early");
            have += n;
        }
        return data;
    }

    /// <summary>
    /// Reads and unpacks the meshes of a part. Corners are stored as whole numbers between the mesh's smallest and largest
    /// coordinates (about a millimetre fine), which makes the file a third of the size.
    /// </summary>
    public List<BlockMesh> Read(BlockPart part, bool solid)
    {
        var list = new List<BlockMesh>(part.Meshes);
        if (part.Meshes == 0) return list;
        var data = Bytes(part.At, part.Length);
        int o = 0;
        int Int() { int v = BitConverter.ToInt32(data, o); o += 4; return v; }
        float Num() { float v = BitConverter.ToSingle(data, o); o += 4; return v; }
        for (int i = 0; i < part.Meshes; i++)
        {
            var m = new BlockMesh { Look = Int(), Corners = Int(), Indices = Int() };
            m.MinX = Num(); m.MinY = Num(); m.MinZ = Num(); m.MaxX = Num(); m.MaxY = Num(); m.MaxZ = Num();
            int n = m.Corners;
            float sx = (m.MaxX - m.MinX) / 65535f, sy = (m.MaxY - m.MinY) / 65535f, sz = (m.MaxZ - m.MinZ) / 65535f;
            float u0 = 0, v0 = 0, su = 0, sv = 0;
            if (!solid) { u0 = Num(); v0 = Num(); su = (Num() - u0) / 65535f; sv = (Num() - v0) / 65535f; }
            var q = MemoryMarshal.Cast<byte, ushort>(data.AsSpan(o, n * 6)); o += n * 6;
            var p = m.Points = new float[n * 3];
            for (int k = 0; k < n * 3; k += 3) { p[k] = m.MinX + q[k] * sx; p[k + 1] = m.MinY + q[k + 1] * sy; p[k + 2] = m.MinZ + q[k + 2] * sz; }
            if (!solid)
            {
                var t = MemoryMarshal.Cast<byte, ushort>(data.AsSpan(o, n * 4)); o += n * 4;
                var uv = m.Uvs = new float[n * 2];
                for (int k = 0; k < n * 2; k += 2) { uv[k] = u0 + t[k] * su; uv[k + 1] = v0 + t[k + 1] * sv; }
                var b = MemoryMarshal.Cast<byte, sbyte>(data.AsSpan(o, n * 3)); o += n * 3;
                var no = m.Normals = new float[n * 3];
                for (int k = 0; k < n * 3; k++) no[k] = b[k] / 127f;
                o += o & 1;
            }
            var x = MemoryMarshal.Cast<byte, ushort>(data.AsSpan(o, m.Indices * 2)); o += m.Indices * 2;
            var tri = m.Triangles = new int[m.Indices];
            for (int k = 0; k < tri.Length; k++) tri[k] = x[k];
            list.Add(m);
        }
        return list;
    }
}
