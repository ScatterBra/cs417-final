using System;
using System.Collections.Generic;
using UnityEngine;

// Case coordinates use the top-left corner of a sample. A bench position is a
// physical tray slot, kept even across closing the case or reloading the plot.
[Serializable]
public sealed class InteriorSampleCase
{
    public const int Columns = 5, Rows = 3, BenchSlots = 10, Supplies = 5;
    public readonly struct Pattern
    {
        public readonly string name;
        public readonly Vector2Int size;
        public readonly Color color;
        public readonly int first, second;
        public Pattern(string name, int width, int height, string hex, int first = -1, int second = -1)
        {
            this.name = name;
            size = new Vector2Int(width, height);
            ColorUtility.TryParseHtmlString("#" + hex, out color);
            this.first = first;
            this.second = second;
        }
    }

    // Output IDs also index the serialized furniture finishes after Teal.
    public static readonly Pattern[] Patterns =
    {
        new("Flax", 1, 2, "D8C79A"), new("Cork", 2, 1, "B97946"), new("Indigo", 1, 1, "435898"),
        new("Clay", 1, 1, "BE6249"), new("Wax", 1, 1, "EAC962"),
        new("Linen", 2, 1, "EFE2BD", 0, 4), new("Denim", 1, 2, "426695", 0, 2),
        new("Terracotta", 1, 1, "CC694B", 3, 4), new("Saddle", 2, 1, "92613B", 1, 4),
        new("Mulberry", 1, 1, "995276", 2, 3), new("Oat", 2, 2, "C8AC82", 0, 1),
        new("Rosewood", 2, 1, "8B5350", 1, 3), new("Slate", 1, 2, "677892", 1, 2)
    };

    [Serializable]
    public sealed class Sample
    {
        public int kind, x, y, bench;
        public bool Packed => bench < 0;
    }
    public List<Sample> samples = new();
    public int pinnedKind = -1;

    public int Count(int kind) => samples.FindAll(s => s.Packed && s.kind == kind).Count;
    public Sample OnBench(int index) => samples.Find(s => s.bench == index);
    public Sample At(int x, int y) => samples.Find(s => s.Packed && Covers(s, x, y));

    static bool Covers(Sample s, int x, int y)
    {
        var size = Patterns[s.kind].size;
        return x >= s.x && x < s.x + size.x && y >= s.y && y < s.y + size.y;
    }

    bool Fits(int kind, int x, int y, Sample ignore = null, Sample other = null)
    {
        var size = Patterns[kind].size;
        if (x < 0 || y < 0 || x + size.x > Columns || y + size.y > Rows) return false;
        for (int sy = y; sy < y + size.y; sy++)
            for (int sx = x; sx < x + size.x; sx++)
            {
                var held = At(sx, sy);
                if (held != null && held != ignore && held != other) return false;
            }
        return true;
    }

    bool FirstSpace(int kind, out int x, out int y, Sample ignore = null, Sample other = null)
    {
        for (y = 0; y < Rows; y++)
            for (x = 0; x < Columns; x++)
                if (Fits(kind, x, y, ignore, other)) return true;
        x = y = -1;
        return false;
    }

    public bool Place(Sample sample, int x, int y)
    {
        if (!samples.Contains(sample) || !Fits(sample.kind, x, y, sample)) return false;
        sample.x = x;
        sample.y = y;
        sample.bench = -1;
        return true;
    }

    public bool Pack(Sample sample) => sample != null && FirstSpace(sample.kind, out int x, out int y) && Place(sample, x, y);

    public bool ReturnToBench(Sample sample)
    {
        if (sample == null || !sample.Packed || !samples.Contains(sample)) return false;
        for (int i = 0; i < BenchSlots; i++)
            if (OnBench(i) == null) { sample.bench = i; return true; }
        return false;
    }

    public void ResetToInitialSupplies()
    {
        samples.Clear();
        pinnedKind = -1;
        Restock();
    }

    public void Restock()
    {
        for (int kind = 0; kind < Supplies; kind++)
        {
            if (samples.Exists(s => !s.Packed && s.kind == kind)) continue;
            for (int slot = 0; slot < BenchSlots; slot++)
                if (OnBench(slot) == null)
                {
                    samples.Add(new Sample { kind = kind, bench = slot });
                    break;
                }
        }
    }

    public bool Craft(int kind, out Sample output, out string message)
    {
        output = null;
        if (kind < Supplies || kind >= Patterns.Length) { message = "Choose a finish pattern."; return false; }
        var pattern = Patterns[kind];
        var a = samples.Find(s => s.Packed && s.kind == pattern.first);
        var b = samples.Find(s => s.Packed && s.kind == pattern.second);
        if (a == null || b == null) { message = "Pack " + Patterns[pattern.first].name + " and " + Patterns[pattern.second].name + " first."; return false; }
        if (!FirstSpace(kind, out int x, out int y, a, b)) { message = "Make room for the finished swatch."; return false; }
        samples.Remove(a);
        samples.Remove(b);
        output = new Sample { kind = kind, x = x, y = y, bench = -1 };
        samples.Add(output);
        message = pattern.name + " crafted. Select a furniture piece to try the swatch.";
        return true;
    }

    public bool Valid()
    {
        if (samples == null || samples.Count > Columns * Rows + BenchSlots) return false;
        var occupied = new HashSet<Vector2Int>();
        var tray = new HashSet<int>();
        foreach (var s in samples)
        {
            if (s == null || s.kind < 0 || s.kind >= Patterns.Length || s.bench < -1 || s.bench >= BenchSlots) return false;
            if (!s.Packed) { if (!tray.Add(s.bench)) return false; continue; }
            var size = Patterns[s.kind].size;
            if (s.x < 0 || s.y < 0 || s.x > Columns - size.x || s.y > Rows - size.y) return false;
            for (int y = s.y; y < s.y + size.y; y++)
                for (int x = s.x; x < s.x + size.x; x++)
                    if (!occupied.Add(new Vector2Int(x, y))) return false;
        }
        return true;
    }
}
