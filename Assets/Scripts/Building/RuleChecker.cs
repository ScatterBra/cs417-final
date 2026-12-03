using System;
using System.Collections.Generic;

[Serializable]
public class CheckResult
{
    public string item;
    public bool pass;
    public string detail;
    public bool required;
    public string progress;
    public int points;
    public int maxPoints;
}

/// <summary>
/// Compatibility wrapper. The acceptance rules now live in
/// <see cref="CommissionEvaluator"/>, which returns a full CommissionResult
/// (requirement details, satisfaction, rank, stars). Callers that only want
/// the old checklist rows keep using this.
/// </summary>
public static class RuleChecker
{
    public static List<CheckResult> Check(GridSystem grid, Brief brief, out int score, out int maxScore)
    {
        var res = CommissionEvaluator.Evaluate(grid, brief);
        score = res.score;
        maxScore = res.maxScore;
        return CommissionEvaluator.ToCheckResults(res);
    }
}
