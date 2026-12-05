using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// The items a player carries: a few slots, one of them selected. The host keeps the real list; everyone sees it.
public class HotbarInventory : NetworkBehaviour
{
    public NetworkList<byte> Slots;
    public readonly NetworkVariable<int> SelectedSlot = new NetworkVariable<int>(0);
    public const float PickupRange = 3.5f;
    // Nobody picks up what is well above their head or below their feet: a key on a tower can't be had by
    // jumping at it from the floor.
    public const float PickupUp = 1.9f, PickupDown = 1.6f;
    // Is the item at a height the body can reach? Stops players grabbing things far above or below them.
    public static bool WithinHeight(Transform body, Vector3 item)
    {
        float above = item.y - (body.position.y - LevelRules.PivotHeight);
        return above <= PickupUp && above >= -PickupDown;
    }
    [SerializeField] private CubePickup[] pickupPrefabs;
    public CubePickup Target { get; private set; }
    public byte SelectedItem => Slots != null && Slots.Count == HotbarItems.SlotCount ? Slots[SelectedSlot.Value] : (byte)0;
    private Camera view;
    private GameObject hud;

    private void Awake() => Slots = new NetworkList<byte>();
    // Runs when the player appears on the network. The host makes the empty slots; your own player gets its HUD.
    public override void OnNetworkSpawn()
    {
        if (IsServer && Slots.Count == 0)
            for (int i = 0; i < HotbarItems.SlotCount; i++) Slots.Add(HotbarItems.Empty);
        if (!Team.IsMine(this)) return;
        view = GetComponentInChildren<PlayerLook>(true)?.GetComponent<Camera>();
        hud = new GameObject("Hotbar and Voice HUD");
        DontDestroyOnLoad(hud);
        hud.AddComponent<HotbarHUD>().Initialize(this);
    }
    // Removes the HUD when the player leaves the network.
    public override void OnNetworkDespawn()
    {
        if (hud != null) Destroy(hud);
    }
    // Every frame, for your own player: find the item you could pick up, and handle the pick-up, drop and slot keys.
    private void Update()
    {
        if (!Team.IsMine(this) || !IsSpawned) return;
        Target = null;
        if (GameplayInput.Blocked || GameplayInput.IsGhost(Team.IdOf(this))) return;
        var keyboard = Keyboard.current;
        if (keyboard != null)
        {
            for (int i = 0; i < HotbarItems.SlotCount; i++)
                if (keyboard[(Key)((int)Key.Digit1 + i)].wasPressedThisFrame) SelectSlot(i);
        }
        float scroll = Mouse.current?.scroll.ReadValue().y ?? 0;
        if (Mathf.Abs(scroll) > 0.01f) SelectSlot(SelectedSlot.Value + (scroll > 0 ? -1 : 1));
        if (view != null && Physics.Raycast(view.transform.position, view.transform.forward,
            out var hit, PickupRange, ~0, QueryTriggerInteraction.Ignore))
            Target = hit.collider.GetComponentInParent<CubePickup>();
        if (Target != null && !WithinHeight(transform, Target.transform.position)) Target = null;
        if (Target != null && GameKeys.Pressed(GameKeys.Action.Use))
            RequestPickupServerRpc(new NetworkObjectReference(Target.NetworkObject));
        if (GameKeys.Pressed(GameKeys.Action.Drop)) DropSelected();
    }
    // Selects a slot.
    public void SelectSlot(int slot)
    {
        if (IsOwner && IsSpawned) SelectSlotServerRpc(HotbarItems.WrapSlot(slot));
    }
    // Swaps two slots.
    public void SwapSlots(int from, int to)
    {
        if (IsOwner && IsSpawned) SwapSlotsServerRpc(from, to);
    }
    // Drops the selected item on the floor.
    public void DropSelected()
    {
        if (IsOwner && IsSpawned && !GameplayInput.Blocked) DropSelectedServerRpc();
    }
    // Host: puts the selected item back in the world next to the player.
    [ServerRpc]
    private void DropSelectedServerRpc()
    {
        if (GameplayInput.IsGhost(Team.IdOf(this)) || !HotbarItems.IsValid(SelectedItem) ||
            pickupPrefabs == null || pickupPrefabs.Length < SelectedItem || pickupPrefabs[SelectedItem - 1] == null ||
            !TryFindDropPosition(out var position)) return;
        var dropped = Instantiate(pickupPrefabs[SelectedItem - 1], position, Quaternion.identity);
        dropped.NetworkObject.Spawn(true);
        Slots[SelectedSlot.Value] = HotbarItems.Empty;
    }
    // Finds a free spot on the floor near the player to drop an item.
    private bool TryFindDropPosition(out Vector3 position)
    {
        Vector3 origin = transform.position + Vector3.up * 0.5f;
        // Ground the cube in a clear space near the player, never through a wall.
        foreach (float angle in new[] { 0f, -45f, 45f, -90f, 90f })
        {
            Vector3 direction = Quaternion.Euler(0, angle, 0) * transform.forward;
            Vector3 probe = origin + direction * 1.35f + Vector3.up;
            if (!Physics.Raycast(probe, Vector3.down, out var ground, 5f, ~0, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.7f) continue;
            Vector3 candidate = ground.point + Vector3.up * 0.32f;
            if (Physics.CheckBox(candidate, Vector3.one * 0.295f, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)) continue;
            Vector3 delta = candidate - origin;
            bool blocked = false;
            foreach (var hit in Physics.RaycastAll(origin, delta.normalized, delta.magnitude, ~0, QueryTriggerInteraction.Ignore))
                if (hit.transform != transform && !hit.transform.IsChildOf(transform)) { blocked = true; break; }
            if (blocked) continue;
            position = candidate;
            return true;
        }
        position = default;
        return false;
    }
    // Host: changes which slot is selected.
    [ServerRpc]
    private void SelectSlotServerRpc(int slot)
    {
        if (slot >= 0 && slot < HotbarItems.SlotCount && !GameplayInput.IsGhost(Team.IdOf(this)))
            SelectedSlot.Value = slot;
    }
    // Host: swaps two slots.
    [ServerRpc]
    private void SwapSlotsServerRpc(int from, int to)
    {
        if (GameplayInput.IsGhost(Team.IdOf(this)) || Slots.Count != HotbarItems.SlotCount ||
            from < 0 || to < 0 || from >= Slots.Count || to >= Slots.Count || from == to) return;
        byte item = Slots[from];
        Slots[from] = Slots[to];
        Slots[to] = item;
    }
    // Host: a player wants to pick an item up. Checks they are close enough and have a free slot.
    [ServerRpc]
    private void RequestPickupServerRpc(NetworkObjectReference reference)
    {
        if (GameplayInput.IsGhost(Team.IdOf(this)) || !reference.TryGet(out var obj) || !obj.IsSpawned) return;
        var pickup = obj.GetComponent<CubePickup>();
        if (pickup == null || !HotbarItems.IsValid(pickup.itemId)) return;
        Vector3 origin = transform.position + Vector3.up * 0.5f;
        Vector3 delta = obj.transform.position - origin;
        if (delta.magnitude > PickupRange + 0.5f || !WithinHeight(transform, obj.transform.position)) return;
        // Check world geometry, ignoring the player's own colliders.
        foreach (var hit in Physics.RaycastAll(origin, delta.normalized, delta.magnitude, ~0, QueryTriggerInteraction.Ignore))
            if (hit.transform != transform && !hit.transform.IsChildOf(transform) &&
                hit.collider.GetComponentInParent<CubePickup>() != pickup) return;
        if (!TryAddOnServer(pickup.itemId)) return;
        // The host handles requests one at a time, so two players can never both get the same item.
        obj.Despawn(!obj.InScenePlaced);
    }
    // Host: put everything this body carries on the floor beside it (a bot whose possession ended, or that is
    // being taken out of the game).
    public void ServerDropEverything()
    {
        if (!IsServer || Slots == null || pickupPrefabs == null) return;
        for (int i = 0; i < Slots.Count; i++)
        {
            byte item = Slots[i];
            if (!HotbarItems.IsValid(item)) continue;
            Slots[i] = HotbarItems.Empty;
            if (pickupPrefabs.Length < item || pickupPrefabs[item - 1] == null) continue;
            if (!TryFindDropPosition(out var position)) position = transform.position + Vector3.down * 0.7f;
            var dropped = Instantiate(pickupPrefabs[item - 1], position, Quaternion.identity);
            dropped.NetworkObject.Spawn(true);
        }
    }

    // Host: puts an item in the first free slot. Returns false if the hotbar is full.
    public bool TryAddOnServer(byte item)
    {
        if (!IsServer || !HotbarItems.IsValid(item)) return false;
        for (int i = 0; i < Slots.Count; i++)
            if (Slots[i] == HotbarItems.Empty) { Slots[i] = item; return true; }
        return false;
    }
}
