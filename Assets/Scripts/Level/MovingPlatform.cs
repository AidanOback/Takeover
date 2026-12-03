using Unity.Netcode;
using UnityEngine;

// A platform that slides back and forth on a fixed schedule. Its position comes from the shared network clock,
// so every player sees it in the same place. Players standing on it are carried (see PlayerGameplay).
[DefaultExecutionOrder(-100)]
public sealed class MovingPlatform : MonoBehaviour
{
    public Vector3 travel = new Vector3(8, 0, 0);
    public float period = 5f;
    [Range(0, 1)] public float phase;
    public Vector3 FrameDelta { get; private set; }
    private Vector3 start;
    private bool hasStart;

    private void Awake() { start = transform.position; hasStart = true; }

    public static double Clock()
    {
        var manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening) return manager.ServerTime.Time;
        return Time.timeAsDouble;
    }

    private void Update()
    {
        if (!hasStart) return;
        double cycle = (Clock() / period + phase) % 1.0;
        float k = 0.5f - 0.5f * Mathf.Cos((float)(cycle * 2 * System.Math.PI));
        Vector3 target = start + travel * k;
        FrameDelta = target - transform.position;
        transform.position = target;
    }
}
