using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Server;

namespace ValheimTTT.Network
{
    [HarmonyPatch]
    public static class HandleRoutedRpcFirewall
    {
        // Verified Valheim 1.0 StringExtensionMethods.GetStableHashCode values
        private const int HashRpcDamage = 1130726949;      // "RPC_Damage"
        private const int HashOnDeath = -1703963031;       // "OnDeath"
        private const int HashSay = 696031011;             // "Say"
        private const int HashChatMessage = -1182660091;   // "ChatMessage"
        private const int HashRpcDamageText = 15349388;    // "RPC_DamageText"
        private const int HashSpawnObject = 1902238846;    // "SpawnObject"
        private const int HashRpcRemove = -796692490;      // "RPC_Remove"
        private const int HashSetText = -929814321;        // "SetText"
        private const int HashRpcTeleportTo = 1806517520;  // "RPC_TeleportTo"
        private const int HashRpcHeal = -595866228;        // "RPC_Heal"
        private const int HashAddStatusEffect = 1733802466;// "AddStatusEffect"
        private const int HashUseDoor = -38561479;         // "UseDoor"

        private const float ShoveAttributionWindowSeconds = 10.0f;
        private const float MaxStandardHitDamage = 130f;
        private const float MaxStandardMeleeDamage = 45f;
        private const float MaxStandardMeleeDistanceMeters = 5.0f;
        private const float MaxStandardRangedDamage = 115f;
        private const float MaxStandardRangedDistanceMeters = 115f;
        private const float BackstabDetectionThreshold = 500f;
        private const float MaxBackstabDistanceMeters = 4.5f;
        private const float ServerBackstabRearConeThreshold = -0.20f;
        private const float MaxHarpoonIncomingDamage = 265f;
        private const float MaxHarpoonHeadshotIncomingDamage = 520f;
        private const float MaxHarpoonClampedDamage = 260f;
        private const float MaxHarpoonDistanceMeters = 38.0f;
        private const float MisfireSelfBlastDamage = 120f;
        private const float CrowbarShoveCooldownSeconds = 8.0f;
        private const float CrowbarShovePushForceThreshold = 140f;
        private const string MisfireWeaponName = "Cursed Misfire Arbalest";
        private const int DedupeRingSize = 64;

        // Pure-BCL ThreadStatic fields so net8.0 unit tests can invoke pure-C# helpers
        // without triggering assembly_valheim/UnityEngine type loading.
        [ThreadStatic]
        private static object?[]? _dedupeRefs;

        [ThreadStatic]
        private static bool[]? _dedupeAllows;

        [ThreadStatic]
        private static int _dedupeWriteIndex;

        [ThreadStatic]
        private static bool _hasServerHazardOverride;

        [ThreadStatic]
        private static ulong _serverHazardKillerSteamId;

        [ThreadStatic]
        private static string? _serverHazardWeaponName;

        /// <summary>
        /// Optional server-side notification when a player attempts vanilla Talker.Say or Chat.SendText directly.
        /// </summary>
        public static event Action<ulong, string>? OnVanillaChatBlocked;

        /// <summary>
        /// Optional server-side hook (wired by FgdEntityRuntime) that returns true when a door ZDOID (UserID, ID) is locked
        /// so remote vanilla UseDoor RPCs cannot bypass containment gates.
        /// </summary>
        public static Func<uint, uint, bool>? IsDoorZdoLocked;

        /// <summary>
        /// Optional server-side hook (wired by ArenaEditorService) that returns true when a peer has active /ttt_edit permission.
        /// </summary>
        public static Func<long, bool>? IsPeerInArenaEditMode;

        /// <summary>
        /// Pure-C# helper: returns true for roles that are strictly forbidden from dealing outgoing PvP damage (e.g. Jester, Swapper).
        /// </summary>
        internal static bool IsRoleBlockedFromDealingDamage(TttRole role) => TttRoleExtensions.IsZeroDamageRole(role);

        /// <summary>
        /// Pure-C# helper: blocks friendly fire between two Infected players in Draugr Outbreak mode.
        /// </summary>
        internal static bool IsBlockedInfectedFriendlyFire(TttRole attackerRole, TttRole victimRole) =>
            attackerRole == TttRole.Infected && victimRole == TttRole.Infected;

        internal static bool IsBlockedInfectedRangedAttack(TttRole attackerRole, bool isRanged) =>
            attackerRole == TttRole.Infected && isRanged;

        /// <summary>
        /// Pure-C# helper: server-side 8.0s cooldown verification for Viking Crowbar heavy shoves.
        /// </summary>
        internal static bool IsCrowbarShoveOnCooldown(
            float lastShoveWorldTime,
            float nowWorldTime,
            float cooldownSeconds = CrowbarShoveCooldownSeconds)
        {
            return lastShoveWorldTime > 0f && (nowWorldTime - lastShoveWorldTime) < cooldownSeconds;
        }

        /// <summary>
        /// Pure-C# helper: allows RPC_Remove from a peer ONLY when that peer is authorized in arena edit mode.
        /// </summary>
        internal static bool ShouldAllowRpcRemove(long senderPeerId)
        {
            return IsPeerInArenaEditMode?.Invoke(senderPeerId) == true;
        }

        /// <summary>
        /// Scoped server-side hazard attribution for traps, C4, and void/fire hazards initiated by the server
        /// (prevents listen-host players from being blamed for server-originated environmental/trap damage).
        /// </summary>
        public static IDisposable BeginServerHazardAttribution(ulong killerSteamId, string weaponName)
        {
            bool prevHas = _hasServerHazardOverride;
            ulong prevKiller = _serverHazardKillerSteamId;
            string? prevWeapon = _serverHazardWeaponName;

            _hasServerHazardOverride = true;
            _serverHazardKillerSteamId = killerSteamId;
            _serverHazardWeaponName = string.IsNullOrWhiteSpace(weaponName) ? "Environment" : weaponName;

            return new ServerHazardAttributionScope(prevHas, prevKiller, prevWeapon);
        }

        private sealed class ServerHazardAttributionScope : IDisposable
        {
            private readonly bool _prevHas;
            private readonly ulong _prevKiller;
            private readonly string? _prevWeapon;
            private bool _disposed;

            public ServerHazardAttributionScope(bool prevHas, ulong prevKiller, string? prevWeapon)
            {
                _prevHas = prevHas;
                _prevKiller = prevKiller;
                _prevWeapon = prevWeapon;
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _hasServerHazardOverride = _prevHas;
                _serverHazardKillerSteamId = _prevKiller;
                _serverHazardWeaponName = _prevWeapon;
            }
        }

        /// <summary>
        /// Pure-C# damage security evaluator (zero Unity/Valheim runtime dependencies).
        /// </summary>
        internal static bool EvaluateDamageSecurity(
            RoundPhase phase,
            bool senderIsKnownPlayer,
            bool senderIsAlive,
            bool isSelfTarget,
            bool hasAssassinDagger,
            float attackerToVictimDistMeters,
            float rawTotalDamage,
            out float validatedDamage,
            out bool consumeDagger,
            out bool rejectReasonIsDeadOrPhase)
        {
            return EvaluateDamageSecurity(
                phase,
                senderIsKnownPlayer,
                senderIsAlive,
                isSelfTarget,
                hasAssassinDagger,
                hasHarpoon: false,
                attackerToVictimDistMeters,
                rawTotalDamage,
                out validatedDamage,
                out consumeDagger,
                out _,
                out rejectReasonIsDeadOrPhase);
        }

        /// <summary>
        /// Pure-C# damage security evaluator supporting Assassin Dagger backstabs and Kraken Abyssal Harpoon shots.
        /// </summary>
        internal static bool EvaluateDamageSecurity(
            RoundPhase phase,
            bool senderIsKnownPlayer,
            bool senderIsAlive,
            bool isSelfTarget,
            bool hasAssassinDagger,
            bool hasHarpoon,
            float attackerToVictimDistMeters,
            float rawTotalDamage,
            out float validatedDamage,
            out bool consumeDagger,
            out bool consumeHarpoon,
            out bool rejectReasonIsDeadOrPhase)
        {
            validatedDamage = 0f;
            consumeDagger = false;
            consumeHarpoon = false;
            rejectReasonIsDeadOrPhase = false;

            if (phase != RoundPhase.Active)
            {
                rejectReasonIsDeadOrPhase = true;
                return false;
            }

            if (senderIsKnownPlayer && !senderIsAlive)
            {
                rejectReasonIsDeadOrPhase = true;
                return false;
            }

            if (float.IsNaN(rawTotalDamage) || float.IsInfinity(rawTotalDamage) || rawTotalDamage < 0f)
            {
                return false;
            }

            bool validDistance = !float.IsNaN(attackerToVictimDistMeters) &&
                                 !float.IsInfinity(attackerToVictimDistMeters) &&
                                 attackerToVictimDistMeters >= 0f;

            if (rawTotalDamage >= BackstabDetectionThreshold)
            {
                if (!isSelfTarget &&
                    hasAssassinDagger &&
                    validDistance &&
                    attackerToVictimDistMeters <= MaxBackstabDistanceMeters)
                {
                    validatedDamage = TttConstants.BackstabDamage;
                    consumeDagger = true;
                    return true;
                }

                return false;
            }

            if (hasHarpoon &&
                !isSelfTarget &&
                rawTotalDamage > MaxStandardHitDamage &&
                rawTotalDamage <= MaxHarpoonIncomingDamage &&
                validDistance &&
                attackerToVictimDistMeters <= MaxHarpoonDistanceMeters)
            {
                validatedDamage = rawTotalDamage > MaxHarpoonClampedDamage
                    ? MaxHarpoonClampedDamage
                    : rawTotalDamage;
                consumeHarpoon = true;
                return true;
            }

            validatedDamage = rawTotalDamage > MaxStandardHitDamage
                ? MaxStandardHitDamage
                : rawTotalDamage;
            return true;
        }

        /// <summary>
        /// Pure-C# damage security evaluator with ranged/melee split caps, Harpoon headshot clamping
        /// (evaluated before backstab threshold), and server-side rear-cone backstab verification.
        /// </summary>
        internal static bool EvaluateDamageSecurity(
            RoundPhase phase,
            bool senderIsKnownPlayer,
            bool senderIsAlive,
            bool isSelfTarget,
            bool hasAssassinDagger,
            bool hasHarpoon,
            float attackerToVictimDistMeters,
            float rawTotalDamage,
            out float validatedDamage,
            out bool consumeDagger,
            out bool consumeHarpoon,
            out bool rejectReasonIsDeadOrPhase,
            bool isRanged,
            bool isRearConeValid = true)
        {
            return EvaluateDamageSecurity(
                phase,
                senderIsKnownPlayer,
                senderIsAlive,
                isSelfTarget,
                hasAssassinDagger,
                hasHarpoon,
                attackerToVictimDistMeters,
                rawTotalDamage,
                out validatedDamage,
                out consumeDagger,
                out consumeHarpoon,
                out rejectReasonIsDeadOrPhase,
                isRanged,
                isRearConeValid,
                MaxStandardMeleeDamage,
                MaxStandardRangedDamage,
                MaxStandardMeleeDistanceMeters);
        }

        internal static bool IsGlobalRangedAccess(TttGameMode mode, RoundMutator mutators) =>
            mode == TttGameMode.Duel ||
            (mutators & RoundMutator.GoldenCrossbowsOnly) != 0;

        internal static bool IsGlobalRangedAccess(RoundStateMachine? fsm) =>
            fsm != null && IsGlobalRangedAccess(fsm.ActiveGameMode, fsm.ActiveMutators);

        internal static bool HasRangedCapability(PlayerSessionState? session)
        {
            if (session == null)
            {
                return false;
            }

            return session.HasRangedWeapon ||
                   session.HasHarpoon ||
                   session.HasGoldenCrossbow ||
                   session.HasFrostCrossbow ||
                   session.HasFlareGun ||
                   session.HasMisfireCrossbow;
        }

        /// <summary>
        /// Pure-C# damage security evaluator with dynamic weapon/mode/mutator damage & range envelopes.
        /// </summary>
        internal static bool EvaluateDamageSecurity(
            RoundPhase phase,
            bool senderIsKnownPlayer,
            bool senderIsAlive,
            bool isSelfTarget,
            bool hasAssassinDagger,
            bool hasHarpoon,
            float attackerToVictimDistMeters,
            float rawTotalDamage,
            out float validatedDamage,
            out bool consumeDagger,
            out bool consumeHarpoon,
            out bool rejectReasonIsDeadOrPhase,
            bool isRanged,
            bool isRearConeValid,
            float maxMeleeDamage,
            float maxRangedDamage,
            float maxMeleeDistanceMeters,
            bool enforceWeaponCapability = false,
            bool attackerHasRangedWeapon = false,
            bool hasGlobalRangedAccess = false,
            float maxHarpoonDamage = MaxHarpoonHeadshotIncomingDamage)
        {
            return EvaluateDamageSecurity(
                phase,
                senderIsKnownPlayer,
                senderIsAlive,
                isSelfTarget,
                hasAssassinDagger,
                hasHarpoon,
                attackerToVictimDistMeters,
                rawTotalDamage,
                out validatedDamage,
                out consumeDagger,
                out consumeHarpoon,
                out rejectReasonIsDeadOrPhase,
                isRanged,
                isRearConeValid,
                maxMeleeDamage,
                maxRangedDamage,
                maxMeleeDistanceMeters,
                enforceWeaponCapability,
                attackerHasRangedWeapon,
                hasGlobalRangedAccess,
                out _,
                maxHarpoonDamage);
        }

        /// <summary>
        /// Pure-C# damage security evaluator with dynamic weapon/mode/mutator envelopes and rejection reason reporting.
        /// </summary>
        internal static bool EvaluateDamageSecurity(
            RoundPhase phase,
            bool senderIsKnownPlayer,
            bool senderIsAlive,
            bool isSelfTarget,
            bool hasAssassinDagger,
            bool hasHarpoon,
            float attackerToVictimDistMeters,
            float rawTotalDamage,
            out float validatedDamage,
            out bool consumeDagger,
            out bool consumeHarpoon,
            out bool rejectReasonIsDeadOrPhase,
            bool isRanged,
            bool isRearConeValid,
            float maxMeleeDamage,
            float maxRangedDamage,
            float maxMeleeDistanceMeters,
            bool enforceWeaponCapability,
            bool attackerHasRangedWeapon,
            bool hasGlobalRangedAccess,
            out string rejectReason,
            float maxHarpoonDamage = MaxHarpoonHeadshotIncomingDamage)
        {
            validatedDamage = 0f;
            consumeDagger = false;
            consumeHarpoon = false;
            rejectReasonIsDeadOrPhase = false;
            rejectReason = string.Empty;

            if (phase != RoundPhase.Active)
            {
                rejectReasonIsDeadOrPhase = true;
                rejectReason = "phase_not_active";
                return false;
            }

            if (senderIsKnownPlayer && !senderIsAlive)
            {
                rejectReasonIsDeadOrPhase = true;
                rejectReason = "sender_dead";
                return false;
            }

            if (float.IsNaN(rawTotalDamage) || float.IsInfinity(rawTotalDamage) || rawTotalDamage < 0f)
            {
                rejectReason = "invalid_damage";
                return false;
            }

            if (enforceWeaponCapability &&
                isRanged &&
                !isSelfTarget &&
                !attackerHasRangedWeapon &&
                !hasHarpoon &&
                !hasGlobalRangedAccess)
            {
                rejectReason = "no_ranged_weapon";
                return false;
            }

            bool validDistance = !float.IsNaN(attackerToVictimDistMeters) &&
                                 !float.IsInfinity(attackerToVictimDistMeters) &&
                                 attackerToVictimDistMeters >= 0f;

            float effectiveHarpoonCap = !float.IsNaN(maxHarpoonDamage) &&
                                        !float.IsInfinity(maxHarpoonDamage) &&
                                        maxHarpoonDamage > 0f
                ? maxHarpoonDamage
                : MaxHarpoonHeadshotIncomingDamage;
            float harpoonTriggerThreshold = Math.Max(0f, maxRangedDamage);

            // Check Harpoon BEFORE the >= 500f backstab threshold so Harpoon headshots
            // (including CompetitiveHardcore 646.9 and Chaos 625.0) are accepted & consumed
            // instead of being dropped as "backstab_unauthorized".
            if (hasHarpoon &&
                isRanged &&
                !isSelfTarget &&
                rawTotalDamage > harpoonTriggerThreshold &&
                rawTotalDamage <= effectiveHarpoonCap &&
                validDistance &&
                attackerToVictimDistMeters <= MaxHarpoonDistanceMeters)
            {
                float harpoonClamp = Math.Min(MaxHarpoonClampedDamage, effectiveHarpoonCap);
                validatedDamage = rawTotalDamage > harpoonClamp
                    ? harpoonClamp
                    : rawTotalDamage;
                consumeHarpoon = true;
                return true;
            }

            if (rawTotalDamage >= BackstabDetectionThreshold)
            {
                // Mode-authorized high-damage melee (e.g. Murderer's Blade 999 pierce in Murder mode).
                if (!isRanged &&
                    !isSelfTarget &&
                    maxMeleeDamage >= BackstabDetectionThreshold)
                {
                    if (!validDistance || attackerToVictimDistMeters > maxMeleeDistanceMeters)
                    {
                        rejectReason = "melee_out_of_range";
                        return false;
                    }

                    validatedDamage = rawTotalDamage > maxMeleeDamage ? maxMeleeDamage : rawTotalDamage;
                    return true;
                }

                // Mode/multiplier-authorized high-damage ranged (e.g. Instagib/Vigilante Crossbow headshot).
                if (isRanged &&
                    !isSelfTarget &&
                    maxRangedDamage >= BackstabDetectionThreshold)
                {
                    if (!validDistance || attackerToVictimDistMeters > MaxStandardRangedDistanceMeters)
                    {
                        rejectReason = "ranged_out_of_range";
                        return false;
                    }

                    validatedDamage = rawTotalDamage > maxRangedDamage ? maxRangedDamage : rawTotalDamage;
                    return true;
                }

                if (!isRanged &&
                    !isSelfTarget &&
                    hasAssassinDagger &&
                    validDistance &&
                    attackerToVictimDistMeters <= MaxBackstabDistanceMeters &&
                    isRearConeValid)
                {
                    validatedDamage = TttConstants.BackstabDamage;
                    consumeDagger = true;
                    return true;
                }

                if (rawTotalDamage > Math.Max(maxMeleeDamage, maxRangedDamage))
                {
                    rejectReason = "backstab_unauthorized";
                    return false;
                }
            }

            // Self-targeted environmental damage (fall, fire, etc.) is bounded by MaxStandardHitDamage.
            if (isSelfTarget)
            {
                validatedDamage = rawTotalDamage > MaxStandardHitDamage
                    ? MaxStandardHitDamage
                    : rawTotalDamage;
                return true;
            }

            if (isRanged)
            {
                if (!validDistance || attackerToVictimDistMeters > MaxStandardRangedDistanceMeters)
                {
                    rejectReason = "ranged_out_of_range";
                    return false;
                }

                validatedDamage = rawTotalDamage > maxRangedDamage
                    ? maxRangedDamage
                    : rawTotalDamage;
                return true;
            }

            if (!validDistance || attackerToVictimDistMeters > maxMeleeDistanceMeters)
            {
                rejectReason = "melee_out_of_range";
                return false;
            }

            validatedDamage = rawTotalDamage > maxMeleeDamage
                ? maxMeleeDamage
                : rawTotalDamage;
            return true;
        }

        /// <summary>
        /// Pure-C# anti-spoofing validator for client-originated vanilla OnDeath RPCs.
        /// Rejects non-server OnDeath packets when the player is healthy and above the void kill zone.
        /// </summary>
        internal static bool ShouldRejectSpoofedOnDeath(
            bool isFromServer,
            float victimShadowHp,
            float victimLastY,
            float arenaElevationY)
        {
            if (isFromServer)
            {
                return false;
            }

            float safeArenaFloorY = arenaElevationY - TttConstants.VoidKillPlaneOffset + 5f;
            return victimShadowHp > 15f && victimLastY >= safeArenaFloorY;
        }

        /// <summary>
        /// Pure-C# authoritative attacker resolver (zero Unity/Valheim runtime dependencies).
        /// Never trusts client-claimed attacker IDs on self-targeted damage packets.
        /// </summary>
        internal static ulong ResolveAuthoritativeAttacker(
            ulong senderSteamId,
            ulong victimSteamId,
            ulong clientClaimedAttackerSteamId,
            ulong recentShoverSteamId,
            bool withinShoveWindow,
            bool hasServerHazardOverride,
            ulong serverHazardKillerSteamId)
        {
            _ = clientClaimedAttackerSteamId; // Explicitly ignored — never trust client-forged attacker ZDOID.

            if (hasServerHazardOverride)
            {
                return serverHazardKillerSteamId;
            }

            if (senderSteamId != 0UL && senderSteamId != victimSteamId)
            {
                return senderSteamId;
            }

            if (withinShoveWindow && recentShoverSteamId != 0UL && recentShoverSteamId != victimSteamId)
            {
                return recentShoverSteamId;
            }

            return 0UL;
        }

        [HarmonyPatch(typeof(ZRoutedRpc), nameof(ZRoutedRpc.HandleRoutedRPC))]
        [HarmonyPrefix]
        private static bool HandleRoutedRpcPrefix(ZRoutedRpc __instance, ZRoutedRpc.RoutedRPCData data)
        {
            return EvaluateRoutedRpc(__instance, data);
        }

        [HarmonyPatch(typeof(ZRoutedRpc), nameof(ZRoutedRpc.RouteRPC))]
        [HarmonyPrefix]
        private static bool RouteRpcPrefix(ZRoutedRpc __instance, ZRoutedRpc.RoutedRPCData rpcData)
        {
            return EvaluateRoutedRpc(__instance, rpcData);
        }

        private static bool EvaluateRoutedRpc(ZRoutedRpc __instance, ZRoutedRpc.RoutedRPCData data)
        {
            if (data == null)
            {
                return true;
            }

            if (!TttSessionGate.IsActiveOrHeadlessTest)
            {
                return true;
            }

            ZNet? znet = ZNet.instance;
            if (znet == null || !znet.IsServer())
            {
                return true;
            }

            // RPC_RoutedRPC invokes HandleRoutedRPC(data) and then RouteRPC(data) on the exact same
            // RoutedRPCData instance. Reuse the first decision so damage/effects are never double-processed.
            if (TryGetCachedDecision(data, out bool cachedAllow))
            {
                return cachedAllow;
            }

            bool allow = EvaluateRoutedRpcCore(__instance, data);
            StoreCachedDecision(data, allow);
            return allow;
        }

        private static bool TryGetCachedDecision(object dataRef, out bool allow)
        {
            object?[]? refs = _dedupeRefs;
            bool[]? allows = _dedupeAllows;
            if (refs != null && allows != null)
            {
                for (int i = 0; i < DedupeRingSize; i++)
                {
                    if (ReferenceEquals(refs[i], dataRef))
                    {
                        allow = allows[i];
                        return true;
                    }
                }
            }

            allow = true;
            return false;
        }

        private static void StoreCachedDecision(object dataRef, bool allow)
        {
            if (_dedupeRefs == null || _dedupeAllows == null)
            {
                _dedupeRefs = new object?[DedupeRingSize];
                _dedupeAllows = new bool[DedupeRingSize];
                _dedupeWriteIndex = 0;
            }

            int idx = _dedupeWriteIndex;
            _dedupeRefs[idx] = dataRef;
            _dedupeAllows[idx] = allow;
            _dedupeWriteIndex = (idx + 1) % DedupeRingSize;
        }

        private static bool EvaluateRoutedRpcCore(ZRoutedRpc __instance, ZRoutedRpc.RoutedRPCData data)
        {
            int hash = data.m_methodHash;
            long serverPeerId = __instance.GetServerPeerID();

            // Drop floating damage numbers on the server.
            if (hash == HashRpcDamageText)
            {
                return false;
            }

            // Allow RPC_Remove from a peer ONLY when authorized in /ttt_edit arena edit mode.
            if (hash == HashRpcRemove)
            {
                return ShouldAllowRpcRemove(data.m_senderPeerID);
            }

            // Block unauthorized world/character-mutating vanilla RPCs from non-server senders
            // (prevents hammer-deleting arena pieces, client teleport hacks, self-heals, and status-effect injection).
            if (hash == HashSpawnObject ||
                hash == HashRpcTeleportTo ||
                hash == HashRpcHeal ||
                hash == HashAddStatusEffect)
            {
                return data.m_senderPeerID == serverPeerId;
            }

            // Block remote UseDoor interactions targeting locked containment gates regardless of sender/owner.
            if (hash == HashUseDoor)
            {
                Func<uint, uint, bool>? isDoorLocked = IsDoorZdoLocked;
                if (isDoorLocked != null && isDoorLocked((uint)data.m_targetZDO.UserID, data.m_targetZDO.ID))
                {
                    return false;
                }

                return true;
            }

            // Block SetText from dead players or during non-Wait phases (prevents dead sign ghostwriting).
            if (hash == HashSetText)
            {
                RoundStateMachine fsm = RoundStateMachine.Instance;
                if (fsm.CurrentPhase != RoundPhase.Wait)
                {
                    return false;
                }

                if (SteamIdResolver.TryResolveFromPeerId(data.m_senderPeerID, out ulong signSenderSteamId) &&
                    fsm.TryGetSession(signSenderSteamId, out PlayerSessionState? signSender) &&
                    !signSender.IsAlive)
                {
                    return false;
                }

                return true;
            }

            // Intercept vanilla Talker.Say and Chat.SendText to prevent global world-bubble/chat/ping leaks.
            if (hash == HashSay || hash == HashChatMessage)
            {
                if (data.m_parameters != null)
                {
                    int pos = data.m_parameters.GetPos();
                    try
                    {
                        if (hash == HashChatMessage)
                        {
                            _ = data.m_parameters.ReadVector3();
                        }

                        int chatType = data.m_parameters.ReadInt();
                        var userInfo = new UserInfo();
                        userInfo.Deserialize(ref data.m_parameters);
                        string rawText = data.m_parameters.ReadString();

                        // Always drop minimap pings silently.
                        if (chatType != (int)Talker.Type.Ping &&
                            SteamIdResolver.TryResolveFromPeerId(data.m_senderPeerID, out ulong senderSteamId))
                        {
                            string safeText = TttTextSanitizer.SanitizeRichText(rawText);
                            if (safeText.Length > 0)
                            {
                                OnVanillaChatBlocked?.Invoke(senderSteamId, safeText);
                            }
                        }
                    }
                    catch
                    {
                        // Malformed payload dropped cleanly.
                    }
                    finally
                    {
                        data.m_parameters.SetPos(pos);
                    }
                }

                return false;
            }

            // Suppress vanilla OnDeath kill-feed broadcast; trigger silent death fallback only if authorized & Active.
            if (hash == HashOnDeath)
            {
                TryTriggerNonPvpFallbackDeath(__instance, data);
                return false;
            }

            // Authoritative PvP Damage firewall, Karma scaling, ShadowHpAuditor & lethal suppression.
            if (hash == HashRpcDamage)
            {
                return ProcessDamageRpc(data);
            }

            return true;
        }

        private static void TryTriggerNonPvpFallbackDeath(ZRoutedRpc __instance, ZRoutedRpc.RoutedRPCData data)
        {
            RoundStateMachine fsm = RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active)
            {
                return;
            }

            long serverPeerId = __instance.GetServerPeerID();
            bool isFromServer = data.m_senderPeerID == serverPeerId;
            bool hasSenderSteamId = SteamIdResolver.TryResolveFromPeerId(data.m_senderPeerID, out ulong senderSteamId);
            float now = ZNet.instance != null ? (float)ZNet.instance.GetTimeSeconds() : 0f;

            if (TryFindSessionForTargetZdo(data.m_targetZDO, out PlayerSessionState? victim, out Vector3 pos) &&
                victim != null)
            {
                bool authorized = isFromServer ||
                                  victim.PeerId == data.m_senderPeerID ||
                                  (hasSenderSteamId && senderSteamId == victim.SteamId);
                if (!authorized || !victim.IsAlive)
                {
                    return;
                }

                if (ShouldRejectSpoofedOnDeath(isFromServer, victim.ShadowHp, victim.LastY, fsm.Settings.ArenaElevationY))
                {
                    return;
                }

                bool withinShoveWindow = victim.LastDamagedBySteamId != 0UL &&
                                         victim.LastDamagedBySteamId != victim.SteamId &&
                                         (now - victim.LastDamagedWorldTime) <= ShoveAttributionWindowSeconds;
                ulong killerSteamId = ResolveAuthoritativeAttacker(
                    senderSteamId: victim.SteamId,
                    victimSteamId: victim.SteamId,
                    clientClaimedAttackerSteamId: 0UL,
                    recentShoverSteamId: victim.LastDamagedBySteamId,
                    withinShoveWindow: withinShoveWindow,
                    hasServerHazardOverride: _hasServerHazardOverride,
                    serverHazardKillerSteamId: _serverHazardKillerSteamId);

                string weapon = _hasServerHazardOverride && !string.IsNullOrEmpty(_serverHazardWeaponName)
                    ? _serverHazardWeaponName!
                    : (killerSteamId != 0UL && !string.IsNullOrEmpty(victim.LastDamagedWeapon)
                        ? victim.LastDamagedWeapon
                        : "Environment");

                fsm.HandlePlayerDeath(
                    victim.SteamId,
                    killerSteamId,
                    weapon,
                    0f,
                    pos.x,
                    pos.y,
                    pos.z);
                return;
            }

            // Only allow targetless OnDeath to kill the authenticated sender themselves.
            if (data.m_targetZDO == ZDOID.None &&
                hasSenderSteamId &&
                fsm.TryGetSession(senderSteamId, out PlayerSessionState? senderSession) &&
                senderSession.IsAlive)
            {
                if (ShouldRejectSpoofedOnDeath(isFromServer, senderSession.ShadowHp, senderSession.LastY, fsm.Settings.ArenaElevationY))
                {
                    return;
                }
                bool withinShoveWindow = senderSession.LastDamagedBySteamId != 0UL &&
                                         senderSession.LastDamagedBySteamId != senderSession.SteamId &&
                                         (now - senderSession.LastDamagedWorldTime) <= ShoveAttributionWindowSeconds;
                ulong killerSteamId = ResolveAuthoritativeAttacker(
                    senderSteamId: senderSession.SteamId,
                    victimSteamId: senderSession.SteamId,
                    clientClaimedAttackerSteamId: 0UL,
                    recentShoverSteamId: senderSession.LastDamagedBySteamId,
                    withinShoveWindow: withinShoveWindow,
                    hasServerHazardOverride: _hasServerHazardOverride,
                    serverHazardKillerSteamId: _serverHazardKillerSteamId);

                string weapon = _hasServerHazardOverride && !string.IsNullOrEmpty(_serverHazardWeaponName)
                    ? _serverHazardWeaponName!
                    : (killerSteamId != 0UL && !string.IsNullOrEmpty(senderSession.LastDamagedWeapon)
                        ? senderSession.LastDamagedWeapon
                        : "Environment");

                fsm.HandlePlayerDeath(
                    senderSession.SteamId,
                    killerSteamId,
                    weapon,
                    0f,
                    senderSession.LastX,
                    senderSession.LastY,
                    senderSession.LastZ);
            }
        }

        private static bool ProcessDamageRpc(ZRoutedRpc.RoutedRPCData data)
        {
            if (!TryFindSessionForTargetZdo(data.m_targetZDO, out PlayerSessionState? victim, out Vector3 victimPos, out Player? victimPlayer))
            {
                // Non-player target (arena prop, destructible, etc.)
                return true;
            }

            if (victim == null || !victim.IsAlive)
            {
                return false;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            bool isPostPvpSkirmish = fsm.CurrentPhase == RoundPhase.Post && fsm.Settings.PostRoundPvpEnabled;
            if (fsm.CurrentPhase != RoundPhase.Active && !isPostPvpSkirmish)
            {
                // Block pre-round and post-round player damage completely unless PostRoundPvpEnabled.
                return false;
            }

            if (data.m_parameters == null)
            {
                return false;
            }

            int pos = data.m_parameters.GetPos();
            bool forwardToVanilla = true;

            try
            {
                var hit = new HitData();
                hit.Deserialize(ref data.m_parameters);

                bool senderResolved = SteamIdResolver.TryResolveFromPeerId(data.m_senderPeerID, out ulong senderSteamId);
                PlayerSessionState? senderSession = null;
                bool senderIsKnownPlayer = senderResolved && fsm.TryGetSession(senderSteamId, out senderSession);
                bool senderIsAlive = senderSession != null && senderSession.IsAlive;
                bool isSelfTarget = senderResolved && senderSteamId == victim.SteamId;

                // Rigged Misfire Arbalest server intercept: detonate on the non-Traitor attacker
                // only when firing a ranged shot at another player during Active (never on melee, fall/self-damage, Post, or Traitors).
                if (!isPostPvpSkirmish &&
                    !_hasServerHazardOverride &&
                    senderSession != null &&
                    senderSession.IsAlive &&
                    senderSession.Role != TttRole.Traitor &&
                    !isSelfTarget &&
                    hit.m_ranged &&
                    senderSession.HoldingRiggedArbalestFromTraitor != 0UL)
                {
                    ulong saboteurSteamId = senderSession.HoldingRiggedArbalestFromTraitor;
                    senderSession.HoldingRiggedArbalestFromTraitor = 0UL;

                    bool misfireLethal = fsm.ShadowHpAuditor.ApplyAuthoritativeDamage(
                        senderSession.SteamId,
                        saboteurSteamId,
                        MisfireSelfBlastDamage,
                        MisfireWeaponName,
                        0f,
                        senderSession.LastX,
                        senderSession.LastY,
                        senderSession.LastZ,
                        out _);

                    if (misfireLethal)
                    {
                        fsm.HandlePlayerDeath(
                            senderSession.SteamId,
                            saboteurSteamId,
                            MisfireWeaponName,
                            0f,
                            senderSession.LastX,
                            senderSession.LastY,
                            senderSession.LastZ);
                    }

                    forwardToVanilla = false;
                    return false;
                }

                ulong clientClaimedAttacker = 0UL;
                if (hit.m_attacker != ZDOID.None &&
                    TryFindSessionForTargetZdo(hit.m_attacker, out PlayerSessionState? attackerByZdo, out _) &&
                    attackerByZdo != null)
                {
                    clientClaimedAttacker = attackerByZdo.SteamId;
                }

                float now = ZNet.instance != null ? (float)ZNet.instance.GetTimeSeconds() : 0f;
                bool withinShoveWindow = victim.LastDamagedBySteamId != 0UL &&
                                         victim.LastDamagedBySteamId != victim.SteamId &&
                                         (now - victim.LastDamagedWorldTime) <= ShoveAttributionWindowSeconds;

                ulong attackerSteamId = ResolveAuthoritativeAttacker(
                    senderSteamId: senderResolved ? senderSteamId : 0UL,
                    victimSteamId: victim.SteamId,
                    clientClaimedAttackerSteamId: clientClaimedAttacker,
                    recentShoverSteamId: victim.LastDamagedBySteamId,
                    withinShoveWindow: withinShoveWindow,
                    hasServerHazardOverride: _hasServerHazardOverride,
                    serverHazardKillerSteamId: _serverHazardKillerSteamId);

                PlayerSessionState? attacker = null;
                if (attackerSteamId != 0UL)
                {
                    fsm.TryGetSession(attackerSteamId, out attacker);
                }

                // Jester 0-damage enforcement: drop outgoing PvP damage from roles blocked from dealing damage.
                if (!_hasServerHazardOverride &&
                    !isSelfTarget &&
                    ((senderSession != null && IsRoleBlockedFromDealingDamage(senderSession.Role)) ||
                     (attacker != null && attacker.SteamId != victim.SteamId && IsRoleBlockedFromDealingDamage(attacker.Role))))
                {
                    forwardToVanilla = false;
                    return false;
                }

                // Draugr Outbreak: block friendly fire between two Infected players and block Infected ranged attacks.
                if (!_hasServerHazardOverride &&
                    !isSelfTarget &&
                    ((senderSession != null && IsBlockedInfectedFriendlyFire(senderSession.Role, victim.Role)) ||
                     (attacker != null && attacker.SteamId != victim.SteamId && IsBlockedInfectedFriendlyFire(attacker.Role, victim.Role)) ||
                     (senderSession != null && IsBlockedInfectedRangedAttack(senderSession.Role, hit.m_ranged)) ||
                     (attacker != null && attacker.SteamId != victim.SteamId && IsBlockedInfectedRangedAttack(attacker.Role, hit.m_ranged))))
                {
                    forwardToVanilla = false;
                    return false;
                }

                Vector3 attackerPos = attacker != null
                    ? new Vector3(attacker.LastX, attacker.LastY, attacker.LastZ)
                    : victimPos;
                float attackerToVictimDist = attacker != null
                    ? Vector3.Distance(attackerPos, victimPos)
                    : float.MaxValue;

                float rawTotalDamage = hit.GetTotalDamage();
                float validatedDamage;
                bool consumeDagger = false;
                bool consumeHarpoon = false;

                float maxMeleeDamage = WeaponStatRegistry.ComputeMaxAllowedMeleeDamage(
                    fsm.Settings.WeaponDamageMultiplier,
                    fsm.ActiveGameMode,
                    fsm.ActiveMutators);
                // In Murder mode, only the Murderer (TttRole.Traitor) gets the 999f MurderKnife melee cap.
                if (fsm.ActiveGameMode == TttGameMode.Murder &&
                    (senderSession == null || senderSession.Role != TttRole.Traitor))
                {
                    maxMeleeDamage = WeaponStatRegistry.ComputeMaxAllowedMeleeDamage(
                        fsm.Settings.WeaponDamageMultiplier,
                        TttGameMode.ClassicTtt,
                        fsm.ActiveMutators);
                }

                float maxRangedDamage = WeaponStatRegistry.ComputeMaxAllowedRangedDamage(
                    fsm.Settings.WeaponDamageMultiplier,
                    fsm.Settings.HeadshotMultiplier,
                    fsm.ActiveGameMode,
                    fsm.ActiveMutators);
                float maxMeleeDistance = WeaponStatRegistry.ComputeMaxAllowedMeleeDistance(
                    fsm.ActiveGameMode,
                    fsm.ActiveMutators);
                float dynamicHarpoonCap = WeaponStatRegistry.ComputeMaxAllowedHarpoonDamage(
                    fsm.Settings.WeaponDamageMultiplier,
                    fsm.Settings.HeadshotMultiplier);

                if (isPostPvpSkirmish)
                {
                    if ((senderIsKnownPlayer && !senderIsAlive) ||
                        float.IsNaN(rawTotalDamage) ||
                        float.IsInfinity(rawTotalDamage) ||
                        rawTotalDamage <= 0f)
                    {
                        forwardToVanilla = false;
                        return false;
                    }

                    float postCap = hit.m_ranged ? maxRangedDamage : maxMeleeDamage;
                    float clampedPost = Math.Min(rawTotalDamage, postCap);
                    // Keep post-round skirmishes non-lethal so vanilla OnDeath / respawn artifacts never trigger in Post.
                    float maxNonLethal = Math.Max(0.1f, victim.ShadowHp - 1f);
                    float postApplied = Math.Min(clampedPost, maxNonLethal);
                    victim.ShadowHp = Math.Max(1f, victim.ShadowHp - postApplied);

                    if (postApplied < rawTotalDamage)
                    {
                        float postScale = rawTotalDamage > 0.0001f ? (postApplied / rawTotalDamage) : 0f;
                        hit.m_damage.Modify(postScale);
                        var postPkg = new ZPackage();
                        hit.Serialize(ref postPkg);
                        data.m_parameters.Load(postPkg.GetArray());
                        pos = 0;
                    }

                    return true;
                }

                if (_hasServerHazardOverride)
                {
                    if (float.IsNaN(rawTotalDamage) || float.IsInfinity(rawTotalDamage) || rawTotalDamage < 0f)
                    {
                        forwardToVanilla = false;
                        return false;
                    }

                    validatedDamage = rawTotalDamage;
                }
                else
                {
                    bool hasDagger = senderSession != null && senderSession.HasAssassinDagger;
                    bool hasHarpoon = senderSession != null && senderSession.HasHarpoon;
                    bool isRearConeValid = true;
                    if (victimPlayer != null &&
                        victimPlayer.transform != null &&
                        attacker != null &&
                        attacker.SteamId != victim.SteamId)
                    {
                        Vector3 victimFwd = victimPlayer.transform.forward;
                        isRearConeValid = CombatMath.IsBackstab(
                            victimFwd.x, victimFwd.y, victimFwd.z,
                            victimPos.x, victimPos.y, victimPos.z,
                            attackerPos.x, attackerPos.y, attackerPos.z,
                            dotThreshold: ServerBackstabRearConeThreshold);
                    }

                    if (!EvaluateDamageSecurity(
                            fsm.CurrentPhase,
                            senderIsKnownPlayer,
                            senderIsAlive,
                            isSelfTarget,
                            hasDagger,
                            hasHarpoon,
                            attackerToVictimDist,
                            rawTotalDamage,
                            out validatedDamage,
                            out consumeDagger,
                            out consumeHarpoon,
                            out _,
                            isRanged: hit.m_ranged,
                            isRearConeValid: isRearConeValid,
                            maxMeleeDamage: maxMeleeDamage,
                            maxRangedDamage: maxRangedDamage,
                            maxMeleeDistanceMeters: maxMeleeDistance,
                            enforceWeaponCapability: true,
                            attackerHasRangedWeapon: HasRangedCapability(senderSession),
                            hasGlobalRangedAccess: IsGlobalRangedAccess(fsm),
                            out _,
                            maxHarpoonDamage: dynamicHarpoonCap))
                    {
                        forwardToVanilla = false;
                        return false;
                    }
                }

                string weaponName = _hasServerHazardOverride && !string.IsNullOrEmpty(_serverHazardWeaponName)
                    ? _serverHazardWeaponName!
                    : ResolveWeaponName(hit, attackerSteamId, attacker, consumeDagger, consumeHarpoon);

                // Server-enforce 8.0s cooldown on Viking Crowbar heavy secondary shoves.
                if (!_hasServerHazardOverride &&
                    !isSelfTarget &&
                    !hit.m_ranged &&
                    senderSession != null &&
                    hit.m_pushForce >= CrowbarShovePushForceThreshold &&
                    (string.Equals(weaponName, "Viking Crowbar", StringComparison.Ordinal) ||
                     (hit.m_skill == Skills.SkillType.Axes && hit.m_damage.m_blunt > 0f)))
                {
                    if (IsCrowbarShoveOnCooldown(senderSession.LastCrowbarShoveWorldTime, now))
                    {
                        forwardToVanilla = false;
                        return false;
                    }

                    senderSession.LastCrowbarShoveWorldTime = now;
                }

                // Clear HasAssassinDagger on BOTH lethal backstabs AND frontal dagger strikes to eliminate client/server desync.
                if (senderSession != null && senderSession.HasAssassinDagger)
                {
                    bool frontalDaggerHit =
                        !_hasServerHazardOverride &&
                        !isSelfTarget &&
                        !hit.m_ranged &&
                        hit.m_skill == Skills.SkillType.Knives &&
                        (string.Equals(weaponName, "Runic Assassin Dagger", StringComparison.Ordinal) ||
                         (hit.m_damage.m_pierce > 0f && hit.m_damage.m_slash > 0f));
                    if (consumeDagger || frontalDaggerHit)
                    {
                        senderSession.HasAssassinDagger = false;
                    }
                }

                if (consumeHarpoon && senderSession != null)
                {
                    senderSession.HasHarpoon = false;
                }

                float karmaScale = 1.0f;
                int minKarma = fsm.Settings.MinKarma;
                int maxKarma = fsm.Settings.StartingKarma;
                if (fsm.ActiveGameMode == TttGameMode.ClassicTtt &&
                    fsm.Settings.KarmaDamageScalingEnabled &&
                    attacker != null &&
                    attacker.SteamId != victim.SteamId)
                {
                    karmaScale = KarmaManager.ComputeDamageScale(
                        attacker.Karma,
                        minKarma,
                        maxKarma,
                        fsm.Settings.KarmaDamageScalingEnabled,
                        fsm.Settings.KarmaMinDamageMultiplier);
                }

                bool isRangedHeadshot = hit.m_weakSpot > 0 && hit.m_ranged;
                float effectiveArmor = victim.HasBodyArmor
                    ? Math.Max(0f, fsm.Settings.BodyArmorValue)
                    : victim.ShadowArmor;
                float armorFactor = isRangedHeadshot
                    ? 1.0f
                    : CombatMath.ComputeArmorDamageMultiplier(effectiveArmor);
                float targetIncomingScale = fsm.GetIncomingDamageScaleForTarget(victim.SteamId);
                float scaledTotalDamage = validatedDamage * karmaScale * armorFactor * targetIncomingScale;

                // Clamp friendly-fire Karma damage penalty to victim's remaining ShadowHp so overkill never double-penalizes.
                if (fsm.ActiveGameMode == TttGameMode.ClassicTtt &&
                    attacker != null &&
                    attacker.SteamId != victim.SteamId &&
                    KarmaManager.IsSameTeam(attacker.Role, victim.Role))
                {
                    float effectiveFriendlyDamage = Math.Min(victim.ShadowHp, scaledTotalDamage);
                    if (effectiveFriendlyDamage > 0f)
                    {
                        int penalty = KarmaManager.ComputeDamagePenalty(effectiveFriendlyDamage, victim.Karma, maxKarma);
                        attacker.Karma = fsm.KarmaManager.ApplyDelta(attacker.SteamId, -penalty, minKarma, maxKarma);
                        attacker.FriendlyDamageDealt += effectiveFriendlyDamage;
                        fsm.MarkFriendlyFireOffender(attacker.SteamId);
                    }
                }

                float killDistance = attacker != null && attacker.SteamId != victim.SteamId
                    ? attackerToVictimDist
                    : 0f;

                if (attackerSteamId != 0UL && attackerSteamId != victim.SteamId && scaledTotalDamage > 0f)
                {
                    victim.LastDamagedBySteamId = attackerSteamId;
                    victim.LastDamagedWorldTime = now;
                    victim.LastDamagedWeapon = weaponName;
                }

                bool isLethal = fsm.ShadowHpAuditor.ApplyAuthoritativeDamage(
                    victim.SteamId,
                    attackerSteamId,
                    scaledTotalDamage,
                    weaponName,
                    killDistance,
                    victimPos.x,
                    victimPos.y,
                    victimPos.z,
                    out _);

                if (validatedDamage > 0f && scaledTotalDamage > 0f)
                {
                    fsm.RecordDamage(
                        victim.SteamId,
                        attackerSteamId,
                        victimPos.x,
                        victimPos.y,
                        victimPos.z,
                        weaponName);
                }

                if (isLethal)
                {
                    fsm.HandlePlayerDeath(
                        victim.SteamId,
                        attackerSteamId,
                        weaponName,
                        killDistance,
                        victimPos.x,
                        victimPos.y,
                        victimPos.z);
                    forwardToVanilla = false;
                }
                else if (karmaScale < 0.999f || validatedDamage < rawTotalDamage || targetIncomingScale < 0.999f)
                {
                    // Do NOT bake armorFactor into the forwarded HitData: the victim client's
                    // HitData.ApplyArmor applies the single BodyArmor reduction once.
                    float forwardScale = rawTotalDamage > 0.0001f
                        ? (karmaScale * targetIncomingScale * (validatedDamage / rawTotalDamage))
                        : 0f;
                    hit.m_damage.Modify(forwardScale);

                    var pkg = new ZPackage();
                    hit.Serialize(ref pkg);
                    data.m_parameters.Load(pkg.GetArray());
                    pos = 0;
                }
            }
            catch
            {
                // On malformed HitData, drop the packet safely without breaking ZPackage stream.
                forwardToVanilla = false;
            }
            finally
            {
                data.m_parameters.SetPos(pos);
            }

            return forwardToVanilla;
        }

        private static string ResolveWeaponName(
            HitData hit,
            ulong attackerSteamId,
            PlayerSessionState? attackerSession,
            bool consumeDagger,
            bool consumeHarpoon)
        {
            if (attackerSteamId == 0UL)
            {
                return hit.m_hitType.ToString();
            }

            if (consumeDagger)
            {
                if (attackerSession != null)
                {
                    attackerSession.LastEquippedWeaponName = "Runic Assassin Dagger";
                }
                return "Runic Assassin Dagger";
            }

            if (consumeHarpoon)
            {
                if (attackerSession != null)
                {
                    attackerSession.LastEquippedWeaponName = "Kraken Abyssal Harpoon";
                }
                return "Kraken Abyssal Harpoon";
            }

            if (TryResolveEquippedWeaponProfileForSession(attackerSession, hit.m_attacker, out WeaponStatProfile equipped))
            {
                if (attackerSession != null)
                {
                    attackerSession.LastEquippedWeaponName = equipped.DisplayName;
                }

                if (IsProfileConsistentWithHit(equipped, hit.m_ranged))
                {
                    return equipped.DisplayName;
                }
            }

            if (attackerSession != null && !string.IsNullOrEmpty(attackerSession.LastEquippedWeaponName))
            {
                return attackerSession.LastEquippedWeaponName;
            }

            if (hit.m_damage.m_pierce >= TttConstants.BackstabDamage * 0.5f)
            {
                return "Runic Assassin Dagger";
            }

            if (hit.m_ranged)
            {
                return "Ranged Weapon";
            }

            return hit.m_skill != Skills.SkillType.None ? hit.m_skill.ToString() : "Melee";
        }

        private static bool IsProfileConsistentWithHit(WeaponStatProfile profile, bool hitIsRanged)
        {
            if (hitIsRanged)
            {
                return profile.CanHeadshot ||
                       profile.FirstPersonConvergence ||
                       profile.Category == WeaponCategory.FloorGrenade;
            }

            return !profile.FirstPersonConvergence ||
                   string.Equals(profile.PrefabId, TttWeaponIds.SkirmishSpear, StringComparison.Ordinal) ||
                   string.Equals(profile.PrefabId, TttWeaponIds.MurderKnife, StringComparison.Ordinal) ||
                   string.Equals(profile.PrefabId, TttShopItemIds.Harpoon, StringComparison.Ordinal);
        }

        private static bool TryResolveEquippedWeaponProfileForSession(
            PlayerSessionState? session,
            ZDOID attackerZdo,
            out WeaponStatProfile profile)
        {
            Player? attackerPlayer = FindPlayerForAttacker(session, attackerZdo);
            if (attackerPlayer != null)
            {
                ItemDrop.ItemData? current = attackerPlayer.GetCurrentWeapon();
                if (VikingArsenalFactory.TryResolveWeaponProfile(current, out profile))
                {
                    return true;
                }

                VisEquipment? vis = attackerPlayer.GetVisEquipment();
                if (vis != null)
                {
                    if (VikingArsenalFactory.TryResolveWeaponByPrefabHash(vis.m_currentRightItemHash, out profile) ||
                        VikingArsenalFactory.TryResolveWeaponByPrefabHash(vis.m_rightItem, out profile) ||
                        VikingArsenalFactory.TryResolveWeaponByPrefabHash(vis.m_currentLeftItemHash, out profile) ||
                        VikingArsenalFactory.TryResolveWeaponByPrefabHash(vis.m_leftItem, out profile))
                    {
                        return true;
                    }
                }
            }

            profile = null!;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsListenHost()
        {
            return ZNet.instance != null && !ZNet.instance.IsDedicated() && !Jotunn.Managers.GUIManager.IsHeadless();
        }

        private static Player? FindPlayerForAttacker(PlayerSessionState? session, ZDOID attackerZdo)
        {
            List<Player>? players = Player.GetAllPlayers();
            if (players == null)
            {
                return null;
            }

            long targetPeer = session?.PeerId ?? 0L;
            long serverPeer = ZRoutedRpc.instance != null ? ZRoutedRpc.instance.GetServerPeerID() : 0L;
            bool isListenHost = IsListenHost();

            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p == null)
                {
                    continue;
                }

                if (attackerZdo != ZDOID.None && p.GetZDOID() == attackerZdo)
                {
                    return p;
                }

                if (targetPeer != 0L)
                {
                    long ownerPeer = (isListenHost && p == Player.m_localPlayer && serverPeer != 0L)
                        ? serverPeer
                        : p.GetOwner();
                    if (ownerPeer == targetPeer)
                    {
                        return p;
                    }
                }
            }

            return null;
        }

        private static bool TryFindSessionForTargetZdo(ZDOID targetZdo, out PlayerSessionState? session, out Vector3 position)
        {
            return TryFindSessionForTargetZdo(targetZdo, out session, out position, out _);
        }

        private static bool TryFindSessionForTargetZdo(
            ZDOID targetZdo,
            out PlayerSessionState? session,
            out Vector3 position,
            out Player? matchedPlayer)
        {
            session = null;
            position = Vector3.zero;
            matchedPlayer = null;
            if (targetZdo == ZDOID.None)
            {
                return false;
            }

            RoundStateMachine fsm = RoundStateMachine.Instance;
            List<Player> players = Player.GetAllPlayers();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || p.GetZDOID() != targetZdo)
                    {
                        continue;
                    }

                    position = p.transform.position;
                    long ownerPeerId = p.GetOwner();
                    if (IsListenHost() && p == Player.m_localPlayer && ZRoutedRpc.instance != null)
                    {
                        ownerPeerId = ZRoutedRpc.instance.GetServerPeerID();
                    }
                    if (fsm.TryGetSessionByPeer(ownerPeerId, out PlayerSessionState foundByOwner))
                    {
                        session = foundByOwner;
                        matchedPlayer = p;
                        return true;
                    }
                }
            }

            ZNet? znet = ZNet.instance;
            if (znet != null)
            {
                if (IsListenHost() && znet.m_characterID == targetZdo && ZRoutedRpc.instance != null)
                {
                    if (fsm.TryGetSessionByPeer(ZRoutedRpc.instance.GetServerPeerID(), out PlayerSessionState localSession))
                    {
                        session = localSession;
                        position = new Vector3(localSession.LastX, localSession.LastY, localSession.LastZ);
                        return true;
                    }
                }

                List<ZNetPeer> peers = znet.GetPeers();
                if (peers != null)
                {
                    for (int i = 0; i < peers.Count; i++)
                    {
                        ZNetPeer peer = peers[i];
                        if (peer.m_characterID == targetZdo && fsm.TryGetSessionByPeer(peer.m_uid, out PlayerSessionState peerSession))
                        {
                            session = peerSession;
                            position = new Vector3(peerSession.LastX, peerSession.LastY, peerSession.LastZ);
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.SendPlayerList))]
        [HarmonyPrefix]
        private static void StripPlayerListPositionsPrefix(ZNet __instance)
        {
            ScrubPlayerList(__instance);
        }

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.UpdatePlayerList))]
        [HarmonyPostfix]
        private static void StripPlayerListPositionsPostfix(ZNet __instance)
        {
            ScrubPlayerList(__instance);
        }

        private static void ScrubPlayerList(ZNet znet)
        {
            if (znet == null || !znet.IsServer() || znet.m_players == null)
            {
                return;
            }

            if (!TttSessionGate.IsActiveOrHeadlessTest)
            {
                return;
            }

            for (int i = 0; i < znet.m_players.Count; i++)
            {
                ZNet.PlayerInfo info = znet.m_players[i];
                info.m_publicPosition = false;
                info.m_position = Vector3.zero;
                znet.m_players[i] = info;
            }
        }
    }
}
