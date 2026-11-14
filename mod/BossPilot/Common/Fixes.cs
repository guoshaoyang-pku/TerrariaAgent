using System;

namespace BossPilot.Common;

/// <summary>
/// Env BOSSPILOT_FIX_OFF: letters of fixes to run without, for paired before/after benches on one build (tour fixes of
/// 2026-11-15: a = stop let-go by travel seconds and re-priced after a broken chain, b = a leg skipped after the same death
/// twice, c = drown reflex steered every tick and dropping air it cannot breathe, d = every bottle jump in the motion model).
/// Unset: all on.
/// </summary>
public static class Fixes
{
    private static readonly string Off = Environment.GetEnvironmentVariable("BOSSPILOT_FIX_OFF") ?? "";

    public static bool On(char fix) => Off.IndexOf(fix) < 0;
}
