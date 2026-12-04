using System.Collections.Generic;
using UnityEngine;

// A lock that opens for good when its plates are stepped on in the right order. The order is random every
// run and shown by `orderLamps`, which the level puts somewhere the people at the plates can't see, so
// someone has to call it out. A wrong plate, or taking too long between steps, starts it over.
// With `reader` and `mannedRadius` it takes a person per plate plus one at the lamps: the lamps only light,
// and steps only count, while the reader's plate is held and somebody is standing by every plate.
// Its progress is kept in Level1Course.DeviceStates, so it must be one of the level's first 16 devices.
public sealed class CoopSequence : CoopDevice
{
    public CoopPlate[] inputs;
    public int length = 5;
    [Tooltip("Seconds allowed between two steps before it starts over. 0 = no limit.")]
    public float stepTimeout = 6f;
    [Tooltip("If set, the order lamps only light, and steps only count, while this plate is held.")]
    public CoopPlate reader;
    [Tooltip("Above 0: somebody must be within this distance of every input plate, or steps don't count.")]
    public float mannedRadius;
    public Renderer[] orderLamps;       // lamp i shows the colour of step i
    public Renderer[] progressLamps;    // lamp i is lit once step i is done
    public Color doneColor = new Color(0.3f, 1f, 0.5f), offColor = new Color(0.25f, 0.28f, 0.33f);
    private bool[] inputWasHeld;             // server
    private int progress;               // server
    private float lastStepAt;           // server
    private bool solved;                // server
    private int shownSeed = -1, shownProgress = -1, shownSolved = -1, shownLit = -1;
    private string shownText;
    private readonly List<Vector3> scratch = new List<Vector3>();

    public override bool HeldByStanding => false;
    public override bool ServerActive => solved;
    public bool Solved => Course != null && Course.IsDeviceActive(index);
    public int Progress => Course != null ? Course.StateOf(index) : 0;
    public float Timeout => stepTimeout <= 0 ? 0 : stepTimeout + (Course != null ? Course.SmallTeamLinger * 2f : 0f);

    // The plate to step on at each step. No plate comes twice in a row.
    public static int[] Order(int seed, int plates, int length)
    {
        var random = new System.Random(seed);
        var order = new int[Mathf.Max(0, length)];
        for (int i = 0; i < order.Length; i++)
        {
            int value;
            do value = random.Next(Mathf.Max(1, plates)); while (plates > 1 && i > 0 && value == order[i - 1]);
            order[i] = value;
        }
        return order;
    }

    public int[] CurrentOrder => Order(unchecked((Course != null ? Course.PuzzleSeed.Value : 0) + index * 7919), inputs.Length, length);

    // The plate that has to be stepped on next (-1 once it is open).
    public int NextInput
    {
        get
        {
            if (Solved) return -1;
            var order = CurrentOrder;
            int step = Progress;
            return step < order.Length ? order[step] : -1;
        }
    }

    // How many people it takes to be ready for steps, and how many of those are where they should be.
    public int PeopleNeeded => (reader != null ? 1 : 0) + (mannedRadius > 0 ? inputs.Length : 0);

    private int PeopleInPlace(List<Vector3> bodies, bool readerHeld)
    {
        int count = reader != null && readerHeld ? 1 : 0;
        if (mannedRadius <= 0) return count;
        foreach (var input in inputs)
        {
            if (input == null) continue;
            foreach (var body in bodies)
            {
                Vector3 delta = body - input.transform.position;
                float feet = delta.y - 1f;
                delta.y = 0;
                if (delta.sqrMagnitude <= mannedRadius * mannedRadius && feet > -1f && feet < 3f) { count++; break; }
            }
        }
        return count;
    }

    // Testing a level alone: nobody can be at every plate, so the posts are not asked for.
    private bool PostsWaived => Course != null && Course.smallTeamHelp && Course.Players < PeopleNeeded;

    public int IndexOfInput(CoopDevice device)
    {
        for (int i = 0; i < inputs.Length; i++) if (inputs[i] == device) return i;
        return -1;
    }

    public override void ServerTick(List<KeyValuePair<ulong, Vector3>> bodies)
    {
        if (solved || Course == null) return;
        if (inputWasHeld == null || inputWasHeld.Length != inputs.Length) inputWasHeld = new bool[inputs.Length];
        scratch.Clear();
        foreach (var body in bodies) scratch.Add(body.Value);
        bool ready = PostsWaived || PeopleInPlace(scratch, reader != null && reader.ServerHasHolders) >= PeopleNeeded;
        // Somebody left their post: it starts over, and stepping on a plate does nothing until they are back.
        if (!ready) progress = 0;
        var order = CurrentOrder;
        for (int i = 0; i < inputs.Length; i++)
        {
            bool held = inputs[i] != null && inputs[i].ServerHasHolders;
            if (ready && held && !inputWasHeld[i]) Press(i, order);
            inputWasHeld[i] = held;
        }
        float timeout = Timeout;
        if (!solved && progress > 0 && timeout > 0 && Time.time - lastStepAt > timeout)
        {
            progress = 0;
            Course.ToastRpc("Too slow", 1);
        }
        Course.ServerSetState(index, progress);
    }

    private void Press(int input, int[] order)
    {
        if (progress < order.Length && order[progress] == input)
        {
            progress++;
            lastStepAt = Time.time;
            if (progress >= order.Length) { solved = true;  }
            return;
        }
        if (progress > 0) Course.ToastRpc("Wrong plate", 1);
        progress = 0;
    }

    public override void ServerForgetAll() { }
    public override void ServerReset() { progress = 0; solved = false; inputWasHeld = null; }

    public override void ShowActive(bool value) { }

    private void Update()
    {
        var course = Course;
        if (course == null || !course.IsSpawned || inputs == null) return;
        int seed = course.PuzzleSeed.Value;
        bool open = Solved;
        bool readerHeld = reader != null && course.IsDeviceActive(reader.index);
        // The order is dark until somebody stands at the lamps to read it.
        int lit = reader == null || readerHeld || open ? 1 : 0;
        if (seed != shownSeed || lit != shownLit)
        {
            shownSeed = seed; shownLit = lit;
            var order = CurrentOrder;
            for (int i = 0; orderLamps != null && i < orderLamps.Length; i++)
                if (orderLamps[i] != null && i < order.Length && inputs[order[i]] != null)
                    orderLamps[i].sharedMaterial = lit == 1
                        ? RuntimeArt.Glow(inputs[order[i]].activeColor, 1.1f)   // brighter washes the colour out
                        : RuntimeArt.Lit(offColor);
        }
        int step = open ? length : Progress;
        int solvedNow = open ? 1 : 0;
        UpdateLabel(open, step, readerHeld);
        if (step == shownProgress && solvedNow == shownSolved) return;
        if (shownProgress >= 0)
        {
            if (open && shownSolved == 0) { Sfx.Play(Sfx.Id.Chime, transform.position, 1f); RuntimeArt.Burst(transform.position + Vector3.up * 2f, doneColor, 40, 5f, 0.25f, 1.2f, 0.4f); }
            else if (step > shownProgress) Sfx.Play(Sfx.Id.Ping, transform.position, 0.9f);
            else if (step < shownProgress) Sfx.Play(Sfx.Id.Error, transform.position, 0.9f);
        }
        shownProgress = step; shownSolved = solvedNow;
        for (int i = 0; progressLamps != null && i < progressLamps.Length; i++)
            if (progressLamps[i] != null) progressLamps[i].sharedMaterial = i < step ? RuntimeArt.Glow(doneColor, 2.6f) : RuntimeArt.Lit(offColor);
    }

    // No words: a dot per person it is waiting for, then a dot per step.
    private void UpdateLabel(bool open, int step, bool readerHeld)
    {
        if (label == null) return;
        string text; Color tint = Color.white;
        if (open) text = "";
        else
        {
            int need = PostsWaived ? 0 : PeopleNeeded, here = 0;
            if (need > 0)
            {
                scratch.Clear();
                foreach (var body in Level1Course.Bodies()) if (body != null) scratch.Add(body.position);
                here = PeopleInPlace(scratch, readerHeld);
            }
            if (here < need) text = WorldLabel.Dots(here, need);
            else { text = WorldLabel.Dots(step, length); tint = doneColor; }
        }
        if (text == shownText) return;
        shownText = text;
        label.SetText(text, tint);
    }
}
