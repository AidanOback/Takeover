using Unity.Netcode;
using UnityEngine;

// Shows the "you are possessed" text on your own screen.
public class PossessionUI : NetworkBehaviour
{
    [Header("UI")]
    [SerializeField] private GameObject possessedTitle;
    [SerializeField] private GameObject possessedInstruction;

    private PossessionManager manager;

    // Runs when the player appears on the network. Only your own player shows this.
    public override void OnNetworkSpawn()
    {
        if (!Team.IsMine(this))
            return;

        manager = PossessionManager.Instance;

        SetPossessionUI(false);
    }

    // Every frame: show the text while you are possessed and hide it otherwise.
    private void Update()
    {
        if (Team.IsMine(this) && manager == null)
            manager = PossessionManager.Instance;

        if (!Team.IsMine(this) || manager == null)
            return;

        bool shouldShow =
            TutorialCourse.Instance == null &&
            GhostPuzzleManager.Instance == null &&
            manager.Phase.Value ==
            PossessionManager.PossessionPhase.Active
            &&
            manager.PossessedClientId.Value ==
            OwnerClientId;

        SetPossessionUI(shouldShow);
    }

    // Shows or hides the text.
    private void SetPossessionUI(bool show)
    {
        if (possessedTitle != null)
            possessedTitle.SetActive(show);

        if (possessedInstruction != null)
            possessedInstruction.SetActive(show);
    }
}
