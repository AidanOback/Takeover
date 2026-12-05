using Unity.Netcode;
using UnityEngine;

// Plain Host / Join buttons for testing a scene directly in the editor, without going through the title screen.
public class NetworkTestUI : MonoBehaviour
{
    // Draws the buttons until a game is running.
    private void OnGUI()
    {
        if (NetworkManager.Singleton == null) return;
        // Started from the title screen: hosting/joining is done there instead of with these test buttons.
        if (GameSession.LaunchedFromTitle) return;
        if (NetworkManager.Singleton.IsListening && TutorialCourse.Instance != null) return;

        GUILayout.BeginArea(new Rect(10, 10, 300, 300));
        
        if (!NetworkManager.Singleton.IsClient && !NetworkManager.Singleton.IsServer)
        {
            if (GUILayout.Button("Host (Server + Client)", GUILayout.Height(40)))
            {
                NetworkManager.Singleton.StartHost();
            }

            if (GUILayout.Button("Join as Client", GUILayout.Height(40)))
            {
                NetworkManager.Singleton.StartClient();
            }

            if (GUILayout.Button("Start Server Only", GUILayout.Height(40)))
            {
                NetworkManager.Singleton.StartServer();
            }
        }
        else
        {
            GUILayout.Label($"Mode: {(NetworkManager.Singleton.IsHost ? "Host" : NetworkManager.Singleton.IsServer ? "Server" : "Client")}");
        }

        GUILayout.EndArea();
    }
}
