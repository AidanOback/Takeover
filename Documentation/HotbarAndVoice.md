# Hotbar and voice prototype

Start Play Mode in `SampleScene`, then choose **Host**, **Join as Client**, or **Start Server Only** using the existing network test buttons.

`SampleScene` now contains the [tutorial course](Tutorial.md). Its switch replaces the temporary F task shortcut, and P/O/L test shortcuts are disabled there. The test controls below remain available outside the tutorial.

| Control | Action |
| --- | --- |
| E | Pick up the cube under the crosshair, within 3.5 metres and not more than 1.9 m above your feet or 1.6 m below them |
| G | Drop the selected cube on clear ground nearby; anyone can pick it up |
| 1–5 | Select a hotbar slot |
| Mouse wheel | Select previous/next slot, wrapping at the ends |
| Tab | Open/close inventory; drag between the five slots to move or swap items |
| Esc | Open/close voice settings |
| P (host) | Begin the existing possession countdown |
| F (possessed player) | Finish the placeholder ghost task and end possession |
| O (host) | Force-reset possession |
| L (host) | Load `Level1` |

There is no backpack, stacking, consumption or item-use action. The five hotbar slots are the entire inventory. Both scenes contain one pickup of each color: red, blue, green, yellow and purple. Pickups and inventory changes are server-controlled. Full inventories leave cubes on the ground. Dragging to an occupied slot swaps the items; dragging outside the hotbar cancels.

Drops spawn the matching registered network prefab and clear the selected slot only after finding an unobstructed ground position. Dropping an empty slot does nothing. Ghosts cannot drop or pick up items. The HUD contains only slot numbers, colored icons, the crosshair and a contextual E prompt; the inventory has no instructional text.

The first player defaults to **Aidan**, the second to **Derek**, and later players to Player 3, Player 4, etc. Names are assigned by the server and shown above other players. A green waveform above the name animates while received voice contains speech, and expires after a short silence. It clears during possession, local voice mute and disconnection. Owners do not see their own overhead label.

Voice is global, open-microphone and enabled by default. **Esc** offers a saved in-game microphone preference (system default or an explicitly selected device), refresh, voice on/off, input meter and Normal/off noise suppression. This changes the game's input device, not the Windows system default. Missing or disconnected devices fall back to the current system default. Capture only runs while connected as a client. Dedicated servers relay audio without recording.

Countdown and active possession block capture, server relay and incoming playback for everyone. Queued audio is cleared, and a replicated epoch rejects packets from before the boundary. Only the selected ghost can use the task-completion RPC. Completing the task restores each player's existing voice preference; players who switched voice off stay off. A possessed player's disconnect also ends possession.

Audio uses 16 kHz mono independent IMA ADPCM blocks over Netcode custom unreliable messages, with sequence checks, bounded playback buffering and per-sender server rate limits. Normal suppression uses adaptive spectral noise reduction, a high-pass filter, soft gating and limiting. It does not implement acoustic echo cancellation; headphones are recommended. Microphone access must be allowed in Windows. This implementation uses the existing multiplayer connection and requires no third-party voice account or credentials.

`Takeover/Set up hotbar and voice` reapplies the prefab, materials and scene wiring without adding duplicate pickup sets. `Takeover/Checks/Audio and installed assets` runs deterministic audio/asset checks. `TakeoverFeatureChecks.StartHostChecks()` runs the Play Mode host checks before a network session has started. A development player launched with `-batchmode -nographics -takeover-voice-probe` joins the local host and sends synthetic voice packets, including during possession, to verify server enforcement. That probe is excluded from release builds and does nothing in normal sessions.

API reference: [Unity Microphone.Start](https://docs.unity3d.com/ScriptReference/Microphone.Start.html).

Validation performed: Windows development build (zero build errors/warnings), deterministic audio/asset checks, 23 host integration assertions including names and dropped-item recovery, actual G-key input, and a separate headless client collecting and re-dropping the host's cube. Aidan/Derek names and the remote speaking waveform were checked in Play Mode, including expiry after silence. Earlier checks covered UI event-handler drag/drop, server voice blackout enforcement, rejection of unauthorized task completion, voice resumption and a networked transition to `Level1`. Microphone capture initialized successfully. Human speech quality and device switching between two physical microphones still require a live two-person check.
