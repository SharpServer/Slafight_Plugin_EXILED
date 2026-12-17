using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CustomPlayerEffects;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Interfaces;
using InventorySystem.Searching;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PrimitiveObjectToy = AdminToys.PrimitiveObjectToy;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

public class DrinkableCupDrinkingEventArgs : EventArgs, IDeniableEvent, IPlayerEvent
{
    public DrinkableCupDrinkingEventArgs(DrinkableCup cup, Player player, bool isAllowed = true)
    {
        Cup = cup;
        Player = player;
        IsAllowed = isAllowed;
    }

    public DrinkableCup Cup { get; }
    public Player Player { get; }
    public bool IsAllowed { get; set; }
    public string Tag => Cup.Tag;
}

public class DrinkableCupDrankEventArgs : EventArgs, IPlayerEvent
{
    public DrinkableCupDrankEventArgs(DrinkableCup cup, Player player)
    {
        Cup = cup;
        Player = player;
    }

    public DrinkableCup Cup { get; }
    public Player Player { get; }
    public string Tag => Cup.Tag;
}

/// <summary>
/// 長押しで飲めるカップ。液体の色と飲んだときの挙動は public プロパティ (= マーカーの Option) で変えられる。
/// Option で足りない挙動は <see cref="Drinking"/> / <see cref="Drank"/> を Tag で絞って購読するか、
/// 継承して <see cref="OnDrank"/> を override する。
/// </summary>
public class DrinkableCup : ObjectPrefab
{
    private const string InteractableKey = "Interactable";
    private const string LiquidKey = "Liquid";

    /// <summary>空のときの液面の位置と大きさを示すブロック。Liquid と同じ親に置く。</summary>
    private const string LiquidEmptyKey = "LiquidEmpty";

    /// <summary>液面の増減をクライアント側で約 0.4 秒かけて補間させる値。</summary>
    private const byte LiquidSmoothing = 25;

    /// <summary>長押し中に液面を更新する間隔 (秒)。間はクライアントの補間が埋める。</summary>
    private const float DrinkTick = 0.05f;

    private const float HintDuration = 4f;
    private const float SoundDistance = 6f;
    private const string CooldownHint = "今はもう飲めそうにない。";

    /// <summary>飲む直前。IsAllowed を false にすると飲まなかったことになる。</summary>
    public static event EventHandler<DrinkableCupDrinkingEventArgs>? Drinking;

    /// <summary>飲んだ後。Option の効果は適用済み。</summary>
    public static event EventHandler<DrinkableCupDrankEventArgs>? Drank;

    private readonly Dictionary<uint, float> _lastDrankAt = [];
    private readonly List<SearchCoordinator> _drinkers = [];
    private List<DrinkEffect> _effects = [new("Invigorated", 1, 10f)];
    private InteractableHandle? _interactable;
    private PrimitiveObjectToy? _liquid;
    private Vector3 _fullPosition;
    private Vector3 _fullScale;
    private Vector3 _emptyPosition;
    private Vector3 _emptyScale;
    private CoroutineHandle _refillHandle;
    private CoroutineHandle _drinkingHandle;

    protected override string SchematicName => "DrinkableCup";

    /// <summary>液体の色。Option では "#4F2611" / "red" / "r,g,b,a" (0~1) を受け付ける。</summary>
    public Color LiquidColor
    {
        get;
        set
        {
            field = value;
            ApplyLiquidColor();
        }
    } = new Color32(0x4F, 0x26, 0x11, 0xFF);

    /// <summary>飲み物の名前。照準を合わせたときの表示と、ヒントの {name} に使う。</summary>
    public string DrinkName
    {
        get;
        set
        {
            field = value?.Trim() ?? string.Empty;
            ApplyInteractable();
        }
    } = "コーヒー";

    /// <summary>飲むための長押し時間 (秒)。押している間は液面が 1 回分下がっていき、途中でやめると戻る。0 なら即時。</summary>
    public float DrinkDuration
    {
        get;
        set
        {
            field = Math.Max(0f, value);
            ApplyInteractable();
        }
    } = 1.5f;

    /// <summary>何回飲めるか。減った分だけ液面が下がる。0 なら無限。</summary>
    public int Servings
    {
        get;
        set
        {
            int normalized = Math.Max(0, value);
            if (field == normalized)
                return;

            field = normalized;
            Refill();
        }
    } = 1;

    /// <summary>空になってから満杯に戻るまでの秒数。0 なら戻らない。</summary>
    public float RefillTime { get; set; }

    /// <summary>同じプレイヤーが次に飲めるまでの秒数。0 なら制限なし、負なら一人一回だけ。</summary>
    public float PlayerCooldown { get; set; }

    /// <summary>空になったらカップごと消すか。</summary>
    public bool DestroyWhenEmpty { get; set; }

    /// <summary>HP の増減。正なら回復、負ならダメージ。</summary>
    public float HealthChange { get; set; }

    /// <summary>付与する AHP。</summary>
    public float Ahp { get; set; }

    /// <summary>
    /// 付与するエフェクト。"名前:強度:秒数" を ; で区切る (強度と秒数は省略可、秒数 0 は無期限)。
    /// 名前はエフェクトのクラス名で、独自エフェクトも使える。例: "MovementBoost:20:15;Blurred:1:5"
    /// </summary>
    public string Effects
    {
        get => string.Join(";", _effects);
        set => _effects = ParseEffects(value);
    }

    /// <summary>飲んだ本人に出すヒント。{name} は <see cref="DrinkName"/> に置き換わる。空なら出さない。</summary>
    public string DrinkHint { get; set; } = "{name}を飲んだ。";

    /// <summary>空のカップを飲もうとしたときのヒント。空なら出さない。</summary>
    public string EmptyHint { get; set; } = "カップは空っぽだ。";

    /// <summary>飲んだときに鳴らす音 (ServerContents からの相対パス)。空なら鳴らさない。</summary>
    public string DrinkSound { get; set; } = string.Empty;

    /// <summary>残り回数。<see cref="Servings"/> が 0 (無限) のときは意味を持たない。</summary>
    public int RemainingServings { get; private set; } = 1;

    public bool IsEmpty => Servings > 0 && RemainingServings <= 0;

    protected override void OnCreate()
    {
        _interactable = GetInteractable(InteractableKey);
        if (_interactable != null)
        {
            _interactable.Interacting += OnCupInteracting;
            _interactable.Interacted += OnCupInteracted;
            ApplyInteractable();
        }

        _liquid = GetBlockComponent<PrimitiveObjectToy>(LiquidKey);
        if (_liquid == null)
            return;

        Transform liquid = _liquid.transform;
        Transform empty = GetBlock(LiquidEmptyKey)?.transform ?? liquid;
        _fullPosition = liquid.localPosition;
        _fullScale = liquid.localScale;
        _emptyPosition = empty.localPosition;
        _emptyScale = empty.localScale;
        _liquid.NetworkMovementSmoothing = LiquidSmoothing;
        ApplyLiquidColor();
        ApplyLiquidLevel();
    }

    protected override void OnDestroy()
    {
        UnsubscribeInteractable();
        Timing.KillCoroutines(_drinkingHandle);
        base.OnDestroy();
    }

    protected override void OnRoundRestarting()
    {
        UnsubscribeInteractable();
        Timing.KillCoroutines(_drinkingHandle);
        base.OnRoundRestarting();
    }

    /// <summary>1 回分飲ませる。空、クールダウン中、イベントで拒否された場合は false。</summary>
    public bool TryDrink(Player player)
    {
        if (!CanDrink(player))
            return false;

        var drinking = new DrinkableCupDrinkingEventArgs(this, player);
        Drinking?.Invoke(this, drinking);
        if (!drinking.IsAllowed)
            return false;

        _lastDrankAt[player.NetId] = Time.time;
        if (Servings > 0)
        {
            RemainingServings--;
            ApplyLiquidLevel();
        }

        if (!string.IsNullOrWhiteSpace(DrinkSound))
            SpeakerApi.Play(DrinkSound, $"drinkableCup_{ObjectInstanceID}", Position, destroyOnEnd: true, isSpatial: true, maxDistance: SoundDistance);

        ShowCupHint(player, DrinkHint);
        OnDrank(player);
        Drank?.Invoke(this, new DrinkableCupDrankEventArgs(this, player));

        if (!IsEmpty)
            return true;

        if (DestroyWhenEmpty)
            Destroy();
        else if (RefillTime > 0f)
            _refillHandle = ScheduleDelayed(RefillTime, Refill);

        return true;
    }

    /// <summary>満杯に戻す。</summary>
    public void Refill()
    {
        Timing.KillCoroutines(_refillHandle);
        RemainingServings = Servings;
        ApplyLiquidLevel();
    }

    /// <summary>飲んだプレイヤーへ Option の効果を適用する。独自の挙動は override で足す。</summary>
    protected virtual void OnDrank(Player player)
    {
        if (Ahp > 0f)
            player.AddAhp(Ahp);

        foreach (DrinkEffect effect in _effects)
            ApplyEffect(player, effect);

        if (HealthChange > 0f)
            player.Heal(HealthChange);
        else if (HealthChange < 0f)
            player.Hurt(-HealthChange, $"{DrinkName}を飲んだ");
    }

    private void OnCupInteracting(Player player, PlayerSearchingToyEventArgs ev)
    {
        if (!CanDrink(player))
        {
            ev.IsAllowed = false;
            return;
        }

        SearchCoordinator search = player.ReferenceHub.searchCoordinator;
        if (!_drinkers.Contains(search))
            _drinkers.Add(search);

        if (!_drinkingHandle.IsRunning)
            _drinkingHandle = Timing.RunCoroutine(AnimateDrinking());
    }

    private void OnCupInteracted(Player player, PlayerSearchedToyEventArgs ev)
    {
        // 飲んだ分は RemainingServings に移るので、途中経過からは外す。
        _drinkers.Remove(player.ReferenceHub.searchCoordinator);
        TryDrink(player);
    }

    private IEnumerator<float> AnimateDrinking()
    {
        while (_drinkers.Count > 0)
        {
            // Interacting の時点では長押しがまだ始まっていないので、先に待つ。
            yield return Timing.WaitForSeconds(DrinkTick);

            _drinkers.RemoveAll(search => !TryGetDrinkProgress(search, out _));
            ApplyLiquidLevel();
        }
    }

    /// <summary>このカップを長押し中なら進行度 (0~1) を返す。キャンセル、離脱、死亡、切断はすべて false になる。</summary>
    private bool TryGetDrinkProgress(SearchCoordinator search, out float progress)
    {
        progress = 0f;
        if (search == null || _interactable == null ||
            search.SessionPipe.Status != SearchSessionPipe.Activity.Promised ||
            !ReferenceEquals(search.SessionPipe.Session.Target, _interactable.Toy.Base))
            return false;

        progress = (float)search.SessionPipe.Session.Progress;
        return true;
    }

    private bool CanDrink(Player player)
    {
        if (!player.IsSafePlayer() || !player.IsAlive)
            return false;

        if (IsEmpty)
        {
            ShowCupHint(player, EmptyHint);
            return false;
        }

        if (PlayerCooldown != 0f &&
            _lastDrankAt.TryGetValue(player.NetId, out float lastDrankAt) &&
            (PlayerCooldown < 0f || Time.time - lastDrankAt < PlayerCooldown))
        {
            ShowCupHint(player, CooldownHint);
            return false;
        }

        return true;
    }

    private void ShowCupHint(Player player, string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            player.ShowHint($"<size=26>{text.Replace("{name}", DrinkName)}</size>", HintDuration);
    }

    private void ApplyEffect(Player player, DrinkEffect effect)
    {
        StatusEffectBase? status = player.ReferenceHub.playerEffectsController.AllEffects.FirstOrDefault(candidate =>
            string.Equals(candidate.GetType().Name, effect.Name, StringComparison.OrdinalIgnoreCase));
        if (status == null)
        {
            Log.Warn($"[DrinkableCup] Unknown effect '{effect.Name}' (InstanceID='{ObjectInstanceID}', Tag='{Tag}').");
            return;
        }

        status.ServerSetState(effect.Intensity, effect.Duration);
    }

    private void ApplyLiquidColor()
    {
        if (_liquid != null)
            _liquid.NetworkMaterialColor = LiquidColor;
    }

    private void ApplyLiquidLevel()
    {
        if (_liquid == null)
            return;

        float drinking = _drinkers.Sum(search => TryGetDrinkProgress(search, out float progress) ? progress : 0f);
        float level = Servings > 0 ? (RemainingServings - drinking) / Servings : 1f - drinking;
        Transform liquid = _liquid.transform;
        liquid.localPosition = Vector3.Lerp(_emptyPosition, _fullPosition, level);
        liquid.localScale = Vector3.Lerp(_emptyScale, _fullScale, level);
    }

    private void ApplyInteractable()
    {
        if (_interactable == null || _interactable.Toy.IsDestroyed)
            return;

        _interactable.Toy.InteractionDuration = DrinkDuration;
        InteractableHintMetadata.SetDisplayName(_interactable.Toy.Base, DrinkName);
    }

    private void UnsubscribeInteractable()
    {
        if (_interactable == null)
            return;

        _interactable.Interacting -= OnCupInteracting;
        _interactable.Interacted -= OnCupInteracted;
        _interactable = null;
    }

    private static List<DrinkEffect> ParseEffects(string? raw)
    {
        var effects = new List<DrinkEffect>();
        foreach (string entry in (raw ?? string.Empty).Split([';'], StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = [.. entry.Split(':').Select(part => part.Trim())];
            byte intensity = 1;
            float duration = 0f;
            if (parts[0].Length == 0 || parts.Length > 3 ||
                (parts.Length > 1 && !byte.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out intensity)) ||
                (parts.Length > 2 && !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out duration)))
            {
                Log.Warn($"[DrinkableCup] Invalid effect '{entry}'. Expected: Name:Intensity(0~255):Seconds");
                continue;
            }

            effects.Add(new DrinkEffect(parts[0], intensity, duration));
        }

        return effects;
    }

    private readonly struct DrinkEffect(string name, byte intensity, float duration)
    {
        public string Name { get; } = name;
        public byte Intensity { get; } = intensity;
        public float Duration { get; } = duration;

        public override string ToString()
            => $"{Name}:{Intensity}:{Duration.ToString(CultureInfo.InvariantCulture)}";
    }
}
