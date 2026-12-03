# The AI hook: what Aidan's AI can ask the level

This is a proposal. Change the shape if it doesn't fit the AI, but please tell Derek first. Everything here is **server-side**. Code: `Assets/Scripts/Coop/CoopSupport.cs`.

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
