using UnityEngine;

// Gentle bob and spin for pickups and markers.
public sealed class Bobber : MonoBehaviour
{
    public float height = 0.15f, speed = 2f, spin = 60f;
    private Vector3 start;
    private float phase;
    private void Start() { start = transform.localPosition; phase = Random.value * 6f; }
    private void Update()
    {
        transform.localPosition = start + Vector3.up * Mathf.Sin(Time.time * speed + phase) * height;
        transform.Rotate(Vector3.up, spin * Time.deltaTime, Space.World);
    }
}
