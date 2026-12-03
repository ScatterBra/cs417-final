using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Audiovisual confirmation for building actions (TDD 1g / 1h):
/// <list type="bullet">
/// <item><b>Spatialized sound</b>: a wooden "thunk" plays where a piece lands.</item>
/// <item><b>Particle burst</b>: a dust puff appears when a piece lands.</item>
/// <item><b>Motion ease</b>: pieces drop in with a small bounce.</item>
/// </list>
/// Sounds are synthesized at startup, so no audio files are needed; drag real
/// clips onto the slots on the FeedbackFX object (created at runtime) to
/// replace any of them. Created on first use — nothing to add to the scene.
/// </summary>
public class FeedbackFX : MonoBehaviour
{
    public enum Piece { Floor, Wall, Door, Window, Stair, Roof, Furniture, Shoji, LowEdge, Pillar, Balcony }

    [Header("Optional clips (empty = synthesized)")]
    public AudioClip placeClip;
    public AudioClip deleteClip;
    public AudioClip rotateClip;
    public AudioClip invalidClip;
    public AudioClip restyleClip;

    [Header("Tuning")]
    [Range(0f, 1f)] public float volume = 0.8f;
    [Tooltip("Within this distance the sound plays at full volume (the iso camera sits ~30 m away).")]
    public float fullVolumeDistance = 40f;
    public float dropHeight = 0.6f;
    public float dropDuration = 0.38f;

    static FeedbackFX instance;
    public static FeedbackFX I
    {
        get
        {
            if (instance == null)
            {
                instance = FindFirstObjectByType<FeedbackFX>();
                if (instance == null) instance = new GameObject("FeedbackFX").AddComponent<FeedbackFX>();
            }
            return instance;
        }
    }

    const int SampleRate = 44100;
    AudioClip synthPlace, synthDelete, synthRotate, synthInvalid, synthRestyle, synthChime, synthUndo;
    public AudioClip chimeClip; // optional: highlight / milestone chime
    public AudioClip undoClip;  // optional: undo
    readonly List<AudioSource> voices = new();
    int nextVoice;
    float lastLandSound;

    ParticleSystem dust;

    struct Drop
    {
        public Transform t;
        public Vector3 rest;
        public float start;
        public bool landed;
        public Piece kind;
        public bool sound;
    }
    readonly List<Drop> drops = new();

    // ---------------------------------------------------------------- setup

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;

        synthPlace = MakeClip("thunk", 0.32f, SynthThunk);
        synthDelete = MakeClip("poof", 0.30f, SynthPoof);
        synthRotate = MakeClip("click", 0.12f, SynthClick);
        synthInvalid = MakeClip("buzz", 0.28f, SynthBuzz);
        synthRestyle = MakeClip("swish", 0.30f, SynthSwish);
        synthChime = MakeClip("chime", 0.9f, SynthChime);
        synthUndo = MakeClip("rewind", 0.32f, SynthRewind);

        for (int i = 0; i < 8; i++)
        {
            var go = new GameObject("Voice" + i);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1f; // fully 3D: heard from where the piece is
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.dopplerLevel = 0f;
            voices.Add(src);
        }

        dust = CreateDustSystem();
    }

    // ---------------------------------------------------------------- public API

    /// <summary>A piece was just built: drop it in with a bounce; thunk + dust on landing.</summary>
    public void Placed(Component piece, Piece kind, float delay = 0f, bool sound = true)
    {
        if (piece == null) return;
        var t = piece.transform;
        // a piece already dropping (e.g. a wall repainted mid-drop) keeps its first rest spot
        for (int i = 0; i < drops.Count; i++) if (drops[i].t == t) return;
        var rest = t.localPosition;
        t.localPosition = rest + Vector3.up * dropHeight;
        drops.Add(new Drop { t = t, rest = rest, start = Time.time + delay, kind = kind, sound = sound });
    }

    /// <summary>Thunk + dust in place, without the drop (e.g. a door cut into an existing wall).</summary>
    public void Thunk(Vector3 worldPos, Piece kind, float size = 1f)
    {
        Play(placeClip != null ? placeClip : synthPlace, worldPos, PitchFor(kind) * Random.Range(0.94f, 1.06f));
        Puff(worldPos, size, 12, new Color(0.72f, 0.66f, 0.56f, 0.8f));
    }

    /// <summary>A piece was removed at <paramref name="worldPos"/>.</summary>
    public void Deleted(Vector3 worldPos, float size = 1f)
    {
        Play(deleteClip != null ? deleteClip : synthDelete, worldPos, Random.Range(0.95f, 1.08f));
        Puff(worldPos, size, 18, new Color(0.62f, 0.58f, 0.52f, 0.85f));
    }

    /// <summary>A soft bell for milestones (room enclosed, floor finished, roof done).</summary>
    public void Chime(Vector3 worldPos, float pitch = 1f) =>
        Play(chimeClip != null ? chimeClip : synthChime, worldPos, pitch, 0.8f);

    /// <summary>Undo: a quick "rewind" and a cool blue puff.</summary>
    public void Undone(Vector3 worldPos)
    {
        Play(undoClip != null ? undoClip : synthUndo, worldPos, 1f, 0.8f);
        Puff(worldPos, 1.2f, 14, new Color(0.55f, 0.78f, 1f, 0.85f));
    }

    public void Rotated(Vector3 worldPos) =>
        Play(rotateClip != null ? rotateClip : synthRotate, worldPos, Random.Range(0.97f, 1.05f));

    /// <summary>The player tried something that isn't allowed here.</summary>
    public void Invalid(Vector3 worldPos)
    {
        Play(invalidClip != null ? invalidClip : synthInvalid, worldPos, 1f, 0.7f);
        Puff(worldPos, 0.6f, 8, new Color(0.95f, 0.35f, 0.30f, 0.8f));
    }

    /// <summary>An existing piece was repainted with another style.</summary>
    public void Restyled(Vector3 worldPos, float size = 1f)
    {
        Play(restyleClip != null ? restyleClip : synthRestyle, worldPos, Random.Range(0.95f, 1.1f));
        Puff(worldPos, size * 0.8f, 12, new Color(1f, 0.93f, 0.7f, 0.9f));
    }

    // ---------------------------------------------------------------- drop-in ease

    void Update()
    {
        float now = Time.time;
        for (int i = drops.Count - 1; i >= 0; i--)
        {
            var d = drops[i];
            if (d.t == null) { drops.RemoveAt(i); continue; }
            float u = (now - d.start) / dropDuration;
            if (u < 0f) continue; // staggered: still waiting at the top
            if (u >= 1f)
            {
                d.t.localPosition = d.rest;
                if (!d.landed) Land(d);
                drops.RemoveAt(i);
                continue;
            }
            d.t.localPosition = d.rest + Vector3.up * (dropHeight * (1f - EaseOutBounce(u)));
            // first touchdown of the bounce curve is at u = 1 / 2.75
            if (!d.landed && u >= 1f / 2.75f)
            {
                d.landed = true;
                Land(d);
            }
            drops[i] = d;
        }
    }

    void Land(Drop d)
    {
        Bounds b;
        if (!TryGetBounds(d.t, out b)) b = new Bounds(d.t.position, Vector3.one);
        Vector3 foot = new Vector3(b.center.x, b.min.y, b.center.z);
        float size = Mathf.Clamp(Mathf.Max(b.size.x, b.size.z), 0.5f, 6f);

        // several tiles from one floor drag land together: one thunk is enough
        if (d.sound && Time.time - lastLandSound > 0.05f)
        {
            lastLandSound = Time.time;
            Play(placeClip != null ? placeClip : synthPlace, foot, PitchFor(d.kind) * Random.Range(0.94f, 1.06f));
        }
        Puff(foot, size, d.kind == Piece.Floor ? 6 : 16, new Color(0.72f, 0.66f, 0.56f, 0.8f));
    }

    static float PitchFor(Piece k) => k switch
    {
        Piece.Floor => 1.25f,
        Piece.Door => 1.1f,
        Piece.Window => 1.35f,
        Piece.Stair => 0.95f,
        Piece.Roof => 0.75f,
        Piece.Furniture => 1.15f,
        Piece.Shoji => 1.2f,
        Piece.LowEdge => 1.3f,
        Piece.Pillar => 0.85f,
        Piece.Balcony => 1.05f,
        _ => 1f,
    };

    static float EaseOutBounce(float x)
    {
        const float n = 7.5625f, d = 2.75f;
        if (x < 1f / d) return n * x * x;
        if (x < 2f / d) { x -= 1.5f / d; return n * x * x + 0.75f; }
        if (x < 2.5f / d) { x -= 2.25f / d; return n * x * x + 0.9375f; }
        x -= 2.625f / d;
        return n * x * x + 0.984375f;
    }

    static bool TryGetBounds(Transform t, out Bounds b)
    {
        b = default;
        bool any = false;
        foreach (var r in t.GetComponentsInChildren<Renderer>())
        {
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        return any;
    }

    // ---------------------------------------------------------------- audio

    void Play(AudioClip clip, Vector3 pos, float pitch, float vol = 1f)
    {
        if (clip == null || voices.Count == 0) return;
        var src = voices[nextVoice];
        nextVoice = (nextVoice + 1) % voices.Count;
        src.transform.position = pos;
        src.minDistance = fullVolumeDistance;
        src.maxDistance = fullVolumeDistance * 12f;
        src.pitch = pitch;
        src.volume = volume * vol * StudioAudio.Gain(StudioChannel.Effects);
        src.clip = clip;
        src.Play();
    }

    delegate float Synth(float t, float dur, System.Random rng);

    static AudioClip MakeClip(string name, float seconds, Synth fn)
    {
        int n = Mathf.CeilToInt(seconds * SampleRate);
        var data = new float[n];
        var rng = new System.Random(name.GetHashCode());
        float peak = 0.0001f;
        for (int i = 0; i < n; i++)
        {
            data[i] = fn(i / (float)SampleRate, seconds, rng);
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }
        float k = 0.9f / peak; // normalize
        for (int i = 0; i < n; i++) data[i] *= k;
        var clip = AudioClip.Create(name, n, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // Wooden thunk: a body tone sliding 170 -> 95 Hz, a knock partial, and a
    // short noise transient for the contact.
    static float SynthThunk(float t, float dur, System.Random rng)
    {
        float f = 95f + 75f * Mathf.Exp(-t * 30f);
        float phase = 2f * Mathf.PI * (95f * t + 75f * (1f - Mathf.Exp(-t * 30f)) / 30f);
        float body = Mathf.Sin(phase) * Mathf.Exp(-t * 16f);
        float knock = Mathf.Sin(2f * Mathf.PI * f * 2.7f * t) * Mathf.Exp(-t * 45f) * 0.35f;
        float noise = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 120f) * 0.5f;
        return body + knock + noise;
    }

    // Soft "poof": low-passed noise with a quick swell and fade, plus a low pop.
    static float lpState;
    static float SynthPoof(float t, float dur, System.Random rng)
    {
        if (t == 0f) lpState = 0f;
        float white = (float)rng.NextDouble() * 2f - 1f;
        lpState += (white - lpState) * 0.08f;
        float env = Mathf.Clamp01(t * 60f) * Mathf.Exp(-t * 11f);
        float pop = Mathf.Sin(2f * Mathf.PI * 70f * t) * Mathf.Exp(-t * 25f) * 0.6f;
        return lpState * 3f * env + pop;
    }

    // Two crisp ratchet clicks.
    static float SynthClick(float t, float dur, System.Random rng)
    {
        float a = Mathf.Sin(2f * Mathf.PI * 1900f * t) * Mathf.Exp(-t * 260f);
        float t2 = t - 0.045f;
        float b = t2 > 0f ? Mathf.Sin(2f * Mathf.PI * 2500f * t2) * Mathf.Exp(-t2 * 260f) : 0f;
        return a + b * 0.8f;
    }

    // Two short soft-square "nope" tones.
    static float SynthBuzz(float t, float dur, System.Random rng)
    {
        float f = t < 0.13f ? 210f : 160f;
        float local = t < 0.13f ? t : t - 0.14f;
        if (local < 0f) return 0f;
        float env = Mathf.Clamp01(local * 200f) * Mathf.Exp(-local * 14f);
        float s = Mathf.Sin(2f * Mathf.PI * f * t);
        return Mathf.Clamp(s * 2.2f, -1f, 1f) * env * 0.6f;
    }

    // Brush swish: band-limited noise sweeping upward.
    // Two-note bell (a fifth apart) with a slow decay and a touch of shimmer.
    // Rewind: a soft tone gliding down an octave, then a small tick.
    static float SynthRewind(float t, float dur, System.Random rng)
    {
        float f0 = 900f, f1 = 420f, k = 6f;
        float phase = 2f * Mathf.PI * (f1 * t + (f0 - f1) * (1f - Mathf.Exp(-k * t)) / k);
        float glide = Mathf.Sin(phase) * Mathf.Clamp01(t * 150f) * Mathf.Exp(-t * 7f);
        float t2 = t - 0.2f;
        float tick = t2 > 0f ? Mathf.Sin(2f * Mathf.PI * 1600f * t2) * Mathf.Exp(-t2 * 120f) * 0.6f : 0f;
        return glide + tick;
    }

    static float SynthChime(float t, float dur, System.Random rng)
    {
        float a = Mathf.Sin(2f * Mathf.PI * 880f * t) * Mathf.Exp(-t * 4.5f);
        float t2 = t - 0.11f;
        float b = t2 > 0f ? Mathf.Sin(2f * Mathf.PI * 1320f * t2) * Mathf.Exp(-t2 * 4f) : 0f;
        float shimmer = Mathf.Sin(2f * Mathf.PI * 2640f * t) * Mathf.Exp(-t * 9f) * 0.15f;
        return (a + b * 0.8f + shimmer) * Mathf.Clamp01(t * 400f);
    }

    static float hpPrev, hpOut, swLp;
    static float SynthSwish(float t, float dur, System.Random rng)
    {
        if (t == 0f) { hpPrev = hpOut = swLp = 0f; }
        float white = (float)rng.NextDouble() * 2f - 1f;
        float cutoff = Mathf.Lerp(0.05f, 0.35f, t / dur);
        swLp += (white - swLp) * cutoff;
        hpOut = 0.95f * (hpOut + swLp - hpPrev);
        hpPrev = swLp;
        float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / dur));
        return hpOut * env;
    }

    // ---------------------------------------------------------------- particles

    void Puff(Vector3 pos, float size, int count, Color color)
    {
        if (dust == null) return;
        var ep = new ParticleSystem.EmitParams { applyShapeToPosition = true };
        dust.transform.position = pos;
        var shape = dust.shape;
        shape.radius = Mathf.Max(0.15f, size * 0.45f);
        for (int i = 0; i < count; i++)
        {
            ep.startColor = color;
            ep.startSize = Random.Range(0.18f, 0.38f) * Mathf.Clamp(size, 0.7f, 2.5f);
            ep.startLifetime = Random.Range(0.55f, 0.9f);
            dust.Emit(ep, 1);
        }
    }

    ParticleSystem CreateDustSystem()
    {
        var go = new GameObject("DustPuffs");
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.3f);
        main.gravityModifier = -0.04f; // dust drifts up a little
        main.maxParticles = 600;

        var emission = ps.emission;
        emission.enabled = false; // only bursts via Emit()

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.rotation = new Vector3(-90f, 0f, 0f); // flat on the ground, spraying outward
        shape.radiusThickness = 0.2f;

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f, 0f); // all three axes must share one curve mode
        vel.y = new ParticleSystem.MinMaxCurve(0.25f, 0.6f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var drag = ps.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.dampen = 0.15f;
        drag.limit = 0.3f;

        var sizeOver = ps.sizeOverLifetime;
        sizeOver.enabled = true;
        sizeOver.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.6f));

        var colorOver = ps.colorOverLifetime;
        colorOver.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0f, 1f) });
        colorOver.color = grad;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sharedMaterial = CreateDustMaterial();
        return ps;
    }

    internal static Material CreateDustMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var m = new Material(shader);
        var tex = SoftDotTexture();
        m.mainTexture = tex;
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_Surface"))
        {
            m.SetFloat("_Surface", 1f); // transparent
            m.SetFloat("_Blend", 0f);   // alpha
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        return m;
    }

    static Texture2D SoftDotTexture()
    {
        const int s = 64;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float dx = (x + 0.5f) / s * 2f - 1f, dy = (y + 0.5f) / s * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                a = a * a * (3f - 2f * a); // smooth falloff
                px[y * s + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }
}
