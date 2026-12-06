using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

// Which key (or mouse button) does what. Changed in Settings > Keys and kept on this computer.
// Everything that reads a gameplay key asks here, so a changed key works everywhere at once, and so do the
// prompts that name it ("E", "Hold E", "Right click").
//
// Not changeable: the mouse looks around, 1-5 and the wheel pick a hotbar slot, Esc opens the menu.
public static class GameKeys
{
    // Everything a key can be set for.
    public enum Action { Forward, Back, Left, Right, Jump, Sprint, FlyDown, Use, Shove, UseItem, Drop, Inventory, Command, Accuse }
    public const int Count = 14;

    private const string Prefix = "Takeover.Settings.Key.";
    // A binding is one number: a keyboard Key, or MouseBase + a mouse button (0 left, 1 right, 2 middle, 3 back, 4 forward).
    private const int MouseBase = 1000, MouseButtons = 5;
    private const int ImeDummyKey = 111;        // Key.IMESelected: listed with the keys, but not a key

    private static readonly string[] Labels =
    {
        "Move forward", "Move back", "Move left", "Move right", "Jump  •  ghost: fly up", "Sprint", "Ghost: fly down",
        "Pick up  •  cranks  •  switches", "Shove", "Use the item you're holding", "Drop the item you're holding", "Inventory",
        "Bots: follow  •  wait  •  send",
        "Accuse who you look at of being possessed",
    };
    private static readonly int[] Defaults =
    {
        (int)Key.W, (int)Key.S, (int)Key.A, (int)Key.D, (int)Key.Space, (int)Key.LeftShift, (int)Key.LeftCtrl,
        (int)Key.E, MouseBase, MouseBase + 1, (int)Key.G, (int)Key.Tab, (int)Key.Q, (int)Key.V,
    };
    // Keys that already do something that can't be moved: the menu, the hotbar slots, and the host's test keys.
    private static readonly Key[] Kept =
    {
        Key.Escape, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.P, Key.O, Key.K, Key.F3,
    };

    private static int[] codes;
    private static int captureFrame = -1;
    private static bool capturing;

    // Raised when a key is changed, so prompts that are already on screen can be rewritten.
    public static event System.Action Changed;

    // Starts fresh when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { codes = null; capturing = false; captureFrame = -1; Changed = null; }

    // Reads the saved keys the first time they are needed. Anything not saved gets its default.
    private static void Load()
    {
        if (codes != null) return;
        codes = new int[Count];
        for (int i = 0; i < Count; i++)
        {
            int code = PlayerPrefs.GetInt(Prefix + (Action)i, Defaults[i]);
            codes[i] = Valid(code) ? code : Defaults[i];
        }
        // Two actions on one key can only come from a damaged save. Start again rather than guess.
        for (int i = 0; i < Count; i++)
            for (int j = i + 1; j < Count; j++)
                if (codes[i] == codes[j]) { System.Array.Copy(Defaults, codes, Count); return; }
    }

    // Can this key or mouse button be used for an action? (Some keys, like Escape, are kept for the game.)
    private static bool Valid(int code)
    {
        if (code >= MouseBase) return code < MouseBase + MouseButtons;
        if (code <= (int)Key.None || code == ImeDummyKey || !System.Enum.IsDefined(typeof(Key), code)) return false;
        return System.Array.IndexOf(Kept, (Key)code) < 0;
    }

    // ---------------- reading ----------------
    private static ButtonControl Control(int code)
    {
        if (code >= MouseBase)
        {
            var mouse = Mouse.current;
            if (mouse == null) return null;
            switch (code - MouseBase)
            {
                case 0: return mouse.leftButton;
                case 1: return mouse.rightButton;
                case 2: return mouse.middleButton;
                case 3: return mouse.backButton;
                case 4: return mouse.forwardButton;
            }
            return null;
        }
        var keyboard = Keyboard.current;
        if (keyboard == null) return null;
        var keys = keyboard.allKeys;
        int index = code - 1;
        return index >= 0 && index < keys.Count ? keys[index] : null;
    }

    // Is the key for this action down right now?
    public static bool Held(Action action)
    {
        Load();
        var control = Control(codes[(int)action]);
        return control != null && control.isPressed;
    }

    // Was the key for this action pressed this frame?
    public static bool Pressed(Action action)
    {
        Load();
        var control = Control(codes[(int)action]);
        return control != null && control.wasPressedThisFrame;
    }

    // Is this action on a mouse button? (A click can't also be what closes a window you click in.)
    public static bool OnMouse(Action action) { Load(); return codes[(int)action] >= MouseBase; }

    // What the four movement keys add up to: x = left/right, y = back/forward, never longer than 1.
    public static Vector2 Move
    {
        get
        {
            var move = new Vector2(
                (Held(Action.Right) ? 1f : 0f) - (Held(Action.Left) ? 1f : 0f),
                (Held(Action.Forward) ? 1f : 0f) - (Held(Action.Back) ? 1f : 0f));
            return move.sqrMagnitude > 1f ? move.normalized : move;
        }
    }

    // ---------------- names ----------------
    public static string Label(Action action) => Labels[(int)action];
    // The name of the key set for an action, as shown on screen.
    public static string Name(Action action) { Load(); return NameOf(codes[(int)action]); }

    // The four movement keys as one word: "WASD" when they are single letters, otherwise "W / A / S / D" style.
    public static string MoveName
    {
        get
        {
            string f = Name(Action.Forward), l = Name(Action.Left), b = Name(Action.Back), r = Name(Action.Right);
            return f.Length == 1 && l.Length == 1 && b.Length == 1 && r.Length == 1 ? f + l + b + r : f + " / " + l + " / " + b + " / " + r;
        }
    }

    // A readable name for a key or mouse button.
    private static string NameOf(int code)
    {
        if (code >= MouseBase)
        {
            switch (code - MouseBase)
            {
                case 0: return "Left click";
                case 1: return "Right click";
                case 2: return "Middle click";
                case 3: return "Mouse 4";
                default: return "Mouse 5";
            }
        }
        var key = (Key)code;
        switch (key)
        {
            case Key.Space: return "Space";
            case Key.LeftShift: return "Shift";
            case Key.RightShift: return "Right Shift";
            case Key.LeftCtrl: return "Ctrl";
            case Key.RightCtrl: return "Right Ctrl";
            case Key.LeftAlt: return "Alt";
            case Key.RightAlt: return "Right Alt";
            case Key.Enter: return "Enter";
            case Key.Tab: return "Tab";
            case Key.Backspace: return "Backspace";
            case Key.CapsLock: return "Caps Lock";
            case Key.UpArrow: return "Up arrow";
            case Key.DownArrow: return "Down arrow";
            case Key.LeftArrow: return "Left arrow";
            case Key.RightArrow: return "Right arrow";
        }
        // Letters and symbols are named as they are printed on this keyboard (AZERTY, QWERTZ...).
        var control = Control(code);
        string shown = control != null ? control.displayName : "";
        if (!string.IsNullOrEmpty(shown) && shown.Length <= 2) return shown.ToUpperInvariant();
        string name = key.ToString();
        if (name.StartsWith("Digit")) return name.Substring(5);
        if (name.StartsWith("Numpad")) return "Num " + name.Substring(6);
        return name;
    }

    // ---------------- changing ----------------
    // True while Settings is waiting for a key, and for the rest of the frame it stops in, so that the Esc that
    // cancels it doesn't also close the menu.
    public static bool Capturing => capturing || captureFrame == Time.frameCount;
    // The settings page starts waiting for a new key. Game actions stop reacting meanwhile.
    public static void BeginCapture() { capturing = true; captureFrame = Time.frameCount; }
    // The settings page stops waiting for a key.
    public static void EndCapture() { if (capturing) { capturing = false; captureFrame = Time.frameCount; } }

    // The key or mouse button that went down this frame, if any. Esc is reported as `cancelled` instead.
    public static bool TryCapture(out int code, out bool cancelled)
    {
        code = 0; cancelled = false;
        var keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.escapeKey.wasPressedThisFrame) { cancelled = true; return true; }
            foreach (var key in keyboard.allKeys)
                if (key != null && key.wasPressedThisFrame && key.keyCode != Key.None && (int)key.keyCode != ImeDummyKey)
                { code = (int)key.keyCode; return true; }
        }
        for (int button = 0; button < MouseButtons; button++)
        {
            var control = Control(MouseBase + button);
            if (control != null && control.wasPressedThisFrame) { code = MouseBase + button; return true; }
        }
        return false;
    }

    // Give `action` a new key. False when that key can't be used (the menu, the hotbar and the test keys keep theirs).
    // If another action already had the key, the two trade places, so nothing is ever left without one.
    public static bool Set(Action action, int code)
    {
        Load();
        if (!Valid(code)) return false;
        int index = (int)action, old = codes[index];
        if (old == code) return true;
        for (int i = 0; i < Count; i++)
            if (i != index && codes[i] == code) { codes[i] = old; PlayerPrefs.SetInt(Prefix + (Action)i, old); }
        codes[index] = code;
        PlayerPrefs.SetInt(Prefix + action, code);
        PlayerPrefs.Save();
        Changed?.Invoke();
        return true;
    }

    public static bool IsDefault
    {
        get
        {
            Load();
            for (int i = 0; i < Count; i++) if (codes[i] != Defaults[i]) return false;
            return true;
        }
    }

    // Puts every key back to its default.
    public static void ResetAll()
    {
        Load();
        System.Array.Copy(Defaults, codes, Count);
        for (int i = 0; i < Count; i++) PlayerPrefs.DeleteKey(Prefix + (Action)i);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }
}
