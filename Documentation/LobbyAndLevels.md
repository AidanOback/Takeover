# Lobby, level selector and the three levels

## How a game flows now

1. **Title** → Host game, or Join game and pick "<name>'s lobby" from the list (see `MenusAndNames.md`).
2. The host's game loads the boot scene (`SampleScene`, which holds the NetworkManager and is also the tutorial), starts hosting, and goes straight to the **Lobby** scene. People who join arrive in the lobby too, at any time before the level starts.
3. The host picks a level in the **Esc menu → Levels** (in the lobby or in the middle of a level). The level starts when **every player is standing on the launch pad** (5 second countdown, cancelled if someone steps off), or when the host presses START in that menu (3 seconds).
4. When a level ends, the host chooses **NEXT LEVEL**, **PLAY AGAIN**, **LOBBY** or **MAIN MENU**. The Esc menu has **Back to lobby (host)**.
5. Finishing the tutorial leads back to the lobby with Level 1 (Skyline) selected.

| Piece | File |
| --- | --- |
| The list of levels, in "next level" order | `Assets/Scripts/GameFlow/LevelCatalog.cs` |
| Lobby rules (selected level, launch pad, countdown) | `Assets/Scripts/GameFlow/LobbyRoom.cs` |
| The lobby's lines on the HUD | `Assets/Scripts/GameFlow/LobbyHUD.cs` |
| Esc menu: levels, settings, back to lobby, leave | `Assets/Scripts/GameFlow/PauseMenu.cs` |
| Spawns the PossessionManager when hosting starts | `Assets/Scripts/GameFlow/SessionBootstrap.cs` |

**The PossessionManager is a prefab** (`Assets/Prefabs/PossessionManager.prefab`) that the host spawns, instead of an object in the boot scene. A player who joins while the host is in the lobby never loads the boot scene, so they could not have found it there.

## The levels

Every level after the tutorial is built for three or more players, so nobody can tell who is possessed by counting who is left.

| Scene | Name | Built for | Can be finished by | What it asks of the team |
| --- | --- | --- | --- | --- |
| `Skyline` | Level 1 • Skyline | 3 | 2 | Parkour. Stepping stones that need two plates held (or the crank on the far side), two towers whose plates raise each other's steps, and two cubes at the end of two side routes. A **weight stone** lies by the plates: left on one, it holds it down. The feathers are behind the cube gate. Its ghosts get the ring task only. |
| `Vault` | Level 2 • The Vault | 4 | 4 | One big room with no path through it. See below. |
| `Foundry` | Level 3 • The Foundry | 4 | 4 | Crosswires (two pairs raise each other's bridges), Courier (three cubes, each needing helpers elsewhere), Escort (two people on the galleries hold the floor up for two below, who then hold it for them from a two-person plate). |

The Caldera (`Level1.unity`, Derek's first level) is still in the project but no longer in the line-up or the build.

### The Vault

Three key fragments sit on three towers; the vault door in the north wall wants all three, and the finish pad is behind it. A tower's stairs only exist while **four** plates are held. The row of lamps at the foot of each flight shows which four (a lamp under a red cross is a plate that switches the stairs *off*), and so do the cables on the floor.

| Stairs | Need | Lead to |
| --- | --- | --- |
| I | RED + GREEN + YELLOW + ORANGE | key I, and the BLUE plate on top of tower I |
| II | BLUE + GREEN + YELLOW + ORANGE | key II, and the WHITE plate on top of tower II |
| III | BLUE + WHITE + RED + ORANGE, and GREEN must be empty | key III |

Four plates plus someone to climb is five, so four players need the **weight stone** as the fifth pair of feet, somebody has to stay up on each tower, and the stone has to come off GREEN before the last climb. Nothing in the room kills except the furnace pit in the middle: stairs that vanish drop people onto the floor.

The possessed body's AI doesn't shove anyone here (`Level1Course.aiMischiefOnly`). It lets go of plates at the wrong moment, stands on GREEN while someone is on stairs III, and takes a key back out of the door. A key it takes goes into that body's pockets: free the player (their ghost task, or throw the body into the pit) and the key comes back with them.

### Bots fill the empty places

When there are fewer people than a level is built for, bots make up the number: alone in the Vault you get three. The host can turn this off in **Esc → Levels → Fill empty places with bots**. The lobby's card says "3 bots will fill in", and the Levels page says how to use them.

The bots need no orders. From the start of a level they go and hold the plates and cranks for whatever has to come up next, and move on to the next job when that one is done. With nothing to hold they follow a person. A bot that can't walk to its plate is put there after a moment, and so is one left behind with no way to its player. Cubes, keys and the weight stone are the player's job. A bot can be possessed like anyone else. A bot that falls is put back and nothing is reset. How they work is in `AI.md`, under Bots.

Orders are still there for when you want something else. Look at a bot and press **Q**: it waits (taking over the plate or crank you are standing at), or follows you again. Look at a plate or crank while one follows you and press Q to send it there.

What one person and bots have to do themselves in each level:

- **Skyline:** cross the stepping stones and climb a tower; fetch the two cubes.
- **The Vault:** the bots take three of the first stairs' plates straight away and leave ORANGE dark. Put the weight stone on ORANGE once (E to pick it up, right click to put it down) and it stays there for all three stairs. Climb, take the key, and the bots change over to the next stairs. Walk right up to a different stairs to have them do that one first. Carry the keys to the door.
- **The Foundry:** walk the bridges; carry the three cubes; walk the Escort floors.

Checked with one person and bots, giving no orders and using only the keyboard and mouse (no teleporting, nothing set by script): the Vault from the start to the win screen in both orders of stairs, and the Foundry's three rooms to the win screen. In Skyline the stepping stones and a tower climb were checked the same way, with the player moved to each checkpoint.

**Keys can't be grabbed from below.** Nothing can be picked up that is more than 1.9 m above the player's feet or 1.6 m below them (`HotbarInventory.PickupUp`, `PickupDown`), checked on the player's own computer and again on the host. A key on a 4.2 m tower is out of reach from the floor however you jump; from the tower top it is at chest height.

### Smaller teams

With bots turned off, a level can't be finished with fewer players than the table says: a bridge that wants four plates needs four, and nothing stays on after it is let go. The lobby says "Needs at least 4 players" when the selected level wants more people than are there; it does not stop the host starting it.

Every room was checked for ways round the count:

- Gaps that only a bridge should cross are 12 m or more. A sprinting jump covers about 8.
- The Vault's stairs each need four plates and a climber, and there is exactly one weight stone.
- The Foundry's Escort far side is one plate for two people. One walker there plus one person on a gallery is not enough.
- In Skyline a feather carries a player over a tower or around the gate, so the feathers are behind the gate.

**Testing alone:** tick `smallTeamHelp` on a level's `Level1Course`. Then a requirement for N people is never more than the number of players in the game, and every device stays on for `lingerPerMissingPlayer` seconds per missing player after it is let go. It is off in every level.

## Deaths

There are no lives and no game over. When anyone dies, the level starts over for the whole team (`Level1Course.ServerResetLevel`):

- everyone is back at the start, with an empty hotbar;
- every pickup is back where it began (cubes, feathers, key fragments and weight stones), and anything that was dropped is removed;
- sockets are empty, the gate and the vault door are shut, stones are off the plates, locks are undone, bridges are down;
- the clock restarts. Only the count of deaths carries on.

A possessed body never dies. If it falls, it is put back on the last solid floor the AI stood on, and nothing is reset. The same goes for a bot, possessed or not.

**Knocking the possessed body out frees its player.** If a teammate hit the body in the six seconds before it fell (`TeamDirector.KnockedOffByTeam`), the possession ends: the body is put back on that last solid floor and its player gets it back there ("<name> was knocked free"). Shoving the wrong person off still resets the level, so the team has to be sure.

A possession's countdown freezes everyone, so it waits (up to 6 s) until nobody is in the air or on a bridge. A frozen player who is in the air anyway finishes the jump they were making.

## Guidance without text

The levels have almost no signs, and the game does not show how to solve a room.

- **One arrow** (`Assets/Scripts/Polish/GuideArrow.cs`): a single arrow hangs over where the team is headed next: the next checkpoint, the finish, or the launch pad in the lobby. It shows nothing about plates, cranks, cubes or routes. In the tutorial it is instead one small, dim arrow on the floor a couple of steps ahead, pointing the way on. Settings → Controls switches it off.
- **Wires** (`Assets/Scripts/Level/CoopWires.cs`): a cable from every plate and crank to the bridge or lock it powers, lying on the floor where there is one, dim when off and bright (in the plate's colour) when on. A red cable is from a plate that switches that bridge off.
- **Lamps** (`DeviceLamp`, the builder's `Board`): a row of lamps at the foot of a bridge, one per plate it is wired to, lit while that plate is held.
- **Dots**: a plate that needs several people shows one dot per person, filled as they step on. Locks show the people or the charge they are waiting for the same way. A number over a plate is the seconds it stays on.

## Moving platforms

`PlayerMovement` carries a body with the platform it stands on. Jumping keeps the platform's speed, so jumping straight up lands back on it. Platforms follow the shared network clock; if that clock skips ahead after a hitch, the riders skip with it.

## New building blocks

All of these work with the existing `Level1Course` (it kept its name, but every level uses it).

- **`CoopPlate.requiredBodies`**: the plate needs that many people standing on it.
- **`CoopDevice.lingerSeconds`**: a timed switch. It stays on that long after being let go. (No level uses one any more: it read as a plate that was stuck on.)
- **`CoopBridge.required`**: how many of its drivers must be on (`-1` = all). `returnTrip` tells the AI that someone will come back over it.
- **`CoopBridge.blockers`**: devices that switch the bridge off while any of them is on.
- **Weight stones and key fragments** (Derek's items) can go in any level: the builder's `Stone(position)` puts a stone there at the start of every run, `Key(number, position)` places a fragment, and `Socket(name, position, item, 1)` plus `course.vaultDoor` make the door they open.
- **`GhostPuzzleManager`** per level: `allowRings` / `allowSwitches` / `allowWisps`, how many `rings`, and `areaCenter` / `areaSize` to keep an indoor level's ghost task inside the room.
- A device can be listed twice in a bridge's `drivers` to count for two (the Escort's two-person plate).

## Rebuilding or changing the levels

`Takeover > Levels` in the Unity menu:

- **Build everything (lobby + levels)** rebuilds all four scenes from scratch.
- **Rebuild lobby / Level 1 (Skyline) / Level 2 (The Vault) / Level 3 (The Foundry)** rebuilds one.

The layouts are code, in `Assets/Editor/LevelPackBuilder.Levels.cs` (the kit and the lobby are in `LevelPackBuilder.cs`). Anything changed by hand in those scenes is lost on a rebuild, so change the builder.

To add a level: build its scene, add it to the build settings, and add a line to `LevelCatalog.Levels`.

### Layout rules that keep the AI able to play

The possessed-body AI maps a level by sampling it every metre.

- Gaps a player must jump: under about 3 m. To and from a moving platform: about 2 m.
- Gaps a player must *not* jump (only a bridge crosses them): 12 m or more, and walls a player must not get round reach well past the deck's edge. Players sprint-jump about 8 m, far more than the AI plans for.
- Steps up: 1.1 m at most. Keep the face of a step on the 1 m grid that starts at the level's back edge (in these levels that means whole metres: `z = 110`, not `109.6`), or the AI can't find the hop. Plank stairs are 1 m per step for the same reason.
- Walls and ceilings that are solid but not part of the course (the Vault's) are parented to the scenery root, so the map is only floor.
- Beams at least 1.4 m wide.
- Never a jump from one moving platform straight onto another.
- Scenery gets no colliders (use `Deco`), so the AI's map ignores it.
