using UnityEngine;

// This player's username. It is typed once on the title screen (or in Settings), kept on this computer, and
// shown over the player's head and as the name of the lobby they host. Nobody has to type one: the first
// time the game runs it makes one up.
public static class PlayerProfile
{
    private const string Key = "Takeover.Username";
    public const int MaxLength = 16;
    private static string cached;

    public static event System.Action Changed;

    // Starts fresh when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { cached = null; Changed = null; }

    public static string Name
    {
        get
        {
            if (cached != null) return cached;
            // Testing several copies on one computer: "-takeover-name Someone" (not saved).
            string[] args = System.Environment.GetCommandLineArgs();
            int index = System.Array.IndexOf(args, "-takeover-name");
            if (index >= 0 && index + 1 < args.Length && Clean(args[index + 1]) != "") return cached = Clean(args[index + 1]);
            cached = Clean(PlayerPrefs.GetString(Key, ""));
            if (cached != "") return cached;
            cached = RandomName();
            // A copy with no window (automated tests) keeps its made-up name to itself.
            if (!Application.isBatchMode) { PlayerPrefs.SetString(Key, cached); PlayerPrefs.Save(); }
            return cached;
        }
        set
        {
            string cleaned = Clean(value);
            if (cleaned == "" || cleaned == cached) return;
            cached = cleaned;
            PlayerPrefs.SetString(Key, cached);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }
    }

    // Letters, digits, spaces and a few symbols; no rich-text tags; at most MaxLength characters.
    public static string Clean(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var text = new System.Text.StringBuilder(MaxLength);
        bool lastSpace = true;
        foreach (char c in raw)
        {
            if (text.Length >= MaxLength) break;
            bool ok = char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' || c == '\'' || c == '!';
            if (c == ' ' && !lastSpace) { text.Append(' '); lastSpace = true; }
            else if (ok) { text.Append(c); lastSpace = false; }
        }
        return text.ToString().Trim();
    }

    private static readonly string[] First =
    {
        "Glitchy", "Rusty", "Sparky", "Wobbly", "Sleepy", "Jumpy", "Static", "Dizzy", "Sneaky", "Lucky",
        "Fuzzy", "Turbo", "Cosmic", "Clumsy", "Silent", "Shiny", "Grumpy", "Nimble", "Frosty", "Pixel"
    };
    private static readonly string[] Second =
    {
        "Toaster", "Antenna", "Monitor", "Circuit", "Gadget", "Widget", "Robot", "Socket", "Sprocket", "Battery",
        "Modem", "Router", "Fuse", "Cable", "Pager", "Dial", "Switch", "Bolt", "Gear", "Spark"
    };

    // Makes up a name for a new player, like two short words and a number.
    public static string RandomName()
    {
        var random = new System.Random(unchecked(System.Environment.TickCount * 31 + System.Diagnostics.Process.GetCurrentProcess().Id));
        string name = First[random.Next(First.Length)] + Second[random.Next(Second.Length)];
        string number = random.Next(10, 100).ToString();
        return name.Length + number.Length <= MaxLength ? name + number : name;
    }
}
