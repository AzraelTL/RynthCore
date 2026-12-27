using RynthCore.Engine.Compatibility;

namespace PreCastStopTests;

/// <summary>
/// The pre-cast stop (PreCastStopRules.cs). Flight 63260: runs of projectile casts that never
/// landed each began with a stop burst in a cast's frame; FreeHandsAndCastSpell's own
/// MaybeStopCompletely is one of those stops whenever the player has control.
/// </summary>
internal static class Program
{
    private static int _checks, _failed;

    private static int Main()
    {
        // Server in control (after a cast's server turn): no stop would ride, cast at once.
        Check(PreCastStopRules.Decide(1, false, 0, 0) == PreCastStep.CastNow, "server in control: cast now");
        // Unknown state: as before.
        Check(PreCastStopRules.Decide(-1, false, 0, 0) == PreCastStep.CastNow, "unreadable: cast now (old behavior)");
        // Player in control: send the stop first, never the cast in the same tick.
        Check(PreCastStopRules.Decide(0, false, 0, 0) == PreCastStep.SendStop, "player in control: the stop goes first");
        // Stop sent: wait for the answer.
        Check(PreCastStopRules.Decide(0, true, 0, 0) == PreCastStep.Wait, "stop sent, no answer: wait");
        Check(PreCastStopRules.Decide(0, true, 0, PreCastStopRules.EchoMaxMs - 1) == PreCastStep.Wait, "still waiting 1 ms before the limit");
        // Answered: cast without the cast's own stop.
        Check(PreCastStopRules.Decide(0, true, 1, 120) == PreCastStep.CastWithoutStop, "answered: cast, no stop in its frame");
        // Control state is not re-read once the stop is out (the answer may be a server motion).
        Check(PreCastStopRules.Decide(1, true, 1, 120) == PreCastStep.CastWithoutStop, "answered, server took control meanwhile: still no stop");
        // No answer in time: cast anyway (never park a cast), still without a second stop.
        Check(PreCastStopRules.Decide(0, true, 0, PreCastStopRules.EchoMaxMs) == PreCastStep.CastWithoutStop, "no answer in 750 ms: cast anyway");

        MotionKeys();

        Console.WriteLine($"{_checks} check(s), {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>MotionKeyRules, run against a stand-in for the client's list of held keys.</summary>
    private static void MotionKeys()
    {
        const uint forward = 0x45000005, back = 0x45000006, left = 0x6500000E, right = 0x6500000D;
        Check(MotionKeyRules.ListOf(forward) == MotionKeyList.Forward && MotionKeyRules.ListOf(back) == MotionKeyList.Forward, "forward and back share a list");
        Check(MotionKeyRules.ListOf(left) == MotionKeyList.Turn && MotionKeyRules.ListOf(right) == MotionKeyList.Turn, "turns");
        Check(MotionKeyRules.ListOf(0x6500000F) == MotionKeyList.SideStep && MotionKeyRules.ListOf(0x65000010) == MotionKeyList.SideStep, "side steps");
        Check(MotionKeyRules.ListOf(0x41000003) == MotionKeyList.None && MotionKeyRules.ListOf(0x85000001) == MotionKeyList.None, "a stance and the run key are in no list");

        var held = new List<uint>();
        var ours = new HashSet<uint>();
        int calls = 0;
        bool server = false, overridden = false;
        void Set(uint m, bool on)
        {
            var step = MotionKeyRules.Decide(on, MotionKeyRules.ListOf(m), held.Contains(m) ? 1 : 0, ours.Contains(m), server, overridden);
            if (on) ours.Add(m); else ours.Remove(m);
            if (step == MotionKeyStep.Nothing) return;
            if (step == MotionKeyStep.ReleaseThenPress) { calls++; held.Remove(m); }
            calls++;
            if (on) held.Add(m); else held.Remove(m);
        }

        Set(left, false); Set(right, false);
        Check(calls == 0, "letting go of turns nobody holds: the client isn't called");
        Set(forward, true); Set(forward, true); Set(forward, true);
        Check(calls == 1 && held.Count == 1, "forward on three times: one press");
        Set(forward, false);
        Check(calls == 2 && held.Count == 0, "one off stops it");

        Set(left, true); held.Clear();          // the window lost focus: the client dropped every key
        calls = 0; Set(left, true);
        Check(calls == 1 && held.Count == 1, "dropped by the client: on presses it again");
        held.Clear(); calls = 0; Set(left, false);
        Check(calls == 0, "dropped by the client: off has nothing to do");

        Set(forward, true); server = true; calls = 0; Set(forward, true);
        Check(calls == 2 && held.Count == 1, "the server took over: pressed again, still one entry");
        server = false; overridden = true; calls = 0; Set(forward, true);
        Check(calls == 2 && held.Count == 1, "autorun or a pose in front: pressed again, still one entry");
        Set(left, true); calls = 0; Set(left, true);
        Check(calls == 0, "autorun doesn't matter to a held turn");
        overridden = false; Set(forward, false); Set(left, false);

        held.Add(forward); calls = 0; Set(forward, true);   // the player holds the key too
        Check(calls == 1 && held.Count == 2, "the player's own key: ours is added beside it");
        Set(forward, false);
        Check(held.Count == 1, "our off leaves the player's");

        int rightHeld = MotionKeyRules.Bit(right);
        Check(MotionKeyRules.SurelyNotHeld(0, right) && MotionKeyRules.SurelyNotHeld(rightHeld, left), "nobody holds it: known");
        Check(!MotionKeyRules.SurelyNotHeld(rightHeld, right), "the player holds it: a release matters");
        Check(!MotionKeyRules.SurelyNotHeld(-1, right) && !MotionKeyRules.SurelyNotHeld(0, 0x41000003), "no sample, or not a movement key: not known");
        Check(MotionKeyRules.Sampled.Select(MotionKeyRules.Bit).Distinct().Count() == MotionKeyRules.Sampled.Length, "a bit each");

        Check(MotionKeyRules.Decide(false, MotionKeyList.Turn, -1, false, false, false) == MotionKeyStep.Send, "list unreadable: send, as before");
        Check(MotionKeyRules.Decide(true, MotionKeyList.None, 0, true, false, false) == MotionKeyStep.Send, "a stance is always sent");
    }

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"[FAIL] {what}");
    }
}
