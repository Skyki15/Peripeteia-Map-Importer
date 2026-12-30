using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MapImporter;

/// <summary>A point or direction in the map's own units (x forward, y left, z up).</summary>
internal readonly struct V3
{
    public readonly double X, Y, Z;
    public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
    public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static V3 operator *(V3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static V3 Cross(V3 a, V3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public double Length => Math.Sqrt(Dot(this, this));
    public V3 Unit { get { double l = Length; return l < 1e-12 ? new V3(0, 0, 0) : this * (1 / l); } }
}

/// <summary>One side of a brush: its plane (looking out of the brush) and how its texture lies on it.</summary>
internal sealed class Side
{
    public V3 Normal;
    public double Dist;
    public string Texture;
    /// <summary>Texture axes in pixels per map unit, with their offset in pixels.</summary>
    public V3 U, V;
    public double OffU, OffV;

    /// <summary>The side through three points, or null if they are in one line. Every editor gives them in the same order.</summary>
    public static Side Through(V3 a, V3 b, V3 c, string texture)
    {
        var n = V3.Cross(a - b, c - b);
        if (n.Length < 1e-9) return null;
        n = n.Unit;
        return new Side { Texture = texture, Normal = n, Dist = V3.Dot(n, a) };
    }

    /// <summary>Makes the axes shorter by the texture's scale (none given: as it is).</summary>
    public void Scale(double u, double v)
    {
        U *= 1 / (Math.Abs(u) < 1e-9 ? 1 : u);
        V *= 1 / (Math.Abs(v) < 1e-9 ? 1 : v);
    }
}

internal sealed class Brush
{
    public readonly List<Side> Sides = new();
    public int Line;
}

/// <summary>One entity of a map: its keys, and the brushes it's made of (none for a point entity).</summary>
internal sealed class Entity
{
    public readonly Dictionary<string, string> Keys = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<Brush> Brushes = new();
    public int Line;

    public string Class => Text("classname");
    public string Text(string key, string or = "") => Keys.TryGetValue(key, out var v) ? v.Trim() : or;
    public bool Has(string key) => Keys.TryGetValue(key, out var v) && v.Trim().Length > 0;

    public double Num(string key, double or)
    {
        return Keys.TryGetValue(key, out var v) && Number(v, out double d) ? d : or;
    }

    /// <summary>The first <paramref name="n"/> numbers of a key ("0 64 32"), or null.</summary>
    public double[] Nums(string key, int n)
    {
        if (!Keys.TryGetValue(key, out var v)) return null;
        var parts = v.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < n) return null;
        var r = new double[n];
        for (int i = 0; i < n; i++) if (!Number(parts[i], out r[i])) return null;
        return r;
    }

    public V3 Origin { get { var o = Nums("origin", 3); return o is null ? new V3(0, 0, 0) : new V3(o[0], o[1], o[2]); } }

    internal static bool Number(string s, out double d) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d) && !double.IsInfinity(d);
}

internal sealed class MapException : Exception
{
    public MapException(string message) : base(message) { }
}

/// <summary>
/// Reads the .map files of TrenchBroom, J.A.C.K. and the other Quake editors: plain text with entities, whose brushes
/// are given as planes. Both ways of writing the texture position are read (Standard and Valve 220); numbers behind
/// them (Quake 2 and 3 surface flags) are skipped.
/// </summary>
internal sealed class MapFile
{
    public readonly List<Entity> Entities = new();
    /// <summary>What is broken in the file, and what was left out or is shown differently.</summary>
    public readonly List<string> Warnings = new(), Notes = new();

    public Entity World => Entities.Find(e => e.Class.Equals("worldspawn", StringComparison.OrdinalIgnoreCase));

    public static MapFile Load(string path)
    {
        string text = File.ReadAllText(path, Encoding.UTF8);
        return path.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase) ? Vmf.Parse(text) : Parse(text);
    }

    public static MapFile Parse(string text)
    {
        var map = new MapFile();
        new Reader(text, map).Read();
        if (map.Entities.Count == 0) throw new MapException("there is nothing in this file");
        return map;
    }

    private sealed class Reader
    {
        private readonly string _s;
        private readonly MapFile _map;
        private int _i, _line = 1;
        private string _tok;
        private bool _quoted;
        private int _tokLine;

        public Reader(string s, MapFile map) { _s = s; _map = map; }

        /// <summary>The next word, "quoted text" or bracket; false at the end of the file.</summary>
        private bool Next()
        {
            while (_i < _s.Length)
            {
                char c = _s[_i];
                if (c == '\n') { _line++; _i++; }
                else if (char.IsWhiteSpace(c) || c == '\uFEFF') _i++;
                else if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '/')
                    while (_i < _s.Length && _s[_i] != '\n') _i++;
                else break;
            }
            _tokLine = _line;
            _quoted = false;
            if (_i >= _s.Length) { _tok = null; return false; }
            if (_s[_i] == '"')
            {
                var sb = new StringBuilder();
                _i++;
                while (_i < _s.Length && _s[_i] != '"')
                {
                    if (_s[_i] == '\n') _line++;
                    if (_s[_i] == '\\' && _i + 1 < _s.Length && _s[_i + 1] is '"' or '\\') _i++;
                    sb.Append(_s[_i++]);
                }
                _i++;
                _tok = sb.ToString();
                _quoted = true;
                return true;
            }
            int from = _i;
            while (_i < _s.Length && !char.IsWhiteSpace(_s[_i])) _i++;
            _tok = _s.Substring(from, _i - from);
            return true;
        }

        private bool Is(string t) => !_quoted && _tok == t;
        private MapException Bad(string what) => new($"line {_tokLine}: {what}{(_tok is null ? ", but the file ends" : $", found '{_tok}'")}");

        private void Want(string t)
        {
            if (!Next() || !Is(t)) throw Bad($"expected '{t}'");
        }

        private double Num()
        {
            if (!Next() || !Entity.Number(_tok, out double d)) throw Bad("expected a number");
            return d;
        }

        public void Read()
        {
            while (Next())
            {
                if (!Is("{")) throw Bad("expected '{'");
                ReadEntity();
            }
        }

        private void ReadEntity()
        {
            var e = new Entity { Line = _tokLine };
            while (true)
            {
                if (!Next()) throw Bad("an entity isn't closed");
                if (Is("}")) break;
                if (Is("{")) { ReadBrush(e); continue; }
                string key = _tok;
                if (!_quoted) throw Bad("expected a key in quotes");
                if (!Next() || !_quoted) throw Bad($"the key \"{key}\" has no value");
                e.Keys[key] = _tok;
            }
            _map.Entities.Add(e);
        }

        private void ReadBrush(Entity e)
        {
            var b = new Brush { Line = _tokLine };
            if (!Next()) throw Bad("a brush isn't closed");
            while (!Is("}"))
            {
                if (Is("("))
                {
                    ReadSide(b); // leaves the next token read
                    continue;
                }
                if (_tok is null) throw Bad("a brush isn't closed");
                // Quake 3 curves and "brush primitives": skipped as a whole.
                _map.Warnings.Add($"line {b.Line}: '{_tok}' isn't supported, left out (save the map in the Valve format)");
                int depth = 0;
                while (Next())
                {
                    if (Is("{")) depth++;
                    else if (Is("}") && depth-- == 0) return;
                }
                throw Bad("a brush isn't closed");
            }
            if (b.Sides.Count >= 4) e.Brushes.Add(b);
            else _map.Warnings.Add($"line {b.Line}: a brush with only {b.Sides.Count} sides, left out");
        }

        private void ReadSide(Brush b)
        {
            int line = _tokLine;
            var p = new V3[3];
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) Want("(");
                p[i] = new V3(Num(), Num(), Num());
                Want(")");
            }
            if (!Next()) throw Bad("expected a texture name");
            var through = Side.Through(p[0], p[1], p[2], _tok.Replace('\\', '/'));
            var s = through ?? new Side(); // read to its end either way

            if (!Next()) throw Bad("expected the texture's position");
            if (Is("["))
            {
                // Valve 220: [ axis offset ] [ axis offset ] rotation scale scale. The axes are already turned.
                s.U = new V3(Num(), Num(), Num());
                s.OffU = Num();
                Want("]");
                Want("[");
                s.V = new V3(Num(), Num(), Num());
                s.OffV = Num();
                Want("]");
                Num();
                s.Scale(Num(), Num());
            }
            else
            {
                // Standard: offset offset rotation scale scale, on the axes nearest to the side's direction.
                if (!Entity.Number(_tok, out s.OffU)) throw Bad("expected a number");
                s.OffV = Num();
                double turn = Num();
                Axes(s, turn);
                s.Scale(Num(), Num());
            }

            // Surface flags and the like, up to the next side or the brush's end.
            while (Next() && !Is("(") && !Is("}") && Entity.Number(_tok, out _)) { }

            if (through is null) _map.Warnings.Add($"line {line}: a side whose three points are in one line, left out");
            else b.Sides.Add(s);
        }

        // Quake's own table: the side's direction, then the axes its texture runs along.
        private static readonly V3[] Base =
        {
            new(0, 0, 1), new(1, 0, 0), new(0, -1, 0), // floor
            new(0, 0, -1), new(1, 0, 0), new(0, -1, 0), // ceiling
            new(1, 0, 0), new(0, 1, 0), new(0, 0, -1), // west wall
            new(-1, 0, 0), new(0, 1, 0), new(0, 0, -1), // east wall
            new(0, 1, 0), new(1, 0, 0), new(0, 0, -1), // south wall
            new(0, -1, 0), new(1, 0, 0), new(0, 0, -1), // north wall
        };

        private static void Axes(Side s, double turn)
        {
            int best = 0;
            double most = 0;
            for (int i = 0; i < 6; i++)
            {
                double d = V3.Dot(s.Normal, Base[i * 3]);
                if (d > most + 1e-9) { most = d; best = i; }
            }
            V3 u = Base[best * 3 + 1], v = Base[best * 3 + 2];
            double a = turn * Math.PI / 180, sin = Math.Sin(a), cos = Math.Cos(a);
            int su = u.X != 0 ? 0 : u.Y != 0 ? 1 : 2, sv = v.X != 0 ? 0 : v.Y != 0 ? 1 : 2;
            s.U = Turn(u, su, sv, sin, cos);
            s.V = Turn(v, su, sv, sin, cos);
        }

        private static V3 Turn(V3 a, int su, int sv, double sin, double cos)
        {
            var c = new[] { a.X, a.Y, a.Z };
            double ns = cos * c[su] - sin * c[sv], nt = sin * c[su] + cos * c[sv];
            c[su] = ns;
            c[sv] = nt;
            return new V3(c[0], c[1], c[2]);
        }
    }
}
