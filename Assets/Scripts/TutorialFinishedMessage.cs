using UnityEngine;

// Shows "TUTORIAL FINISHED" for a few seconds, then removes itself.
public sealed class TutorialFinishedMessage : MonoBehaviour
{
    // Shows the message and sets the timer to remove it.
    private void Start()
    {
        GameHud.Big("TUTORIAL FINISHED", new Color(0.3f, 1f, 0.6f), 6f);
        Destroy(gameObject, 6f);
    }
}
