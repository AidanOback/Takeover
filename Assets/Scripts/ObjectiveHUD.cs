// The current objective, shown in the card at the top of the HUD (GameHud) until it changes.
// A first line followed by a line break becomes the card's heading. An empty string hides it.
public static class ObjectiveHUD
{
    public static void Clear() => GameHud.ClearCard(GameHud.ObjectiveCard);

    // Shows what to do next. The first line is the title, the rest is the detail. Empty text hides it.
    public static void Set(string text)
    {
        if (string.IsNullOrEmpty(text)) { Clear(); return; }
        int split = text.IndexOf('\n');
        if (split > 0) GameHud.SetCard(GameHud.ObjectiveCard, text.Substring(0, split), text.Substring(split + 1).Trim());
        else GameHud.SetCard(GameHud.ObjectiveCard, "", text);
    }
}
