using UnityEngine;

// A simple running animation for the character, made from how the body is moving. The model is separate
// pieces (thighs, shins, shoes, arms...), so this puts them on hip, knee, shoulder and elbow pivots and
// swings those. It needs nothing from the network: every machine animates every body from the positions
// it already receives. Added to each player by PlayerMovement.
public sealed class PlayerAnimator : MonoBehaviour
{
    private const float StridePerMetre = 1.85f;      // radians of step cycle per metre travelled
    private Transform model;
    private Vector3 modelRest;
    private Transform[] hips = new Transform[2], knees = new Transform[2], shoulders = new Transform[2], elbows = new Transform[2];
    private PlayerMovement movement;
    private Vector3 lastPosition;
    private float speed, vertical, phase, airborne, punchAt = -10f, flinchAt = -10f;
    private bool built;

    // Finds the body's parts once the player exists.
    private void Start()
    {
        movement = GetComponent<PlayerMovement>();
        lastPosition = transform.position;
        Build();
    }

    // Finds the arms, legs and head of the model and gives each a hinge to swing from.
    private void Build()
    {
        foreach (Transform child in transform)
            if (child.Find("Thigh_L") != null) { model = child; break; }
        if (model == null) return;
        modelRest = model.localPosition;
        for (int side = 0; side < 2; side++)
        {
            string s = side == 0 ? "_L" : "_R";
            Transform thigh = model.Find("Thigh" + s), shin = model.Find("Shin" + s), shoe = model.Find("Shoe" + s);
            Transform upper = model.Find("UpperArm" + s), forearm = model.Find("Forearm" + s), hand = model.Find("Hand" + s);
            if (thigh == null || shin == null || upper == null || forearm == null) return;
            hips[side] = Pivot("Hip" + s, model, Top(thigh));
            knees[side] = Pivot("Knee" + s, hips[side], (Bottom(thigh) + Top(shin)) * 0.5f);
            thigh.SetParent(hips[side], true);
            shin.SetParent(knees[side], true);
            if (shoe != null) shoe.SetParent(knees[side], true);
            shoulders[side] = Pivot("Shoulder" + s, model, Top(upper));
            elbows[side] = Pivot("Elbow" + s, shoulders[side], (Bottom(upper) + Top(forearm)) * 0.5f);
            upper.SetParent(shoulders[side], true);
            forearm.SetParent(elbows[side], true);
            if (hand != null) hand.SetParent(elbows[side], true);
        }
        built = true;
    }

    // The top of a body part.
    private static Vector3 Top(Transform part)
    {
        var rend = part.GetComponent<Renderer>();
        return rend != null ? new Vector3(rend.bounds.center.x, rend.bounds.max.y, rend.bounds.center.z) : part.position;
    }

    // The bottom of a body part.
    private static Vector3 Bottom(Transform part)
    {
        var rend = part.GetComponent<Renderer>();
        return rend != null ? new Vector3(rend.bounds.center.x, rend.bounds.min.y, rend.bounds.center.z) : part.position;
    }

    // Creates a hinge at a point and returns it.
    private static Transform Pivot(string name, Transform parent, Vector3 worldPosition)
    {
        var pivot = new GameObject(name).transform;
        pivot.SetParent(parent, false);
        pivot.position = worldPosition;
        pivot.rotation = parent.rotation;
        // The model is scaled; the pivot is not, so the pieces keep their shape when it turns.
        Vector3 scale = parent.lossyScale;
        pivot.localScale = new Vector3(1f / Mathf.Max(0.0001f, parent.localScale.x), 1f / Mathf.Max(0.0001f, parent.localScale.y), 1f / Mathf.Max(0.0001f, parent.localScale.z));
        if (Mathf.Abs(scale.x) < 0.0001f) pivot.localScale = Vector3.one;
        return pivot;
    }

    // The arm jabs forward (a shove).
    public void Punch() => punchAt = Time.time;
    // The body jolts (it was shoved).
    public void Flinch() => flinchAt = Time.time;

    // Every frame: swing the arms and legs to match how fast the body moves, and play the shove.
    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (!built || dt <= 0f) return;
        Vector3 moved = transform.position - lastPosition;
        lastPosition = transform.position;
        // A teleport (respawn) is not running.
        if (moved.sqrMagnitude > 9f) moved = Vector3.zero;
        Vector3 flat = new Vector3(moved.x, 0f, moved.z);
        float forward = Vector3.Dot(flat, transform.forward) / dt, sideways = Vector3.Dot(flat, transform.right) / dt;
        float measured = flat.magnitude / dt;
        speed = Mathf.Lerp(speed, measured, 1f - Mathf.Exp(-14f * dt));
        vertical = Mathf.Lerp(vertical, moved.y / dt, 1f - Mathf.Exp(-14f * dt));
        bool inAir = movement != null && movement.IsOwner ? !movement.IsGrounded && Mathf.Abs(vertical) > 0.6f : Mathf.Abs(vertical) > 1.6f;
        airborne = Mathf.MoveTowards(airborne, inAir ? 1f : 0f, dt * 7f);

        float run = Mathf.Clamp01(speed / 5.5f);                    // 0 standing, 1 at a walk and above
        float sprint = Mathf.Clamp01((speed - 6.5f) / 2.5f);        // extra reach when sprinting
        phase += speed * StridePerMetre * dt * (forward < -0.5f ? -1f : 1f);
        float swing = (34f + 12f * sprint) * run;
        float now = Time.time;

        for (int side = 0; side < 2; side++)
        {
            float p = phase + (side == 0 ? 0f : Mathf.PI);
            float stride = Mathf.Sin(p);
            // Forward is a negative turn about X. The knee folds while the leg is travelling forward.
            float hip = -stride * swing, knee = Mathf.Max(0f, Mathf.Cos(p)) * (50f + 15f * sprint) * run;
            // In the air: one leg forward and tucked, one trailing.
            float airHip = side == 0 ? -28f : 16f, airKnee = side == 0 ? 55f : 30f;
            hips[side].localRotation = Quaternion.Euler(Mathf.Lerp(hip, airHip, airborne), 0f, 0f);
            knees[side].localRotation = Quaternion.Euler(Mathf.Lerp(knee, airKnee, airborne), 0f, 0f);

            // Arms swing against the legs, elbows bent more the faster it goes.
            float arm = stride * (30f + 14f * sprint) * run, elbow = -(14f + 46f * run);
            float airArm = side == 0 ? 30f : -40f;
            float shoulder = Mathf.Lerp(arm, airArm, airborne);
            float roll = (side == 0 ? -1f : 1f) * (4f + 10f * airborne);
            if (side == 1)
            {
                // The shove: the right arm snaps out and comes back.
                float t = (now - punchAt) / 0.32f;
                if (t >= 0f && t < 1f)
                {
                    float reach = t < 0.3f ? t / 0.3f : 1f - (t - 0.3f) / 0.7f;
                    shoulder = Mathf.Lerp(shoulder, -92f, reach);
                    elbow = Mathf.Lerp(elbow, -4f, reach);
                }
            }
            shoulders[side].localRotation = Quaternion.Euler(shoulder, 0f, roll);
            elbows[side].localRotation = Quaternion.Euler(elbow, 0f, 0f);
        }

        // The body bobs twice a stride, leans into a run, tips with a sidestep and jolts when it is hit.
        float bob = Mathf.Abs(Mathf.Sin(phase)) * 0.045f * run * (1f - airborne);
        float flinch = Mathf.Clamp01(1f - (now - flinchAt) / 0.25f);
        float lean = (5f + 6f * sprint) * run * Mathf.Sign(forward + 0.01f) * Mathf.Clamp01(Mathf.Abs(forward) / 3f) - flinch * 14f;
        float tip = -Mathf.Clamp(sideways / 6f, -1f, 1f) * 5f * run;
        float idle = Mathf.Sin(now * 1.7f) * 0.008f * (1f - run);
        model.localPosition = modelRest + new Vector3(0f, bob + idle, 0f);
        model.localRotation = Quaternion.Euler(lean, 0f, tip);
    }
}
