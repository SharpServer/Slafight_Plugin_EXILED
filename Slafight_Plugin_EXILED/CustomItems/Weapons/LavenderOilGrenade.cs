using System;
using System.Collections.Generic;
using System.Linq;
using AdminToys;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Map;
using InventorySystem.Items;
using InventorySystem.Items.ThrowableProjectiles;
using LabApi.Events.Arguments.PlayerEvents;
using Mirror;
using PlayerRoles;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using MapHandlers = Exiled.Events.Handlers.Map;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

public sealed class LavenderOilGrenade : CustomItem
{
    protected override string PickupSchematicName => "Item_LavenderOil";
    protected override bool UseSchematicPickupProxy => true;
    protected override bool ForcePickupUprightOnLanding => true;
    private ushort projectileSerial;
    public override string Name => "ラベンダーの精油";
    public override string Description => "着弾地点に香りを残し、SCP-049を鎮静化する。";
    public override ItemType BaseType => ItemType.GrenadeFlash;
    public override bool IgnoreCategoryLimits => true;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.7f, 0.5f, 1f);
    protected override void RegisterEvents() { MapHandlers.ExplodingGrenade += Explode; base.RegisterEvents(); }
    protected override void UnregisterEvents() { MapHandlers.ExplodingGrenade -= Explode; base.UnregisterEvents(); }
    protected override void OnTrackingStopped() { projectileSerial = 0; base.OnTrackingStopped(); }
    protected override void OnProjectileThrown(PlayerThrewProjectileEventArgs ev)
    {
        projectileSerial = ev.Projectile?.Serial ?? Serial;
        ImpactFuse.Attach(ev.Projectile?.Base as TimeGrenade);
    }
    private void Explode(ExplodingGrenadeEventArgs ev)
    {
        if (ev.Projectile == null || (!Check(ev.Projectile.Serial) && ev.Projectile.Serial != projectileSerial)) return;
        ev.TargetsToAffect.Clear();
        Scp049SedationGauge.Burst(ev.Projectile.Position);
    }
}

// 最初の衝突で通常の信管を短縮し、既存の爆発イベントを通す。
internal sealed class ImpactFuse : MonoBehaviour
{
    private bool triggered;
    internal static void Attach(TimeGrenade projectile)
    {
        if (projectile != null) projectile.gameObject.AddComponent<ImpactFuse>();
    }
    private void OnCollisionEnter(Collision collision)
    {
        if (triggered || !NetworkServer.active) return;
        triggered = true;
        if (GetComponent<TimeGrenade>() is { } grenade)
            grenade.TargetTime = Math.Min(grenade.TargetTime, NetworkTime.time + 0.15);
    }
}

internal static class Scp049SedationGauge
{
    private sealed class Session
    {
        public int Life;
        public float Value;
        public float LastExposure;
    }
    private sealed class Area
    {
        public Vector3 Position;
        public float Ends;
        public float VisualEnds;
        public SchematicObject Visual;
        public LightSourceToy Light;
        public float InitialLightIntensity;
    }
    private static readonly Dictionary<uint, Session> Sessions = new();
    private static readonly List<Area> Areas = new();
    private static bool running;
    internal static void Burst(Vector3 point)
    {
        if (!running)
        {
            running = true;
            RoundScope.Current.RunLoop(0.25f, Tick);
            RoundScope.Current.OnEnd(Clear);
        }
        float now = Time.time;
        var area = new Area { Position = point, Ends = now + 12f, VisualEnds = now + 12.6f };
        try
        {
            if (SchematicSpawner.TrySpawnMovable("Fx_LavenderMist", point, Vector3.zero, out area.Visual) && area.Visual != null)
            {
                area.Light = area.Visual.GetComponentInChildren<LightSourceToy>(true);
                if (area.Light != null)
                    area.InitialLightIntensity = area.Light.NetworkLightIntensity;
            }
        }
        catch (Exception e) { Log.Debug($"ラベンダーの霧を生成できません: {e.Message}"); }
        Areas.Add(area);
        foreach (Player player in Player.List.ToArray())
            if (Valid(player) && Vector3.Distance(player.Position, point) <= 1.2f)
                Add(player, 30f);
    }
    private static bool Valid(Player player) => player.IsSafePlayer() && player.IsAlive && player.Role.Type == RoleTypeId.Scp049;
    private static void Add(Player player, float amount)
    {
        uint id = player.NetId;
        if (!Sessions.TryGetValue(id, out Session session) || session.Life != player.LifeIdentifier)
            Sessions[id] = session = new Session { Life = player.LifeIdentifier };
        session.LastExposure = Time.time;
        session.Value = Mathf.Min(100f, session.Value + amount);
        if (session.Value < 100f) return;
        Sessions.Remove(id);
        player.Kill("ラベンダーの精油で鎮静化され、再収容された");
        if (!player.IsAlive)
            Exiled.API.Features.Cassie.MessageTranslated("SCP 0 4 9 CONTAINEDSUCCESSFULLY", "SCP-049は正常に再収容されました。", true);
    }
    private static void Tick()
    {
        float now = Time.time;
        foreach (Area area in Areas.ToArray())
        {
            if (now >= area.VisualEnds)
            {
                if (area.Visual != null)
                    area.Visual.Destroy();
                Areas.Remove(area);
                continue;
            }

            // 終盤 2 秒間で霧のライトを滑らかにフェードアウトさせる（パーティクル側も 10s で放出終了し自然消滅する）
            if (area.Light != null && now >= area.Ends - 2f)
            {
                float t = Mathf.Clamp01((area.Ends - now) / 2f);
                area.Light.NetworkLightIntensity = area.InitialLightIntensity * t;
            }
        }
        var valid = Player.List.Where(Valid).ToArray();
        foreach (uint id in Sessions.Keys.ToArray())
            if (!valid.Any(p => p.NetId == id && p.LifeIdentifier == Sessions[id].Life)) Sessions.Remove(id);
        foreach (Player player in valid)
        {
            float rate = 0f;
            foreach (Area area in Areas)
            {
                if (now >= area.Ends) continue;
                float distance = Vector3.Distance(player.Position, area.Position);
                if (distance <= 4f) rate += 5f + 5f * (1f - distance / 4f);
            }
            if (rate > 0f)
            {
                Add(player, rate * 0.25f);
                if (!Valid(player)) continue;
                player.EnableEffect(EffectType.Slowness, 20, 0.5f);
            }
            if (!Sessions.TryGetValue(player.NetId, out Session session)) continue;
            if (rate == 0f && now - session.LastExposure >= 5f) session.Value = Mathf.Max(0f, session.Value - 0.75f);
            if (session.Value <= 0f) { Sessions.Remove(player.NetId); continue; }
            string text = $"SCP-049 鎮静度: {Mathf.RoundToInt(session.Value)}%";
            if (CustomRole.Of(player) is CustomRoles.SCPs.Scp049 doctor) doctor.ShowSedation(text);
            else EffectedInfoTextProvider.Set(player, text, 0.6f);
            foreach (Player human in Player.List)
                if (human.IsSafePlayer() && human.IsAlive && human.IsHuman && Vector3.Distance(human.Position, player.Position) <= 15f)
                    EffectedInfoTextProvider.Set(human, text, 0.6f);
        }
    }
    private static void Clear()
    {
        foreach (Area area in Areas) area.Visual?.Destroy();
        Areas.Clear();
        Sessions.Clear();
        running = false;
    }
}
