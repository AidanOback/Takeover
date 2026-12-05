# Names, finding games, menus and the HUD

## Usernames

`PlayerProfile` (`Assets/Scripts/GameFlow/PlayerProfile.cs`) holds the player's name. It is typed on the title screen ("PLAYING AS") or in Settings → Character, saved on that computer (PlayerPrefs), and a random one is made up the first time ("TurboWidget53"). Names are 16 characters at most.

The name is sent with the player (`PlayerNameplate.Username`), shown over their head, and used wherever the game names someone ("Aidan fell", "Aidan was knocked free").

## Finding a game: "Aidan's lobby"

Nobody types an address any more.

- A host answers "who is hosting?" on UDP port 47777 with its name, player count, where it is ("In the lobby" or the level's name) and the game's port.
- **Join game** asks that question once a second on every network the computer is on and lists the answers as "<name>'s lobby", with a JOIN button each. A full game says FULL.
- The lobby's name is also shown top-left while you are in it.

It is `LanDiscovery` (`Assets/Scripts/GameFlow/LanDiscovery.cs`) and works wherever joining by address worked: the same Wi-Fi or wired network, or a virtual one (Hamachi, ZeroTier). The host's Windows Firewall has to allow the game, as before. "ENTER AN ADDRESS INSTEAD" on the join window is still there for networks that block broadcasts.

Playing over the internet without a VPN needs a relay service; this doesn't do that.

## Menus

Everything is built from code with `UiKit` (`Assets/Scripts/GameFlow/UiKit.cs`): one set of colours, a rounded panel, buttons, sliders, switches and choosers. Layouts are for 1280×720 and scale to any window without clipping.

| Screen | File | What is on it |
| --- | --- | --- |
| Title | `TitleScreen.cs` | Your face and name ("PLAYING AS", with RANDOM NAME and EDIT FACE), HOST GAME, JOIN GAME (the lobby list), SETTINGS, HOW TO PLAY, CREDITS, QUIT |
| Esc menu | `PauseMenu.cs` | RESUME, LEVELS (host: pick and start a level, from the lobby or mid-level, and the switch that fills empty places with bots), SETTINGS, BACK TO LOBBY (host), LEAVE GAME |
| Settings | `SettingsPanel.cs` | Opens from the title and from Esc. Tabs: CHARACTER (name, face), CONTROLS (sensitivity, invert, field of view, guide arrow), SOUND (volume, voice chat, microphone, noise suppression), PICTURE (fullscreen, resolution, quality, v-sync), KEYS (click a key to change it; see "Keys" below). |
| Face editor | `FaceEditing.cs`, `FaceEditorSkin.cs` | EDIT FACE on the title screen and in Settings → Character opens it anywhere (not only at the lobby's station). In a game it edits your player's face. Before you are in one it edits the face saved on the computer (`PixelFace.CreateOffline`, a face with no player behind it), which your player then starts every game with. Done, the "use" key or Esc closes it. |

Settings are saved on the computer (`GameSettings`, PlayerPrefs) and applied when the game starts.

### Things that stay for the whole session

The Esc menu and the guide arrows are created once, when the game starts, and must survive every trip back to the title screen. Leaving a game deletes everything the game left behind, so anything like that is created with `GameSession.KeepForever(object)` instead of Unity's `DontDestroyOnLoad`. (Before this, going back to the main menu deleted the Esc menu, and Esc did nothing in the next game.)

## Keys

`GameKeys` (`Assets/Scripts/GameFlow/GameKeys.cs`) is the one place that knows which key does what. Every script that reads a gameplay key asks it (`GameKeys.Held`, `GameKeys.Pressed`, `GameKeys.Move`), and every prompt that names a key asks it for the name (`GameKeys.Name`), so a changed key works everywhere at once: the body, the ghost, "Hold E" under the crosshair, the sign over a crank, and the HOW TO PLAY page.

| Action | Default |
| --- | --- |
| Move forward / back / left / right (the ghost flies with the same four) | W / S / A / D |
| Jump, and fly up as a ghost | Space |
| Sprint | Shift |
| Fly down as a ghost | Ctrl |
| Use: pick up, hold a crank, take a stone, press a ghost switch, the face station | E |
| Shove | Left click |
| Use the item you're holding | Right click |
| Drop the item you're holding | G |
| Inventory | Tab |
| Bots: look at one for follow / wait, look at a plate or crank to send one | Q |

Settings → Keys shows one button per action. Click it, then press a key or a mouse button (left, right, middle and the two side buttons count). Esc cancels. If another action already had that key the two trade places, so nothing is ever left without one. RESET KEYS puts them all back. The choices are saved on the computer (PlayerPrefs, `Takeover.Settings.Key.<action>`).

Not changeable: the mouse looks around, 1 to 5 and the wheel choose a hotbar slot, Esc opens the menu. Those keys, and the host's test keys (P, O, K, F3), can't be given to anything else.

To add an action: add it to `GameKeys.Action` (and raise `Count`), give it a label and a default in the two tables under it, and read it with `GameKeys.Pressed` or `GameKeys.Held`. The Keys tab lays out the first seven in the left column and the rest in the right (`KeyRowsLeft` in `SettingsPanel`).

## The HUD

`GameHud` (`Assets/Scripts/GameFlow/GameHud.cs`) is the only thing that draws on screen during play. Everything else hands it text:

- **Top centre** is one column: the objective card, announcements, notices, the finish count and the big level title. They are stacked by a layout group, so two lines can never land on top of each other, whatever the window's shape.
- **Top right**: checkpoints, clock, keys. **Top left**: whose lobby this is.
- **Centre**: a dot that grows and turns teal when a shove would land, and one hint line under it (the "use" key to pick up, use, edit your face). Only the most important hint shows.
- **Bottom**: the hotbar (`HotbarHUD`), with the inventory on Tab (or whichever key Inventory is set to).

`GameMessageHUD.Show`, `ObjectiveHUD.Set`, `LevelHUD` and the lobby all go through it, so older code that calls those still works.
