using System;

namespace MapImporter;

/// <summary>The picture of a written sheet, for the papers lying in a map.</summary>
internal static class PaperPicture
{
    public const int Wide = 96, High = 135;

    /// <summary>A yellowish sheet with a heading and lines of writing, from its lower left corner on.</summary>
    public static (byte R, byte G, byte B)[] Draw()
    {
        const int w = Wide, h = High;
        var px = new (byte, byte, byte)[w * h];
        var r = new Random(7);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int edge = Math.Min(Math.Min(x, w - 1 - x), Math.Min(y, h - 1 - y)), off = r.Next(-4, 5) - (edge < 4 ? (4 - edge) * 7 : 0);
                px[y * w + x] = ((byte)(214 + off), (byte)(202 + off), (byte)(170 + off));
            }
        void Word(int x, int fromTop, int wide, int high)
        {
            for (int y = fromTop; y < fromTop + high; y++)
                for (int i = x; i < x + wide; i++)
                    if (r.Next(5) > 0) px[(h - 1 - y) * w + i] = ((byte)70, (byte)62, (byte)56);
        }
        Word(12, 12, 40, 4);
        for (int line = 24; line < h - 16; line += 6)
            for (int x = 12, wide; x < w - 14; x += wide + 3)
            {
                wide = Math.Min(r.Next(4, 14), w - 12 - x);
                if (line % 30 == 0 && x > w / 2) break; // the end of a paragraph
                Word(x, line, wide, 2);
            }
        return px;
    }
}
