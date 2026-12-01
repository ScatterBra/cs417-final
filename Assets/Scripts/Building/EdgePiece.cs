using UnityEngine;

// Append only: values are stored by name in saves.
public enum EdgeKind { HalfWall, Railing, Fence, LowWall, FenceGate }

/// <summary>
/// A low piece on a cell edge (half-wall, railing, fence). Same edge
/// convention and keying as <see cref="WallPiece"/>, but kept in its own
/// GridSystem dictionary: low edges never close a room or hold up a roof, so
/// room detection and roof footprints (which read walls only) ignore them.
/// An edge holds either a wall or an EdgePiece, never both.
/// </summary>
public class EdgePiece : MonoBehaviour
{
    public int x;
    public int z;
    public int dir;
    public int level;
    public EdgeKind kind;
    public string styleName; // SurfaceStyle asset name within this kind's catalog
}
