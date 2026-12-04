# Possessed-body AI and core systems

When a player is possessed they become a ghost, and an AI takes over their body. The AI moves with the same physics as a human player: it feeds `PlayerMovement` keyboard-shaped input through `IBodyInputSource`. It runs on the possessed player's machine, because that machine owns the body.

The AI's first job is not to get caught. It plays like the person it possessed, copies what the others do, and sabotages only where nobody can see it, unless the moment is worth blowing its cover for.

## How the AI decides

`PossessedBodyAI` is a reactive behavior tree. It re-evaluates from the root every frame, so a higher-priority branch takes over as soon as its condition becomes true. In the tutorial, Strike is switched off (nobody can die there).

| Priority | Branch | When | What it does |
| --- | --- | --- | --- |
| 1 | Recover | Grounded somewhere off the navigation graph | Walks back to the nearest graph node |
| 2 | Step away | Just let go of a deadly co-op mechanic | Walks off it so the mechanic drops |
| 3 | Get bearings | The first 1–2 s of the possession | Glances between teammates, like everyone does after the countdown |
| 4 | Strike | Levels only. Patience and cooldown are over, and a teammate scores above the threshold | Gets behind the target, opposite the drop, and pushes |
| 5 | Team task | A co-op mechanic (`SabotageHook`) needs someone, and there are teammates to fool | Holds it like a good teammate and sabotages it quietly (see below) |
| 6 | Blend in | Has teammates | Follows the leading player along the route they actually took, then hangs around nearby the way they do |
| 7 | Progress | Alone | Heads for the next checkpoint |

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

## Game rules added

| System | Behavior |
| --- | --- |
| Push (left click) | Pushes the player in front of you (2.4 m, 45° cone, 0.7 s cooldown). The server checks range; the victim's machine applies the knockback. |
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

Host test keys outside the tutorial: **P** starts a possession, **O** ends it, **L** loads Level1, **K** loads `AITestCourse`.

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
  Levels 2–4 are built this way. `CoopDeviceHook` also understands plates that need several people, bridges that need several devices, and the charge lock (`CoopLatch`). See `LobbyAndLevels.md` for the layout rules that keep the AI able to cross a level.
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
