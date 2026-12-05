using System;
using System.IO;
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Builds Derek's content: the Title scene, the full Level 1 course, the Feather item, runtime materials,
// Player prefab wiring and build settings. Re-runnable: it replaces what it built last time.
//   Takeover > Derek > Build everything (title + Level 1)
public static class DerekContentBuilder
{
    private const string TitlePath = "Assets/Scenes/Title.unity";
    private const string LobbyPath = "Assets/Scenes/SampleScene.unity";
    private const string LevelPath = "Assets/Scenes/Level1.unity";
    private const string PlayerPath = "Assets/Prefabs/Player.prefab";
    private const string FeatherPath = "Assets/Prefabs/Items/Feather.prefab";
    private static readonly string[] KeyFragmentPaths =
        { "Assets/Prefabs/Items/KeyFragment1.prefab", "Assets/Prefabs/Items/KeyFragment2.prefab", "Assets/Prefabs/Items/KeyFragment3.prefab" };
    private const string WeightStonePath = "Assets/Prefabs/Items/WeightStone.prefab";
    private const string MatFolder = "Assets/Materials/Level1";
    private const string ResFolder = "Assets/Resources/Level1";
    private const float LavaY = -3f;

    private static Material stone, deckStone, skyStone, basalt, gold, lava, plank, warning, gateMat, finish, mover, pedestal, cyan, dark;

    // Menu item: builds everything (title screen, level and the assets they need).
    [MenuItem("Takeover/Derek/Build everything (title + Level 1)", priority = 0)]
    public static void BuildEverything()
    {
        if (!Ready()) return;
        PrepareAssets();
        BuildTitleScene();
        BuildLevel1Scene();
        UpdateBuildSettings();
        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog("Takeover", "Built the Title scene and Level 1.\n\nTo play: open Title and press Play, then Host.", "OK");
    }

    // Menu item: rebuilds only the level.
    [MenuItem("Takeover/Derek/Rebuild Level 1 only", priority = 1)]
    public static void RebuildLevel1()
    {
        if (!Ready()) return;
        PrepareAssets();
        BuildLevel1Scene();
        UpdateBuildSettings();
        AssetDatabase.SaveAssets();
    }

    // Menu item: rebuilds only the title screen.
    [MenuItem("Takeover/Derek/Rebuild title scene only", priority = 2)]
    public static void RebuildTitle()
    {
        if (!Ready()) return;
        PrepareAssets();
        BuildTitleScene();
        UpdateBuildSettings();
        AssetDatabase.SaveAssets();
    }

    // Checks it is safe to build: not in Play Mode, and open scenes are saved.
    private static bool Ready()
    {
        if (Application.isPlaying) { EditorUtility.DisplayDialog("Takeover", "Stop Play Mode first.", "OK"); return false; }
        var open = new Scene[SceneManager.sceneCount];
        for (int i = 0; i < open.Length; i++) open[i] = SceneManager.GetSceneAt(i);
        return EditorSceneManager.SaveModifiedScenesIfUserWantsTo(open);
    }

    // ------------------------------------------------------------------ assets
    private static void PrepareAssets()
    {
        EnsureFolder(MatFolder); EnsureFolder(ResFolder); EnsureFolder("Assets/Prefabs/Items");
        stone = Mat("Stone", new Color(0.36f, 0.33f, 0.33f));
        deckStone = Mat("DeckStone", new Color(0.47f, 0.43f, 0.40f));
        skyStone = Mat("SkyStone", new Color(0.78f, 0.80f, 0.86f));
        basalt = Mat("Basalt", new Color(0.14f, 0.12f, 0.14f));
        dark = Mat("DarkMetal", new Color(0.18f, 0.18f, 0.22f), smooth: 0.5f);
        gold = Mat("Gold", new Color(1f, 0.75f, 0.25f), emission: 1.2f);
        lava = Mat("Lava", new Color(1f, 0.42f, 0.1f), emission: 1.8f);
        plank = Mat("BridgePlank", new Color(0.35f, 0.75f, 0.95f), emission: 0.8f);
        warning = Mat("BridgeWarning", new Color(1f, 0.3f, 0.2f), emission: 2f);
        gateMat = Mat("Gate", new Color(0.26f, 0.22f, 0.32f), smooth: 0.6f);
        finish = Mat("Finish", new Color(0.12f, 0.95f, 0.4f), emission: 1.4f);
        mover = Mat("MovingPlatform", new Color(0.55f, 0.45f, 0.72f));
        pedestal = Mat("Pedestal", new Color(0.30f, 0.30f, 0.36f));
        cyan = Mat("DeviceGlow", new Color(0.2f, 0.75f, 1f), emission: 1.6f);

        // Base materials for objects made at runtime (RuntimeArt). Kept in Resources so builds include their shaders.
        RuntimeMaterial("RuntimeLit", "Universal Render Pipeline/Lit", false);
        RuntimeMaterial("RuntimeGlow", "Universal Render Pipeline/Lit", true);
        var particle = RuntimeMaterial("RuntimeParticle", "Universal Render Pipeline/Particles/Unlit", false);
        MakeParticleTransparent(particle, SoftDotTexture());

        BuildFeatherPrefab();
        BuildKeyFragmentPrefabs();
        BuildWeightStonePrefab();
        UpdatePlayerPrefab();
    }

    // Key fragments: glowing key-coins that bob in place. One prefab per fragment (items 7, 8, 9).
    private static void BuildKeyFragmentPrefabs()
    {
        for (int k = 0; k < 3; k++)
        {
            byte item = (byte)(HotbarItems.KeyFragment1 + k);
            var glow = Mat("KeyFragment" + (k + 1), HotbarItems.Color(item), emission: 2.2f);
            var root = new GameObject("Key fragment " + (k + 1));
            var box = root.AddComponent<BoxCollider>(); box.size = new Vector3(0.7f, 0.8f, 0.7f);
            root.AddComponent<NetworkObject>();
            root.AddComponent<CubePickup>().itemId = item;
            var visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);
            visual.AddComponent<Bobber>();
            var coin = Prim(PrimitiveType.Cylinder, visual.transform, Vector3.zero, new Vector3(0.45f, 0.05f, 0.45f), glow, false);
            coin.transform.localRotation = Quaternion.Euler(90, 0, 0);
            // Notches: one, two or three teeth so the fragments look different.
            for (int t = 0; t <= k; t++)
                Prim(PrimitiveType.Cube, visual.transform, new Vector3(-0.12f + t * 0.12f, -0.3f, 0), new Vector3(0.07f, 0.16f, 0.05f), glow, false);
            var light = visual.AddComponent<Light>();
            light.type = LightType.Point; light.color = HotbarItems.Color(item); light.range = 5f; light.intensity = 2f; light.shadows = LightShadows.None;
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, KeyFragmentPaths[k]);
            Object.DestroyImmediate(root);
            RegisterNetworkPrefab(prefab);
        }
    }

    // Weight stone: a heavy rock that rests on the ground (no bobbing).
    private static void BuildWeightStonePrefab()
    {
        var rock = Mat("WeightStone", HotbarItems.Color(HotbarItems.WeightStone), smooth: 0.05f);
        var root = new GameObject("Weight stone");
        var box = root.AddComponent<BoxCollider>(); box.size = new Vector3(0.8f, 0.6f, 0.8f);
        root.AddComponent<NetworkObject>();
        root.AddComponent<CubePickup>().itemId = HotbarItems.WeightStone;
        Prim(PrimitiveType.Sphere, root.transform, Vector3.zero, new Vector3(0.85f, 0.6f, 0.75f), rock, false);
        Prim(PrimitiveType.Sphere, root.transform, new Vector3(0.18f, 0.12f, 0.1f), new Vector3(0.45f, 0.4f, 0.45f), rock, false);
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, WeightStonePath);
        Object.DestroyImmediate(root);
        RegisterNetworkPrefab(prefab);
    }

    // Adds a prefab to the list of things that can be spawned over the network.
    private static void RegisterNetworkPrefab(GameObject prefab)
    {
        var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/DefaultNetworkPrefabs.asset");
        if (list != null && !list.Contains(prefab)) { list.Add(new NetworkPrefab { Prefab = prefab }); EditorUtility.SetDirty(list); }
    }

    // Loads an item prefab.
    private static CubePickup PickupPrefab(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        return go != null ? go.GetComponent<CubePickup>() : null;
    }

    // Makes a material of one colour, or loads the one made earlier.
    private static Material Mat(string name, Color color, float emission = 0, float smooth = 0.15f)
    {
        string path = MatFolder + "/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.color = color;
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Smoothness", smooth);
        if (emission > 0)
        {
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            mat.SetColor("_EmissionColor", color * emission);
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // Makes one of the materials the game creates copies of while running.
    private static Material RuntimeMaterial(string name, string shaderName, bool emissive)
    {
        string path = ResFolder + "/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find(shaderName);
        if (shader == null) throw new InvalidOperationException("Missing shader " + shaderName);
        if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
        mat.shader = shader;
        if (emissive) { mat.EnableKeyword("_EMISSION"); mat.SetColor("_EmissionColor", Color.white); }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // Sets a material up as a see-through particle.
    private static void MakeParticleTransparent(Material mat, Texture2D texture)
    {
        mat.SetFloat("_Surface", 1);
        mat.SetFloat("_Blend", 0);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)BlendMode.One);
        mat.SetInt("_ZWrite", 0);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        if (texture != null) mat.SetTexture("_BaseMap", texture);
        EditorUtility.SetDirty(mat);
    }

    // Paints a soft round dot texture for particles.
    private static Texture2D SoftDotTexture()
    {
        string path = ResFolder + "/SoftDot.png";
        if (!File.Exists(path))
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f)) / (size / 2f);
                    float a = Mathf.Clamp01(1 - d); a *= a;
                    tex.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter importer)
            {
                importer.alphaIsTransparency = true; importer.wrapMode = TextureWrapMode.Clamp; importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // Builds the feather item.
    private static void BuildFeatherPrefab()
    {
        var glow = Mat("Feather", HotbarItems.Color(HotbarItems.Feather), emission: 1.6f);
        var root = new GameObject("Feather");
        var box = root.AddComponent<BoxCollider>(); box.size = new Vector3(0.6f, 0.8f, 0.6f);
        root.AddComponent<NetworkObject>();
        root.AddComponent<CubePickup>().itemId = HotbarItems.Feather;
        var visual = new GameObject("Visual");
        visual.transform.SetParent(root.transform, false);
        visual.AddComponent<Bobber>();
        var quill = Prim(PrimitiveType.Capsule, visual.transform, new Vector3(0, 0, 0), new Vector3(0.2f, 0.36f, 0.06f), glow, false);
        quill.transform.localRotation = Quaternion.Euler(0, 0, 25);
        var vane = Prim(PrimitiveType.Capsule, visual.transform, new Vector3(0.05f, 0.08f, 0), new Vector3(0.32f, 0.26f, 0.04f), glow, false);
        vane.transform.localRotation = Quaternion.Euler(0, 0, 25);
        Prim(PrimitiveType.Cylinder, visual.transform, new Vector3(-0.1f, -0.3f, 0), new Vector3(0.03f, 0.18f, 0.03f), glow, false)
            .transform.localRotation = Quaternion.Euler(0, 0, 25);
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, FeatherPath);
        Object.DestroyImmediate(root);

        var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/DefaultNetworkPrefabs.asset");
        if (list != null && !list.Contains(prefab)) { list.Add(new NetworkPrefab { Prefab = prefab }); EditorUtility.SetDirty(list); }
    }

    // Adds the scripts and item list the player prefab needs.
    private static void UpdatePlayerPrefab()
    {
        var feather = AssetDatabase.LoadAssetAtPath<GameObject>(FeatherPath);
        var player = PrefabUtility.LoadPrefabContents(PlayerPath);
        try
        {
            if (player.GetComponent<PlayerGameplay>() == null) player.AddComponent<PlayerGameplay>();
            var inventory = player.GetComponent<HotbarInventory>();
            if (inventory != null && feather != null)
            {
                var so = new SerializedObject(inventory);
                var pickups = so.FindProperty("pickupPrefabs");
                if (pickups.arraySize < HotbarItems.LastItem) pickups.arraySize = HotbarItems.LastItem;
                pickups.GetArrayElementAtIndex(HotbarItems.Feather - 1).objectReferenceValue = feather.GetComponent<CubePickup>();
                for (int k = 0; k < KeyFragmentPaths.Length; k++)
                    pickups.GetArrayElementAtIndex(HotbarItems.KeyFragment1 - 1 + k).objectReferenceValue = PickupPrefab(KeyFragmentPaths[k]);
                pickups.GetArrayElementAtIndex(HotbarItems.WeightStone - 1).objectReferenceValue = PickupPrefab(WeightStonePath);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            PrefabUtility.SaveAsPrefabAsset(player, PlayerPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(player); }
    }

    // Puts the scenes in the build list in the right order.
    private static void UpdateBuildSettings()
    {
        var scenes = EditorBuildSettings.scenes.Where(s => s.path != TitlePath && s.path != LobbyPath && s.path != LevelPath).ToList();
        scenes.Insert(0, new EditorBuildSettingsScene(LevelPath, true));
        scenes.Insert(0, new EditorBuildSettingsScene(LobbyPath, true));
        scenes.Insert(0, new EditorBuildSettingsScene(TitlePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    // ------------------------------------------------------------------ title scene
    private static void BuildTitleScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.25f, 0.12f, 0.1f); RenderSettings.fogStartDistance = 20; RenderSettings.fogEndDistance = 90;
        SetAmbient();

        var pivot = new GameObject("Camera pivot").transform;
        var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
        camGo.tag = "MainCamera";
        camGo.transform.SetParent(pivot, false);
        camGo.transform.localPosition = new Vector3(0, 7, -24);
        camGo.transform.LookAt(new Vector3(0, 3, 0));
        var cam = camGo.GetComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = RenderSettings.fogColor; cam.farClipPlane = 200;

        Sun(new Vector3(35, -40, 0), new Color(1f, 0.82f, 0.7f), 0.9f);

        var world = new GameObject("Scenery").transform;
        var lavaGo = Box("Lava", world, new Vector3(0, LavaY - 1, 0), new Vector3(160, 2, 160), lava, false);
        lavaGo.AddComponent<LavaSurface>().tiling = 14;
        var random = new System.Random(3);
        for (int i = 0; i < 40; i++)
        {
            float angle = (float)random.NextDouble() * 360f;
            float radius = 6f + (float)random.NextDouble() * 40f;
            Vector3 p = Quaternion.Euler(0, angle, 0) * Vector3.forward * radius;
            float top = (float)random.NextDouble() * 9f - 1f;
            float w = 1.5f + (float)random.NextDouble() * 3f;
            Pillar("Column", world, p.x, p.z, top, w, w, i % 3 == 0 ? stone : basalt, false);
        }
        for (int i = 0; i < 4; i++)
            PointLight(world, new Vector3(Mathf.Sin(i * 1.6f) * 14f, LavaY + 2f, Mathf.Cos(i * 1.6f) * 14f), new Color(1f, 0.45f, 0.12f), 28f, 3f);

        var ui = new GameObject("Title Screen");
        ui.AddComponent<TitleScreen>().cameraPivot = pivot;
        EditorSceneManager.SaveScene(scene, TitlePath);
    }

    // ------------------------------------------------------------------ level 1
    private static void BuildLevel1Scene()
    {
        var scene = EditorSceneManager.OpenScene(LevelPath, OpenSceneMode.Single);
        foreach (var existing in scene.GetRootGameObjects())
            if (new[] { "Plane", "Cube", "Cube (1)", "Cube (2)", "Level 1 Course", "Level 1 Items", "Level 1 Scenery" }.Contains(existing.name))
                Object.DestroyImmediate(existing);

        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.32f, 0.16f, 0.13f); RenderSettings.fogStartDistance = 45; RenderSettings.fogEndDistance = 190;
        SetAmbient();
        var sun = scene.GetRootGameObjects().Select(r => r.GetComponent<Light>()).FirstOrDefault(l => l != null && l.type == LightType.Directional);
        if (sun == null) sun = Sun(new Vector3(48, -35, 0), new Color(1f, 0.85f, 0.72f), 1.1f);
        sun.transform.rotation = Quaternion.Euler(48, -35, 0); sun.color = new Color(1f, 0.85f, 0.72f); sun.intensity = 1.1f; sun.shadows = LightShadows.Soft;

        var rootGo = new GameObject("Level 1 Course");
        rootGo.AddComponent<NetworkObject>();
        var course = rootGo.AddComponent<Level1Course>();
        rootGo.AddComponent<GhostPuzzleManager>();
        course.lavaSurfaceY = LavaY;
        var root = rootGo.transform;
        var geo = Group("Geometry", root);
        var devicesGroup = Group("Co-op devices", root);
        var signs = Group("Signs", root);
        var scenery = new GameObject("Level 1 Scenery").transform;
        var items = new GameObject("Level 1 Items").transform;

        // Lava and surroundings
        var lavaGo = Box("Lava", scenery, new Vector3(0, LavaY - 1, 95), new Vector3(110, 2, 270), lava, false);
        lavaGo.AddComponent<LavaSurface>();
        Box("Cliff left", scenery, new Vector3(-58, 4, 95), new Vector3(8, 20, 280), basalt, true);
        Box("Cliff right", scenery, new Vector3(58, 4, 95), new Vector3(8, 20, 280), basalt, true);
        Box("Cliff back", scenery, new Vector3(0, 4, -34), new Vector3(124, 20, 8), basalt, true);
        Box("Cliff front", scenery, new Vector3(0, 4, 232), new Vector3(124, 20, 8), basalt, true);
        var random = new System.Random(7);
        for (int i = 0; i < 46; i++)
        {
            float side = i % 2 == 0 ? -1 : 1;
            float x = side * (13f + (float)random.NextDouble() * 38f);
            float z = -24f + (float)random.NextDouble() * 248f;
            float top = (float)random.NextDouble() * 16f - 2f;
            float w = 2f + (float)random.NextDouble() * 4f;
            Pillar("Column", scenery, x, z, top, w, w * (0.7f + (float)random.NextDouble() * 0.6f), random.NextDouble() < 0.3 ? stone : basalt, true);
        }
        for (int i = 0; i < 18; i++)
        {
            Vector3 p = new Vector3(((float)random.NextDouble() - 0.5f) * 80f, 12f + (float)random.NextDouble() * 22f, 110f + (float)random.NextDouble() * 110f);
            if (Mathf.Abs(p.x) < 12) p.x += Mathf.Sign(p.x + 0.01f) * 14f;
            float s = 1.5f + (float)random.NextDouble() * 3f;
            var rock = Box("Floating rock", scenery, p, new Vector3(s * 1.4f, s * 0.7f, s), skyStone, true);
            Object.DestroyImmediate(rock.GetComponent<Collider>());
            rock.transform.rotation = Quaternion.Euler(0, (float)random.NextDouble() * 360f, 0);
        }
        for (int i = 0; i < 7; i++)
            PointLight(scenery, new Vector3(i % 2 == 0 ? -9 : 9, LavaY + 2.5f, 10 + i * 30), new Color(1f, 0.42f, 0.1f), 30f, 3f);

        // ---------- Start
        Pillar("Start deck", geo, 0, 0, 0, 16, 16, deckStone, true);
        var c0 = MakeCheckpoint("Checkpoint 0 (start)", root, new Vector3(0, 2, 0), new Vector3(16, 4, 16), new Vector3(0, 1.1f, -2), new Vector3(-7, 0, -7));
        for (int i = 1; i <= 8; i++)
        {
            var spawn = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "SpawnPoint" + i);
            if (spawn == null) spawn = new GameObject("SpawnPoint" + i);
            spawn.transform.SetPositionAndRotation(new Vector3(-4.5f + ((i - 1) % 4) * 3f, 1.1f, -4f - ((i - 1) / 4) * 2.2f), Quaternion.identity);
        }
        var groundItems = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "Ground Items");
        if (groundItems != null)
        {
            int n = 0;
            foreach (var pickup in groundItems.GetComponentsInChildren<CubePickup>())
                pickup.transform.position = new Vector3(5.5f, 0.31f, -3f + n++ * 1.3f);
        }
        Sign(signs, new Vector3(5.5f, 2.3f, -0.4f), "Bring the RED, BLUE and YELLOW\ncubes to the gate", 0.09f);
        Sign(signs, new Vector3(-5.5f, 2.3f, 4f), "Find the 3 KEY FRAGMENTS for the summit vault\n(you drop them if you die)", 0.08f, new Color(1f, 0.85f, 0.4f));
        Sign(signs, new Vector3(0, 3.2f, 7), "LEVEL 1  •  THE CALDERA", 0.16f, new Color(1f, 0.6f, 0.2f));

        // ---------- Section 1: lava hop
        Pillar("Hop 1", geo, 0, 11.5f, 0, 3, 3, stone, true);
        Pillar("Hop 2", geo, 2.2f, 16, 0.5f, 2.6f, 2.6f, stone, true);
        Pillar("Hop 3", geo, -1.2f, 20.5f, 1f, 2.6f, 2.6f, stone, true);
        Pillar("Hop 4", geo, 1.5f, 25, 1.5f, 2.4f, 2.4f, stone, true);
        // Key fragment I: a detour pillar to the right of Hop 4.
        Pillar("Key pillar I", geo, 6, 25.5f, 1.5f, 2.2f, 2.2f, deckStone, true);
        var keyHomes = new Transform[3];
        keyHomes[0] = Marker("Key fragment I home", root, new Vector3(6, 2.4f, 25.5f));
        Pickup(items, KeyFragmentPaths[0], keyHomes[0].position);
        MovingSlab("Moving platform 1", root, new Vector3(-4, 1.5f, 30), new Vector2(3, 3), new Vector3(8, 0, 0), 5f, 0f);
        Pillar("Hop 5", geo, 0, 35, 1.5f, 2.6f, 2.6f, stone, true);
        Pillar("Hop 6", geo, -1.5f, 39.5f, 1f, 2.4f, 2.4f, stone, true);

        // ---------- Checkpoint 1 + section 2: hold the bridge
        Pillar("Checkpoint 1 deck", geo, 0, 48, 1, 14, 12, deckStone, true);
        Trim(geo, new Vector3(0, 1, 48), new Vector2(14, 12));
        var c1 = MakeCheckpoint("Checkpoint 1", root, new Vector3(0, 3, 48), new Vector3(14, 4, 12), new Vector3(0, 2.1f, 45), new Vector3(-6.3f, 1, 42.7f));
        var k1 = MakeCrank("Crank 1", devicesGroup, new Vector3(-5, 1, 51.5f));
        Pillar("Far deck", geo, 0, 79, 1, 14, 10, deckStone, true);
        var l1 = MakePlate("Plate 1", devicesGroup, new Vector3(5, 1, 76.5f));
        var stoneSpot1 = Marker("Stone spawn (Plate 1)", root, new Vector3(2.2f, 1.35f, 79f));
        // Key fragment II: a ledge off the left side of the far deck.
        Pillar("Key ledge II", geo, -10.5f, 82, 1.6f, 2.4f, 2.4f, deckStone, true);
        keyHomes[1] = Marker("Key fragment II home", root, new Vector3(-10.5f, 2.5f, 82));
        Pickup(items, KeyFragmentPaths[1], keyHomes[1].position);
        var b1 = MakeBridge("Bridge 1", root, new[] { (CoopDevice)k1, l1 }, Enumerable.Range(0, 8)
            .Select(i => (new Vector3(0, 1, 55.25f + i * 2.5f), new Vector3(3, 0.35f, 2.5f))).ToArray());
        Sign(signs, new Vector3(0, 3.6f, 53.2f), "One holds the crank, the rest cross.\nThen someone stands on the far plate.", 0.08f);

        // ---------- Section 3: to the cube gate
        Pillar("Hop 7", geo, 3, 87.8f, 1.6f, 2.4f, 2.4f, stone, true);
        MovingSlab("Moving platform 2", root, new Vector3(-3.5f, 2f, 93.5f), new Vector2(3, 3), new Vector3(7, 0, 0), 4.2f, 0.3f);
        Pillar("Hop 8", geo, 0, 97.5f, 2f, 2.6f, 2.6f, stone, true);
        Pillar("Gate deck", geo, 0, 107, 2, 14, 14, deckStone, true);
        Trim(geo, new Vector3(0, 2, 107), new Vector2(14, 14));
        var c2 = MakeCheckpoint("Checkpoint 2", root, new Vector3(0, 4, 104), new Vector3(14, 4, 8), new Vector3(0, 3.1f, 103), new Vector3(-6.3f, 2, 100.7f));
        Box("Gate wall left", geo, new Vector3(-5, 4.25f, 110), new Vector3(4, 4.5f, 1), gateMat, true);
        Box("Gate wall right", geo, new Vector3(5, 4.25f, 110), new Vector3(4, 4.5f, 1), gateMat, true);
        Box("Gate lintel", geo, new Vector3(0, 6.75f, 110), new Vector3(14, 0.5f, 1.2f), gold, true);
        var gate = Box("Gate", root, new Vector3(0, 4.25f, 110), new Vector3(6, 4.5f, 0.8f), dark, false);
        var sockets = new[]
        {
            MakeSocket("Socket red", devicesGroup, new Vector3(-4, 2, 107.6f), 1),
            MakeSocket("Socket blue", devicesGroup, new Vector3(0, 2, 107.2f), 2),
            MakeSocket("Socket yellow", devicesGroup, new Vector3(4, 2, 107.6f), 4),
        };
        Sign(signs, new Vector3(0, 7.6f, 109.4f), "PLACE THE CUBES  (right-click)", 0.1f, new Color(1f, 0.8f, 0.3f));
        for (int i = 0; i < 4; i++) Pickup(items, FeatherPath, new Vector3(-3 + i * 2, 2.9f, 112.6f));
        Sign(signs, new Vector3(0, 4.6f, 113.2f), "FEATHERS  •  right-click mid-fall to clutch", 0.08f, new Color(0.8f, 0.95f, 1f));

        // ---------- Section 4: sky climb
        for (int k = 1; k <= 14; k++)
        {
            float top = 2 + 1.25f * k;
            float x = 3.6f * Mathf.Sin(k * 0.8f);
            float z = 114.5f + k * 2.75f;
            SkySlab("Climb " + k, geo, new Vector3(x, top, z), k % 5 == 0 ? new Vector2(3.6f, 3.2f) : new Vector2(2.8f, 2.6f), skyStone);
        }
        // Key fragment III: a floating slab off the left of climb step 7, high over the lava.
        SkySlab("Key slab III", geo, new Vector3(-6.8f, 11.5f, 134.5f), new Vector2(2.4f, 2.4f), deckStone);
        keyHomes[2] = Marker("Key fragment III home", root, new Vector3(-6.8f, 12.4f, 134.5f));
        Pickup(items, KeyFragmentPaths[2], keyHomes[2].position);

        // ---------- Checkpoint 3 + section 5: sky bridge
        SkySlab("Sky deck", geo, new Vector3(0, 20.5f, 161), new Vector2(14, 12), skyStone, 2.4f);
        Trim(geo, new Vector3(0, 20.5f, 161), new Vector2(14, 12));
        var c3 = MakeCheckpoint("Checkpoint 3", root, new Vector3(0, 22.5f, 161), new Vector3(14, 4, 12), new Vector3(0, 21.6f, 158), new Vector3(-6.3f, 20.5f, 155.7f));
        for (int i = 0; i < 2; i++) Pickup(items, FeatherPath, new Vector3(i == 0 ? -3 : 3, 21.4f, 158));
        var l2 = MakePlate("Plate 2", devicesGroup, new Vector3(-5, 20.5f, 164.5f));
        var stoneSpot2 = Marker("Stone spawn (Plate 2)", root, new Vector3(-2.2f, 20.85f, 166.2f));
        SkySlab("Summit", geo, new Vector3(0, 20.5f, 198), new Vector2(16, 16), skyStone, 3f);
        Trim(geo, new Vector3(0, 20.5f, 198), new Vector2(16, 16));
        var k2 = MakeCrank("Crank 2", devicesGroup, new Vector3(5, 20.5f, 193));
        float[] lift = { 0, 0.4f, 0.8f, 0.4f, 0, 0.3f };
        var b2 = MakeBridge("Sky stones", root, new[] { (CoopDevice)l2, k2 }, Enumerable.Range(0, 6)
            .Select(i => (new Vector3(i % 2 == 0 ? -1.6f : 1.6f, 20.5f + lift[i], 169.5f + i * 3.7f), new Vector3(2.6f, 0.5f, 2.6f))).ToArray());
        Sign(signs, new Vector3(0, 23.6f, 166.4f), "The stones only exist while someone\nstands on the plate or holds the far crank", 0.08f);

        // ---------- The vault: a wall across the summit, opened by the three key fragments
        Box("Vault wall left", geo, new Vector3(-5, 22.75f, 196), new Vector3(6, 4.5f, 1), gateMat, true);
        Box("Vault wall right", geo, new Vector3(5, 22.75f, 196), new Vector3(6, 4.5f, 1), gateMat, true);
        Box("Vault lintel", geo, new Vector3(0, 25.25f, 196), new Vector3(16, 0.5f, 1.2f), gold, true);
        var vaultDoor = Box("Vault door", root, new Vector3(0, 22.75f, 196), new Vector3(4, 4.5f, 0.8f), dark, false);
        var vaultSockets = new[]
        {
            MakeSocket("Vault socket I", devicesGroup, new Vector3(-6.2f, 20.5f, 194.3f), HotbarItems.KeyFragment1, 1),
            MakeSocket("Vault socket II", devicesGroup, new Vector3(-4.4f, 20.5f, 194.3f), HotbarItems.KeyFragment2, 1),
            MakeSocket("Vault socket III", devicesGroup, new Vector3(-2.6f, 20.5f, 194.3f), HotbarItems.KeyFragment3, 1),
        };
        Sign(signs, new Vector3(0, 26.2f, 195.4f), "THE VAULT  •  bring all three key fragments", 0.1f, new Color(1f, 0.85f, 0.4f));

        // ---------- Finish
        var pad = Box("Finish pad", geo, new Vector3(0, 20.6f, 200), new Vector3(5, 0.2f, 5), finish, false);
        var finishArea = new GameObject("Finish area").AddComponent<BoxCollider>();
        finishArea.transform.SetParent(root, false);
        finishArea.transform.position = new Vector3(0, 22.2f, 200); finishArea.size = new Vector3(6, 3.6f, 6); finishArea.isTrigger = true;
        Box("Finish beacon", geo, new Vector3(0, 27, 206.5f), new Vector3(1.2f, 12, 1.2f), finish, false);
        PointLight(root, new Vector3(0, 24, 200), new Color(0.3f, 1f, 0.5f), 18, 3);
        Sign(signs, new Vector3(0, 24.2f, 200), "FINISH  •  everyone on the pad", 0.12f, new Color(0.4f, 1f, 0.55f));
        pad.name = "Finish pad";

        // ---------- wiring
        course.devices = new CoopDevice[] { k1, l1, l2, k2 };
        course.bridges = new[] { b1, b2 };
        course.sockets = sockets.Concat(vaultSockets).ToArray();
        course.gate = gate.transform;
        course.vaultDoor = vaultDoor.transform;
        course.keyFragmentPrefabs = KeyFragmentPaths.Select(PickupPrefab).ToArray();
        course.keyFragmentHomes = keyHomes;
        course.weightStonePrefab = PickupPrefab(WeightStonePath);
        course.stoneSpawnPoints = new[] { stoneSpot1, stoneSpot2 };
        course.checkpoints = new[] { c0, c1, c2, c3 };
        course.finishArea = finishArea;
        EditorUtility.SetDirty(course);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Selection.activeGameObject = rootGo;
    }

    // ------------------------------------------------------------------ pieces
    private static Transform Group(string name, Transform parent)
    {
        var go = new GameObject(name); go.transform.SetParent(parent, false); return go.transform;
    }

    // Makes a simple shape (cube, sphere and so on) as a child of something.
    private static GameObject Prim(PrimitiveType type, Transform parent, Vector3 localPosition, Vector3 scale, Material mat, bool collider)
    {
        var go = GameObject.CreatePrimitive(type);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition; go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
        return go;
    }

    // Makes a box with a given centre and size.
    private static GameObject Box(string name, Transform parent, Vector3 center, Vector3 size, Material mat, bool isStatic)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name; go.transform.SetParent(parent, false);
        go.transform.position = center; go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        return go;
    }

    // A column rising out of the lava with its walkable top at `top`.
    private static GameObject Pillar(string name, Transform parent, float x, float z, float top, float width, float length, Material mat, bool isStatic)
    {
        float bottom = LavaY - 3f;
        return Box(name, parent, new Vector3(x, (top + bottom) / 2f, z), new Vector3(width, top - bottom, length), mat, isStatic);
    }

    // A floating slab (sky section) with a smaller rocky underside.
    private static GameObject SkySlab(string name, Transform parent, Vector3 topCenter, Vector2 size, Material mat, float thickness = 0.8f)
    {
        var slab = Box(name, parent, topCenter + Vector3.down * thickness / 2f, new Vector3(size.x, thickness, size.y), mat, true);
        var under = Box(name + " underside", parent, topCenter + Vector3.down * (thickness + 0.6f), new Vector3(size.x * 0.6f, 1.2f, size.y * 0.6f), stone, true);
        Object.DestroyImmediate(under.GetComponent<Collider>());
        return slab;
    }

    // Adds thin glowing strips along the edges of a platform.
    private static void Trim(Transform parent, Vector3 topCenter, Vector2 size)
    {
        float y = topCenter.y + 0.03f;
        var t = Box("Trim", parent, new Vector3(topCenter.x, y, topCenter.z - size.y / 2 + 0.1f), new Vector3(size.x, 0.06f, 0.2f), gold, true);
        Object.DestroyImmediate(t.GetComponent<Collider>());
        t = Box("Trim", parent, new Vector3(topCenter.x, y, topCenter.z + size.y / 2 - 0.1f), new Vector3(size.x, 0.06f, 0.2f), gold, true);
        Object.DestroyImmediate(t.GetComponent<Collider>());
    }

    // Makes a platform that slides back and forth.
    private static void MovingSlab(string name, Transform parent, Vector3 topCenter, Vector2 size, Vector3 travel, float period, float phase)
    {
        var slab = Box(name, parent, topCenter + Vector3.down * 0.3f, new Vector3(size.x, 0.6f, size.y), mover, false);
        var platform = slab.AddComponent<MovingPlatform>();
        platform.travel = travel; platform.period = period; platform.phase = phase;
        var glow = Prim(PrimitiveType.Cube, slab.transform, new Vector3(0, -0.55f, 0), new Vector3(0.7f, 0.15f, 0.7f), cyan, false);
        glow.name = "Glow";
    }

    // Makes a checkpoint: the area that triggers it, the place to respawn, and its beacon.
    private static Checkpoint MakeCheckpoint(string name, Transform parent, Vector3 areaCenter, Vector3 areaSize, Vector3 spawnPos, Vector3 beaconBase)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var cp = go.AddComponent<Checkpoint>();
        var area = go.AddComponent<BoxCollider>();
        go.transform.position = areaCenter;
        area.size = areaSize; area.isTrigger = true;
        cp.area = area;
        var spawn = new GameObject("Spawn"); spawn.transform.SetParent(go.transform, false);
        spawn.transform.position = spawnPos; spawn.transform.rotation = Quaternion.identity;
        cp.spawn = spawn.transform;
        var pole = Box("Beacon pole", go.transform, beaconBase + Vector3.up * 1.5f, new Vector3(0.2f, 3f, 0.2f), dark, false);
        Object.DestroyImmediate(pole.GetComponent<Collider>());
        var lamp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        lamp.name = "Beacon"; lamp.transform.SetParent(go.transform, false);
        lamp.transform.position = beaconBase + Vector3.up * 3.2f; lamp.transform.localScale = Vector3.one * 0.55f;
        Object.DestroyImmediate(lamp.GetComponent<Collider>());
        lamp.GetComponent<Renderer>().sharedMaterial = gold;
        cp.beacon = lamp.GetComponent<Renderer>();
        cp.beaconLight = PointLight(lamp.transform, lamp.transform.position, new Color(1f, 0.8f, 0.25f), 8, 1);
        return cp;
    }

    // Makes a crank.
    private static CoopCrank MakeCrank(string name, Transform parent, Vector3 floor)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = floor;
        var crank = go.AddComponent<CoopCrank>();
        crank.displayName = name;
        Prim(PrimitiveType.Cylinder, go.transform, new Vector3(0, 0.5f, 0), new Vector3(0.8f, 0.5f, 0.8f), dark, true).name = "Base";
        var glow = Prim(PrimitiveType.Cylinder, go.transform, new Vector3(0, 1.03f, 0), new Vector3(0.9f, 0.04f, 0.9f), cyan, false);
        glow.name = "Glow ring";
        crank.glow = glow.GetComponent<Renderer>();
        var handle = new GameObject("Handle"); handle.transform.SetParent(go.transform, false);
        handle.transform.localPosition = new Vector3(0, 1.15f, 0);
        Prim(PrimitiveType.Cube, handle.transform, new Vector3(0.45f, 0, 0), new Vector3(0.9f, 0.12f, 0.12f), dark, false);
        Prim(PrimitiveType.Cylinder, handle.transform, new Vector3(0.85f, 0.2f, 0), new Vector3(0.14f, 0.22f, 0.14f), gold, false);
        crank.handle = handle.transform;
        crank.label = Sign(go.transform, floor + Vector3.up * 2.2f, "HOLD  E", 0.11f);
        return crank;
    }

    // Makes a pressure plate.
    private static CoopPlate MakePlate(string name, Transform parent, Vector3 floor)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = floor;
        var plate = go.AddComponent<CoopPlate>();
        plate.displayName = name;
        plate.size = new Vector2(2.4f, 2.4f);
        var top = Prim(PrimitiveType.Cube, go.transform, new Vector3(0, 0.06f, 0), new Vector3(2.4f, 0.12f, 2.4f), cyan, true);
        top.name = "Pad";
        plate.top = top.transform; plate.glow = top.GetComponent<Renderer>();
        foreach (var (pos, scale) in new[]
        {
            (new Vector3(0, 0.05f, 1.35f), new Vector3(2.9f, 0.1f, 0.25f)), (new Vector3(0, 0.05f, -1.35f), new Vector3(2.9f, 0.1f, 0.25f)),
            (new Vector3(1.35f, 0.05f, 0), new Vector3(0.25f, 0.1f, 2.45f)), (new Vector3(-1.35f, 0.05f, 0), new Vector3(0.25f, 0.1f, 2.45f)),
        })
            Prim(PrimitiveType.Cube, go.transform, pos, scale, dark, false).name = "Frame";
        plate.label = Sign(go.transform, floor + Vector3.up * 1.7f, "STAND HERE", 0.1f);
        return plate;
    }

    // Makes a bridge out of planks and links it to the devices that hold it up.
    private static CoopBridge MakeBridge(string name, Transform parent, CoopDevice[] drivers, (Vector3 topCenter, Vector3 size)[] pieces)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pieces[0].topCenter;
        var bridge = go.AddComponent<CoopBridge>();
        bridge.drivers = drivers;
        bridge.plankMaterial = plank; bridge.warningMaterial = warning;
        bridge.planks = new GameObject[pieces.Length];
        for (int i = 0; i < pieces.Length; i++)
        {
            var piece = Box("Plank " + (i + 1), go.transform, pieces[i].topCenter + Vector3.down * pieces[i].size.y / 2f, pieces[i].size, plank, false);
            bridge.planks[i] = piece;
        }
        return bridge;
    }

    // Makes a socket that takes one kind of item.
    private static CubeSocket MakeSocket(string name, Transform parent, Vector3 floor, byte item, int group = 0)
    {
        var go = Box(name, parent, floor + Vector3.up * 0.5f, new Vector3(0.9f, 1f, 0.9f), pedestal, false);
        var socket = go.AddComponent<CubeSocket>();
        socket.requiredItem = item;
        socket.group = group;
        socket.target = go.GetComponent<Collider>();
        var indicator = Prim(PrimitiveType.Cube, go.transform, new Vector3(0, 0.62f, 0), new Vector3(0.45f, 0.2f, 0.45f), cyan, false);
        indicator.name = "Colour indicator";
        socket.indicator = indicator.GetComponent<Renderer>();
        var slot = new GameObject("Cube slot"); slot.transform.SetParent(go.transform, false);
        slot.transform.position = floor + Vector3.up * 1.4f;
        socket.cubeSlot = slot.transform;
        Sign(parent, floor + Vector3.up * 2.3f, HotbarItems.Name(item).ToUpper(), 0.08f, HotbarItems.Color(item));
        return socket;
    }

    // Places an item to pick up.
    private static GameObject Pickup(Transform parent, string prefabPath, Vector3 position)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) return null;
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
        go.transform.SetParent(parent, true);
        go.transform.position = position;
        return go;
    }

    // Makes an empty marker at a position.
    private static Transform Marker(string name, Transform parent, Vector3 position)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        return go.transform;
    }

    // Makes a floating text sign.
    private static WorldLabel Sign(Transform parent, Vector3 position, string text, float size, Color? color = null)
    {
        var go = new GameObject("Sign: " + text.Split('\n')[0]);
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        var label = go.AddComponent<WorldLabel>();
        label.text = text; label.size = size; label.color = color ?? Color.white;
        return label;
    }

    // Makes the sun.
    private static Light Sun(Vector3 euler, Color color, float intensity)
    {
        var go = new GameObject("Directional Light");
        var light = go.AddComponent<Light>();
        light.type = LightType.Directional; light.color = color; light.intensity = intensity; light.shadows = LightShadows.Soft;
        go.transform.rotation = Quaternion.Euler(euler);
        return light;
    }

    // Makes a small light.
    private static Light PointLight(Transform parent, Vector3 position, Color color, float range, float intensity)
    {
        var go = new GameObject("Light");
        go.transform.SetParent(parent, true);
        go.transform.position = position;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point; light.color = color; light.range = range; light.intensity = intensity; light.shadows = LightShadows.None;
        return light;
    }

    // Sets the colour of the light that fills the shadows.
    private static void SetAmbient()
    {
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.42f, 0.38f, 0.45f);
        RenderSettings.ambientEquatorColor = new Color(0.45f, 0.26f, 0.18f);
        RenderSettings.ambientGroundColor = new Color(0.55f, 0.2f, 0.06f);
    }

    // Creates a folder if it is not there yet.
    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = path.Substring(0, path.LastIndexOf('/'));
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(parent.Length + 1));
    }
}
