using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Re-runnable: (re)creates the tutorial's possession tasks in SampleScene. That's four pressure plates
// on the possession landing (one is used per player) and the beacon that leads the ghost to its switch.
public static class TutorialTasksBuilder
{
    // Menu item: adds the tutorial's tasks (the ghost switch and its beacon) to the lobby scene.
    [MenuItem("Takeover/Add tutorial possession tasks")]
    public static void Build()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        const string path = "Assets/Scenes/SampleScene.unity";
        var active = SceneManager.GetActiveScene();
        var scene = SceneManager.GetSceneByPath(path);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty) throw new InvalidOperationException("Save SampleScene first.");
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);

        var course = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<TutorialCourse>(true)).FirstOrDefault();
        if (course == null) throw new InvalidOperationException("SampleScene has no Tutorial Course.");
        var old = course.transform.Find("Possession tasks");
        if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
        var root = new GameObject("Possession tasks").transform;
        root.SetParent(course.transform, false);

        var waiting = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Tutorial/Amber.mat");
        var held = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Tutorial/Green.mat");
        var beaconMaterial = BeaconMaterial();

        // Plates in the four corners of the landing platform.
        var landing = course.landingSurface.bounds;
        var plates = new TutorialPlate[4];
        var offsets = new[] { new Vector2(-1.25f, -1.25f), new Vector2(1.25f, -1.25f), new Vector2(-1.25f, 1.25f), new Vector2(1.25f, 1.25f) };
        for (int i = 0; i < 4; i++)
        {
            var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plate.name = "Bridge plate " + (i + 1);
            UnityEngine.Object.DestroyImmediate(plate.GetComponent<Collider>()); // visual only; occupancy is checked by position
            plate.transform.SetParent(root, false);
            plate.transform.position = new Vector3(landing.center.x + offsets[i].x, landing.max.y + 0.03f, landing.center.z + offsets[i].y);
            plate.transform.localScale = new Vector3(1.3f, 0.06f, 1.3f);
            var renderer = plate.GetComponent<Renderer>();
            renderer.sharedMaterial = waiting;
            renderer.enabled = false;
            var component = plate.AddComponent<TutorialPlate>();
            component.index = i;
            component.plateRenderer = renderer;
            component.waiting = waiting;
            component.held = held;
            plates[i] = component;
        }

        // Ghost beacon: an orb and a tall beam above the switch that only the ghost sees.
        var switchBounds = course.ghostSwitch.bounds;
        var beacon = new GameObject("Ghost beacon").transform;
        beacon.SetParent(root, false);
        beacon.position = new Vector3(switchBounds.center.x, switchBounds.max.y + 0.9f, switchBounds.center.z);
        var orb = Visual(PrimitiveType.Sphere, "Beacon orb", beacon, Vector3.zero, Vector3.one * 0.45f, beaconMaterial);
        var beam = Visual(PrimitiveType.Cylinder, "Beacon beam", beacon, new Vector3(0f, 5.5f, 0f), new Vector3(0.12f, 5f, 0.12f), beaconMaterial);
        var marker = beacon.gameObject.AddComponent<GhostBeacon>();
        marker.parts = new[] { orb, beam };
        marker.bob = orb.transform;

        course.plates = plates;
        EditorUtility.SetDirty(course);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        if (active.IsValid()) SceneManager.SetActiveScene(active);
        Debug.Log("Tutorial tasks: 4 bridge plates and the ghost beacon placed in SampleScene.");
    }

    // A visual only: no collider, no shadow, hidden until GhostBeacon shows it.
    private static Renderer Visual(PrimitiveType shape, string name, Transform parent, Vector3 localPosition, Vector3 scale, Material material)
    {
        var go = GameObject.CreatePrimitive(shape);
        go.name = name;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localScale = scale;
        var renderer = go.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.enabled = false;
        return renderer;
    }

    // Makes the glowing material for the ghost beacon.
    private static Material BeaconMaterial()
    {
        const string path = "Assets/Materials/Tutorial/GhostBeacon.mat";
        const string oldPath = "Assets/Materials/Tutorial/GhostOrb.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(path) == null && AssetDatabase.LoadAssetAtPath<Material>(oldPath) != null)
            AssetDatabase.MoveAsset(oldPath, path);
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.color = new Color(0.75f, 0.45f, 1f);
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor", new Color(1.4f, 0.8f, 2.2f));
        EditorUtility.SetDirty(material);
        return material;
    }
}
