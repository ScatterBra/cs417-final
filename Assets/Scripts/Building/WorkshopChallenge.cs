using System;
using UnityEngine;

// The workshop owns three editable briefs. BuildingSerializer owns the matching
// workshop plot slots; neither the settings nor the results modify story saves.
[Serializable]
public class WorkshopChallenge
{
    public string roomType = "bedroom";
    public int budget = 60000, roomCount = 1, floors = 2;
    public FurnitureStats goals = new FurnitureStats(4, 4, 0, 0);

    static string Key(int slot) => "workshop.design." + slot;
    public static WorkshopChallenge Load(int slot)
    {
        string json = PlayerPrefs.GetString(Key(slot), "");
        if (json.Length > 0) return JsonUtility.FromJson<WorkshopChallenge>(json);
        return slot switch
        {
            1 => new WorkshopChallenge { budget = 80000, roomType = "living", goals = new FurnitureStats(0, 4, 8, 0) },
            2 => new WorkshopChallenge { budget = 100000, roomType = "dining", roomCount = 2, goals = new FurnitureStats(0, 0, 4, 8) },
            _ => new WorkshopChallenge()
        };
    }
    public void Save(int slot)
    {
        PlayerPrefs.SetString(Key(slot), JsonUtility.ToJson(this));
        PlayerPrefs.Save();
    }
    public Brief CreateBrief()
    {
        var brief = new Brief { title = "Your custom commission", persona = "Workshop",
            budget = budget, maxLevels = floors, requireLayout = true, furnitureGoals = goals };
        brief.requiredRooms.Add(new RoomRequirement { type = roomType, count = roomCount });
        brief.special.Add("Meet your furniture targets, keep money left and score at least 60%.");
        brief.commissionId = "workshop";
        brief.requirements = new System.Collections.Generic.List<RequirementSpec>
        {
            new RequirementSpec { id = "rooms." + RoomTypes.Normalize(roomType), kind = nameof(RuleKind.RoomCount),
                room = roomType, count = Mathf.Max(1, roomCount), mustHave = true },
        };
        BriefGenerator.FillSupplies(brief, floors - 1);
        return brief;
    }
}
