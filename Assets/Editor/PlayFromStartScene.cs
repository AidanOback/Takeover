using UnityEditor;
using UnityEditor.SceneManagement;

// Pressing Play always starts from SampleScene (it holds the NetworkManager and Host/Join buttons),
// whatever scene is open for editing. Unity reopens the edited scene after Play Mode.
// Turn it off with Takeover/Always play from SampleScene. The setting is per machine.
[InitializeOnLoad]
public static class PlayFromStartScene
{
    private const string StartScenePath = "Assets/Scenes/SampleScene.unity";
    private const string MenuPath = "Takeover/Always play from SampleScene";
    private const string PrefKey = "Takeover.PlayFromStartScene";

    static PlayFromStartScene()
    {
        EditorApplication.delayCall += Apply;
        // Also apply right as Play is pressed, in case the delayed call hasn't run yet.
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.ExitingEditMode) Apply();
        };
    }

    private static bool Enabled
    {
        get => EditorPrefs.GetBool(PrefKey, true);
        set => EditorPrefs.SetBool(PrefKey, value);
    }

    [MenuItem(MenuPath)]
    private static void Toggle()
    {
        Enabled = !Enabled;
        Apply();
    }

    [MenuItem(MenuPath, true)]
    private static bool ToggleValidate()
    {
        Menu.SetChecked(MenuPath, Enabled);
        return true;
    }

    private static void Apply()
    {
        EditorSceneManager.playModeStartScene = Enabled ? AssetDatabase.LoadAssetAtPath<SceneAsset>(StartScenePath) : null;
    }
}
