using Unity.Netcode;
using UnityEngine;

// Lets the possessed-body AI betray a weight stone. Added to every CoopPlate at runtime.
//
// While a stone is the only thing keeping a bridge up and teammates still have to cross, the AI "stands guard"
// next to the plate like a helpful teammate (TeamNeedsOperator). At its critical moment (someone out on the
// bridge) it picks the stone up (Sabotage), which drops the bridge. The stone ends up in the possessed body's
// hotbar. It runs on the machine that owns the AI's body and only uses what every machine knows.
public sealed class WeightStoneHook : SabotageHook
{
    private const float GuardRadius = 2.2f;
    private CoopPlate plate;
    private float nextTake;

    private Level1Course Course => Level1Course.Instance;

    private void Awake() => plate = GetComponent<CoopPlate>();

    private bool StoneHere => plate != null && Course != null && Course.IsSpawned && !Course.Finished && Course.HasStone(plate.index);

    // The stone is holding the bridge up alone (no body on the plate, no other device active).
    private bool StoneAlone(ulong ignore)
    {
        if (!StoneHere) return false;
        foreach (var player in FindObjectsByType<PlayerMovement>())
            if (player.IsSpawned && Team.IdOf(player) != ignore && plate.BodyOnPlate(player.transform.position)) return false;
        foreach (var bridge in Course.bridges)
        {
            if (bridge == null || !bridge.DrivenBy(plate)) continue;
            foreach (var driver in bridge.drivers)
                if (driver != null && driver != plate && Course.IsDeviceActive(driver.index)) return false;
            return bridge.IsUp;
        }
        return false;
    }

    public override bool Available => isActiveAndEnabled && StoneHere;

    public override Vector3 OperatePosition
    {
        get
        {
            // Beside the plate, not on it (standing on it would hold the bridge up by itself).
            Vector3 side = transform.right * (plate != null ? plate.size.x * 0.5f + 0.9f : 2f);
            return transform.position + side;
        }
    }

    public override float OperateRadius => 0.9f;

    // Is the AI standing close enough to the plate to count as guarding the stone?
    public override bool Covers(Vector3 feet)
    {
        Vector3 flat = feet - transform.position;
        float vertical = Mathf.Abs(flat.y);
        flat.y = 0f;
        return flat.magnitude <= GuardRadius + 0.6f && vertical < 1.5f;
    }

    public override bool TeamNeedsOperator => Available && StoneAlone(LocalClient) && SomeoneStillToCross(LocalClient);

    // How bad it would be if the AI took the stone right now. High when a person is on a bridge the stone holds up.
    public override float DangerIfReleased(ulong aiClientId)
    {
        if (!StoneAlone(aiClientId)) return 0f;
        foreach (var bridge in Course.bridges)
        {
            if (bridge == null || !bridge.DrivenBy(plate) || !bridge.IsUp) continue;
            foreach (var player in FindObjectsByType<PlayerMovement>())
                if (player.IsSpawned && Team.IdOf(player) != aiClientId && !Team.IsBot(player) && bridge.Contains(player.transform.position)) return 1f;
        }
        return 0f;
    }

    // Taking the stone is an explicit action, not walking away.
    public override bool ReleasedByWalkingAway => false;
    public override bool ReturnAfterRelease => false;

    // The AI's dirty trick: it picks the stone up off the plate.
    public override void Sabotage(ulong aiClientId)
    {
        if (Time.time < nextTake || plate == null) return;
        nextTake = Time.time + 1f;
        if (AskerGameplay != null && AskerGameplay.IsSpawned) AskerGameplay.AITakeStone(plate.index);
    }

    // Is another player still close by who might need this plate?
    private bool SomeoneStillToCross(ulong me)
    {
        foreach (var player in FindObjectsByType<PlayerMovement>())
        {
            if (!player.IsSpawned || Team.IdOf(player) == me) continue;
            if ((player.transform.position - transform.position).sqrMagnitude < 14f * 14f) return true;
        }
        return false;
    }

    // The AI body that is asking (see SabotageHook.Asker).
    private static ulong LocalClient => Asker;
}
