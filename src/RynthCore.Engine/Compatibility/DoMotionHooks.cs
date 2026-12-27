// ============================================================================
//  RynthCore.Engine - Compatibility/DoMotionHooks.cs
//
//  Tracks each door's (or lever's) last On/Off motion, for wobjectgetisdooropen[]:
//  STypeBool.OPEN in CBaseQualities is the creation state and isn't updated
//  when a door is animated open or closed.
//
//  Hooks CMotionInterp::move_to_interpreted_state, which the client runs for
//  every motion the server sends for an object, on creation as well. (Until
//  2026-12-25 this hooked CPhysicsObj::DoMotion, which only the player's own
//  key presses reach, so no door was ever recorded.)
// ============================================================================

using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using RynthCore.Engine.Hooking;

namespace RynthCore.Engine.Compatibility;

internal static class DoMotionHooks
{
    private const int MoveToStateFallbackVa = 0x005295D0;

    // int CMotionInterp::move_to_interpreted_state(InterpretedMotionState* state)
    private static readonly byte?[] MoveToStatePattern =
    [
        0x83, 0xEC, 0x2C, 0x57, 0x8B, 0xF9, 0x8B, 0x4F,
        0x08, 0x85, 0xC9, 0x75, 0x09, 0x33, 0xC0, 0x5F,
        0x83, 0xC4, 0x2C, 0xC2, 0x04, 0x00, 0x53, 0x8B,
        0x5C, 0x24, 0x38, 0x8B, 0x43, 0x04, 0x56, 0x89,
        0x47, 0x1C
    ];

    // Door motion commands (AC1Legacy Command enum)
    private const uint MotionOn  = 0x4000000B;
    private const uint MotionOff = 0x4000000C;

    private const int InterpPhysicsObjOffset = 0x8;    // CMotionInterp.physics_obj
    private const int PhysicsObjIdOffset = 0x8;        // CPhysicsObj.id
    private const int StateForwardCommandOffset = 0x8; // InterpretedMotionState.forward_command

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate int MoveToStateDelegate(IntPtr thisPtr, IntPtr statePtr);

    private static MoveToStateDelegate? _original;
    private static MoveToStateDelegate? _detour;
    private static bool _hookInstalled;
    private static string _statusMessage = "Not initialized.";

    private static readonly ConcurrentDictionary<uint, bool> _objectOnState = new();

    public static bool IsInstalled => _hookInstalled;
    public static string StatusMessage => _statusMessage;

    public static void Initialize()
    {
        if (_hookInstalled)
            return;

        if (!AcClientModule.TryReadTextSection(out AcClientTextSection textSection))
        {
            _statusMessage = "acclient.exe not available.";
            return;
        }

        var resolved = HookResolver.Resolve(textSection, "DoMotionHooks.MoveToInterpretedState",
            MoveToStatePattern, MoveToStateFallbackVa);
        if (!resolved.Success)
        {
            _statusMessage = $"Resolve failed ({resolved.Detail}).";
            return;
        }

        try
        {
            _detour = MoveToStateDetour;
            IntPtr detourPtr = Marshal.GetFunctionPointerForDelegate(_detour);
            _original = Marshal.GetDelegateForFunctionPointer<MoveToStateDelegate>(
                MinHook.HookCreate(resolved.Address, detourPtr));
            Thread.MemoryBarrier();
            MinHook.Enable(resolved.Address);

            _hookInstalled = true;
            _statusMessage = $"Hooked CMotionInterp::move_to_interpreted_state @ 0x{resolved.Address.ToInt32():X8}.";
            RynthLog.Compat($"DoMotionHooks: install ok.");
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
            RynthLog.Compat($"DoMotionHooks: install threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    public static bool TryGetObjectMotionOn(uint objectId, out bool isOn)
    {
        return _objectOnState.TryGetValue(objectId, out isOn);
    }

    private static int MoveToStateDetour(IntPtr thisPtr, IntPtr statePtr)
    {
        RecursionGuard.Tick("DoMotionHooks.MoveToInterpretedState");

        // The original reads all three pointers itself; it returns early without a physics object.
        try
        {
            uint motion = unchecked((uint)Marshal.ReadInt32(statePtr + StateForwardCommandOffset));
            if (motion == MotionOn || motion == MotionOff)
            {
                IntPtr physicsObj = Marshal.ReadIntPtr(thisPtr + InterpPhysicsObjOffset);
                uint objectId = physicsObj == IntPtr.Zero ? 0 : unchecked((uint)Marshal.ReadInt32(physicsObj + PhysicsObjIdOffset));
                if (objectId != 0)
                    _objectOnState[objectId] = motion == MotionOn;
            }
        }
        catch { }

        return _original!(thisPtr, statePtr);
    }
}
