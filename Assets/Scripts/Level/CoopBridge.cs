using UnityEngine;

// A bridge or stepping-stone path that only exists while one of its driving devices is active.
// Planks appear one after another from the near end; when every driver lets go they flash, then vanish.
public sealed class CoopBridge : MonoBehaviour
{
    public CoopDevice[] drivers;
    public GameObject[] planks;
    public Material plankMaterial, warningMaterial;
    public float extendSeconds = 1.6f;
    public float collapseDelay = 0.3f;
    public float collapseSeconds = 0.35f;

    public float Progress { get; private set; }
    public bool IsUp => Progress > 0.001f;
    private float releasedAt = -1;
    private bool wantUp;
    private int visibleCount = -1;
    private float[] shownAt;
    private Vector3[] fullScale;
    private Bounds zone;

    private void Awake()
    {
        shownAt = new float[planks.Length];
        fullScale = new Vector3[planks.Length];
        bool first = true;
        for (int i = 0; i < planks.Length; i++)
        {
            fullScale[i] = planks[i].transform.localScale;
            var rend = planks[i].GetComponent<Renderer>();
            if (rend == null) continue;
            if (first) { zone = rend.bounds; first = false; } else zone.Encapsulate(rend.bounds);
        }
        zone.Expand(new Vector3(1.2f, 0, 1.2f));
        zone.max += Vector3.up * 3f;
        zone.min += Vector3.down * 0.6f;
        SetVisible(0);
    }

    // Players whose body centre is in here are relying on the bridge.
    public bool Contains(Vector3 body) => IsUp && zone.Contains(body);
    public bool DrivenBy(CoopDevice device) { foreach (var d in drivers) if (d == device) return true; return false; }

    private void Update()
    {
        var course = Level1Course.Instance;
        bool up = false;
        if (course != null) foreach (var d in drivers) if (d != null && course.IsDeviceActive(d.index)) { up = true; break; }
        if (up != wantUp)
        {
            wantUp = up;
            if (!up) releasedAt = Time.time;
            else if (Progress <= 0.001f) Sfx.Play(Sfx.Id.Whoosh, transform.position, 0.5f);
        }
        if (wantUp) Progress = Mathf.MoveTowards(Progress, 1, Time.deltaTime / extendSeconds);
        else if (Time.time - releasedAt >= collapseDelay) Progress = Mathf.MoveTowards(Progress, 0, Time.deltaTime / collapseSeconds);

        bool warning = !wantUp && Progress > 0 && Time.time - releasedAt < collapseDelay;
        int target = Mathf.Clamp(Mathf.CeilToInt(Progress * planks.Length - 0.0001f), 0, planks.Length);
        SetVisible(target);
        for (int i = 0; i < target; i++)
        {
            float t = Mathf.Clamp01((Time.time - shownAt[i]) / 0.15f);
            planks[i].transform.localScale = Vector3.Lerp(new Vector3(fullScale[i].x * 0.6f, fullScale[i].y, fullScale[i].z * 0.6f), fullScale[i], t);
            var rend = planks[i].GetComponent<Renderer>();
            if (rend != null && warningMaterial != null)
                rend.sharedMaterial = warning && Mathf.Repeat(Time.time * 10f, 1f) < 0.5f ? warningMaterial : plankMaterial;
        }
    }

    private void SetVisible(int count)
    {
        if (count == visibleCount) return;
        for (int i = 0; i < planks.Length; i++)
        {
            bool show = i < count;
            if (planks[i].activeSelf == show) continue;
            planks[i].SetActive(show);
            if (show) { shownAt[i] = Time.time; if (visibleCount >= 0) Sfx.Play(Sfx.Id.Tick, planks[i].transform.position, 0.35f); }
            else if (visibleCount >= 0)
            {
                var rend = planks[i].GetComponent<Renderer>();
                RuntimeArt.Burst(planks[i].transform.position, new Color(0.55f, 0.85f, 1f), 14, 3f, 0.25f, 0.8f, 1f);
                if (rend != null) Sfx.Play(Sfx.Id.Tick, planks[i].transform.position, 0.25f);
            }
        }
        visibleCount = count;
    }
}
