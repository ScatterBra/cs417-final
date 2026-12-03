using System;
using System.Collections.Generic;
using UnityEngine;

// Client Briefs & Evaluation (owner: Li Ziyang).
// Data model shared by the live checklist, the submission, the client tour and
// the career payout. Everything here is plain data: the evaluator fills it, the
// UI / NPC / MissionManager only read it.

/// <summary>Which rule a requirement runs. Stored by name in JSON (StoryCommissions).</summary>
public enum RuleKind
{
    RoomCount,          // at least `count` habitable rooms serving `room` (optionally each >= `value` m²)
    MinArea,            // at least `count` rooms of `room` with area >= `value` m²
    Daylight,           // `room` has an exterior window facing `facing` ("any" allowed); scope any/each
    Connected,          // `room` and `otherRoom` connected by `connection` (door / open / doorOrOpen / shared)
    Reachable,          // every required room reachable on foot from the entrance
    Entrance,           // a usable front door on the ground floor
    StairsConnect,      // every storey in use reachable through a usable staircase
    GroundFloorAccess,  // `rooms` exist on the ground floor and are reachable without stairs
    NoStairs,           // single storey, no staircase at all
    MaxFloors,          // storeys in use <= `count`
    Budget,             // cost strictly below the budget (money left over)
    RoofCoverage,       // every habitable room has a roof or a floor above it
    Furnishing,         // furniture stat total (`attribute`) inside habitable rooms >= `value`
    RoomAttribute,      // a room of `room` with `attribute` >= `value` (or <= for Noise)
    StyleMatch,         // average Style Match of habitable rooms >= `value`
}

/// <summary>One line of a client brief, authored in StoryCommissions.json or
/// generated for workshop / legacy briefs. The id is stable across versions.</summary>
[Serializable]
public class RequirementSpec
{
    public string id;
    public string kind;          // RuleKind name
    public string room;          // room type id (bedroom, kitchen, ...)
    public string otherRoom;
    public int count = 1;
    public float value;
    public string facing;        // north/south/east/west/any
    public string scope;         // any (default) / each
    public string attribute;     // room attribute or furnishing stat
    public string connection;    // door / open / doorOrOpen / shared
    public List<string> rooms = new List<string>();
    public bool mustHave = true;
    public float weight = 1f;
    public string text;          // optional client wording; generated when empty

    public RuleKind Kind => Enum.TryParse(kind, true, out RuleKind k) ? k : RuleKind.RoomCount;

    public RequirementSpec Clone()
    {
        var c = (RequirementSpec)MemberwiseClone();
        c.rooms = rooms != null ? new List<string>(rooms) : new List<string>();
        return c;
    }
}

public enum RequirementCategory { MustHave, Preference }

/// <summary>Where a requirement (or a problem) can be looked at in the world.</summary>
[Serializable]
public struct EvalFocus
{
    public bool valid;
    public int level;
    public Vector2Int cell;
    public int roomId;           // -1 = not a room
    public string label;         // "Bedroom, floor 2"

    public static EvalFocus None => new EvalFocus { valid = false, roomId = -1 };

    public static EvalFocus At(int level, Vector2Int cell, int roomId, string label) =>
        new EvalFocus { valid = true, level = level, cell = cell, roomId = roomId, label = label };
}

[Serializable]
public class RequirementResult
{
    public string id;
    public RuleKind kind;
    public RequirementCategory category;
    public string label;         // client-facing requirement line
    public bool pass;
    public float fraction;       // 0..1 partial credit (satisfaction)
    public string actual;        // "1 bedroom", "7.0 m²"
    public string target;        // "2 bedrooms", "9 m²"
    public string progress;      // short "1/2"
    public string reason;        // why it fails (empty when passing)
    public string fix;           // how to fix it
    public float weight = 1f;
    public EvalFocus focus = EvalFocus.None;
    public List<EvalFocus> problems = new List<EvalFocus>(); // every place that needs attention

    public bool MustHave => category == RequirementCategory.MustHave;
}

/// <summary>The eight room attributes (TDD). Area is in m², the rest 0..100;
/// Noise is the only "lower is better" value.</summary>
[Serializable]
public struct RoomAttributes
{
    public float area;
    public float comfort;
    public float brightness;
    public float privacy;
    public float function;
    public float accessibility;
    public float noise;
    public float style;          // -1 = client has no style preference
    // raw inputs, shown in the inspector card so every number can be explained
    public int comfortRaw;
    public int comfortPairBonus;
    public int exteriorWindows, interiorWindows, lamps, skylights;

    public float QualityIndex(bool includeStyle)
    {
        float sum = comfort + brightness + privacy + function + accessibility + (100f - noise);
        int n = 6;
        if (includeStyle && style >= 0f) { sum += style; n++; }
        return sum / n;
    }
}

public enum RoomRank { None = 0, D = 1, C = 2, B = 3, A = 4, S = 5 }

[Serializable]
public class RoomReport
{
    public int id;
    public int level;
    public string type;          // primary type id ("" = untyped room)
    public List<string> serves = new List<string>(); // all types it counts as (open plan)
    public string label;         // "Kitchen + Dining"
    public float area;
    public bool habitable;
    public bool reachable;
    public bool covered;
    public RoomAttributes attributes;
    public Vector2Int heart;     // display/interaction cell
    public List<string> issues = new List<string>();
}

/// <summary>One evaluation of one building against one brief. Live previews
/// produce a fresh one whenever the plot changes; Submit freezes one and every
/// later reader (report, client tour, payout) uses that same object.</summary>
[Serializable]
public class CommissionResult
{
    public const int RulesVersion = 2;

    public string commissionId;
    public int rulesVersion = RulesVersion;
    public int buildingHash;
    public string title;
    public List<RequirementResult> requirements = new List<RequirementResult>();
    public List<RoomReport> rooms = new List<RoomReport>();
    public int score;            // 0..100 (== round(satisfaction))
    public int maxScore = 100;
    public float satisfaction;   // 0..100
    public int stars;            // 0..3
    public RoomRank rank;        // None when a must-have failed
    public bool passed;
    public int mustMet, mustTotal, prefMet, prefTotal;
    public int cost, budget;
    public bool frozen;
    // satisfaction breakdown (component -> points earned / weight), for the report
    public List<ScoreLine> breakdown = new List<ScoreLine>();

    public int RequirementsMet => mustMet + prefMet;
    public int RequirementsTotal => mustTotal + prefTotal;

    public RequirementResult FirstFailedMustHave()
    {
        foreach (var r in requirements) if (r.MustHave && !r.pass) return r;
        return null;
    }

    public string RankText => rank == RoomRank.None ? "-" : rank.ToString();
}

[Serializable]
public struct ScoreLine
{
    public string name;
    public float earned;         // points out of 100 after normalisation
    public float max;
}
