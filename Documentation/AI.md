# Possessed-body AI and core systems

When a player is possessed they become a ghost, and an AI takes over their body. The AI moves with the same physics as a human player: it feeds `PlayerMovement` keyboard-shaped input through `IBodyInputSource`. It runs on the possessed player's machine, because that machine owns the body.

The same AI drives the **bots** that fill a level's empty places. Those run on the host. See [Bots](#bots).

The AI's first job is not to get caught. It plays like the person it possessed, copies what the others do, and sabotages only where nobody can see it, unless the moment is worth blowing its cover for.

## How the AI decides

`PossessedBodyAI` is a reactive behavior tree. It re-evaluates from the root every frame, so a higher-priority branch takes over as soon as its condition becomes true. In the tutorial, Strike is switched off (nobody can die there).

| Priority | Branch | When | What it does |
| --- | --- | --- | --- |
| 1 | Recover | Grounded somewhere off the navigation graph | Walks back to the nearest graph node |
| 2 | Step away | Just let go of a deadly co-op mechanic | Walks off it so the mechanic drops |
| 3 | Get bearings | The first 1–2 s of the possession | Glances between teammates, like everyone does after the countdown |
| 4 | Strike | Levels only, and not in a "mischief only" level. This possession still has sabotage left (see Moods), patience and cooldown are over, and a teammate scores above the threshold | Gets behind the target, opposite the drop, and pushes |
| 4½ | Meddle | Levels only. Sabotage left, and the level offers a harmless way to get in the way | Stands on a plate that switches off a bridge a teammate is on, or takes a key back out of the vault door (see below) |
| 5 | Team task | A co-op mechanic (`SabotageHook`) needs someone, and there are teammates to fool | Holds it like a good teammate and sabotages it quietly (see below) |
| 6 | Blend in | Has teammates | Follows the leading player along the route they actually took, then hangs around nearby the way they do |
| 7 | Progress | Alone | Heads for the next checkpoint |

### Moods: it doesn't always grief

When a possession starts, the AI rolls how this one will go. Nobody can tell which it is by watching, which is the point.

| Mood | Chance (calm → aggressive) | Sabotage it allows itself |
| --- | --- | --- |
| Sleeper | 42% → 20% | None. It plays along the whole time: holds plates, follows the group, reacts like a person. |
| Opportunist | about half | One. It waits 1.6× longer than a menace before the first. |
| Menace | 10% → 35% | Three. |

Pushes, letting go at a critical moment and meddling all spend from the same budget (`sabotageBudget`), so a possession that has used it up goes back to blending in. A critical let-go is also less likely than it was (40–85%, was 55–95%), and a "push back" reaction is skipped when it could kill, unless the mood is menace.

### Meddle: sabotage that hurts nobody

Used in every level, and the only kind in a level whose `Level1Course.aiMischiefOnly` is ticked (the Vault), where it never shoves anyone.

- **Blocker plates.** A bridge can list `blockers`: plates that switch it off. When a teammate is standing on such a bridge and would only drop onto solid floor, the AI walks onto the blocker, stays a couple of seconds, then steps off "by accident". As a helpful teammate it never stands on a blocker of a bridge that is otherwise up (`CoopDeviceHook`).
- **Keys.** With some but not all keys in the vault door, it walks to the door, waits until nobody is looking (or four seconds), and takes one out (`PlayerGameplay.AIPullKey` → `Level1Course.ServerPullKey`). Once per possession. The key goes into that body's hotbar, so the player has it when they are freed.

### Team task: hold, sabotage quietly, grief only when it counts

- **Hold.** The AI walks to an empty plate and stays on it. It doesn't wander off: leaving the team's goal would give it away. If a teammate steps onto its plate while another plate is still empty, it notices after a moment and moves over.
- **Quiet sabotage.** It only does this while the bridge is charging (the charge is at least 15%) and **nobody is looking at it** (no teammate facing it within 40° with line of sight). It takes a half-second step just off the plate, as if distracted, then steps back. That happens at most 4 times per possession, 9–16 s apart. Copying a teammate's hop spam on a plate also drains the charge, and it has cover for that.
- **Critical moment.** When the bridge is about to open (charge ≥ 85–95%, depending on aggression), or its ghost is closing in on the switch, it blows its cover once per possession. A higher aggression makes that more likely. It walks off toward the exit for 2.5–3.5 s ("I thought it was done") and then comes back. In testing, that dropped the charge from 90% to 60%.

### Acting human

- **`HumanMotionTracker`** runs on every player, on every machine. It learns each player's style from what everyone else can see: how much they sprint and strafe, how fast they turn, how often they hop and spin, how much they look at others, and how close they stand. It also turns movement into gesture events: a hop, hop spam (3+ hops), a 360 (300° within 2.2 s), a strafe dance and a head shake. It records each player's route.
- **Impersonation.** The AI moves in the possessed player's own learned style, filled in with the group's style while there isn't much data yet.
- **`HumanMotor`** turns decisions into input a person could make:
  - **Mouse:** a reaction delay before a new look target, a quick bell-shaped flick that slightly overshoots and corrects, smooth tracking of moving things, and a little drift when idle.
  - **Keys:** WASD in eight directions, each held at least a quick tap's length, with short taps near small targets. It often strafes or backs onto a plate while looking at a teammate.
  - **Jumps:** lined up by turning to face the gap first.
- **Copying and reacting.** When the AI sees a teammate do a gesture, it may copy it 0.3–1 s later. A copy makes the next one less likely for a while, so it doesn't mirror everything. It looks back at anyone who stares at it, sometimes with a little hop or head shake, and it turns toward whoever pushes it, sometimes pushing back.

### Level 1: cranks, plates and bridges

Each of Level 1's two bridges has a device at each end (a crank and a pressure plate), and the bridge only exists while one of them is held. `CoopDeviceHook` is added to every `CoopDevice` when the level loads, so the AI treats them like any other team task:

- **Plays along.** If nobody is keeping the bridge up and teammates still have to cross, it takes the device on its side: it stands on the plate, or stands at the crank and holds E. If teammates are still behind and the far device is free, it crosses and holds that one for them. Once the far end is held by someone else, it lets go of the near device and crosses like everyone else.
- **Betrays at the critical moment.** While it is the only thing keeping the bridge up and a teammate is out in the middle (more than 3 m from either end), it lets go of the crank or walks off the plate. The bridge flashes for 0.3 s and is gone 0.35 s later. This happens at most once per possession, and a higher aggression makes it more likely (55–95%).
- It never takes a quiet step off these devices: a flicker of the bridge would only give it away.

### Target scoring (utility)

Each teammate is re-scored every 0.25 s:

`score = lethality × airborne bonus × witness factor × reach`

- **Lethality** (0, 0.7 or 1): probes 8 directions around the target at 1.4 m and 2.6 m for a drop into a `KillZone`, the void, or a fall of more than 6 m. It only counts a direction if the AI can stand on the opposite side to push from.
- **Airborne bonus** ×1.4: a player in mid-jump can't recover.
- **Witness factor:** each other teammate facing the AI with line of sight lowers the score. The AI avoids getting caught.
- **Reach:** closer targets score higher.

### Movement: A* over a platform graph

NavMesh can't cross the gaps between parkour platforms without hand-placed links, so `PlatformGraph` builds its own graph from the level's colliders when the AI first needs it.

1. **Nodes:** standable points on a 1 m grid. It raycasts every column, keeps upward-facing surfaces with room for a player, and skips `KillZone` surfaces.
2. **Walk edges:** neighbours within the CharacterController's step height. **Hop-up edges:** neighbours too high to walk up but low enough to jump onto. **Drop edges:** walking off a ledge onto something up to 5 m lower.
3. **Jump edges** between ledges. They're limited by the player's real jump arc (jump velocity, gravity, sprint speed). The arc is sampled for walls, and only real gaps get one.

Things that change while a level runs:

- **Bridges that come and go** (`CoopBridge`) are mapped as if they were up. Their nodes only count while the planks exist, so a path crosses a bridge only while someone is holding it up.
- **Moving platforms** (`MovingPlatform`) are one node that travels with the platform, joined by jump edges to every ledge it passes close to. The AI waits at the ledge, watches the platform, and takes a short run-up when the landing spot will be within reach. Getting off works the same way.
- **Level 1's gate:** the map is rebuilt once it has opened.
- With no route (the bridge is down and the others are across), the AI walks as far as the floor goes and waits there. It never walks off a ledge to get somewhere.

`AStar` searches it with a binary-heap open list and a straight-line heuristic. The AI follows the path, skips ahead along straight walkable stretches, sprints and jumps at takeoff points, and steers in the air. If it's stuck for over 1.2 s, it hops and re-plans. On the test course the graph has 540 nodes and about 4,000 edges and builds in under 30 ms. Level 1 has about 1,500 nodes and 12,000 edges and builds in about 80 ms (only the area around the course is mapped, not the cliffs and rock columns).

### Dynamic difficulty

`PossessionManager.AIAggression` (0 to 1, starting at 0.5) drops by 0.15 when the AI kills someone and rises by 0.1 when the team survives a possession. It controls:

- **Patience** before the first push attempt: 14 s at calm, 5 s at aggressive.
- **Time between attempts:** 10 s to 3.5 s.
- **Minimum score to attempt a push:** 0.6 to 0.25.
- **How much witnesses put it off.**
- **How early and how often it sabotages the team task**, and how likely it is to blow its cover at a critical moment.

### Debug view

While possessed, press **F3**. It shows:

- The live behavior-tree path.
- The style it's impersonating.
- The keys it's holding and any gesture it's playing.
- The team-task state, with quiet and critical sabotage counts and how many people are watching.
- Its last reaction and last sabotage.
- Each teammate's push score.
- The A* path, drawn in magenta.

On the host, F3 also works when nobody's own body is possessed: it then shows a bot's brain, with its order. A possessed bot comes first, otherwise the bot nearest the middle of the screen.

## Bots

When a level is built for more players than are in the game, the host fills the empty places with bots. The host's switch is **Esc → Levels → Fill empty places with bots**. It is on by default and saved on the host's computer (`BotCrew.Fill`).

A bot is another copy of the player body. The host spawns it in the level's scene, owns it, and `PossessedBodyAI` drives it the whole time. It is nobody's player object, and that is how every machine tells a bot from a person.

| Piece | File |
| --- | --- |
| Who is on the team, bot or person (`Team`), and filling a level (`BotCrew`) | `Assets/Scripts/AI/Team.cs` |
| Which bot holds which plate or crank, with nobody asking | `Assets/Scripts/AI/BotPlanner.cs` |
| Following, holding, catching up, and orders from a player | "A bot's orders" and "A bot on its own" in `Assets/Scripts/AI/PossessedBodyAI.cs` |
| The Command key, its prompts and the two requests to the host | "bots" in `Assets/Scripts/Items/PlayerGameplay.cs` |

| | |
| --- | --- |
| How many | The level's "built for" number in `LevelCatalog`, minus the people in the game. The host checks twice a second while the level is played: a bot goes when a person joins, and one arrives when a person leaves. There are none in the lobby or the tutorial. |
| Names and faces | "Bolt (bot)", "Rivet (bot)" and so on, each with one of the built-in faces. |
| Left alone | It works on what the level needs next: it goes and holds the plates and cranks for the next bridge, stairs or stepping stones, without being asked and before the player gets there. With nothing to hold it follows a person (the one with the fewest bots, then the nearest), a couple of steps behind, and sprints to keep up. See "On their own" below. |
| Orders | Optional, for when you want something else. One key (`GameKeys.Action.Command`, Q by default). Look at a bot: **wait here** or **follow me**. Told to wait while you stand on a plate or at a crank, it takes that over from you. Otherwise it stays where it is. Look at a plate or crank while a bot follows you: **send** it there, and it waits there. The one sent is the bot you last called, or else your nearest follower. Only the player a bot follows can send it. A bot told to wait is left alone until it is told to follow again. |
| Falling | A bot never resets the level. It is put back on the last solid floor it stood on. |
| Checkpoints and the finish | Only people move the checkpoint, and only people have to stand on the finish pad. |
| Possession | A bot can be the possessed one. Each person is twice as likely to be picked as each bot. A bot has no ghost and no puzzle, so its possession ends after 40 s (`PossessionManager.maxBotPossessionSeconds`) or when the team knocks it off. While possessed it still takes orders, but it gets a mood and a budget like any possessed body: it may shove, get in the way, or let go of what it holds. When the possession ends it drops anything it picked up. |
| Level reset | The bots go back to the start with everyone else and follow again. |

### On their own

`BotPlanner` runs on the host about twice a second and hands out the jobs. A job is one bridge, flight of stairs or row of stepping stones (a `CoopBridge`) that has to be up.

1. **What is still to do?** Stairs with a key fragment lying at the top are to do until the key is taken. Any other bridge is to do until a person has crossed it, and is dropped if people got further some other way. Only what a person could walk to right now, within 40 m, counts, so the bots never run off to a room the team hasn't reached.
2. **The job in hand.** One job comes first. At the start of a level it is the first one still to do, so the bots go to work before anyone asks. It stays the job in hand until it is done, however the people wander about (fetching the weight stone, say), so the bots don't shuffle from plate to plate. It changes when a person walks to within 3 m of another bridge's first plank, or steps onto one.
3. **Everything else, in order.** After the job in hand come the bridges people are walking up to (within 12 m of the first plank, in front of it and on its level), standing on, or beyond when it is a dead end (`CoopBridge.returnTrip`), and then the rest of what is still to do, in level order. Bots the job in hand doesn't need go ahead to those, so the next bridge is usually up before the player gets there.
4. **Which devices?** For each job it counts what people, weight stones and bots under orders already hold, then picks the cheapest of the remaining drivers until the bridge has enough. Cheapest means the shortest walk for a free bot over the AI's route map; a device no bot can walk to costs far more. It never picks a device that would switch off a bridge it has already dealt with (the Vault's GREEN plate under stairs III).
5. **Not enough bots?** For the job in hand it leaves one device for the people and sends the bots to the others. The one it leaves is the one nearest a weight stone (lying there or being carried), or nearest a person when there is no stone, and it keeps to that choice. In the Vault that is always ORANGE, which all three stairs use, so the stone is placed once and never moved.
6. **Letting go.** A bot stays while a person is on what it holds up. Bots still crossing behind their player get 4 seconds.

A bot that nobody has taken over never hops on a plate it is holding. The possessed AI does (it copies a player's hop as cover, which drains the plate), and before this rule the fill-in bots did too: a player hopping up the Vault's stairs could make a bot hop and drop the stairs under them.

Two things keep a bot from being stuck, and neither applies while it is possessed:

- **Put on its plate.** If there is no way to walk to the device it was given (the bridge to it is down, or it is on a tower whose stairs are gone), it stops, looks over there, and after 2 seconds it is put there. If you open the way first, it walks. The same happens if it has got no nearer to its plate for 6 seconds (caught on something, or falling in and being put back), or has been on its way for 25.
- **Catching up.** If there has been no way to walk to its player for 6 seconds, or it has been more than 24 m behind for 12 seconds, it is put beside them, once they are standing on solid floor with room next to them.

What the bots do not do: carry cubes, keys or the weight stone. That part is the player's. Which stairs to climb first is the player's choice too: walk up to them and the bots change over.

### Team ids

Everything that used to ask "which client is this?" asks `Team.IdOf` instead. For a person that is still their client id. For a bot it is `Team.BotBase` + its network object id, which no client ever has. `PossessionManager.PossessedClientId`, the devices' holder lists and the hit records all hold these ids.

The host owns the bots' bodies, so `IsOwner` no longer means "this computer's own player". Use `Team.IsMine` for that: the camera, the HUD, the keys, the saved name and face.

Several AIs now run on the host at once (every bot, plus the host's own body when it is possessed). A hook can't assume who is asking, so each AI sets `SabotageHook.Asker` (its Team id) and `SabotageHook.AskerGameplay` before it looks at any hook.

## Game rules added

| System | Behavior |
| --- | --- |
| Push (left click) | Shoves the player you are aiming at: the aim line has to pass through their body (a capsule the size of the character, with a small margin) within 3.1 m, with nothing solid in between. The dot in the middle of the screen turns teal and grows when a shove would land. 0.55 s cooldown (0.3 s after a miss). The server checks range; the victim's machine applies the knockback, which fades out in about half a second, staggers them briefly, and no longer slides them across the floor. |
| Knocking the possessed body out | If a teammate hit the possessed body in the six seconds before it fell, the possession ends: the body is put back on the last solid floor it stood on and its player gets it back there. |
| Movement | Starting, stopping and turning are quicker (short straight-line speed ramps instead of a long glide). `PlayerAnimator` swings the legs and arms from how fast the body is moving, on every machine, with no network traffic. |
| Death | Level 1: Derek's `Level1Course` detects lava and falls on the server and takes a life. Other levels: touching any collider with `KillZone`, or falling below `LevelRules.killHeight`. |
| Team reset | Anyone dies → the level starts over for the whole team: everyone back at the start, hotbars emptied, pickups, sockets, locks and the gate as they began (there are no lives and no game over). The possession ends and the next one waits at least 20 s. A possessed body never dies: if it falls it is put back on the last solid floor the AI stood on (`PossessedBodyAI.SafeSpot`). `Level1Course.ServerKill` does this in levels; `TeamDirector.OnPlayerDied` does it in levels without a course. Falling off the lobby only respawns that player. |
| Solo death | Nobody possessed, or the possessed body itself fell → only that body respawns |
| Checkpoints | Level 1: Derek's `Checkpoint` areas on `Level1Course`. Other levels: `LevelCheckpoint` trigger volumes with `LevelRules`. The team checkpoint only moves forward, and a possessed body can't move it. |
| Random possession | Levels only, not the tutorial. First one 30 s after the level loads (`LevelRules.firstPossessionDelay` where there is a `LevelRules`), then every 40–80 s, never the same player twice in a row when there's a choice. It ends when the ghost solves their puzzle, after 75 s, or when the team resets. It stops once Level 1 is won or lost. |
| Countdown | Nobody can move or push. Everyone can look around until the last 0.5 s. Everyone, including the AI, is released together when the possession starts. |
| Ghosts | A ghost passes through bodies, including its own, so the possessed body never bumps into thin air. |
| Tutorial | The first player to land on platform 03 starts the possession; the victim is random. It only happens once. |
| Tutorial team task | Pressure plates light up on platform 03, one per player. While every plate is held, the bridge charges (12 s to full, drains in 10 s when anyone steps off). At 100% the path opens. The AI holds a plate and sabotages it as described above. |
| Tutorial ghost task | Only the ghost sees a purple beam and orb over the switch by the exit, and only the ghost sees the switch as green. Look at it from within 4 m and press E; aiming is forgiving. Pressing E too far away or while looking elsewhere shows a hint. Pressing it frees the player, and everyone sees "The possessed player broke free!". |
| Ghost puzzles | In Level 1 the ghost gets one of Derek's puzzles (`GhostPuzzleManager`). Solving it calls `PossessionManager.GhostTaskCompleted()`: everyone sees "The possessed player broke free!" and the AI gets a little more aggressive. |
| Instructions | `ObjectiveHUD` shows the current objective at the top of the screen: the ghost's task and controls when possessed, the plate charge for everyone else. In Level 1 the ghost puzzle shows its own instructions. In a level with neither (the AI test course) the ghost sees `PossessionManager.LevelGhostObjective`. |
| Alerts | "Someone is being possessed..." during the countdown; "One of you is possessed. Trust no one." to everyone except the victim |

Host test keys outside the tutorial: **P** starts a possession, **O** ends it, **K** loads `AITestCourse`. Levels are chosen in the Esc menu.

## How Level 1 and the AI fit together

Level 1 needs no extra setup for the AI. These are the joins between Derek's level code and the AI:

| Derek's side | What the AI side does with it |
| --- | --- |
| `Level1Course` deaths, checkpoints | `PlayerVitals` stands down in a level with a course. The course resets the team itself and tells `TeamDirector.OnCourseTeamReset`. `LevelRules.KillHeight`, `TeamCheckpoint` and `TryGetProgressTarget` read from the course. |
| `LavaSurface` | Counts as a `KillZone` for the AI: it won't path onto it, and it knows a push toward it is deadly. |
| `CoopPlate`, `CoopCrank`, `CoopBridge` | `CoopDeviceHook` (above). The AI holds a crank through `PlayerGameplay.AISetCrankHold`. |
| `MovingPlatform` | A travelling node in the AI's map. `PlayerGameplay` also carries a possessed body on a platform. |
| `GhostPuzzleManager` | Solving a puzzle goes through `GhostTaskCompleted()`. |
| `PlayerGameplay.TeleportOwnerRpc` | Tells the AI it respawned. |

## Making other levels work with this

- A level built like Level 1 (a `Level1Course` with its devices, bridges and checkpoints) works as it is.
  Levels 2–4 are built this way. `CoopDeviceHook` also understands plates that need several people, and bridges that need several devices. See `LobbyAndLevels.md` for the layout rules that keep the AI able to cross a level.
- Otherwise add a `LevelRules` object. Fill `respawnPoints` in course order (index 0 = start), with each marker on the floor. Set `killHeight` and optionally `finish`.
- Add `LevelCheckpoint` trigger boxes with `index` matching the respawn point.
- Put `KillZone` on lava and other hazards. Trigger or solid colliders both work.
- When a ghost puzzle is solved, call `PossessionManager.Instance.GhostTaskCompleted()` on the server.
- If platforms appear or disappear for good (like the tutorial's revealed path), call `Takeover.AI.PlatformGraph.Invalidate()` so the AI re-maps the level.
- **Co-op mechanics the AI can betray:** subclass `SabotageHook` (see the comment in `Assets/Scripts/AI/SabotageHook.cs`, and `TutorialPlate` for an example).
  - **Required:** implement `OperatePosition`, `TeamNeedsOperator` and `DangerIfReleased`.
  - **Optional:**
    - `Covers(feet)`, when the mechanic isn't a circle around its position.
    - `QuietSabotageValue`, what a quick step off costs right now. 0 keeps the AI from stepping off.
    - `IsCriticalMoment`, when it's worth blowing cover.
    - `ReturnAfterRelease`, whether it comes back afterwards.
    - `Sabotage`, for mechanics with an explicit action.
    - `Operate`, for mechanics that need more than standing there (holding E on a crank).
    - `ReachableFrom`, when the mechanic can be cut off (it's across a bridge that is down).

## Setup and testing

- `Takeover/Set up AI and core systems` adds `PlayerCombat`, `PlayerVitals` and `PossessedBodyAI` to the Player prefab. `PossessedBodyAI` adds a `HumanMotionTracker` to every player at runtime.
- `Takeover/Add tutorial possession tasks` (re)places the four bridge plates and the ghost beacon in SampleScene's Tutorial Course.
- `Takeover/Build AI test course` rebuilds `Assets/Scenes/AITestCourse.unity`: three checkpoints over lava, with jumps, a narrow bridge, a ledge walk and stairs.
- Pressing Play starts from the Title scene, whatever scene is open (`Takeover/Always play from the title screen` turns that off).
- A development build launched with `-batchmode -nographics -takeover-ai-teammate <port>` joins a local host as a stand-in teammate. Release builds exclude the probe.
  - The host places it with `AITeammateProbe.Place(clientId, feetPosition)`.
  - The host makes it act with `AITeammateProbe.Send(clientId, Act.Spin | Hops | StrafeDance | LookAt | WalkTo | GhostSwitch, point, value)`. `GhostSwitch` makes a possessed probe fly to the tutorial switch and press E.
