using System.IO;
using UnityEditor;

// Reminds you (once per Editor session) to run the builder if the Title scene / Level 1 haven't been built yet.
[InitializeOnLoad]
public static class DerekContentPrompt
{
    private const string AskedKey = "Takeover.DerekContentPromptAsked";

    static DerekContentPrompt() => EditorApplication.delayCall += Check;

    // When the project is opened without a title scene, offers to build the content once.
    private static void Check()
    {
        if (SessionState.GetBool(AskedKey, false) || File.Exists("Assets/Scenes/Title.unity")) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += Check;
            return;
        }
        SessionState.SetBool(AskedKey, true);
        if (EditorUtility.DisplayDialog("Takeover",
                "The Title scene and Level 1 haven't been built yet.\n\nBuild them now? (Same as Takeover > Derek > Build everything.)",
                "Build now", "Later"))
            DerekContentBuilder.BuildEverything();
    }
}
