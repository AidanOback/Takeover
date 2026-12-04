# Lobby, level selector and Levels 2–4

## How a game flows now

1. **Title** → Host or Join.
2. The host's game loads the boot scene (`SampleScene`, which holds the NetworkManager and is also the tutorial), starts hosting, and goes straight to the **Lobby** scene. People who join arrive in the lobby too, at any time before the level starts.
3. In the lobby the host presses **L** to pick a level. The level starts when **every player is standing on the launch pad** (5 second countdown, cancelled if someone steps off). The host can also press START NOW in the selector (3 seconds).
4. When a level ends, the host chooses **NEXT LEVEL**, **PLAY AGAIN**, **LOBBY** or **MAIN MENU**. The Esc menu has **Back to lobby (host)**.
5. Finishing the tutorial still leads into Level 1.

| Piece | File |
| --- | --- |
| The list of levels, in "next level" order | `Assets/Scripts/GameFlow/LevelCatalog.cs` |
| Lobby rules (selected level, launch pad, countdown) | `Assets/Scripts/GameFlow/LobbyRoom.cs` |
| Lobby HUD and the host's level selector | `Assets/Scripts/GameFlow/LobbyHUD.cs` |
| Spawns the PossessionManager when hosting starts | `Assets/Scripts/GameFlow/SessionBootstrap.cs` |

**The PossessionManager is now a prefab** (`Assets/Prefabs/PossessionManager.prefab`) that the host spawns, instead of an object in the boot scene. A player who joins while the host is in the lobby never loads the boot scene, so they could not have found it there.

## The levels

| Scene | Name | Built for | What it asks of the team |
| --- | --- | --- | --- |
| `Level2` | Skyline | 2 | Parkour. A timed switch you have to outrun, two towers whose plates raise each other's steps, and two cubes at the end of two side routes. The feathers are behind the cube gate. |
| `Level3` | The Vault | 4 | The Scale (three people weigh it down while the fourth crosses), Four Corners (four plates held at once charge a lock), the Signal (one person stands at the lamps and reads a colour code to three people, one at each colour's plate), the Chain (a crank per bridge, then a master plate). |
| `Level4` | The Foundry | 4 | Crosswires (two pairs raise each other's bridges), Courier (three cubes, each needing helpers elsewhere), Escort (two people on the galleries hold the floor up for two below, who then hold it for them from a two-person plate). |

### Smaller teams

A level needs the number of players in the table, and can't be finished with fewer: a plate for three needs three, and nothing stays on after it is let go (apart from timed switches). The lobby says "Needs 4 players" when the selected level wants more people than are there; it does not stop the host starting it.

Every room was checked for ways round the count:

- Gaps that only a bridge should cross are 12 m or more. A sprinting jump covers about 8.
- The Signal can't be done by one fast runner: its lamps are dark, and steps don't count, unless someone is on the reader's plate and someone is standing by each of the three colour plates.
- The Escort's far side is one plate for two people. One walker there plus one person on a gallery is not enough.
- In Skyline a feather carries a player over a tower or around the gate, so the feathers are behind the gate.

**Testing alone:** tick `smallTeamHelp` on a level's `Level1Course`. Then a requirement for N people is never more than the number of players in the game, every device stays on for `lingerPerMissingPlayer` seconds per missing player after it is let go, and the Signal doesn't ask for people at their posts. It is off in every level.

## Deaths

There are no lives and no game over. When anyone dies, the level starts over for the whole team (`Level1Course.ServerResetLevel`):

- everyone is back at the start, with an empty hotbar;
- every pickup is back where it began (cubes, feathers, Level 1's key fragments and weight stones), and anything that was dropped is removed;
- sockets are empty, the gate and Level 1's vault are shut, stones are off the plates, locks and the colour code are undone, bridges are down;
- the clock restarts. Only the count of deaths carries on.

A possessed body never dies. If it falls, it is put back on the last solid floor the AI stood on, and nothing is reset.

A possession's countdown freezes everyone, so it waits (up to 6 s) until nobody is in the air or on a bridge. A frozen player who is in the air anyway finishes the jump they were making.

## Guidance without text

The levels have almost no signs, and the game does not show how to solve a room.

- **One arrow** (`Assets/Scripts/Polish/GuideArrow.cs`): a single arrow hangs over where the team is headed next: the next checkpoint, the finish, or the launch pad in the lobby. It shows nothing about plates, cranks, cubes or routes. The tutorial alone also gets a trail of chevrons on the ground and a chevron on screen when the way on is behind you.
- **Wires** (`Assets/Scripts/Level/CoopWires.cs`): a cable from every plate and crank to the bridge or lock it powers, dim when off and bright when on.
- **Dots**: a plate that needs several people shows one dot per person, filled as they step on. Locks show the people or the charge they are waiting for the same way. A number over a plate is the seconds it stays on.

## Moving platforms

`PlayerMovement` carries a body with the platform it stands on. Jumping keeps the platform's speed, so jumping straight up lands back on it. Platforms follow the shared network clock; if that clock skips ahead after a hitch, the riders skip with it.

## New building blocks

All of these work with the existing `Level1Course` (it kept its name, but every level uses it).

- **`CoopPlate.requiredBodies`**: the plate needs that many people standing on it.
- **`CoopDevice.lingerSeconds`**: a timed switch. It stays on that long after being let go.
- **`CoopBridge.required`**: how many of its drivers must be on (`-1` = all). `returnTrip` tells the AI that someone will come back over it.
- **`CoopLatch`**: charges while its source plates are all held, then stays on for good.
- **`CoopSequence`**: opens for good when its plates are stepped on in a random order. The order is shown on lamps the level places out of sight of the plates. Its progress is stored with the level's first 16 devices; the builder puts it first. With `reader` (a plate at the lamps) and `mannedRadius` (someone standing by every plate) it takes a person per plate plus the reader.
- A device can be listed twice in a bridge's `drivers` to count for two (the Escort's two-person plate).

## Rebuilding or changing the levels

`Takeover > Levels` in the Unity menu:

- **Build everything (lobby + levels 2-4)** rebuilds all four scenes from scratch.
- **Rebuild lobby / Level 2 / Level 3 / Level 4** rebuilds one.

The layouts are code, in `Assets/Editor/LevelPackBuilder.Levels.cs` (the kit and the lobby are in `LevelPackBuilder.cs`). Anything changed by hand in those scenes is lost on a rebuild, so change the builder.

To add a level: build its scene, add it to the build settings, and add a line to `LevelCatalog.Levels`.

### Layout rules that keep the AI able to play

The possessed-body AI maps a level by sampling it every metre.

- Gaps a player must jump: under about 3 m. To and from a moving platform: about 2 m.
- Gaps a player must *not* jump (only a bridge crosses them): 12 m or more, and walls a player must not get round reach well past the deck's edge. Players sprint-jump about 8 m, far more than the AI plans for.
- Steps up: 1.1 m at most. Keep the face of a step on the 1 m grid that starts at the level's back edge (in these levels that means whole metres: `z = 110`, not `109.6`), or the AI can't find the hop.
- Beams at least 1.4 m wide.
- Never a jump from one moving platform straight onto another.
- Scenery gets no colliders (use `Deco`), so the AI's map ignores it.
