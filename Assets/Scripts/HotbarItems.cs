using UnityEngine;

public static class HotbarItems
{
    public const int SlotCount = 5;
    public const byte Empty = 0;
    public const byte Feather = 6; // one-use clutch item (right-click): launches you up and slows your fall
    public static bool IsValid(byte item) => item >= 1 && item <= 6;
    public static bool IsCube(byte item) => item >= 1 && item <= 5;
    public static string Name(byte item) => item switch
    {
        1 => "Red cube", 2 => "Blue cube", 3 => "Green cube",
        4 => "Yellow cube", 5 => "Purple cube", 6 => "Feather", _ => "Empty"
    };
    public static Color Color(byte item) => item switch
    {
        1 => new Color(0.95f, 0.22f, 0.25f), 2 => new Color(0.18f, 0.52f, 1f),
        3 => new Color(0.24f, 0.85f, 0.45f), 4 => new Color(1f, 0.79f, 0.18f),
        5 => new Color(0.72f, 0.35f, 1f), 6 => new Color(0.82f, 0.96f, 1f), _ => new Color(0.22f, 0.25f, 0.3f)
    };
    public static int WrapSlot(int slot) => (slot % SlotCount + SlotCount) % SlotCount;
}
