using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>The client's requirement sheet, generated from templates. The same
/// JSON later feeds the AI reviewer.</summary>
[Serializable]
public class Brief
{
    public string title;
    public string persona;
    // Derived from the selected level, including for saves from before furniture goals.
    [System.NonSerialized] public FurnitureStats furnitureGoals;
    public int budget;
    public int maxLevels;
    public bool requireLayout; // custom briefs can make room and storey choices mandatory
    public List<RoomRequirement> requiredRooms = new List<RoomRequirement>();
    public List<LightingRequirement> lighting = new List<LightingRequirement>();
    public List<string> special = new List<string>();

    // Client evaluation (Li Ziyang). Derived from the level / workshop definition
    // every time a job is entered, never saved: old mission saves stay readable
    // and authored requirements always win over what an old save remembered.
    [System.NonSerialized] public string commissionId;
    [System.NonSerialized] public string background;
    [System.NonSerialized] public string[] styleTags;
    [System.NonSerialized] public List<RequirementSpec> requirements;

    // Building supply stock for this job (TDD 1e). All zero = an older save.
    public int wood, plaster, glass, roofTile;
    public bool HasSupplies => wood + plaster + glass + roofTile > 0;
}

[Serializable] public class RoomRequirement { public string type; public int count; }
[Serializable] public class LightingRequirement { public string room; public string facing; }

/// <summary>Procedural brief generation: random assembly from pools, difficulty
/// scales rooms/levels and tightens budget.</summary>
public static class BriefGenerator
{
    /// <summary>Budget of the first story job (difficulty 0).</summary>
    public const int FirstJobBudget = 100000;

    static readonly string[] Personas =
    {
        "The Newlywed Couple", "The Cat-Loving Illustrator", "The Retired Teachers",
        "The Remote-Work Programmer", "The Family of Four", "The Band Frontman"
    };

    static readonly string[] SpecialPool =
    {
        "Wants a sunny rooftop terrace", "Loves big windows", "Hates seeing the bedroom right from the entrance",
        "Wants an open dining area", "No staircase in the middle of the living room, please", "Wants an east-facing room for sunrise"
    };

    public static string TypeName(string type)
    {
        switch (type)
        {
            case "bedroom": return "bedroom";
            case "living": return "living room";
            case "dining": return "dining room";
            default: return type;
        }
    }

    public static string FacingName(string facing)
    {
        switch (facing)
        {
            case "south": return "south";
            case "north": return "north";
            case "east": return "east";
            case "west": return "west";
            default: return facing;
        }
    }

    public static Brief Generate(int difficulty)
    {
        int d = Mathf.Clamp(difficulty, 0, 3);
        var rng = new System.Random();
        var b = new Brief();
        b.persona = Personas[rng.Next(Personas.Length)];
        // plural personas ("The Retired Teachers") take a bare apostrophe
        b.title = b.persona + (b.persona.EndsWith("s") ? "' New Home" : "'s New Home");
        b.maxLevels = d == 0 ? 1 : (d == 3 ? 3 : 2);

        int bedrooms = d == 0 ? 1 : (d <= 2 ? 2 : 3);
        if (d == 2 && rng.Next(2) == 0) bedrooms = 3;
        b.requiredRooms.Add(new RoomRequirement { type = "bedroom", count = bedrooms });
        b.requiredRooms.Add(new RoomRequirement { type = "living", count = 1 });
        if (d >= 2 || (d == 1 && rng.Next(2) == 0))
            b.requiredRooms.Add(new RoomRequirement { type = "dining", count = 1 });

        if (d >= 1)
            b.lighting.Add(new LightingRequirement { room = "living", facing = "south" });
        if (d >= 2)
            b.lighting.Add(new LightingRequirement { room = "bedroom", facing = "east" });

        int roomsTotal = 0;
        foreach (var r in b.requiredRooms) roomsTotal += r.count;
        b.budget = d == 0
            ? FirstJobBudget // the first job is generous so new players can experiment
            : 26000 + roomsTotal * 9000 + b.maxLevels * 6000 + rng.Next(0, 6000);

        FillSupplies(b, d);

        int specials = Mathf.Min(1 + d / 2 + (d == 3 ? 1 : 0), 3);
        var pool = new List<string>(SpecialPool);
        for (int i = 0; i < specials && pool.Count > 0; i++)
        {
            int k = rng.Next(pool.Count);
            b.special.Add(pool[k]);
            pool.RemoveAt(k);
        }
        return b;
    }

    /// <summary>The tutorial level's fixed, forgiving brief: one bedroom and a
    /// living room, room for a second floor, plenty of money and supplies.</summary>
    public static Brief Tutorial()
    {
        var b = new Brief
        {
            persona = "Your First Client",
            title = "Tutorial: A Starter Home",
            budget = FirstJobBudget,
            maxLevels = 2,
        };
        b.requiredRooms.Add(new RoomRequirement { type = "bedroom", count = 1 });
        b.requiredRooms.Add(new RoomRequirement { type = "living", count = 1 });
        FillSupplies(b, 0);
        return b;
    }

    /// <summary>Supply stock for a job: generous on the first one, then scaled to
    /// the rooms and floors asked for. Also used to upgrade older saved briefs.</summary>
    public static void FillSupplies(Brief b, int difficulty)
    {
        if (difficulty <= 0)
        {
            b.wood = 200; b.plaster = 300; b.glass = 40; b.roofTile = 150;
            return;
        }
        int rooms = 0;
        foreach (var r in b.requiredRooms) rooms += r.count;
        b.wood = 60 + rooms * 25 + b.maxLevels * 25;
        b.plaster = 80 + rooms * 40 + b.maxLevels * 30;
        b.glass = 10 + rooms * 4 + b.lighting.Count * 4;
        b.roofTile = 60 + rooms * 20;
    }

    /// <summary>Template verdict in the client's voice; the AI reviewer will
    /// replace this with real commentary later.</summary>
    public static string Verdict(float pct)
    {
        if (pct >= 0.9f) return "Perfect — this is the house from my dreams! Hand over the keys!";
        if (pct >= 0.75f) return "Quite satisfied overall. A few small regrets, but I can live with them.";
        if (pct >= 0.6f) return "Livable, I suppose... but did you actually read my requirements?";
        if (pct >= 0.4f) return "This is far from what I asked for. It needs rework.";
        return "THIS is your proposal? Tear it down and start over!";
    }
}
