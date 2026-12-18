using System.Collections.Generic;
using Exiled.API.Features;
using HintServiceMeow.Core.Enum;
using HintServiceMeow.Core.Utilities;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using Hint = HintServiceMeow.Core.Models.Hints.Hint;

namespace Slafight_Plugin_EXILED.CustomItems.Epsilon11;

public sealed class Foxhound : FieldDevice
{
    public override string Name => "FOXHOUND";
    protected override float HalfHeight => 0.118f;
    public override string Description => "照準地点の方向と距離を味方に20秒間共有する。再使用は30秒後。";
    protected override int Charges => 0;
    protected override float Cooldown => 30f;

    protected override bool Activate(Player player)
    {
        Transform view = player.CameraTransform;
        if (!Physics.Raycast(view.position, view.forward, out RaycastHit hit, 100f, WorldMask, QueryTriggerInteraction.Ignore))
        {
            Notice(player, "目標の床や壁を狙ってください");
            return false;
        }

        var scope = RoundScope.Current;
        scope.Track(Timing.RunCoroutine(Guide(scope, player, hit.point, $"E11_Fox_{Serial}")));
        return true;
    }

    private static IEnumerator<float> Guide(RoundScope scope, Player leader, Vector3 point, string id)
    {
        var viewers = new Dictionary<uint, PlayerDisplay>();
        int life = leader.LifeIdentifier;
        void Clear()
        {
            foreach (var display in viewers.Values) display.RemoveHint(id);
            viewers.Clear();
        }
        scope.OnEnd(Clear);
        float end = Time.time + 20f;
        string[] bearings = ["前", "右前", "右", "右後", "後", "左後", "左", "左前"];
        var stale = new List<uint>();
        while (Time.time < end && leader.IsSafePlayer() && leader.IsAlive && leader.LifeIdentifier == life)
        {
            stale.AddRange(viewers.Keys);
            foreach (Player viewer in Player.List)
            {
                if (!viewer.IsSafePlayer() || !viewer.IsAlive || !viewer.IsAllyOf(leader) || !NetGuards.IsReadyClient(viewer)) continue;
                uint key = viewer.GetNetId();
                stale.Remove(key);
                var display = PlayerDisplay.Get(viewer.ReferenceHub);
                viewers[key] = display;
                if (display.GetHint(id) is not Hint hint)
                {
                    hint = new Hint { Id = id, Alignment = HintAlignment.Center, YCoordinate = 220,
                        FontSize = 21, SyncSpeed = HintSyncSpeed.Fast };
                    display.AddHint(hint);
                }
                Vector3 delta = point - viewer.Position;
                Vector3 local = Quaternion.Euler(0, -viewer.CameraTransform.eulerAngles.y, 0) * delta;
                int sector = Mathf.RoundToInt(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg / 45f);
                string height = delta.y > 3 ? " 上階" : delta.y < -3 ? " 下階" : "";
                string bearing = delta.magnitude < 2f ? "到着" : bearings[(sector + 8) % 8] + height;
                hint.Text = $"<color=#76dcff>FOXHOUND</color>   目標 {bearing}   {delta.magnitude:F0} m";
            }
            foreach (uint key in stale)
            {
                viewers[key].RemoveHint(id);
                viewers.Remove(key);
            }
            stale.Clear();
            yield return Timing.WaitForSeconds(0.25f);
        }
        Clear();
    }
}
