// Why a player died. The level sends it along with the death so every screen can show the right effect.
public static class PlayerDeaths
{
    // Lava = touched the lava. Fall = fell off the level. Other = anything else.
    public enum Cause : byte { Lava, Fall, Other }
}
