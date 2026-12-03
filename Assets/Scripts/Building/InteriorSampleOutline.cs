using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Independently color the edges of ingredients and finished swatches in the sample viewer.</summary>
public static class InteriorSampleOutline
{
    const string HullName = "Sample outline";
    const float DefaultIntensity = .5f;
    static readonly int Tint = Shader.PropertyToID("_OutlineTint");
    static readonly int Width = Shader.PropertyToID("_OutlinePixels");
    static readonly int Center = Shader.PropertyToID("_MeshCenter");
    static Material supply, swatch;
    static float supplyIntensity = DefaultIntensity, swatchIntensity = DefaultIntensity;

    public static void Apply(Renderer target, bool crafted)
    {
        if (target == null || !target.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) return;
        Material material = crafted ? swatch : supply;
        if (material == null)
        {
            var shader = Resources.Load<Shader>("Shaders/InteriorSampleOutline");
            if (shader == null || !shader.isSupported) return;
            material = new Material(shader) { name = crafted ? "Finished sample outline" : "Supply outline" };
            if (crafted) swatch = material;
            else supply = material;
            SetIntensity(crafted, crafted ? swatchIntensity : supplyIntensity);
        }

        var child = target.transform.Find(HullName);
        if (child == null)
        {
            child = new GameObject(HullName).transform;
            child.SetParent(target.transform, false);
            child.gameObject.AddComponent<MeshFilter>();
            child.gameObject.AddComponent<MeshRenderer>();
        }
        child.gameObject.layer = target.gameObject.layer;
        child.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
        var shell = child.GetComponent<MeshRenderer>();
        shell.sharedMaterial = material;
        shell.shadowCastingMode = ShadowCastingMode.Off;
        shell.receiveShadows = false;
        var properties = new MaterialPropertyBlock();
        properties.SetVector(Center, filter.sharedMesh.bounds.center);
        shell.SetPropertyBlock(properties);
    }

    public static void SetIntensity(bool crafted, float intensity)
    {
        float t = Mathf.Clamp01(intensity);
        if (crafted) swatchIntensity = t;
        else supplyIntensity = t;
        var material = crafted ? swatch : supply;
        if (material == null) return;
        var from = crafted ? new Color(1f, .67f, .08f) : new Color(.13f, .96f, .72f);
        var to = crafted ? new Color(.99f, .23f, .62f) : new Color(.20f, .49f, 1f);
        material.SetColor(Tint, Color.Lerp(from, to, t));
        material.SetFloat(Width, Mathf.Lerp(1.5f, 4.5f, t));
    }

    public static void Reset()
    {
        SetIntensity(false, DefaultIntensity);
        SetIntensity(true, DefaultIntensity);
    }
}
