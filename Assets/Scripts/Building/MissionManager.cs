using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// Mission loop state: the story levels, the current brief, submit/verdict.
/// Story mode is a fixed row of levels (a tutorial plus client jobs of rising
/// difficulty), picked from the level-select screen. Each level keeps its own
/// mission_L{n}.json, so the current contract of every level survives restarts.
/// AI review plugs in at Submit() later; for now scoring is fully local.
/// </summary>
public class MissionManager : MonoBehaviour
{
    /// <summary>One story level on the level-select screen.</summary>
    public struct LevelDef
    {
        public string name;
        public string blurb;
        public int difficulty;
        public bool tutorial;
        public FurnitureStats goals;
    }

    public static readonly LevelDef[] Levels =
    {
        new LevelDef { name = "Tutorial", blurb = "Learn the tools one by one", difficulty = 0, tutorial = true, goals = new FurnitureStats(2, 2, 0, 0) },
        new LevelDef { name = "First Client", blurb = "A small single-storey home", difficulty = 0, goals = new FurnitureStats(4, 5, 0, 0) },
        new LevelDef { name = "Growing Family", blurb = "More rooms, maybe a second floor", difficulty = 1, goals = new FurnitureStats(8, 10, 0, 0) },
        new LevelDef { name = "Sunlit Living", blurb = "Rooms that face the light", difficulty = 2, goals = new FurnitureStats(0, 8, 10, 0) },
        new LevelDef { name = "Dream House", blurb = "Three floors, tight budget", difficulty = 3, goals = new FurnitureStats(0, 0, 14, 12) },
    };

    public Brief Current { get; private set; }
    public int difficulty;
    public List<CheckResult> lastResults;
    public int lastScore;
    public int lastMaxScore;
    public bool HasResult => lastResults != null;

    GridSystem grid;
    bool passedCurrent;
    int bestScore, bestMax;
    int bestLevelXP;
    public int CareerXP { get; private set; }
    public int EarnedXP { get; private set; }
    public bool LastPassed { get; private set; }
    public const int BudgetPerXP = 100;

    public bool CanBuy(FurnitureItem item) => item != null && (!StoryActive || CareerXP >= item.unlockXP);

    [Serializable]
    class MissionSave
    {
        public int difficulty;
        public bool passedCurrent;
        public int bestLevelXP;
        public bool hasBrief;
        public Brief brief;
        public bool passedEver;
        public int bestScore, bestMax;
    }

    /// <summary>What the level-select card shows.</summary>
    public struct LevelStatus
    {
        public bool started;
        public bool passed;
        public string client;
        public int bestScore, bestMax;
    }

    public bool StoryActive { get; private set; }
    public int LevelIndex { get; private set; } = -1;
    public bool IsTutorial => StoryActive && LevelIndex >= 0 && Levels[LevelIndex].tutorial;
    public bool HasNextLevel => StoryActive && LevelIndex + 1 < Levels.Length;

    static string SavePathFor(int level) => Path.Combine(Application.persistentDataPath, $"mission_L{level}.json");
    static string LegacySavePath => Path.Combine(Application.persistentDataPath, "mission.json");

    /// <summary>Level 1 inherits the single save the game had before levels existed.</summary>
    static string ExistingSavePath(int level)
    {
        string p = SavePathFor(level);
        if (File.Exists(p)) return p;
        return level == 1 && File.Exists(LegacySavePath) ? LegacySavePath : null;
    }

    static MissionSave ReadSave(int level)
    {
        string p = ExistingSavePath(level);
        if (p == null) return null;
        try { return JsonUtility.FromJson<MissionSave>(File.ReadAllText(p)); }
        catch (Exception) { return null; }
    }

    public static LevelStatus PeekLevel(int level)
    {
        var s = ReadSave(level);
        if (s == null) return default;
        return new LevelStatus
        {
            started = s.hasBrief,
            passed = s.passedEver || s.passedCurrent,
            client = s.hasBrief && s.brief != null ? s.brief.persona : null,
            bestScore = s.bestScore,
            bestMax = s.bestMax,
        };
    }

    void Start()
    {
        grid = FindFirstObjectByType<GridSystem>();
        // Briefs only exist in story mode; BeginSession / BeginLevel decide.
    }

    /// <summary>Free mode (story = false) runs without missions or budget.
    /// Story without a level picks level 1, for callers from before levels existed.</summary>
    public void BeginSession(bool story)
    {
        if (story) { BeginLevel(1); return; }
        StoryActive = false;
        LevelIndex = -1;
        Current = null;
        lastResults = null;
    }

    /// <summary>Enter a story level: restore its saved contract or create one.</summary>
    public void BeginLevel(int level)
    {
        StoryActive = true;
        LevelIndex = Mathf.Clamp(level, 0, Levels.Length - 1);
        difficulty = Levels[LevelIndex].difficulty;
        Current = null;
        lastResults = null;
        passedCurrent = false;
        bestScore = bestMax = 0;
        LastPassed = false;
        EarnedXP = 0;
        CareerXP = 0;
        bestLevelXP = 0;
        for (int i = 0; i < Levels.Length; i++)
            if (i != LevelIndex) CareerXP += ReadSave(i)?.bestLevelXP ?? 0;

        var s = ReadSave(LevelIndex);
        if (s != null)
        {
            passedCurrent = s.passedCurrent || s.passedEver;
            bestLevelXP = s.bestLevelXP;
            CareerXP += bestLevelXP;
            bestScore = s.bestScore;
            bestMax = s.bestMax;
            if (s.hasBrief) Current = s.brief;
            if (Current != null)
            {
                Current.furnitureGoals = Levels[LevelIndex].goals;
                // first jobs saved before the budget raise get the current first-job budget
                if (difficulty == 0 && Current.budget < BriefGenerator.FirstJobBudget)
                    Current.budget = BriefGenerator.FirstJobBudget;
                // briefs saved before building supplies existed get their stock now
                if (!Current.HasSupplies) BriefGenerator.FillSupplies(Current, difficulty);
            }
        }
        if (Current == null) NewBrief();
        else { Persist(); NotifyBackdrop(); }
    }

    /// <summary>A fresh contract for the current level (same difficulty).</summary>
    public void NewBrief()
    {
        Current = Levels[Mathf.Max(LevelIndex, 0)].tutorial
            ? BriefGenerator.Tutorial()
            : BriefGenerator.Generate(difficulty);
        Current.furnitureGoals = Levels[Mathf.Max(0, LevelIndex)].goals;
        lastResults = null;
        Persist();
        NotifyBackdrop();
    }

    // Each contract gets its own procedural city around the plot.
    void NotifyBackdrop()
    {
        var cb = FindFirstObjectByType<CityBackdrop>();
        if (cb != null) cb.GenerateForBrief(Current);
    }

    public void Submit()
    {
        if (grid == null || Current == null) return;
        lastResults = RuleChecker.Check(grid, Current, out lastScore, out lastMaxScore);
        LastPassed = lastMaxScore > 0 && lastScore >= lastMaxScore * 0.6f
            && !lastResults.Exists(r => r.required && !r.pass);
        passedCurrent |= LastPassed;
        EarnedXP = 0;
        if (LastPassed)
        {
            int remaining = Current.budget - grid.ComputeTotalCost();
            int reward = Mathf.CeilToInt(remaining / (float)BudgetPerXP);
            EarnedXP = Mathf.Max(0, reward - bestLevelXP);
            bestLevelXP += EarnedXP;
            CareerXP += EarnedXP;
        }
        if (lastMaxScore > 0 && (bestMax == 0 || (float)lastScore / lastMaxScore > (float)bestScore / bestMax))
        {
            bestScore = lastScore;
            bestMax = lastMaxScore;
        }
        Persist();
    }

    public string VerdictText()
    {
        if (!HasResult) return "";
        if (!LastPassed)
        {
            var missing = lastResults.Find(r => r.required && !r.pass);
            return missing != null ? missing.item + " (" + missing.detail + ")" : "Reach 60% on the house inspection.";
        }
        float pct = lastMaxScore > 0 ? (float)lastScore / lastMaxScore : 0f;
        return $"+{EarnedXP} XP / {CareerXP} total. " + BriefGenerator.Verdict(pct);
    }

    void Persist()
    {
        if (!StoryActive || LevelIndex < 0) return;
        var s = new MissionSave
        {
            difficulty = difficulty, passedCurrent = passedCurrent, passedEver = passedCurrent,
            bestLevelXP = bestLevelXP, hasBrief = Current != null, brief = Current, bestScore = bestScore, bestMax = bestMax,
        };
        File.WriteAllText(SavePathFor(LevelIndex), JsonUtility.ToJson(s, true));
    }
}
