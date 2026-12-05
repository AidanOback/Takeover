# Game flow, Level 1, items and ghost puzzles (Derek's part)

> Since this was written: the Caldera is no longer in the line-up (the levels are Skyline, The Vault and The Foundry, see `LobbyAndLevels.md`), joining is by lobby name instead of IP, and the HUD and menus were rebuilt (`MenusAndNames.md`). Key fragments, weight stones and the ghost puzzles described here are used by the new levels.

## First-time setup (once, in the Unity Editor)

1. Let Unity finish compiling the new scripts.
2. Run **Takeover → Derek → Build everything (title + Level 1)**.
   This creates `Assets/Scenes/Title.unity`, rebuilds `Level1.unity`, creates the Feather item prefab, adds
   `PlayerGameplay` to the Player prefab, and sets the build order to **Title, SampleScene, Level1**.
3. Open `Title.unity` and press Play.

Rerun the menu item whenever you want to regenerate the level (it replaces what it built before; the Ground Items cubes and spawn points are kept and moved).
**Rebuild Level 1 only** and **Rebuild title scene only** are there too. Hand edits inside `Level 1 Course` are lost on rebuild, so tweak the numbers in `Assets/Editor/DerekContentBuilder.cs` instead.

## Flow

Title → **Host** (loads the tutorial/lobby and starts hosting) or **Join** (type the host's IP; the host sees it in the top-left corner while in the lobby) → tutorial → Level 1 → win or game-over screen → host picks **Play again** (reloads Level 1) or anyone picks **Main menu**.
Esc → **Leave game (main menu)** works at any time. If the host quits, clients go back to the title with a message.
The old Host/Join test buttons only appear when you press Play directly in SampleScene (handy for testing), never after starting from the title.

For two computers: same Wi-Fi/LAN (or a VPN like ZeroTier/Hamachi), allow the game through Windows Firewall on the host, port 7777.

## Level 1 "The Caldera"

| Section | What happens |
| --- | --- |
| Start deck | Five cubes. Red, blue and yellow are needed at the gate. |
| Lava hop | Pillars and a sliding platform over lava. |
| Checkpoint 1 → Hold the bridge | **Crank 1** (hold E) raises Bridge 1. On the far side, **Plate 1** also holds it up so the cranker can cross. |
| Cube gate (Checkpoint 2) | Two hops plus a sliding platform, then three sockets. Right-click with the matching cube selected. All three filled = gate opens. Four Feathers behind the gate. |
| Sky climb | 14 floating steps up to y≈20. |
| Checkpoint 3 → Sky stones | Six stepping stones that only exist while **Plate 2** (near side) or **Crank 2** (far side) is held. Two more Feathers. |
| Summit | Everyone on the green pad (and nobody possessed) = win. |

Rules: there are no lives. If anyone falls, the level starts over for the whole team: everyone back at the start with empty hands, cubes back where they began, sockets empty, gate shut, clock restarted. A possessed body never dies; it is put back on solid floor. Inventories are cleared when Level 1 starts.

## Items

* **Right-click** uses the selected item.
* **Feather** (new item 6): one use. Launches you upward and slows your fall for about 1.4 s, so you can save yourself mid-fall.
* **Cubes**: right-click a matching gate socket to place one.

## Key fragments and weight stones

* **Key fragments I, II, III** (items 7–9): one each on a detour off the lava hop (right of Hop 4), off the far deck's left side,
  and on a floating slab beside sky-climb step 7. All three go into the **vault** sockets on the summit (right-click);
  the vault door blocks the finish pad until they're in. A death resets the whole level, so every fragment is back where
  it was found and the vault is empty and shut again. A fragment lost any other way (its carrier disconnects) goes home too.
  The HUD shows `KEYS x/3`.
* **Weight stone** (item 10): optional. Each pressure plate has a 60% chance of a stone beside it at the start.
  Right-click next to a plate to set it down (the plate stays pressed with nobody on it); **E** takes it back.
  On a plate that needs several people it counts as one of them. Which spots get a stone is decided once per run of the
  level, and a death puts those stones back where they started. Only Level 1 has stone spots; Levels 2–4 have none.
* The possessed-body AI can betray a stone: `WeightStoneHook` makes it guard a stone that's holding a bridge alone,
  then pick it up at the critical moment (someone out on the bridge).

## Ghost puzzles

In any scene with `GhostPuzzleManager` (Level 1), the possessed player gets a random puzzle near their body. Only they can see it:
rings to fly through in order, a colour sequence to repeat on four switches (aim + E), or six wisps to collect.
The server validates every step. Solving it ends the possession. The old F "finish task" shortcut is disabled in these levels.
Use the host **P** key in Level 1 to test (until Aidan's random scheduler replaces it).

## Small changes to shared scripts

* `HotbarItems` (Feather = 6), `CubePickup` (range 1–6)
* `PlayerMovement`: `GravityScale` and `Launch()` for the feather
* `PlayerPossession`, `PossessionManager`, `PossessionUI`: F shortcut and its prompt are off when a ghost puzzle exists
* `NetworkTestUI`: hidden when started from the title
* `HotbarHUD`: "Leave game" button in the Esc menu

## Files

`Assets/Scripts/GameFlow` (title, session, end screen, UI helpers), `Assets/Scripts/Level` (course rules, devices, HUD),
`Assets/Scripts/GhostPuzzles`, `Assets/Scripts/Items/PlayerGameplay.cs`, `Assets/Scripts/Polish` (sounds generated in code, lava, labels),
`Assets/Scripts/Coop/PlayerDeaths.cs` (why a player died; for how the AI uses the level see [AIHook.md](AIHook.md)), `Assets/Editor/DerekContentBuilder.cs`.
