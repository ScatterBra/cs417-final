using System;
using UnityEngine;

public enum StudioChannel { Master, Music, Effects, Ambience, Interface }

// Assign project audio clips here as they become available. Procedural placeholders
// keep the same five-channel controls usable in a build without imported audio.
public class StudioAudio : MonoBehaviour
{
    public AudioClip[] stageMusic;
    public AudioClip roomTone, buttonClick;
    AudioSource music, ambience, ui;
    AudioClip[] tunes;
    AudioClip wind, click;
    int stage = -1;
    static readonly float[] defaults = { 0.8f, 0.35f, 0.8f, 0.2f, 0.6f };
    static readonly float[] gains = (float[])defaults.Clone();
    public static float Gain(StudioChannel channel) => gains[(int)channel];

    void Awake()
    {
        for (int i = 0; i < gains.Length; i++)
            gains[i] = PlayerPrefs.GetFloat("studio.volume." + (StudioChannel)i, defaults[i]);
        music = Voice(true); ambience = Voice(true); ui = Voice(false);
        tunes = new AudioClip[3];
        click = buttonClick != null ? buttonClick : Generate("Menu tap", .09f,
            t => .13f * Mathf.Sin(2 * Mathf.PI * 660 * t) * Mathf.Exp(-65 * t));
        var rng = new System.Random(417);
        float filtered = 0;
        wind = roomTone != null ? roomTone : Generate("Room tone", 4f, t =>
        {
            filtered = .97f * filtered + .03f * ((float)rng.NextDouble() * 2 - 1);
            return filtered * .4f * Mathf.Clamp01(Mathf.Min(t, 4f - t) * 10);
        });
        ambience.clip = wind;
        Apply(); ambience.Play(); SetStage(0);
    }

    AudioSource Voice(bool loop)
    {
        var source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false; source.loop = loop;
        return source;
    }

    static AudioClip Generate(string label, float seconds, Func<float, float> sample)
    {
        const int rate = 22050;
        float[] samples = new float[Mathf.RoundToInt(seconds * rate)];
        for (int i = 0; i < samples.Length; i++) samples[i] = sample((float)i / rate);
        var clip = AudioClip.Create(label, samples.Length, 1, rate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    public void SetStage(int xp)
    {
        int next = xp < 750 ? 0 : xp < 1800 ? 1 : 2;
        if (stage == next) return;
        stage = next;
        if (stageMusic != null && next < stageMusic.Length && stageMusic[next] != null)
            music.clip = stageMusic[next];
        else
        {
            if (tunes[next] == null)
            {
                int[] notes = { 0, 4, 7, 12, 9, 7, 4, 2 };
                tunes[next] = Generate("Studio theme " + next, 8f, t =>
                {
                    int beat = Mathf.Min(7, (int)t);
                    float time = t - beat;
                    float f = 196f * Mathf.Pow(2, notes[(beat + 2 * next) % 8] / 12f);
                    float env = Mathf.Min(1, time * 40) * Mathf.Exp(-4 * time) * Mathf.Min(1, (1 - time) * 30);
                    return .18f * env * (Mathf.Sin(2 * Mathf.PI * f * time)
                        + .18f * next * Mathf.Sin(3 * Mathf.PI * f * time));
                });
            }
            music.clip = tunes[next];
        }
        music.Play();
    }

    public void SetGain(StudioChannel channel, float value)
    {
        gains[(int)channel] = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat("studio.volume." + channel, gains[(int)channel]);
        Apply();
    }

    void Apply()
    {
        AudioListener.volume = Gain(StudioChannel.Master);
        music.volume = Gain(StudioChannel.Music);
        ambience.volume = Gain(StudioChannel.Ambience);
        ui.volume = Gain(StudioChannel.Interface);
    }

    public void Tap() => ui.PlayOneShot(click);

    void OnDestroy()
    {
        if (tunes != null) foreach (var tune in tunes) if (tune != null) Destroy(tune);
        if (wind != null && roomTone == null) Destroy(wind);
        if (click != null && buttonClick == null) Destroy(click);
    }
}
