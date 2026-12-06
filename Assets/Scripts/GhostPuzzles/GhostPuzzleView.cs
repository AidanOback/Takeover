using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// What the ghost sees and does for their task. Exists only on the possessed player's computer.
// The rings, wisps and switches are plain objects in the world, under this object. Nothing on this object may
// be a UI canvas: a canvas takes over its object's position, which is what once moved every ring and wisp far
// away from where the task counted them. The task's text and marker are on the game's HUD (GameHud).
public sealed class GhostPuzzleView : MonoBehaviour
{
    public int Seed { get; private set; }
    public GhostPuzzleManager.PuzzleKind Kind { get; private set; }

    private GhostPuzzleManager manager;
    private readonly List<GameObject> elements = new List<GameObject>();
    private readonly List<Renderer> highlights = new List<Renderer>();
    private Renderer signalOrb;
    private Light signalLight;
    private int[] sequence;
    private WorldLabel orbCounter;        // big "3, 2, 1" above the orb before the colours play
    private float signalStart;            // the orb's playback starts (with a countdown) from here
    private int signalKey = int.MinValue; // which countdown number / colour is showing (for sounds)
    private string signalStatus = "";
    private string instruction = "";
    private int lastProgress, lastMistakes;
    private float nextReport;
    private float flashSwitchUntil;
    private int flashSwitch = -1;
    private Camera ghostCamera;
    private PlayerGameplay localPlayer;
    private Light beamLight;             // a glow on the current ring / nearest wisp
    private RectTransform hudRoot, marker;
    private Text markerLabel;
    private static readonly Color Ghostly = new Color(0.55f, 0.9f, 1f);

    // Creates everything the ghost sees for the current puzzle.
    public void Build(GhostPuzzleManager owner)
    {
        manager = owner;
        Seed = owner.Seed.Value;
        Kind = owner.Kind.Value;
        lastProgress = owner.Progress.Value;
        lastMistakes = owner.Mistakes.Value;
        // This computer's own player. (Not IsOwner: the host also owns every bot's body, and reporting a ring
        // from a bot's body gets it rejected, because the bot isn't the ghost.)
        foreach (var player in FindObjectsByType<PlayerGameplay>()) if (Team.IsMine(player)) localPlayer = player;

        switch (Kind)
        {
            case GhostPuzzleManager.PuzzleKind.Rings: BuildRings(); break;
            case GhostPuzzleManager.PuzzleKind.Switches: BuildSwitches(); break;
            case GhostPuzzleManager.PuzzleKind.Wisps: BuildWisps(); break;
        }
        BuildHud();
        Sfx.Play2D(Sfx.Id.Chime, 0.5f);
        Refresh(true);
    }

    // ---------------- building ----------------
    private void BuildRings()
    {
        for (int i = 0; i < manager.Points.Count; i++)
        {
            var ring = new GameObject("Ring " + (i + 1));
            ring.transform.SetParent(transform, false);
            ring.transform.position = manager.Points[i];
            Vector3 next = i + 1 < manager.Points.Count ? manager.Points[i + 1] : manager.Points[i] + Vector3.forward;
            Vector3 face = next - manager.Points[i]; face.y = 0;
            if (face.sqrMagnitude > 0.01f) ring.transform.rotation = Quaternion.LookRotation(face.normalized);
            const int segments = 26;
            for (int s = 0; s < segments; s++)
            {
                float a = s * Mathf.PI * 2 / segments;
                var piece = RuntimeArt.Visual(PrimitiveType.Cube, ring.transform, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * GhostPuzzleManager.RingRadius,
                    new Vector3(0.42f, 0.66f, 0.42f), RuntimeArt.Glow(Ghostly, 2f));
                piece.transform.localRotation = Quaternion.Euler(0, 0, a * Mathf.Rad2Deg);
                highlights.Add(piece.GetComponent<Renderer>());
            }
            var label = new GameObject("Number").AddComponent<WorldLabel>();
            label.transform.SetParent(ring.transform, false);
            label.transform.localPosition = Vector3.up * (GhostPuzzleManager.RingRadius + 0.7f);
            label.text = (i + 1).ToString(); label.size = 0.22f; label.hideBeyond = 80f; label.color = Ghostly;
            elements.Add(ring);
        }
        BuildBeam();
    }

    // A light that sits on the current target, so it stands out from the others.
    private void BuildBeam()
    {
        var lamp = new GameObject("Target light");
        lamp.transform.SetParent(transform, false);
        beamLight = lamp.AddComponent<Light>();
        beamLight.type = LightType.Point; beamLight.color = new Color(1f, 0.85f, 0.3f); beamLight.range = 12f; beamLight.intensity = 3.5f;
    }

    // Creates the switches and their letters.
    private void BuildSwitches()
    {
        sequence = GhostPuzzleManager.Sequence(Seed);
        for (int i = 0; i < manager.Points.Count; i++)
        {
            var root = new GameObject("Switch " + GhostPuzzleManager.SwitchNames[i]);
            root.transform.SetParent(transform, false);
            root.transform.position = manager.Points[i];
            Vector3 toCenter = manager.Anchor.Value - manager.Points[i]; toCenter.y = 0;
            if (toCenter.sqrMagnitude > 0.01f) root.transform.rotation = Quaternion.LookRotation(toCenter.normalized);
            RuntimeArt.Visual(PrimitiveType.Cube, root.transform, new Vector3(0, -0.9f, 0), new Vector3(0.9f, 1.4f, 0.9f), RuntimeArt.Lit(new Color(0.2f, 0.22f, 0.28f)));
            var button = RuntimeArt.Visual(PrimitiveType.Cube, root.transform, new Vector3(0, 0.05f, 0), new Vector3(0.8f, 0.6f, 0.8f),
                RuntimeArt.Glow(GhostPuzzleManager.SwitchColors[i], 1.4f));
            highlights.Add(button.GetComponent<Renderer>());
            elements.Add(root);
        }
        var orb = RuntimeArt.Visual(PrimitiveType.Sphere, transform, Vector3.zero, Vector3.one * 1.7f, RuntimeArt.Lit(OrbOff));
        orb.transform.position = manager.Anchor.Value + Vector3.up * 2.2f;
        orb.AddComponent<Bobber>().spin = 0;
        signalOrb = orb.GetComponent<Renderer>();
        signalLight = orb.AddComponent<Light>();
        signalLight.range = 14; signalLight.intensity = 0.5f;
        var label = new GameObject("Orb label").AddComponent<WorldLabel>();
        label.transform.SetParent(transform, false);
        label.transform.position = orb.transform.position + Vector3.up * 2.6f;
        label.text = "WATCH THE ORB"; label.size = 0.1f; label.hideBeyond = 60f; label.color = Ghostly;
        orbCounter = new GameObject("Orb counter").AddComponent<WorldLabel>();
        orbCounter.transform.SetParent(transform, false);
        orbCounter.transform.position = orb.transform.position + Vector3.up * 1.6f;
        orbCounter.text = ""; orbCounter.size = 0.22f; orbCounter.hideBeyond = 60f; orbCounter.color = Color.white;
        signalStart = Time.time;
    }

    // Creates the glowing wisps.
    private void BuildWisps()
    {
        for (int i = 0; i < manager.Points.Count; i++)
        {
            var wisp = new GameObject("Wisp " + (i + 1));
            wisp.transform.SetParent(transform, false);
            wisp.transform.position = manager.Points[i];
            var core = RuntimeArt.Visual(PrimitiveType.Sphere, wisp.transform, Vector3.zero, Vector3.one * 1.1f, RuntimeArt.Glow(Ghostly, 3.5f));
            core.AddComponent<Bobber>().height = 0.25f;
            var light = core.AddComponent<Light>(); light.color = Ghostly; light.range = 7; light.intensity = 2f;
            highlights.Add(core.GetComponent<Renderer>());
            elements.Add(wisp);
        }
        BuildBeam();
    }

    // Creates the on-screen marker that points to the next target.
    private void BuildHud()
    {
        // Marker that points at the current target, sliding to the screen edge when it's behind you or off-screen.
        hudRoot = GameHud.Layer;
        if (hudRoot == null) return;
        var diamond = UiKit.Image("Ghost target marker", hudRoot, new Color(1f, 0.85f, 0.3f), Vector2.zero, new Vector2(24, 24));
        diamond.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        diamond.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.8f);
        marker = diamond.rectTransform;
        markerLabel = UiKit.Label("Ghost target distance", hudRoot, "", Vector2.zero, new Vector2(160, 24), 15);
        markerLabel.color = new Color(1f, 0.9f, 0.5f);
        UiKit.Shade(markerLabel, 1.5f, 0.85f);
    }

    // Removes the marker and the info card with the puzzle.
    private void OnDestroy()
    {
        if (marker != null) Destroy(marker.gameObject);
        if (markerLabel != null) Destroy(markerLabel.gameObject);
        GameHud.ClearCard(GameHud.GhostCard);
    }

    // Fills in the info card that tells the ghost what to do.
    private void ShowCard(string extra = "") =>
        GameHud.SetCard(GameHud.GhostCard, "YOU'VE BEEN POSSESSED", instruction, ProgressLine() + extra, Ghostly);

    // Where the marker and beam point right now: the next ring, the nearest wisp, or the orb (switch puzzle).
    private bool CurrentTarget(Vector3 eye, out Vector3 target)
    {
        target = default;
        int progress = manager.Progress.Value;
        if (Kind == GhostPuzzleManager.PuzzleKind.Rings)
        {
            if (progress >= manager.Points.Count) return false;
            target = manager.Points[progress];
            return true;
        }
        if (Kind == GhostPuzzleManager.PuzzleKind.Wisps)
        {
            float best = float.MaxValue; bool found = false;
            for (int i = 0; i < manager.Points.Count; i++)
            {
                if ((progress & (1 << i)) != 0) continue;
                float d = (manager.Points[i] - eye).sqrMagnitude;
                if (d < best) { best = d; target = manager.Points[i]; found = true; }
            }
            return found;
        }
        target = manager.Anchor.Value + Vector3.up * 2.2f;
        return (target - eye).sqrMagnitude > 10f * 10f;   // only guide back to the orb when far away
    }

    // Points the marker and the beam of light at the next target.
    private void UpdateGuide(Vector3 eye)
    {
        bool has = CurrentTarget(eye, out var target);
        if (beamLight != null)
        {
            beamLight.enabled = has;
            if (has) beamLight.transform.position = target;
        }
        if (marker == null) return;
        marker.gameObject.SetActive(has);
        markerLabel.gameObject.SetActive(has);
        if (!has || ghostCamera == null) return;

        Vector3 screen = ghostCamera.WorldToScreenPoint(target);
        bool behind = screen.z < 0;
        if (behind) screen = -screen;
        Vector2 size = hudRoot.rect.size;
        Vector2 point = new Vector2(screen.x / Screen.width * size.x - size.x / 2f, screen.y / Screen.height * size.y - size.y / 2f);
        Vector2 limit = size / 2f - new Vector2(40, 40);
        bool offScreen = behind || Mathf.Abs(point.x) > limit.x || Mathf.Abs(point.y) > limit.y;
        if (offScreen)
        {
            // Push it to the edge of the screen in the target's direction.
            if (point.sqrMagnitude < 1f) point = Vector2.down;
            float scale = Mathf.Min(limit.x / Mathf.Max(0.001f, Mathf.Abs(point.x)), limit.y / Mathf.Max(0.001f, Mathf.Abs(point.y)));
            point *= scale;
        }
        float pulse = 1f + 0.15f * Mathf.Sin(Time.time * 6f);
        marker.anchoredPosition = point;
        marker.localScale = Vector3.one * (offScreen ? 1.3f : pulse);
        markerLabel.rectTransform.anchoredPosition = point + new Vector2(0, -26);
        markerLabel.text = Mathf.RoundToInt(Vector3.Distance(eye, target)) + " m" + (offScreen ? (behind ? "  (behind you)" : "") : "");
    }

    // ---------------- per frame ----------------
    private void Update()
    {
        if (manager == null || !manager.IsSpawned) { Destroy(gameObject); return; }
        if (ghostCamera == null || !ghostCamera.isActiveAndEnabled) ghostCamera = FindGhostCamera();
        int progress = manager.Progress.Value;
        if (progress != lastProgress || manager.Mistakes.Value != lastMistakes)
        {
            bool mistake = manager.Mistakes.Value != lastMistakes;
            if (mistake) signalStart = Time.time;   // replay the sequence from its countdown
            if (mistake) { Sfx.Play2D(Sfx.Id.Error, 0.7f); }
            else
            {
                Sfx.Play2D(Sfx.Id.Ping, 0.7f);
                if (Kind != GhostPuzzleManager.PuzzleKind.Switches)
                {
                    int done = Kind == GhostPuzzleManager.PuzzleKind.Rings ? lastProgress : LowestNewBit(lastProgress, progress);
                    if (done >= 0 && done < manager.Points.Count) RuntimeArt.Burst(manager.Points[done], Ghostly, 30, 5f, 0.25f);
                }
            }
            lastProgress = progress; lastMistakes = manager.Mistakes.Value;
            Refresh(false);
        }
        ShowCard();
        if (ghostCamera == null || localPlayer == null) return;
        Vector3 eye = ghostCamera.transform.position;
        UpdateGuide(eye);
        if (GameplayInput.Blocked) return;

        if (Kind == GhostPuzzleManager.PuzzleKind.Rings && progress < manager.Points.Count)
        {
            if (GhostPuzzleManager.Touching(eye, manager.Points[progress], Kind, 0f) && Time.time >= nextReport)
            { nextReport = Time.time + 0.25f; localPlayer.ReportPuzzlePoint(progress, eye); }
        }
        else if (Kind == GhostPuzzleManager.PuzzleKind.Wisps)
        {
            for (int i = 0; i < manager.Points.Count; i++)
                if ((progress & (1 << i)) == 0 && GhostPuzzleManager.Touching(eye, manager.Points[i], Kind, 0f) && Time.time >= nextReport)
                { nextReport = Time.time + 0.2f; localPlayer.ReportPuzzlePoint(i, eye); }
        }
        else if (Kind == GhostPuzzleManager.PuzzleKind.Switches)
        {
            AnimateSignal();
            int aimed = AimedSwitch(eye, ghostCamera.transform.forward);
            for (int i = 0; i < highlights.Count; i++)
            {
                bool lit = i == aimed || (i == flashSwitch && Time.time < flashSwitchUntil);
                highlights[i].transform.localScale = lit ? new Vector3(0.95f, 0.75f, 0.95f) : new Vector3(0.8f, 0.6f, 0.8f);
                highlights[i].sharedMaterial = RuntimeArt.Glow(GhostPuzzleManager.SwitchColors[i], lit ? 2f : 1.1f);
            }
            if (aimed >= 0 && GameKeys.Pressed(GameKeys.Action.Use))
            {
                flashSwitch = aimed; flashSwitchUntil = Time.time + 0.25f;
                Sfx.Play2D(Sfx.Id.Click, 0.6f);
                localPlayer.ReportPuzzleSwitch(aimed, eye, ghostCamera.transform.forward);
            }
            ShowCard(signalStatus);
            if (aimed >= 0) GameHud.Hint(GameKeys.Name(GameKeys.Action.Use) + "   •   " + GhostPuzzleManager.SwitchNames[aimed], 4);
        }
    }

    // Which single bit was switched on between two numbers (which item was just collected), or -1.
    private static int LowestNewBit(int before, int after)
    {
        int added = after & ~before;
        for (int i = 0; i < 31; i++) if ((added & (1 << i)) != 0) return i;
        return -1;
    }

    // Which switch the ghost is looking at, or -1.
    private int AimedSwitch(Vector3 eye, Vector3 forward)
    {
        int best = -1; float bestAngle = GhostPuzzleManager.SwitchAimDegrees;
        for (int i = 0; i < manager.Points.Count; i++)
        {
            Vector3 to = manager.Points[i] - eye;
            if (to.magnitude > GhostPuzzleManager.SwitchRange) continue;
            float angle = Vector3.Angle(forward, to);
            if (angle < bestAngle) { bestAngle = angle; best = i; }
        }
        return best;
    }

    private static readonly Color OrbOff = new Color(0.12f, 0.12f, 0.15f);
    // The orb plays the sequence on a loop: a 3-2-1 countdown (so the next colour is clearly the first),
    // then each colour with a short dark gap between them, then a pause before the countdown starts again.
    private void AnimateSignal()
    {
        if (signalOrb == null || sequence == null) return;
        const float countdown = 3f, on = 0.9f, gap = 0.35f, rest = 1.5f;
        float cycle = countdown + sequence.Length * (on + gap) + rest;
        float t = (Time.time - signalStart) % cycle;
        Color color = OrbOff;
        string counter, status;
        int key;
        if (t < countdown)
        {
            int number = 3 - Mathf.FloorToInt(t);
            key = -number;
            counter = number.ToString();
            status = "   •   colours start in " + number;
        }
        else
        {
            float s = t - countdown;
            int step = Mathf.FloorToInt(s / (on + gap));
            if (step < sequence.Length)
            {
                bool lit = s - step * (on + gap) < on;
                if (lit) color = GhostPuzzleManager.SwitchColors[sequence[step]];
                key = lit ? step + 1 : 100 + step;
                counter = "";
                status = "   •   colour " + (step + 1) + " of " + sequence.Length;
            }
            else
            {
                key = 1000;
                counter = "";
                status = "   •   replaying soon";
            }
        }

        if (key != signalKey)
        {
            signalKey = key;
            if (key < 0) Sfx.Play2D(Sfx.Id.Tick, 0.5f);
            else if (key >= 1 && key < 100) Sfx.Play2D(Sfx.Id.Ping, 0.45f);
        }

        bool on_ = color != OrbOff;
        // Saturated colour with a modest glow keeps the hue strong (a big glow washes colours out to white).
        signalOrb.sharedMaterial = on_ ? RuntimeArt.Glow(color, 1.6f) : RuntimeArt.Lit(OrbOff);
        signalOrb.transform.localScale = Vector3.one * (on_ ? 1.9f : 1.5f);
        signalLight.color = on_ ? color : Color.white;
        signalLight.intensity = on_ ? 4f : 0.4f;
        if (orbCounter != null) orbCounter.SetText(counter, on_ ? color : Color.white);
        signalStatus = status;
    }

    // The progress text, such as "Rings 2 / 5".
    private string ProgressLine()
    {
        int progress = manager.Progress.Value;
        switch (Kind)
        {
            case GhostPuzzleManager.PuzzleKind.Rings: return "Rings " + Mathf.Min(progress, manager.Points.Count) + " / " + manager.Points.Count;
            case GhostPuzzleManager.PuzzleKind.Wisps:
                int count = 0; for (int i = 0; i < manager.Points.Count; i++) if ((progress & (1 << i)) != 0) count++;
                return "Wisps " + count + " / " + manager.Points.Count;
            default:
                string pips = "";
                for (int i = 0; i < GhostPuzzleManager.SequenceLength; i++) pips += i < progress ? "● " : "○ ";
                return "Sequence  " + pips;
        }
    }

    // Updates colours and what is hidden to match the progress so far.
    private void Refresh(bool first)
    {
        int progress = manager.Progress.Value;
        if (Kind == GhostPuzzleManager.PuzzleKind.Rings)
        {
            for (int i = 0; i < elements.Count; i++)
            {
                elements[i].SetActive(i >= progress);
                bool current = i == progress;
                foreach (var rend in elements[i].GetComponentsInChildren<MeshRenderer>())
                    if (rend.GetComponent<TextMesh>() == null && rend.transform.parent == elements[i].transform)
                        rend.sharedMaterial = RuntimeArt.Glow(current ? new Color(1f, 0.85f, 0.3f) : Ghostly, current ? 4f : 1.4f);
            }
            instruction = "Fly through the rings in order";
        }
        else if (Kind == GhostPuzzleManager.PuzzleKind.Wisps)
        {
            for (int i = 0; i < elements.Count; i++) elements[i].SetActive((progress & (1 << i)) == 0);
            instruction = "Fly into every wisp";
        }
        else
        {
            instruction = "Watch the orb, then press the switches in the same order";
            if (!first && progress == 0 && lastMistakes > 0) instruction = "Wrong switch. Watch the orb again";
        }
        ShowCard();
    }

    // The camera the ghost is looking through.
    private static Camera FindGhostCamera()
    {
        foreach (var ghost in FindObjectsByType<GhostMovement>())
        {
            var cam = ghost.GetComponentInChildren<Camera>(true);
            if (cam != null && cam.isActiveAndEnabled) return cam;
        }
        return null;
    }
}
