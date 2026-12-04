using System.Linq;
using UnityEditor;
using UnityEngine;

// The three levels of the level pack. Heights are walkable tops; +Z is forward through every level.
// Layout rules the possessed-body AI needs: gaps a player must jump stay under ~3 m, steps up under ~1.2 m,
// beams at least 1.4 m wide, and no jump from one moving platform straight onto another.
public static partial class LevelPackBuilder
{
    private static readonly Color Red = new Color(1f, 0.12f, 0.12f), Blue = new Color(0.1f, 0.35f, 1f), Yellow = new Color(1f, 0.8f, 0.05f);

    // ================================================================== LEVEL 2: SKYLINE (parkour)
    // Built for 2+. A timed dash, two towers whose plates raise each other's steps, and two cubes at the end
    // of two side routes.
    public static void BuildLevel2()
    {
        var t = new Theme { name = "Skyline" };
        t.deck = Mat(t, "Deck", new Color(0.80f, 0.77f, 0.70f));
        t.block = Mat(t, "Block", new Color(0.56f, 0.63f, 0.80f));
        t.under = Mat(t, "Underside", new Color(0.36f, 0.42f, 0.56f));
        t.trim = Mat(t, "Trim", new Color(1f, 0.78f, 0.3f), 1.1f);
        t.dark = Mat(t, "DarkMetal", new Color(0.20f, 0.24f, 0.33f), 0, 0.5f);
        t.glow = Mat(t, "DeviceGlow", new Color(0.2f, 0.75f, 1f), 1.6f);
        t.plank = Mat(t, "BridgePlank", new Color(0.35f, 0.8f, 1f), 0.8f);
        t.warning = Mat(t, "BridgeWarning", new Color(1f, 0.3f, 0.2f), 2f);
        t.gate = Mat(t, "Gate", new Color(0.33f, 0.38f, 0.52f), 0, 0.6f);
        t.finish = Mat(t, "Finish", new Color(0.12f, 0.95f, 0.4f), 1.4f);
        t.mover = Mat(t, "MovingPlatform", new Color(0.98f, 0.62f, 0.36f));
        t.pedestal = Mat(t, "Pedestal", new Color(0.36f, 0.4f, 0.5f));
        t.wall = Mat(t, "Tower", new Color(0.36f, 0.45f, 0.62f));
        t.extra = Mat(t, "Cloud", new Color(0.88f, 0.92f, 1f), 0.2f);

        Begin(Level2Path, "Level 2", t);
        course.levelName = "LEVEL 2  •  SKYLINE";
        course.lavaSurfaceY = -12f; course.voidY = -5f;
        course.designedPlayers = 2;
        course.titleColor = new Color(0.45f, 0.8f, 1f);
        Atmosphere(new Color(0.62f, 0.78f, 0.95f), 70, 300, new Color(0.68f, 0.78f, 0.95f), new Color(0.62f, 0.66f, 0.76f), new Color(0.50f, 0.52f, 0.62f));
        Sky(new Color(0.45f, 0.58f, 0.85f), new Color(0.80f, 0.86f, 0.96f), 1.15f);
        Sun(new Vector3(52, -30, 0), new Color(1f, 0.96f, 0.86f), 1.2f);

        // ---------- Start
        Deck("Start deck", V(0, 0, 0), 16, 16);
        Check("Checkpoint 0 (start)", V(0, 0, 0), 16, 16, -2);
        Spawns(V(0, 0, -4));

        // ---------- Section 1: warm-up hops, a beam and a moving platform
        Solid("Hop 1", V(-1.5f, 0.6f, 11.8f), 2.8f, 2.8f);
        Solid("Hop 2", V(2.2f, 1.2f, 16.6f), 2.6f, 2.6f);
        Solid("Hop 3", V(-1.8f, 1.8f, 21.6f), 2.6f, 2.6f);
        Solid("Hop 4", V(1.6f, 2.4f, 26.8f), 2.8f, 2.8f);
        Solid("Beam", V(1.5f, 2.4f, 33.4f), 1.4f, 10.4f);
        Solid("Hop 5", V(1.5f, 2.4f, 42f), 2.8f, 2.8f);
        Mover("Moving platform 1", V(-3.5f, 2.4f, 47.5f), 3, 3, V(7, 0, 0), 5f);
        Solid("Hop 6", V(0, 2.8f, 52.8f), 3, 3);

        // ---------- Checkpoint 1 + section 2: the timed dash
        Deck("Checkpoint 1 deck", V(0, 3, 62), 14, 12);
        Check("Checkpoint 1", V(0, 3, 62), 14, 12);
        var timer = Plate("Timer plate", V(-4, 3, 65.5f));
        timer.lingerSeconds = 7f; timer.idleText = "TIMED SWITCH";
        Deck("Landing deck", V(0, 4, 105), 24, 10);
        var crank1 = Crank("Crank 1", V(3.5f, 4, 101.5f));
        Bridge("Dash stones", new CoopDevice[] { timer, crank1 }, Enumerable.Range(0, 8)
            .Select(i => (V(i % 2 == 0 ? -1.2f : 1.2f, 3f + 0.125f * (i + 1), 70.6f + 3.7f * i), V(2.2f, 0.5f, 2.2f))).ToArray());

        // ---------- Checkpoint 2 + section 3: twin towers
        Check("Checkpoint 2", V(0, 4, 105), 24, 10);
        Solid("Left ledge", V(-9.2f, 6.6f, 116.5f), 6.4f, 5);
        Solid("Right ledge", V(9.2f, 6.6f, 116.5f), 6.4f, 5);
        Deck("Top deck", V(0, 9.2f, 129.75f), 26, 13.5f);
        var plateA = Plate("Plate A", V(-10.5f, 4, 106.5f));
        var plateB = Plate("Plate B", V(10.8f, 6.6f, 116.5f));
        var plateC = Plate("Plate C", V(-10.8f, 6.6f, 116.5f));
        var plateD = Plate("Plate D", V(10.5f, 9.2f, 126f));
        Bridge("Right steps 1", new CoopDevice[] { plateA }, LineZ(7.5f, 4, 110, 114, 4, 3, 6.6f));
        Bridge("Left steps 1", new CoopDevice[] { plateB }, LineZ(-7.5f, 4, 110, 114, 4, 3, 6.6f));
        Bridge("Right steps 2", new CoopDevice[] { plateC }, LineZ(7.5f, 6.6f, 119, 123, 4, 3, 9.2f));
        Bridge("Left steps 2", new CoopDevice[] { plateD }, LineZ(-7.5f, 6.6f, 119, 123, 4, 3, 9.2f));

        // ---------- Checkpoint 3: the cube gate and the two side routes
        Check("Checkpoint 3", V(0, 9.2f, 128.75f), 26, 11.5f, 126.5f);
        Gate(9.2f, 136f, 14.5f);
        Socket("Socket red", V(-4.5f, 9.2f, 133.6f), 1);
        Socket("Socket blue", V(4.5f, 9.2f, 133.6f), 2);
        // The feathers wait behind the gate: one of them carries a player a long way, over the towers or around
        // the gate, so they are only for the final run. Their ledge is no wider than the door, so nobody can
        // jump around the end of the gate wall and land on it.
        Solid("Feather ledge", V(0, 9.2f, 137.25f), 6, 1.5f);
        for (int i = 0; i < 2; i++) Pickup("Feather", V(i == 0 ? -2f : 2f, 10.1f, 137.25f));

        Solid("Red hop", V(-16.6f, 9.6f, 128), 3, 3);
        Mover("Moving platform red", V(-22, 10, 124), 3, 3, V(0, 0, 8), 5f, 0.25f);
        Solid("Red island", V(-28.5f, 10.4f, 128), 6, 6, T.deck);
        Pickup("Redcube", V(-28.5f, 10.71f, 128));
        PointLight(scenery, V(-28.5f, 13, 128), Red, 10, 2f);

        Solid("Blue hop", V(16.6f, 9.6f, 128), 3, 3);
        Solid("Blue stone 1", V(21f, 10.1f, 126.3f), 2.2f, 2.2f);
        Solid("Blue stone 2", V(25f, 10.6f, 129.6f), 2.2f, 2.2f);
        Solid("Blue stone 3", V(28.6f, 11.1f, 127f), 2.2f, 2.2f);
        Solid("Blue island", V(34.5f, 11.6f, 128), 6, 6, T.deck);
        Pickup("Bluecube", V(34.5f, 11.91f, 128));
        PointLight(scenery, V(34.5f, 14, 128), Blue, 10, 2f);

        // ---------- Final run
        // Gaps to and from moving platforms are 2 m: the AI only takes those when it can make them with room to spare.
        Solid("Run 1", V(0, 9.4f, 139.5f), 3, 3);
        Mover("Moving platform 2", V(-4, 9.8f, 144.5f), 3, 3, V(8, 0, 0), 4.5f);
        Solid("Run 2", V(0, 10.2f, 149.5f), 3, 3);
        Mover("Moving platform 3", V(0, 10.6f, 154.5f), 3, 3, V(0, 0, 7), 5.5f);
        Deck("Finish deck", V(0, 11, 172), 14, 14);
        Finish(V(0, 11, 174), 178.4f);

        // ---------- Scenery: a sea of cloud and a city poking through it
        Deco("Cloud sea", V(0, -10.5f, 90), V(1600, 1, 1600), T.extra);
        var random = new System.Random(23);
        for (int i = 0; i < 60; i++)
        {
            float side = i % 2 == 0 ? -1 : 1;
            float x = side * (52f + (float)random.NextDouble() * 110f);
            float z = -60f + (float)random.NextDouble() * 320f;
            float top = -4f + (float)random.NextDouble() * 46f;
            float w = 5f + (float)random.NextDouble() * 9f;
            Deco("Tower", V(x, (top - 14f) / 2f, z), V(w, top + 14f, w * (0.7f + (float)random.NextDouble() * 0.6f)), i % 3 == 0 ? T.gate : T.wall);
            if (i % 4 == 0) Deco("Tower light", V(x, top + 0.4f, z), V(w * 0.5f, 0.8f, w * 0.5f), T.trim);
        }
        for (int i = 0; i < 14; i++)
        {
            float z = 205f + (float)random.NextDouble() * 60f, x = -110f + i * 17f + (float)random.NextDouble() * 6f;
            float top = 4f + (float)random.NextDouble() * 50f, w = 6f + (float)random.NextDouble() * 9f;
            Deco("Tower", V(x, (top - 14f) / 2f, z), V(w, top + 14f, w), i % 2 == 0 ? T.gate : T.wall);
        }
        for (int i = 0; i < 26; i++)
        {
            Vector3 p = V(((float)random.NextDouble() - 0.5f) * 200f, -8.6f + (float)random.NextDouble() * 1.2f, -40f + (float)random.NextDouble() * 280f);
            float s = 8f + (float)random.NextDouble() * 16f;
            var puff = Deco("Cloud", p, V(s * 1.6f, 2.4f, s), T.extra);
            puff.transform.rotation = Quaternion.Euler(0, (float)random.NextDouble() * 360f, 0);
        }
        for (int i = 0; i < 16; i++)
        {
            Vector3 p = V(((float)random.NextDouble() - 0.5f) * 150f, 22f + (float)random.NextDouble() * 30f, -20f + (float)random.NextDouble() * 240f);
            if (Mathf.Abs(p.x) < 14) p.x += Mathf.Sign(p.x + 0.01f) * 18f;
            float s = 6f + (float)random.NextDouble() * 10f;
            Deco("High cloud", p, V(s * 1.8f, 1.6f, s), T.extra);
        }

        End(Level2Path);
    }

    // ================================================================== LEVEL 3: THE VAULT (puzzle, 4+)
    // Four rooms, each needing most of the team at once: weigh in together, hold four corners, read out a code
    // to the people at the plates, and pass the bridge down a chain of cranks.
    public static void BuildLevel3()
    {
        var t = new Theme { name = "Vault" };
        t.deck = Mat(t, "Deck", new Color(0.20f, 0.28f, 0.32f));
        t.block = Mat(t, "Block", new Color(0.17f, 0.24f, 0.29f));
        t.under = Mat(t, "Underside", new Color(0.08f, 0.12f, 0.14f));
        t.trim = Mat(t, "Trim", new Color(0.15f, 0.95f, 0.85f), 1.5f);
        t.dark = Mat(t, "DarkMetal", new Color(0.09f, 0.11f, 0.14f), 0, 0.5f);
        t.glow = Mat(t, "DeviceGlow", new Color(0.2f, 0.75f, 1f), 1.6f);
        t.plank = Mat(t, "BridgePlank", new Color(0.25f, 0.95f, 0.8f), 0.9f);
        t.warning = Mat(t, "BridgeWarning", new Color(1f, 0.3f, 0.2f), 2f);
        t.gate = Mat(t, "Gate", new Color(0.14f, 0.2f, 0.26f), 0, 0.6f);
        t.finish = Mat(t, "Finish", new Color(0.12f, 0.95f, 0.4f), 1.4f);
        t.mover = Mat(t, "MovingPlatform", new Color(0.5f, 0.42f, 0.7f));
        t.pedestal = Mat(t, "Pedestal", new Color(0.22f, 0.26f, 0.32f));
        t.wall = Mat(t, "VaultWall", new Color(0.09f, 0.13f, 0.16f));
        t.extra = Mat(t, "WallStrip", new Color(0.1f, 0.7f, 0.75f), 1.2f);

        Begin(Level3Path, "Level 3", t);
        course.levelName = "LEVEL 3  •  THE VAULT";
        course.lavaSurfaceY = -14f; course.voidY = -6f;
        course.designedPlayers = 4;
        course.titleColor = new Color(0.3f, 1f, 0.9f);
        Atmosphere(new Color(0.03f, 0.07f, 0.09f), 30, 135, new Color(0.26f, 0.36f, 0.40f), new Color(0.20f, 0.27f, 0.31f), new Color(0.10f, 0.16f, 0.19f));
        Sky(new Color(0.05f, 0.12f, 0.14f), new Color(0.02f, 0.04f, 0.05f), 0.2f);
        Sun(new Vector3(70, 20, 0), new Color(0.65f, 0.85f, 0.95f), 0.55f);

        // ---------- Room 1: the Scale
        Deck("Start deck", V(0, 0, -1), 18, 16);
        Check("Checkpoint 0 (start)", V(0, 0, -1), 18, 16, -3.5f);
        Spawns(V(0, 0, -5));
        var scale = Plate("The Scale", V(0, 0, 3.5f), 5, 4);
        scale.requiredBodies = 3; scale.idleText = "THE SCALE";
        Deck("Room 2 deck", V(0, 0, 37), 14, 12);
        var crankA = Crank("Crank A", V(-5, 0, 33.5f));
        Bridge("Scale bridge", new CoopDevice[] { scale, crankA }, LineZ(0, 0, 7, 31, 8, 3));
        PointLight(scenery, V(0, 6, 0), new Color(0.5f, 0.9f, 1f), 24, 2.2f);

        // ---------- Room 2: Four Corners
        Check("Checkpoint 1", V(0, 0, 37), 14, 12);
        var corners = new CoopDevice[4];
        int corner = 0;
        foreach (float z in new[] { 33.5f, 40.5f })
        foreach (float x in new[] { -10f, 10f })
        {
            Solid("Corner pillar", V(x, 0.4f, z), 3, 3);
            corners[corner] = Plate("Corner " + (corner + 1), V(x, 0.4f, z));
            corner++;
        }
        var cornerLock = Latch("Corner lock", V(3.4f, 0, 41.6f), corners, 5f, "HOLD ALL FOUR CORNERS");
        Deck("Room 3 deck", V(0, 0, 69), 18, 16);
        Bridge("Corner bridge", new CoopDevice[] { cornerLock }, LineZ(0, 0, 43, 61, 6, 3));
        PointLight(scenery, V(0, 6, 37), new Color(0.5f, 0.9f, 1f), 24, 2.2f);

        // ---------- Room 3: the Signal
        Check("Checkpoint 2", V(0, 0, 69), 18, 16);
        Solid("Control island", V(-15.5f, 0, 69.5f), 7, 11, T.deck);
        Box("Signal wall", geo, V(-12.3f, 2.75f, 69.5f), V(0.5f, 5.5f, 11.4f), T.gate);
        Solid("Control stone 1", V(-11.5f, 0, 79.5f), 2.4f, 2.4f);
        Solid("Control stone 2", V(-15.5f, 0, 78.6f), 2.4f, 2.4f);
        Solid("Red stone", V(-6.5f, 0, 80.2f), 2.4f, 2.4f);
        Solid("Red island", V(-7, 0, 87), 6, 6, T.deck);
        Solid("Blue stone", V(6.5f, 0, 80.2f), 2.4f, 2.4f);
        Solid("Blue island", V(7, 0, 87), 6, 6, T.deck);
        Solid("Yellow island", V(14.5f, 0, 69), 6, 6, T.deck);
        var redPlate = Plate("Red plate", V(-7, 0, 87), 2.4f, 2.4f, Red);
        var bluePlate = Plate("Blue plate", V(7, 0, 87), 2.4f, 2.4f, Blue);
        var yellowPlate = Plate("Yellow plate", V(14.5f, 0, 69), 2.4f, 2.4f, Yellow);
        var readerPlate = Plate("Reader plate", V(-16.6f, 0, 69.5f));
        redPlate.idleText = "RED"; bluePlate.idleText = "BLUE"; yellowPlate.idleText = "YELLOW";
        var lamps = Enumerable.Range(0, 5).Select(i => V(-12.75f, 2.6f, 73.5f - i * 2f)).ToArray();
        var signal = Sequence("Signal lock", V(4.6f, 0, 75.4f), new[] { redPlate, bluePlate, yellowPlate }, 5, 6f, lamps);
        // Four people: one on the reader's plate in front of the lamps (they are dark until then), and one
        // standing by each colour. Nobody can run between the plates, and nobody can read the code and leave.
        signal.reader = readerPlate; signal.mannedRadius = 4.3f;
        Deck("Room 4 deck", V(0, 0, 102), 16, 14);
        Bridge("Signal bridge", new CoopDevice[] { signal }, LineZ(0, 0, 77, 95, 6, 3));
        PointLight(scenery, V(0, 6, 69), new Color(0.5f, 0.9f, 1f), 26, 2.2f);
        PointLight(scenery, V(-16.5f, 4, 69.5f), new Color(0.6f, 0.9f, 1f), 12, 1.6f);
        PointLight(scenery, V(0, 5, 87), new Color(0.6f, 0.8f, 1f), 20, 1.6f);

        // ---------- Room 4: the Chain
        Check("Checkpoint 3", V(0, 0, 102), 16, 14);
        var chain1 = Crank("Chain crank 1", V(-4, 0, 107));
        Solid("Chain island 1", V(0, 0, 124), 6, 6, T.deck);
        var chain2 = Crank("Chain crank 2", V(-2.1f, 0, 125.6f));
        Solid("Chain island 2", V(0, 0, 142), 6, 6, T.deck);
        var chain3 = Crank("Chain crank 3", V(-2.1f, 0, 143.6f));
        Deck("Final deck", V(0, 0, 165), 16, 16);
        var master = Plate("Master plate", V(5, 0, 160.5f));
        master.idleText = "MASTER PLATE";
        Bridge("Chain bridge 1", new CoopDevice[] { chain1, master }, LineZ(0, 0, 109, 121, 4, 3));
        Bridge("Chain bridge 2", new CoopDevice[] { chain2, master }, LineZ(0, 0, 127, 139, 4, 3));
        Bridge("Chain bridge 3", new CoopDevice[] { chain3, master }, LineZ(0, 0, 145, 157, 4, 3));
        PointLight(scenery, V(0, 6, 102), new Color(0.5f, 0.9f, 1f), 24, 2.2f);
        PointLight(scenery, V(0, 5, 133), new Color(0.5f, 0.9f, 1f), 22, 1.8f);
        PointLight(scenery, V(0, 6, 165), new Color(0.5f, 0.9f, 1f), 26, 2.2f);
        Finish(V(0, 0, 167.5f), 172.2f);

        // ---------- Scenery: the vault itself. No colliders: nobody can reach the walls.
        Deco("Vault wall left", V(-36, 2, 82), V(2, 44, 220), T.wall);
        Deco("Vault wall right", V(36, 2, 82), V(2, 44, 220), T.wall);
        Deco("Vault wall back", V(0, 2, -27), V(74, 44, 2), T.wall);
        Deco("Vault wall front", V(0, 2, 191), V(74, 44, 2), T.wall);
        Deco("Vault ceiling", V(0, 24, 82), V(74, 2, 220), T.wall);
        Deco("Vault floor", V(0, -20, 82), V(74, 2, 220), T.wall);
        for (int i = 0; i < 12; i++)
        {
            float z = -18f + i * 18f;
            foreach (float x in new[] { -34.6f, 34.6f })
            {
                Deco("Rib", V(x, 2, z), V(1.2f, 44, 2.2f), T.gate);
                Deco("Rib strip", V(x - Mathf.Sign(x) * 0.65f, 2, z), V(0.12f, 40, 0.5f), T.extra);
            }
            Deco("Ceiling rib", V(0, 22.6f, z), V(70, 1.2f, 2.2f), T.gate);
        }
        foreach (float z in new[] { 31f, 61f, 95f })
        {
            Deco("Arch post", V(-24, 1, z), V(1.4f, 42, 1.4f), T.gate);
            Deco("Arch post", V(24, 1, z), V(1.4f, 42, 1.4f), T.gate);
            Deco("Arch beam", V(0, 11, z), V(49.4f, 1.2f, 1.4f), T.gate);
            Deco("Arch strip", V(0, 10.3f, z), V(46, 0.12f, 0.6f), T.extra);
        }
        var random = new System.Random(5);
        for (int i = 0; i < 30; i++)
        {
            float side = i % 2 == 0 ? -1 : 1;
            float x = side * (22f + (float)random.NextDouble() * 11f), z = -20f + (float)random.NextDouble() * 205f;
            float top = -16f + (float)random.NextDouble() * 12f, w = 2f + (float)random.NextDouble() * 3f;
            Deco("Vault block", V(x, (top - 20f) / 2f, z), V(w, top + 20f, w), T.block);
            if (i % 3 == 0) Deco("Block light", V(x, top + 0.1f, z), V(w * 0.5f, 0.2f, w * 0.5f), T.extra);
        }

        End(Level3Path);
    }

    // ================================================================== LEVEL 4: THE FOUNDRY (puzzle, 4+)
    // Two pairs open each other's bridges, the team runs three cubes back to the gate, and two people on the
    // galleries hold the floor up for two people below them.
    public static void BuildLevel4()
    {
        var t = new Theme { name = "Foundry" };
        t.deck = Mat(t, "Deck", new Color(0.30f, 0.27f, 0.26f));
        t.block = Mat(t, "Block", new Color(0.36f, 0.30f, 0.27f));
        t.under = Mat(t, "Underside", new Color(0.13f, 0.11f, 0.11f));
        t.trim = Mat(t, "Trim", new Color(1f, 0.6f, 0.12f), 1.4f);
        t.dark = Mat(t, "DarkMetal", new Color(0.14f, 0.13f, 0.15f), 0, 0.5f);
        t.glow = Mat(t, "DeviceGlow", new Color(0.2f, 0.75f, 1f), 1.6f);
        t.plank = Mat(t, "BridgePlank", new Color(0.55f, 0.88f, 1f), 0.8f);
        t.warning = Mat(t, "BridgeWarning", new Color(1f, 0.25f, 0.15f), 2f);
        t.gate = Mat(t, "Gate", new Color(0.24f, 0.2f, 0.2f), 0, 0.6f);
        t.finish = Mat(t, "Finish", new Color(0.12f, 0.95f, 0.4f), 1.4f);
        t.mover = Mat(t, "MovingPlatform", new Color(0.55f, 0.45f, 0.72f));
        t.pedestal = Mat(t, "Pedestal", new Color(0.3f, 0.28f, 0.3f));
        t.wall = Mat(t, "FoundryWall", new Color(0.12f, 0.10f, 0.10f));
        t.extra = Mat(t, "Lava", new Color(1f, 0.42f, 0.1f), 1.8f);
        t.glass = Glass(t, "Glass", new Color(0.6f, 0.85f, 1f, 0.22f));

        const float lavaY = -3f;
        Begin(Level4Path, "Level 4", t, lavaY - 3f);
        course.levelName = "LEVEL 4  •  THE FOUNDRY";
        course.lavaSurfaceY = lavaY; course.voidY = -40f;
        course.designedPlayers = 4;
        course.titleColor = new Color(1f, 0.6f, 0.2f);
        Atmosphere(new Color(0.22f, 0.11f, 0.08f), 40, 170, new Color(0.36f, 0.32f, 0.36f), new Color(0.42f, 0.25f, 0.17f), new Color(0.55f, 0.2f, 0.06f));
        Sky(new Color(0.5f, 0.3f, 0.25f), new Color(0.22f, 0.08f, 0.04f), 0.45f);
        Sun(new Vector3(58, 25, 0), new Color(1f, 0.82f, 0.68f), 0.85f);

        // ---------- Start + part 1: Crosswires
        Deck("Start deck", V(0, 0, 2), 30, 14);
        Check("Checkpoint 0 (start)", V(0, 0, 2), 30, 14, -1);
        Spawns(V(0, 0, -1.5f));
        Solid("Left platform", V(-11.5f, 0, 26), 9, 10, T.deck);
        Solid("Right platform", V(11.5f, 0, 26), 9, 10, T.deck);
        Deck("Hub", V(0, 0, 51), 34, 16);
        var left1 = Plate("Left plate 1", V(-13.2f, 0, 5.5f));
        var right2 = Plate("Right plate 2", V(14, 0, 26));
        var left3a = Plate("Left plate 3a", V(-14, 0, 23.6f));
        var left3b = Plate("Left plate 3b", V(-14, 0, 28.4f));
        var right4a = Plate("Right plate 4a", V(14.5f, 0, 45.5f));
        var right4b = Plate("Right plate 4b", V(14.5f, 0, 49.5f));
        Bridge("Right bridge 1", new CoopDevice[] { left1 }, LineZ(10, 0, 9, 21, 4, 3));
        Bridge("Left bridge 1", new CoopDevice[] { right2 }, LineZ(-10, 0, 9, 21, 4, 3));
        Bridge("Right bridge 2", new CoopDevice[] { left3a, left3b }, LineZ(10, 0, 31, 43, 4, 3), 2);
        Bridge("Left bridge 2", new CoopDevice[] { right4a, right4b }, LineZ(-10, 0, 31, 43, 4, 3), 2);

        // ---------- Checkpoint 1 + part 2: Courier (three cubes for the gate)
        Check("Checkpoint 1", V(0, 0, 49), 34, 12, 49.2f);
        Gate(0, 58.5f, 21f);   // wide walls: too far to jump around their ends
        Socket("Socket red", V(-4.5f, 0, 56.3f), 1);
        Socket("Socket yellow", V(0, 0, 55.7f), 4);
        Socket("Socket blue", V(4.5f, 0, 56.3f), 2);

        // The islands are 12 m out: a sprinting jump covers about 8.
        Solid("Red island", V(-33, 0, 51), 8, 8, T.deck);
        var redCrank = Crank("Red crank", V(-14.8f, 0, 53.8f));
        var redReturn = Plate("Red return plate", V(-31.2f, 0, 48.9f));
        redReturn.idleText = "RETURN";
        var lift = Plate("Lift plate", V(-34.6f, 0, 48.9f));
        lift.idleText = "YELLOW STAIRS";
        Bridge("Red bridge", new CoopDevice[] { redCrank, redReturn }, LineX(51, 0, -17, -29, 4, 3), 1, true);
        Pickup("Redcube", V(-33, 0.31f, 53.4f));
        PointLight(scenery, V(-33, 3, 51), Red, 12, 2f);

        Solid("Yellow perch", V(-3.5f, 3.6f, 46), 3, 3);
        Bridge("Yellow stairs", new CoopDevice[] { lift }, LineX(46, 0, 1, -2, 3, 2.4f, 3.6f));
        Pickup("Yellowcube", V(-3.5f, 3.91f, 46));

        Solid("Blue island", V(33, 0, 51), 8, 8, T.deck);
        var blue1 = Plate("Blue plate 1", V(-8, 0, 50.5f));
        var blue2 = Plate("Blue plate 2", V(1, 0, 52));
        var blue3 = Plate("Blue plate 3", V(10, 0, 54.5f));
        var blueReturn = Plate("Blue return plate", V(31.2f, 0, 48.9f));
        blue1.idleText = blue2.idleText = blue3.idleText = "BLUE BRIDGE";
        blueReturn.idleText = "RETURN";
        Bridge("Blue bridge", new CoopDevice[] { blue1, blue2, blue3, blueReturn }, LineX(51, 0, 17, 29, 4, 3), 3, true);
        Pickup("Bluecube", V(34, 0.31f, 53.2f));
        PointLight(scenery, V(33, 3, 51), Blue, 12, 2f);

        // ---------- Checkpoint 2 + part 3: Escort
        Deck("Escort deck", V(0, 0, 65), 24, 12);
        Check("Checkpoint 2", V(0, 0, 65.5f), 24, 9, 62.5f);
        foreach (float x in new[] { -9f, 9f })
        {
            for (int step = 1; step <= 3; step++)
                Box("Gallery step " + step, geo, V(x, 0.45f * step, 59 + step * 2), V(4, 0.9f * step, 2), T.block);
            Box("Gallery", geo, V(x, 3.3f, 95), V(4, 0.6f, 58), T.deck);
            float inner = x - Mathf.Sign(x) * 1.9f, outer = x + Mathf.Sign(x) * 1.5f;
            Box("Gallery glass", geo, V(inner, 4.9f, 96), V(0.2f, 2.6f, 56), T.glass);
            Box("Gallery end glass", geo, V((inner + outer + Mathf.Sign(x) * 5f) / 2f, 5.6f, 124.15f), V(Mathf.Abs(outer - inner) + 5.2f, 4f, 0.3f), T.glass);
            for (int i = 0; i < 7; i++)
                Deco("Gallery support", V(x, (3 + lavaY - 3) / 2f, 72 + i * 8f), V(1.2f, 3 - (lavaY - 3), 1.2f), T.dark);
        }
        // Every stretch of floor is 12 m: a sprinting jump covers about 8.
        Solid("Rest post 1", V(0, 0, 84.5f), 3, 3);
        Solid("Rest post 2", V(0, 0, 99.5f), 3, 3);
        Solid("Rest post 3", V(0, 0, 114.5f), 3, 3);
        Deck("Final deck", V(0, 0, 136), 12, 16);
        // The two who walked hold the floors up for the two on the galleries. It is one plate for two people,
        // listed twice so that it counts for two: one walker and one gallery plate must not be enough.
        var far = Plate("Far plate", V(0, 0, 130.6f), 4.4f, 2.4f);
        far.requiredBodies = 2;
        float[] plateZ = { 77f, 92f, 107f, 121.5f };
        float[] from = { 71, 86, 101, 116 }, to = { 83, 98, 113, 128 };
        for (int i = 0; i < 4; i++)
        {
            var leftPlate = Plate("Gallery plate L" + (i + 1), V(-9, 3.6f, plateZ[i]));
            var rightPlate = Plate("Gallery plate R" + (i + 1), V(9, 3.6f, plateZ[i]));
            leftPlate.lingerSeconds = rightPlate.lingerSeconds = 2.5f;
            leftPlate.idleText = rightPlate.idleText = "FLOOR " + (i + 1);
            Bridge("Escort floor " + (i + 1), new CoopDevice[] { leftPlate, rightPlate, far, far }, LineZ(0, 0, from[i], to[i], 4, 3), 2);
        }
        Finish(V(0, 0, 139), 143.2f);

        // ---------- Scenery: the furnace hall
        var lavaGo = Deco("Lava", V(0, lavaY - 1, 62), V(190, 2, 250), T.extra);
        GameObjectUtility.SetStaticEditorFlags(lavaGo, 0);   // its material scrolls, so no static batching
        lavaGo.AddComponent<LavaSurface>();
        Deco("Hall wall left", V(-62, 12, 62), V(6, 44, 250), T.wall);
        Deco("Hall wall right", V(62, 12, 62), V(6, 44, 250), T.wall);
        Deco("Hall wall back", V(0, 12, -34), V(130, 44, 6), T.wall);
        Deco("Hall wall front", V(0, 12, 158), V(130, 44, 6), T.wall);
        var random = new System.Random(31);
        for (int i = 0; i < 34; i++)
        {
            float side = i % 2 == 0 ? -1 : 1;
            float x = side * (40f + (float)random.NextDouble() * 18f), z = -26f + (float)random.NextDouble() * 178f;
            float top = 2f + (float)random.NextDouble() * 24f, w = 2.5f + (float)random.NextDouble() * 4f;
            Deco("Chimney", V(x, (top + lavaY - 3) / 2f, z), V(w, top - (lavaY - 3), w), i % 3 == 0 ? T.block : T.wall);
            if (i % 3 == 0) Deco("Chimney glow", V(x, top + 0.15f, z), V(w * 0.6f, 0.3f, w * 0.6f), T.extra);
        }
        for (int i = 0; i < 7; i++)
        {
            float z = -10f + i * 24f;
            Deco("Girder", V(0, 20f, z), V(118, 1.4f, 1.4f), T.dark);
            Deco("Girder lamp", V(i % 2 == 0 ? -20 : 20, 19f, z), V(1.6f, 0.4f, 1.6f), T.trim);
        }
        foreach (float x in new[] { -24f, 24f })
        {
            var pipe = Prim(PrimitiveType.Cylinder, scenery, V(x, 15, 62), V(2.4f, 110, 2.4f), T.dark, false);
            pipe.name = "Pipe"; pipe.transform.rotation = Quaternion.Euler(90, 0, 0);
        }
        for (int i = 0; i < 7; i++)
            PointLight(scenery, V(i % 2 == 0 ? -20 : 20, lavaY + 2.5f, -4 + i * 24), new Color(1f, 0.42f, 0.1f), 30f, 3f);

        End(Level4Path);
    }
}
