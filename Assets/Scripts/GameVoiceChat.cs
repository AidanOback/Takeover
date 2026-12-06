using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

// Voice chat. Records your microphone, sends it to the host, and the host passes it on to everyone else.
[RequireComponent(typeof(NetworkManager))]
public sealed class GameVoiceChat : MonoBehaviour
{
    private const string Uplink = "Takeover.Voice.Up.v1", Downlink = "Takeover.Voice.Down.v1";
    public static GameVoiceChat Instance { get; private set; }
    // Everyone is muted during a possession, except in hard mode, where only the ghost is (GhostSilenced).
    public static bool PossessionMuted => PossessionManager.Instance != null && PossessionManager.Instance.IsSpawned &&
        !PossessionManager.HardModeOn && PossessionManager.Instance.Phase.Value != PossessionManager.PossessionPhase.None;
    private static uint Epoch => PossessionManager.Instance != null && PossessionManager.Instance.IsSpawned ?
        PossessionManager.Instance.VoiceEpoch.Value : 0;
    public bool VoiceEnabled { get; private set; } = true;
    public bool NoiseSuppression { get; private set; } = true;
    public string SelectedDevice { get; private set; } = "";
    public float InputLevel { get; private set; }
    public string CaptureError => captureError;
    private const float SpeakingThreshold = 0.004f;
    private readonly Dictionary<ulong, float> speakingUntil = new Dictionary<ulong, float>();
    private readonly Dictionary<ulong, float> speakingLevels = new Dictionary<ulong, float>();
    // Is this player talking right now? (Shown above their head.)
    public bool IsSpeaking(ulong client) => VoiceEnabled && !PossessionMuted &&
        speakingUntil.TryGetValue(client, out float until) && Time.unscaledTime < until;
    public float SpeakingLevel(ulong client) => IsSpeaking(client) && speakingLevels.TryGetValue(client, out float level) ? level : 0;
    // Notes that a player made a sound loud enough to count as talking.
    private void RecordSpeech(ulong client, float level)
    {
        if (level < SpeakingThreshold) return;
        speakingUntil[client] = Time.unscaledTime + 0.2f;
        speakingLevels[client] = level;
    }
    public int SentPackets { get; private set; }
    public int ReceivedPackets { get; private set; }
    public int RelayedPackets { get; private set; }
    public string Status => !VoiceEnabled ? "Voice off" : PossessionMuted ? "Voice blocked • possession in progress" :
        manager == null || !manager.IsListening ? "Voice ready • connect to talk" : !manager.IsClient ? "Voice relay active" :
        !manager.IsConnectedClient ? "Voice connecting…" : captureError != "" ? captureError :
        microphoneClip == null ? "Starting microphone…" : "Voice on • open microphone";
    private NetworkManager manager;
    private CustomMessagingManager messages;
    private AudioClip microphoneClip;
    private string recordingDevice;
    private float[] raw;
    private readonly float[] frame = new float[VoiceCodec.FrameSamples];
    private int readPosition, captureFrames;
    private ushort sequence;
    private float nextAttempt, nextDeviceCheck;
    private string captureError = "";
    private VoiceNoiseSuppressor processor = new VoiceNoiseSuppressor();
    private readonly Dictionary<ulong, VoicePlayback> speakers = new Dictionary<ulong, VoicePlayback>();
    private readonly Dictionary<ulong, float> rateStart = new Dictionary<ulong, float>();
    private readonly Dictionary<ulong, int> rateCount = new Dictionary<ulong, int>();
    private bool lastMuted;
    private uint lastEpoch;

    // Sets this as the voice chat and reads the saved voice settings.
    private void Awake()
    {
        Instance = this;
        manager = GetComponent<NetworkManager>();
        VoiceEnabled = PlayerPrefs.GetInt("Takeover.Voice.Enabled", 1) != 0;
        NoiseSuppression = PlayerPrefs.GetInt("Takeover.Voice.Suppression", 1) != 0;
        SelectedDevice = PlayerPrefs.GetString("Takeover.Voice.Microphone", "");
        manager.OnClientDisconnectCallback += OnDisconnected;
    }
    // Turns voice chat on or off and remembers the choice.
    public void SetVoiceEnabled(bool enabled)
    {
        VoiceEnabled = enabled;
        PlayerPrefs.SetInt("Takeover.Voice.Enabled", enabled ? 1 : 0); PlayerPrefs.Save();
        StopCapture(); ClearPlayback(); nextAttempt = 0;
    }
    // Turns background-noise removal on or off and remembers the choice.
    public void SetNoiseSuppression(bool enabled)
    {
        NoiseSuppression = enabled;
        PlayerPrefs.SetInt("Takeover.Voice.Suppression", enabled ? 1 : 0); PlayerPrefs.Save();
        processor = new VoiceNoiseSuppressor();
    }
    // Chooses which microphone to use and remembers the choice.
    public void SelectMicrophone(string device)
    {
        SelectedDevice = device ?? "";
        PlayerPrefs.SetString("Takeover.Voice.Microphone", SelectedDevice); PlayerPrefs.Save();
        StopCapture(); nextAttempt = 0;
    }
    // Every frame: start or stop the microphone as needed, and send off whatever was recorded since last time.
    private void Update()
    {
        if (manager.IsListening && messages == null && manager.CustomMessagingManager != null)
        {
            messages = manager.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(Uplink, OnUplink);
            messages.RegisterNamedMessageHandler(Downlink, OnDownlink);
        }
        if (!manager.IsListening)
        {
            Unregister(); StopCapture(); ClearPlayback(); return;
        }
        bool muted = PossessionMuted || !VoiceEnabled || PossessionManager.GhostSilenced(manager.LocalClientId);
        if (muted != lastMuted || Epoch != lastEpoch)
        {
            lastMuted = muted; lastEpoch = Epoch;
            StopCapture(); ClearPlayback(); nextAttempt = 0;
        }
        bool canCapture = manager.IsClient && manager.IsConnectedClient && !muted && !Application.isBatchMode;
        if (!canCapture) { StopCapture(); return; }
        if (Time.unscaledTime >= nextDeviceCheck)
        {
            nextDeviceCheck = Time.unscaledTime + 2;
            if (microphoneClip != null && (!Microphone.IsRecording(recordingDevice) ||
                (!string.IsNullOrEmpty(recordingDevice) && Array.IndexOf(Microphone.devices, recordingDevice) < 0)))
                StopCapture();
        }
        if (microphoneClip == null)
        {
            if (Time.unscaledTime >= nextAttempt) StartCapture();
            return;
        }
        int position = Microphone.GetPosition(recordingDevice);
        if (position < 0) return;
        int available = (position - readPosition + microphoneClip.samples) % microphoneClip.samples;
        // A stalled frame must not send a second of stale speech in a burst.
        if (available > microphoneClip.frequency / 4)
        { readPosition = (position - captureFrames + microphoneClip.samples) % microphoneClip.samples; available = captureFrames; }
        int packets = 0;
        while (available >= captureFrames && packets++ < 8)
        {
            if (!microphoneClip.GetData(raw, readPosition)) break;
            readPosition = (readPosition + captureFrames) % microphoneClip.samples;
            available -= captureFrames;
            for (int i = 0; i < frame.Length; i++)
            {
                float source = i * (captureFrames - 1f) / (frame.Length - 1);
                int left = (int)source, right = Math.Min(left + 1, captureFrames - 1);
                float sample = 0;
                for (int channel = 0; channel < microphoneClip.channels; channel++)
                    sample += Mathf.Lerp(raw[left * microphoneClip.channels + channel], raw[right * microphoneClip.channels + channel], source - left);
                frame[i] = sample / microphoneClip.channels;
            }
            processor.Process(frame, NoiseSuppression);
            float power = 0;
            foreach (float sample in frame) power += sample * sample;
            InputLevel = Mathf.Sqrt(power / frame.Length);
            RecordSpeech(manager.LocalClientId, InputLevel);
            sequence++;
            if (InputLevel < 0.0008f) continue;
            var encoded = VoiceCodec.Encode(frame);
            if (manager.IsServer) Relay(manager.LocalClientId, Epoch, sequence, encoded);
            else
            {
                using var writer = new FastBufferWriter(VoiceCodec.PacketBytes + 6, Allocator.Temp);
                writer.WriteValueSafe(Epoch); writer.WriteValueSafe(sequence); writer.WriteBytesSafe(encoded);
                messages.SendNamedMessage(Uplink, NetworkManager.ServerClientId, writer, NetworkDelivery.Unreliable);
            }
            SentPackets++;
        }
    }
    // Starts recording from the microphone. If it fails it tries again a few seconds later.
    private void StartCapture()
    {
        nextAttempt = Time.unscaledTime + 3;
        var devices = Microphone.devices;
        if (devices.Length == 0) { captureError = "No microphone • connect one and refresh"; return; }
        recordingDevice = string.IsNullOrEmpty(SelectedDevice) || Array.IndexOf(devices, SelectedDevice) < 0 ? null : SelectedDevice;
        try
        {
            Microphone.GetDeviceCaps(recordingDevice, out int min, out int max);
            int frequency = max == 0 ? VoiceCodec.SampleRate : Mathf.Clamp(VoiceCodec.SampleRate, Math.Max(min, 1), max);
            microphoneClip = Microphone.Start(recordingDevice, true, 1, frequency);
            if (microphoneClip == null) { captureError = "Microphone unavailable • check Windows microphone permission"; return; }
            captureFrames = Mathf.RoundToInt(microphoneClip.frequency * (float)VoiceCodec.FrameSamples / VoiceCodec.SampleRate);
            raw = new float[captureFrames * microphoneClip.channels];
            readPosition = 0; InputLevel = 0; processor = new VoiceNoiseSuppressor(); captureError = "";
        }
        catch (Exception exception)
        { captureError = "Microphone unavailable: " + exception.Message; StopCapture(); }
    }
    // Stops recording.
    private void StopCapture()
    {
        if (microphoneClip != null)
        {
            Microphone.End(recordingDevice); Destroy(microphoneClip); microphoneClip = null;
        }
        InputLevel = 0;
        if (manager != null) { speakingUntil.Remove(manager.LocalClientId); speakingLevels.Remove(manager.LocalClientId); }
    }
    // Host: a player's voice arrived. Check it looks right and is not too much at once, then pass it on.
    private void OnUplink(ulong sender, FastBufferReader reader)
    {
        if (!manager.IsServer || PossessionMuted || PossessionManager.GhostSilenced(sender) || !manager.ConnectedClients.ContainsKey(sender) ||
            reader.Length - reader.Position != VoiceCodec.PacketBytes + 6) return;
        if (!rateStart.TryGetValue(sender, out float start) || Time.unscaledTime - start >= 1)
        { rateStart[sender] = Time.unscaledTime; rateCount[sender] = 0; }
        if (++rateCount[sender] > 80) return;
        reader.ReadValueSafe(out uint epoch); reader.ReadValueSafe(out ushort number);
        if (epoch != Epoch) return;
        var bytes = new byte[VoiceCodec.PacketBytes]; reader.ReadBytesSafe(ref bytes, bytes.Length);
        if (bytes[2] > 88) return;
        Relay(sender, epoch, number, bytes);
    }
    // Host: plays the voice here and sends it to everybody except the speaker.
    private void Relay(ulong speaker, uint epoch, ushort number, byte[] bytes)
    {
        if (PossessionMuted || epoch != Epoch) return;
        Play(speaker, number, bytes);
        using var writer = new FastBufferWriter(VoiceCodec.PacketBytes + 14, Allocator.Temp);
        writer.WriteValueSafe(speaker); writer.WriteValueSafe(epoch); writer.WriteValueSafe(number); writer.WriteBytesSafe(bytes);
        foreach (ulong client in manager.ConnectedClientsIds)
            if (client != speaker && client != NetworkManager.ServerClientId)
            { messages.SendNamedMessage(Downlink, client, writer, NetworkDelivery.Unreliable); RelayedPackets++; }
    }
    // A player's voice arrived from the host: play it.
    private void OnDownlink(ulong sender, FastBufferReader reader)
    {
        if (sender != NetworkManager.ServerClientId || PossessionMuted || !VoiceEnabled ||
            reader.Length - reader.Position != VoiceCodec.PacketBytes + 14) return;
        reader.ReadValueSafe(out ulong speaker); reader.ReadValueSafe(out uint epoch); reader.ReadValueSafe(out ushort number);
        if (epoch != Epoch) return;
        var bytes = new byte[VoiceCodec.PacketBytes]; reader.ReadBytesSafe(ref bytes, bytes.Length);
        Play(speaker, number, bytes);
    }
    // Plays a piece of someone's voice from where their body stands.
    private void Play(ulong speaker, ushort number, byte[] bytes)
    {
        if (!manager.IsClient || speaker == manager.LocalClientId || !VoiceEnabled || PossessionMuted || PossessionManager.GhostSilenced(speaker)) return;
        var samples = VoiceCodec.Decode(bytes);
        if (samples == null) return;
        if (!speakers.TryGetValue(speaker, out var playback))
        {
            var obj = new GameObject("Voice • player " + speaker); obj.transform.SetParent(transform);
            playback = obj.AddComponent<VoicePlayback>(); playback.Initialize(); speakers.Add(speaker, playback);
        }
        if (!playback.Enqueue(number, samples)) return;
        float power = 0;
        foreach (float sample in samples) power += sample * sample;
        RecordSpeech(speaker, Mathf.Sqrt(power / samples.Length));
        ReceivedPackets++;
    }
    // Silences and removes every voice that is playing.
    private void ClearPlayback()
    {
        foreach (var playback in speakers.Values)
            if (playback != null) { playback.SetMuted(true); Destroy(playback.gameObject); }
        speakers.Clear();
        speakingUntil.Clear(); speakingLevels.Clear();
    }
    // A player left: remove their voice.
    private void OnDisconnected(ulong client)
    {
        if (speakers.Remove(client, out var playback) && playback != null) Destroy(playback.gameObject);
        rateCount.Remove(client); rateStart.Remove(client);
        speakingUntil.Remove(client); speakingLevels.Remove(client);
        if (client == manager.LocalClientId) { StopCapture(); ClearPlayback(); }
    }
    // Stops listening for voice messages.
    private void Unregister()
    {
        if (messages != null)
        {
            messages.UnregisterNamedMessageHandler(Uplink); messages.UnregisterNamedMessageHandler(Downlink); messages = null;
            rateStart.Clear(); rateCount.Clear();
        }
    }
    // Cleans everything up when voice chat is destroyed.
    private void OnDestroy()
    {
        StopCapture(); ClearPlayback(); Unregister();
        if (manager != null) manager.OnClientDisconnectCallback -= OnDisconnected;
        if (Instance == this) Instance = null;
    }
}
