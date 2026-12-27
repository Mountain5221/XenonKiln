namespace XenonKiln;

/// <summary>
/// LZX decompressor for Microsoft cabinet files. One instance per cabinet folder:
/// window, repeat offsets and Huffman code lengths carry over between frames.
/// </summary>
internal sealed class Lzx
{
    public const int FrameSize = 32768;
    const int MinMatch = 2, NumChars = 256, PrimaryLengths = 7, LengthSymbols = 249;

    static readonly int[] PositionBase = new int[51];
    static readonly byte[] ExtraBits = new byte[51];

    static Lzx()
    {
        int position = 0;
        for (int i = 0; i < 51; i++)
        {
            ExtraBits[i] = (byte)(i < 4 ? 0 : Math.Min(17, i / 2 - 1));
            PositionBase[i] = position;
            position += 1 << ExtraBits[i];
        }
    }

    readonly byte[] _window;
    readonly int _mainSymbols;
    readonly byte[] _mainLengths, _lengthLengths = new byte[LengthSymbols];
    readonly Huffman _main = new(12), _length = new(12), _aligned = new(7), _pre = new(6);
    int _windowPos, _r0 = 1, _r1 = 1, _r2 = 1;
    int _blockType, _blockRemaining, _frame, _e8Size;
    bool _started, _padPending;

    // Bit reader over the current frame. LZX reads little-endian 16-bit words, high bit first.
    byte[] _in = [];
    int _inPos, _inEnd, _bitCount;
    uint _bits;

    public Lzx(int windowBits)
    {
        if (windowBits is < 15 or > 21) throw new InvalidDataException($"Unsupported LZX window size {windowBits}.");
        _window = new byte[1 << windowBits];
        int slots = windowBits switch { 20 => 42, 21 => 50, _ => windowBits * 2 };
        _mainSymbols = NumChars + slots * 8;
        _mainLengths = new byte[_mainSymbols];
    }

    public void DecodeFrame(byte[] input, int inputLength, byte[] output, int outputLength)
    {
        if (outputLength > FrameSize) throw new InvalidDataException("LZX frame is too large.");
        // Only the last frame may be short, so in valid data a frame never crosses the end of the window.
        if (_windowPos + outputLength > _window.Length) throw new InvalidDataException("LZX frame overruns its window.");
        (_in, _inPos, _inEnd, _bits, _bitCount) = (input, 0, inputLength, 0, 0);

        if (!_started)
        {
            _started = true;
            if (Read(1) != 0) _e8Size = Read(16) << 16 | Read(16);
        }

        int frameStart = _windowPos, produced = 0;
        while (produced < outputLength)
        {
            if (_blockRemaining == 0) ReadBlockHeader();
            int run = Math.Min(_blockRemaining, outputLength - produced);
            int made = _blockType == 3 ? CopyRaw(run) : Decode(run, outputLength - produced);
            produced += made;
            _blockRemaining -= made;
            if (_blockRemaining < 0) throw new InvalidDataException("LZX match overran its block.");
            if (_blockRemaining == 0 && _padPending && _inPos < _inEnd) { _inPos++; _padPending = false; }
        }

        Buffer.BlockCopy(_window, frameStart, output, 0, outputLength);
        _windowPos &= _window.Length - 1;
        UndoCallTranslation(output, outputLength);
        _frame++;
    }

    void ReadBlockHeader()
    {
        if (_padPending) { _inPos++; _padPending = false; }
        _blockType = Read(3);
        _blockRemaining = Read(16) << 8 | Read(8);
        switch (_blockType)
        {
            case 1 or 2:
                if (_blockType == 2)
                {
                    var lengths = new byte[8];
                    for (int i = 0; i < 8; i++) lengths[i] = (byte)Read(3);
                    _aligned.Build(lengths);
                }
                ReadLengths(_mainLengths, 0, NumChars);
                ReadLengths(_mainLengths, NumChars, _mainSymbols);
                _main.Build(_mainLengths);
                ReadLengths(_lengthLengths, 0, LengthSymbols);
                _length.Build(_lengthLengths);
                break;
            case 3:
                // Raw data starts on the next 16-bit boundary; a full pad word is present when already aligned.
                if (_bitCount == 0) Fill(16);
                if (_bitCount > 16) _inPos -= 2;
                (_bits, _bitCount) = (0, 0);
                if (_inPos + 12 > _inEnd) throw new InvalidDataException("LZX data ended early.");
                _r0 = BitConverter.ToInt32(_in, _inPos);
                _r1 = BitConverter.ToInt32(_in, _inPos + 4);
                _r2 = BitConverter.ToInt32(_in, _inPos + 8);
                _inPos += 12;
                _padPending = (_blockRemaining & 1) != 0;
                break;
            default:
                throw new InvalidDataException($"Invalid LZX block type {_blockType}.");
        }
    }

    void ReadLengths(byte[] lengths, int first, int last)
    {
        var pre = new byte[20];
        for (int i = 0; i < 20; i++) pre[i] = (byte)Read(4);
        _pre.Build(pre);
        for (int i = first; i < last;)
        {
            int symbol = Symbol(_pre), count = 1;
            byte value = 0;
            if (symbol == 17) count = Read(4) + 4;
            else if (symbol == 18) count = Read(5) + 20;
            else
            {
                if (symbol == 19) { count = Read(1) + 4; symbol = Symbol(_pre); }
                if (symbol > 16) throw new InvalidDataException("Invalid LZX code length.");
                value = (byte)((lengths[i] - symbol + 17) % 17);
            }
            if (i + count > last) throw new InvalidDataException("Invalid LZX code length run.");
            while (count-- > 0) lengths[i++] = value;
        }
    }

    int CopyRaw(int count)
    {
        if (_inPos + count > _inEnd) throw new InvalidDataException("LZX data ended early.");
        Buffer.BlockCopy(_in, _inPos, _window, _windowPos, count);
        _inPos += count;
        _windowPos += count;
        return count;
    }

    int Decode(int run, int frameLeft)
    {
        byte[] window = _window;
        int mask = window.Length - 1, start = _windowPos, pos = start, end = start + run;
        while (pos < end)
        {
            int symbol = Symbol(_main);
            if (symbol < NumChars) { window[pos++] = (byte)symbol; continue; }

            symbol -= NumChars;
            int length = symbol & 7, slot = symbol >> 3, offset;
            if (length == PrimaryLengths) length += Symbol(_length);
            length += MinMatch;

            switch (slot)
            {
                case 0: offset = _r0; break;
                case 1: offset = _r1; _r1 = _r0; _r0 = offset; break;
                case 2: offset = _r2; _r2 = _r0; _r0 = offset; break;
                default:
                    int extra = ExtraBits[slot];
                    offset = PositionBase[slot] - 2;
                    if (_blockType == 2 && extra >= 3)
                    {
                        if (extra > 3) offset += Read(extra - 3) << 3;
                        offset += Symbol(_aligned);
                    }
                    else if (extra > 0) offset += Read(extra);
                    _r2 = _r1; _r1 = _r0; _r0 = offset;
                    break;
            }

            if (pos - start + length > frameLeft) throw new InvalidDataException("LZX match overran its frame.");
            int from = pos - offset & mask;
            if (offset >= length && from + length <= window.Length && (from + length <= pos || from >= pos + length))
                Buffer.BlockCopy(window, from, window, pos, length);
            else
                for (int i = 0; i < length; i++) window[pos + i] = window[from + i & mask];
            pos += length;
        }
        _windowPos = pos;
        return pos - start;
    }

    /// <summary>LZX rewrites x86 CALL targets as absolute addresses before compressing; turn them back.</summary>
    void UndoCallTranslation(byte[] data, int length)
    {
        if (_e8Size == 0 || _frame >= 32768 || length <= 10) return;
        int origin = _frame * FrameSize;
        for (int i = 0; i < length - 10; i++)
        {
            if (data[i] != 0xE8) continue;
            int absolute = BitConverter.ToInt32(data, i + 1), current = origin + i;
            if (absolute >= -current && absolute < _e8Size)
                BitConverter.TryWriteBytes(data.AsSpan(i + 1), absolute >= 0 ? absolute - current : absolute + _e8Size);
            i += 4;
        }
    }

    void Fill(int needed)
    {
        while (_bitCount < needed)
        {
            // Peeking past the end is normal at the end of a frame; the padding is never consumed in valid data.
            uint word = _inPos + 1 < _inEnd ? (uint)(_in[_inPos] | _in[_inPos + 1] << 8) : 0;
            if (_inPos > _inEnd + 4) throw new InvalidDataException("LZX data ended early.");
            _inPos += 2;
            _bits |= word << 16 - _bitCount;
            _bitCount += 16;
        }
    }

    int Read(int count)
    {
        if (count > 16) { int high = Read(count - 16); return high << 16 | Read(16); }
        Fill(count);
        int value = (int)(_bits >> 32 - count);
        _bits <<= count;
        _bitCount -= count;
        return value;
    }

    int Symbol(Huffman tree)
    {
        Fill(16);
        int symbol = tree.Lookup(_bits >> 16, out int length);
        _bits <<= length;
        _bitCount -= length;
        return symbol;
    }

    /// <summary>Canonical Huffman decoder: a direct table for short codes, a length walk for the rest.</summary>
    sealed class Huffman(int tableBits)
    {
        readonly ushort[] _table = new ushort[1 << tableBits]; // symbol << 4 | length, 0 = long code
        readonly int[] _firstCode = new int[18], _firstIndex = new int[18], _count = new int[18];
        ushort[] _sorted = [];

        public void Build(byte[] lengths)
        {
            Array.Clear(_count);
            Array.Clear(_table);
            foreach (byte l in lengths) _count[l]++;
            _count[0] = 0;
            if (_sorted.Length < lengths.Length) _sorted = new ushort[lengths.Length];

            int code = 0, index = 0;
            var next = new int[18];
            for (int l = 1; l <= 16; l++)
            {
                code = code + _count[l - 1] << 1;
                _firstCode[l] = code;
                _firstIndex[l] = next[l] = index;
                index += _count[l];
                if (code + _count[l] > 1 << l) throw new InvalidDataException("Invalid LZX Huffman tree.");
            }
            for (int s = 0; s < lengths.Length; s++)
            {
                int l = lengths[s];
                if (l == 0) continue;
                int at = next[l]++;
                _sorted[at] = (ushort)s;
                if (l > tableBits) continue;
                int first = _firstCode[l] + at - _firstIndex[l] << tableBits - l;
                Array.Fill(_table, (ushort)(s << 4 | l), first, 1 << tableBits - l);
            }
        }

        public int Lookup(uint peek16, out int length)
        {
            ushort entry = _table[peek16 >> 16 - tableBits];
            if (entry != 0) { length = entry & 15; return entry >> 4; }
            for (int l = tableBits + 1; l <= 16; l++)
            {
                int offset = (int)(peek16 >> 16 - l) - _firstCode[l];
                if (offset >= 0 && offset < _count[l]) { length = l; return _sorted[_firstIndex[l] + offset]; }
            }
            throw new InvalidDataException("Invalid LZX Huffman code.");
        }
    }
}
