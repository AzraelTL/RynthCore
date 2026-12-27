namespace RynthCore.Engine.Compatibility;

// ============================================================================
//  SetMotion works the client's key-press path (2026-12-25). Two things in it cost us:
//
//   * a release of a key that isn't held still sends the server a MoveToState (unless the server
//     is moving the character). A week of logs had 15,336 "turn off" calls and no "turn on";
//   * every press adds an entry to the client's list of held keys, and a release takes one away,
//     so a motion switched on three times (a meta that repeats setmotion) kept going after one off.
//
//  So SetMotion looks at that list first. Pure decision code (no AC access); the tests in
//  tools/PreCastStopTests compile it on its own.
// ============================================================================

internal enum MotionKeyList { None, Forward, Turn, SideStep }

internal enum MotionKeyStep
{
    /// <summary>Pass the call to the client, as before.</summary>
    Send,
    /// <summary>The client already has it that way: nothing to do.</summary>
    Nothing,
    /// <summary>Release our earlier press first, then press again, so one entry stays.</summary>
    ReleaseThenPress,
}

internal static class MotionKeyRules
{
    /// <summary>The list of held keys the client keeps this motion in; None for the ones it doesn't list (stances, emotes).</summary>
    public static MotionKeyList ListOf(uint motion) => motion switch
    {
        0x6500000D or 0x6500000E => MotionKeyList.Turn,
        0x6500000F or 0x65000010 => MotionKeyList.SideStep,
        _ when (motion & 0x40000000) != 0 && (motion & 0x04000000) != 0 => MotionKeyList.Forward,
        _ => MotionKeyList.None,
    };

    /// <summary>The movement keys the engine samples every frame (<see cref="Bit"/>), so a caller off AC's
    /// main thread can be told whether a release has anything to let go of.</summary>
    public static readonly uint[] Sampled = { 0x6500000D, 0x6500000E, 0x6500000F, 0x65000010, 0x45000005, 0x45000006 };

    /// <summary>The motion's bit in a sample; 0 for one that isn't sampled.</summary>
    public static int Bit(uint motion)
    {
        int i = System.Array.IndexOf(Sampled, motion);
        return i < 0 ? 0 : 1 << i;
    }

    /// <summary>True only when the sample says for sure that nobody holds the motion (-1: no sample).</summary>
    public static bool SurelyNotHeld(int sample, uint motion) => sample >= 0 && Bit(motion) != 0 && (sample & Bit(motion)) == 0;

    /// <param name="on">press or release</param>
    /// <param name="list">where the client keeps the motion</param>
    /// <param name="held">1 in the client's list, 0 not, -1 can't be read</param>
    /// <param name="ours">the engine pressed it and has not released it</param>
    /// <param name="serverControl">the server is moving the character (a press takes control back)</param>
    /// <param name="forwardOverridden">autorun, or a pose, stands in front of the forward keys (a press ends it)</param>
    public static MotionKeyStep Decide(bool on, MotionKeyList list, int held, bool ours, bool serverControl, bool forwardOverridden)
    {
        if (list == MotionKeyList.None || held < 0) return MotionKeyStep.Send;
        if (!on) return held == 0 ? MotionKeyStep.Nothing : MotionKeyStep.Send;
        if (held == 0 || !ours) return MotionKeyStep.Send;
        bool pressMatters = serverControl || (list == MotionKeyList.Forward && forwardOverridden);
        return pressMatters ? MotionKeyStep.ReleaseThenPress : MotionKeyStep.Nothing;
    }
}
