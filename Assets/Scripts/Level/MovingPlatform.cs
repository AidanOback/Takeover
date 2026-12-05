using Unity.Netcode;
using UnityEngine;

// A platform that slides back and forth on a fixed schedule. Its position comes from the shared network clock,
// so every player sees it in the same place. Players standing on it are carried (see PlayerMovement).
[DefaultExecutionOrder(-100)]
public sealed class MovingPlatform : MonoBehaviour
{
    public Vector3 travel = new Vector3(8, 0, 0);
    public float period = 5f;
    [Range(0, 1)] public float phase;
    public Vector3 FrameDelta { get; private set; }
    private Vector3 start;
    private bool hasStart;

    // Remembers where the platform starts and gives it a physics body so it can carry players.
    private void Awake()
    {
        start = transform.position; hasStart = true;
        // A collider that moves needs a (kinematic) body, or the physics scene treats it as scenery that never moves.
        if (GetComponent<Rigidbody>() == null) gameObject.AddComponent<Rigidbody>().isKinematic = true;
    }

    // The two ends of its run.
    public Vector3 PathStart => hasStart ? start : transform.position;
    public Vector3 PathEnd => PathStart + travel;

    // Where it will be `seconds` from now. The possessed-body AI times its jumps with this.
    public Vector3 PositionIn(float seconds) => hasStart ? PositionAt(Clock() + seconds) : transform.position;

    // Where the platform is at a given time. It slides out and back smoothly.
    private Vector3 PositionAt(double time)
    {
        double cycle = (time / period + phase) % 1.0;
        float k = 0.5f - 0.5f * Mathf.Cos((float)(cycle * 2 * System.Math.PI));
        return start + travel * k;
    }

    // The clock every machine agrees on, so the platform is in the same place for everyone.
    public static double Clock()
    {
        var manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening) return manager.ServerTime.Time;
        return Time.timeAsDouble;
    }

    // Every frame: move the platform and remember how far it moved, so riders can be carried along.
    private void Update()
    {
        if (!hasStart) return;
        Vector3 target = PositionAt(Clock());
        FrameDelta = target - transform.position;
        transform.position = target;
        // Players move later this frame: let their collision see where the platform is now, not where it was.
        if (FrameDelta.sqrMagnitude > 0f) Physics.SyncTransforms();
    }
}
