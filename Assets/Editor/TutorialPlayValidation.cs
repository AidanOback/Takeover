using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

// A test that walks a player through the tutorial with made-up key presses and checks each step works.
public static class TutorialPlayValidation
{
    public static string Result { get; private set; } = "Not run";
    // Starts the test. Needs Play Mode with a host running.
    public static void Run()
    {
        if (!Application.isPlaying || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsHost) throw new System.InvalidOperationException("Start a tutorial host first.");
        Result = "Running physical tutorial route";
        var movement = NetworkManager.Singleton.LocalClient.PlayerObject.GetComponent<PlayerMovement>();
        movement.StartCoroutine(Route(movement));
    }
    private static void Keys(params Key[] keys) => InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(keys));
    // The route the test player takes, step by step.
    private static IEnumerator Route(PlayerMovement movement)
    {
        var course = TutorialCourse.Instance;
        var actor = movement.GetComponent<TutorialPlayer>();
        var controller = movement.GetComponent<CharacterController>();
        Keys();
        movement.TeleportPlayer(new Vector3(0, -12, 4), Quaternion.identity);
        yield return new WaitForSecondsRealtime(0.2f);
        if (Vector3.Distance(movement.transform.position, course.startSpawn.position) > 0.3f) { Fail("Fall recovery failed"); yield break; }
        movement.TeleportPlayer(new Vector3(0, -3.96f, 8.1f), Quaternion.identity);
        yield return new WaitForSecondsRealtime(0.2f);
        foreach (string destination in new[] { "Jump 01", "Jump 02", "Jump 03 - possession landing" })
        {
            Result = "Jumping to " + destination;
            var target = GameObject.Find(destination).GetComponent<Collider>().bounds;
            bool airborne = false, landed = false;
            float until = Time.unscaledTime + 2.5f;
            Keys(Key.W, Key.Space);
            while (Time.unscaledTime < until)
            {
                yield return null;
                if (!controller.isGrounded) airborne = true;
                if (airborne && controller.isGrounded && movement.transform.position.z >= target.min.z - 0.2f && movement.transform.position.z <= target.max.z + 0.2f)
                { landed = true; break; }
            }
            Keys();
            if (!landed) { Fail(destination + " not reached; position=" + movement.transform.position); yield break; }
            yield return new WaitForSecondsRealtime(0.12f);
        }
        if (!course.PossessionTriggered.Value || !actor.HasCheckpoint.Value) { Fail("Landing did not trigger possession/checkpoint"); yield break; }
        Result = "Reached third landing with actual jumps; waiting for ghost";
        yield return new WaitForSecondsRealtime(3.3f);
        if (!GameplayInput.IsGhost(actor.OwnerClientId) || !GameVoiceChat.PossessionMuted) { Fail("Ghost/voice state wrong"); yield break; }
        PossessionManager.Instance.FinishGhostTaskRpc();
        if (!GameplayInput.IsGhost(actor.OwnerClientId)) { Fail("F shortcut bypassed tutorial"); yield break; }
        course.PressGhostSwitchRpc(actor.GhostLocation.Value, Vector3.forward);
        if (!GameplayInput.IsGhost(actor.OwnerClientId)) { Fail("Distant ghost pressed switch"); yield break; }
        GhostMovement ghost = null;
        foreach (var candidate in Object.FindObjectsByType<GhostMovement>())
            if (candidate.GetComponentInChildren<Camera>(true).isActiveAndEnabled) { ghost = candidate; break; }
        if (ghost == null) { Fail("Local ghost camera missing"); yield break; }
        var ghostController = ghost.GetComponent<CharacterController>();
        var camera = ghost.GetComponentInChildren<Camera>(true);
        // Fly to the switch and look a little to the side of it: aiming is meant to be forgiving.
        Vector3 eye = course.ghostSwitch.bounds.center + new Vector3(0, 0.5f, -2);
        ghostController.enabled = false;
        ghost.transform.SetPositionAndRotation(eye - camera.transform.localPosition, Quaternion.identity);
        ghostController.enabled = true;
        camera.transform.rotation = Quaternion.LookRotation(course.ghostSwitch.bounds.center + new Vector3(0.45f, -0.2f, 0) - camera.transform.position);
        float pitch = camera.transform.localEulerAngles.x;
        typeof(GhostMovement).GetField("pitch", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(ghost, pitch);
        Physics.SyncTransforms();
        yield return new WaitForSecondsRealtime(0.15f);
        if (!actor.CanUseGhostSwitch) { Fail("Ghost looking at the switch cannot use it"); yield break; }
        var hud = Object.FindAnyObjectByType<HotbarHUD>();
        if (hud.transform.Find("Pickup action").GetComponent<UnityEngine.UI.Text>().text != "E") { Fail("Ghost E prompt missing"); yield break; }
        ghost.transform.rotation = Quaternion.Euler(0, 180, 0);
        yield return new WaitForSecondsRealtime(0.1f);
        if (actor.CanUseGhostSwitch || hud.transform.Find("Pickup action").GetComponent<UnityEngine.UI.Text>().text != "")
        { Fail("E prompt remains when looking away"); yield break; }
        ghost.transform.rotation = Quaternion.identity;
        yield return new WaitForSecondsRealtime(0.1f);
        Keys(Key.E);
        yield return new WaitForSecondsRealtime(0.2f);
        Keys();
        if (GameplayInput.IsGhost(actor.OwnerClientId) || GameVoiceChat.PossessionMuted)
        { Fail("E interaction did not restore body/voice"); yield break; }
        if (actor.CanUseGhostSwitch) { Fail("Switch prompt remains after use"); yield break; }
        // Team task: stand on the bridge plate until the charge is full.
        Result = "Charging the bridge on the plate";
        var plate = course.plates[0];
        movement.TeleportPlayer(plate.OperatePosition + Vector3.up * LevelRules.PivotHeight, Quaternion.identity);
        float chargeUntil = Time.unscaledTime + course.chargeSeconds + 6f;
        while (!course.PathRevealed.Value && Time.unscaledTime < chargeUntil) yield return null;
        if (!course.PathRevealed.Value || !course.revealedGround.activeSelf) { Fail("Standing on the plate did not charge the bridge; charge=" + course.Charge.Value); yield break; }
        movement.TeleportPlayer(course.checkpointSpawn.position, Quaternion.identity);
        yield return new WaitForSecondsRealtime(0.3f);
        Result = "Ghost switch and bridge charge passed; jumping across revealed path";
        Keys(Key.W);
        while (movement.transform.position.z < 23.4f) yield return null;
        Keys();
        yield return new WaitForSecondsRealtime(0.2f);
        foreach (string destination in new[] { "Revealed jump 04", "Revealed jump 05", "Exit deck" })
        {
            var target = GameObject.Find(destination).GetComponent<Collider>().bounds;
            bool airborne = false, landed = false;
            float until = Time.unscaledTime + 2.5f;
            Keys(Key.W, Key.Space);
            while (Time.unscaledTime < until)
            {
                yield return null;
                if (!controller.isGrounded) airborne = true;
                if (airborne && controller.isGrounded && movement.transform.position.z >= target.min.z - 0.2f && movement.transform.position.z <= target.max.z + 0.2f)
                { landed = true; break; }
            }
            Keys();
            if (!landed) { Fail(destination + " not reached; position=" + movement.transform.position); yield break; }
            yield return new WaitForSecondsRealtime(0.12f);
        }
        Result = "Walking onto green finish pad";
        Keys(Key.W);
        float timeout = Time.unscaledTime + 5;
        while (SceneManager.GetActiveScene().name != LevelCatalog.LobbyScene && Time.unscaledTime < timeout) yield return null;
        Keys();
        yield return new WaitForSecondsRealtime(0.3f);
        if (SceneManager.GetActiveScene().name != LevelCatalog.LobbyScene || Object.FindAnyObjectByType<TutorialFinishedMessage>() == null)
        { Fail("Finish pad/next-level completion message failed"); yield break; }
        ScreenCapture.CaptureScreenshot("Logs/FeatureValidation/tutorial-finished.png");
        Result = "PASS: fall recovery, all six physical jumps, automatic possession, shortcut/range checks, forgiving targeted E prompt, looking-away dismissal, real E interaction, plate bridge charge, voice restoration, green-pad transition and tutorial finished message.";
        Debug.Log(Result);
    }
    // Stops the test and reports what went wrong.
    private static void Fail(string message) { Keys(); Result = "FAIL: " + message; Debug.LogError(Result); }
}
