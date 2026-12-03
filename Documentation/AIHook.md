# The AI hook: what Aidan's AI can ask the level

Everything here is **server-side**. Code: `Assets/Scripts/Coop/CoopSupport.cs`.

## How it ended up wired (combined branch)

The AI runs on the possessed player's own machine, not on the server, so it can't read the holder and dependent lists below. It uses the same devices through `Assets/Scripts/AI/CoopDeviceHook.cs`, which works from what every machine knows (where the bodies are and `Level1Course.ActiveDevices`). See "Level 1: cranks, plates and bridges" in `Documentation/AI.md`.

- **Cranks:** the AI holds and lets go through `PlayerGameplay.AISetCrankHold`, a server RPC that is only accepted while that body is possessed. The server-side `ServerSetHeld` is unchanged.
- **Deaths:** `TeamDirector` sets `PlayerDeaths.OverrideRespawn`. If anyone other than the possessed body dies during a possession, everyone goes back to the checkpoint (`RespawnEveryone()`) and the possession ends. Otherwise the default single respawn runs.
- **Ghost puzzles:** `Solve` calls `PossessionManager.GhostTaskCompleted()` instead of `EndPossession()`, so the team is told and the AI's difficulty goes up.
- **Navigation:** the AI doesn't use NavMesh. Its own map handles the bridges and the moving platforms.
- **Start of the level:** `Level1Course` ignores deaths for the first 3 s. Players arrive still standing at their tutorial position, which is below the lava's height, and the team was losing a life on every load.

The rest of this page is Derek's original description of the server-side API, which still works as written.

## Co-op devices: "is someone relying on this right now, and who?"

Every crank and pressure plate implements `ICoopSupport` and is listed in `CoopSupports.All` while its level is loaded.

```csharp
string DisplayName; Vector3 OperatePosition; float OperateRange;
bool HeldByStanding;   // plate = stand on it, crank = explicit hold
bool IsSupporting;     // its bridge is up right now
void GetHolders(List<ulong> into);     // who is keeping it up
void GetDependents(List<ulong> into);  // who would fall if it stopped now (nobody else is holding that bridge)
bool ServerSetHeld(ulong client, bool held); // cranks: grab / let go for a possessed body
```

Helpers:
* `CoopSupports.FindSabotageChances(aiClient, results)` returns supports where the AI's body is the **only** holder and someone else depends on it.
* `CoopSupports.IsRelyingOnSomething(client, out support)`

To sabotage: for a crank, call `ServerSetHeld(aiClient, false)`. For a plate, walk the body off it.
To "act normal": walk to `OperatePosition` and hold (crank: `ServerSetHeld(aiClient, true)`; plate: stand inside `OperateRange`).
Bridges flash for 0.3 s and then vanish over 0.35 s after the last holder lets go.

Note: holding a crank is server state keyed by client id. The ghost owner's own hold/release requests are ignored while they're possessed, so the AI owns that decision.

## Deaths and resets

`Level1Course` detects lava/fall deaths on the server, then:
* raises `PlayerDeaths.Died(clientId, cause, possessedBody)`
* if `PlayerDeaths.OverrideRespawn` is set and returns true, it skips the default (respawn only that player at the team checkpoint).

For "everyone resets when the AI kills a player": in `OverrideRespawn`, if the AI pushed this player recently, call `Level1Course.Instance.RespawnEveryone()` and `PossessionManager.Instance.EndPossession()`, then return true. Otherwise return false.

Other useful members: `Level1Course.Instance.Finished` (stop scheduling possessions on the end screen), `CurrentCheckpoint`, `Respawn(clientId)`, `lavaSurfaceY`.
Respawning teleports the body through `PlayerGameplay.TeleportOwnerRpc`, which runs on the body's owner. If the AI moves bodies with a different ownership model, that call will need to change.

## Ghost puzzles

`GhostPuzzleManager` (in Level 1) starts a puzzle whenever `PossessionManager` is Active and calls `EndPossession()` when it's solved.
The random scheduler only needs to call `BeginPossession()`. Nothing else is required for puzzles.

## Level geometry for NavMesh

Walkable static boxes are under `Level 1 Course/Geometry` (marked static). Bridges (`CoopBridge`) and the two `MovingPlatform`s are dynamic.
`Level1Course.devices` lists every device in order, and `bridges` says which devices drive which bridge.
