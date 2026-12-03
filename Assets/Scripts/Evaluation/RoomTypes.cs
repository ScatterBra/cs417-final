using System;
using System.Collections.Generic;

/// <summary>
/// The eight TDD room types and what makes a room count as one.
/// <para>A room serves a type when its owned furniture covers the type's core
/// set. Private types (bathroom, nursery, bedroom, study) are exclusive: the
/// highest-priority one wins and the room serves only that. Social types
/// (kitchen, tea room, dining, living) may share one open-plan space: the room
/// serves every social type whose core set is present and is labelled
/// "Kitchen + Dining". This keeps open plans explainable without letting one
/// bedroom also count as a living room.</para>
/// <para>Function tags come from FurnitureItem.functionTags; catalog assets
/// without tags fall back to the table in <see cref="LegacyTags"/>.</para>
/// </summary>
public static class RoomTypes
{
    public struct Need
    {
        public string tag;     // furniture tag, or @window / @shoji / @lamp for room facts
        public int count;
        public string label;   // "a bed", "2 chairs"
        public Need(string tag, int count, string label) { this.tag = tag; this.count = count; this.label = label; }
    }

    public class Def
    {
        public string id;
        public string name;     // "Bedroom"
        public string plural;   // "bedrooms"
        public bool isPrivate;
        public int priority;    // higher wins
        public bool quiet;      // noise matters (bedroom / study / nursery)
        public Need[] core;
        public Need[] extras;
    }

    public static readonly Def[] All =
    {
        new Def { id = "bathroom", name = "Bathroom", plural = "bathrooms", isPrivate = true, priority = 8,
            core = new[] { new Need("toilet", 1, "a toilet"), new Need("bathe", 1, "a bathtub") },
            extras = new[] { new Need("@window", 1, "a window for fresh air"), new Need("light", 1, "a lamp") } },
        new Def { id = "kitchen", name = "Kitchen", plural = "kitchens", priority = 7,
            core = new[] { new Need("cook", 1, "a stove counter"), new Need("cold-storage", 1, "a fridge") },
            extras = new[] { new Need("@window", 1, "a window"), new Need("light", 1, "a lamp"), new Need("storage", 1, "storage") } },
        new Def { id = "nursery", name = "Nursery", plural = "nurseries", isPrivate = true, priority = 6, quiet = true,
            core = new[] { new Need("crib", 1, "a crib") },
            extras = new[] { new Need("storage", 1, "storage"), new Need("light", 1, "a lamp"), new Need("@window", 1, "a window") } },
        new Def { id = "bedroom", name = "Bedroom", plural = "bedrooms", isPrivate = true, priority = 5, quiet = true,
            core = new[] { new Need("sleep", 1, "a bed") },
            extras = new[] { new Need("storage", 1, "a wardrobe"), new Need("light", 1, "a lamp"), new Need("@window", 1, "a window") } },
        new Def { id = "study", name = "Study", plural = "studies", isPrivate = true, priority = 4, quiet = true,
            core = new[] { new Need("desk", 1, "a desk"), new Need("chair", 1, "a chair") },
            extras = new[] { new Need("books", 1, "a bookshelf"), new Need("light", 1, "a lamp"), new Need("@window", 1, "a window") } },
        new Def { id = "tea", name = "Tea Room", plural = "tea rooms", priority = 3,
            core = new[] { new Need("tea-table", 1, "a tea table"), new Need("floor-seat", 2, "2 floor cushions") },
            extras = new[] { new Need("@shoji", 1, "a shoji door"), new Need("display", 1, "a display piece"), new Need("@window", 1, "a window") } },
        new Def { id = "dining", name = "Dining Room", plural = "dining rooms", priority = 2,
            core = new[] { new Need("table", 1, "a table"), new Need("chair", 2, "2 chairs") },
            extras = new[] { new Need("chair", 4, "4 chairs"), new Need("light", 1, "a lamp"), new Need("@window", 1, "a window") } },
        new Def { id = "living", name = "Living Room", plural = "living rooms", priority = 1,
            core = new[] { new Need("lounge", 1, "a sofa or bench") },
            extras = new[] { new Need("table", 1, "a table"), new Need("light", 1, "a lamp"), new Need("@window", 1, "a window") } },
    };

    static Dictionary<string, Def> byId;

    public static Def Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (byId == null)
        {
            byId = new Dictionary<string, Def>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in All) byId[d.id] = d;
            byId["living room"] = byId["living"];
            byId["dining room"] = byId["dining"];
            byId["tea room"] = byId["tea"];
        }
        return byId.TryGetValue(id.Trim(), out var def) ? def : null;
    }

    /// <summary>Canonical id ("Living Room" / "living room" → "living").</summary>
    public static string Normalize(string id) => Get(id)?.id ?? (id ?? "").Trim().ToLowerInvariant();

    public static string Name(string id) => Get(id)?.name ?? (string.IsNullOrEmpty(id) ? "Room" : id);

    public static string Count(string id, int n)
    {
        var d = Get(id);
        if (d == null) return n + " " + id;
        return n + " " + (n == 1 ? d.name.ToLowerInvariant() : d.plural);
    }

    // ---- furniture tags --------------------------------------------------------------

    /// <summary>Tags for catalog assets authored before functionTags existed.</summary>
    static readonly Dictionary<string, string[]> LegacyTags = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        { "Bed", new[] { "sleep" } },
        { "Wardrobe", new[] { "storage" } },
        { "Sofa", new[] { "lounge", "seat" } },
        { "ReadingBench", new[] { "lounge", "seat", "read" } },
        { "Table", new[] { "table" } },
        { "Chair", new[] { "chair", "seat" } },
        { "Lamp", new[] { "light" } },
        { "DisplayPlinth", new[] { "display" } },
    };

    static readonly Dictionary<string, string[]> LegacyStyles = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        { "Bed", new[] { "natural" } },
        { "Wardrobe", new[] { "natural" } },
        { "Sofa", new[] { "cozy" } },
        { "ReadingBench", new[] { "natural", "cozy" } },
        { "Table", new[] { "natural" } },
        { "Chair", new[] { "natural" } },
        { "Lamp", new[] { "modern" } },
        { "DisplayPlinth", new[] { "modern" } },
    };

    /// <summary>Surface styles (floor / wall / door asset names) and the client
    /// style they read as.</summary>
    static readonly Dictionary<string, string> SurfaceStyleTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "Wood", "natural" }, { "Terracotta", "natural" }, { "WoodPanel", "natural" },
        { "Tile", "modern" }, { "Stone", "modern" }, { "Concrete", "modern" }, { "White", "modern" },
        { "Carpet", "cozy" }, { "Brick", "cozy" },
    };

    static readonly string[] None = new string[0];

    public static string[] FunctionTags(FurnitureItem item)
    {
        if (item == null) return None;
        if (item.functionTags != null && item.functionTags.Length > 0) return item.functionTags;
        return LegacyTags.TryGetValue(item.name, out var t) ? t : None;
    }

    public static string[] StyleTags(FurnitureItem item)
    {
        if (item == null) return None;
        if (item.styleTags != null && item.styleTags.Length > 0) return item.styleTags;
        return LegacyStyles.TryGetValue(item.name, out var t) ? t : None;
    }

    public static string SurfaceStyleTag(string styleName) =>
        !string.IsNullOrEmpty(styleName) && SurfaceStyleTags.TryGetValue(styleName, out var t) ? t : null;

    public static bool HasTag(string[] tags, string tag)
    {
        foreach (var t in tags) if (string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Compatible furniture pairs (same table and range as the decoration
    /// module's FurnitureComfort, so Inspect and the evaluation agree).</summary>
    public static readonly (string a, string b)[] ComfortPairs =
    {
        ("Sofa", "Lamp"), ("Table", "Chair"), ("Bed", "Wardrobe"),
        ("ReadingBench", "Lamp"), ("Sofa", "Table"), ("Bed", "Lamp"),
    };

    public static bool IsPair(string x, string y)
    {
        foreach (var (a, b) in ComfortPairs)
            if ((string.Equals(x, a, StringComparison.OrdinalIgnoreCase) && string.Equals(y, b, StringComparison.OrdinalIgnoreCase))
                || (string.Equals(x, b, StringComparison.OrdinalIgnoreCase) && string.Equals(y, a, StringComparison.OrdinalIgnoreCase)))
                return true;
        return false;
    }

    /// <summary>Noise a room of this type makes (config-driven).</summary>
    public static float NoiseSource(string id, EvaluationConfig cfg)
    {
        switch (id)
        {
            case "kitchen": return cfg.noiseKitchen;
            case "living": return cfg.noiseLiving;
            case "dining": return cfg.noiseDining;
            case "nursery": return cfg.noiseNursery;
            default: return 0f;
        }
    }
}
