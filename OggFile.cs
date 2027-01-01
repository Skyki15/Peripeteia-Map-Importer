using System;
using System.Collections.Generic;

namespace MapImporter;

/// <summary>
/// An OGG file with Vorbis sound in it, as Audacity and most other programs write it, read by the published Vorbis I
/// specification. (Its oldest kind of file, "floor 0", which no program has written since 2002, isn't read.)
/// </summary>
internal sealed class OggFile : SongFile
{
    // ------------------------------------------------------------------ the packets in the file

    private readonly byte[] _file;
    private readonly List<(int At, int Size)[]> _packets = new(); // pieces: a packet may go on in the next page
    private readonly int _first; // the first packet with sound in it

    private void Pages()
    {
        var open = new List<(int, int)>();
        uint serial = 0;
        bool any = false;
        long last = -1;
        for (int p = 0; p + 27 <= _file.Length;)
        {
            if (_file[p] != 'O' || _file[p + 1] != 'g' || _file[p + 2] != 'g' || _file[p + 3] != 'S') { p++; continue; } // rubbish in between
            int kind = _file[p + 5], n = _file[p + 26];
            long granule = BitConverter.ToInt64(_file, p + 6);
            uint of = BitConverter.ToUInt32(_file, p + 14);
            int data = p + 27 + n;
            if (data > _file.Length) break;
            int next = data;
            for (int i = 0; i < n; i++) next += _file[p + 27 + i];
            bool sound = !any && next <= _file.Length && next - data >= 7 && _file[data] == 1 && _file[data + 1] == 'v' && _file[data + 2] == 'o' && _file[data + 3] == 'r';
            if (sound) (serial, any) = (of, true);
            if (any && of == serial && next <= _file.Length)
            {
                if ((kind & 2) != 0 && !sound) break; // another song behind this one
                if ((kind & 1) == 0) open.Clear();
                bool whole = (kind & 1) == 0 || open.Count > 0; // else its beginning is lost
                for (int i = 0, q = data; i < n;)
                {
                    int size = 0, part;
                    do { part = _file[p + 27 + i++]; size += part; } while (part == 255 && i < n);
                    open.Add((q, size));
                    q += size;
                    if (part == 255) break; // goes on in the next page
                    if (whole) _packets.Add(open.ToArray());
                    open.Clear();
                    whole = true;
                }
                if (granule >= 0) last = granule;
            }
            p = next;
        }
        if (!any) throw new SongException("it's an OGG, but not with Vorbis sound (Opus maybe). Save it as OGG Vorbis");
        Length = last;
    }

    // ------------------------------------------------------------------ bits, lowest first

    private byte[] _data = new byte[4096];
    private int _size;  // bits in the packet
    private int _bit;   // the next one
    private bool Over => _bit > _size;

    private bool Take(int packet)
    {
        if (packet >= _packets.Count) return false;
        int n = 0;
        foreach (var (at, size) in _packets[packet])
        {
            if (n + size + 8 > _data.Length) Array.Resize(ref _data, (n + size) * 2 + 8);
            Buffer.BlockCopy(_file, at, _data, n, size);
            n += size;
        }
        Array.Clear(_data, n, 8);
        _size = n * 8;
        _bit = 0;
        return true;
    }

    /// <summary>The next bits without taking them (at most 25). Behind the end there are only zeros.</summary>
    private uint Peek(int n)
    {
        int p = _bit >> 3;
        if (_bit >= _size) return 0;
        uint v = (uint)(_data[p] | _data[p + 1] << 8 | _data[p + 2] << 16 | _data[p + 3] << 24) >> (_bit & 7);
        return v & (1u << n) - 1;
    }

    private int Bits(int n)
    {
        if (n > 24)
        {
            int low = Bits(16);
            return low | Bits(n - 16) << 16;
        }
        uint v = Peek(n);
        _bit += n;
        return (int)v;
    }

    private bool Bit() => Bits(1) != 0;

    /// <summary>How many bits a number needs.</summary>
    private static int Log(int v)
    {
        int n = 0;
        for (; v > 0; v >>= 1) n++;
        return n;
    }

    // ------------------------------------------------------------------ how this file is packed

    private sealed class Book
    {
        private const int Quick = 10;
        public int Dims, Entries;
        public float[] Values; // Dims for each entry (null: only numbers, no values)
        private readonly short[] _quickLength = new short[1 << Quick];
        private readonly int[] _quick = new int[1 << Quick];
        private readonly List<int> _tree = new() { 0, 0 }; // two per knot: another knot (above 0), an entry (below 0: -1 - entry) or nothing

        /// <summary>Gives every entry its code: the lowest one free of its length, in the order they come in.</summary>
        public void Codes(int[] lengths)
        {
            var free = new uint[33];
            int used = 0, only = -1;
            for (int e = 0; e < lengths.Length; e++)
                if (lengths[e] > 0) { used++; only = e; }
            if (used == 1)
            {
                // A book with a single entry: whatever bit comes, it's that one.
                _tree[0] = _tree[1] = -only - 1;
                for (int i = 0; i < 1 << Quick; i++) (_quick[i], _quickLength[i]) = (only, 1);
                return;
            }
            bool first = true;
            for (int e = 0; e < lengths.Length; e++)
            {
                int length = lengths[e];
                if (length == 0) continue;
                uint code;
                if (first)
                {
                    code = 0;
                    for (int i = 1; i <= length; i++) free[i] = 1u << (32 - i);
                    first = false;
                }
                else
                {
                    int z = length;
                    while (z > 0 && free[z] == 0) z--;
                    if (z == 0) throw new SongException("it's a broken OGG (codes)");
                    code = free[z];
                    free[z] = 0;
                    for (int y = length; y > z; y--) free[y] = code + (1u << (32 - y));
                }
                Put(e, code, length);
            }
        }

        private void Put(int entry, uint code, int length)
        {
            int at = 0;
            for (int i = 0; i < length; i++)
            {
                int side = (int)(code >> (31 - i)) & 1;
                if (i == length - 1) { _tree[at * 2 + side] = -entry - 1; break; }
                int next = _tree[at * 2 + side];
                if (next < 0) throw new SongException("it's a broken OGG (codes)");
                if (next == 0)
                {
                    next = _tree.Count / 2;
                    _tree.Add(0);
                    _tree.Add(0);
                    _tree[at * 2 + side] = next;
                }
                at = next;
            }
            if (length > Quick) return;
            int start = 0;
            for (int i = 0; i < length; i++) start |= (int)((code >> (31 - i)) & 1) << i; // the file has a code's first bit first
            for (int i = start; i < 1 << Quick; i += 1 << length) (_quick[i], _quickLength[i]) = (entry, (short)length);
        }

        /// <summary>The next entry in the packet, or -1 at its end.</summary>
        public int Next(OggFile f)
        {
            uint bits = f.Peek(Quick);
            int length = _quickLength[bits];
            if (length > 0)
            {
                f._bit += length;
                return f.Over ? -1 : _quick[bits];
            }
            int at = 0;
            while (!f.Over)
            {
                int next = _tree[at * 2 + f.Bits(1)];
                if (next < 0) return f.Over ? -1 : -next - 1;
                if (next == 0) return -1;
                at = next;
            }
            return -1;
        }
    }

    private sealed class Floor
    {
        public int[] Classes, Dims, Subs, Master, X, Order, Low, High;
        public int[][] Books;
        public int Times;
    }

    private sealed class Rest
    {
        public int Kind, Begin, End, Part, Classes, Master;
        public int[][] Books;
    }

    private sealed class Mapping
    {
        public int[] Mags, Angles, Mux, Floors, Rests;
    }

    private Book[] _books;
    private Floor[] _floors;
    private Rest[] _rests;
    private Mapping[] _mappings;
    private (bool Long, int Mapping)[] _modes;
    private readonly int[] _blocks = new int[2];
    private readonly Turner[] _turn = new Turner[2];
    private readonly float[][] _slope = new float[2][];
    private static readonly float[] Loud = Levels();

    private static float[] Levels()
    {
        // 256 steps of the same ratio, from the specification's quietest one up to 1.
        var t = new float[256];
        double step = Math.Log(1 / 1.0649863e-07) / 255;
        for (int i = 0; i < 256; i++) t[i] = (float)Math.Exp((i - 255) * step);
        return t;
    }

    public OggFile(byte[] file)
    {
        _file = file;
        Pages();
        Take(0);
        Sign(1);
        if (Bits(32) != 0) throw new SongException("it's an OGG of an unknown kind");
        Channels = Bits(8);
        Rate = Bits(32);
        _bit += 96; // about how many bits a second it has
        int sizes = Bits(8);
        (_blocks[0], _blocks[1]) = (1 << (sizes & 15), 1 << (sizes >> 4));
        if (Channels is < 1 or > 8 || Rate is < 1000 or > 200000 || _blocks[0] < 64 || _blocks[1] < _blocks[0] || _blocks[1] > 8192) throw new SongException("it's a broken OGG (start)");
        if (Take(1)) (Title, Artist) = SongTags.Vorbis(_data, _size >> 3);
        if (!Take(2)) throw new SongException("it's a broken OGG (cut off)");
        Sign(5);
        Setup();
        for (int i = 0; i < 2; i++)
        {
            _turn[i] = i == 1 && _blocks[1] == _blocks[0] ? _turn[0] : new Turner(_blocks[i]);
            int n = _blocks[i] / 2;
            _slope[i] = new float[n];
            for (int k = 0; k < n; k++)
            {
                double s = Math.Sin((k + 0.5) / n * Math.PI / 2);
                _slope[i][k] = (float)Math.Sin(Math.PI / 2 * s * s);
            }
        }
        _first = 3;
        int half = _blocks[1] / 2;
        _sound = new float[Channels][];
        _old = new float[Channels][];
        _out = new float[Channels][];
        // With a middle channel the file has it second and the deep one last, the engine wants them third and fourth.
        _order = Channels switch { 3 => new[] { 0, 2, 1 }, 5 => new[] { 0, 2, 1, 3, 4 }, 6 => new[] { 0, 2, 1, 4, 5, 3 }, _ => new[] { 0, 1, 2, 3, 4, 5, 6, 7 } };
        for (int c = 0; c < Channels; c++) (_sound[c], _old[c], _out[c]) = (new float[_blocks[1]], new float[half], new float[_blocks[1]]);
        _levels = new int[Channels][];
        _has = new bool[Channels];
        _hears = new bool[Channels];
        if (Length <= 0) Length = Count();
        if (Length <= 0) throw new SongException("there's no sound in it");
        Rewind();
    }

    private void Sign(int kind)
    {
        bool good = Bits(8) == kind;
        foreach (char c in "vorbis") good &= Bits(8) == c;
        if (!good) throw new SongException("it's a broken OGG (start)");
    }

    /// <summary>How long it is, if the file doesn't say so itself.</summary>
    private long Count()
    {
        long n = 0;
        int before = 0;
        for (int p = _first; p < _packets.Count; p++)
        {
            Take(p);
            if (Bit()) continue;
            int mode = Bits(Log(_modes.Length - 1));
            if (mode >= _modes.Length) continue;
            int size = _blocks[_modes[mode].Long ? 1 : 0];
            if (before > 0) n += before / 4 + size / 4;
            before = size;
        }
        return n;
    }

    private static float Unpack(uint v)
    {
        double m = v & 0x1fffff;
        if ((v & 0x80000000) != 0) m = -m;
        return (float)(m * Math.Pow(2, (int)(v >> 21 & 0x3ff) - 788));
    }

    private void Setup()
    {
        SongException Broken(string where) => new($"it's a broken OGG ({where})");
        _books = new Book[Bits(8) + 1];
        for (int i = 0; i < _books.Length; i++)
        {
            if (Bits(24) != 0x564342) throw Broken("books");
            var b = _books[i] = new Book { Dims = Bits(16), Entries = Bits(24) };
            var lengths = new int[b.Entries];
            if (!Bit())
            {
                bool gaps = Bit();
                for (int e = 0; e < b.Entries && !Over; e++) lengths[e] = !gaps || Bit() ? Bits(5) + 1 : 0;
            }
            else
                for (int e = 0, length = Bits(5) + 1; e < b.Entries; length++)
                {
                    int many = Bits(Log(b.Entries - e));
                    if (many > b.Entries - e || length > 32 || Over) throw Broken("books");
                    while (many-- > 0) lengths[e++] = length;
                }
            if (Over) throw Broken("books");
            b.Codes(lengths);
            int kind = Bits(4);
            if (kind == 0) continue;
            if (kind > 2 || b.Dims == 0) throw Broken("books");
            float least = Unpack((uint)Bits(32)), step = Unpack((uint)Bits(32));
            int size = Bits(4) + 1;
            bool sum = Bit();
            int many2 = b.Entries * b.Dims;
            if (kind == 1)
            {
                many2 = (int)Math.Floor(Math.Pow(b.Entries, 1.0 / b.Dims)) + 1;
                while (Power(many2, b.Dims) > b.Entries) many2--;
            }
            var raw = new int[many2];
            for (int k = 0; k < many2 && !Over; k++) raw[k] = Bits(size);
            if (Over) throw Broken("books");
            b.Values = new float[b.Entries * b.Dims];
            for (int e = 0; e < b.Entries; e++)
            {
                float last = 0;
                long divide = 1;
                for (int d = 0; d < b.Dims; d++)
                {
                    int from = kind == 2 ? e * b.Dims + d : (int)(e / divide % many2);
                    float v = raw[from] * step + least + last;
                    if (sum) last = v;
                    b.Values[e * b.Dims + d] = v;
                    divide *= many2;
                    if (divide > b.Entries) divide = (long)b.Entries + 1;
                }
            }
        }

        for (int i = Bits(6) + 1; i > 0; i--)
            if (Bits(16) != 0) throw Broken("times");

        _floors = new Floor[Bits(6) + 1];
        for (int i = 0; i < _floors.Length; i++)
        {
            int kind = Bits(16);
            if (kind == 0) throw new SongException("it's an OGG of a kind from before 2002. Save it as OGG again");
            if (kind != 1) throw Broken("floors");
            var f = _floors[i] = new Floor { Classes = new int[Bits(5)] };
            int most = -1;
            for (int k = 0; k < f.Classes.Length; k++) most = Math.Max(most, f.Classes[k] = Bits(4));
            (f.Dims, f.Subs, f.Master, f.Books) = (new int[most + 1], new int[most + 1], new int[most + 1], new int[most + 1][]);
            for (int k = 0; k <= most; k++)
            {
                f.Dims[k] = Bits(3) + 1;
                f.Subs[k] = Bits(2);
                if (f.Subs[k] > 0) Known(f.Master[k] = Bits(8));
                f.Books[k] = new int[1 << f.Subs[k]];
                for (int s = 0; s < f.Books[k].Length; s++)
                    if ((f.Books[k][s] = Bits(8) - 1) >= 0) Known(f.Books[k][s]);
            }
            f.Times = Bits(2) + 1;
            int range = Bits(4);
            var x = new List<int> { 0, 1 << range };
            foreach (int c in f.Classes)
                for (int k = 0; k < f.Dims[c]; k++) x.Add(Bits(range));
            f.X = x.ToArray();
            f.Order = new int[x.Count];
            for (int k = 0; k < x.Count; k++) f.Order[k] = k;
            Array.Sort(f.Order, (a, b) => x[a] != x[b] ? x[a].CompareTo(x[b]) : a.CompareTo(b));
            (f.Low, f.High) = (new int[x.Count], new int[x.Count]);
            for (int k = 2; k < x.Count; k++)
            {
                int low = 0, high = 1;
                for (int j = 0; j < k; j++)
                {
                    if (x[j] < x[k] && x[j] > x[low]) low = j;
                    if (x[j] > x[k] && x[j] < x[high]) high = j;
                }
                (f.Low[k], f.High[k]) = (low, high);
            }
        }

        _rests = new Rest[Bits(6) + 1];
        for (int i = 0; i < _rests.Length; i++)
        {
            var r = _rests[i] = new Rest { Kind = Bits(16), Begin = Bits(24), End = Bits(24), Part = Bits(24) + 1, Classes = Bits(6) + 1, Master = Bits(8) };
            if (r.Kind > 2) throw Broken("rests");
            Known(r.Master);
            var steps = new int[r.Classes];
            for (int c = 0; c < r.Classes; c++)
            {
                steps[c] = Bits(3);
                if (Bit()) steps[c] |= Bits(5) << 3;
            }
            r.Books = new int[r.Classes][];
            for (int c = 0; c < r.Classes; c++)
            {
                r.Books[c] = new int[8];
                for (int k = 0; k < 8; k++)
                {
                    r.Books[c][k] = (steps[c] >> k & 1) != 0 ? Bits(8) : -1;
                    if (r.Books[c][k] >= 0 && Known(r.Books[c][k]).Values is null) throw Broken("rests");
                }
            }
        }

        _mappings = new Mapping[Bits(6) + 1];
        for (int i = 0; i < _mappings.Length; i++)
        {
            if (Bits(16) != 0) throw Broken("mappings");
            int parts = Bit() ? Bits(4) + 1 : 1, pairs = Bit() ? Bits(8) + 1 : 0, wide = Log(Channels - 1);
            var m = _mappings[i] = new Mapping { Mags = new int[pairs], Angles = new int[pairs], Mux = new int[Channels], Floors = new int[parts], Rests = new int[parts] };
            for (int k = 0; k < pairs; k++)
            {
                (m.Mags[k], m.Angles[k]) = (Bits(wide), Bits(wide));
                if (m.Mags[k] == m.Angles[k] || m.Mags[k] >= Channels || m.Angles[k] >= Channels) throw Broken("mappings");
            }
            if (Bits(2) != 0) throw Broken("mappings");
            if (parts > 1)
                for (int c = 0; c < Channels; c++)
                    if ((m.Mux[c] = Bits(4)) >= parts) throw Broken("mappings");
            for (int k = 0; k < parts; k++)
            {
                Bits(8);
                (m.Floors[k], m.Rests[k]) = (Bits(8), Bits(8));
                if (m.Floors[k] >= _floors.Length || m.Rests[k] >= _rests.Length) throw Broken("mappings");
            }
        }

        _modes = new (bool, int)[Bits(6) + 1];
        for (int i = 0; i < _modes.Length; i++)
        {
            bool big = Bit();
            if (Bits(16) != 0 || Bits(16) != 0) throw Broken("modes");
            _modes[i] = (big, Bits(8));
            if (_modes[i].Mapping >= _mappings.Length) throw Broken("modes");
        }
        if (!Bit() || Over) throw Broken("end of the start");

        Book Known(int n) => n < _books.Length ? _books[n] : throw Broken("books");
    }

    private static double Power(int v, int n)
    {
        double p = 1;
        for (int i = 0; i < n && p < 1e12; i++) p *= v;
        return p;
    }

    // ------------------------------------------------------------------ the sound itself

    private readonly float[][] _sound, _old, _out; // what is being worked on, the half still to be faded into the next one, what is ready
    private readonly int[][] _levels;
    private readonly bool[] _has, _hears;
    private readonly int[] _order; // where each channel of the file goes
    private int[] _kinds = Array.Empty<int>();
    private float[] _woven = Array.Empty<float>();
    private int _packet, _before, _ready, _given;
    private long _done;

    public override void Rewind()
    {
        _packet = _first;
        _before = _ready = _given = 0;
        _done = 0;
    }

    public override int Read(float[] to, int at, int count)
    {
        int n = 0;
        while (n < count && _done < Length)
        {
            if (_given == _ready)
            {
                if (_packet >= _packets.Count) break;
                Take(_packet++);
                (_ready, _given) = (Block(), 0);
                continue;
            }
            int m = (int)Math.Min(Math.Min(count - n, _ready - _given), Length - _done);
            for (int c = 0; c < Channels; c++)
            {
                var from = _out[c];
                for (int i = 0, o = at + n * Channels + _order[c]; i < m; i++, o += Channels) to[o] = from[_given + i];
            }
            (n, _given, _done) = (n + m, _given + m, _done + m);
        }
        return n;
    }

    /// <summary>Makes sound out of one packet. How many samples are ready with it.</summary>
    private int Block()
    {
        if (Bit()) return 0; // not sound
        int number = Bits(Log(_modes.Length - 1));
        if (number >= _modes.Length || Over) return 0;
        var (big, mapping) = _modes[number];
        int n = _blocks[big ? 1 : 0], half = n / 2;
        if (big) Bits(2); // how long its neighbours are: that is seen from them as well
        var m = _mappings[mapping];

        for (int c = 0; c < Channels; c++) _has[c] = _hears[c] = Levels(_floors[m.Floors[m.Mux[c]]], c);
        for (int k = 0; k < m.Mags.Length; k++)
            if (_hears[m.Mags[k]] || _hears[m.Angles[k]]) _hears[m.Mags[k]] = _hears[m.Angles[k]] = true;
        for (int c = 0; c < Channels; c++) Array.Clear(_sound[c], 0, _sound[c].Length);
        for (int part = 0; part < m.Rests.Length; part++) Fill(_rests[m.Rests[part]], m, part, half);

        for (int k = m.Mags.Length - 1; k >= 0; k--)
        {
            float[] mag = _sound[m.Mags[k]], angle = _sound[m.Angles[k]];
            for (int i = 0; i < half; i++)
            {
                float a = mag[i], b = angle[i];
                if (a > 0)
                {
                    if (b > 0) angle[i] = a - b;
                    else (mag[i], angle[i]) = (a + b, a);
                }
                else if (b > 0) angle[i] = a + b;
                else (mag[i], angle[i]) = (a - b, a);
            }
        }

        int ready = _before == 0 ? 0 : _before / 4 + n / 4;
        for (int c = 0; c < Channels; c++)
        {
            var s = _sound[c];
            if (_has[c])
            {
                Shape(_floors[m.Floors[m.Mux[c]]], _levels[c], s, half);
                _turn[big ? 1 : 0].Turn(s);
            }
            else Array.Clear(s, 0, n);

            if (_before > 0)
            {
                // The end of the one before fades out while this one's beginning fades in, as long as the shorter of the two.
                int fade = Math.Min(_before, n) / 2, still = _before / 4 - fade / 2, from = half / 2 - fade / 2;
                var o = _out[c];
                var old = _old[c];
                var slope = _slope[fade * 2 == _blocks[0] ? 0 : 1];
                Array.Copy(old, o, still);
                for (int i = 0; i < fade; i++) o[still + i] = old[still + i] * slope[fade - 1 - i] + s[from + i] * slope[i];
                Array.Copy(s, from + fade, o, still + fade, half - from - fade);
            }
            Array.Copy(s, half, _old[c], 0, half);
        }
        _before = n;
        return ready;
    }

    private static readonly int[] Ranges = { 256, 128, 86, 64 };

    /// <summary>The rough loudness of every pitch, as points between which it goes straight. False: nothing to be heard.</summary>
    private bool Levels(Floor f, int channel)
    {
        if (!Bit() || Over) return false;
        int range = Ranges[f.Times - 1], wide = Log(range - 1);
        var y = _levels[channel];
        if (y is null || y.Length < f.X.Length) y = _levels[channel] = new int[256];
        (y[0], y[1]) = (Bits(wide), Bits(wide));
        int at = 2;
        foreach (int c in f.Classes)
        {
            int bits = f.Subs[c], which = 0;
            if (bits > 0 && (which = _books[f.Master[c]].Next(this)) < 0) return false;
            for (int k = 0; k < f.Dims[c]; k++, which >>= bits)
            {
                int book = f.Books[c][which & (1 << bits) - 1], v = 0;
                if (book >= 0 && (v = _books[book].Next(this)) < 0) return false;
                y[at++] = v;
            }
        }
        if (Over) return false;

        // Every point is told by how far it's off the line between its two neighbours. A point on the line doesn't count: -1 - y.
        for (int i = 2; i < f.X.Length; i++)
        {
            int low = f.Low[i], high = f.High[i], a = Y(low), b = Y(high);
            int d = b - a, off = Math.Abs(d) * (f.X[i] - f.X[low]) / (f.X[high] - f.X[low]);
            int guess = d < 0 ? a - off : a + off, v = y[i];
            if (v == 0) { y[i] = -1 - guess; continue; }
            int above = range - guess, below = guess, room = Math.Min(above, below) * 2;
            (y[low], y[high]) = (a, b);
            if (v >= room) y[i] = above > below ? v : range - 1 - v;
            else y[i] = (v & 1) != 0 ? guess - (v + 1) / 2 : guess + v / 2;
        }
        return true;

        int Y(int i) => y[i] < 0 ? -1 - y[i] : y[i];
    }

    private static void Shape(Floor f, int[] y, float[] sound, int half)
    {
        int lx = 0, ly = Math.Min(255, y[f.Order[0]] * f.Times), x = 0;
        for (int k = 1; k < f.Order.Length; k++)
        {
            int i = f.Order[k];
            if (y[i] < 0) continue;
            int hx = f.X[i], hy = Math.Min(255, y[i] * f.Times), wide = hx - lx, d = hy - ly;
            if (wide <= 0) continue;
            int each = d / wide, more = Math.Abs(d) - Math.Abs(each * wide), err = 0, v = ly, sign = d < 0 ? -1 : 1;
            for (x = lx; x < hx; x++)
            {
                if (x < half) sound[x] *= Loud[v];
                v += each;
                if ((err += more) >= wide) { err -= wide; v += sign; }
            }
            (lx, ly) = (hx, hy);
        }
        for (x = lx; x < half; x++) sound[x] *= Loud[ly];
    }

    /// <summary>The fine structure: values from the books, added up in up to eight rounds.</summary>
    private void Fill(Rest r, Mapping m, int part, int half)
    {
        var to = new List<float[]>();
        var on = new List<bool>();
        for (int c = 0; c < Channels; c++)
            if (m.Mux[c] == part) { to.Add(_sound[c]); on.Add(_hears[c]); }
        int many = to.Count;
        if (!on.Contains(true)) return;
        if (r.Kind == 2)
        {
            // All channels woven into one.
            if (_woven.Length < many * half) _woven = new float[many * half];
            Array.Clear(_woven, 0, many * half);
            Fill(r, new List<float[]> { _woven }, new List<bool> { true }, half * many);
            for (int c = 0; c < many; c++)
                for (int i = 0, o = c; i < half; i++, o += many) to[c][i] = _woven[o];
        }
        else Fill(r, to, on, half);
    }

    private void Fill(Rest r, List<float[]> to, List<bool> on, int size)
    {
        int begin = Math.Min(r.Begin, size), end = Math.Min(r.End, size), parts = (end - begin) / r.Part;
        if (parts <= 0) return;
        var master = _books[r.Master];
        int each = master.Dims;
        if (each == 0) return;
        int row = parts + each;
        if (_kinds.Length < row * to.Count) _kinds = new int[row * to.Count];
        for (int round = 0; round < 8; round++)
            for (int p = 0; p < parts;)
            {
                if (round == 0)
                    for (int c = 0; c < to.Count; c++)
                    {
                        if (!on[c]) continue;
                        int v = master.Next(this);
                        if (v < 0) return;
                        for (int i = each - 1; i >= 0; i--) { _kinds[c * row + p + i] = v % r.Classes; v /= r.Classes; }
                    }
                for (int i = 0; i < each && p < parts; i++, p++)
                    for (int c = 0; c < to.Count; c++)
                    {
                        if (!on[c]) continue;
                        int n = r.Books[_kinds[c * row + p]][round];
                        if (n < 0) continue;
                        var b = _books[n];
                        var s = to[c];
                        int at = begin + p * r.Part, d = b.Dims;
                        if (r.Kind == 0)
                        {
                            int step = r.Part / d;
                            for (int k = 0; k < step; k++)
                            {
                                int e = b.Next(this);
                                if (e < 0) return;
                                for (int j = 0; j < d; j++) s[at + k + j * step] += b.Values[e * d + j];
                            }
                        }
                        else
                            for (int k = 0; k < r.Part;)
                            {
                                int e = b.Next(this);
                                if (e < 0) return;
                                for (int j = 0, o = e * d; j < d && k < r.Part; j++, k++) s[at + k] += b.Values[o + j];
                            }
                    }
            }
    }

    /// <summary>From pitches to sound (the inverse MDCT): n / 2 values become n, through a quarter as long Fourier transform.</summary>
    internal sealed class Turner
    {
        private readonly int _n, _q;
        private readonly float[] _cos, _sin, _wr, _wi, _re, _im, _u;
        private readonly int[] _swap;

        public Turner(int n)
        {
            _n = n;
            int m = n / 2, q = _q = n / 4;
            (_cos, _sin, _re, _im, _u) = (new float[q], new float[q], new float[q], new float[q], new float[m]);
            (_wr, _wi, _swap) = (new float[q / 2], new float[q / 2], new int[q]);
            for (int i = 0; i < q; i++)
            {
                double a = Math.PI * (i + 0.125) / m;
                (_cos[i], _sin[i]) = ((float)Math.Cos(a), (float)Math.Sin(a));
            }
            for (int i = 0; i < q / 2; i++) (_wr[i], _wi[i]) = ((float)Math.Cos(2 * Math.PI * i / q), -(float)Math.Sin(2 * Math.PI * i / q));
            for (int i = 1, j = 0; i < q; i++)
            {
                int bit = q >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                _swap[i] = j;
            }
        }

        public void Turn(float[] x)
        {
            int m = _n / 2, q = _q;
            for (int i = 0; i < q; i++)
            {
                float a = x[2 * i], b = x[m - 1 - 2 * i], c = _cos[i], s = _sin[i];
                int j = _swap[i];
                (_re[j], _im[j]) = (a * c + b * s, b * c - a * s);
            }
            for (int size = 2; size <= q; size *= 2)
            {
                int h = size / 2, step = q / size;
                for (int at = 0; at < q; at += size)
                    for (int k = 0, w = 0; k < h; k++, w += step)
                    {
                        int i = at + k, j = i + h;
                        float r = _re[j] * _wr[w] - _im[j] * _wi[w], t = _re[j] * _wi[w] + _im[j] * _wr[w];
                        (_re[j], _im[j]) = (_re[i] - r, _im[i] - t);
                        _re[i] += r;
                        _im[i] += t;
                    }
            }
            for (int i = 0; i < q; i++)
            {
                float a = _re[i], b = _im[i], c = _cos[i], s = _sin[i];
                _u[2 * i] = a * c + b * s;
                _u[m - 1 - 2 * i] = a * s - b * c;
            }
            int hm = m / 2;
            for (int i = 0; i < hm; i++) x[i] = _u[i + hm];
            for (int i = hm; i < 3 * hm; i++) x[i] = -_u[3 * hm - 1 - i];
            for (int i = 3 * hm; i < _n; i++) x[i] = -_u[i - 3 * hm];
        }
    }
}
