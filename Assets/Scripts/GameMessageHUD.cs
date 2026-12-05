// Game announcements ("One of you is possessed"). They are one line of the HUD's top column (GameHud).
public static class GameMessageHUD
{
    // style: 0 = info, 1 = warning, 2 = death
    public static void Show(string text, float seconds, byte style = 0) => GameHud.Announce(text, seconds, style);
}
