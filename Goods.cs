using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MapImporter;

/// <summary>What is in a container, in somebody's pockets or for sale, as it's written in the editor: "Medkit; 3x Beer".</summary>
internal static class Goods
{
    private const int Most = 50;
    // A space after the x (or before it, behind the name), as there are names like "9x19mm".
    private static readonly Regex Before = new(@"^(\d{1,4})\s*x\s+(.+)$", RegexOptions.IgnoreCase), After = new(@"^(.+?)\s+x\s*(\d{1,4})$", RegexOptions.IgnoreCase);

    /// <param name="known">Is there an item of this name? Then it's taken as it is, whatever it looks like.</param>
    public static List<(string Name, int Count)> Read(string text, Predicate<string> known)
    {
        var list = new List<(string, int)>();
        foreach (string part in text.Split(';'))
        {
            string name = part.Trim();
            if (name.Length == 0) continue;
            int count = 1;
            if (!known(name))
            {
                if (Before.Match(name) is { Success: true } b) (name, count) = (b.Groups[2].Value.Trim(), Number(b.Groups[1].Value));
                else if (After.Match(name) is { Success: true } a) (name, count) = (a.Groups[1].Value.Trim(), Number(a.Groups[2].Value));
            }
            if (count > 0) list.Add((name, Math.Min(count, Most)));
        }
        return list;
    }

    private static int Number(string s) => int.Parse(s, CultureInfo.InvariantCulture);
}
