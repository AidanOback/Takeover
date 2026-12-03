# Tutorial course

`Assets/Scenes/SampleScene.unity` is the tutorial. Spawn is just beyond the existing face-customization station; walk back to it to edit your character. Five cube pickups remain on the left side of the starting deck.

1. Cross the three grey parkour boxes using WASD, Space and Shift.
2. Landing on platform 03 triggers the possession countdown for that player and saves their checkpoint. Their body stays still; no possessed-body AI is implemented.
3. As the ghost, fly to the red switch near the exit. Space/Ctrl move up/down. Aim at it within four metres: an **E** prompt appears below the crosshair. Press **E** to reveal the path for everyone.
4. The switch reveals two stepping platforms, restores the player's normal body controls, and restores voice chat. Jump across the new path to the exit deck.
5. Walk onto the green pad. The host advances everyone to the existing `Level1` scene. Each player sees **tutorial finished** for six seconds.

Falling resets the player to the start, or to platform 03 after reaching that checkpoint. The old flat floor is disabled so it cannot bypass the jumps. The F task shortcut and P/O/L test shortcuts are disabled while the tutorial course is active. The tutorial has one required switch; repeated presses and presses by other players do not advance it.

The saved scene contains editable geometry under **Tutorial Course**. The hidden path is under **Revealed stepping platforms**. `TutorialCourse` synchronizes the trigger and reveal state; `TutorialPlayer` handles owner spawn placement, fall recovery and ghost interaction. The green pad uses the normal Netcode scene transition.

The course uses plain grey boxes with no signs, floor labels, colored edge trim or decorative rails. Possession banners and instructions are hidden in this map, so there is no text announcing when possession occurs.

Validation: `TutorialPlayValidation.Run()` in a fresh tutorial host drives the route with real input, checks the six jumps, fall recovery, possession, the targeted E prompt and interaction, voice restoration, next-level loading and completion message. `VoiceDevelopmentProbe` also supports a development-only remote ghost check through the `Takeover.Probe.TutorialGhost` message.

Verified: the full solo route passed with physical jumps, the aimed E prompt, looking-away dismissal and a real E-key interaction. A separate development client also triggered possession, completed the ghost task, observed the shared path reveal, transitioned with the host to Level1 and displayed the completion message. The Windows development build completed with zero errors and warnings.
