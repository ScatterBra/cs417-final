using UnityEngine;

// Append only: values are stored by name in saves.
public enum RoofFixtureKind { Skylight, Chimney }

/// <summary>
/// Something mounted on a roof cell (TDD Alpha pieces): a skylight lying in the
/// roof slope, or a chimney stack rising through it. <c>level</c> is the roof's
/// level. It is fitted onto the roof surface whenever that roof is (re)built.
/// </summary>
public class RoofFixturePiece : MonoBehaviour
{
    public int x;
    public int z;
    public int level;
    public RoofFixtureKind kind;
    public string styleName; // SurfaceStyle asset name in Resources/<Kind>Styles

    // fitted pose on the roof surface (plot-local), recomputed on every refit
    [System.NonSerialized] public Vector3 seatLocal;
    [System.NonSerialized] public Vector3 seatNormal = Vector3.up;
}
