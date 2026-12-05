using UnityEngine;

// A purple beam and orb above the tutorial's ghost switch, so the possessed player can find it from
// anywhere on the course. Only that player's ghost sees it.
public sealed class GhostBeacon : MonoBehaviour
{
    public Renderer[] parts;
    public Transform bob;
    private Vector3 home;

    // Remembers where the beacon rests.
    private void Awake()
    {
        if (bob != null) home = bob.localPosition;
    }

    // Every frame: only show the beacon to a ghost in the tutorial, and bob it up and down.
    private void Update()
    {
        var network = Unity.Netcode.NetworkManager.Singleton;
        bool visible = TutorialCourse.Instance != null && network != null && network.IsListening &&
                       GameplayInput.IsGhost(network.LocalClientId);
        if (parts != null)
            foreach (var part in parts)
                if (part != null && part.enabled != visible) part.enabled = visible;
        if (!visible || bob == null) return;
        bob.localPosition = home + Vector3.up * Mathf.Sin(Time.time * 2f) * 0.2f;
        bob.Rotate(0f, 90f * Time.deltaTime, 0f, Space.World);
    }
}
