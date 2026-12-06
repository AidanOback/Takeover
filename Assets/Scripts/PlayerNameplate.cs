using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

// The name over a player's head (their username from PlayerProfile) and the bars that show they are talking.
public sealed class PlayerNameplate : NetworkBehaviour
{
    public readonly NetworkVariable<int> PlayerNumber = new NetworkVariable<int>(0);
    // Sent by the owner when they join or rename themselves; the server tidies it and keeps it unique.
    public readonly NetworkVariable<FixedString32Bytes> Username = new NetworkVariable<FixedString32Bytes>(default);
    public string DisplayName => Username.Value.Length > 0 ? Username.Value.ToString() : "Player " + PlayerNumber.Value;
    public bool Speaking => GameVoiceChat.Instance != null && GameVoiceChat.Instance.IsSpeaking(Team.IdOf(this));
    private GameObject plate, waveform;
    private Text username;
    private Text redSplit, cyanSplit;
    private System.Random glitchRandom;
    private float nextGlitchTime;
    private readonly RectTransform[] bars = new RectTransform[4];
    private Camera viewer;
    private Vector3 localAnchor;
    private static readonly Color VoiceColor = new Color(0.3f, 0.95f, 0.78f);

    // Runs when the player appears on the network. The host gives it a player number; your own player sends its name.
    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            int highest = 0;
            foreach (var player in NetworkManager.SpawnManager.PlayerObjects)
            {
                var other = player.GetComponent<PlayerNameplate>();
                if (other != null && other != this) highest = Mathf.Max(highest, other.PlayerNumber.Value);
            }
            PlayerNumber.Value = highest + 1;
        }
        // (A bot is named by the host when it is spawned, and has a name tag on the host's screen too.)
        if (Team.IsMine(this))
        {
            SubmitName();
            PlayerProfile.Changed += SubmitName;
        }
        if (!IsClient || Team.IsMine(this)) return;
        float headHeight = 1.4f;
        Bounds antennaBounds = default;
        bool hasAntenna = false;
        foreach (var renderer in GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled) continue;
            headHeight = Mathf.Max(headHeight, renderer.bounds.max.y - transform.position.y + 0.28f);
            if (!renderer.name.StartsWith("Antenna")) continue;
            if (hasAntenna) antennaBounds.Encapsulate(renderer.bounds);
            else { antennaBounds = renderer.bounds; hasAntenna = true; }
        }
        if (hasAntenna) headHeight = transform.InverseTransformPoint(antennaBounds.center).y;
        plate = new GameObject("Player name and voice", typeof(RectTransform), typeof(Canvas));
        plate.transform.SetParent(transform, false);
        plate.transform.localPosition = Vector3.up * headHeight;
        localAnchor = plate.transform.localPosition;
        plate.transform.localScale = Vector3.one * 0.007f;
        ((RectTransform)plate.transform).sizeDelta = new Vector2(200, 76);
        plate.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        var textObject = new GameObject("Username", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        textObject.transform.SetParent(plate.transform, false);
        username = textObject.GetComponent<Text>();
        username.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        username.fontSize = 24; username.alignment = TextAnchor.MiddleCenter;
        username.color = Color.white; username.raycastTarget = false;
        username.rectTransform.sizeDelta = new Vector2(200, 38);
        var shadow = textObject.AddComponent<Shadow>(); shadow.effectDistance = new Vector2(1.5f, -1.5f);
        redSplit = Instantiate(username, plate.transform);
        redSplit.name = "Username red split";
        redSplit.transform.SetSiblingIndex(username.transform.GetSiblingIndex());
        redSplit.color = new Color(1f, 0.15f, 0.35f, 0.7f);
        cyanSplit = Instantiate(username, plate.transform);
        cyanSplit.name = "Username cyan split";
        cyanSplit.transform.SetSiblingIndex(username.transform.GetSiblingIndex());
        cyanSplit.color = new Color(0.15f, 0.95f, 1f, 0.7f);
        redSplit.gameObject.SetActive(false);
        cyanSplit.gameObject.SetActive(false);
        glitchRandom = new System.Random(unchecked((int)NetworkObjectId * 397 + 17));
        waveform = new GameObject("Speaking waveform", typeof(RectTransform));
        waveform.transform.SetParent(plate.transform, false);
        ((RectTransform)waveform.transform).anchoredPosition = new Vector2(0, 32);
        for (int i = 0; i < bars.Length; i++)
        {
            var bar = new GameObject("Voice bar " + i, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            bar.transform.SetParent(waveform.transform, false);
            bars[i] = (RectTransform)bar.transform;
            bars[i].anchoredPosition = new Vector2((i - 1.5f) * 9, 0);
            bars[i].sizeDelta = new Vector2(5, 10);
            var image = bar.GetComponent<Image>(); image.color = VoiceColor; image.raycastTarget = false;
        }
        waveform.SetActive(false);
    }
    // Every frame: turn the name to face the camera and show the talking bars.
    private void LateUpdate()
    {
        if (plate == null) return;
        if (viewer == null || !viewer.isActiveAndEnabled)
        {
            viewer = Camera.main;
            if (viewer == null || !viewer.isActiveAndEnabled)
                foreach (var camera in Camera.allCameras) if (camera.isActiveAndEnabled) { viewer = camera; break; }
        }
        if (viewer != null)
        {
            Vector3 anchor = transform.TransformPoint(localAnchor);
            Vector3 towardViewer = viewer.transform.position - anchor;
            towardViewer.y = 0;
            // Keep the antenna from covering letters at the new, lower height.
            plate.transform.position = anchor + towardViewer.normalized * 0.3f;
        }
        bool visible = IsSpawned && viewer != null &&
            Vector3.Distance(viewer.transform.position, plate.transform.position) < 35 &&
            Vector3.Dot(viewer.transform.forward, plate.transform.position - viewer.transform.position) > 0;
        plate.SetActive(visible);
        if (!visible) return;
        plate.transform.rotation = viewer.transform.rotation;
        UpdateUsernameEffect();
        waveform.SetActive(Speaking);
        if (!Speaking) return;
        float volume = Mathf.Clamp01(GameVoiceChat.Instance.SpeakingLevel(Team.IdOf(this)) * 8);
        for (int i = 0; i < bars.Length; i++)
            bars[i].sizeDelta = new Vector2(5, 7 + (10 + volume * 12) * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 16 + i * 1.7f)));
    }
    // Makes the name flicker while the body is possessed.
    private void UpdateUsernameEffect()
    {
        var possession = PossessionManager.Instance;
        bool glitching = possession != null && possession.IsSpawned && !PossessionManager.HardModeOn &&
            possession.Phase.Value != PossessionManager.PossessionPhase.None;
        if (!glitching)
        {
            username.text = DisplayName;
            username.color = Color.white;
            username.rectTransform.anchoredPosition = Vector2.zero;
            redSplit.gameObject.SetActive(false);
            cyanSplit.gameObject.SetActive(false);
            nextGlitchTime = 0;
            return;
        }
        if (Time.unscaledTime < nextGlitchTime) return;
        nextGlitchTime = Time.unscaledTime + 0.055f + (float)glitchRandom.NextDouble() * 0.07f;
        // Hide every character and the original name's length throughout possession.
        char[] text = new char[8];
        const string noise = "!#$%&?*+=~^";
        for (int i = 0; i < text.Length; i++)
            text[i] = noise[glitchRandom.Next(noise.Length)];
        username.text = new string(text);
        username.color = glitchRandom.Next(5) == 0 ? new Color(1f, 0.65f, 0.7f, 0.65f) : Color.white;
        Vector2 jitter = new Vector2(glitchRandom.Next(-6, 7), glitchRandom.Next(-2, 3));
        username.rectTransform.anchoredPosition = jitter;
        redSplit.text = cyanSplit.text = username.text;
        redSplit.rectTransform.anchoredPosition = jitter + new Vector2(glitchRandom.Next(3, 8), 1);
        cyanSplit.rectTransform.anchoredPosition = jitter - new Vector2(glitchRandom.Next(3, 8), 1);
        redSplit.gameObject.SetActive(true);
        cyanSplit.gameObject.SetActive(true);
    }
    // Removes the name tag when the player leaves the network.
    public override void OnNetworkDespawn()
    {
        PlayerProfile.Changed -= SubmitName;
        if (plate != null) Destroy(plate);
    }

    // Sends your name to the host.
    private void SubmitName() { if (IsSpawned && Team.IsMine(this)) SetNameRpc(PlayerProfile.Name); }

    // Host: cleans up the name and adds a number if someone else already has it.
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void SetNameRpc(FixedString32Bytes wanted)
    {
        string name = PlayerProfile.Clean(wanted.ToString());
        if (name == "") return;
        // Two players with the same name: the later one gets a number.
        string unique = name;
        for (int n = 2; n < 20 && NameTaken(unique); n++)
        {
            string suffix = " " + n;
            unique = (name.Length + suffix.Length > PlayerProfile.MaxLength ? name.Substring(0, PlayerProfile.MaxLength - suffix.Length) : name) + suffix;
        }
        Username.Value = unique;
    }

    // Is another player already using this name?
    private bool NameTaken(string name)
    {
        foreach (var player in NetworkManager.SpawnManager.PlayerObjects)
        {
            var other = player != null ? player.GetComponent<PlayerNameplate>() : null;
            if (other != null && other != this && other.Username.Value.ToString() == name) return true;
        }
        return false;
    }
}
