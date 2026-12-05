using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Re-runnable. Adds the AI/combat/vitals components to the Player prefab and builds AITestCourse,
// Aidan's scene for testing the AI (Level1 belongs to Derek).
public static class AICoreSetup
{
    public const string TestScenePath = "Assets/Scenes/AITestCourse.unity";

    // Menu item: adds the AI scripts to the player prefab.
    [MenuItem("Takeover/Set up AI and core systems")]
    public static void Install()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Stop Play Mode before setup.");
        var player = PrefabUtility.LoadPrefabContents("Assets/Prefabs/Player.prefab");
        try
        {
            if (player.GetComponent<PlayerCombat>() == null) player.AddComponent<PlayerCombat>();
            if (player.GetComponent<PlayerVitals>() == null) player.AddComponent<PlayerVitals>();
            if (player.GetComponent<PossessedBodyAI>() == null) player.AddComponent<PossessedBodyAI>();
            PrefabUtility.SaveAsPrefabAsset(player, "Assets/Prefabs/Player.prefab");
        }
        finally { PrefabUtility.UnloadPrefabContents(player); }
        AssetDatabase.SaveAssets();
        Debug.Log("AI setup: Player prefab has PlayerCombat, PlayerVitals and PossessedBodyAI.");
    }

    // Menu item: builds a small test level for trying the AI out.
    [MenuItem("Takeover/Build AI test course")]
    public static void BuildTestCourse()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Save your open scene changes first.");
        string previous = SceneManager.GetActiveScene().path;
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        var grey = Material("PlainGrey", new Color(0.5f, 0.5f, 0.5f));
        var lava = Material("Lava", new Color(1f, 0.32f, 0.05f), new Color(1.2f, 0.25f, 0f));
        var green = Material("Green", new Color(0.12f, 0.95f, 0.4f));

        var root = new GameObject("AI Test Course");
        var rules = root.AddComponent<LevelRules>();
        rules.killHeight = -15f;
        rules.firstPossessionDelay = 25f;
        var spawns = new List<Transform>();

        // Start deck, then a run of jumps over lava with two checkpoint decks, then the finish.
        Box("Start deck", root, new Vector3(0, -0.5f, 0), new Vector3(12, 1, 12), grey);
        spawns.Add(Marker("Respawn 0 (start)", root, new Vector3(0, 0.1f, -2)));
        for (int i = 0; i < 8; i++)
            Marker("SpawnPoint" + (i + 1), root, new Vector3((i % 4 - 1.5f) * 1.4f, 1.15f, -3 - (i / 4) * 1.4f));

        Box("Jump 01", root, new Vector3(0, -0.5f, 10), new Vector3(4, 1, 3.5f), grey);
        Box("Jump 02", root, new Vector3(2.5f, 0, 16), new Vector3(3.5f, 1, 3.5f), grey);
        Box("Jump 03", root, new Vector3(0, 0.5f, 22), new Vector3(3.5f, 1, 3.5f), grey);
        Box("Narrow bridge", root, new Vector3(0, 0.5f, 29), new Vector3(1.6f, 1, 10.5f), grey);

        Box("Deck A", root, new Vector3(0, 0.5f, 38), new Vector3(10, 1, 8), grey);
        spawns.Add(Marker("Respawn 1 (deck A)", root, new Vector3(0, 1.1f, 36)));
        Checkpoint("Checkpoint 1", root, new Vector3(0, 2f, 37), new Vector3(10, 3, 6), 1);

        Box("Jump 04", root, new Vector3(-3, 1f, 46), new Vector3(3.5f, 1, 3.5f), grey);
        Box("Jump 05", root, new Vector3(0, 1.5f, 52), new Vector3(3.5f, 1, 3.5f), grey);
        Box("Jump 06", root, new Vector3(3, 1f, 58), new Vector3(3.5f, 1, 3.5f), grey);
        Box("Ledge walk", root, new Vector3(-1, 1f, 66), new Vector3(2.2f, 1, 10), grey);

        Box("Deck B", root, new Vector3(0, 1f, 75), new Vector3(10, 1, 8), grey);
        spawns.Add(Marker("Respawn 2 (deck B)", root, new Vector3(0, 1.6f, 73)));
        Checkpoint("Checkpoint 2", root, new Vector3(0, 2.5f, 74), new Vector3(10, 3, 6), 2);

        Box("Stair 1", root, new Vector3(0, 1.4f, 81), new Vector3(4, 1, 3), grey);
        Box("Stair 2", root, new Vector3(0, 2.2f, 86), new Vector3(4, 1, 3), grey);
        Box("Finish deck", root, new Vector3(0, 2.5f, 93), new Vector3(8, 1, 7), grey);
        var finish = Box("Finish pad", root, new Vector3(0, 3.05f, 94), new Vector3(3, 0.1f, 2), green);
        rules.finish = finish.transform;
        spawns.Add(Marker("Respawn 3 (finish)", root, new Vector3(0, 3.1f, 91)));

        var lavaFloor = Box("Lava", root, new Vector3(0, -6f, 46), new Vector3(60, 1, 110), lava);
        lavaFloor.AddComponent<KillZone>();
        rules.respawnPoints = spawns.ToArray();

        var light = UnityEngine.Object.FindAnyObjectByType<Light>();
        if (light != null) light.transform.rotation = Quaternion.Euler(50, -30, 0);
        var camera = Camera.main;
        if (camera != null) UnityEngine.Object.DestroyImmediate(camera.gameObject); // players bring their own cameras

        EditorSceneManager.SaveScene(scene, TestScenePath);
        var buildScenes = EditorBuildSettings.scenes.ToList();
        if (!buildScenes.Any(s => s.path == TestScenePath))
        {
            buildScenes.Add(new EditorBuildSettingsScene(TestScenePath, true));
            EditorBuildSettings.scenes = buildScenes.ToArray();
        }
        if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous);
        Debug.Log("AI setup: built " + TestScenePath + " and added it to the build.");
    }

    // Makes a box-shaped piece of the test level.
    private static GameObject Box(string name, GameObject parent, Vector3 position, Vector3 size, Material material)
    {
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent.transform, false);
        box.transform.localPosition = position;
        box.transform.localScale = size;
        box.GetComponent<Renderer>().sharedMaterial = material;
        box.isStatic = true;
        return box;
    }

    // Makes an empty marker at a position.
    private static Transform Marker(string name, GameObject parent, Vector3 position)
    {
        var marker = new GameObject(name);
        marker.transform.SetParent(parent.transform, false);
        marker.transform.localPosition = position;
        return marker.transform;
    }

    // Makes a checkpoint area.
    private static void Checkpoint(string name, GameObject parent, Vector3 center, Vector3 size, int index)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        go.transform.localPosition = center;
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = size;
        go.AddComponent<LevelCheckpoint>().index = index;
    }

    // Makes a material of one colour, or loads the one made earlier.
    private static Material Material(string name, Color color, Color? emission = null)
    {
        if (!AssetDatabase.IsValidFolder("Assets/Materials/AITest")) AssetDatabase.CreateFolder("Assets/Materials", "AITest");
        string path = "Assets/Materials/AITest/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.color = color;
        if (emission.HasValue)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", emission.Value);
        }
        EditorUtility.SetDirty(material);
        return material;
    }
}
