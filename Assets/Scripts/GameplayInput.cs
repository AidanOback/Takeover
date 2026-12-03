using Unity.Netcode;

// Menus release the cursor without disabling shared InputAction assets.
public static class GameplayInput
{
    public static bool OverlayOpen { get; set; }
    public static bool Blocked => OverlayOpen || FaceEditor.IsOpen ||
        (TutorialCourse.Instance != null && TutorialCourse.Instance.LocalCountdown);
    public static bool IsGhost(ulong owner)
    {
        var manager = PossessionManager.Instance;
        return manager != null && manager.IsSpawned &&
            manager.Phase.Value == PossessionManager.PossessionPhase.Active &&
            manager.PossessedClientId.Value == owner;
    }
    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => OverlayOpen = false;
}
