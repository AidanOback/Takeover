using UnityEngine;

public static class HotbarItems
{
    public const int SlotCount = 5;
    public const byte Empty = 0;
    public const byte Feather = 6; // one-use clutch item (right-click): launches you up and slows your fall
    // Three key fragments open the summit vault. Lost on death (they return to where they were found).
    public const byte KeyFragment1 = 7, KeyFragment2 = 8, KeyFragment3 = 9;
    // Holds a pressure plate down instead of a person (right-click on a plate; E takes it back). Lost on death.
    public const byte WeightStone = 10;
    public const byte LastItem = 10;
    public static bool IsValid(byte item) => item >= 1 && item <= LastItem;
    public static bool IsCube(byte item) => item >= 1 && item <= 5;
    public static bool IsKeyFragment(byte item) => item >= KeyFragment1 && item <= KeyFragment3;
    // Dropped from the hotbar when the carrier dies.
    public static bool LostOnDeath(byte item) => IsKeyFragment(item) || item == WeightStone;
    public static string Name(byte item) => item switch
    {
        1 => "Red cube", 2 => "Blue cube", 3 => "Green cube",
        4 => "Yellow cube", 5 => "Purple cube", 6 => "Feather",
        7 => "Key fragment I", 8 => "Key fragment II", 9 => "Key fragment III", 10 => "Weight stone", _ => "Empty"
    };
    public static Color Color(byte item) => item switch
    {
        1 => new Color(0.95f, 0.22f, 0.25f), 2 => new Color(0.18f, 0.52f, 1f),
        3 => new Color(0.24f, 0.85f, 0.45f), 4 => new Color(1f, 0.79f, 0.18f),
        5 => new Color(0.72f, 0.35f, 1f), 6 => new Color(0.82f, 0.96f, 1f),
        7 => new Color(1f, 0.84f, 0.35f), 8 => new Color(1f, 0.66f, 0.2f), 9 => new Color(1f, 0.93f, 0.6f),
        10 => new Color(0.48f, 0.46f, 0.44f), _ => new Color(0.22f, 0.25f, 0.3f)
    };
    public static int WrapSlot(int slot) => (slot % SlotCount + SlotCount) % SlotCount;
}
