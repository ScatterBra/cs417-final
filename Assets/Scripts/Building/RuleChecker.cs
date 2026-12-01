using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

[Serializable]
public class CheckResult
{
    public string item;
    public bool pass;
    public string detail;
    public int points;
    public int maxPoints;
}

/// <summary>
/// Objective acceptance checks against the brief. Runs entirely locally; the
/// result list later rides along in the AI-review prompt so the model never has
/// to guess objective facts.
/// <para>Each <c>item</c> is phrased as the client's requirement and is the one
/// wording used everywhere: the Client Brief checklist (ticked live from these
/// results) and the Inspection Report both show it verbatim.</para>
/// </summary>
public static class RuleChecker
{
    public static List<CheckResult> Check(GridSystem grid, Brief brief, out int score, out int maxScore)
    {
        var results = new List<CheckResult>();
        void Add(string item, bool pass, string detail, int maxPts)
        {
            results.Add(new CheckResult { item = item, pass = pass, detail = detail, points = pass ? maxPts : 0, maxPoints = maxPts });
        }

        var allRooms = new List<RoomInfo>();
        for (int l = 0; l < grid.maxLevels; l++)
            allRooms.AddRange(RoomAnalyzer.AnalyzeLevel(grid, l));

        // budget (20)
        int cost = grid.ComputeTotalCost();
        Add($"Stay within ${brief.budget:N0}", cost <= brief.budget, $"spent ${cost:N0}", 20);

        // storeys (10)
        int used = 0;
        for (int l = 0; l < grid.maxLevels; l++)
            if (grid.LevelHasContent(l)) used = l + 1;
        Add(brief.maxLevels == 1 ? "A single storey" : $"At most {brief.maxLevels} floors",
            used >= 1 && used <= brief.maxLevels, used == 0 ? "nothing built yet" : $"using {used}", 10);

        // rooms (30, split across requirements)
        int reqCount = Mathf.Max(1, brief.requiredRooms.Count);
        for (int i = 0; i < brief.requiredRooms.Count; i++)
        {
            var req = brief.requiredRooms[i];
            int pts = 30 / reqCount + (i == 0 ? 30 % reqCount : 0);
            int have = allRooms.Count(r => r.inferredType == req.type);
            Add($"{req.count} {BriefGenerator.TypeName(req.type)}{(req.count > 1 ? "s" : "")}", have >= req.count, $"found {have}", pts);
        }

        // lighting (20, split)
        if (brief.lighting.Count > 0)
        {
            int lc = brief.lighting.Count;
            for (int i = 0; i < brief.lighting.Count; i++)
            {
                var lr = brief.lighting[i];
                int pts = 20 / lc + (i == 0 ? 20 % lc : 0);
                bool ok = allRooms.Any(r => r.inferredType == lr.room && r.WindowsFacing(lr.facing) > 0);
                Add($"A {BriefGenerator.FacingName(lr.facing)}-facing window in the {BriefGenerator.TypeName(lr.room)}", ok,
                    ok ? "found" : "no matching window yet", pts);
            }
        }

        // vertical circulation (10)
        bool stairsOk = true;
        string stairDetail = "single storey, no stairs needed";
        if (used > 1)
        {
            var stairLevels = new HashSet<int>(grid.EnumerateStairs().Select(s => s.level));
            for (int s = 0; s < used - 1; s++)
                if (!stairLevels.Contains(s)) stairsOk = false;
            stairDetail = stairsOk ? "all floors connected by stairs" : "some floors have no stair access";
        }
        Add("Stairs reach every floor", stairsOk, stairDetail, 10);

        // entrance door (5)
        bool hasDoor = grid.EnumerateWalls().Any(w => GridSystem.IsDoorLike(w.opening)); // doors and shoji
        Add("At least one door", hasDoor, hasDoor ? "has a door" : "not a single door in the house", 5);

        // roof (5)
        bool hasRoof = grid.RoofCount > 0;
        Add("A roof over the house", hasRoof, hasRoof ? "covered" : "still open to the sky", 5);

        score = results.Sum(r => r.points);
        maxScore = results.Sum(r => r.maxPoints);
        return results;
    }
}
