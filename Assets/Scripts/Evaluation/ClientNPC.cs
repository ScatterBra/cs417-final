using TMPro;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

/// <summary>
/// The client during the tour: a simple primitive figure with a face that
/// smiles or frowns, a head that turns toward what it looks at, a thought
/// bubble, and hearts / rain particles. Moves with a NavMeshAgent on the
/// HouseNavMesh.
/// </summary>
public class ClientNPC : MonoBehaviour
{
    public enum Mood { Neutral, Happy, Unhappy }

    public NavMeshAgent Agent { get; private set; }
    Transform head, mouthL, mouthR;
    Canvas bubbleCanvas;
    TextMeshProUGUI bubbleText;
    float bubbleUntil;
    ParticleSystem hearts, rain;
    Vector3? gaze;
    Material skin, cloth, dark;

    public static ClientNPC Spawn(Vector3 worldPos, Color clothColor)
    {
        var go = new GameObject("ClientNPC");
        go.transform.position = worldPos;
        var npc = go.AddComponent<ClientNPC>();
        npc.BuildBody(clothColor);
        var agent = go.AddComponent<NavMeshAgent>();
        agent.agentTypeID = HouseNavMesh.AgentTypeId;
        agent.radius = HouseNavMesh.AgentRadius;
        agent.height = HouseNavMesh.AgentHeight;
        agent.speed = 1.6f;
        agent.angularSpeed = 540f;
        agent.acceleration = 8f;
        agent.stoppingDistance = 0.15f;
        agent.autoBraking = true;
        agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
        npc.Agent = agent;
        if (NavMesh.SamplePosition(worldPos, out var hit, 2f, NavMesh.AllAreas)) agent.Warp(hit.position);
        return npc;
    }

    Material Mat(Color c)
    {
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        var m = sh != null ? new Material(sh) : new Material(Shader.Find("Standard"));
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); else m.color = c;
        return m;
    }

    GameObject Part(PrimitiveType t, Transform parent, Vector3 pos, Vector3 scale, Material m)
    {
        var g = GameObject.CreatePrimitive(t);
        Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = m;
        return g;
    }

    void BuildBody(Color clothColor)
    {
        skin = Mat(new Color(0.96f, 0.80f, 0.66f));
        cloth = Mat(clothColor);
        dark = Mat(new Color(0.18f, 0.14f, 0.12f));
        Part(PrimitiveType.Capsule, transform, new Vector3(0, 0.55f, 0), new Vector3(0.36f, 0.42f, 0.28f), cloth);
        head = new GameObject("Head").transform;
        head.SetParent(transform, false);
        head.localPosition = new Vector3(0, 1.12f, 0);
        Part(PrimitiveType.Sphere, head, Vector3.zero, Vector3.one * 0.32f, skin);
        Part(PrimitiveType.Sphere, head, new Vector3(0, 0.06f, -0.03f), new Vector3(0.34f, 0.24f, 0.32f), dark); // hair
        Part(PrimitiveType.Sphere, head, new Vector3(-0.06f, 0.02f, 0.145f), Vector3.one * 0.04f, dark);
        Part(PrimitiveType.Sphere, head, new Vector3(0.06f, 0.02f, 0.145f), Vector3.one * 0.04f, dark);
        mouthL = Part(PrimitiveType.Cube, head, new Vector3(-0.025f, -0.07f, 0.15f), new Vector3(0.05f, 0.012f, 0.01f), dark).transform;
        mouthR = Part(PrimitiveType.Cube, head, new Vector3(0.025f, -0.07f, 0.15f), new Vector3(0.05f, 0.012f, 0.01f), dark).transform;

        // thought bubble (world-space canvas above the head)
        var cgo = new GameObject("Bubble", typeof(RectTransform));
        cgo.transform.SetParent(transform, false);
        cgo.transform.localPosition = new Vector3(0, 2.0f, 0);
        bubbleCanvas = cgo.AddComponent<Canvas>();
        bubbleCanvas.renderMode = RenderMode.WorldSpace;
        bubbleCanvas.sortingOrder = 60;
        var crt = (RectTransform)cgo.transform;
        crt.sizeDelta = new Vector2(360, 80);
        crt.localScale = Vector3.one * 0.011f;
        var bg = new GameObject("Bg", typeof(RectTransform));
        bg.transform.SetParent(cgo.transform, false);
        var brt = (RectTransform)bg.transform;
        brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one; brt.offsetMin = brt.offsetMax = Vector2.zero;
        bg.AddComponent<Image>().color = new Color(1f, 0.97f, 0.90f, 0.96f);
        var tgo = new GameObject("Text", typeof(RectTransform));
        tgo.transform.SetParent(bg.transform, false);
        var trt = (RectTransform)tgo.transform;
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = new Vector2(12, 6); trt.offsetMax = new Vector2(-12, -6);
        bubbleText = tgo.AddComponent<TextMeshProUGUI>();
        bubbleText.fontSize = 26;
        bubbleText.enableAutoSizing = true;
        bubbleText.fontSizeMin = 14;
        bubbleText.fontSizeMax = 26;
        bubbleText.color = new Color(0.22f, 0.16f, 0.12f);
        bubbleText.alignment = TextAlignmentOptions.Center;
        cgo.SetActive(false);

        hearts = Particles("Hearts", new Color(1f, 0.45f, 0.55f), 2.2f, -0.3f);
        rain = Particles("Rain", new Color(0.45f, 0.62f, 0.95f), 2.0f, 1.2f);
        rain.transform.localPosition = new Vector3(0, 1.9f, 0);
        SetMood(Mood.Neutral);
    }

    ParticleSystem Particles(string name, Color color, float speed, float gravity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0, 1.4f, 0);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false; main.playOnAwake = false;
        main.duration = 1.2f;
        main.startLifetime = 1.1f;
        main.startSpeed = gravity < 0 ? speed * 0.5f : 0.2f;
        main.startSize = gravity < 0 ? 0.14f : 0.05f;
        main.startColor = color;
        main.gravityModifier = gravity;
        main.maxParticles = 60;
        var em = ps.emission; em.rateOverTime = gravity < 0 ? 14f : 40f;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = gravity < 0 ? 0.15f : 0.3f;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = FeedbackFX.CreateDustMaterial();
        if (gravity > 0) { r.renderMode = ParticleSystemRenderMode.Stretch; r.lengthScale = 4f; }
        return ps;
    }

    public void SetMood(Mood mood)
    {
        float a = mood == Mood.Happy ? 25f : mood == Mood.Unhappy ? -25f : 0f;
        float y = mood == Mood.Unhappy ? -0.075f : -0.07f;
        mouthL.localRotation = Quaternion.Euler(0, 0, -a);
        mouthR.localRotation = Quaternion.Euler(0, 0, a);
        mouthL.localPosition = new Vector3(-0.025f, y, 0.15f);
        mouthR.localPosition = new Vector3(0.025f, y, 0.15f);
    }

    /// <summary>Show a thought, change the face, burst particles (rate grows with how strong the feeling is).</summary>
    public void Say(string text, Mood mood, float seconds = 2f, float intensity = 1f)
    {
        bubbleText.text = text;
        bubbleCanvas.gameObject.SetActive(true);
        bubbleUntil = Time.time + seconds;
        SetMood(mood);
        var ps = mood == Mood.Happy ? hearts : mood == Mood.Unhappy ? rain : null;
        if (ps != null)
        {
            var em = ps.emission;
            em.rateOverTime = (mood == Mood.Happy ? 14f : 40f) * Mathf.Clamp(intensity, 0.4f, 2f);
            ps.Play();
        }
    }

    public void LookAt(Vector3? worldPoint) => gaze = worldPoint;

    void LateUpdate()
    {
        var cam = Camera.main;
        if (bubbleCanvas.gameObject.activeSelf)
        {
            if (Time.time > bubbleUntil) bubbleCanvas.gameObject.SetActive(false);
            else if (cam != null)
            {
                bubbleCanvas.transform.rotation = cam.transform.rotation;
                // above the head on screen, so the face stays visible
                bubbleCanvas.transform.position = transform.position + Vector3.up * 1.5f + cam.transform.up * 0.9f;
            }
        }
        // gaze: the head turns (within limits) toward the point of interest
        Vector3 target = gaze ?? (head.position + transform.forward);
        var dir = target - head.position; dir.y = 0;
        if (dir.sqrMagnitude > 1e-4f)
        {
            var want = Quaternion.LookRotation(dir);
            float yaw = Mathf.DeltaAngle(transform.eulerAngles.y, want.eulerAngles.y);
            yaw = Mathf.Clamp(yaw, -70f, 70f);
            head.localRotation = Quaternion.Slerp(head.localRotation, Quaternion.Euler(0, yaw, 0), 8f * Time.deltaTime);
        }
    }

    void OnDestroy()
    {
        if (skin != null) Destroy(skin);
        if (cloth != null) Destroy(cloth);
        if (dark != null) Destroy(dark);
    }
}
