using System;
using System.Runtime.InteropServices;
using System.Threading;
using RynthCore.Engine.Hooking;
using RynthCore.Engine.Plugins;

namespace RynthCore.Engine.Compatibility;

internal static class UpdateObjectInventoryHooks
{
    private const int UpdateObjectInventoryExpectedVa = 0x0055A190;
    // Verified unique + lands at 0x0055A190 offline (tools/pe_pattern.py).
    private static readonly byte?[] UpdateObjectInventoryPattern =
    [
        0x8B, 0x44, 0x24, 0x04, 0x50, 0xE8, null, null, null, null, 0x8B, 0x4C
    ];

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate void UpdateObjectInventoryDelegate(IntPtr thisPtr, uint objectId, IntPtr newInventory);

    private static UpdateObjectInventoryDelegate? _originalUpdateObjectInventory;
    private static UpdateObjectInventoryDelegate? _updateObjectInventoryDetour;
    private static IntPtr _targetAddress;
    private static string _statusMessage = "Not probed yet.";

    public static bool IsInstalled { get; private set; }
    public static string StatusMessage => _statusMessage;

    public static void Initialize()
    {
        if (IsInstalled)
            return;

        if (!AcClientModule.TryReadTextSection(out AcClientTextSection textSection))
        {
            _statusMessage = "acclient.exe not available.";
            return;
        }

        try
        {
            int updateFuncOff = ResolveUpdateObjectInventoryOffset(textSection, out bool updateUsedScan);
            if (updateFuncOff < 0)
            {
                _statusMessage = "ACCObjectMaint::UpdateObjectInventory unresolved.";
                RynthLog.Compat($"Compat: update-object-inventory hook failed - {_statusMessage}");
                return;
            }

            _targetAddress = new IntPtr(textSection.TextBaseVa + updateFuncOff);
            _updateObjectInventoryDetour = UpdateObjectInventoryDetour;
            IntPtr detourPtr = Marshal.GetFunctionPointerForDelegate(_updateObjectInventoryDetour);
            _originalUpdateObjectInventory = Marshal.GetDelegateForFunctionPointer<UpdateObjectInventoryDelegate>(
                MinHook.HookCreate(_targetAddress, detourPtr));
            Thread.MemoryBarrier();
            MinHook.Enable(_targetAddress);

            IsInstalled = true;
            _statusMessage =
                $"Hooked ACCObjectMaint::UpdateObjectInventory @ 0x{_targetAddress.ToInt32():X8}" +
                $"{(updateUsedScan ? " (pattern)" : string.Empty)}.";
            RynthLog.Verbose($"Compat: update-object-inventory hook ready - {_statusMessage}");
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
            RynthLog.Compat($"Compat: update-object-inventory hook failed - {ex.Message}");
        }
    }

    private static int ResolveUpdateObjectInventoryOffset(AcClientTextSection textSection, out bool usedPatternScan)
    {
        usedPatternScan = false;

        HookResolver.ResolveResult resolved = HookResolver.Resolve(
            textSection, "UpdateInventory.UpdateObjectInventory", UpdateObjectInventoryPattern, UpdateObjectInventoryExpectedVa);
        if (!resolved.Success)
            return -1;

        usedPatternScan = resolved.Source == HookResolver.ResolveSource.PatternScan;
        return resolved.Address.ToInt32() - textSection.TextBaseVa;
    }

    private static void UpdateObjectInventoryDetour(IntPtr thisPtr, uint objectId, IntPtr newInventory)
    {
        _originalUpdateObjectInventory!(thisPtr, objectId, newInventory);

        // Deep-audit finding #12 (2026-06-18): every sibling server-dispatch
        // detour (UpdateObjectServerDispatchHooks, VectorUpdateServerDispatchHooks,
        // SmartBoxHooks) wraps its queue call; this one didn't — an escaping
        // throw here (e.g. OOM during the queue's lock+Enqueue) fail-fasts the
        // client. Call-through stays outside the try, matching the fix note.
        try
        {
            if (objectId != 0)
                PluginManager.QueueUpdateObjectInventory(objectId);
            InventoryModel.MarkDirty();   // Inventory panel: capture again soon (one volatile write)
        }
        catch { }
    }

    public static unsafe int GetContainerContents(uint containerId, uint* itemIds, int maxCount)
    {
        if (itemIds == null || maxCount <= 0)
            return 0;

        return GetContainerContents(containerId, new Span<uint>(itemIds, maxCount));
    }

    private static int GetContainerContents(uint containerId, Span<uint> itemIds)
    {
        if (containerId == 0 || itemIds.Length == 0)
            return 0;

        // Brute-force scan: iterate known object IDs and check containerID ownership.
        // The client's own contents list (CObjectInventory, by pointer) covers only containers it
        // has opened, so we scan all objects and match by ownership instead.
        return ScanByContainerId(containerId, itemIds);
    }

    /// <summary>
    /// Scan a range of object IDs and return those owned by the target container —
    /// either as a contained child (containerID match) OR as a wielded child
    /// (wielderID match). PublicWeenieDesc stores those as separate fields, so
    /// matching only on containerID misses wielded items (weapons, armor, ammo).
    /// Returning both keeps the plugin's container walk a single authoritative
    /// list of "everything the player owns right now."
    /// </summary>
    private static int ScanByContainerId(uint containerId, Span<uint> itemIds)
    {
        // Off AC's main thread (host GetContainerContentsFn on the plugin pump): one
        // pass over the main-thread PWD snapshot under a single lock, no AC memory.
        // Per-id TryGetObjectOwnershipInfo would serve the same snapshot but take the
        // lock once per id; the fixed-range fallback below (65k ids) is pointless
        // off-thread, so an empty snapshot just means "nothing yet".
        if (!MainThreadGuard.IsOnMainThread())
        {
            int n = ClientObjectHooks.CollectOwnedIdsFromSnapshot(containerId, itemIds);
            itemIds[..n].Sort();   // same ascending order as below
            return n;
        }

        // Check every object the client knows, from the identity snapshot. The old fixed
        // range stopped at 0x8000FFFF, but a server hands out ids well past that once it
        // has run a while, so newer items (and packs, with everything in them) were
        // invisible to the bot: no bundles to craft from, inventory lookups finding nothing.
        uint[] live = ClientObjectHooks.LiveObjectIds;
        if (live.Length > 0)
        {
            int found = 0;
            foreach (uint id in live)
            {
                if (found >= itemIds.Length) break;
                if (id == containerId) continue;
                if (!ClientObjectHooks.TryGetObjectOwnershipInfo(id, out uint c, out uint w, out _))
                    continue;
                if (c == containerId || w == containerId)
                    itemIds[found++] = id;
            }
            itemIds[..found].Sort();   // same ascending order the range scan gave
            return found;
        }

        int written = 0;

        // No snapshot yet: scan the first dynamic object range (0x80000001 – 0x8000FFFF)
        for (uint id = 0x80000001; id <= 0x8000FFFF && written < itemIds.Length; id++)
        {
            if (id == containerId) continue;
            if (!ClientObjectHooks.TryGetObjectOwnershipInfo(id, out uint cid, out uint wid, out _))
                continue;
            if (cid == containerId || wid == containerId)
                itemIds[written++] = id;
        }

        return written;
    }
}
