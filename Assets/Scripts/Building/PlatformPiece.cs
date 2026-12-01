using UnityEngine;

// Append only: values are stored by name in saves.
public enum PlatformKind { Engawa, SplitLevel }

/// <summary>
/// A raised deck on one cell (TDD Alpha pieces):
/// <list type="bullet">
/// <item><b>Engawa</b>: a wooden veranda on the ground outside the house, running
/// along a floor edge.</item>
/// <item><b>SplitLevel</b>: a half-storey step up built on top of a floor tile.</item>
/// </list>
/// One platform per cell; kept in its own GridSystem dictionary like balconies.
/// </summary>
public class PlatformPiece : MonoBehaviour
{
    public int x;
    public int z;
    public int level;
    public PlatformKind kind;
    public string styleName; // SurfaceStyle asset name in Resources/<Kind>Styles
}
