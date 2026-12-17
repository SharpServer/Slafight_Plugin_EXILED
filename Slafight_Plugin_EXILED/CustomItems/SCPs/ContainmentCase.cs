using System;
using System.Collections.Generic;
using System.Linq;
using AdminToys;
using CustomPlayerEffects;
using Exiled.API.Features;
using Exiled.API.Features.Roles;
using Exiled.Events.EventArgs.Player;
using Exiled.Events.EventArgs.Scp096;
using Exiled.Events.EventArgs.Scp173;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.PlayableScps.Scp096;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.SCPs;

public sealed class ContainmentCase : CustomUsableItem
{
    private const float StartRange = 3.5f;
    private const float CompletionRange = 4.5f;
    private const float PanelDuration = 1.2f;
    private const float LidEnd = 2f;
    private const float EndTime = 2.5f;
    private const float LidHeight = 0.8f;
    private const float FrontDot = 0.5f;
    private const int RequiredObservers = 3;
    private const string DeploySchematicName = "Deploy_ContainmentCase";
    private const string PickupModelName = "Item_ContainmentCase";
    private const string DeathReason = "密封型収容ケースにより再収容された";
    private static readonly Color Amber = new(1f, 176f / 255f, 0f);
    private static readonly Color Green = new(60f / 255f, 1f, 106f / 255f);
    private static readonly HashSet<uint> ActiveTargets = new();

    private Player target;
    private uint targetId;
    private int targetLife;
    private string denial;

    public override string Name => "密封型展開式大型収容ケース";
    public override string Description => "非発狂状態のSCP-096か、3人以上に視認されているSCP-173の近くで使用すると再収容できる。";
    public override ItemType BaseType => ItemType.Medkit;
    public override Rarity Rarity => Rarity.Rare;
    protected override bool SuppressVanillaEffects => true;
    protected override int MaximumUses => 1;
    protected override string PickupSchematicName => PickupModelName;
    // 本体の Medkit ピックアップ (26.6×9.2×19.5 cm) はケース外殻 (67.4×21.0×45.6 cm) に完全に収まるため、
    // Coin 差し替えを使わず通常の Medkit ピックアップ当たり判定をそのまま使う。
    protected override bool UseSchematicPickupProxy => false;
    protected override Vector3 PickupSchematicOffset => new(0f, -0.046f, 0f);
    protected override bool ForcePickupUprightOnLanding => true;

    protected override bool CanStartUse(PlayerUsingItemEventArgs ev)
    {
        target = null;
        Player owner = Owner;
        if (!owner.IsSafePlayer()) return false;
        var nearby = Player.List.Where(p => p != owner && p.IsSafePlayer() && p.IsAlive &&
            Vector3.Distance(p.Position, owner.Position) <= StartRange).ToList();
        var candidates = nearby.Where(p => IsEligible(p, out _)).ToList();
        target = candidates.OrderByDescending(p => Vector3.Dot(owner.CameraTransform.forward,
                (p.Position - owner.CameraTransform.position).normalized) >= FrontDot)
            .ThenBy(p => (p.Position - owner.Position).sqrMagnitude).FirstOrDefault();
        if (target == null)
        {
            Player nearest = nearby.OrderBy(p => (p.Position - owner.Position).sqrMagnitude).FirstOrDefault();
            denial = nearest == null ? "近くに収容可能なSCPがいません。" : GetReason(nearest);
            return false;
        }
        targetId = target.GetNetId();
        targetLife = target.LifeIdentifier;
        if (base.CanStartUse(ev))
        {
            string number = target.Role.Type == RoleTypeId.Scp096 ? "096" : "173";
            owner.ShowHint($"<color=#70C3FF>SCP-{number} の収容ケースを展開準備中...（右クリックまたは離脱で中断）</color>", 2.5f);
            return true;
        }
        return false;
    }

    protected override bool CanCompleteUse(PlayerItemUsageEffectsApplyingEventArgs ev)
    {
        if (!SameSession(target, targetId, targetLife)) denial = "対象がいなくなりました。";
        else if (!Owner.IsSafePlayer() || Vector3.Distance(Owner.Position, target.Position) > CompletionRange)
            denial = "対象が遠すぎます。";
        else if (!IsEligible(target, out denial)) { }
        else return base.CanCompleteUse(ev);
        return false;
    }

    protected override void OnUseStartDenied(PlayerUsingItemEventArgs ev) => ShowDenial();
    protected override void OnUseCompletionDenied(PlayerItemUsageEffectsApplyingEventArgs ev) => ShowDenial();
    private void ShowDenial() { if (Owner.IsSafePlayer()) Owner.ShowHint($"<color=orange>{denial}</color>", 3f); }
    private static string GetReason(Player player) { IsEligible(player, out string reason); return reason; }

    private static bool IsEligible(Player player, out string reason)
    {
        reason = "SCP-096またはSCP-173のみ収容できます。";
        if (ActiveTargets.Contains(player.GetNetId())) { reason = "対象は既に収容中です。"; return false; }
        if (player.Role is Exiled.API.Features.Roles.Scp096Role shy)
        {
            if (shy.RageState != Scp096RageState.Docile && shy.RageState != Scp096RageState.Calming)
            { reason = "SCP-096が発狂中または発狂直前のため収容できません。"; return false; }
        }
        else if (player.Role is Scp173Role statue)
        {
            // 瞬きで目を閉じている人はバニラの観測者から外れるので、カスタム役職の側の人数で見る。
            int observers = CustomRole.Of(player) is Scp173 { Gaze: { } gaze }
                ? gaze.Count
                : statue.ObservingPlayers.Count(p => p.IsSafePlayer());
            if (observers < RequiredObservers)
            { reason = "SCP-173の収容には3人以上の視認が必要です。"; return false; }
        }
        else return false;
        Slowness effect = player.GetEffect<Slowness>();
        if (effect == null || (!effect.IsEnabled && !effect.AllowEnabling))
        { reason = "対象を拘束できません。"; return false; }
        reason = null;
        return true;
    }

    private static bool SameSession(Player player, uint id, int life) =>
        player.IsSafePlayer() && player.IsAlive && player.GetNetId() == id && player.LifeIdentifier == life;

    protected override void OnCustomUse()
    {
        Player victim = target;
        Player user = Owner;
        uint id = targetId;
        int life = targetLife;
        RoleTypeId role = victim.Role.Type;
        ActiveTargets.Add(id);
        Slowness effect = victim.GetEffect<Slowness>();
        byte oldIntensity = effect.Intensity;
        float oldDuration = effect.Duration;
        float oldTimeLeft = effect.TimeLeft;
        float started = Time.time;
        victim.EnableEffect<Slowness>(100, EndTime + 1f);
        SchematicObject schematic = null;
        Vector3 direction = user.Position - victim.Position;
        direction.y = 0f;
        float yaw = direction.sqrMagnitude > 0.001f ? Quaternion.LookRotation(direction).eulerAngles.y : 0f;
        Vector3 deployPosition = ResolveGroundPosition(victim.Position);
        try
        {
            if (SchematicSpawner.TrySpawnMovable(DeploySchematicName, deployPosition, new Vector3(0f, yaw, 0f), out schematic) &&
                schematic != null)
            {
                StripSchematicCollisions(schematic);
            }
        }
        catch (Exception e) { Log.Warn($"収容ケースのスキマティックを生成できません: {e.Message}"); }
        var session = new Deployment(victim, user, id, life, role, effect, oldIntensity, oldDuration, oldTimeLeft, started, schematic);
        RoundScope scope = RoundScope.Current;
        scope.OnEnd(session.Cleanup);
        scope.Track(Timing.RunCoroutine(session.Run()));
    }

    private static void StripSchematicCollisions(SchematicObject schematic)
    {
        foreach (PrimitiveObjectToy primitive in schematic.GetComponentsInChildren<PrimitiveObjectToy>(true))
            primitive.NetworkPrimitiveFlags &= ~PrimitiveFlags.Collidable;

        foreach (Collider collider in schematic.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
    }

    private static Vector3 ResolveGroundPosition(Vector3 targetCenter)
    {
        // Deploy_ContainmentCase は底面 y=0 基準のため、プレイヤー中心座標から床面へ接地させる。
        if (Physics.Raycast(targetCenter + Vector3.up * 0.25f, Vector3.down, out RaycastHit hit, 3.5f,
                FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore))
        {
            return hit.point;
        }

        return targetCenter - Vector3.up * 0.96f;
    }

    private sealed class Deployment
    {
        private readonly Player victim, user;
        private readonly uint id;
        private readonly int life;
        private readonly RoleTypeId role;
        private readonly Slowness effect;
        private readonly byte oldIntensity;
        private readonly float oldDuration, oldTimeLeft, started;
        private SchematicObject schematic;
        private bool hooksSubscribed;
        private bool released;
        private readonly List<Part> parts = new();
        private readonly List<PrimitiveObjectToy> lights = new();
        private readonly List<LightSourceToy> lightSources = new();

        public Deployment(Player victim, Player user, uint id, int life, RoleTypeId role, Slowness effect,
            byte oldIntensity, float oldDuration, float oldTimeLeft, float started, SchematicObject schematic)
        {
            this.victim = victim; this.user = user; this.id = id; this.life = life; this.role = role;
            this.effect = effect; this.oldIntensity = oldIntensity; this.oldDuration = oldDuration;
            this.oldTimeLeft = oldTimeLeft; this.started = started; this.schematic = schematic;
            if (schematic == null) return;
            foreach (SchematicBlock block in schematic.Blocks)
            {
                if (block == null) continue;
                Vector3 axis = block.BlockName switch
                {
                    "Panel_N" => new Vector3(90f, 0f, 0f),
                    "Panel_S" => new Vector3(-90f, 0f, 0f),
                    "Panel_E" => new Vector3(0f, 0f, -90f),
                    "Panel_W" => new Vector3(0f, 0f, 90f),
                    _ => Vector3.zero,
                };
                if (axis != Vector3.zero || block.BlockName == "Lid") parts.Add(new Part(block.transform, axis));
                if (block.BlockName == "SealLight_1" || block.BlockName == "SealLight_2" ||
                    block.BlockName == "SealLight_3" || block.BlockName == "SealLight_4")
                {
                    lights.AddRange(block.GetComponentsInChildren<PrimitiveObjectToy>(true));
                    lightSources.AddRange(block.GetComponentsInChildren<LightSourceToy>(true));
                }
            }
        }

        public IEnumerator<float> Run()
        {
            SubscribeHooks();
            bool completed = false;
            try
            {
                while (Time.time - started < EndTime)
                {
                    if (!SameSession(victim, id, life)) { Cleanup(); yield break; }
                    Animate(Time.time - started);
                    yield return Timing.WaitForOneFrame;
                }
                if (!SameSession(victim, id, life)) { Cleanup(); yield break; }
                Animate(EndTime);
                completed = true;
            }
            finally
            {
                Release();
            }

            if (!completed)
                yield break;

            victim.Kill(DeathReason);
            string number = role == RoleTypeId.Scp096 ? "096" : "173";
            string spoken = role == RoleTypeId.Scp096 ? "0 9 6" : "1 7 3";
            Exiled.API.Features.Cassie.MessageTranslated($"SCP {spoken} contained successfully", $"SCP-{number}は密封型収容ケースにより正常に再収容されました。", true);
            if (user.IsSafePlayer()) user.ShowHint($"<color=#3CFF6A>SCP-{number}を再収容しました。</color>", 4f);
        }

        private void SubscribeHooks()
        {
            if (hooksSubscribed || released) return;
            hooksSubscribed = true;
            Exiled.Events.Handlers.Player.Hurting += BlockAttack;
            Exiled.Events.Handlers.Scp173.Blinking += BlockBlink;
            Exiled.Events.Handlers.Scp173.BlinkingRequest += BlockBlinkRequest;
            Exiled.Events.Handlers.Scp096.Enraging += BlockEnrage;
            Exiled.Events.Handlers.Scp096.Charging += BlockCharge;
        }

        private void UnsubscribeHooks()
        {
            if (!hooksSubscribed) return;
            hooksSubscribed = false;
            Exiled.Events.Handlers.Player.Hurting -= BlockAttack;
            Exiled.Events.Handlers.Scp173.Blinking -= BlockBlink;
            Exiled.Events.Handlers.Scp173.BlinkingRequest -= BlockBlinkRequest;
            Exiled.Events.Handlers.Scp096.Enraging -= BlockEnrage;
            Exiled.Events.Handlers.Scp096.Charging -= BlockCharge;
        }

        private void BlockAttack(HurtingEventArgs ev)
        {
            if (SameSession(victim, id, life) && ev.Attacker == victim) ev.IsAllowed = false;
        }

        private void BlockBlink(BlinkingEventArgs ev)
        {
            if (SameSession(victim, id, life) && ev.Player == victim) ev.IsAllowed = false;
        }

        private void BlockBlinkRequest(BlinkingRequestEventArgs ev)
        {
            if (SameSession(victim, id, life) && ev.Player == victim) ev.IsAllowed = false;
        }

        private void BlockEnrage(EnragingEventArgs ev)
        {
            if (SameSession(victim, id, life) && ev.Player == victim) ev.IsAllowed = false;
        }

        private void BlockCharge(ChargingEventArgs ev)
        {
            if (SameSession(victim, id, life) && ev.Player == victim) ev.IsAllowed = false;
        }

        private void Animate(float elapsed)
        {
            foreach (Part part in parts) part.Update(elapsed);
            Color color = Color.Lerp(Amber, Green, Mathf.Clamp01((elapsed - LidEnd) / (EndTime - LidEnd)));
            foreach (PrimitiveObjectToy light in lights) if (light != null) light.NetworkMaterialColor = color;
            foreach (LightSourceToy light in lightSources) if (light != null) light.NetworkLightColor = color;
        }

        private void Release()
        {
            if (released) return;
            released = true;
            UnsubscribeHooks();
            ActiveTargets.Remove(id);
            if (!SameSession(victim, id, life) || effect == null) return;
            float remaining = oldTimeLeft - (Time.time - started);
            if (oldIntensity == 0 || (oldDuration > 0f && remaining <= 0f)) effect.ServerDisable();
            else effect.ServerSetState(oldIntensity, oldDuration == 0f ? 0f : remaining);
        }
        public void Cleanup()
        {
            Release();
            if (schematic != null) { schematic.Destroy(); schematic = null; }
        }
    }

    private sealed class Part
    {
        private readonly Transform transform;
        private readonly Vector3 position, axis;
        private readonly Quaternion rotation;
        private readonly AdminToyBase[] toys;
        public Part(Transform transform, Vector3 axis)
        {
            this.transform = transform; this.axis = axis; position = transform.localPosition; rotation = transform.localRotation;
            toys = transform.GetComponentsInChildren<AdminToyBase>(true);
            foreach (AdminToyBase toy in toys) { toy.NetworkIsStatic = false; toy.NetworkMovementSmoothing = 60; }
        }
        public void Update(float elapsed)
        {
            if (transform == null) return;
            if (axis != Vector3.zero)
                transform.localRotation = rotation * Quaternion.Euler(axis * (1f - Mathf.Clamp01(elapsed / PanelDuration)));
            else transform.localPosition = position + Vector3.up * (LidHeight * (1f - Mathf.Clamp01((elapsed - PanelDuration) / (LidEnd - PanelDuration))));
            foreach (AdminToyBase toy in toys) if (toy != null) toy.UpdatePositionServer();
        }
    }
}
