using UnityEngine;

public enum StudioCue { Preview, Rotate, Place, Move, Finish, Remove, Reject, Cancel }

/// <summary>Short positional cues originate at the piece being manipulated.</summary>
public sealed class StudioFeedback : MonoBehaviour
{
    static readonly AudioClip[] clips = new AudioClip[8];
    static Material material;
    Transform marker;
    Vector3 origin;
    Color color;
    float elapsed;

    public static void Play(Vector3 position, StudioCue cue)
    {
        var go = new GameObject("Decoration cue");
        go.transform.position = position + Vector3.up * .22f;
        var effect = go.AddComponent<StudioFeedback>();
        effect.Begin(cue);
    }

    void Begin(StudioCue cue)
    {
        origin = transform.position;
        bool negative = cue == StudioCue.Reject || cue == StudioCue.Remove || cue == StudioCue.Cancel;
        color = negative ? new Color(1f,.52f,.13f) : new Color(.26f,.92f,.8f);
        var source = gameObject.AddComponent<AudioSource>();
        source.spatialBlend = 1f;
        source.minDistance = Mathf.Max(2f, Camera.main == null ? 2f : Vector3.Distance(origin, Camera.main.transform.position) * .6f);
        source.maxDistance = source.minDistance * 4f;
        source.volume = .44f;
        source.PlayOneShot(Tone(cue));

        if (material == null) material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        // An expanding diamond marks the point of the action, including when the item was removed.
        var pip = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pip.GetComponent<Collider>().enabled = false;
        marker = pip.transform;
        marker.SetParent(transform, false);
        marker.localRotation = Quaternion.Euler(35, 0, 45);
        marker.localScale = Vector3.one * .03f;
        var renderer = pip.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        var tint = new MaterialPropertyBlock();
        tint.SetColor("_BaseColor", color);
        renderer.SetPropertyBlock(tint);

        var particles = gameObject.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = particles.main;
        main.loop = false;
        main.startSpeed = .65f;
        main.startLifetime = .38f;
        main.startSize = .055f;
        main.useUnscaledTime = true;
        var emission = particles.emission;
        emission.enabled = false;
        particles.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
        particles.GetComponent<ParticleSystemRenderer>().SetPropertyBlock(tint);
        // Explicit emission gives the burst a direction and never starts a looping emitter.
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI / 4;
            var part = new ParticleSystem.EmitParams
            {
                position = Vector3.zero,
                velocity = new Vector3(Mathf.Cos(a), .9f, Mathf.Sin(a)) * .65f
            };
            particles.Emit(part, 1);
        }
        particles.Play();
    }

    void Update()
    {
        elapsed += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(elapsed / .48f);
        marker.localScale = Vector3.one * (.03f + .14f * Mathf.Sin(Mathf.PI * t));
        marker.position = origin + Vector3.up * (.32f * Mathf.SmoothStep(0, 1, t));
        if (t >= 1f) Destroy(gameObject);
    }

    static AudioClip Tone(StudioCue cue)
    {
        int index = (int)cue;
        if (clips[index] != null) return clips[index];
        const int rate = 22050;
        var samples = new float[rate / 6];
        float hz = 290 + index * 38;
        for (int i = 0; i < samples.Length; i++)
        {
            float t = i / (float)rate;
            float envelope = Mathf.Min(1f, t * 160f) * Mathf.Exp(-28 * t);
            samples[i] = .42f * envelope * Mathf.Sin(2 * Mathf.PI * hz * t);
        }
        var clip = AudioClip.Create("Studio " + cue, samples.Length, 1, rate, false);
        clip.SetData(samples, 0);
        clips[index] = clip;
        return clip;
    }
}
