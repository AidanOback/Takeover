using UnityEngine;

// One pressure plate of the tutorial's bridge-charging task. The server checks who stands on it
// (TutorialCourse.UpdateCharge). As a SabotageHook, the possessed-body AI holds an empty plate like a
// good teammate. While the bridge charges it sneaks short steps off when nobody is looking, and it
// only steps off openly when the bridge is about to open.
public sealed class TutorialPlate : SabotageHook
{
    public int index;
    public Renderer plateRenderer;
    public Material waiting, held;

    private TutorialCourse Course => TutorialCourse.Instance;
    private bool Active => Course != null && Course.IsSpawned && Course.TaskRunning && index < Course.PlatesRequired.Value;
    private bool Held => Course != null && (Course.PlatesOccupied.Value & (1 << index)) != 0;
    private bool Charging => Active && Course.AllPlatesHeld;

    public override bool Available => Active;
    public override Vector3 OperatePosition => plateRenderer != null
        ? new Vector3(plateRenderer.bounds.center.x, plateRenderer.bounds.max.y, plateRenderer.bounds.center.z)
        : transform.position;
    public override float OperateRadius => 0.6f;
    public override bool TeamNeedsOperator => Active && !Held;

    // Stepping off only hurts while every plate is held and the bridge is charging.
    public override float DangerIfReleased(ulong aiClientId) => Charging ? Course.Charge.Value : 0f;
    public override float QuietSabotageValue(ulong aiClientId) => Charging ? Course.Charge.Value : 0f;

    // Worth an obvious step off only right before the bridge opens.
    public override bool IsCriticalMoment(ulong aiClientId, float aggression) =>
        Charging && Course.Charge.Value >= Mathf.Lerp(0.95f, 0.85f, aggression);

    // Nobody can die here, and walking off for good would give the AI away: it comes back.
    public override bool ReturnAfterRelease => true;

    public override bool Covers(Vector3 feet) => Contains(feet);

    // Feet inside the plate's footprint, standing on it.
    public bool Contains(Vector3 feet)
    {
        if (plateRenderer == null) return false;
        var b = plateRenderer.bounds;
        return feet.x >= b.min.x - 0.15f && feet.x <= b.max.x + 0.15f && feet.z >= b.min.z - 0.15f && feet.z <= b.max.z + 0.15f &&
               Mathf.Abs(feet.y - b.max.y) < 0.6f;
    }

    // Lights the plate up while somebody stands on it.
    private void Update()
    {
        if (plateRenderer == null) return;
        bool active = Active;
        plateRenderer.enabled = active;
        if (active) plateRenderer.sharedMaterial = Held ? held : waiting;
    }
}
