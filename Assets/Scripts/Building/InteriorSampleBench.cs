using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

// This camera sees only the physical tray. The same image and picking ray are
// used by desktop pointers and the XR canvas raycaster.
public sealed class InteriorSampleBench : MonoBehaviour
{
    const int Layer = 30;
    Camera view;
    RenderTexture texture;
    Material material;
    public System.Action<int> WorldPickup;
    readonly GameObject[] tokens = new GameObject[InteriorSampleCase.BenchSlots];
    readonly Collider[] pickers = new Collider[InteriorSampleCase.BenchSlots];

    public void Initialize(RawImage image)
    {
        transform.position = new Vector3(1800, 1500, 1800);
        material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        var cameraObject = new GameObject("Sample tray camera", typeof(Camera));
        cameraObject.transform.SetParent(transform, false);
        view = cameraObject.GetComponent<Camera>();
        view.transform.localPosition = new Vector3(0, 5, -2.8f);
        view.transform.LookAt(transform.position);
        view.orthographic = true;
        view.orthographicSize = 1.28f;
        view.aspect = 2.25f;
        view.nearClipPlane = .05f;
        view.farClipPlane = 12f;
        view.cullingMask = 1 << Layer;
        view.clearFlags = CameraClearFlags.SolidColor;
        view.backgroundColor = new Color(.14f, .15f, .17f);
        view.stereoTargetEye = StereoTargetEyeMask.None;
        view.GetUniversalAdditionalCameraData().allowXRRendering = false;
        texture = new RenderTexture(684, 304, 16, RenderTextureFormat.ARGB32);
        texture.Create();
        view.targetTexture = texture;
        image.texture = texture;
        MakeShape("Tray", PrimitiveType.Cube, new Vector3(0,-.12f,0), new Vector3(5.38f,.18f,2.12f), new Color(.38f,.31f,.25f));
    }

    public void PlaceByPlot(GridSystem grid)
    {
        const float scale = .46f;
        transform.localScale = Vector3.one * scale;
        transform.position = grid.transform.TransformPoint(new Vector3(grid.width * grid.cellSize * .5f,.84f,-1.05f));
        view.orthographicSize = 1.28f * scale;
        for (int i = 0; i < 4; i++)
            MakeShape("Bench leg", PrimitiveType.Cube, new Vector3(i % 2 == 0 ? -2.28f : 2.28f,-.96f,i < 2 ? -.78f : .78f),
                new Vector3(.12f,1.64f,.12f), new Color(.24f,.23f,.21f));
    }

    public void ShowPreview(bool visible) => view.enabled = visible;

    GameObject MakeShape(string label, PrimitiveType type, Vector3 pos, Vector3 size, Color color)
    {
        var obj = GameObject.CreatePrimitive(type);
        obj.name = label;
        obj.transform.SetParent(transform, false);
        obj.transform.localPosition = pos;
        obj.transform.localScale = size;
        obj.layer = Layer;
        var renderer = obj.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        var block = new MaterialPropertyBlock();
        block.SetColor("_BaseColor", color);
        renderer.SetPropertyBlock(block);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return obj;
    }

    public void Sync(InteriorSampleCase contents)
    {
        for (int i = 0; i < tokens.Length; i++)
        {
            var sample = contents.OnBench(i);
            string name = sample == null ? null : InteriorSampleCase.Patterns[sample.kind].name;
            if (tokens[i] != null && tokens[i].name == name) continue;
            if (tokens[i] != null) { tokens[i].SetActive(false); Destroy(tokens[i]); tokens[i] = null; }
            pickers[i] = null;
            if (sample == null) continue;
            var pattern = InteriorSampleCase.Patterns[sample.kind];
            bool roll = sample.kind == 0 || sample.kind == 2 || sample.kind == 4;
            Vector3 pos = new Vector3((i % 5 - 2) * 1.05f, .12f, .49f - i / 5 * .98f);
            var size = roll ? new Vector3(.59f,.15f,.59f) : new Vector3(.61f + .12f * pattern.size.x,.19f,.45f + .10f * pattern.size.y);
            tokens[i] = MakeShape(name, roll ? PrimitiveType.Cylinder : PrimitiveType.Cube, pos, size, pattern.color);
            pickers[i] = tokens[i].GetComponent<Collider>();
            InteriorSampleOutline.Apply(tokens[i].GetComponent<Renderer>(), sample.kind >= InteriorSampleCase.Supplies);
            if (WorldPickup != null)
            {
                int slot = i;
                var pickup = tokens[i].AddComponent<XRSimpleInteractable>();
                pickup.selectEntered.AddListener(_ => WorldPickup?.Invoke(slot));
            }
        }
        Physics.SyncTransforms();
    }

    public int Pick(Vector2 uv)
    {
        return Pick(view.ViewportPointToRay(new Vector3(uv.x, uv.y)));
    }

    public Vector2 SlotUV(int slot)
    {
        return view.WorldToViewportPoint(tokens[slot].transform.position);
    }

    public int Pick(Ray ray)
    {
        float nearest = float.PositiveInfinity;
        int selected = -1;
        for (int i = 0; i < pickers.Length; i++)
        {
            if (pickers[i] != null && pickers[i].Raycast(ray, out var hit, 20f) && hit.distance < nearest)
            {
                selected = i;
                nearest = hit.distance;
            }
        }
        return selected;
    }

    void OnDestroy()
    {
        if (view != null) view.targetTexture = null;
        if (texture != null) { texture.Release(); Destroy(texture); }
        if (material != null) Destroy(material);
    }
}
