using System;

namespace ValheimTTT.Core
{
    public enum TttRole : byte
    {
        None = 0,
        Innocent = 1,
        Detective = 2,
        Traitor = 3,
        Jester = 4,
        Glitch = 5,
        Phantom = 6,
        Infected = 7,
        Hunter = 8,
        Swapper = 9,
        Deputy = 10,
        Jackal = 11,
        Medium = 12
    }

    public static class TttRoleExtensions
    {
        public static bool IsInnocentTeam(this TttRole role) =>
            role == TttRole.Innocent ||
            role == TttRole.Detective ||
            role == TttRole.Glitch ||
            role == TttRole.Phantom ||
            role == TttRole.Deputy ||
            role == TttRole.Medium;

        public static bool IsAdversaryRadioRole(this TttRole r) =>
            r == TttRole.Traitor || r == TttRole.Infected;

        public static bool IsZeroDamageRole(this TttRole role) =>
            role == TttRole.Jester || role == TttRole.Swapper;

        public static bool IsNeutralOrThirdFaction(this TttRole role) =>
            role == TttRole.Jester || role == TttRole.Swapper || role == TttRole.Jackal;
    }

    public enum RoundPhase : byte
    {
        Wait = 0,
        Prep = 1,
        Active = 2,
        Post = 3
    }

    public enum WinningTeam : byte
    {
        None = 0,
        Innocents = 1,
        Traitors = 2,
        Draw = 3,
        Jester = 4,
        Infected = 5,
        Murderer = 6,
        Hunter = 7,
        Duelist = 8,
        Jackal = 9
    }

    public enum TttGameMode : byte
    {
        ClassicTtt = 0,
        Murder = 1,
        Infection = 2,
        Hunter = 3,
        Duel = 4,
        JackalHunt = 5
    }

    [Flags]
    public enum RoundMutator : ushort
    {
        None = 0,
        GoldenCrossbowsOnly = 1 << 0,
        LowGravityValkyrieLeap = 1 << 1,
        NiflheimDenseMist = 1 << 2,
        DoubleTraitorsParanoia = 1 << 3,
        SpeedHaste = 1 << 4,
        AshlandsCinderStorm = 1 << 5,
        ForsakenEikthyrRush = 1 << 6,
        DraugrValkyriePact = 1 << 7
    }

    public enum WorldActivationMode : byte
    {
        TttWorldsOnly = 0,
        DedicatedOnly = 1,
        Always = 2,
        TttWorldNamesOnly = 3
    }

    public enum CorpseConfirmMode : byte
    {
        Anyone = 0,
        DetectiveOnly = 1
    }

    public enum TttPresetId : byte
    {
        Classic = 0,
        CasualParty = 1,
        CompetitiveHardcore = 2,
        Chaos = 3,
        Custom = 4
    }

    public enum WeaponCategory : byte
    {
        FloorPrimary = 0,
        FloorSecondary = 1,
        FloorMelee = 2,
        FloorGrenade = 3,
        ShopWeapon = 4,
        ShopGadget = 5,
        ModeWeapon = 6
    }

    public enum VoiceChannel : byte
    {
        Proximity = 0,
        TraitorRadio = 1,
        Spectator = 2
    }

    public enum ChatChannel : byte
    {
        All = 0,
        Traitor = 1,
        Spectator = 2,
        System = 3
    }

    public enum HealthBracket : byte
    {
        Healthy = 0,      // 90 - 100%
        Hurt = 1,         // 70 - 89%
        Wounded = 2,      // 45 - 69%
        BadlyWounded = 3, // 20 - 44%
        NearDeath = 4     // 1 - 19%
    }

    public enum CorpseSearchResult : byte
    {
        Denied = 0,
        CovertInspected = 1,
        PublicConfirmed = 2
    }

    public enum TraitorButtonAction : byte
    {
        TrapdoorDrop = 0,
        PoisonVentBurst = 1,
        SabotageTester = 2,
        FireJetBurst = 3,
        ChandelierDrop = 4
    }

    public enum PlayerLifeStatus : byte
    {
        Alive = 0,
        MissingInAction = 1,
        ConfirmedDead = 2
    }

    public enum ShopRoleRestriction : byte
    {
        TraitorOnly = 0,
        DetectiveOnly = 1,
        TraitorOrDetective = 2
    }

    public enum CorpseTacticalAction : byte
    {
        DragMove = 0,
        BagHide = 1,
        BagDump = 2,
        PlantMine = 3,
        FlareBurn = 4
    }

    public enum SpecialGadgetEvent : byte
    {
        MisfireTriggerCheck = 0,
        GoldenJudgmentShot = 1,
        TeleporterMark = 2,
        TeleporterWarp = 3,
        OdinRavenScout = 4,
        DrinkBanquetMead = 5,
        ShatterWardStone = 6,
        CancelRavenScout = 7,
        PlacePocketPortalAnchor = 8,
        TransitPocketPortal = 9,
        ThrowTarFlask = 10,
        ApplyFramingVial = 11,
        TriggerRavenFog = 12
    }

    public enum AdminCommandType : byte
    {
        SpawnBots = 0,
        ClearBots = 1,
        SetMap = 2,
        ForceRole = 3,
        AddCredits = 4,
        ToggleEditMode = 5,
        SaveArena = 6,
        PlaceEntityMarker = 7,
        RemoveNearestMarker = 8,
        TagAimedPiece = 9,
        ValidateArena = 10,
        SetConfig = 11,
        ReloadConfig = 12,
        ApplyPreset = 13,
        ControlRound = 14,
        SetGameMode = 15,
        SetMutator = 16,
        EnableWorldTtt = 17,
        ManageProfile = 18
    }
}
