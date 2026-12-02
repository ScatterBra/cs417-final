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
    [Serializable]
    public struct LevelDef
    {
        public string name;
        public string blurb;
        public int difficulty, budget;
        public string client;
        public bool tutorial;
        public FurnitureStats goals;
    }

    [Serializable] class Catalog { public LevelDef[] levels; }
    static LevelDef[] storyLevels;
    // Array positions are persistent plot/save IDs. Append commissions to preserve old saves.
    public static LevelDef[] Levels => storyLevels ??= JsonUtility.FromJson<Catalog>(
        Resources.Load<TextAsset>("StoryCommissions").text).levels;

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

    public bool IsWorkshop { get; private set; }
    public bool HasBrief => StoryActive || IsWorkshop;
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

    public static int SavedCareerXP()
    {
        int total = 0;
        for (int i = 0; i < Levels.Length; i++) total += ReadSave(i)?.bestLevelXP ?? 0;
        return total;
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
        IsWorkshop = false;
        StoryActive = false;
        LevelIndex = -1;
        Current = null;
        lastResults = null;
    }

    /// <summary>Enter a story level: restore its saved contract or create one.</summary>
    public void BeginLevel(int level)
    {
        IsWorkshop = false;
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
        var level = Levels[Mathf.Max(0, LevelIndex)];
        Current.furnitureGoals = level.goals;
        if (!string.IsNullOrEmpty(level.client))
        {
            Current.persona = level.client;
            Current.title = level.name + " / " + level.client;
            Current.special = new List<string> { level.blurb };
        }
        if (level.budget > 0) Current.budget = level.budget;
        lastResults = null;
        Persist();
        NotifyBackdrop();
    }

    public void BeginWorkshop(WorkshopChallenge challenge)
    {
        BeginSession(false);
        IsWorkshop = true;
        Current = challenge.CreateBrief();
        LastPassed = false;
        EarnedXP = 0;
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
        NewTrophies = 0;
        if (grid == null || Current == null) return;
        lastResults = RuleChecker.Check(grid, Current, out lastScore, out lastMaxScore);
        LastPassed = lastMaxScore > 0 && lastScore >= lastMaxScore * 0.6f
            && !lastResults.Exists(r => r.required && !r.pass);
        passedCurrent |= LastPassed;
        EarnedXP = 0;
        if (LastPassed && StoryActive)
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
        if (StoryActive && LastPassed) RecordTrophies();
    }

    public string VerdictText()
    {
        if (!HasResult) return "";
        if (!LastPassed)
        {
            var missing = lastResults.Find(r => r.required && !r.pass);
            return missing != null ? missing.item + " (" + missing.detail + ")" : "Reach 60% on the house inspection.";
        }
        if (IsWorkshop) return "Custom challenge completed.";
        float pct = lastMaxScore > 0 ? (float)lastScore / lastMaxScore : 0f;
        return $"+{EarnedXP} XP / {CareerXP} total. " + BriefGenerator.Verdict(pct);
    }

    [Flags] public enum Trophy { FirstHome = 1, Excellence = 2, Daylight = 4, Budget = 8, AllClients = 16 }
    public static Trophy Trophies => (Trophy)PlayerPrefs.GetInt("career.trophies", 0);
    public Trophy NewTrophies { get; private set; }

    void RecordTrophies()
    {
        Trophy previous = Trophies;
        Trophy earned = Trophy.FirstHome;
        if (lastScore >= lastMaxScore * 0.9f) earned |= Trophy.Excellence;
        int remaining = Current.budget - grid.ComputeTotalCost();
        if (remaining > 0 && remaining <= Current.budget / 100) earned |= Trophy.Budget;
        var rooms = new List<RoomInfo>();
        for (int floor = 0; floor < grid.maxLevels; floor++)
            rooms.AddRange(RoomAnalyzer.AnalyzeLevel(grid, floor));
        if (rooms.Count > 0 && rooms.TrueForAll(r => r.WindowsFacing("north") + r.WindowsFacing("south")
            + r.WindowsFacing("east") + r.WindowsFacing("west") > 0)) earned |= Trophy.Daylight;
        bool all = true;
        for (int i = 1; i < Levels.Length; i++) all &= PeekLevel(i).passed;
        if (all) earned |= Trophy.AllClients;
        NewTrophies = earned & ~previous;
        if (NewTrophies == 0) return;
        PlayerPrefs.SetInt("career.trophies", (int)(previous | earned));
        PlayerPrefs.Save();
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
