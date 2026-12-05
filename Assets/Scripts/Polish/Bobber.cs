using UnityEngine;

// Gentle bob and spin for pickups and markers.
public sealed class Bobber : MonoBehaviour
{
    public float height = 0.15f, speed = 2f, spin = 60f;
    private Vector3 start;
    private float phase;
    // Remembers the starting spot. Each one starts at a random point in its bob so they do not move in step.
    private void Start() { start = transform.localPosition; phase = Random.value * 6f; }
    // Floats the object up and down and spins it slowly.
    private void Update()
    {
        transform.localPosition = start + Vector3.up * Mathf.Sin(Time.time * speed + phase) * height;
        transform.Rotate(Vector3.up, spin * Time.deltaTime, Space.World);
    }
}
