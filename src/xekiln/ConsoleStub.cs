using System.Buffers.Binary;
using System.Text;

namespace XenonKiln;

/// <summary>
/// Generates a stand-in for the SDK's console library. Some build tools won't start without that library even when they
/// never contact a console. The stand-in has the same function names, and every function just returns "cannot connect".
/// Only names are read from the original; no code is copied.
/// </summary>
internal static class ConsoleStub
{
    const uint CannotConnect = 0x82DA0100;
    const int Page = 0x1000, HeaderSize = 0x200;

    public static byte[] Generate(byte[] original)
    {
        try { return Build(ReadExports(original)); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException) { throw new InvalidDataException("The SDK's xbdm.dll couldn't be read."); }
    }

    sealed record Exports(uint Base, uint[] Functions, List<(string Name, ushort Index)> Names);

    static Exports ReadExports(byte[] b)
    {
        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));
        ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at));
        int pe = (int)U32(60), sections = U16(pe + 6), optional = pe + 24, table = optional + U16(pe + 20);
        if (U32(pe) != 0x4550 || U16(pe + 4) != 0x14C) throw new ArgumentException("not a 32-bit Windows library");
        int Offset(uint address)
        {
            for (int i = 0; i < sections; i++)
            {
                int s = table + 40 * i;
                uint start = U32(s + 12);
                if (address >= start && address < start + Math.Max(U32(s + 8), U32(s + 16))) return (int)(address - start + U32(s + 20));
            }
            throw new ArgumentException("bad address");
        }
        int e = Offset(U32(optional + 96)), functions = Offset(U32(e + 28)), names = Offset(U32(e + 32)), indexes = Offset(U32(e + 36));
        var list = new List<(string, ushort)>();
        for (int i = 0; i < U32(e + 24); i++)
        {
            int at = Offset(U32(names + 4 * i)), end = Array.IndexOf(b, (byte)0, at);
            list.Add((Encoding.ASCII.GetString(b, at, end - at), U16(indexes + 2 * i)));
        }
        return new(U32(e + 16), [.. Enumerable.Range(0, (int)U32(e + 20)).Select(i => U32(functions + 4 * i))], list);
    }

    /// <summary>How many bytes of arguments a function removes; "_Name@8" says so in its name, and aliases share its address.</summary>
    static int ArgumentBytes(string name) =>
        name == "DllGetClassObject" ? 12 : name.LastIndexOf('@') is > 0 and var at && int.TryParse(name[(at + 1)..], out int bytes) ? bytes : 0;

    static byte[] Build(Exports exports)
    {
        var sizes = new Dictionary<uint, int>();
        foreach (var (name, index) in exports.Names) sizes[exports.Functions[index]] = Math.Max(sizes.GetValueOrDefault(exports.Functions[index]), ArgumentBytes(name));

        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        uint Here() => (uint)(Page + body.Position);
        var code = new Dictionary<int, uint>();
        foreach (int size in sizes.Values.Append(0).Distinct())
        {
            code[size] = Here();
            w.Write((byte)0xB8); w.Write(CannotConnect); // mov eax, "cannot connect"
            w.Write((byte)0xC2); w.Write((ushort)size);  // ret size
        }
        uint functions = Here();
        foreach (uint function in exports.Functions) w.Write(function == 0 ? 0 : code[sizes.GetValueOrDefault(function)]);
        uint library = Here();
        w.Write("xbdm.dll\0"u8);
        var addresses = new List<uint>();
        foreach (var (name, _) in exports.Names) { addresses.Add(Here()); w.Write(Encoding.ASCII.GetBytes(name + "\0")); }
        while (body.Position % 4 != 0) w.Write((byte)0);
        uint names = Here();
        foreach (uint address in addresses) w.Write(address);
        uint indexes = Here();
        foreach (var (_, index) in exports.Names) w.Write(index);
        while (body.Position % 4 != 0) w.Write((byte)0);
        uint directory = Here();
        foreach (uint value in new uint[] { 0, 0, 0, library, exports.Base, (uint)exports.Functions.Length, (uint)exports.Names.Count, functions, names, indexes }) w.Write(value);
        uint size32 = (uint)body.Position;
        while (body.Position % HeaderSize != 0) w.Write((byte)0);

        var image = new byte[HeaderSize + body.Length];
        body.ToArray().CopyTo(image, HeaderSize);
        void Put(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(at), value);
        void Put16(int at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(at), value);
        Put16(0, 0x5A4D); Put(60, 64);                                   // DOS header
        Put(64, 0x4550); Put16(68, 0x14C); Put16(70, 1); Put16(84, 224); Put16(86, 0x2102); // PE header: x86 DLL, one section
        const int o = 88;
        Put16(o, 0x10B); Put(o + 4, (uint)body.Length); Put(o + 20, Page); Put(o + 24, Page);
        Put(o + 28, 0x10000000); Put(o + 32, Page); Put(o + 36, HeaderSize);
        Put16(o + 40, 5); Put16(o + 48, 5);
        Put(o + 56, Page + (size32 + Page - 1) / Page * Page); Put(o + 60, HeaderSize);
        Put16(o + 68, 3); Put16(o + 70, 0x100);                          // console subsystem, no-execute compatible
        Put(o + 72, 0x100000); Put(o + 76, Page); Put(o + 80, 0x100000); Put(o + 84, Page); Put(o + 92, 16);
        Put(o + 96, directory); Put(o + 100, 40);
        const int s = o + 224;
        ".text"u8.CopyTo(image.AsSpan(s));
        Put(s + 8, size32); Put(s + 12, Page); Put(s + 16, (uint)body.Length); Put(s + 20, HeaderSize); Put(s + 36, 0x60000020);
        return image;
    }
}
