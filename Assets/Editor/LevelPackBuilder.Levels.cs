using System.Linq;
using UnityEditor;
using UnityEngine;

// The three levels after the tutorial. Heights are walkable tops; +Z is forward through every level.
// Layout rules the possessed-body AI needs: gaps a player must jump stay under ~3 m, steps up under ~1.2 m,
// beams at least 1.4 m wide, and no jump from one moving platform straight onto another. Plank stairs are
// 1 m per step and start and end on whole metres (its map is a 1 m grid: each step needs a point in its middle).
public static partial class LevelPackBuilder
{
    private static readonly Color Red = new Color(1f, 0.12f, 0.12f), Blue = new Color(0.1f, 0.35f, 1f), Yellow = new Color(1f, 0.8f, 0.05f);
    private static readonly Color Green = new Color(0.15f, 0.9f, 0.3f), Orange = new Color(1f, 0.45f, 0.08f), White = new Color(0.9f, 0.95f, 1f);

    // ================================================================== LEVEL 1: SKYLINE (parkour, 3+)
    // Built for three, so nobody can tell who is possessed by counting, but two can finish it: the stepping
    // stones want two plates held (a weight stone lies next to them and counts as one), the towers' plates raise
    // each other's steps, and two cubes wait at the end of two side routes. Its ghosts fly through rings.
    public static void BuildSkyline()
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

        Begin(SkylinePath, "Skyline", t);
        course.levelName = "LEVEL 1  •  SKYLINE";
        course.lavaSurfaceY = -12f; course.voidY = -5f;
        course.designedPlayers = 3;
        var ghost = course.GetComponent<GhostPuzzleManager>();
        ghost.allowSwitches = false; ghost.allowWisps = false; ghost.rings = 6;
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

        // ---------- Checkpoint 1 + section 2: the stepping stones
        // They exist while both plates on this side are held, or the crank on the far side (it counts for two).
        // Three players: two hold, one crosses and takes the crank. Two players: the weight stone holds a plate.
        Deck("Checkpoint 1 deck", V(0, 3, 62), 14, 12);
        Check("Checkpoint 1", V(0, 3, 62), 14, 12);
        var stonesLeft = Plate("Left plate", V(-4.6f, 3, 65.6f));
        var stonesRight = Plate("Right plate", V(4.6f, 3, 65.6f));
        Stone(V(0, 3, 63.2f));
        Deck("Landing deck", V(0, 4, 105), 24, 10);
        var crank1 = Crank("Crank 1", V(3.5f, 4, 101.5f));
        Bridge("Stepping stones", new CoopDevice[] { stonesLeft, stonesRight, crank1, crank1 }, Enumerable.Range(0, 8)
            .Select(i => (V(i % 2 == 0 ? -1.2f : 1.2f, 3f + 0.125f * (i + 1), 70.6f + 3.7f * i), V(2.2f, 0.5f, 2.2f))).ToArray(), 2);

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

        End(SkylinePath);
    }

    // ================================================================== LEVEL 2: THE VAULT (puzzle room, 4+)
    // One big room and no path through it. Three key fragments sit on three towers, and the vault door in the
    // north wall wants all three. A tower's stairs only exist while four plates are held (the lamps at the foot of
    // the stairs show which four), so four players need the weight stone as a fifth pair of feet, and somebody has
    // to stay up on each tower they climb:
    //   Stairs I    RED + GREEN + YELLOW + ORANGE            -> key I, and the BLUE plate on top of tower I
    //   Stairs II   BLUE + GREEN + YELLOW + ORANGE           -> key II, and the WHITE plate on top of tower II
    //   Stairs III  BLUE + WHITE + RED + ORANGE, never GREEN -> key III
    // Nothing kills here except the furnace pit in the middle: stairs that vanish drop people onto the floor.
    // The possessed body's AI doesn't shove anyone in this level (aiMischiefOnly). It lets go of plates, stands on
    // GREEN while someone is on stairs III, and takes keys back out of the door. The pit is how the team gets rid of it.
    public static void BuildVault()
    {
        var t = new Theme { name = "Vault" };
        t.deck = Mat(t, "Deck", new Color(0.22f, 0.30f, 0.34f));
        t.block = Mat(t, "Block", new Color(0.30f, 0.40f, 0.46f));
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
        t.wall = Mat(t, "VaultWall", new Color(0.13f, 0.19f, 0.23f));
        t.extra = Mat(t, "WallStrip", new Color(0.1f, 0.7f, 0.75f), 1.2f);
        var furnace = Mat(t, "Furnace", new Color(1f, 0.42f, 0.1f), 1.8f);

        const float pitY = -4f, towerY = 4.2f, wallTop = 15f;
        Begin(VaultPath, "Vault", t, -8f);
        course.levelName = "LEVEL 2  •  THE VAULT";
        course.lavaSurfaceY = pitY; course.voidY = -40f;
        course.designedPlayers = 4;
        course.aiMischiefOnly = true;
        course.titleColor = new Color(0.3f, 1f, 0.9f);
        // Indoors: the ghost's rings, switches and wisps stay inside the room.
        var ghost = course.GetComponent<GhostPuzzleManager>();
        ghost.areaCenter = V(0, 7.5f, 22); ghost.areaSize = V(42, 13, 42);
        Atmosphere(new Color(0.04f, 0.09f, 0.11f), 55, 180, new Color(0.50f, 0.60f, 0.64f), new Color(0.40f, 0.48f, 0.52f), new Color(0.22f, 0.29f, 0.32f));
        Sky(new Color(0.05f, 0.12f, 0.14f), new Color(0.02f, 0.04f, 0.05f), 0.2f);
        Sun(new Vector3(72, 20, 0), new Color(0.7f, 0.88f, 0.95f), 0.85f);

        // ---------- The room: one floor with a furnace pit in the middle (x -3.5..3.5, z 18.5..25.5)
        Solid("Floor south", V(0, 0, 9.25f), 44, 18.5f, T.deck);
        Solid("Floor north", V(0, 0, 34.75f), 44, 18.5f, T.deck);
        Solid("Floor west", V(-12.75f, 0, 22), 18.5f, 7, T.deck);
        Solid("Floor east", V(12.75f, 0, 22), 18.5f, 7, T.deck);
        Solid("Vault floor", V(0, 0, 48.5f), 10, 9, T.deck);
        Check("Checkpoint 0 (start)", V(0, 0, 4.5f), 14, 8, 4);
        Spawns(V(0, 0, 5));
        // Walls and the lid are solid but belong to the scenery, so the AI's route map stays the floor and the towers.
        float wallMid = (wallTop - 1f) / 2f, wallHigh = wallTop + 1f;
        Box("Wall south", scenery, V(0, wallMid, -0.5f), V(46, wallHigh, 1), T.wall);
        Box("Wall west", scenery, V(-22.5f, wallMid, 22), V(1, wallHigh, 46), T.wall);
        Box("Wall east", scenery, V(22.5f, wallMid, 22), V(1, wallHigh, 46), T.wall);
        Box("Wall north left", scenery, V(-12.25f, wallMid, 44.5f), V(20.5f, wallHigh, 1), T.wall);
        Box("Wall north right", scenery, V(12.25f, wallMid, 44.5f), V(20.5f, wallHigh, 1), T.wall);
        Box("Wall over the door", scenery, V(0, (4.5f + wallTop) / 2f, 44.5f), V(4, wallTop - 4.5f, 1), T.wall);
        Box("Vault wall west", scenery, V(-5.5f, wallMid, 49), V(1, wallHigh, 8), T.wall);
        Box("Vault wall east", scenery, V(5.5f, wallMid, 49), V(1, wallHigh, 8), T.wall);
        Box("Vault wall back", scenery, V(0, wallMid, 53.5f), V(12, wallHigh, 1), T.wall);
        var lid = Box("Lid (invisible)", scenery, V(0, wallTop + 0.5f, 26.5f), V(46, 1, 55), T.wall);
        Object.DestroyImmediate(lid.GetComponent<MeshRenderer>());
        Object.DestroyImmediate(lid.GetComponent<MeshFilter>());

        // The furnace pit: the one place in here that kills, and where a possessed body can be thrown out.
        var lava = Deco("Furnace", V(0, pitY - 0.5f, 22), V(7, 1, 7), furnace);
        GameObjectUtility.SetStaticEditorFlags(lava, 0);
        lava.AddComponent<LavaSurface>();
        foreach (var (pos, size) in new[]
        {
            (V(0, 0.04f, 18.3f), V(7.8f, 0.08f, 0.4f)), (V(0, 0.04f, 25.7f), V(7.8f, 0.08f, 0.4f)),
            (V(-3.7f, 0.04f, 22), V(0.4f, 0.08f, 7f)), (V(3.7f, 0.04f, 22), V(0.4f, 0.08f, 7f)),
        })
            Deco("Pit edge", pos, size, T.warning);
        PointLight(scenery, V(0, -1.5f, 22), new Color(1f, 0.45f, 0.12f), 16, 3f);

        // ---------- Three towers, each with a key fragment on top
        Solid("Tower I", V(-16.5f, towerY, 9.5f), 5, 5, T.block);
        Solid("Tower II", V(16.5f, towerY, 9.5f), 5, 5, T.block);
        Solid("Tower III", V(0, towerY, 35), 4, 4, T.block);
        Key(1, V(-16.5f, towerY, 11.2f));
        Key(2, V(16.5f, towerY, 11.2f));
        Key(3, V(0, towerY, 35));
        Sign(signs, V(-16.5f, towerY + 3.4f, 9.5f), "I", 0.2f, new Color(0.6f, 1f, 0.95f), 60);
        Sign(signs, V(16.5f, towerY + 3.4f, 9.5f), "II", 0.2f, new Color(0.6f, 1f, 0.95f), 60);
        Sign(signs, V(0, towerY + 3.4f, 35), "III", 0.2f, new Color(0.6f, 1f, 0.95f), 60);

        // ---------- Six plates: four on the floor, one on top of tower I, one on top of tower II
        var red = Plate("Red plate", V(-10, 0, 34), 2.4f, 2.4f, Red);
        var green = Plate("Green plate", V(13, 0, 27.5f), 2.4f, 2.4f, Green);
        var yellow = Plate("Yellow plate", V(-13, 0, 22), 2.4f, 2.4f, Yellow);
        var orange = Plate("Orange plate", V(0, 0, 13), 2.4f, 2.4f, Orange);
        var blue = Plate("Blue plate", V(-17.4f, towerY, 8.6f), 2.2f, 2.2f, Blue);
        var white = Plate("White plate", V(17.4f, towerY, 8.6f), 2.2f, 2.2f, White);
        red.idleText = "RED"; green.idleText = "GREEN"; yellow.idleText = "YELLOW"; orange.idleText = "ORANGE";
        blue.idleText = "BLUE"; white.idleText = "WHITE";
        // The fifth pair of feet. It starts by the door everyone came in through.
        Stone(V(5, 0, 5.5f));

        // ---------- The stairs (plank steps, 0.5 m each: hop up them)
        var stairs1 = Bridge("Stairs I", new CoopDevice[] { red, green, yellow, orange }, LineX(9.5f, 0, -7f, -14f, 7, 2.6f, towerY), 4);
        var stairs2 = Bridge("Stairs II", new CoopDevice[] { blue, green, yellow, orange }, LineX(9.5f, 0, 7f, 14f, 7, 2.6f, towerY), 4);
        var stairs3 = Bridge("Stairs III", new CoopDevice[] { blue, white, red, orange }, LineX(35, 0, 9f, 2f, 7, 2.6f, towerY), 4);
        stairs3.blockers = new CoopDevice[] { green };
        Board("Lamps for stairs I", V(-5.4f, 0, 12.2f), true, stairs1);
        Board("Lamps for stairs II", V(5.4f, 0, 12.2f), true, stairs2);
        Board("Lamps for stairs III", V(10.6f, 0, 37.7f), true, stairs3);

        // ---------- The vault door and what is behind it
        course.vaultDoor = Box("Vault door", root, V(0, 2.25f, 44.5f), V(4, 4.5f, 0.8f), T.dark).transform;
        Deco("Door frame left", V(-2.2f, 2.4f, 43.95f), V(0.3f, 4.8f, 0.2f), T.trim);
        Deco("Door frame right", V(2.2f, 2.4f, 43.95f), V(0.3f, 4.8f, 0.2f), T.trim);
        Deco("Door frame top", V(0, 4.7f, 43.95f), V(4.7f, 0.3f, 0.2f), T.trim);
        string[] numerals = { "I", "II", "III" };
        for (int k = 0; k < 3; k++)
        {
            float x = -7f + k * 1.8f;
            Socket("Vault socket " + numerals[k], V(x, 0, 42.6f), (byte)(HotbarItems.KeyFragment1 + k), 1);
            Sign(signs, V(x, 2.3f, 42.6f), numerals[k], 0.11f, new Color(1f, 0.85f, 0.4f));
        }
        Finish(V(0, 0, 49.5f), 52.4f);

        // ---------- Light and trim. Nothing here has a collider.
        foreach (var (x, z) in new[] { (-13f, 9f), (13f, 9f), (-13f, 34f), (13f, 34f), (0f, 3f), (0f, 41f) })
        {
            Deco("Lamp cable", V(x, 12f, z), V(0.08f, 6f, 0.08f), T.dark);
            Deco("Lamp", V(x, 8.8f, z), V(1.2f, 0.4f, 1.2f), T.extra);
            PointLight(scenery, V(x, 8.2f, z), new Color(0.6f, 0.93f, 1f), 30, 3.2f);
        }
        for (int i = 0; i < 6; i++)
        {
            float z = 4f + i * 7.2f;
            foreach (float x in new[] { -21.85f, 21.85f })
            {
                Deco("Rib", V(x, wallMid, z), V(0.5f, wallHigh, 1.6f), T.gate);
                Deco("Rib strip", V(x - Mathf.Sign(x) * 0.28f, 6, z), V(0.08f, 11, 0.4f), T.extra);
            }
            Deco("Girder", V(0, 13.6f, z), V(44, 0.7f, 0.9f), T.gate);
        }
        for (int i = 0; i < 6; i++)
        {
            float x = -18f + i * 7.2f;
            Deco("Rib", V(x, wallMid, 0.15f), V(1.6f, wallHigh, 0.5f), T.gate);
            if (Mathf.Abs(x) > 4f) Deco("Rib", V(x, wallMid, 43.85f), V(1.6f, wallHigh, 0.5f), T.gate);
        }
        Deco("Floor line", V(0, 0.02f, 8.2f), V(14, 0.04f, 0.2f), T.trim);

        End(VaultPath);
    }

    // ================================================================== LEVEL 3: THE FOUNDRY (puzzle, 4+)
    // Two pairs open each other's bridges, the team runs three cubes back to the gate, and two people on the
    // galleries hold the floor up for two people below them.
    public static void BuildFoundry()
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
        Begin(FoundryPath, "Foundry", t, lavaY - 3f);
        course.levelName = "LEVEL 3  •  THE FOUNDRY";
        course.lavaSurfaceY = lavaY; course.voidY = -40f;
        course.designedPlayers = 4;
        course.botsWorkOnTheirOwnAfterGroup = 0;   // after the three cubes, bots help with the escort on their own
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

        End(FoundryPath);
    }
}
