namespace Slafight_Plugin_EXILED.API.Core.Enums;

/// <summary>
/// プレイヤーのアニメーション（待機・歩き・走り・しゃがみ・視線・ボーン揺れ）へ追従させる基準部位です。
/// </summary>
public enum WearAnchor
{
    /// <summary>
    /// 自動判定です。<c>ReplaceBody</c> や明示的な <c>Target</c> 指定があるときは無効、
    /// それ以外は <c>Offset.y</c> の高さから Head / Chest / Spine を自動選択します。
    /// </summary>
    Auto,

    /// <summary>アニメーション追従を行わず、従来の固定オフセットで追従します。</summary>
    None,

    /// <summary>頭部ボーン（仮面・帽子・ゴーグル向け）。</summary>
    Head,

    /// <summary>首ボーン。</summary>
    Neck,

    /// <summary>胸部ボーン（バックパック・胴体装備向け）。</summary>
    Chest,

    /// <summary>背骨・体幹ボーン。</summary>
    Spine,

    /// <summary>腰ボーン。</summary>
    Hips,

    /// <summary>左手ボーン。</summary>
    LeftHand,

    /// <summary>右手ボーン。</summary>
    RightHand,
}
