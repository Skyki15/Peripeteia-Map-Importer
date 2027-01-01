using System;
using System.Linq;
using System.Text;

namespace MapImporter;

/// <summary>Who made a song and what it's called, as written in the file itself by most programs. Null: it doesn't say.</summary>
internal static class SongTags
{
    /// <summary>In an OGG: a list of lines like TITLE=..., in the second packet.</summary>
    public static (string Title, string Artist) Vorbis(byte[] d, int end)
    {
        string title = null, artist = null;
        int p = 7;
        int Size() { int n = p + 4 <= end ? BitConverter.ToInt32(d, p) : -1; p += 4; return n >= 0 && n <= end - p ? n : -1; }
        if (end < 7 || d[0] != 3) return (null, null);
        int n = Size(); // the program that made it
        if (n < 0) return (null, null);
        p += n;
        int lines = p + 4 <= end ? BitConverter.ToInt32(d, p) : 0;
        p += 4;
        for (; lines > 0 && (n = Size()) >= 0; lines--, p += n)
        {
            string Of(string key)
            {
                if (n <= key.Length || n > 4000) return null;
                for (int i = 0; i < key.Length; i++)
                    if (char.ToUpperInvariant((char)d[p + i]) != key[i]) return null;
                return Tidy(Encoding.UTF8.GetString(d, p + key.Length, n - key.Length));
            }
            title ??= Of("TITLE=");
            artist ??= Of("ARTIST=");
        }
        return (title, artist);
    }

    /// <summary>In an MP3: at the beginning (ID3v2, three versions of it), or in its last 128 letters (ID3v1).</summary>
    public static (string Title, string Artist) Mp3(byte[] d)
    {
        string title = null, artist = null;
        int Low(int p) => (d[p] & 127) << 21 | (d[p + 1] & 127) << 14 | (d[p + 2] & 127) << 7 | d[p + 3] & 127;
        int Big(int p) => d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3];
        if (d.Length > 20 && d[0] == 'I' && d[1] == 'D' && d[2] == '3' && d[3] is 2 or 3 or 4)
        {
            int version = d[3], flags = d[5], end = (int)Math.Min(d.Length, 10L + Low(6)), p = 10;
            if (version > 2 && (flags & 64) != 0) p += version == 4 ? Low(10) : Big(10) + 4;
            int head = version == 2 ? 6 : 10;
            while (p >= 10 && p + head < end && d[p] != 0)
            {
                string name = Encoding.ASCII.GetString(d, p, version == 2 ? 3 : 4);
                int size = version switch { 2 => d[p + 3] << 16 | d[p + 4] << 8 | d[p + 5], 3 => Big(p + 4), _ => Low(p + 4) };
                bool pairs = (flags & 128) != 0 || version == 4 && (d[p + 9] & 2) != 0;
                int skip = version == 4 && (d[p + 9] & 1) != 0 ? 4 : 0;
                p += head;
                if (size < 0 || size > end - p) break;
                if (name is "TIT2" or "TT2") title ??= Text(d.AsSpan(p, size), skip, pairs);
                else if (name is "TPE1" or "TP1") artist ??= Text(d.AsSpan(p, size), skip, pairs);
                p += size;
            }
        }
        int t = d.Length - 128;
        if (t >= 0 && d[t] == 'T' && d[t + 1] == 'A' && d[t + 2] == 'G')
        {
            title ??= Tidy(Encoding.Latin1.GetString(d, t + 3, 30));
            artist ??= Tidy(Encoding.Latin1.GetString(d, t + 33, 30));
        }
        return (title, artist);
    }

    /// <summary>A text of an ID3v2: how it's written, then the text.</summary>
    private static string Text(ReadOnlySpan<byte> s, int skip, bool pairs)
    {
        if (s.Length <= skip + 1 || s.Length > 4000) return null;
        var b = s[skip..].ToArray();
        // An FF may be followed by a 0 that doesn't belong to it, so that players don't take it for sound.
        if (pairs) b = b.Where((x, i) => x != 0 || i == 0 || b[i - 1] != 0xFF).ToArray();
        int n = b.Length - 1;
        return Tidy(b[0] switch
        {
            0 => Encoding.Latin1.GetString(b, 1, n),
            1 when n >= 2 && b[1] == 0xFE && b[2] == 0xFF => Encoding.BigEndianUnicode.GetString(b, 3, n - 2),
            1 when n >= 2 && b[1] == 0xFF && b[2] == 0xFE => Encoding.Unicode.GetString(b, 3, n - 2),
            1 => Encoding.Unicode.GetString(b, 1, n),
            2 => Encoding.BigEndianUnicode.GetString(b, 1, n),
            _ => Encoding.UTF8.GetString(b, 1, n)
        });
    }

    /// <summary>In a WAV: a part called LIST INFO.</summary>
    public static (string Title, string Artist) Wav(byte[] d, int p, long size)
    {
        string title = null, artist = null;
        long end = Math.Min(d.Length, p + size);
        if (end - p < 4 || Encoding.ASCII.GetString(d, p, 4) != "INFO") return (null, null);
        for (long at = p + 4L; at + 8 <= end;)
        {
            string name = Encoding.ASCII.GetString(d, (int)at, 4);
            long n = BitConverter.ToUInt32(d, (int)at + 4);
            at += 8;
            if (n > end - at) break;
            if (n < 4000 && name == "INAM") title ??= Tidy(Encoding.UTF8.GetString(d, (int)at, (int)n));
            else if (n < 4000 && name == "IART") artist ??= Tidy(Encoding.UTF8.GetString(d, (int)at, (int)n));
            at += n + (n & 1);
        }
        return (title, artist);
    }

    /// <summary>One short line, or null. Of several texts, one after the other, only the first.</summary>
    private static string Tidy(string s)
    {
        s = s.Trim('\0', ' ', '\uFEFF');
        int next = s.IndexOf('\0');
        if (next >= 0) s = s.Substring(0, next);
        s = new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (s.Length > 90) s = s.Substring(0, 87).TrimEnd() + "...";
        return s.Length == 0 ? null : s;
    }

    /// <summary>A file without a title in it: its name.</summary>
    public static string FromFile(string path) => System.IO.Path.GetFileNameWithoutExtension(path).Replace('_', ' ').Trim();
}
