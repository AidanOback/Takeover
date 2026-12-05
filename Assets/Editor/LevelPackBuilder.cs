using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Builds the lobby (waiting room) and the three levels (Skyline, The Vault, The Foundry), and moves the
// PossessionManager out of the boot scene into a prefab the host spawns, so players who join while the host is in
// the lobby still get it. Re-runnable: every scene it builds is made from scratch each time.
//   Takeover > Levels > Build everything (lobby + levels)
// This file is the kit (materials, platforms, devices) and the lobby. The levels are in LevelPackBuilder.Levels.cs.
public static partial class LevelPackBuilder
{
    private const string BootPath = "Assets/Scenes/SampleScene.unity";
    private const string TitlePath = "Assets/Scenes/Title.unity";
    private const string LobbyPath = "Assets/Scenes/Lobby.unity";
    private const string SkylinePath = "Assets/Scenes/Skyline.unity";
    private const string VaultPath = "Assets/Scenes/Vault.unity";
    private const string FoundryPath = "Assets/Scenes/Foundry.unity";
    // Scenes that are no longer in the game. The Caldera (Level1) stays on disk; the others were renamed.
    private static readonly string[] RetiredPaths =
    {
        "Assets/Scenes/Level1.unity", "Assets/Scenes/Level2.unity", "Assets/Scenes/Level3.unity", "Assets/Scenes/Level4.unity",
    };
    private const string MatRoot = "Assets/Materials/Levels";
    private const string ItemFolder = "Assets/Prefabs/Items/";
    private const string ManagerPrefabPath = "Assets/Prefabs/PossessionManager.prefab";
    private const string NetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";

    // The look of one level: its folder of materials and the materials themselves.
    private sealed class Theme
    {
        public string name;
        public Material deck, block, under, trim, dark, glow, plank, warning, gate, finish, mover, pedestal, wall, extra, glass;
    }

    // What is being built right now.
    private static Scene scene;
    private static Theme T;
    private static Level1Course course;
    private static Transform root, geo, devs, signs, scenery, items;
    private static readonly List<CoopDevice> devices = new List<CoopDevice>();
    private static readonly List<CoopBridge> bridges = new List<CoopBridge>();
    private static readonly List<Checkpoint> checkpoints = new List<Checkpoint>();
    private static readonly List<CubeSocket> sockets = new List<CubeSocket>();
    private static readonly List<Transform> stoneSpots = new List<Transform>();
    private static readonly Transform[] keyHomes = new Transform[3];
    // NaN: platforms are floating slabs. Otherwise they are columns that go down to this height.
    private static float pillarBottom = float.NaN;

    // ------------------------------------------------------------------ menu
    [MenuItem("Takeover/Levels/Build everything (lobby + levels)", priority = 0)]
    public static void BuildEverythingMenu()
    {
        if (!Ready()) return;
        BuildEverything();
        EditorUtility.DisplayDialog("Takeover", "Built the lobby, Skyline, The Vault and The Foundry.\n\nTo play: open Title and press Play, then Host.", "OK");
    }

    // Menu item: rebuilds the waiting room.
    [MenuItem("Takeover/Levels/Rebuild lobby", priority = 20)]
    public static void RebuildLobbyMenu() { if (Ready()) { BuildLobby(); UpdateBuildSettings(); AssetDatabase.SaveAssets(); } }

    // Menu item: rebuilds Skyline.
    [MenuItem("Takeover/Levels/Rebuild Level 1 (Skyline)", priority = 21)]
    public static void RebuildSkylineMenu() { if (Ready()) { BuildSkyline(); UpdateBuildSettings(); AssetDatabase.SaveAssets(); } }

    // Menu item: rebuilds the Vault.
    [MenuItem("Takeover/Levels/Rebuild Level 2 (The Vault)", priority = 22)]
    public static void RebuildVaultMenu() { if (Ready()) { BuildVault(); UpdateBuildSettings(); AssetDatabase.SaveAssets(); } }

    // Menu item: rebuilds the Foundry.
    [MenuItem("Takeover/Levels/Rebuild Level 3 (The Foundry)", priority = 23)]
    public static void RebuildFoundryMenu() { if (Ready()) { BuildFoundry(); UpdateBuildSettings(); AssetDatabase.SaveAssets(); } }

    // Menu item: sets up the scene that holds the network manager.
    [MenuItem("Takeover/Levels/Set up the session (spawned PossessionManager)", priority = 40)]
    public static void SetUpSessionMenu() { if (Ready()) { SetUpSession(); AssetDatabase.SaveAssets(); } }

    // No dialogs: also what automation calls.
    public static void BuildEverything()
    {
        SetUpSession();
        BuildLobby();
        BuildSkyline();
        BuildVault();
        BuildFoundry();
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

    // Puts the scenes in the build list in the right order.
    public static void UpdateBuildSettings()
    {
        string[] ordered = { TitlePath, BootPath, LobbyPath, SkylinePath, VaultPath, FoundryPath };
        var scenes = ordered.Where(p => AssetDatabase.LoadAssetAtPath<SceneAsset>(p) != null).Select(p => new EditorBuildSettingsScene(p, true)).ToList();
        scenes.AddRange(EditorBuildSettings.scenes.Where(s => !ordered.Contains(s.path) && !RetiredPaths.Contains(s.path)));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    // ------------------------------------------------------------------ session
    // The PossessionManager used to sit in the boot scene. A player who joins while the host is in another scene
    // never loads the boot scene, so they could not find it. Now the host spawns it from a prefab.
    public static void SetUpSession()
    {
        var boot = EditorSceneManager.OpenScene(BootPath, OpenSceneMode.Single);
        var roots = boot.GetRootGameObjects();
        var managerGo = roots.FirstOrDefault(r => r.GetComponent<NetworkManager>() != null);
        if (managerGo == null) throw new InvalidOperationException("No NetworkManager in " + BootPath);

        var placed = roots.Select(r => r.GetComponent<PossessionManager>()).FirstOrDefault(p => p != null);
        if (placed != null)
        {
            EnsureFolder("Assets/Prefabs");
            PrefabUtility.SaveAsPrefabAsset(placed.gameObject, ManagerPrefabPath);
            Object.DestroyImmediate(placed.gameObject);
        }
        var prefab = AssetDatabase.LoadAssetAtPath<PossessionManager>(ManagerPrefabPath);
        if (prefab == null) throw new InvalidOperationException("Missing " + ManagerPrefabPath);

        var bootstrap = managerGo.GetComponent<SessionBootstrap>();
        if (bootstrap == null) bootstrap = managerGo.AddComponent<SessionBootstrap>();
        bootstrap.possessionManagerPrefab = prefab;
        EditorUtility.SetDirty(bootstrap);

        var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
        if (list != null && !list.Contains(prefab.gameObject))
        {
            list.Add(new NetworkPrefab { Prefab = prefab.gameObject });
            EditorUtility.SetDirty(list);
        }
        EditorSceneManager.MarkSceneDirty(boot);
        EditorSceneManager.SaveScene(boot);
        AssetDatabase.SaveAssets();
    }

    // ------------------------------------------------------------------ lobby
    public static void BuildLobby()
    {
        var t = new Theme { name = "Lobby" };
        t.deck = Mat(t, "Deck", new Color(0.23f, 0.24f, 0.34f));
        t.block = Mat(t, "Block", new Color(0.30f, 0.31f, 0.44f));
        t.under = Mat(t, "Underside", new Color(0.11f, 0.11f, 0.18f));
        t.trim = Mat(t, "Trim", new Color(1f, 0.75f, 0.25f), 1.3f);
        t.dark = Mat(t, "DarkMetal", new Color(0.13f, 0.14f, 0.2f), 0, 0.5f);
        t.glow = Mat(t, "Glow", new Color(0.2f, 0.75f, 1f), 1.6f);
        t.finish = Mat(t, "Pad", new Color(0.12f, 0.95f, 0.4f), 1.2f);
        t.wall = Mat(t, "Rock", new Color(0.17f, 0.17f, 0.26f));
        t.extra = Mat(t, "Lantern", new Color(1f, 0.6f, 0.25f), 2.2f);

        scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.SaveScene(scene, LobbyPath);
        T = t; pillarBottom = float.NaN;
        devices.Clear(); bridges.Clear(); checkpoints.Clear(); sockets.Clear(); stoneSpots.Clear();
        for (int i = 0; i < keyHomes.Length; i++) keyHomes[i] = null;
        course = null;

        Atmosphere(new Color(0.09f, 0.09f, 0.19f), 35, 150, new Color(0.38f, 0.40f, 0.62f), new Color(0.30f, 0.26f, 0.40f), new Color(0.16f, 0.13f, 0.2f));
        Sky(new Color(0.34f, 0.34f, 0.62f), new Color(0.07f, 0.07f, 0.15f), 0.85f);
        Sun(new Vector3(38, -28, 0), new Color(0.80f, 0.82f, 1f), 0.9f);

        root = new GameObject("Lobby").transform;
        geo = Group("Geometry", root); devs = Group("Launch pad", root); signs = Group("Signs", root);
        scenery = new GameObject("Lobby Scenery").transform; items = null;

        // The plaza
        Deck("Plaza", V(0, 0, 0), 28, 22);
        foreach (var (pos, size) in new[]
        {
            (V(0, 0.5f, -10.75f), V(28, 1, 0.5f)), (V(-13.75f, 0.5f, 0), V(0.5f, 1, 22)),
            (V(-8.5f, 0.5f, 10.75f), V(11, 1, 0.5f)), (V(8.5f, 0.5f, 10.75f), V(11, 1, 0.5f)),
            (V(13.75f, 0.5f, -6.5f), V(0.5f, 1, 9)), (V(13.75f, 0.5f, 7.5f), V(0.5f, 1, 7)),
        })
            Box("Parapet", geo, pos, size, T.block);
        Spawns(V(0, 0, -6.5f));
        var respawn = new GameObject("Respawn").transform;
        respawn.SetParent(root, false); respawn.position = V(0, 0, -6.5f);
        var rules = root.gameObject.AddComponent<LevelRules>();
        rules.respawnPoints = new[] { respawn };
        rules.killHeight = -12f;
        rules.firstPossessionDelay = 100000f;

        // Launch pad
        var pad = Box("Launch pad", devs, V(0, 0.05f, 4), V(7, 0.1f, 7), T.glow);
        foreach (var (pos, size) in new[]
        {
            (V(0, 0.06f, 7.65f), V(7.6f, 0.12f, 0.3f)), (V(0, 0.06f, 0.35f), V(7.6f, 0.12f, 0.3f)),
            (V(3.65f, 0.06f, 4), V(0.3f, 0.12f, 7)), (V(-3.65f, 0.06f, 4), V(0.3f, 0.12f, 7)),
        })
            Box("Pad frame", devs, pos, size, T.dark, false);
        var area = new GameObject("Launch area").AddComponent<BoxCollider>();
        area.transform.SetParent(devs, false); area.transform.position = V(0, 1.8f, 4);
        area.size = V(7, 3.6f, 7); area.isTrigger = true;
        foreach (float x in new[] { -4.4f, 4.4f })
        {
            Box("Arch post", geo, V(x, 2.75f, 8.4f), V(0.6f, 5.5f, 0.6f), T.dark);
            Deco("Arch lamp", V(x, 5.7f, 8.4f), V(0.8f, 0.4f, 0.8f), T.extra);
            PointLight(scenery, V(x, 5.2f, 7.8f), new Color(1f, 0.7f, 0.35f), 14, 2.2f);
        }
        Deco("Arch beam", V(0, 5.4f, 8.4f), V(9.4f, 0.5f, 0.7f), T.trim);
        var padLabel = Sign(signs, V(0, 3.1f, 4), "", 0.2f, null, 40);

        // Level board
        Deco("Board", V(0, 8.2f, 12.4f), V(15, 5, 0.5f), T.dark);
        Deco("Board frame", V(0, 8.2f, 12.6f), V(15.6f, 5.6f, 0.3f), T.trim);
        Deco("Board post", V(-6, 2.8f, 12.4f), V(0.5f, 6.4f, 0.5f), T.dark);
        Deco("Board post", V(6, 2.8f, 12.4f), V(0.5f, 6.4f, 0.5f), T.dark);
        var board = Sign(signs, V(0, 8.2f, 12.0f), "", 0.2f, new Color(1f, 0.85f, 0.35f), 80);
        Sign(signs, V(0, 11.9f, 12.2f), "ARTIFICIAL INCOMPETENCE", 0.26f, new Color(1f, 0.55f, 0.2f), 80);

        var roomGo = new GameObject("Lobby Room");
        roomGo.AddComponent<NetworkObject>();
        var room = roomGo.AddComponent<LobbyRoom>();
        room.launchArea = area; room.board = board; room.padLabel = padLabel; room.padGlow = pad.GetComponent<Renderer>();

        // Face editor, copied from the boot scene so people can change faces while they wait.
        var boot = EditorSceneManager.OpenScene(BootPath, OpenSceneMode.Additive);
        var copies = new Dictionary<string, GameObject>();
        foreach (var source in boot.GetRootGameObjects())
        {
            if (source.name != "FaceEditorCanvas" && source.name != "EventSystem" && source.name != "FaceCustomizationStation") continue;
            var copy = Object.Instantiate(source);
            copy.name = source.name;
            SceneManager.MoveGameObjectToScene(copy, scene);
            copies[source.name] = copy;
        }
        EditorSceneManager.CloseScene(boot, true);
        SceneManager.SetActiveScene(scene);
        if (copies.TryGetValue("FaceCustomizationStation", out var stationGo) && copies.TryGetValue("FaceEditorCanvas", out var canvasGo))
        {
            stationGo.transform.position = V(-9.5f, 0.5f, -3);
            var station = stationGo.GetComponent<FaceCustomizationStation>();
            var so = new SerializedObject(station);
            so.FindProperty("faceEditor").objectReferenceValue = canvasGo.GetComponentInChildren<FaceEditor>(true);
            so.ApplyModifiedPropertiesWithoutUndo();
            // The copied Done button still points at the boot scene's station: point it at this one.
            foreach (var button in canvasGo.GetComponentsInChildren<UnityEngine.UI.Button>(true))
            {
                var buttonSo = new SerializedObject(button);
                var calls = buttonSo.FindProperty("m_OnClick.m_PersistentCalls.m_Calls");
                for (int i = 0; i < calls.arraySize; i++)
                {
                    var call = calls.GetArrayElementAtIndex(i);
                    if (call.FindPropertyRelative("m_MethodName").stringValue == nameof(FaceCustomizationStation.DoneEditing))
                        call.FindPropertyRelative("m_Target").objectReferenceValue = station;
                }
                buttonSo.ApplyModifiedPropertiesWithoutUndo();
            }
            // The same editor as a prefab, so Settings > Character can open it in any level (FaceEditing).
            EnsureFolder("Assets/Resources");
            PrefabUtility.SaveAsPrefabAsset(canvasGo, "Assets/Resources/FaceEditorCanvas.prefab");
            Box("Station plinth", geo, V(-9.5f, 0.02f, -3), V(3, 0.04f, 3), T.trim, false);
            Sign(signs, V(-9.5f, 2.4f, -3), "FACE EDITOR", 0.1f, new Color(0.7f, 0.9f, 1f));
            PointLight(scenery, V(-9.5f, 3, -3), new Color(0.5f, 0.8f, 1f), 9, 1.6f);
        }

        // Something to do while waiting: a short hop course off the right side.
        Solid("Practice hop 1", V(16.4f, 0.3f, 0.6f), 2.6f, 2.6f);
        Solid("Practice hop 2", V(20.2f, 0.9f, 2.6f), 2.4f, 2.4f);
        Solid("Practice hop 3", V(23.8f, 1.5f, 0.2f), 2.4f, 2.4f);
        Solid("Practice beam", V(28.6f, 1.5f, 0.2f), 6f, 1.4f);
        Solid("Practice island", V(35f, 2.1f, 0.2f), 6, 6, T.deck);
        PointLight(scenery, V(35, 5, 0.2f), new Color(0.5f, 0.8f, 1f), 12, 2f);


        // Scenery
        var random = new System.Random(11);
        for (int i = 0; i < 26; i++)
        {
            float angle = (float)random.NextDouble() * Mathf.PI * 2f, radius = 34f + (float)random.NextDouble() * 60f;
            Vector3 p = V(Mathf.Cos(angle) * radius, -8f + (float)random.NextDouble() * 30f, Mathf.Sin(angle) * radius);
            if (p.x > 12 && p.x < 44 && Mathf.Abs(p.z) < 12) continue;
            float s = 2f + (float)random.NextDouble() * 5f;
            var rock = Deco("Floating rock", p, V(s * 1.5f, s * 0.7f, s), i % 4 == 0 ? T.block : T.wall);
            rock.transform.rotation = Quaternion.Euler(0, (float)random.NextDouble() * 360f, (float)random.NextDouble() * 14f - 7f);
            if (i % 5 == 0) Deco("Rock lantern", p + Vector3.up * (s * 0.35f + 0.3f), V(0.5f, 0.6f, 0.5f), T.extra);
        }
        foreach (var corner in new[] { V(-12.6f, 0, -9.6f), V(12.6f, 0, -9.6f), V(-12.6f, 0, 9.6f), V(12.6f, 0, 9.6f) })
        {
            Deco("Lamp post", corner + Vector3.up * 1.9f, V(0.25f, 3.8f, 0.25f), T.dark);
            Deco("Lamp", corner + Vector3.up * 3.95f, V(0.6f, 0.5f, 0.6f), T.extra);
            PointLight(scenery, corner + Vector3.up * 3.6f, new Color(1f, 0.7f, 0.35f), 13, 2f);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, LobbyPath);
        RefreshIds(LobbyPath);
    }

    // ------------------------------------------------------------------ scene plumbing
    private static void Begin(string path, string label, Theme theme, float pillarsDownTo = float.NaN)
    {
        scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        // Saved before anything is added: objects in a scene with a file get stable network ids.
        EditorSceneManager.SaveScene(scene, path);
        T = theme; pillarBottom = pillarsDownTo;
        devices.Clear(); bridges.Clear(); checkpoints.Clear(); sockets.Clear(); stoneSpots.Clear();
        for (int i = 0; i < keyHomes.Length; i++) keyHomes[i] = null;

        var rootGo = new GameObject(label + " Course");
        rootGo.AddComponent<NetworkObject>();
        course = rootGo.AddComponent<Level1Course>();
        rootGo.AddComponent<GhostPuzzleManager>();
        root = rootGo.transform;
        geo = Group("Geometry", root); devs = Group("Co-op devices", root); signs = Group("Signs", root);
        scenery = new GameObject(label + " Scenery").transform;
        items = new GameObject(label + " Items").transform;
    }

    // Finishes a level: hands the lists of devices, bridges and so on to the level script and saves the scene.
    private static void End(string path)
    {
        course.devices = devices.ToArray();
        course.bridges = bridges.ToArray();
        course.sockets = sockets.ToArray();
        course.checkpoints = checkpoints.ToArray();
        if (stoneSpots.Count > 0)
        {
            course.weightStonePrefab = AssetDatabase.LoadAssetAtPath<CubePickup>(ItemFolder + "WeightStone.prefab");
            course.stoneSpawnPoints = stoneSpots.ToArray();
            course.stoneSpawnChance = 1f;   // always there: these levels are built around having it
            if (course.weightStonePrefab == null) Debug.LogError("Missing item prefab WeightStone");
        }
        if (keyHomes.Any(home => home != null))
        {
            course.keyFragmentPrefabs = Enumerable.Range(1, 3).Select(k => AssetDatabase.LoadAssetAtPath<CubePickup>(ItemFolder + "KeyFragment" + k + ".prefab")).ToArray();
            course.keyFragmentHomes = keyHomes.ToArray();
        }
        if (devices.Count > 32) throw new InvalidOperationException(path + " has more than 32 devices.");
        EditorUtility.SetDirty(course);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, path);
        RefreshIds(path);
    }

    // Netcode gives every placed NetworkObject an id when the scene is loaded in the editor. Load it once more
    // and save, so the ids in the file are the final ones.
    private static void RefreshIds(string path)
    {
        var reopened = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        EditorSceneManager.MarkSceneDirty(reopened);
        EditorSceneManager.SaveScene(reopened);
        var seen = new HashSet<uint>();
        foreach (var networkObject in Object.FindObjectsByType<NetworkObject>(FindObjectsInactive.Include))
        {
            uint id = (uint)new SerializedObject(networkObject).FindProperty("GlobalObjectIdHash").longValue;
            if (id == 0 || !seen.Add(id)) Debug.LogError(path + ": bad network id on " + networkObject.name + " (" + id + ")");
        }
    }

    // Sets a level's fog and the colour of its sky light.
    private static void Atmosphere(Color fog, float fogStart, float fogEnd, Color sky, Color equator, Color ground)
    {
        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = fog; RenderSettings.fogStartDistance = fogStart; RenderSettings.fogEndDistance = fogEnd;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = sky; RenderSettings.ambientEquatorColor = equator; RenderSettings.ambientGroundColor = ground;
        if (course != null) { course.fogColor = fog; course.fogStart = fogStart; course.fogEnd = fogEnd; }
    }

    // The sky behind everything. Fog doesn't reach it, so its horizon colour is chosen to match the fog.
    private static void Sky(Color tint, Color ground, float exposure)
    {
        EnsureFolder(MatRoot + "/" + T.name);
        string path = MatRoot + "/" + T.name + "/Sky.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Skybox/Procedural"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_SkyTint", tint);
        mat.SetColor("_GroundColor", ground);
        mat.SetFloat("_Exposure", exposure);
        mat.SetFloat("_SunSize", 0.035f);
        EditorUtility.SetDirty(mat);
        RenderSettings.skybox = mat;
    }

    // ------------------------------------------------------------------ materials
    private static Material Mat(Theme theme, string name, Color color, float emission = 0, float smooth = 0.15f)
    {
        EnsureFolder(MatRoot + "/" + theme.name);
        string path = MatRoot + "/" + theme.name + "/" + name + ".mat";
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

    // Makes a see-through material.
    private static Material Glass(Theme theme, string name, Color color)
    {
        var mat = Mat(theme, name, color, 0, 0.9f);
        mat.SetFloat("_Surface", 1);
        mat.SetFloat("_Blend", 0);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // Creates a folder if it is not there yet.
    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = path.Substring(0, path.LastIndexOf('/'));
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(parent.Length + 1));
    }

    // ------------------------------------------------------------------ pieces
    private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

    // Makes an empty object to keep related things together.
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
    private static GameObject Box(string name, Transform parent, Vector3 center, Vector3 size, Material mat, bool collider = true)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name; go.transform.SetParent(parent, false);
        go.transform.position = center; go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
        return go;
    }

    // Scenery: no collider, so nobody stands on it and the AI's map ignores it.
    private static GameObject Deco(string name, Vector3 center, Vector3 size, Material mat)
    {
        var go = Box(name, scenery, center, size, mat, false);
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        return go;
    }

    // A platform with its walkable top at `top`: a floating slab, or a column in levels with a floor of lava.
    private static GameObject Solid(string name, Vector3 top, float width, float length, Material mat = null, float thickness = 0.8f)
    {
        if (mat == null) mat = T.block;
        GameObject go;
        if (!float.IsNaN(pillarBottom))
            go = Box(name, geo, V(top.x, (top.y + pillarBottom) / 2f, top.z), V(width, top.y - pillarBottom, length), mat);
        else
        {
            go = Box(name, geo, top + Vector3.down * thickness / 2f, V(width, thickness, length), mat);
            var under = Box(name + " underside", geo, top + Vector3.down * (thickness + 0.45f), V(width * 0.62f, 0.9f, length * 0.62f), T.under, false);
            GameObjectUtility.SetStaticEditorFlags(under, StaticEditorFlags.BatchingStatic);
        }
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        return go;
    }

    // A big platform with glowing edges.
    private static GameObject Deck(string name, Vector3 top, float width, float length)
    {
        var go = Solid(name, top, width, length, T.deck, 1.4f);
        float y = top.y + 0.03f;
        foreach (var (pos, size) in new[]
        {
            (V(top.x, y, top.z - length / 2 + 0.1f), V(width, 0.06f, 0.2f)), (V(top.x, y, top.z + length / 2 - 0.1f), V(width, 0.06f, 0.2f)),
            (V(top.x - width / 2 + 0.1f, y, top.z), V(0.2f, 0.06f, length)), (V(top.x + width / 2 - 0.1f, y, top.z), V(0.2f, 0.06f, length)),
        })
            GameObjectUtility.SetStaticEditorFlags(Box("Trim", geo, pos, size, T.trim, false), StaticEditorFlags.BatchingStatic);
        return go;
    }

    // Makes a platform that slides back and forth.
    private static void Mover(string name, Vector3 top, float width, float length, Vector3 travel, float period, float phase = 0f)
    {
        var slab = Box(name, root, top + Vector3.down * 0.3f, V(width, 0.6f, length), T.mover);
        var platform = slab.AddComponent<MovingPlatform>();
        platform.travel = travel; platform.period = period; platform.phase = phase;
        Prim(PrimitiveType.Cube, slab.transform, V(0, -0.55f, 0), V(0.7f, 0.15f, 0.7f), T.glow, false).name = "Glow";
    }

    // Makes the eight places players can appear at.
    private static void Spawns(Vector3 floor)
    {
        for (int i = 0; i < 8; i++)
        {
            var spawn = new GameObject("SpawnPoint" + (i + 1));
            spawn.transform.SetPositionAndRotation(floor + V(-4.5f + (i % 4) * 3f, 1.1f, -(i / 4) * 2.2f), Quaternion.identity);
        }
    }

    // A team checkpoint covering a platform whose top centre is `top`.
    private static Checkpoint Check(string name, Vector3 top, float width, float length, float spawnZ = float.NaN)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.transform.position = top + Vector3.up * 2f;
        var cp = go.AddComponent<Checkpoint>();
        var area = go.AddComponent<BoxCollider>();
        area.size = V(width, 4, length); area.isTrigger = true;
        cp.area = area;
        var spawn = new GameObject("Spawn"); spawn.transform.SetParent(go.transform, false);
        spawn.transform.position = V(top.x, top.y + 1.1f, float.IsNaN(spawnZ) ? top.z - length / 2f + 3f : spawnZ);
        spawn.transform.rotation = Quaternion.identity;
        cp.spawn = spawn.transform;
        Vector3 beaconBase = V(top.x - width / 2f + 0.7f, top.y, top.z - length / 2f + 0.7f);
        Box("Beacon pole", go.transform, beaconBase + Vector3.up * 1.5f, V(0.2f, 3f, 0.2f), T.dark, false);
        var lamp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        lamp.name = "Beacon"; lamp.transform.SetParent(go.transform, false);
        lamp.transform.position = beaconBase + Vector3.up * 3.2f; lamp.transform.localScale = Vector3.one * 0.55f;
        Object.DestroyImmediate(lamp.GetComponent<Collider>());
        lamp.GetComponent<Renderer>().sharedMaterial = T.trim;
        cp.beacon = lamp.GetComponent<Renderer>();
        cp.beaconLight = PointLight(lamp.transform, lamp.transform.position, new Color(1f, 0.8f, 0.25f), 8, 1);
        checkpoints.Add(cp);
        return cp;
    }

    // Makes a crank.
    private static CoopCrank Crank(string name, Vector3 floor)
    {
        var go = new GameObject(name);
        go.transform.SetParent(devs, false);
        go.transform.position = floor;
        var crank = go.AddComponent<CoopCrank>();
        crank.displayName = name;
        Prim(PrimitiveType.Cylinder, go.transform, V(0, 0.5f, 0), V(0.8f, 0.5f, 0.8f), T.dark, true).name = "Base";
        var glow = Prim(PrimitiveType.Cylinder, go.transform, V(0, 1.03f, 0), V(0.9f, 0.04f, 0.9f), T.glow, false);
        glow.name = "Glow ring";
        crank.glow = glow.GetComponent<Renderer>();
        var handle = new GameObject("Handle"); handle.transform.SetParent(go.transform, false);
        handle.transform.localPosition = V(0, 1.15f, 0);
        Prim(PrimitiveType.Cube, handle.transform, V(0.45f, 0, 0), V(0.9f, 0.12f, 0.12f), T.dark, false);
        Prim(PrimitiveType.Cylinder, handle.transform, V(0.85f, 0.2f, 0), V(0.14f, 0.22f, 0.14f), T.trim, false);
        crank.handle = handle.transform;
        crank.label = Sign(go.transform, floor + Vector3.up * 2.2f, "E", 0.14f);
        devices.Add(crank);
        return crank;
    }

    // Makes a pressure plate.
    private static CoopPlate Plate(string name, Vector3 floor, float width = 2.4f, float length = 2.4f, Color? colour = null)
    {
        var go = new GameObject(name);
        go.transform.SetParent(devs, false);
        go.transform.position = floor;
        var plate = go.AddComponent<CoopPlate>();
        plate.displayName = name;
        plate.size = new Vector2(width, length);
        var top = Prim(PrimitiveType.Cube, go.transform, V(0, 0.06f, 0), V(width, 0.12f, length), T.glow, true);
        top.name = "Pad";
        plate.top = top.transform; plate.glow = top.GetComponent<Renderer>();
        float fx = width / 2f + 0.15f, fz = length / 2f + 0.15f;
        foreach (var (pos, scale) in new[]
        {
            (V(0, 0.05f, fz), V(width + 0.5f, 0.1f, 0.25f)), (V(0, 0.05f, -fz), V(width + 0.5f, 0.1f, 0.25f)),
            (V(fx, 0.05f, 0), V(0.25f, 0.1f, length + 0.05f)), (V(-fx, 0.05f, 0), V(0.25f, 0.1f, length + 0.05f)),
        })
            Prim(PrimitiveType.Cube, go.transform, pos, scale, T.dark, false).name = "Frame";
        if (colour.HasValue)
        {
            plate.activeColor = colour.Value;
            plate.idleColor = Color.Lerp(colour.Value, Color.black, 0.6f);
        }
        plate.label = Sign(go.transform, floor + Vector3.up * 1.7f, "", 0.13f);
        devices.Add(plate);
        return plate;
    }

    // Makes a bridge out of planks and links it to the devices that hold it up.
    private static CoopBridge Bridge(string name, CoopDevice[] drivers, (Vector3 top, Vector3 size)[] pieces, int required = 1, bool returnTrip = false)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.transform.position = pieces[0].top;
        var bridge = go.AddComponent<CoopBridge>();
        bridge.drivers = drivers; bridge.required = required; bridge.returnTrip = returnTrip;
        bridge.plankMaterial = T.plank; bridge.warningMaterial = T.warning;
        bridge.planks = new GameObject[pieces.Length];
        for (int i = 0; i < pieces.Length; i++)
            bridge.planks[i] = Box("Plank " + (i + 1), go.transform, pieces[i].top + Vector3.down * pieces[i].size.y / 2f, pieces[i].size, T.plank);
        bridges.Add(bridge);
        return bridge;
    }

    // Planks in a row along Z (from z0 to z1) or along X (from x0 to x1). The first plank is the near end.
    private static (Vector3, Vector3)[] LineZ(float x, float y, float z0, float z1, int count, float width, float y1 = float.NaN)
    {
        float step = (z1 - z0) / count;
        return Enumerable.Range(0, count).Select(i =>
            (V(x, float.IsNaN(y1) ? y : Mathf.Lerp(y, y1, (i + 1f) / (count + 1f)), z0 + step * (i + 0.5f)), V(width, 0.35f, Mathf.Abs(step)))).ToArray();
    }

    // A row of planks along the x axis, evenly spaced. Give y1 to make it climb like stairs.
    private static (Vector3, Vector3)[] LineX(float z, float y, float x0, float x1, int count, float width, float y1 = float.NaN)
    {
        float step = (x1 - x0) / count;
        return Enumerable.Range(0, count).Select(i =>
            (V(x0 + step * (i + 0.5f), float.IsNaN(y1) ? y : Mathf.Lerp(y, y1, (i + 1f) / (count + 1f)), z), V(Mathf.Abs(step), 0.35f, width))).ToArray();
    }

    // group 0 = the cube gate, group 1 = the vault door (key fragments).
    private static CubeSocket Socket(string name, Vector3 floor, byte item, int group = 0)
    {
        var go = Box(name, devs, floor + Vector3.up * 0.5f, V(0.9f, 1f, 0.9f), T.pedestal);
        var socket = go.AddComponent<CubeSocket>();
        socket.requiredItem = item;
        socket.group = group;
        socket.target = go.GetComponent<Collider>();
        var indicator = Prim(PrimitiveType.Cube, go.transform, V(0, 0.62f, 0), V(0.45f, 0.2f, 0.45f), T.glow, false);
        indicator.name = "Colour indicator";
        socket.indicator = indicator.GetComponent<Renderer>();
        var slot = new GameObject("Cube slot"); slot.transform.SetParent(go.transform, false);
        slot.transform.position = floor + Vector3.up * 1.4f;
        socket.cubeSlot = slot.transform;
        sockets.Add(socket);
        return socket;
    }

    // The cube gate across a deck: two walls, a lintel and the door that sinks when every socket is filled.
    private static void Gate(float y, float z, float halfWidth, float opening = 6f)
    {
        float wall = halfWidth - opening / 2f;
        Box("Gate wall left", geo, V(-(opening / 2f + wall / 2f), y + 2.25f, z), V(wall, 4.5f, 1), T.gate);
        Box("Gate wall right", geo, V(opening / 2f + wall / 2f, y + 2.25f, z), V(wall, 4.5f, 1), T.gate);
        Box("Gate lintel", geo, V(0, y + 4.75f, z), V(halfWidth * 2f, 0.5f, 1.2f), T.trim);
        course.gate = Box("Gate", root, V(0, y + 2.25f, z), V(opening, 4.5f, 0.8f), T.dark).transform;
    }

    // Makes the finish pad and its beacon.
    private static void Finish(Vector3 top, float beaconZ)
    {
        Box("Finish pad", geo, top + Vector3.up * 0.1f, V(5, 0.2f, 5), T.finish);
        var area = new GameObject("Finish area").AddComponent<BoxCollider>();
        area.transform.SetParent(root, false);
        area.transform.position = top + Vector3.up * 1.7f; area.size = V(6, 3.6f, 6); area.isTrigger = true;
        course.finishArea = area;
        Box("Finish beacon", geo, V(top.x, top.y + 6, beaconZ), V(1.2f, 12, 1.2f), T.finish, false);
        PointLight(root, top + Vector3.up * 3.5f, new Color(0.3f, 1f, 0.5f), 18, 3);
    }

    // A weight stone lies here when the level starts. Left on a pressure plate, it holds the plate down.
    private static void Stone(Vector3 floor)
    {
        var spot = new GameObject("Stone spawn " + (stoneSpots.Count + 1)).transform;
        spot.SetParent(root, false);
        spot.position = floor + Vector3.up * 0.35f;
        stoneSpots.Add(spot);
    }

    // Key fragment `number` (1-3) lies here, and comes back here if it is ever lost.
    private static void Key(int number, Vector3 floor)
    {
        var home = new GameObject("Key fragment " + number + " home").transform;
        home.SetParent(root, false);
        home.position = floor + Vector3.up * 0.9f;
        keyHomes[number - 1] = home;
        Pickup("KeyFragment" + number, home.position);
    }

    // A row of lamps at the foot of a bridge: one for every device it needs, and one under a red cross for
    // every device that switches it off. Each lamp is the colour of its plate and lights up while that plate is held.
    private static void Board(string name, Vector3 floor, bool alongX, CoopBridge bridge)
    {
        var needs = bridge.drivers.Where(d => d != null).Distinct().ToList();
        var stops = (bridge.blockers ?? new CoopDevice[0]).Where(d => d != null).ToList();
        int count = needs.Count + stops.Count;
        float length = count * 0.62f + 0.3f + (stops.Count > 0 ? 0.3f : 0f);
        var go = new GameObject(name);
        go.transform.SetParent(signs, false);
        go.transform.position = floor;
        go.transform.rotation = alongX ? Quaternion.identity : Quaternion.Euler(0, 90, 0);
        Prim(PrimitiveType.Cube, go.transform, V(0, 0.45f, 0), V(length, 0.9f, 0.7f), T.dark, true).name = "Plinth";
        float x = -length / 2f + 0.46f;
        for (int i = 0; i < count; i++)
        {
            bool stop = i >= needs.Count;
            if (stop && i == needs.Count) x += 0.3f;
            var device = stop ? stops[i - needs.Count] : needs[i];
            var cube = Prim(PrimitiveType.Cube, go.transform, V(x, 1.1f, 0), V(0.42f, 0.42f, 0.42f), T.dark, false);
            cube.name = "Lamp " + device.displayName;
            var lamp = cube.AddComponent<DeviceLamp>();
            lamp.device = device; lamp.lamp = cube.GetComponent<Renderer>();
            lamp.color = device is CoopPlate plate ? plate.activeColor : device is CoopCrank crank ? crank.activeColor : Color.white;
            cube.GetComponent<Renderer>().sharedMaterial = Mat(T, "Lamp " + device.displayName, Color.Lerp(lamp.color, Color.black, 0.45f));
            if (stop)
                foreach (float angle in new[] { 45f, -45f })
                {
                    var bar = Prim(PrimitiveType.Cube, go.transform, V(x, 1.1f, 0), V(0.86f, 0.09f, 0.5f), T.warning, false);
                    bar.name = "Cross";
                    bar.transform.localRotation = Quaternion.Euler(0, 0, angle);
                }
            x += 0.62f;
        }
    }

    // Places an item to pick up.
    private static void Pickup(string prefabName, Vector3 position)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ItemFolder + prefabName + ".prefab");
        if (prefab == null) { Debug.LogError("Missing item prefab " + prefabName); return; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, items.gameObject.scene);
        go.transform.SetParent(items, true);
        go.transform.position = position;
    }

    // Makes a floating text sign.
    private static WorldLabel Sign(Transform parent, Vector3 position, string text, float size, Color? color = null, float hideBeyond = 22f)
    {
        var go = new GameObject("Sign: " + text.Split('\n')[0]);
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        var label = go.AddComponent<WorldLabel>();
        label.text = text; label.size = size; label.color = color ?? Color.white; label.hideBeyond = hideBeyond;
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
}
