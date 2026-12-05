using System;

// Packs voice into small packets and unpacks it again (a simple, old phone-style method called ADPCM).
// Every packet can be unpacked by itself, so one lost packet never garbles the next one.
public static class VoiceCodec
{
    public const int SampleRate = 16000;
    public const int FrameSamples = 256;
    public const int PacketBytes = 3 + FrameSamples / 2;
    private static readonly int[] IndexDelta = { -1, -1, -1, -1, 2, 4, 6, 8 };
    private static readonly int[] Steps = {
        7,8,9,10,11,12,13,14,16,17,19,21,23,25,28,31,34,37,41,45,50,55,60,66,73,80,
        88,97,107,118,130,143,157,173,190,209,230,253,279,307,337,371,408,449,494,544,
        598,658,724,796,876,963,1060,1166,1282,1411,1552,1707,1878,2066,2272,2499,
        2749,3024,3327,3660,4026,4428,4871,5358,5894,6484,7132,7845,8630,9493,10442,
        11487,12635,13899,15289,16818,18500,20350,22385,24623,27086,29794,32767 };
    private static int Clamp(int value, int low, int high) => Math.Min(high, Math.Max(low, value));
    public static bool IsNewer(ushort sequence, ushort previous) => (short)(sequence - previous) > 0;
    // Squeezes one short piece of sound into a small packet to send. Each sample is stored as "how much it changed".
    public static byte[] Encode(float[] samples)
    {
        if (samples == null || samples.Length != FrameSamples) throw new ArgumentException("Expected one voice frame.");
        var bytes = new byte[PacketBytes];
        int predictor = Clamp((int)(samples[0] * 32767), -32768, 32767), index = 40;
        bytes[0] = (byte)predictor; bytes[1] = (byte)(predictor >> 8); bytes[2] = (byte)index;
        for (int i = 1; i < FrameSamples; i++)
        {
            int difference = Clamp((int)(samples[i] * 32767), -32768, 32767) - predictor;
            int nibble = difference < 0 ? 8 : 0; difference = Math.Abs(difference);
            int step = Steps[index];
            if (difference >= step) { nibble |= 4; difference -= step; }
            if (difference >= (step >> 1)) { nibble |= 2; difference -= step >> 1; }
            if (difference >= (step >> 2)) nibble |= 1;
            DecodeNibble(nibble, ref predictor, ref index);
            int offset = 3 + (i - 1) / 2;
            bytes[offset] |= (byte)(nibble << (((i - 1) % 2) * 4));
        }
        return bytes;
    }
    // Turns a packet back into sound. Returns nothing if the packet looks wrong.
    public static float[] Decode(byte[] bytes)
    {
        if (bytes == null || bytes.Length != PacketBytes || bytes[2] > 88) return null;
        var samples = new float[FrameSamples];
        int predictor = (short)(bytes[0] | bytes[1] << 8), index = bytes[2];
        samples[0] = predictor / 32768f;
        for (int i = 1; i < FrameSamples; i++)
        {
            int nibble = (bytes[3 + (i - 1) / 2] >> (((i - 1) % 2) * 4)) & 15;
            DecodeNibble(nibble, ref predictor, ref index);
            samples[i] = predictor / 32768f;
        }
        return samples;
    }
    // Undoes one stored change to get the next sample.
    private static void DecodeNibble(int nibble, ref int predictor, ref int index)
    {
        int step = Steps[index], delta = step >> 3;
        if ((nibble & 4) != 0) delta += step;
        if ((nibble & 2) != 0) delta += step >> 1;
        if ((nibble & 1) != 0) delta += step >> 2;
        predictor = Clamp(predictor + ((nibble & 8) == 0 ? delta : -delta), -32768, 32767);
        index = Clamp(index + IndexDelta[nibble & 7], 0, 88);
    }
}

// Adaptive spectral suppression with overlap-add, high-pass rumble removal,
// a soft noise gate and a limiter. This is local DSP, requiring no voice service.
public sealed class VoiceNoiseSuppressor
{
    private const int Hop = VoiceCodec.FrameSamples, Size = Hop * 2;
    private readonly double[] real = new double[Size], imaginary = new double[Size];
    private readonly float[] previous = new float[Hop], tail = new float[Hop];
    private readonly double[] noise = new double[Size], gains = new double[Size];
    private float lastInput, lastHighPass, gate = 1;
    private int frames, hangover;
    // Starts with no noise removal learned yet.
    public VoiceNoiseSuppressor() { for (int i = 0; i < Size; i++) gains[i] = 1; }
    // Cleans up one piece of microphone sound: learns what the background sounds like and turns it down.
    public void Process(float[] samples, bool suppress)
    {
        double power = 0;
        for (int i = 0; i < Hop; i++)
        {
            float input = samples[i];
            float highPass = input - lastInput + 0.965f * lastHighPass;
            lastInput = input; lastHighPass = highPass;
            real[i] = previous[i] * Window(i);
            real[i + Hop] = highPass * Window(i + Hop);
            previous[i] = highPass;
            power += highPass * highPass;
            imaginary[i] = imaginary[i + Hop] = 0;
        }
        Transform(false);
        for (int i = 0; i < Size; i++)
        {
            double energy = real[i] * real[i] + imaginary[i] * imaginary[i];
            if (frames == 0) noise[i] = energy * 0.5 + 0.000001;
            double rate = energy < noise[i] ? 0.15 : energy < noise[i] * 2.5 ? 0.02 : 0.0003;
            noise[i] += rate * (energy - noise[i]);
            double target = suppress ? Math.Max(0.12, Math.Sqrt(Math.Max(0, 1 - 1.7 * noise[i] / (energy + 0.0000001)))) : 1;
            gains[i] = 0.65 * gains[i] + 0.35 * target;
            real[i] *= gains[i]; imaginary[i] *= gains[i];
        }
        Transform(true);
        float rms = (float)Math.Sqrt(power / Hop);
        if (rms > 0.009f) hangover = 14;
        else if (hangover > 0) hangover--;
        float targetGate = !suppress || hangover > 0 ? 1 : Math.Min(1, rms / 0.009f);
        gate += (targetGate > gate ? 0.8f : 0.12f) * (targetGate - gate);
        for (int i = 0; i < Hop; i++)
        {
            float sample = ((float)real[i] * Window(i) + tail[i]) * gate;
            samples[i] = Math.Max(-0.95f, Math.Min(0.95f, sample));
            tail[i] = (float)real[i + Hop] * Window(i + Hop);
        }
        frames++;
    }
    private static float Window(int index) => (float)Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * index / Size));
    // Splits sound into its pitches, or puts the pitches back together into sound.
    private void Transform(bool inverse)
    {
        for (int i = 1, j = 0; i < Size; i++)
        {
            int bit = Size >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
            }
        }
        for (int length = 2; length <= Size; length <<= 1)
        {
            double angle = (inverse ? 2 : -2) * Math.PI / length;
            double wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (int start = 0; start < Size; start += length)
            {
                double ur = 1, ui = 0;
                for (int j = 0; j < length / 2; j++)
                {
                    int a = start + j, b = a + length / 2;
                    double br = real[b] * ur - imaginary[b] * ui, bi = real[b] * ui + imaginary[b] * ur;
                    real[b] = real[a] - br; imaginary[b] = imaginary[a] - bi;
                    real[a] += br; imaginary[a] += bi;
                    double next = ur * wr - ui * wi; ui = ur * wi + ui * wr; ur = next;
                }
            }
        }
        if (inverse) for (int i = 0; i < Size; i++) { real[i] /= Size; imaginary[i] /= Size; }
    }
}
