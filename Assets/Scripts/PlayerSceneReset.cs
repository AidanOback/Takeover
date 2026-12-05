using Unity.Netcode;
using UnityEngine;

// Puts your own player back into a normal playing state when it appears or a new scene starts.
public class PlayerSceneReset : NetworkBehaviour
{
    [SerializeField] private Camera gameplayCamera;
    [SerializeField] private Behaviour[] gameplayControls;

    // Runs when the player appears on the network.
    public override void OnNetworkSpawn()
    {
        if (!Team.IsMine(this))
            return;

        ResetForGameplay();
    }

    // Mouse captured, looking around switched on.
    public void ResetForGameplay()
    {
        if (!Team.IsMine(this))
            return;

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        if (gameplayCamera != null)
            gameplayCamera.enabled = true;

        foreach (Behaviour control in gameplayControls)
        {
            if (control != null)
                control.enabled = true;
        }
    }
}