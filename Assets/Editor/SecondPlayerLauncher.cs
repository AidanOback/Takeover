using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Local two-player testing on one PC. A Unity Editor can only be one player, so this builds the game and opens a
// second window that automatically joins the game hosted in the Editor (or hosts, if you'd rather join from the Editor).
//   1. Press Play on the Title scene and click HOST GAME.
//   2. Takeover > Test > Build + launch 2nd player (joins Editor)
public static class SecondPlayerLauncher
{
    private const string ExePath = "Builds/LocalTest/Takeover.exe";

    // Menu item: build the game and open a second window that joins this computer.
    [MenuItem("Takeover/Test/Build + launch 2nd player (joins Editor)", priority = 20)]
    public static void BuildAndJoin() { if (Build()) Launch("-takeover-join 127.0.0.1"); }

    // Menu item: build the game and open a second window that hosts.
    [MenuItem("Takeover/Test/Build + launch 2nd player (hosts; Editor joins)", priority = 21)]
    public static void BuildAndHost() { if (Build()) Launch("-takeover-host"); }

    // Menu item: open another window from the last build, without building again.
    [MenuItem("Takeover/Test/Launch last build again (joins Editor)", priority = 40)]
    public static void LaunchAgain()
    {
        if (!File.Exists(ExePath)) { EditorUtility.DisplayDialog("Takeover", "No test build yet. Use 'Build + launch 2nd player' first.", "OK"); return; }
        Launch("-takeover-join 127.0.0.1");
    }

    // Builds the test copy of the game. Returns false if the build failed.
    private static bool Build()
    {
        // Both windows must keep running while the other one has focus.
        PlayerSettings.runInBackground = true;
        PlayerSettings.visibleInBackground = true;
        PlayerSettings.resizableWindow = true;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.forceSingleInstance = false;
        AssetDatabase.SaveAssets();

        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (scenes.Length == 0 || !scenes[0].EndsWith("Title.unity"))
        {
            EditorUtility.DisplayDialog("Takeover", "Run 'Takeover > Derek > Build everything' first so the Title scene is the first scene in the build.", "OK");
            return false;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(ExePath));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = ExePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development,
        });
        if (report.summary.result != BuildResult.Succeeded)
        {
            EditorUtility.DisplayDialog("Takeover", "The test build failed. Check the Console for the first red error.", "OK");
            return false;
        }
        Debug.Log("Test build ready: " + Path.GetFullPath(ExePath));
        return true;
    }

    // Opens the built game in a small window with the given command line.
    private static void Launch(string arguments)
    {
        string exe = Path.GetFullPath(ExePath);
        Process.Start(new ProcessStartInfo(exe, arguments + " -screen-fullscreen 0 -screen-width 1280 -screen-height 720")
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe),
        });
    }
}
