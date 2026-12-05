# The AI and the level: how they talk to each other

Derek's first version of this page described a server-side "hook" (`ICoopSupport`, `CoopSupports`, `PlayerDeaths.Died`). Nothing ever called it once the AI moved onto the possessed player's own machine, so that code was removed in the December 2026 cleanup. This page says how it works now.

## Cranks, plates and bridges

The AI runs on the machine that owns the body (the possessed player's, or the host's for a bot). It uses the level's devices through `Assets/Scripts/AI/CoopDeviceHook.cs`, which only needs what every machine knows: where the bodies are and which devices are on (`Level1Course.ActiveDevices`). See "Level 1: cranks, plates and bridges" in [AI.md](AI.md).

- **Plates:** holding one means standing on it. To let go, the AI walks off.
- **Cranks:** the AI grabs and lets go through `PlayerGameplay.AISetCrankHold`. The host only accepts it for a possessed body or a bot. While a player is a ghost, their own grab and let-go requests are ignored, so the AI owns that decision.
- Bridges flash for 0.3 s and then vanish over 0.35 s after the last holder lets go.

## Deaths and resets

`Level1Course` notices lava and fall deaths on the host. There are no lives: a death starts the level over for the whole team (`ServerResetLevel`), and `TeamDirector.OnCourseTeamReset` is told who died. A possessed body that falls is only knocked out, and a bot that falls is put back on the floor.

Deaths are ignored for the first few seconds after a level loads, because players arrive still standing where they were in the last scene.

Other useful members: `Level1Course.Instance.Finished` (no possessions on the end screen), `CurrentCheckpoint`, `Respawn(clientId)`, `lavaSurfaceY`. Respawning moves the body through `PlayerGameplay.TeleportOwnerRpc`, which runs on the body's owner.

## Ghost puzzles

`GhostPuzzleManager` starts a puzzle whenever a possession is active. When it is solved it calls `PossessionManager.GhostTaskCompleted()`, which tells the team, raises the AI's difficulty and gives the body back.

## Finding its way

The AI does not use Unity's NavMesh. It builds its own map of each level (`PlatformGraph`), which knows about bridges that come and go and about moving platforms. `Level1Course.devices` lists every device in order, and `bridges` says which devices hold up which bridge.
