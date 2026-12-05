using System;
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Re-runnable setup; preserves existing assets and scene content.
public static class TakeoverFeatureSetup
{
    // Menu item: creates the item prefabs and adds the hotbar and voice scripts where they belong.
    [MenuItem("Takeover/Set up hotbar and voice")]
    public static void Install()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Stop Play Mode before setup.");
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Save your open scene changes before setup.");
        EnsureFolder("Assets/Prefabs/Items"); EnsureFolder("Assets/Materials/Items");
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new InvalidOperationException("The project's URP Lit shader is missing.");
        var prefabs = new GameObject[5];
        var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/DefaultNetworkPrefabs.asset");
        for (byte id = 1; id <= 5; id++)
        {
            string matPath = "Assets/Materials/Items/" + HotbarItems.Name(id).Replace(" ", "") + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (material == null) { material = new Material(shader); AssetDatabase.CreateAsset(material, matPath); }
            material.color = HotbarItems.Color(id); material.SetFloat("_Smoothness", 0.25f); EditorUtility.SetDirty(material);
            string path = "Assets/Prefabs/Items/" + HotbarItems.Name(id).Replace(" ", "") + ".prefab";
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = HotbarItems.Name(id); cube.transform.localScale = Vector3.one * 0.6f;
            cube.GetComponent<Renderer>().sharedMaterial = material;
            cube.AddComponent<NetworkObject>(); cube.AddComponent<CubePickup>().itemId = id;
            prefabs[id - 1] = PrefabUtility.SaveAsPrefabAsset(cube, path);
            UnityEngine.Object.DestroyImmediate(cube);
            if (!list.Contains(prefabs[id - 1])) list.Add(new NetworkPrefab { Prefab = prefabs[id - 1] });
        }
        EditorUtility.SetDirty(list);
        var player = PrefabUtility.LoadPrefabContents("Assets/Prefabs/Player.prefab");
        try
        {
            if (player.GetComponent<HotbarInventory>() == null) player.AddComponent<HotbarInventory>();
            if (player.GetComponent<PlayerNameplate>() == null) player.AddComponent<PlayerNameplate>();
            var inventorySettings = new SerializedObject(player.GetComponent<HotbarInventory>());
            var pickups = inventorySettings.FindProperty("pickupPrefabs"); pickups.arraySize = prefabs.Length;
            for (int i = 0; i < prefabs.Length; i++) pickups.GetArrayElementAtIndex(i).objectReferenceValue = prefabs[i].GetComponent<CubePickup>();
            inventorySettings.ApplyModifiedPropertiesWithoutUndo();
            var instruction = player.GetComponentsInChildren<TMPro.TMP_Text>(true).FirstOrDefault(t => t.name == "PossessedInstruction");
            if (instruction != null) instruction.text = "[F] Finish task";
            PrefabUtility.SaveAsPrefabAsset(player, "Assets/Prefabs/Player.prefab");
        }
        finally { PrefabUtility.UnloadPrefabContents(player); }
        var active = SceneManager.GetActiveScene();
        foreach (string path in new[] { "Assets/Scenes/SampleScene.unity", "Assets/Scenes/Level1.unity" })
        {
            var scene = SceneManager.GetSceneByPath(path);
            bool wasLoaded = scene.IsValid() && scene.isLoaded;
            if (!wasLoaded) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            var roots = scene.GetRootGameObjects();
            var network = roots.SelectMany(r => r.GetComponentsInChildren<NetworkManager>(true)).FirstOrDefault();
            if (network != null && network.GetComponent<GameVoiceChat>() == null) network.gameObject.AddComponent<GameVoiceChat>();
            if (!roots.Any(r => r.name == "Ground Items"))
            {
                var parent = new GameObject("Ground Items"); SceneManager.MoveGameObjectToScene(parent, scene);
                var floor = roots.FirstOrDefault(r => r.name == "Plane")?.GetComponent<Renderer>();
                Vector3 center = floor != null ? floor.bounds.center : Vector3.zero;
                float top = floor != null ? floor.bounds.max.y : 0;
                for (int i = 0; i < 5; i++)
                {
                    var cube = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[i], scene);
                    cube.transform.SetParent(parent.transform);
                    cube.transform.position = new Vector3(center.x + (i - 2) * 1.5f, top + 0.31f, center.z + 5);
                }
            }
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
        SceneManager.SetActiveScene(active); AssetDatabase.SaveAssets();
    }
    // Creates a folder if it is not there yet.
    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = path.Substring(0, path.LastIndexOf('/'));
        EnsureFolder(parent); AssetDatabase.CreateFolder(parent, path.Substring(parent.Length + 1));
    }
}
