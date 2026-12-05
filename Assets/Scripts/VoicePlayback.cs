using System;
using UnityEngine;

// Plays one remote player's voice. Sound arrives in pieces and waits in a short queue until the speaker needs it.
// The sound system reads the queue from its own thread, so the queue is locked while either side touches it.
public sealed class VoicePlayback : MonoBehaviour
{
    private readonly float[] ring = new float[VoiceCodec.SampleRate];
    private readonly object sync = new object();
    private int read, write, count;
    private bool primed, hasSequence;
    private ushort lastSequence;
    private AudioClip clip;
    private volatile bool muted;
    private float resamplePosition, sampleStep;
    // Creates the speaker for one remote player's voice.
    public void Initialize()
    {
        var source = gameObject.AddComponent<AudioSource>();
        sampleStep = VoiceCodec.SampleRate / (float)AudioSettings.outputSampleRate;
        clip = AudioClip.Create("Remote voice", VoiceCodec.SampleRate, 1, VoiceCodec.SampleRate, false);
        source.clip = clip; source.loop = true; source.spatialBlend = 0; source.playOnAwake = false;
        source.ignoreListenerPause = true;
        source.Play();
    }
    // Mutes or unmutes this voice. Muting also throws away what was waiting to play.
    public void SetMuted(bool value)
    {
        muted = value;
        if (value) lock (sync) { read = write = count = 0; primed = false; hasSequence = false; }
    }
    // Adds a piece of voice to the queue. Pieces that arrive late or twice are dropped.
    public bool Enqueue(ushort sequence, float[] samples)
    {
        if (muted || samples == null) return false;
        lock (sync)
        {
            if (hasSequence && !VoiceCodec.IsNewer(sequence, lastSequence)) return false;
            int gap = hasSequence ? (ushort)(sequence - lastSequence) : 1;
            if (gap > 8 || count > VoiceCodec.SampleRate / 5) { read = write = count = 0; primed = false; }
            else if (gap > 1)
                for (int i = 0; i < Math.Min(gap - 1, 3) * VoiceCodec.FrameSamples; i++) Push(0);
            foreach (float sample in samples) Push(sample);
            lastSequence = sequence; hasSequence = true;
            return true;
        }
    }
    // Adds one sample. When the queue is full the oldest sample is dropped.
    private void Push(float value)
    {
        ring[write] = value; write = (write + 1) % ring.Length;
        if (count == ring.Length) read = (read + 1) % ring.Length; else count++;
    }
    // Called by the sound system when it needs more sound: hands it the next samples from the queue.
    private void OnAudioFilterRead(float[] data, int channels)
    {
        Array.Clear(data, 0, data.Length);
        if (muted) return;
        lock (sync)
        {
            if (!primed && count >= VoiceCodec.FrameSamples * 3) primed = true;
            if (!primed) return;
            for (int i = 0; i < data.Length && count > 1; i += channels)
            {
                float sample = ring[read] + (ring[(read + 1) % ring.Length] - ring[read]) * resamplePosition;
                for (int channel = 0; channel < channels; channel++) data[i + channel] = sample;
                resamplePosition += sampleStep;
                while (resamplePosition >= 1 && count > 0)
                { read = (read + 1) % ring.Length; count--; resamplePosition -= 1; }
            }
            if (count <= 1) { primed = false; resamplePosition = 0; }
        }
    }
    // Frees the clip when this is destroyed.
    private void OnDestroy() { muted = true; if (clip != null) Destroy(clip); }
}
