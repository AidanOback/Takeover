using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// What the ghost sees and does for their puzzle. Exists only on the possessed player's computer.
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
    private Text title, instruction, progressText;
    private int lastProgress, lastMistakes;
    private float nextReport;
    private float flashSwitchUntil;
    private int flashSwitch = -1;
    private Camera ghostCamera;
    private PlayerGameplay localPlayer;
    private Transform beam;              // tall light over the current ring / nearest wisp, visible from anywhere
    private Light beamLight;
    private RectTransform hudRoot, marker;
    private Text markerLabel;
    private static readonly Color Ghostly = new Color(0.55f, 0.9f, 1f);

    public void Build(GhostPuzzleManager owner)
    {
        manager = owner;
        Seed = owner.Seed.Value;
        Kind = owner.Kind.Value;
        lastProgress = owner.Progress.Value;
        lastMistakes = owner.Mistakes.Value;
        foreach (var player in FindObjectsByType<PlayerGameplay>()) if (player.IsOwner) localPlayer = player;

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
            const int segments = 20;
            for (int s = 0; s < segments; s++)
            {
                float a = s * Mathf.PI * 2 / segments;
                var piece = RuntimeArt.Visual(PrimitiveType.Cube, ring.transform, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * 1.8f,
                    new Vector3(0.4f, 0.62f, 0.4f), RuntimeArt.Glow(Ghostly, 2f));
                piece.transform.localRotation = Quaternion.Euler(0, 0, a * Mathf.Rad2Deg);
                highlights.Add(piece.GetComponent<Renderer>());
            }
            var label = new GameObject("Number").AddComponent<WorldLabel>();
            label.transform.SetParent(ring.transform, false);
            label.transform.localPosition = Vector3.up * 2.4f;
            label.text = (i + 1).ToString(); label.size = 0.22f; label.hideBeyond = 80f; label.color = Ghostly;
            elements.Add(ring);
        }
        BuildBeam();
    }

    // A tall glowing column (with a light) that sits over the current target so it can be found from anywhere.
    private void BuildBeam()
    {
        var column = RuntimeArt.Visual(PrimitiveType.Cylinder, transform, Vector3.zero, new Vector3(0.25f, 25f, 0.25f),
            RuntimeArt.Glow(new Color(1f, 0.85f, 0.3f), 3f));
        column.name = "Target beam";
        beam = column.transform;
        var lamp = new GameObject("Target light");
        lamp.transform.SetParent(transform, false);
        beamLight = lamp.AddComponent<Light>();
        beamLight.type = LightType.Point; beamLight.color = new Color(1f, 0.85f, 0.3f); beamLight.range = 10f; beamLight.intensity = 3f;
    }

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
        var orb = RuntimeArt.Visual(PrimitiveType.Sphere, transform, Vector3.zero, Vector3.one * 1.3f, RuntimeArt.Glow(Color.white, 1f));
        orb.transform.position = manager.Anchor.Value + Vector3.up * 2.2f;
        orb.AddComponent<Bobber>().spin = 0;
        signalOrb = orb.GetComponent<Renderer>();
        signalLight = orb.AddComponent<Light>();
        signalLight.range = 12; signalLight.intensity = 2.5f;
        var label = new GameObject("Orb label").AddComponent<WorldLabel>();
        label.transform.SetParent(transform, false);
        label.transform.position = orb.transform.position + Vector3.up * 1.4f;
        label.text = "WATCH THE ORB"; label.size = 0.12f; label.hideBeyond = 60f; label.color = Ghostly;
    }

    private void BuildWisps()
    {
        for (int i = 0; i < manager.Points.Count; i++)
        {
            var wisp = new GameObject("Wisp " + (i + 1));
            wisp.transform.SetParent(transform, false);
            wisp.transform.position = manager.Points[i];
            var core = RuntimeArt.Visual(PrimitiveType.Sphere, wisp.transform, Vector3.zero, Vector3.one * 0.7f, RuntimeArt.Glow(Ghostly, 3.5f));
            core.AddComponent<Bobber>().height = 0.4f;
            var light = core.AddComponent<Light>(); light.color = Ghostly; light.range = 7; light.intensity = 2f;
            highlights.Add(core.GetComponent<Renderer>());
            elements.Add(wisp);
        }
        BuildBeam();
    }

    private void BuildHud()
    {
        var root = UiKit.Canvas(gameObject, 95);
        var panel = UiKit.Image("Ghost panel", root, new Color(0.03f, 0.08f, 0.12f, 0.75f), new Vector2(0, 280), new Vector2(760, 104));
        title = UiKit.Label("Title", panel.transform, "YOU'VE BEEN POSSESSED", new Vector2(0, 30), new Vector2(740, 36), 26);
        title.color = Ghostly; title.fontStyle = FontStyle.Bold;
        instruction = UiKit.Label("Instruction", panel.transform, "", new Vector2(0, -4), new Vector2(740, 28), 17);
        progressText = UiKit.Label("Progress", panel.transform, "", new Vector2(0, -32), new Vector2(740, 26), 16);
        progressText.color = new Color(1, 1, 1, 0.75f);

        // Marker that points at the current target, sliding to the screen edge when it's behind you or off-screen.
        hudRoot = root;
        var diamond = UiKit.Image("Target marker", root, new Color(1f, 0.85f, 0.3f), Vector2.zero, new Vector2(26, 26));
        diamond.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        diamond.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.8f);
        marker = diamond.rectTransform;
        markerLabel = UiKit.Label("Target distance", root, "", Vector2.zero, new Vector2(160, 24), 16);
        markerLabel.color = new Color(1f, 0.9f, 0.5f);
        markerLabel.gameObject.AddComponent<Shadow>();
    }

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

    private void UpdateGuide(Vector3 eye)
    {
        bool has = CurrentTarget(eye, out var target);
        if (beam != null)
        {
            beam.gameObject.SetActive(has && Kind != GhostPuzzleManager.PuzzleKind.Switches);
            if (has) beam.position = target + Vector3.up * 26.5f;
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
        if (ghostCamera == null || localPlayer == null) return;
        Vector3 eye = ghostCamera.transform.position;
        UpdateGuide(eye);
        if (GameplayInput.Blocked) return;

        if (Kind == GhostPuzzleManager.PuzzleKind.Rings && progress < manager.Points.Count)
        {
            if (Vector3.Distance(eye, manager.Points[progress]) < GhostPuzzleManager.TouchRadius && Time.time >= nextReport)
            { nextReport = Time.time + 0.25f; localPlayer.ReportPuzzlePoint(progress, eye); }
        }
        else if (Kind == GhostPuzzleManager.PuzzleKind.Wisps)
        {
            for (int i = 0; i < manager.Points.Count; i++)
                if ((progress & (1 << i)) == 0 && Vector3.Distance(eye, manager.Points[i]) < GhostPuzzleManager.TouchRadius && Time.time >= nextReport)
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
                highlights[i].sharedMaterial = RuntimeArt.Glow(GhostPuzzleManager.SwitchColors[i], lit ? 3.5f : 1.2f);
            }
            if (aimed >= 0 && Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame)
            {
                flashSwitch = aimed; flashSwitchUntil = Time.time + 0.25f;
                Sfx.Play2D(Sfx.Id.Click, 0.6f);
                localPlayer.ReportPuzzleSwitch(aimed, eye, ghostCamera.transform.forward);
            }
            if (progressText != null && aimed >= 0) progressText.text = ProgressLine() + "     [E] press " + GhostPuzzleManager.SwitchNames[aimed];
            else if (progressText != null) progressText.text = ProgressLine();
        }
    }

    private static int LowestNewBit(int before, int after)
    {
        int added = after & ~before;
        for (int i = 0; i < 31; i++) if ((added & (1 << i)) != 0) return i;
        return -1;
    }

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

    // The orb plays the sequence on a loop: each colour for 0.6s, short gaps, then a pause.
    private void AnimateSignal()
    {
        if (signalOrb == null || sequence == null) return;
        const float on = 0.6f, gap = 0.25f, pause = 1.4f;
        float cycle = sequence.Length * (on + gap) + pause;
        float t = Time.time % cycle;
        int step = Mathf.FloorToInt(t / (on + gap));
        Color color = new Color(0.25f, 0.25f, 0.3f);
        if (step < sequence.Length && t - step * (on + gap) < on) color = GhostPuzzleManager.SwitchColors[sequence[step]];
        signalOrb.sharedMaterial = RuntimeArt.Glow(color, 3f);
        signalLight.color = color;
    }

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
            instruction.text = "Fly through the rings in order. Follow the gold marker (WASD, Space up, Ctrl down)";
        }
        else if (Kind == GhostPuzzleManager.PuzzleKind.Wisps)
        {
            for (int i = 0; i < elements.Count; i++) elements[i].SetActive((progress & (1 << i)) == 0);
            instruction.text = "Find every wisp and fly into it. The gold marker points to the nearest one.";
        }
        else
        {
            instruction.text = "Watch the orb's colours, then aim at the switches and press E in the same order";
            if (!first && progress == 0 && lastMistakes > 0) instruction.text = "Wrong switch! Watch the orb again and start over";
        }
        progressText.text = ProgressLine();
    }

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
