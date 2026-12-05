using UnityEngine;

// Animated lava: scrolling procedural texture, pulsing glow, rising embers and a low rumble that gets louder
// as the local camera gets closer to the surface. Purely visual; deaths are detected by Level1Course.
[RequireComponent(typeof(Renderer))]
public sealed class LavaSurface : MonoBehaviour
{
    public float scrollSpeed = 0.025f;
    public float tiling = 18f;
    public bool embers = true;
    public bool ambience = true;
    private static Texture2D sharedTexture;
    private Material material;
    private AudioSource rumble;
    private float surfaceY;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => sharedTexture = null;

    // Gives the lava its moving texture, its glow and its floating sparks.
    private void Start()
    {
        var rend = GetComponent<Renderer>();
        material = rend.material;
        surfaceY = rend.bounds.max.y;
        var texture = LavaTexture();
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_EmissionMap")) material.SetTexture("_EmissionMap", texture);
        Vector3 size = rend.bounds.size;
        material.mainTextureScale = new Vector2(size.x / tiling, size.z / tiling);
        if (material.HasProperty("_BaseMap")) material.SetTextureScale("_BaseMap", material.mainTextureScale);
        material.EnableKeyword("_EMISSION");
        if (embers) CreateEmbers(rend.bounds);
        if (ambience)
        {
            rumble = gameObject.AddComponent<AudioSource>();
            rumble.clip = Sfx.Get(Sfx.Id.Rumble); rumble.loop = true; rumble.spatialBlend = 0; rumble.volume = 0;
            rumble.Play();
        }
    }

    // Every frame: slide the texture so the lava looks like it flows, and pulse the glow.
    private void Update()
    {
        if (material == null) return;
        float t = Time.time;
        var offset = new Vector2(t * scrollSpeed, Mathf.Sin(t * 0.1f) * 0.05f);
        material.mainTextureOffset = offset;
        if (material.HasProperty("_BaseMap")) material.SetTextureOffset("_BaseMap", offset);
        float pulse = 1.6f + 0.35f * Mathf.Sin(t * 1.3f) + 0.15f * Mathf.Sin(t * 3.7f);
        if (material.HasProperty("_EmissionColor")) material.SetColor("_EmissionColor", new Color(1f, 0.38f, 0.08f) * pulse);
        if (rumble != null)
        {
            var cam = Camera.main != null ? Camera.main : FindActiveCamera();
            float height = cam != null ? cam.transform.position.y - surfaceY : 30;
            rumble.volume = Mathf.Lerp(0.55f, 0.05f, Mathf.InverseLerp(2f, 26f, height));
        }
    }

    // The camera that is drawing the game right now.
    private static Camera FindActiveCamera()
    {
        foreach (var cam in Camera.allCameras) if (cam.isActiveAndEnabled) return cam;
        return null;
    }

    // Adds the small sparks that drift up from the lava.
    private void CreateEmbers(Bounds bounds)
    {
        var go = new GameObject("Lava embers");
        go.transform.SetParent(transform, true);
        go.transform.position = new Vector3(bounds.center.x, bounds.max.y + 0.2f, bounds.center.z);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true; main.duration = 5;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.18f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.55f, 0.1f), new Color(1f, 0.25f, 0.05f));
        main.gravityModifier = -0.03f;
        main.maxParticles = 600;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = ps.emission;
        emission.rateOverTime = Mathf.Clamp(bounds.size.x * bounds.size.z / 40f, 20f, 160f);
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(bounds.size.x, 0.1f, bounds.size.z);
        shape.rotation = Vector3.zero;
        var noise = ps.noise; noise.enabled = true; noise.strength = 0.4f; noise.frequency = 0.3f;
        var colorOverLife = ps.colorOverLifetime; colorOverLife.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.7f, 0.2f), 0), new GradientColorKey(new Color(0.6f, 0.1f, 0.02f), 1) },
            new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.15f), new GradientAlphaKey(0, 1) });
        colorOverLife.color = gradient;
        go.GetComponent<ParticleSystemRenderer>().sharedMaterial = RuntimeArt.Particle(Color.white);
        ps.Play();
    }

    // Paints the lava texture in code (made once, then shared).
    public static Texture2D LavaTexture()
    {
        if (sharedTexture != null) return sharedTexture;
        const int size = 128;
        sharedTexture = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "Lava (generated)" };
        var pixels = new Color[size * size];
        var hot = new Color(1f, 0.72f, 0.18f);
        var mid = new Color(0.95f, 0.3f, 0.05f);
        var crust = new Color(0.22f, 0.05f, 0.03f);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size, v = (float)y / size;
                float n = Tileable(u, v, 4) * 0.55f + Tileable(u, v, 8) * 0.3f + Tileable(u, v, 16) * 0.15f;
                float veins = 1f - Mathf.Abs(n * 2f - 1f);
                veins = Mathf.Pow(veins, 3f);
                Color c = Color.Lerp(crust, mid, Mathf.SmoothStep(0.1f, 0.6f, veins));
                c = Color.Lerp(c, hot, Mathf.SmoothStep(0.6f, 0.95f, veins));
                pixels[y * size + x] = c;
            }
        sharedTexture.SetPixels(pixels);
        sharedTexture.Apply(true);
        return sharedTexture;
    }

    // Smooth random blotches that line up at the texture's borders, so no seam shows when it repeats.
    private static float Tileable(float u, float v, float scale)
    {
        float a = Mathf.PerlinNoise(u * scale, v * scale);
        float b = Mathf.PerlinNoise((u - 1) * scale, v * scale);
        float c = Mathf.PerlinNoise(u * scale, (v - 1) * scale);
        float d = Mathf.PerlinNoise((u - 1) * scale, (v - 1) * scale);
        return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
    }
}
