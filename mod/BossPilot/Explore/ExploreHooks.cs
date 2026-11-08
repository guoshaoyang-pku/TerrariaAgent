using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace BossPilot.Explore;

/// <summary>Routes the pilot's per-tick controls and damage events to the running exploration job.</summary>
public sealed class ExplorePilot : ModPlayer
{
    /// <summary>Run/jump stats exactly as this tick's HorizontalMovement uses them.</summary>
    public MoveStats Stats { get; private set; }

    public override void PostUpdateRunSpeeds()
    {
        if (Player.whoAmI == Main.myPlayer && ExploreHooks.Active) Stats = MoveStats.Capture(Player);
    }

    // SetControls, not PreUpdate: Player.Update resets controls from input between the two.
    public override void SetControls()
    {
        if (Player.whoAmI != Main.myPlayer) return;
        if (Common.Headless.KernelFork.Active)
        {
            Common.Headless.KernelFork.Control(Player);
            return;
        }
        ExploreRunner.Current?.Control(Player);
        Campaign.CampaignRunner.Current?.Control(Player);
    }

    public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
    {
        if (Common.Headless.KernelFork.Active) return;
        if (Player.whoAmI != Main.myPlayer) return;
        ExploreRunner.Current?.NoteHit(target, damageDone);
        Campaign.CampaignRunner.Current?.NoteHit(target, damageDone);
    }

    public override void OnHitNPCWithProj(Projectile proj, NPC target, NPC.HitInfo hit, int damageDone)
    {
        if (Common.Headless.KernelFork.Active) return;
        if (Player.whoAmI == Main.myPlayer) Campaign.CampaignRunner.Current?.NoteStruck(proj, target);
    }

    public override void OnHitNPCWithItem(Item item, NPC target, NPC.HitInfo hit, int damageDone)
    {
        if (Common.Headless.KernelFork.Active) return;
        if (Player.whoAmI != Main.myPlayer) return;
        ExploreRunner.Current?.NoteMelee(damageDone);
        Campaign.CampaignRunner.Current?.NoteMelee(damageDone);
    }

    public override void OnHurt(Player.HurtInfo info)
    {
        if (Player.whoAmI != Main.myPlayer) return;
        var src = info.DamageSource;
        string what = src.SourceNPCIndex >= 0 ? "npc " + Lang.GetNPCNameValue(Main.npc[src.SourceNPCIndex].type)
            : src.SourceProjectileType > 0 ? "proj " + ProjectileID.Search.GetName(src.SourceProjectileType)
            : src.SourceOtherIndex == 3 ? "tile " + TileID.Search.GetName(Math.Max(0, Collision.HurtTiles(Player.position, Player.width, Player.height, Player).type))
            : src.SourceOtherIndex == 0 ? "fall"
            : src.SourceOtherIndex >= 0 ? "other " + src.SourceOtherIndex : "?";
        if (Common.Headless.KernelFork.Active)
        {
            Common.Headless.KernelFork.NoteHurt(info.Damage, what);
            return;
        }
        ExploreRunner.Current?.NoteHurt(info.Damage, what);
        Campaign.CampaignRunner.Current?.NoteHurt(info.Damage, what);
    }
}

/// <summary>Spawn switch and dig counter for exploration jobs; inert unless one is running.</summary>
public sealed class ExploreHooks : ModSystem
{
    /// <summary>An exploration or campaign job is running (the pilot plays the natural world).</summary>
    public static bool Active => ExploreRunner.Current != null || Campaign.CampaignRunner.Current != null;

    public override void Load()
    {
        On_NPC.SpawnNPC += orig =>
        {
            if (ExploreRunner.Current is { SpawnsEnabled: false } || Campaign.CampaignRunner.Current is { SpawnsEnabled: false }) return;
            orig();
        };
        // Melee on a dedicated server: Player.ItemCheck_ApplyUseStyle_Inner returns at once when Main.dedServ, so
        // Player.itemLocation stays (0, 0) and every swing's hitbox (ItemCheck_GetMeleeHitbox, built at
        // itemLocation) sits at the world origin: swords never connect. During exploration jobs the swing branch
        // (useStyle 1, plain arithmetic on the held frame) runs as in a client, with the item's own size as the
        // frame, since Item.GetDrawHitbox has no textures on a server.
        On_Item.GetDrawHitbox += (orig, type, user) =>
            Main.dedServ && Active && ContentSamples.ItemsByType.TryGetValue(type, out Item it)
                ? new Microsoft.Xna.Framework.Rectangle(0, 0, it.width, it.height)
                : orig(type, user);
        // Not while the hardmode conversion runs on its worker thread (WorldGen.smCallBack): with dedServ false
        // there its WorldGen.UpdateMapTile reads Main.Map, which a server never builds (cr3_wof: every Wall of
        // Flesh kill crashed the server while the pilot swung at the underworld's enemies).
        On_Player.ItemCheck_ApplyUseStyle_Inner += (orig, self, mountOffset, sItem, frame) =>
        {
            if (!Main.dedServ || !Active || sItem.useStyle != ItemUseStyleID.Swing || WorldGen.IsGeneratingHardMode)
            {
                orig(self, mountOffset, sItem, frame);
                return;
            }
            Main.dedServ = false;
            try { orig(self, mountOffset, sItem, frame); }
            finally { Main.dedServ = true; }
        };
        On_Player.PickTile += (orig, self, x, y, pickPower) =>
        {
            bool had = Main.tile[x, y].HasTile;
            orig(self, x, y, pickPower);
            if (had && !Main.tile[x, y].HasTile && self.whoAmI == Main.myPlayer) ExploreRunner.Current?.NoteDug();
        };
    }

    public override void Unload()
    {
        JumpTemplates.Reset();
        Landmarks.Reset();
    }
}
