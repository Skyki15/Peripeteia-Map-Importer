using System;
using System.Threading.Tasks;

namespace MapImporter;

/// <summary>
/// Turns a panorama (the whole sky in one picture, twice as wide as high) into the six sides of the cube the game wants a
/// sky to be. The middle of the picture is north, its upper edge straight up. No Unity in here, so it can be tested alone.
/// </summary>
internal static class SkyPicture
{
    /// <summary>How many pixels a side of the cube needs so that nothing of the picture is lost.</summary>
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

    /// <summary>
    /// One side of the cube: n x n pixels of four numbers from 0 to 1, the upper row first. The picture has four bytes a
    /// pixel and its lowest row first, as Unity gives it. Turn: degrees to the right.
    /// </summary>
    public static unsafe void Fill(int side, int n, byte* picture, int w, int h, float turn, float* to)
    {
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
                    double yaw = Math.Atan2(dx, dz) * 180 / Math.PI - turn;
                    double fx = (0.5 + yaw / 360) * w - 0.5;
                    double fy = (0.5 + Math.Atan2(dy, Math.Sqrt(dx * dx + dz * dz)) / Math.PI) * h - 0.5;
                    double x0 = Math.Floor(fx), y0 = Math.Floor(fy), sx = fx - x0, sy = fy - y0;
                    int xa = (int)(((long)x0 % w + w) % w), xb = xa + 1 == w ? 0 : xa + 1;
                    int ya = Math.Clamp((int)y0, 0, h - 1), yb = Math.Clamp((int)y0 + 1, 0, h - 1);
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
