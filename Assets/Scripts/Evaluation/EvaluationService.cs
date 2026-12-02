using System;
using UnityEngine;

/// <summary>
/// Keeps one live <see cref="CommissionResult"/> for the current job. It polls
/// a cheap state hash a few times a second and re-evaluates only when the plot
/// or the job changed, so editing, undo, load, erase and switching levels all
/// refresh the checklist without the build code calling in. Submit asks for a
/// forced evaluation of the latest state.
/// </summary>
public class EvaluationService : MonoBehaviour
{
    public static EvaluationService Instance { get; private set; }

    /// <summary>(previous, current) — previous is null for the first result of a job.</summary>
    public event Action<CommissionResult, CommissionResult> Changed;

    public CommissionResult Live { get; private set; }
    public SpaceAnalysis Space { get; private set; }

    GridSystem grid;
    MissionManager mission;
    float nextPoll;
    int lastHash;
    Brief lastBrief;
    string lastCommission;

    void Awake()
    {
        Instance = this;
    }

    void Start()
    {
        grid = FindFirstObjectByType<GridSystem>();
        mission = FindFirstObjectByType<MissionManager>();
    }

    public bool HasJob => mission != null && mission.HasBrief && mission.Current != null && grid != null;
    public Brief Brief => HasJob ? mission.Current : null;

    void Update()
    {
        if (Time.unscaledTime < nextPoll) return;
        nextPoll = Time.unscaledTime + EvaluationConfig.Active.liveInterval;
        if (!HasJob)
        {
            if (Live != null) { var prev = Live; Live = null; Space = null; lastBrief = null; Changed?.Invoke(prev, null); }
            return;
        }
        if (bm == null) bm = FindFirstObjectByType<BuildManager>();
        if (bm != null && !bm.SessionStarted) return;
        int h = CommissionEvaluator.StateHash(grid);
        if (h == lastHash && mission.Current == lastBrief && mission.Current.commissionId == lastCommission && Live != null) return;
        Refresh();
    }

    BuildManager bm;

    /// <summary>Evaluate now (Submit and the panel's first open call this).</summary>
    public CommissionResult Refresh()
    {
        if (!HasJob) return null;
        var brief = mission.Current;
        bool newJob = brief != lastBrief || brief.commissionId != lastCommission;
        var space = new SpaceAnalysis(grid, EvaluationConfig.Active, brief.styleTags);
        var res = CommissionEvaluator.Evaluate(space, brief);
        var prev = newJob ? null : Live;
        Space = space;
        Live = res;
        lastHash = res.buildingHash;
        lastBrief = brief;
        lastCommission = brief.commissionId;
        Changed?.Invoke(prev, res);
        return res;
    }

    /// <summary>Re-evaluate and hand back a frozen copy for submission.</summary>
    public CommissionResult EvaluateForSubmit()
    {
        var res = Refresh();
        if (res == null) return null;
        var frozen = CommissionEvaluator.Evaluate(new SpaceAnalysis(grid, EvaluationConfig.Active, mission.Current.styleTags), mission.Current);
        frozen.frozen = true;
        return frozen;
    }

    public SpaceRoom RoomById(int id)
    {
        if (Space == null) return null;
        foreach (var r in Space.rooms) if (r.id == id) return r;
        return null;
    }

    /// <summary>World position of a cell centre on a storey.</summary>
    public Vector3 WorldOf(int level, Vector2Int cell)
    {
        if (grid == null) return Vector3.zero;
        return grid.transform.TransformPoint(new Vector3((cell.x + 0.5f) * grid.cellSize, grid.LevelBaseY(level) + 0.15f, (cell.y + 0.5f) * grid.cellSize));
    }

    /// <summary>Find or create the evaluation root in the scene.</summary>
    public static EvaluationService Ensure()
    {
        if (Instance != null) return Instance;
        var existing = FindFirstObjectByType<EvaluationService>();
        if (existing != null) return existing;
        var go = new GameObject("ClientEvaluation");
        return go.AddComponent<EvaluationService>();
    }
}
