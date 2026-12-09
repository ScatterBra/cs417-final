using UnityEngine;

/// <summary>
/// Keeps wall faces from z-fighting. A wall box is one wall-thickness longer than its
/// cell, so walls overlap at every joint and corner, and in the overlap their faces
/// used to lie in exactly the same plane (front / back where two walls meet in a line,
/// the tops everywhere, the outer face at a corner). Where the two sides have different
/// materials (a door or window wall beside a plain one, two wall styles) the overlap
/// flickered, most of all on the wall tops seen from above.
/// <para>Each wall gets a tiny scale instead, a few millimetres, too small to see:
/// neighbours in a line alternate in thickness, tops sit at one of four heights so no
/// two meeting walls share one, and a wall's end stops just inside a crossing wall's
/// face rather than flush with it.</para>
/// </summary>
public partial class GridSystem
{
    const float WallDepthStep = 0.002f; // 2 mm, well above the depth buffer's resolution here

    Vector3 WallDepthScale(WallPiece piece)
    {
        float T = wallThickness, L = cellSize + T, H = wallHeight;
        if (T <= 0f || L <= 0f || H <= 0f) return Vector3.one;
        int parity = (piece.dir == 0 ? piece.x : piece.z) & 1;      // alternates along a line of walls
        float length = (cellSize + 0.98f * T) / L;                 // ends 1% of T inside a crossing wall
        float thick = (T + parity * 2f * WallDepthStep) / T;       // line neighbours: 4 mm apart
        float lift = (parity * 2 + piece.dir) * WallDepthStep;     // tops at 0 / 2 / 4 / 6 mm
        float tall = (H + 2f * lift) / H;                          // scaled about mid-height: the top rises by lift
        return new Vector3(length, tall, thick);
    }

    /// <summary>The same for half walls, railings, fences and gates: they overlap their
    /// neighbours at the ends like walls, and two neighbouring railings or fences put a
    /// post in exactly the same place. Their pivot is at the floor, so the height scale
    /// lifts the top by the full amount.</summary>
    Vector3 EdgeDepthScale(EdgePiece piece)
    {
        float T = wallThickness, L = cellSize + T, H = EdgeHeight(piece.kind);
        if (T <= 0f || L <= 0f || H <= 0f) return Vector3.one;
        int parity = (piece.dir == 0 ? piece.x : piece.z) & 1;
        float length = (cellSize + 0.98f * T) / L;
        float thick = 1f + parity * 0.03f;                         // posts and rails of line neighbours differ
        float lift = (parity * 2 + piece.dir + 1) * WallDepthStep; // 2..8 mm: also clear of wall tops
        return new Vector3(length, (H + lift) / H, thick);
    }
}
