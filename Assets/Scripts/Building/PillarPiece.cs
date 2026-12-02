using UnityEngine;

/// <summary>
/// A storey-high column standing on a grid point (a cell corner), so
/// x runs 0..width and z runs 0..height. Pillars on level L hold up
/// balconies on level L + 1.
/// </summary>
public class PillarPiece : MonoBehaviour
{
    public int x;
    public int z;
    public int level;
    public string styleName; // SurfaceStyle asset name in Resources/PillarStyles
}
