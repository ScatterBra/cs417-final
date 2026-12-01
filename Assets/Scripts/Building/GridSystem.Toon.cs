using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Toon shading for the house (TDD Alpha: Toon Shaders). Every opaque building
/// material — the ones CreateLitMaterial makes for walls, floors, styles, roofs,
/// pieces and furniture colours, plus runtime copies of the scene's wall / floor /
/// frame / roof materials — is registered here and drawn with UIKEA/Toon
/// (Resources/Shaders/UIKEAToon.shader). F2 flips the whole house between toon
/// and the original URP/Lit look. Glass, paper, ground and the city are untouched.
/// </summary>
public partial class GridSystem
{
    [Header("Look")]
    [Tooltip("Draw the house with the soft cel shader (F2 toggles in play mode).")]
    public bool toonShading = true;

    [Header("Toon look (applies to the whole house, live in play mode)")]
    [Range(1, 5)] public float toonBands = 3f;
    [Range(0.001f, 0.45f)] public float toonBandSoftness = 0.08f;
    public Color toonShadowTint = new Color(0.62f, 0.66f, 0.82f, 1f);
    [Range(0, 1)] public float toonAmbient = 0.35f;
    public Color toonRimColor = new Color(1f, 0.95f, 0.85f, 1f);
    [Range(0, 1)] public float toonRimStrength = 0.18f;
    [Range(1, 8)] public float toonRimPower = 4f;
    public Color toonOutlineColor = new Color(0.20f, 0.16f, 0.14f, 1f);
    [Range(0, 4)] public float toonOutlineWidth = 1.1f;

    static GridSystem lookSource; // whose settings new materials pick up

    /// <summary>Copy the look settings onto one material (only the toon shader reads them).</summary>
    static void ApplyToonLook(Material m)
    {
        var g = lookSource;
        if (g == null || m == null) return;
        m.SetFloat("_Bands", g.toonBands);
        m.SetFloat("_BandSoftness", g.toonBandSoftness);
        m.SetColor("_ShadowTint", g.toonShadowTint);
        m.SetFloat("_AmbientStrength", g.toonAmbient);
        m.SetColor("_RimColor", g.toonRimColor);
        m.SetFloat("_RimStrength", g.toonRimStrength);
        m.SetFloat("_RimPower", g.toonRimPower);
        m.SetColor("_OutlineColor", g.toonOutlineColor);
        m.SetFloat("_OutlineWidth", g.toonOutlineWidth);
    }

    /// <summary>Push the Inspector values to every building material.</summary>
    public void ApplyToonLookToAll()
    {
        lookSource = this;
        buildingMaterials.RemoveAll(m => m == null);
        foreach (var m in buildingMaterials) ApplyToonLook(m);
    }

    // editing the fields in the Inspector during play updates the house at once
    void OnValidate()
    {
        if (Application.isPlaying && lookSource == this) ApplyToonLookToAll();
    }

    public static bool ToonEnabled { get; private set; } = true;

    static Shader toonShader, litShader;
    static readonly List<Material> buildingMaterials = new List<Material>();

    static Shader ToonShader => toonShader != null ? toonShader : (toonShader = Resources.Load<Shader>("Shaders/UIKEAToon"));
    static Shader LitShader => litShader != null ? litShader : (litShader = Shader.Find("Universal Render Pipeline/Lit"));

    /// <summary>The shader building materials should use right now.</summary>
    static Shader BuildingShader => ToonEnabled && ToonShader != null && ToonShader.isSupported ? ToonShader : LitShader;

    /// <summary>Track a material so the toon / lit switch reaches it.</summary>
    static Material RegisterBuildingMaterial(Material m)
    {
        if (m == null) return null;
        buildingMaterials.Add(m);
        var s = BuildingShader;
        if (s != null && m.shader != s) m.shader = s;
        ApplyToonLook(m); // new pieces get the current look settings
        return m;
    }

    /// <summary>Hook for EnsureInit (play mode only): the scene's material assets are
    /// replaced by runtime copies, so switching shaders never edits the asset files.</summary>
    void AdoptBuildingMaterials()
    {
        if (!Application.isPlaying) return;
        ToonEnabled = toonShading;
        lookSource = this;
        ApplyToonLookToAll(); // materials created before this point (default colours)
        wallMaterial = RegisterBuildingMaterial(new Material(wallMaterial));
        floorMaterial = RegisterBuildingMaterial(new Material(floorMaterial));
        frameMaterial = RegisterBuildingMaterial(new Material(frameMaterial));
        roofMaterial = RegisterBuildingMaterial(new Material(roofMaterial));
    }

    /// <summary>Switch every building material between UIKEA/Toon and URP/Lit.</summary>
    public static void SetToonShading(bool on)
    {
        ToonEnabled = on;
        var s = BuildingShader;
        buildingMaterials.RemoveAll(m => m == null);
        foreach (var m in buildingMaterials)
            if (m.shader != s) m.shader = s;
    }

    void Update()
    {
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && kb.f2Key.wasPressedThisFrame)
        {
            SetToonShading(!ToonEnabled);
            toonShading = ToonEnabled;
            if (GameUI.Instance != null) GameUI.Instance.ShowToast(ToonEnabled ? "Toon shading on" : "Toon shading off (realistic)");
        }
    }
}
