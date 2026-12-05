using System.Collections.Generic;
using UnityEngine;

// Materials for objects created at runtime. The base materials live in Assets/Resources/Level1 (made by the
// Level 1 builder) so their shaders are always included in builds.
public static class RuntimeArt
{
    private static Material lit, glow, particle;
    private static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
    private static Font font;

    // Forgets the saved materials when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { lit = glow = particle = null; cache.Clear(); font = null; }

    public static Font Font => font != null ? font : font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

    public static Material Lit(Color color) => Make(ref lit, "Level1/RuntimeLit", "Universal Render Pipeline/Lit", color, 0, 1);
    public static Material Glow(Color color, float intensity = 2f) => Make(ref glow, "Level1/RuntimeGlow", "Universal Render Pipeline/Lit", color, intensity, 2);
    public static Material Particle(Color color) => Make(ref particle, "Level1/RuntimeParticle", "Universal Render Pipeline/Particles/Unlit", color, 0, 3);

    // Makes a material of one colour and brightness, or hands back the one made earlier.
    private static Material Make(ref Material baseMaterial, string resource, string shaderName, Color color, float emission, int kind)
    {
        string key = kind + ColorUtility.ToHtmlStringRGBA(color) + emission.ToString("0.0");
        if (cache.TryGetValue(key, out var existing) && existing != null) return existing;
        if (baseMaterial == null)
        {
            baseMaterial = Resources.Load<Material>(resource);
            if (baseMaterial == null)
            {
                var shader = Shader.Find(shaderName);
                if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
                baseMaterial = new Material(shader);
            }
        }
        var material = new Material(baseMaterial);
        material.color = color;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (emission > 0 && material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * emission);
        }
        cache[key] = material;
        return material;
    }

    // A primitive with no collider, for visuals.
    public static GameObject Visual(PrimitiveType type, Transform parent, Vector3 localPosition, Vector3 scale, Material material)
    {
        var go = GameObject.CreatePrimitive(type);
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = material;
        return go;
    }

    // A one-shot burst of particles (deaths, puzzle pops, clutch puffs).
    public static void Burst(Vector3 position, Color color, int count, float speed, float size, float life = 1f, float gravity = 0.2f)
    {
        var go = new GameObject("Burst");
        go.transform.position = position;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.2f; main.loop = false; main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.5f, size);
        main.startColor = color;
        main.gravityModifier = gravity;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = ps.emission; emission.rateOverTime = 0;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0, (short)count) });
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.3f;
        var colorOverLife = ps.colorOverLifetime; colorOverLife.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(color, 0), new GradientColorKey(color * 0.4f, 1) },
            new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 1) });
        colorOverLife.color = gradient;
        go.GetComponent<ParticleSystemRenderer>().sharedMaterial = Particle(Color.white);
        ps.Play();
        Object.Destroy(go, life + 0.5f);
    }
}
