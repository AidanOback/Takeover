using UnityEditor;
using UnityEditor.SceneManagement;

// Pressing Play always starts the game from its front door, whatever scene is open for editing:
// the Title scene (Host / Join), or SampleScene with the old test buttons if the Title scene hasn't
// been built yet. Unity reopens the edited scene after Play Mode.
// Turn it off with Takeover/Always play from the title screen. The setting is per machine.
[InitializeOnLoad]
public static class PlayFromStartScene
{
    private const string TitlePath = "Assets/Scenes/Title.unity";
    private const string LobbyPath = "Assets/Scenes/SampleScene.unity";
    private const string MenuPath = "Takeover/Always play from the title screen";
    private const string PrefKey = "Takeover.PlayFromStartScene";

    // Runs when the editor loads: apply the saved choice.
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

    // Menu item: switch "always start from the title screen" on or off.
    [MenuItem(MenuPath)]
    private static void Toggle()
    {
        Enabled = !Enabled;
        Apply();
    }

    // Shows the tick next to the menu item.
    [MenuItem(MenuPath, true)]
    private static bool ToggleValidate()
    {
        Menu.SetChecked(MenuPath, Enabled);
        return true;
    }

    // Tells the editor which scene Play should start from.
    private static void Apply()
    {
        SceneAsset start = null;
        if (Enabled)
        {
            start = AssetDatabase.LoadAssetAtPath<SceneAsset>(TitlePath);
            if (start == null) start = AssetDatabase.LoadAssetAtPath<SceneAsset>(LobbyPath);
        }
        EditorSceneManager.playModeStartScene = start;
    }
}
