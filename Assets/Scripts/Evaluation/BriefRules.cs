using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Turns a Brief into the ordered requirement list the evaluator runs.
/// Authored requirements (StoryCommissions.json / workshop) come first; the
/// rules every house must meet (entrance, reachable rooms, stairs, roof,
/// storey limit, furnishing targets, budget) are appended unless the brief
/// already lists them. Briefs without structured requirements (older saves,
/// the procedural generator) are converted from their legacy fields.
/// All player-facing wording is generated here, in one place.
/// </summary>
public static class BriefRules
{
    public static List<RequirementSpec> Resolve(Brief brief)
    {
        var list = new List<RequirementSpec>();
        if (brief == null) return list;
        if (brief.requirements != null && brief.requirements.Count > 0)
            foreach (var r in brief.requirements) list.Add(r.Clone());
        else
            AddLegacy(brief, list);

        bool Has(RuleKind k) => list.Exists(s => s.Kind == k);
        bool single = Has(RuleKind.NoStairs);
        if (!Has(RuleKind.Entrance)) list.Add(Spec("house.entrance", RuleKind.Entrance));
        if (!Has(RuleKind.Reachable)) list.Add(Spec("house.reach", RuleKind.Reachable));
        if (!single && !Has(RuleKind.StairsConnect)) list.Add(Spec("house.stairs", RuleKind.StairsConnect));
        if (!Has(RuleKind.RoofCoverage)) list.Add(Spec("house.roof", RuleKind.RoofCoverage));
        if (!single && !Has(RuleKind.MaxFloors) && brief.maxLevels > 0)
            list.Add(new RequirementSpec { id = "house.floors", kind = nameof(RuleKind.MaxFloors), count = brief.maxLevels, mustHave = true });
        var g = brief.furnitureGoals;
        void Goal(string stat, int target)
        {
            if (target <= 0 || list.Exists(s => s.Kind == RuleKind.Furnishing && s.attribute == stat)) return;
            list.Add(new RequirementSpec { id = "furnish." + stat, kind = nameof(RuleKind.Furnishing), attribute = stat, value = target, mustHave = true });
        }
        Goal("comfort", g.comfort);
        Goal("utility", g.utility);
        Goal("design", g.design);
        Goal("trendiness", g.trendiness);
        if (!Has(RuleKind.Budget)) list.Add(Spec("house.budget", RuleKind.Budget));

        foreach (var s in list)
        {
            if (s.weight <= 0f) s.weight = 1f;
            if (s.count <= 0 && s.Kind != RuleKind.MaxFloors) s.count = 1;
            s.room = string.IsNullOrEmpty(s.room) ? s.room : RoomTypes.Normalize(s.room);
            s.otherRoom = string.IsNullOrEmpty(s.otherRoom) ? s.otherRoom : RoomTypes.Normalize(s.otherRoom);
            if (s.rooms != null) for (int i = 0; i < s.rooms.Count; i++) s.rooms[i] = RoomTypes.Normalize(s.rooms[i]);
            if (string.IsNullOrEmpty(s.id)) s.id = s.kind + "." + s.room + "." + s.attribute;
        }
        return list;
    }

    static RequirementSpec Spec(string id, RuleKind k) => new RequirementSpec { id = id, kind = k.ToString(), mustHave = true };

    /// <summary>Older briefs: room counts become must-haves (a client without the
    /// rooms they asked for is not satisfied), light wishes stay preferences.</summary>
    static void AddLegacy(Brief brief, List<RequirementSpec> list)
    {
        foreach (var r in brief.requiredRooms)
            list.Add(new RequirementSpec { id = "rooms." + RoomTypes.Normalize(r.type), kind = nameof(RuleKind.RoomCount),
                room = r.type, count = Mathf.Max(1, r.count), mustHave = true });
        foreach (var l in brief.lighting)
            list.Add(new RequirementSpec { id = "light." + RoomTypes.Normalize(l.room) + "." + l.facing, kind = nameof(RuleKind.Daylight),
                room = l.room, facing = l.facing, mustHave = false });
    }

    // ---- wording -------------------------------------------------------------------

    public static string StatName(string stat)
    {
        switch (stat)
        {
            case "comfort": return "Comfort";
            case "utility": return "Utility";
            case "design": return "Design";
            case "trendiness": return "Trendiness";
            default: return stat;
        }
    }

    public static string AttributeName(string a)
    {
        switch ((a ?? "").ToLowerInvariant())
        {
            case "area": return "Area";
            case "comfort": return "Comfort";
            case "brightness": return "Brightness";
            case "privacy": return "Privacy";
            case "function": return "Function";
            case "accessibility": return "Accessibility";
            case "noise": return "Noise";
            case "style": return "Style match";
            default: return a;
        }
    }

    public static string Label(RequirementSpec s, Brief brief)
    {
        if (!string.IsNullOrEmpty(s.text)) return s.text;
        string room = RoomTypes.Name(s.room);
        switch (s.Kind)
        {
            case RuleKind.RoomCount: return (s.count > 1 ? s.count + " " + PluralOf(s.room) : "A " + room.ToLowerInvariant())
                                            + (s.value > 0 ? $" of at least {s.value:0} m²" : "");
            case RuleKind.MinArea: return $"{room} of at least {s.value:0} m²";
            case RuleKind.Daylight:
                string f = string.IsNullOrEmpty(s.facing) || s.facing == "any" ? "an outside" : s.facing + "-facing";
                return (s.scope == "each" ? "Every " + room.ToLowerInvariant() : "The " + room.ToLowerInvariant()) + " has " + f + " window";
            case RuleKind.Connected:
                string other = RoomTypes.Name(s.otherRoom).ToLowerInvariant();
                switch (s.connection)
                {
                    case "door": return $"{room} opens onto the {other} through a door";
                    case "open": return $"{room} and {other} in one open space";
                    case "shared": return $"{room} next to the {other}";
                    default: return $"{room} connects to the {other} (door or open plan)";
                }
            case RuleKind.Reachable: return "Every requested room can be walked to from the front door";
            case RuleKind.Entrance: return "A front door you can walk through from the street";
            case RuleKind.StairsConnect: return "Stairs reach every floor you build";
            case RuleKind.GroundFloorAccess:
                var names = (s.rooms ?? new List<string>()).ConvertAll(r => RoomTypes.Name(r).ToLowerInvariant());
                return "A " + string.Join(" and a ", names) + " on the ground floor, no stairs needed";
            case RuleKind.NoStairs: return "Everything on one level, no stairs";
            case RuleKind.MaxFloors: return s.count <= 1 ? "A single storey" : $"At most {s.count} floors";
            case RuleKind.Budget: return brief != null ? $"Money left from the ${brief.budget:N0} budget" : "Money left from the budget";
            case RuleKind.RoofCoverage: return "A roof (or floor) over every room";
            case RuleKind.Furnishing: return $"{StatName(s.attribute)} {s.value:0} from furniture inside finished rooms";
            case RuleKind.RoomAttribute:
                return string.Equals(s.attribute, "noise", System.StringComparison.OrdinalIgnoreCase)
                    ? $"A quiet {room.ToLowerInvariant()} (noise {s.value:0} or less)"
                    : $"{room} {AttributeName(s.attribute).ToLowerInvariant()} {s.value:0}+";
            case RuleKind.StyleMatch: return $"Style match {s.value:0}%+";
        }
        return s.kind;
    }

    static string PluralOf(string room) => RoomTypes.Get(room)?.plural ?? room;
}
