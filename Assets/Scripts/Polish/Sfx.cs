using System.Collections.Generic;
using UnityEngine;

// Procedurally generated sound effects, so the game has audio without imported sound files.
public static class Sfx
{
    // Every sound the game can play.
    public enum Id { Click, Chime, Sizzle, Whoosh, Clunk, Ping, Error, Fanfare, GameOver, Rumble, Tick, UiClick, Pickup }
    private const int Rate = 44100;
    private static readonly Dictionary<Id, AudioClip> clips = new Dictionary<Id, AudioClip>();
    private static readonly System.Random noise = new System.Random(1234);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => clips.Clear();

    // Plays a sound at a place in the world. It gets quieter the further away you are.
    public static void Play(Id id, Vector3 position, float volume = 1f)
    {
        var clip = Get(id);
        if (clip == null) return;
        var go = new GameObject("Sfx " + id);
        go.transform.position = position;
        var source = go.AddComponent<AudioSource>();
        source.clip = clip; source.volume = volume; source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear; source.minDistance = 3f; source.maxDistance = 45f;
        source.Play();
        Object.Destroy(go, clip.length + 0.1f);
    }

    // Plays a sound at the same volume wherever you are (menus, win and lose).
    public static void Play2D(Id id, float volume = 1f)
    {
        var clip = Get(id);
        if (clip == null) return;
        var go = new GameObject("Sfx2D " + id);
        Object.DontDestroyOnLoad(go);
        var source = go.AddComponent<AudioSource>();
        source.clip = clip; source.volume = volume; source.spatialBlend = 0f;
        source.Play();
        Object.Destroy(go, clip.length + 0.1f);
    }

    // The clip for a sound. It is made the first time it is asked for, then kept.
    public static AudioClip Get(Id id)
    {
        if (clips.TryGetValue(id, out var cached) && cached != null) return cached;
        float[] data = Generate(id);
        var clip = AudioClip.Create("Sfx_" + id, data.Length, 1, Rate, false);
        clip.SetData(data, 0);
        clips[id] = clip;
        return clip;
    }

    // Builds the wave for each sound from simple tones and noise. No audio files are used.
    private static float[] Generate(Id id)
    {
        switch (id)
        {
            case Id.Click: return Tone(0.06f, 520, 0.5f, square: true, decay: 60);
            case Id.UiClick: return Tone(0.05f, 880, 0.35f, square: false, decay: 70);
            case Id.Tick: return Tone(0.035f, 1400, 0.25f, square: true, decay: 120);
            case Id.Pickup: return Notes(new[] { 784f, 1175f }, 0.07f, 0.4f);
            case Id.Chime: return Notes(new[] { 660f, 880f, 1320f }, 0.12f, 0.45f, tail: 0.5f);
            case Id.Ping: return Tone(0.18f, 1046, 0.4f, square: false, decay: 18);
            case Id.Error: return Notes(new[] { 330f, 220f }, 0.12f, 0.35f, square: true);
            case Id.Fanfare: return Notes(new[] { 523f, 659f, 784f, 1046f, 784f, 1046f }, 0.14f, 0.45f, tail: 0.8f);
            case Id.GameOver: return Notes(new[] { 392f, 330f, 262f, 196f }, 0.22f, 0.45f, square: true, tail: 0.6f);
            case Id.Sizzle: return Sizzle();
            case Id.Whoosh: return Whoosh();
            case Id.Clunk: return Clunk();
            case Id.Rumble: return Rumble();
        }
        return new float[1];
    }

    private static float Rand() => (float)(noise.NextDouble() * 2 - 1);

    // One beep: a single pitch that fades out.
    private static float[] Tone(float seconds, float freq, float amp, bool square, float decay)
    {
        var data = new float[(int)(Rate * seconds)];
        for (int i = 0; i < data.Length; i++)
        {
            float t = (float)i / Rate;
            float wave = Mathf.Sin(2 * Mathf.PI * freq * t);
            if (square) wave = Mathf.Sign(wave) * 0.6f;
            data[i] = wave * amp * Mathf.Exp(-t * decay) * Mathf.Clamp01(i / 60f);
        }
        return data;
    }

    // A short tune: several pitches one after another.
    private static float[] Notes(float[] freqs, float noteSeconds, float amp, bool square = false, float tail = 0.2f)
    {
        int noteLength = (int)(Rate * noteSeconds);
        var data = new float[noteLength * freqs.Length + (int)(Rate * tail)];
        for (int n = 0; n < freqs.Length; n++)
        {
            int start = n * noteLength;
            float ring = n == freqs.Length - 1 ? noteSeconds + tail : noteSeconds * 1.6f;
            int length = Mathf.Min((int)(Rate * ring), data.Length - start);
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / Rate;
                float wave = Mathf.Sin(2 * Mathf.PI * freqs[n] * t) + 0.3f * Mathf.Sin(4 * Mathf.PI * freqs[n] * t);
                if (square) wave = Mathf.Sign(wave) * 0.5f;
                data[start + i] += wave * amp * 0.75f * Mathf.Exp(-t * 5f) * Mathf.Clamp01(i / 80f);
            }
        }
        return data;
    }

    // The hiss of something landing in lava.
    private static float[] Sizzle()
    {
        var data = new float[(int)(Rate * 0.9f)];
        float low = 0;
        for (int i = 0; i < data.Length; i++)
        {
            float t = (float)i / Rate;
            float n = Rand();
            low += (n - low) * 0.35f;
            float crackle = noise.NextDouble() < 0.004 ? Rand() * 0.9f : 0;
            float thump = Mathf.Sin(2 * Mathf.PI * 70 * t) * Mathf.Exp(-t * 14) * 0.8f;
            data[i] = ((n - low) * 0.35f + crackle) * Mathf.Exp(-t * 3.5f) + thump;
        }
        return data;
    }

    // A rush of air.
    private static float[] Whoosh()
    {
        var data = new float[(int)(Rate * 0.55f)];
        float filtered = 0;
        for (int i = 0; i < data.Length; i++)
        {
            float t = (float)i / data.Length;
            float cutoff = Mathf.Lerp(0.02f, 0.4f, t);
            filtered += (Rand() - filtered) * cutoff;
            data[i] = filtered * Mathf.Sin(Mathf.PI * t) * 0.9f;
        }
        return data;
    }

    // A low, heavy knock.
    private static float[] Clunk()
    {
        var data = new float[(int)(Rate * 0.4f)];
        for (int i = 0; i < data.Length; i++)
        {
            float t = (float)i / Rate;
            data[i] = (Mathf.Sin(2 * Mathf.PI * 95 * t) * 0.8f + Rand() * 0.25f * Mathf.Exp(-t * 40)) * Mathf.Exp(-t * 9);
        }
        return data;
    }

    // A deep rumble that can loop.
    private static float[] Rumble()
    {
        // Seamless-ish loop of brown noise with a slow swell.
        var data = new float[Rate * 3];
        float brown = 0;
        for (int i = 0; i < data.Length; i++)
        {
            brown = Mathf.Clamp(brown + Rand() * 0.02f, -1, 1) * 0.998f;
            float t = (float)i / data.Length;
            float bubble = noise.NextDouble() < 0.0006 ? Rand() * 0.3f : 0;
            data[i] = brown * 0.8f * (0.75f + 0.25f * Mathf.Sin(2 * Mathf.PI * t)) + bubble;
        }
        int fade = Rate / 10;
        for (int i = 0; i < fade; i++)
        {
            float k = (float)i / fade;
            data[i] *= k; data[data.Length - 1 - i] *= k;
        }
        return data;
    }
}
