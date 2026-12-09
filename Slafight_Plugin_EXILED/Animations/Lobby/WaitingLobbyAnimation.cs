using PlayerRoles.Filmmaker;
using Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Animations.Lobby;

/// <summary>
/// WaitingForPlayers 待機中にループ再生する地上施設パノラマカメラです。
/// </summary>
/// <remarks>
/// 差し替えたい場合は <see cref="FilmmakerAnimation"/> を継承した別クラスを作るか、
/// JSON クリップを <c>Configs/Slafight_Plugin_Exiled/animations/</c> に置いて
/// <see cref="Handlers.WaitingForPlayersLobbyHandler.ActiveAnimationName"/> を変更してください。
/// </remarks>
public sealed class WaitingLobbyAnimation : FilmmakerAnimation
{
    protected override void Build(FilmmakerAnimationBuilder builder)
    {
        // 地上全景を俯瞰するため壁回避は切る。最初と最後の構図を一致させて継ぎ目なくループさせる。
        builder.AvoidWalls = false;

        Vector3 startPos = new(118f, 306f, -38f);
        Vector3 startLook = new(40f, 294f, -38f);

        builder
            .Key(0f, startPos, startLook, FilmmakerBlendPreset.Smooth)
            .MoveTo(10f, new Vector3(72f, 308f, -48f), new Vector3(32f, 294f, -34f), FilmmakerBlendPreset.Smooth)
            .MoveTo(10f, new Vector3(22f, 306f, -32f), new Vector3(58f, 294f, -26f), FilmmakerBlendPreset.Smooth)
            .MoveTo(10f, new Vector3(56f, 307f, -6f), new Vector3(114f, 295f, -36f), FilmmakerBlendPreset.Smooth)
            .MoveTo(10f, new Vector3(122f, 304f, -12f), new Vector3(126f, 294f, -42f), FilmmakerBlendPreset.Smooth)
            .MoveTo(8f, startPos, startLook, FilmmakerBlendPreset.Smooth);
    }
}
