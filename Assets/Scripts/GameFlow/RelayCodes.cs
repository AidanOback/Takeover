using System;
using System.Threading.Tasks;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

// Online games with a join code (Unity Relay). The host asks Unity's relay servers for a room and gets a short
// code ("K7F2QX"); anyone, on any network, types the code to join. Nobody needs an address or an open port,
// because everyone connects out to the relay. Used by GameSessionRunner; needs the project linked to Unity
// Cloud (Edit > Project Settings > Services) and the Multiplayer Services package.
public static class RelayCodes
{
    // How many people can join the host (the host is the eighth player).
    public const int MaxGuests = LanDiscovery.MaxPlayers - 1;
    private const string ConnectionType = "dtls";   // encrypted UDP

    // The code of the online game this copy is in (empty when not in one, or in a LAN game).
    public static string CurrentCode { get; internal set; } = "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { CurrentCode = ""; }

    // Host: makes a relay room, points the transport at it, and returns its join code.
    public static async Task<string> HostAsync(UnityTransport transport)
    {
        await SignInAsync();
        Allocation allocation = await RelayService.Instance.CreateAllocationAsync(MaxGuests);
        string code = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
        transport.SetRelayServerData(allocation.ToRelayServerData(ConnectionType));
        return code;
    }

    // Joining: finds the room with that code and points the transport at it.
    public static async Task JoinAsync(UnityTransport transport, string code)
    {
        await SignInAsync();
        JoinAllocation allocation = await RelayService.Instance.JoinAllocationAsync(code);
        transport.SetRelayServerData(allocation.ToRelayServerData(ConnectionType));
    }

    // Relay needs a signed-in player. Nobody makes an account: every copy of the game signs in as a new
    // anonymous player (its own profile, so two copies on one computer can test against each other).
    private static async Task SignInAsync()
    {
        if (UnityServices.State == ServicesInitializationState.Uninitialized)
        {
            var options = new InitializationOptions();
            options.SetProfile("p" + Guid.NewGuid().ToString("N").Substring(0, 16));
            await UnityServices.InitializeAsync(options);
        }
        while (UnityServices.State == ServicesInitializationState.Initializing) await Task.Yield();
        if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
    }

    // "k7f2-qx " -> "K7F2QX".
    public static string Clean(string typed)
    {
        if (string.IsNullOrEmpty(typed)) return "";
        var chars = new System.Text.StringBuilder();
        foreach (char c in typed) if (char.IsLetterOrDigit(c)) chars.Append(char.ToUpperInvariant(c));
        return chars.ToString();
    }

    // A sentence for the title screen about why hosting or joining online failed.
    public static string Explain(Exception error, bool joining)
    {
        if (error is AggregateException many && many.InnerException != null) error = many.InnerException;
        Debug.LogWarning("[Relay] " + error);
        if (error is RelayServiceException relay)
        {
            switch (relay.Reason)
            {
                case RelayExceptionReason.JoinCodeNotFound:
                case RelayExceptionReason.InvalidRequest:
                case RelayExceptionReason.InvalidArgument:
                    return joining ? "No game has that code. Check it with the host." : "Couldn't open an online lobby.";
                case RelayExceptionReason.AllocationNotFound:
                    return "That game has closed. Ask the host for a new code.";
                case RelayExceptionReason.InactiveProject:
                case RelayExceptionReason.Unauthorized:
                case RelayExceptionReason.Forbidden:
                    return "Online play isn't set up for this build (Unity Relay refused it).";
            }
        }
        if (error is ServicesInitializationException || error is AuthenticationException)
            return "Couldn't reach Unity's servers. Are you online?";
        return joining ? "Couldn't join that game. Are you online?" : "Couldn't open an online lobby. Are you online?";
    }
}
