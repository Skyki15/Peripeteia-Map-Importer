using System;
using System.Threading.Tasks;

namespace MapImporter;

/// <summary>
/// Turns a picture of the whole sky into the six sides of the cube the game wants a sky to be. It's a panorama (twice as wide
/// as high, its middle is north, its upper edge straight up), or has the six sides in it already: below one another, side by
/// side, or as a cross. No Unity in here, so it can be tested alone.
/// </summary>
internal static class SkyPicture
{
    /// <summary>How the sky lies in the picture: in so many squares, and which of them is which side. No squares: a panorama.</summary>
    public sealed record Layout(string Name, int Across, int Down, params (int x, int y)[] Sides);

    public static readonly Layout Panorama = new("a panorama", 0, 0);

    // The order and the crosses are those of Unity and most other programs. Sides: see Direction.
    private static readonly Layout[] Cubes =
    {
        new("six squares below one another", 1, 6, (0, 0), (0, 1), (0, 2), (0, 3), (0, 4), (0, 5)),
        new("six squares side by side", 6, 1, (0, 0), (1, 0), (2, 0), (3, 0), (4, 0), (5, 0)),
        new("a lying cross of six squares", 4, 3, (2, 1), (0, 1), (1, 0), (1, 2), (1, 1), (3, 1)),
        new("a standing cross of six squares", 3, 4, (2, 1), (0, 1), (1, 0), (1, 2), (1, 1), (1, 3))
    };

    /// <summary>
    /// What kind of picture it is, by its shape. A cross has nothing in its corners: otherwise it's an ordinary picture that
    /// happens to have that shape.
    /// </summary>
    public static unsafe Layout Of(byte* picture, int w, int h)
    {
        foreach (var c in Cubes)
        {
            double side = (double)w / c.Across;
            if (Math.Abs(side * c.Down - h) > Math.Max(1, h * 0.01)) continue;
            if (c.Across * c.Down == 6 || Empty(picture, w, h, c)) return c;
        }
        return Panorama;
    }

    /// <summary>Every square of the picture that is no side has one colour only, give or take what a JPG makes of it.</summary>
    private static unsafe bool Empty(byte* picture, int w, int h, Layout c)
    {
        for (int cy = 0; cy < c.Down; cy++)
            for (int cx = 0; cx < c.Across; cx++)
            {
                if (Array.IndexOf(c.Sides, (cx, cy)) >= 0) continue;
                byte* first = null;
                for (int i = 1; i < 16; i++)
                    for (int k = 1; k < 16; k++)
                    {
                        int x = (int)((cx + k / 16.0) * w / c.Across), y = h - 1 - (int)((cy + i / 16.0) * h / c.Down);
                        byte* p = picture + ((long)y * w + x) * 4;
                        if (first is null) first = p;
                        for (int n = 0; n < 3; n++) if (Math.Abs(p[n] - first[n]) > 12 && (p[3] > 0 || first[3] > 0)) return false;
                    }
            }
        return true;
    }

    /// <summary>How many pixels a side of the cube needs so that nothing of the picture is lost.</summary>
    public static int Side(int width, Layout how) => Side(how.Across == 0 ? width : width / how.Across * 4);

    /// <summary>The same for a panorama.</summary>
    public static int Side(int width)
    {
        int n = 128;
        while (n < 2048 && n * 4 < width) n *= 2;
        return n;
    }

    /// <summary>
    /// Where a point of a side lies in the sky (x east, y up, z north). u and v run from 0 to 1, to the right and downward,
    /// as graphics cards have it. Sides: +x, -x, +y, -y, +z, -z.
    /// </summary>
    public static (double x, double y, double z) Direction(int side, double u, double v)
    {
        double a = u * 2 - 1, b = v * 2 - 1;
        return side switch
        {
            0 => (1, -b, -a),
            1 => (-1, -b, a),
            2 => (a, 1, b),
            3 => (a, -1, -b),
            4 => (a, -b, 1),
            _ => (-a, -b, -1)
        };
    }

    /// <summary>The other way round: which side a direction goes through, and where.</summary>
    public static (int side, double u, double v) Through(double x, double y, double z)
    {
        double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
        var (side, far, a, b) = ax >= ay && ax >= az ? x > 0 ? (0, ax, -z, -y) : (1, ax, z, -y)
            : ay >= az ? y > 0 ? (2, ay, x, z) : (3, ay, x, -z)
            : z > 0 ? (4, az, x, -y) : (5, az, -x, -y);
        return (side, (a / far + 1) / 2, (b / far + 1) / 2);
    }

    /// <summary>
    /// One side of the cube: n x n pixels of four numbers from 0 to 1, the upper row first. The picture has four bytes a
    /// pixel and its lowest row first, as Unity gives it. Turn: degrees to the right.
    /// </summary>
    public static unsafe void Fill(int side, int n, byte* picture, int w, int h, Layout how, float turn, float* to)
    {
        double cw = how.Across == 0 ? 0 : (double)w / how.Across, ch = how.Across == 0 ? 0 : (double)h / how.Down;
        double cos = Math.Cos(turn * Math.PI / 180), sin = Math.Sin(turn * Math.PI / 180);
        Parallel.For(0, n, y =>
        {
            float* p = to + (long)y * n * 4;
            for (int x = 0; x < n; x++, p += 4)
            {
                double r = 0, g = 0, b = 0;
                // Four looks at the picture for every pixel, or fine lines would flicker.
                for (int k = 0; k < 4; k++)
                {
                    var (dx, dy, dz) = Direction(side, (x + 0.25 + (k & 1) * 0.5) / n, (y + 0.25 + (k >> 1) * 0.5) / n);
                    double fx, fy, x0, y0;
                    int xa, xb, ya, yb;
                    if (how.Across == 0)
                    {
                        double yaw = Math.Atan2(dx, dz) * 180 / Math.PI - turn;
                        fx = (0.5 + yaw / 360) * w - 0.5;
                        fy = (0.5 + Math.Atan2(dy, Math.Sqrt(dx * dx + dz * dz)) / Math.PI) * h - 0.5;
                        (x0, y0) = (Math.Floor(fx), Math.Floor(fy));
                        xa = (int)(((long)x0 % w + w) % w);
                        xb = xa + 1 == w ? 0 : xa + 1;
                        ya = Math.Clamp((int)y0, 0, h - 1);
                        yb = Math.Clamp((int)y0 + 1, 0, h - 1);
                    }
                    else
                    {
                        var (s, u, v) = Through(dx * cos - dz * sin, dy, dx * sin + dz * cos);
                        if (s == 5 && how.Across == 3) (u, v) = (1 - u, 1 - v); // folded over from below
                        var (cx, cy) = how.Sides[s];
                        fx = (cx + u) * cw - 0.5;
                        fy = h - (cy + v) * ch - 0.5;
                        (x0, y0) = (Math.Floor(fx), Math.Floor(fy));
                        // Never a pixel of the square beside it, which may be a wholly different part of the sky.
                        int left = (int)Math.Round(cx * cw), right = (int)Math.Round((cx + 1) * cw) - 1, low = h - (int)Math.Round((cy + 1) * ch), high = h - 1 - (int)Math.Round(cy * ch);
                        xa = Math.Clamp((int)x0, left, right);
                        xb = Math.Clamp((int)x0 + 1, left, right);
                        ya = Math.Clamp((int)y0, low, high);
                        yb = Math.Clamp((int)y0 + 1, low, high);
                    }
                    double sx = fx - x0, sy = fy - y0;
                    byte* p00 = picture + ((long)ya * w + xa) * 4, p10 = picture + ((long)ya * w + xb) * 4;
                    byte* p01 = picture + ((long)yb * w + xa) * 4, p11 = picture + ((long)yb * w + xb) * 4;
                    double f00 = (1 - sx) * (1 - sy), f10 = sx * (1 - sy), f01 = (1 - sx) * sy, f11 = sx * sy;
                    r += p00[0] * f00 + p10[0] * f10 + p01[0] * f01 + p11[0] * f11;
                    g += p00[1] * f00 + p10[1] * f10 + p01[1] * f01 + p11[1] * f11;
                    b += p00[2] * f00 + p10[2] * f10 + p01[2] * f01 + p11[2] * f11;
                }
                p[0] = (float)(r / 1020);
                p[1] = (float)(g / 1020);
                p[2] = (float)(b / 1020);
                p[3] = 1f;
            }
        });
    }
}
