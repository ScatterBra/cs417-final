using UnityEngine;

/// <summary>
/// Every tunable number of the client evaluation in one place. Drop an asset
/// named "EvaluationConfig" into a Resources folder to override the defaults in
/// the Inspector (Create → UIKEA → Evaluation Config); without it these code
/// defaults apply, so tests and old scenes behave identically.
/// </summary>
[CreateAssetMenu(menuName = "UIKEA/Evaluation Config", fileName = "EvaluationConfig")]
public class EvaluationConfig : ScriptableObject
{
    [Header("Pass / rank / stars (satisfaction 0-100)")]
    public float passThreshold = 60f;
    public float rankS = 90f, rankA = 80f, rankB = 70f, rankC = 60f;
    public float star3 = 90f, star2 = 75f, star1 = 60f;

    [Header("Satisfaction weights (only components a brief uses count)")]
    public float weightMustHave = 50f;
    public float weightPreference = 20f;
    public float weightQuality = 20f;
    public float weightStyle = 5f;
    public float weightBudget = 5f;
    [Tooltip("Budget care is full marks once this share of the budget is left over.")]
    public float budgetComfortShare = 0.15f;

    [Header("Comfort")]
    public float comfortTargetBase = 4f;
    public float comfortTargetPerM2 = 0.5f;
    [Tooltip("Same pairs and range as the decoration module's FurnitureComfort.")]
    public float pairRange = 2.5f;
    public int pairBonus = 2;

    [Header("Brightness")]
    public float lightPerWindow = 45f;
    public float lightPerSkylight = 35f;
    public float lightPerLamp = 25f;
    [Tooltip("Light points are divided by (area / this), at least 1.")]
    public float lightReferenceArea = 12f;
    public float tooDarkBelow = 35f;

    [Header("Privacy")]
    public float privacyExteriorDoor = 30f;
    public float privacyExtraDoor = 15f;
    public float privacyPassThrough = 25f;

    [Header("Accessibility")]
    public float accessUpstairs = 75f;
    [Tooltip("Free floor share below which a room counts as cramped.")]
    public float crampedFreeShare = 0.4f;
    public float crampedPenalty = 20f;

    [Header("Noise (0 quiet .. 100 loud)")]
    public float noiseKitchen = 50f, noiseLiving = 35f, noiseDining = 25f, noiseNursery = 20f;
    public float noiseThroughDoor = 0.6f, noiseThroughWall = 0.25f, noiseThroughWindow = 0.35f;
    public float noiseOwnShare = 0.5f;
    public float noiseStreetPerExteriorWall = 2f;
    public float quietRoomLimit = 40f;

    [Header("Room types")]
    public float functionCoreShare = 60f;  // points for the minimum set; extras share the rest

    [Header("Live checklist")]
    public float liveInterval = 0.25f;     // seconds between dirty checks

    static EvaluationConfig active;

    public static EvaluationConfig Active
    {
        get
        {
            if (active != null) return active;
            active = Resources.Load<EvaluationConfig>("EvaluationConfig");
            if (active == null)
            {
                active = CreateInstance<EvaluationConfig>();
                active.hideFlags = HideFlags.DontSave;
            }
            return active;
        }
    }

    public RoomRank RankFor(float satisfaction)
    {
        if (satisfaction >= rankS) return RoomRank.S;
        if (satisfaction >= rankA) return RoomRank.A;
        if (satisfaction >= rankB) return RoomRank.B;
        if (satisfaction >= rankC) return RoomRank.C;
        return RoomRank.D;
    }

    public int StarsFor(float satisfaction)
    {
        if (satisfaction >= star3) return 3;
        if (satisfaction >= star2) return 2;
        if (satisfaction >= star1) return 1;
        return 0;
    }
}
