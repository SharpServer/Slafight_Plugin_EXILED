namespace Slafight_Plugin_EXILED.API.Constants;

/// <summary>
/// <c>ServerContents</c> (<see cref="Features.SpeakerApi.AudioDirectory"/>) 基準の音声ファイル相対パス定義。
/// ディレクトリ構成とコード上の参照先を一元管理します。
/// </summary>
public static class AudioPaths
{
    public static class Objects
    {
        public const string Mcb3Setup = "Objects/MCB3/setup.ogg";
        public const string Mcb3Destroy = "Objects/MCB3/destroy.ogg";
        public const string Mcb3Dismantle = "Objects/MCB3/dismantle.ogg";

        public const string TentacleEmerge = "Objects/Scp035Tentacle/emerge.ogg";
        public const string TentacleStrike = "Objects/Scp035Tentacle/strike.ogg";
        public const string TentacleRetract = "Objects/Scp035Tentacle/retract.ogg";

        public const string DoorOpen = "Objects/Doors/open.ogg";
        public const string DoorClose = "Objects/Doors/close.ogg";
        public const string DoorBigOpen = "Objects/Doors/big_open.ogg";
        public const string DoorBigClose = "Objects/Doors/big_close.ogg";
        public const string DoorKeycardAllow = "Objects/Doors/keycard_allow.ogg";
        public const string DoorKeycardDeny = "Objects/Doors/keycard_deny.ogg";
        public const string DoorLeverFlip = "Objects/Doors/lever_flip.ogg";
        public const string DoorElevatorOpen = "Objects/Doors/elevator_open.ogg";
        public const string DoorElevatorClose = "Objects/Doors/elevator_close.ogg";
        public const string DoorMoving = "Objects/Doors/moving.ogg";

        public const string EzShelterEvOpen = "Objects/EzShelterEV/door_open.ogg";
        public const string EzShelterEvClose = "Objects/EzShelterEV/door_close.ogg";
        public const string EzShelterEvMoving = "Objects/EzShelterEV/moving.ogg";
        public const string EzShelterEvJam = "Objects/EzShelterEV/jam.ogg";

        public const string TrainEnter = "Objects/Train/enter.ogg";
        public const string TrainLeave = "Objects/Train/leave.ogg";

        public const string TrashboxEgg0 = "Objects/Trashbox/5egg_0.ogg";
        public const string TrashboxEgg1 = "Objects/Trashbox/5egg_1.ogg";
        public const string TrashboxEgg2 = "Objects/Trashbox/5egg_2.ogg";
        public const string TrashboxEgg3 = "Objects/Trashbox/5egg_3.ogg";
        public const string TrashboxEgg4 = "Objects/Trashbox/5egg_4.ogg";
    }

    public static class Scps
    {
        public const string Scp106Chase = "SCPs/Scp106/chase.ogg";
    }

    public static class Items
    {
        public const string Pickup = "Items/Legacy/pickup.ogg";
    }

    public static class Weapons
    {
        public const string P90Fire = "Weapons/P90/fire.ogg";
        public const string P90DryFire = "Weapons/P90/dry_fire.ogg";
        public const string P90Reload = "Weapons/P90/reload.ogg";
        public const string P90Silenced = "Weapons/P90/silenced.ogg";
        public const string Suppressiver = "Weapons/Legacy/suppressiver.ogg";
    }

    public static class Sequences
    {
        public const string OmegaWarhead = "Sequences/Warhead/omega_v2.ogg";
        public const string OmegaWarheadLegacy = "Sequences/Warhead/omega.ogg";
        public const string DeltaWarhead = "Sequences/Warhead/delta_v2.ogg";
        public const string DeltaWarheadLegacy = "Sequences/Warhead/delta.ogg";
        public const string AlphaWarhead079 = "Sequences/Warhead/alpha_079.ogg";
        public const string AlphaWarheadDrama = "Sequences/Warhead/alpha_drama.ogg";
        public const string WaitingLobbyBgm = "Sequences/Events/finalflash.ogg";
        public const string WaitingLobbyOutro = "Sequences/Events/finalflash_outro.ogg";
    }

    public static class WaveThemes
    {
        public const string Chaos = "WaveThemes/chaos.ogg";
        public const string Fifthists = "WaveThemes/fifthists.ogg";
        public const string Hd = "WaveThemes/hd.ogg";
        public const string Initiative = "WaveThemes/initiative.ogg";
        public const string Lo = "WaveThemes/lo.ogg";
        public const string Lws = "WaveThemes/lws.ogg";
        public const string Ntf = "WaveThemes/ntf.ogg";
        public const string Pdx = "WaveThemes/pdx.ogg";
        public const string Rrh = "WaveThemes/rrh.ogg";
        public const string Security = "WaveThemes/security.ogg";
        public const string Sne = "WaveThemes/sne.ogg";
        public const string Ungoc = "WaveThemes/ungoc.ogg";
    }

    public static class System
    {
        public const string SuicideShot = "System/suicide_shot.ogg";
        public const string Beep = "System/beep.ogg";
        public const string Cassie1 = "System/cassie_1.ogg";
        public const string Cassie2 = "System/cassie_2.ogg";
        public const string Ci = "System/ci.ogg";
        public const string DeathBell = "System/death_bell.ogg";
        public const string SpawnBell = "System/spawn_bell.ogg";
        public const string ElecIdle = "System/elec_idle.ogg";
        public const string PowerUp = "System/power_up.ogg";
        public const string SinkholeFall = "System/sinkhole_fall.ogg";
        public const string Vent = "System/vent.ogg";
        public const string None = "System/none.ogg";
    }
}
