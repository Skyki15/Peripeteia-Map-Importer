using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace MapImporter;

/// <summary>A sound file that can't be played, and why.</summary>
internal sealed class SongException : Exception
{
    public SongException(string why) : base(why) { }
}

/// <summary>A song or sound, read piece by piece: OGG, MP3 and WAV. The engine's own reader for such files isn't in this game.</summary>
internal abstract class SongFile
{
    public int Channels { get; protected set; }
    public int Rate { get; protected set; }
    /// <summary>How long it is, in samples of one channel.</summary>
    public long Length { get; protected set; }
    /// <summary>What the file says about itself, or null.</summary>
    public string Title { get; protected set; }
    public string Artist { get; protected set; }

    /// <summary>The next samples, one channel after the other. Fewer than asked for only at its end.</summary>
    public abstract int Read(float[] to, int at, int count);

    /// <summary>Back to its beginning.</summary>
    public abstract void Rewind();

    /// <summary>By what is in the file, not by its ending. Only an MP3 can begin with anything at all.</summary>
    public static SongFile Open(byte[] file, bool mp3 = false)
    {
        bool Is(int at, string sign)
        {
            if (file.Length < at + sign.Length) return false;
            for (int i = 0; i < sign.Length; i++)
                if (file[at + i] != sign[i]) return false;
            return true;
        }
        if (Is(0, "RIFF") && Is(8, "WAVE")) return new WavFile(file);
        if (Is(0, "OggS")) return new OggFile(file);
        if (mp3 || Is(0, "ID3") || file.Length > 1 && file[0] == 0xFF && (file[1] & 0xE0) == 0xE0 && (file[1] & 6) != 0)
        {
            try { return Mp3(file); }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException) { throw new SongException("it's an MP3, and NLayer.dll, which reads those, isn't next to MapImporter.dll"); }
        }
        throw new SongException("it's no OGG, MP3 or WAV");
    }

    /// <summary>By itself, so that all else works without NLayer.dll.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static SongFile Mp3(byte[] file) => new Mp3File(file);
}

/// <summary>A WAV file: whole numbers of 8 to 32 bits, or floating ones.</summary>
internal sealed class WavFile : SongFile
{
    private readonly byte[] _file;
    private readonly int _start, _bytes;
    private readonly bool _float;
    private long _at;

    public WavFile(byte[] file)
    {
        _file = file;
        int kind = 0, bits = 0;
        long end = 0;
        for (long p = 12; p + 8 <= file.Length;)
        {
            string name = System.Text.Encoding.ASCII.GetString(file, (int)p, 4);
            long size = BitConverter.ToUInt32(file, (int)p + 4);
            p += 8;
            if (name == "fmt " && p + 16 <= file.Length)
            {
                kind = BitConverter.ToUInt16(file, (int)p);
                Channels = BitConverter.ToUInt16(file, (int)p + 2);
                Rate = BitConverter.ToInt32(file, (int)p + 4);
                bits = BitConverter.ToUInt16(file, (int)p + 14);
                if (kind == 0xFFFE && size >= 26 && p + 26 <= file.Length) kind = BitConverter.ToUInt16(file, (int)p + 24);
            }
            else if (name == "LIST" && Title is null) (Title, Artist) = SongTags.Wav(file, (int)p, size);
            else if (name == "data" && _start == 0)
            {
                _start = (int)p;
                end = Math.Min(file.Length, p + size); // a file cut short, or one that was still being written
            }
            p += size + (size & 1);
        }
        _float = kind == 3;
        if (_start == 0 || Channels is < 1 or > 8 || Rate is < 1000 or > 200000) throw new SongException("it's a broken WAV");
        if (!(kind == 1 && bits is 8 or 16 or 24 or 32) && !(_float && bits is 32 or 64)) throw new SongException($"it's a WAV of a packed kind ({kind}, {bits} bits). Save it as a normal WAV, or as OGG");
        _bytes = bits / 8;
        Length = (end - _start) / (_bytes * Channels);
        if (Length == 0) throw new SongException("there's no sound in it");
    }

    public override void Rewind() => _at = 0;

    public override int Read(float[] to, int at, int count)
    {
        int n = (int)Math.Min(count, Length - _at);
        int p = _start + (int)(_at * _bytes * Channels);
        for (int i = 0; i < n * Channels; i++, p += _bytes)
            to[at + i] = (_bytes, _float) switch
            {
                (1, _) => (_file[p] - 128) / 128f,
                (2, _) => BitConverter.ToInt16(_file, p) / 32768f,
                (3, _) => (_file[p] << 8 | _file[p + 1] << 16 | _file[p + 2] << 24) / 2147483648f,
                (4, false) => BitConverter.ToInt32(_file, p) / 2147483648f,
                (4, true) => BitConverter.ToSingle(_file, p),
                _ => (float)BitConverter.ToDouble(_file, p)
            };
        _at += n;
        return n;
    }
}
