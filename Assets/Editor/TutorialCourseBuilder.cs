using System;
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Builds the tutorial's platforms and plates in the lobby scene.
public static class TutorialCourseBuilder
{
    // Menu item: builds the tutorial course.
    [MenuItem("Takeover/Build tutorial course")]
    public static void Build()
    {
        var scene = SceneManager.GetActiveScene();
        if (Application.isPlaying || scene.path != "Assets/Scenes/SampleScene.unity")
            throw new InvalidOperationException("Open SampleScene outside Play Mode.");
        if (scene.isDirty) throw new InvalidOperationException("Save scene edits before building the tutorial.");
        if (scene.GetRootGameObjects().Any(r => r.GetComponent<TutorialCourse>() != null))
            throw new InvalidOperationException("This scene already contains the tutorial course.");
        if (!AssetDatabase.IsValidFolder("Assets/Materials/Tutorial")) AssetDatabase.CreateFolder("Assets/Materials", "Tutorial");
        var deck = Material("PlainGrey", new Color(0.5f, 0.5f, 0.5f));
        var dark = deck;
        var green = Material("Green", new Color(0.12f, 0.95f, 0.4f), true);
        var red = Material("Red", new Color(0.95f, 0.15f, 0.18f), true);
        var root = new GameObject("Tutorial Course"); root.AddComponent<NetworkObject>();
        var course = root.AddComponent<TutorialCourse>();
        var plane = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "Plane");
        if (plane != null) { Undo.RecordObject(plane, "Replace tutorial floor"); plane.SetActive(false); }

        Platform("Start deck", root.transform, 0, 2, -5, 12, 14, deck);
        Platform("Jump 01", root.transform, -0.6f, 12, -4.75f, 3.6f, 3, deck);
        Platform("Jump 02", root.transform, 0.6f, 17, -4.5f, 3.6f, 3, deck);
        var landing = Platform("Jump 03 - possession landing", root.transform, 0, 22, -4.5f, 5, 5, deck);
        course.landingSurface = landing.GetComponent<Collider>();
        course.landingArea = Area("Possession landing detector", root.transform, new Vector3(0, -3.3f, 22), new Vector3(5, 2.4f, 4.8f));
        course.startSpawn = Marker("Tutorial spawn", root.transform, new Vector3(0, -3.96f, 4));
        course.checkpointSpawn = Marker("Landing checkpoint", root.transform, new Vector3(0, -3.46f, 22));

        course.revealedGround = new GameObject("Revealed stepping platforms"); course.revealedGround.transform.SetParent(root.transform, false);
        Platform("Revealed jump 04", course.revealedGround.transform, 0.5f, 28, -4.5f, 3.8f, 3, deck);
        Platform("Revealed jump 05", course.revealedGround.transform, -0.5f, 33, -4.5f, 3.8f, 3, deck);
        course.revealedGround.SetActive(false);

        Platform("Exit deck", root.transform, 0, 39, -4.5f, 8, 6, deck);
        var pad = Box("Green finish pad", root.transform, new Vector3(0, -4.4f, 40.5f), new Vector3(3, 0.2f, 2), green);
        course.finishSurface = pad.GetComponent<Collider>();
        course.finishArea = Area("Exit detector", root.transform, new Vector3(0, -3.2f, 40.5f), new Vector3(3, 2.2f, 2));
        Box("Switch pedestal", root.transform, new Vector3(2.7f, -3.9f, 39.5f), new Vector3(0.5f, 1.2f, 0.5f), dark);
        var button = Box("Ghost switch", root.transform, new Vector3(2.7f, -3.2f, 39.15f), new Vector3(0.8f, 0.7f, 0.3f), red);
        course.ghostSwitch = button.GetComponent<Collider>(); course.switchRenderer = button.GetComponent<Renderer>();
        course.switchOff = red; course.switchOn = green;

        Box("Void floor", root.transform, new Vector3(0, -14.3f, 18), new Vector3(34, 0.6f, 70), dark);

        var items = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "Ground Items");
        if (items != null)
        {
            int i = 0;
            foreach (var pickup in items.GetComponentsInChildren<CubePickup>())
                pickup.transform.position = new Vector3(-4.5f, -4.69f, 1.5f + i++ * 1.1f);
        }
        var player = PrefabUtility.LoadPrefabContents("Assets/Prefabs/Player.prefab");
        try
        {
            if (player.GetComponent<TutorialPlayer>() == null) player.AddComponent<TutorialPlayer>();
            PrefabUtility.SaveAsPrefabAsset(player, "Assets/Prefabs/Player.prefab");
        }
        finally { PrefabUtility.UnloadPrefabContents(player); }
        var buildScenes = EditorBuildSettings.scenes.ToList();
        foreach (string path in new[] { "Assets/Scenes/SampleScene.unity", "Assets/Scenes/Level1.unity" })
        {
            int index = buildScenes.FindIndex(s => s.path == path);
            if (index < 0) buildScenes.Add(new EditorBuildSettingsScene(path, true));
            else buildScenes[index] = new EditorBuildSettingsScene(path, true);
        }
        EditorBuildSettings.scenes = buildScenes.ToArray();
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
        Selection.activeGameObject = root;
    }
    // Makes a material of one colour, or loads the one made earlier.
    private static Material Material(string name, Color color, bool emissive = false)
    {
        string path = "Assets/Materials/Tutorial/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP Lit shader missing.");
            mat = new Material(shader); AssetDatabase.CreateAsset(mat, path);
        }
        mat.color = color; mat.SetFloat("_Smoothness", 0.18f);
        if (emissive) { mat.EnableKeyword("_EMISSION"); mat.SetColor("_EmissionColor", color * 0.7f); }
        EditorUtility.SetDirty(mat); return mat;
    }
    // Makes a box.
    private static GameObject Box(string name, Transform parent, Vector3 position, Vector3 scale, Material material, bool solid = true)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name; go.transform.SetParent(parent, false);
        go.transform.position = position; go.transform.localScale = scale; go.GetComponent<Renderer>().sharedMaterial = material;
        if (!solid) UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        return go;
    }
    // Makes a platform whose top is at a given height.
    private static GameObject Platform(string name, Transform parent, float x, float z, float top, float width, float length, Material deck)
    {
        return Box(name, parent, new Vector3(x, top - 0.3f, z), new Vector3(width, 0.6f, length), deck);
    }
    // Makes an empty marker at a position.
    private static Transform Marker(string name, Transform parent, Vector3 position)
    {
        var go = new GameObject(name); go.transform.SetParent(parent, false); go.transform.position = position; return go.transform;
    }
    // Makes an invisible area that notices players walking into it.
    private static BoxCollider Area(string name, Transform parent, Vector3 position, Vector3 size)
    {
        var go = new GameObject(name); go.transform.SetParent(parent, false); go.transform.position = position;
        var collider = go.AddComponent<BoxCollider>(); collider.isTrigger = true; collider.size = size; return collider;
    }
    // Menu item: takes the tutorial course back out of the scene.
    [MenuItem("Takeover/Simplify tutorial visuals")]
    public static void MakePlain()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        var scene = SceneManager.GetActiveScene();
        var course = scene.GetRootGameObjects().Select(r => r.GetComponent<TutorialCourse>()).FirstOrDefault(c => c != null);
        if (course == null) throw new InvalidOperationException("Open the tutorial scene first.");
        string[] signPrefixes = { "Movement sign", "Possession sign", "Switch sign", "Exit sign", "Jump label " };
        foreach (var child in course.GetComponentsInChildren<Transform>(true))
            if (child != null && child != course.transform &&
                (signPrefixes.Any(prefix => child.name.StartsWith(prefix, StringComparison.Ordinal)) ||
                child.name.EndsWith(" edge", StringComparison.Ordinal) || child.name.EndsWith(" rail", StringComparison.Ordinal)))
                Undo.DestroyObjectImmediate(child.gameObject);
        var grey = Material("PlainGrey", new Color(0.5f, 0.5f, 0.5f));
        grey.SetFloat("_Smoothness", 0);
        foreach (var renderer in course.GetComponentsInChildren<MeshRenderer>(true))
            if (renderer != course.switchRenderer && renderer.GetComponent<Collider>() != course.finishSurface)
            { Undo.RecordObject(renderer, "Plain tutorial boxes"); renderer.sharedMaterial = grey; }
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
    }
}
