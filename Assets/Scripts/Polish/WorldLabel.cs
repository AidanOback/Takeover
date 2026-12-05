using UnityEngine;

// Small floating text in the world (e.g. "HOLD E") that turns to face whichever camera is rendering.
public sealed class WorldLabel : MonoBehaviour
{
    [TextArea] public string text = "LABEL";
    public Color color = Color.white;
    public float size = 0.12f;
    public float hideBeyond = 22f;
    private TextMesh mesh;
    private MeshRenderer meshRenderer;

    // Creates the text object.
    private void Start()
    {
        var child = new GameObject("Text");
        child.transform.SetParent(transform, false);
        mesh = child.AddComponent<TextMesh>();
        mesh.font = RuntimeArt.Font;
        mesh.text = text; mesh.color = color;
        mesh.fontSize = 64; mesh.characterSize = size;
        mesh.anchor = TextAnchor.MiddleCenter; mesh.alignment = TextAlignment.Center;
        meshRenderer = child.GetComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = mesh.font.material;
    }

    // A row of dots: `filled` solid ones, then hollow ones up to `total`. Counts without words.
    public static string Dots(int filled, int total)
    {
        var text = new System.Text.StringBuilder(total * 2);
        for (int i = 0; i < total; i++) text.Append(i < filled ? (char)0x25CF : (char)0x25CB).Append(' ');
        return text.ToString().TrimEnd();
    }

    // Changes what the label says and its colour.
    public void SetText(string value, Color tint)
    {
        text = value; color = tint;
        if (mesh != null) { mesh.text = value; mesh.color = tint; }
    }

    // Turns the label so it always faces the camera.
    private void LateUpdate()
    {
        if (mesh == null) return;
        Camera cam = null;
        foreach (var candidate in Camera.allCameras) if (candidate.isActiveAndEnabled) { cam = candidate; break; }
        if (cam == null) return;
        Vector3 away = transform.position - cam.transform.position;
        meshRenderer.enabled = away.magnitude < hideBeyond;
        if (away.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);
    }
}
