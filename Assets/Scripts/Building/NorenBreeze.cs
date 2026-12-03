using UnityEngine;

/// <summary>Adjusts cloth flutter to window openings in the curtain's current floor cell.</summary>
public sealed class NorenBreeze : MonoBehaviour
{
    [SerializeField] Renderer cloth;
    const float StillRoom = .035f, WindowDraft = .095f;
    static readonly int Flutter = Shader.PropertyToID("_Flutter");
    MaterialPropertyBlock properties;
    GridSystem grid;
    FurniturePiece piece;
    float nextCheck;

    void Awake()
    {
        grid = GetComponentInParent<GridSystem>();
        piece = GetComponentInParent<FurniturePiece>();
        properties = new MaterialPropertyBlock();
        Refresh();
    }

    void Update()
    {
        if (Time.time < nextCheck) return;
        nextCheck = Time.time + .45f;
        Refresh();
    }

    public void Refresh()
    {
        if (grid == null || piece == null || cloth == null) return;
        if (!grid.TryGetCellAt(piece.transform.position,out int x,out int z)) return;
        bool draft = Window(x,z,0) || Window(x,z+1,0) || Window(x,z,1) || Window(x+1,z,1);
        cloth.GetPropertyBlock(properties);
        properties.SetFloat(Flutter, draft ? WindowDraft : StillRoom);
        cloth.SetPropertyBlock(properties);
    }

    bool Window(int x,int z,int direction) => grid.TryGetWall(x,z,direction,piece.level,out var edge) && edge.opening == WallOpening.Window;
}
