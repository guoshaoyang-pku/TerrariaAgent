using System.Collections.Generic;
using Terraria;
using Terraria.ModLoader;

namespace BossPilot.Common.Movement;

/// <summary>
/// The bottle extra jumps (ExtraJumpLoader, 1.4.4.9): a jump pressed in the air takes the first
/// available one in the fixed order Sandstorm, Blizzard, Fart, Tsunami, Cloud and sets
/// Player.jump to jumpHeight x its multiplier (3, 1.5, 2, 1.25, 0.75) at jumpSpeed; landing
/// refreshes all of them. Mount jumps are left out (the planners fight on foot), and so are the
/// Flippers (water only). Because they are taken in order, a model need only carry how many are used.
/// </summary>
public static class Bottles
{
    private static bool Counts(ExtraJump j) => j != ExtraJump.Flipper && j != ExtraJump.BasiliskMount && j != ExtraJump.GoatMount
                                               && j != ExtraJump.SantankMount && j != ExtraJump.UnicornMount;

    /// <summary>Duration multipliers of the pilot's enabled bottle jumps, in the order they are taken.</summary>
    public static float[] Of(Player p)
    {
        var d = new List<float>();
        foreach (ExtraJump j in ExtraJumpLoader.OrderedJumps)
            if (Counts(j) && p.GetJumpState(j).Enabled) d.Add(j.GetDurationMultiplier(p));
        return d.ToArray();
    }

    /// <summary>How many of them are used since the pilot last landed.</summary>
    public static byte Used(Player p)
    {
        byte n = 0;
        foreach (ExtraJump j in ExtraJumpLoader.OrderedJumps)
            if (Counts(j) && p.GetJumpState(j).Enabled && !p.GetJumpState(j).Available) n++;
        return n;
    }

    /// <summary>
    /// The jump key for a pilot that wants to climb: held through a jump, then released for one
    /// tick in the air whenever a bottle is left, so the next press takes it (JumpMovement only
    /// starts a jump on a fresh press). Wings take over once the bottles are spent. Planners and
    /// the controller both call this, so the model sees the same key as the game.
    /// </summary>
    public static bool Climb(bool ground, int jump, bool released, int used, int count) =>
        ground || jump > 0 || used >= count || released;
}
