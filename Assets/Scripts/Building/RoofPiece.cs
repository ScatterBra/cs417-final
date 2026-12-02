using UnityEngine;

// Append only: stored by name in saves; Hip (0) is what older saves had.
public enum RoofShape { Hip, Flat, Gable }

/// <summary>
/// An auto-generated roof for one level. Its footprint is re-derived from the
/// storey-below walls every rebuild (flood fill from outside), so it adapts to the
/// building shape — rectangular or not. One auto-roof per level; the shape picks
/// how that footprint is covered (hip, flat with parapet, or gable).
/// </summary>
public class RoofPiece : MonoBehaviour
{
    public int level;
    public RoofShape shape = RoofShape.Hip;
}
