using System.Text;

namespace XenonKiln;

/// <summary>Read-only access to one cabinet embedded at an offset inside another file.</summary>
internal sealed class Cabinet
{
    public sealed record Entry(string Name, long Size, int Folder, long FolderOffset, DateTime Modified);
    sealed record Folder(long DataOffset, int Blocks, int Compression);

    readonly string _path;
    readonly long _start;
    readonly int _blockReserve;
    readonly List<Folder> _folders = [];
    public List<Entry> Entries { get; } = [];

    public Cabinet(string path, long start)
    {
        (_path, _start) = (path, start);
        using var stream = Open();
        using var reader = new BinaryReader(stream, Encoding.Latin1);
        if (reader.ReadUInt32() != 0x4643534D) throw new InvalidDataException("Not a cabinet file.");
        reader.ReadUInt32();
        reader.ReadUInt32(); // size
        reader.ReadUInt32();
        uint filesOffset = reader.ReadUInt32();
        reader.ReadUInt32();
        reader.ReadUInt16(); // version
        int folders = reader.ReadUInt16(), files = reader.ReadUInt16(), flags = reader.ReadUInt16();
        reader.ReadUInt32(); // set and index
        int folderReserve = 0;
        if ((flags & 4) != 0)
        {
            int header = reader.ReadUInt16();
            folderReserve = reader.ReadByte();
            _blockReserve = reader.ReadByte();
            stream.Seek(header, SeekOrigin.Current);
        }
        for (int i = 0; i < ((flags & 1) != 0 ? 2 : 0) + ((flags & 2) != 0 ? 2 : 0); i++) ReadName(reader);

        for (int i = 0; i < folders; i++)
        {
            _folders.Add(new(reader.ReadUInt32(), reader.ReadUInt16(), reader.ReadUInt16()));
            stream.Seek(folderReserve, SeekOrigin.Current);
        }

        stream.Position = _start + filesOffset;
        for (int i = 0; i < files; i++)
        {
            uint size = reader.ReadUInt32(), offset = reader.ReadUInt32();
            int folder = reader.ReadUInt16(), date = reader.ReadUInt16(), time = reader.ReadUInt16();
            reader.ReadUInt16(); // attributes
            string name = ReadName(reader);
            if (folder >= folders) throw new InvalidDataException($"'{name}' spans cabinets, which is not supported.");
            Entries.Add(new(name, size, folder, offset, DosTime(date, time)));
        }
    }

    FileStream Open()
    {
        var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        stream.Position = _start;
        return stream;
    }

    /// <summary>Extracts the entries for which <paramref name="open"/> returns a stream. Streams are disposed here.</summary>
    public void Extract(Func<Entry, Stream?> open)
    {
        using var stream = Open();
        using var reader = new BinaryReader(stream);
        byte[] input = new byte[65536], output = new byte[65536];

        for (int f = 0; f < _folders.Count; f++)
        {
            var wanted = new List<(Entry Entry, Stream Stream)>();
            try
            {
                foreach (var entry in Entries)
                    if (entry.Folder == f && open(entry) is { } target)
                        wanted.Add((entry, target));
                if (wanted.Count == 0) continue;

                var folder = _folders[f];
                if ((folder.Compression & 15) is not (0 or 3))
                    throw new InvalidDataException("This cabinet uses a compression type that is not supported.");
                var lzx = (folder.Compression & 15) == 3 ? new Lzx(folder.Compression >> 8 & 31) : null;
                long position = 0, last = wanted.Max(w => w.Entry.FolderOffset + w.Entry.Size);
                stream.Position = _start + folder.DataOffset;

                for (int b = 0; b < folder.Blocks && position < last; b++)
                {
                    uint checksum = reader.ReadUInt32();
                    int packed = reader.ReadUInt16(), size = reader.ReadUInt16();
                    stream.Seek(_blockReserve, SeekOrigin.Current);
                    stream.ReadExactly(input, 0, packed);
                    if (checksum != 0 && _blockReserve == 0 && checksum != (Checksum(input, packed) ^ (uint)(packed | size << 16)))
                        throw new InvalidDataException("Checksum mismatch: the installer file is damaged.");
                    if (lzx != null) lzx.DecodeFrame(input, packed, output, size);
                    else if (packed == size) Buffer.BlockCopy(input, 0, output, 0, size);
                    else throw new InvalidDataException("A stored cabinet block has the wrong size.");

                    foreach (var (entry, target) in wanted)
                    {
                        long from = Math.Max(position, entry.FolderOffset), to = Math.Min(position + size, entry.FolderOffset + entry.Size);
                        if (from < to) target.Write(output, (int)(from - position), (int)(to - from));
                    }
                    position += size;
                }
                if (position < last) throw new InvalidDataException("The cabinet ended before all files were unpacked.");
            }
            finally { foreach (var (_, target) in wanted) target.Dispose(); }
        }
    }

    static uint Checksum(byte[] data, int length)
    {
        uint sum = 0;
        int i = 0;
        for (; i + 4 <= length; i += 4) sum ^= BitConverter.ToUInt32(data, i);
        uint tail = 0;
        for (; i < length; i++) tail = tail << 8 | data[i];
        return sum ^ tail;
    }

    static string ReadName(BinaryReader reader)
    {
        var name = new StringBuilder();
        for (char c; (c = reader.ReadChar()) != 0;) name.Append(c);
        return name.ToString();
    }

    static DateTime DosTime(int date, int time)
    {
        try { return new(1980 + (date >> 9), date >> 5 & 15, date & 31, time >> 11, time >> 5 & 63, (time & 31) * 2); }
        catch (ArgumentOutOfRangeException) { return new(2000, 1, 1); }
    }
}
