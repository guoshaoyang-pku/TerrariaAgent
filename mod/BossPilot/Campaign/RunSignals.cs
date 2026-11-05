using System;
using System.IO;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;

namespace BossPilot.Campaign;

/// <summary>
/// The issue ledger's kinds as they happen (scripts/issues.py reads the same things after the run): out/events.jsonl gets a stall when
/// the body has stayed in a 6-tile box for 20 s with a step under way, and again every 20 s while it lasts, and a harm event for
/// every hit, by source. Logging only: nothing reacts to them yet.
/// </summary>
internal sealed class RunSignals(string outDir)
{
    private const int StallTicks = 1200, Box = 6;
    private readonly string path = Path.Combine(outDir, "events.jsonl");
    private Vector2 anchor;
    private uint anchorTick;
    private string step;

    private void Write(object e)
    {
        try { File.AppendAllText(path, JsonSerializer.Serialize(e) + "\n"); }
        catch (IOException) { }
    }

    /// <summary>Once a second.</summary>
    public void Tick(Player p, string label, string mode)
    {
        uint now = Main.GameUpdateCount;
        Vector2 at = p.Center / 16f;
        if (label != step || Math.Abs(at.X - anchor.X) > Box || Math.Abs(at.Y - anchor.Y) > Box)
        {
            (step, anchor, anchorTick) = (label, at, now);
            return;
        }
        if (now - anchorTick < StallTicks) return;
        Write(new { kind = "stall", step = label, tick = now, seconds = (now - anchorTick) / 60, cause = mode, x = (int)at.X, y = (int)at.Y });
        anchorTick = now;
    }

    public void Hurt(string label, int damage, string source, Player p) =>
        Write(new { kind = "harm", step = label, tick = Main.GameUpdateCount, damage, cause = source, life = p.statLife, x = (int)(p.Center.X / 16), y = (int)(p.Center.Y / 16) });
}
