using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// Every level the lobby's level selector offers, in the order "next level" follows.
// To add a level: build its scene, add it to the build settings, and add a line here.
public static class LevelCatalog
{
    public readonly struct Entry
    {
        public readonly string scene, title, summary;
        public readonly int players;        // how many players it was built for
        public Entry(string scene, string title, string summary, int players)
        { this.scene = scene; this.title = title; this.summary = summary; this.players = players; }
        public bool Installed => Application.CanStreamedLevelBeLoaded(scene);
        public string PlayersText => players <= 1 ? "any team size" : players + "+ players";
    }

    public const string LobbyScene = "Lobby";

    public static readonly Entry[] Levels =
    {
        new Entry(GameSession.LobbyScene, "TUTORIAL", "Learn how possession works, and how to take your body back.", 1),
        new Entry("Level1", "LEVEL 1  •  THE CALDERA", "Lava hops, a crank bridge and a cube gate.", 2),
        new Entry("Level2", "LEVEL 2  •  SKYLINE", "Parkour in the clouds: timed bridges, twin towers and two keys.", 2),
        new Entry("Level3", "LEVEL 3  •  THE VAULT", "Puzzle rooms that take the whole team: weigh in, hold the corners, call the code.", 4),
        new Entry("Level4", "LEVEL 4  •  THE FOUNDRY", "Split up, cross each other's wires and run cubes through the furnace.", 4),
    };

    // What the lobby offers next (the level after the one just played). Host only.
    public static int Suggested { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Suggested = 0;

    public static bool HasLobby => Application.CanStreamedLevelBeLoaded(LobbyScene);

    public static int IndexOf(string scene)
    {
        for (int i = 0; i < Levels.Length; i++) if (Levels[i].scene == scene) return i;
        return -1;
    }

    // The next installed level after `scene`, or null after the last one.
    public static string NextAfter(string scene)
    {
        int index = IndexOf(scene);
        if (index < 0) return null;
        for (int i = index + 1; i < Levels.Length; i++) if (Levels[i].Installed) return Levels[i].scene;
        return null;
    }

    public static string TitleOf(string scene)
    {
        int index = IndexOf(scene);
        return index >= 0 ? Levels[index].title : scene;
    }

    // Host: take everyone to another scene. Returns false if this machine isn't the host or the load couldn't start.
    public static bool ServerLoad(string scene)
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || string.IsNullOrEmpty(scene) || !Application.CanStreamedLevelBeLoaded(scene)) return false;
        string current = SceneManager.GetActiveScene().name;
        if (scene == LobbyScene)
        {
            // Back in the lobby, offer whatever comes after the level that was just played.
            int played = IndexOf(current);
            if (played >= 0) Suggested = Mathf.Min(played + (LevelRules.LevelWon ? 1 : 0), Levels.Length - 1);
        }
        if (Level1Course.Instance != null) { Level1Course.Instance.LoadScene(scene); return true; }
        if (PossessionManager.Instance != null) PossessionManager.Instance.EndPossession();
        return manager.SceneManager.LoadScene(scene, LoadSceneMode.Single) == SceneEventProgressStatus.Started;
    }

    public static bool ServerReturnToLobby() => ServerLoad(LobbyScene);
}
