using Unity.Netcode;

// Menus release the cursor without disabling shared InputAction assets.
public static class GameplayInput
{
    public static bool OverlayOpen { get; set; }
    public static bool Blocked => OverlayOpen || FaceEditor.IsOpen;

    // During a possession countdown nobody can move; everyone can still look around until
    // the last half second, then everyone is released together when the possession starts.
    public const float LookFreezeSeconds = 0.5f;
    public static bool MovementFrozen
    {
        get
        {
            var manager = PossessionManager.Instance;
            return manager != null && manager.IsSpawned && manager.Phase.Value == PossessionManager.PossessionPhase.Countdown;
        }
    }
    public static bool LookFrozen => MovementFrozen && PossessionManager.Instance.CountdownRemaining <= LookFreezeSeconds;
    // Is this player out of their body right now (their body is possessed)?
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
