using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

public class HotbarInventory : NetworkBehaviour
{
    public NetworkList<byte> Slots;
    public readonly NetworkVariable<int> SelectedSlot = new NetworkVariable<int>(0);
    public const float PickupRange = 3.5f;
    [SerializeField] private CubePickup[] pickupPrefabs;
    public CubePickup Target { get; private set; }
    public byte SelectedItem => Slots != null && Slots.Count == HotbarItems.SlotCount ? Slots[SelectedSlot.Value] : (byte)0;
    private Camera view;
    private GameObject hud;

    private void Awake() => Slots = new NetworkList<byte>();
    public override void OnNetworkSpawn()
    {
        if (IsServer && Slots.Count == 0)
            for (int i = 0; i < HotbarItems.SlotCount; i++) Slots.Add(HotbarItems.Empty);
        if (!IsOwner) return;
        view = GetComponentInChildren<PlayerLook>(true)?.GetComponent<Camera>();
        hud = new GameObject("Hotbar and Voice HUD");
        DontDestroyOnLoad(hud);
        hud.AddComponent<HotbarHUD>().Initialize(this);
    }
    public override void OnNetworkDespawn()
    {
        if (hud != null) Destroy(hud);
    }
    private void Update()
    {
        if (!IsOwner || !IsSpawned) return;
        Target = null;
        if (GameplayInput.Blocked || GameplayInput.IsGhost(OwnerClientId)) return;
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
        if (Target != null && keyboard != null && keyboard.eKey.wasPressedThisFrame)
            RequestPickupServerRpc(new NetworkObjectReference(Target.NetworkObject));
        if (keyboard != null && keyboard.gKey.wasPressedThisFrame) DropSelected();
    }
    public void SelectSlot(int slot)
    {
        if (IsOwner && IsSpawned) SelectSlotServerRpc(HotbarItems.WrapSlot(slot));
    }
    public void SwapSlots(int from, int to)
    {
        if (IsOwner && IsSpawned) SwapSlotsServerRpc(from, to);
    }
    public void DropSelected()
    {
        if (IsOwner && IsSpawned && !GameplayInput.Blocked) DropSelectedServerRpc();
    }
    [ServerRpc]
    private void DropSelectedServerRpc()
    {
        if (GameplayInput.IsGhost(OwnerClientId) || !HotbarItems.IsValid(SelectedItem) ||
            pickupPrefabs == null || pickupPrefabs.Length < SelectedItem || pickupPrefabs[SelectedItem - 1] == null ||
            !TryFindDropPosition(out var position)) return;
        var dropped = Instantiate(pickupPrefabs[SelectedItem - 1], position, Quaternion.identity);
        dropped.NetworkObject.Spawn(true);
        Slots[SelectedSlot.Value] = HotbarItems.Empty;
    }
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
    [ServerRpc]
    private void SelectSlotServerRpc(int slot)
    {
        if (slot >= 0 && slot < HotbarItems.SlotCount && !GameplayInput.IsGhost(OwnerClientId))
            SelectedSlot.Value = slot;
    }
    [ServerRpc]
    private void SwapSlotsServerRpc(int from, int to)
    {
        if (GameplayInput.IsGhost(OwnerClientId) || Slots.Count != HotbarItems.SlotCount ||
            from < 0 || to < 0 || from >= Slots.Count || to >= Slots.Count || from == to) return;
        byte item = Slots[from];
        Slots[from] = Slots[to];
        Slots[to] = item;
    }
    [ServerRpc]
    private void RequestPickupServerRpc(NetworkObjectReference reference)
    {
        if (GameplayInput.IsGhost(OwnerClientId) || !reference.TryGet(out var obj) || !obj.IsSpawned) return;
        var pickup = obj.GetComponent<CubePickup>();
        if (pickup == null || !HotbarItems.IsValid(pickup.itemId)) return;
        Vector3 origin = transform.position + Vector3.up * 0.5f;
        Vector3 delta = obj.transform.position - origin;
        if (delta.magnitude > PickupRange + 0.5f) return;
        // Check world geometry, ignoring the player's own colliders.
        foreach (var hit in Physics.RaycastAll(origin, delta.normalized, delta.magnitude, ~0, QueryTriggerInteraction.Ignore))
            if (hit.transform != transform && !hit.transform.IsChildOf(transform) &&
                hit.collider.GetComponentInParent<CubePickup>() != pickup) return;
        if (!TryAddOnServer(pickup.itemId)) return;
        // Server serialization makes two simultaneous pickup requests atomic.
        obj.Despawn(!obj.InScenePlaced);
    }
    public bool TryAddOnServer(byte item)
    {
        if (!IsServer || !HotbarItems.IsValid(item)) return false;
        for (int i = 0; i < Slots.Count; i++)
            if (Slots[i] == HotbarItems.Empty) { Slots[i] = item; return true; }
        return false;
    }
}
