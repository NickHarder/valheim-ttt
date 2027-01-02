using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.UI;

namespace ValheimTTT.Combat
{
    /// <summary>
    /// Pure-C# server-authoritative state for Paired 2-Way Bifrost Pocket Portals.
    /// Supports any player, thrown bomb, or dragged corpse transiting between Anchor A and Anchor B
    /// for up to 25 seconds or 4 total transits, with zero ZDO secret writes and zero Valheim DLL dependencies.
    /// </summary>
    public sealed class PocketPortalPairEngine
    {
        public const float PocketPortalDurationSec = 25f;
        public const int PocketPortalMaxTransits = 4;
        public const float DefaultTriggerRadiusMeters = 1.75f;
        public const float DefaultTransitCooldownSec = 1.5f;
        public const float PendingAnchorTimeoutSec = 60f;
        private const float MinAnchorSeparationSq = 0.25f;

        public sealed class PocketPortalPairState
        {
            public int PairId { get; }
            public ulong OwnerSteamId { get; }
            public Vector3 AnchorA { get; }
            public Vector3 AnchorB { get; }
            public float ActivatedAtSec { get; }
            public float ExpiresAtSec { get; }
            public int MaxTransits { get; }
            public int TransitsUsed { get; internal set; }

            public int RemainingTransits => Math.Max(0, MaxTransits - TransitsUsed);

            public PocketPortalPairState(
                int pairId,
                ulong ownerSteamId,
                Vector3 anchorA,
                Vector3 anchorB,
                float activatedAtSec,
                float expiresAtSec,
                int maxTransits)
            {
                PairId = pairId;
                OwnerSteamId = ownerSteamId;
                AnchorA = anchorA;
                AnchorB = anchorB;
                ActivatedAtSec = activatedAtSec;
                ExpiresAtSec = expiresAtSec;
                MaxTransits = maxTransits;
            }
        }

        private readonly struct PendingAnchor
        {
            public readonly Vector3 Position;
            public readonly float PlacedAtSec;

            public PendingAnchor(Vector3 position, float placedAtSec)
            {
                Position = position;
                PlacedAtSec = placedAtSec;
            }
        }

        private readonly Dictionary<ulong, PendingAnchor> _pendingAnchorsByOwner = new Dictionary<ulong, PendingAnchor>();
        private readonly List<PocketPortalPairState> _activePairs = new List<PocketPortalPairState>();
        private readonly Dictionary<ulong, float> _entityBounceCooldownUntil = new Dictionary<ulong, float>();
        private readonly float _durationSec;
        private readonly int _maxTransits;
        private readonly float _triggerRadiusSq;
        private readonly float _transitCooldownSec;
        private int _nextPairId = 1;

        public PocketPortalPairEngine(
            float durationSec = PocketPortalDurationSec,
            int maxTransits = PocketPortalMaxTransits,
            float triggerRadiusMeters = DefaultTriggerRadiusMeters,
            float transitCooldownSec = DefaultTransitCooldownSec)
        {
            _durationSec = Math.Max(0.5f, durationSec);
            _maxTransits = Math.Max(1, maxTransits);
            float radius = Math.Max(0.25f, triggerRadiusMeters);
            _triggerRadiusSq = radius * radius;
            _transitCooldownSec = Math.Max(0f, transitCooldownSec);
        }

        public int ActivePairCount => _activePairs.Count;
        public int PendingAnchorCount => _pendingAnchorsByOwner.Count;
        public IReadOnlyList<PocketPortalPairState> ActivePairs => _activePairs;

        public bool HasPendingAnchor(ulong ownerSteamId) => _pendingAnchorsByOwner.ContainsKey(ownerSteamId);

        public bool TryPlacePortalAnchor(ulong ownerSteamId, Vector3 pos, float nowSec, out bool pairActivated)
        {
            return TryPlacePortalAnchor(ownerSteamId, pos, nowSec, out pairActivated, out _);
        }

        public bool TryPlacePortalAnchor(
            ulong ownerSteamId,
            Vector3 pos,
            float nowSec,
            out bool pairActivated,
            out PocketPortalPairState? activatedPair)
        {
            pairActivated = false;
            activatedPair = null;

            if (ownerSteamId == 0UL)
            {
                return false;
            }

            Tick(nowSec);

            if (!_pendingAnchorsByOwner.TryGetValue(ownerSteamId, out PendingAnchor pending))
            {
                _pendingAnchorsByOwner[ownerSteamId] = new PendingAnchor(pos, nowSec);
                return true;
            }

            Vector3 delta = pos - pending.Position;
            if (delta.sqrMagnitude < MinAnchorSeparationSq)
            {
                return false;
            }

            _pendingAnchorsByOwner.Remove(ownerSteamId);

            // Replace any older active pair owned by the same player.
            for (int i = _activePairs.Count - 1; i >= 0; i--)
            {
                if (_activePairs[i].OwnerSteamId == ownerSteamId)
                {
                    _activePairs.RemoveAt(i);
                }
            }

            var pair = new PocketPortalPairState(
                _nextPairId++,
                ownerSteamId,
                pending.Position,
                pos,
                nowSec,
                nowSec + _durationSec,
                _maxTransits);

            _activePairs.Add(pair);
            pairActivated = true;
            activatedPair = pair;
            return true;
        }

        public bool TryTransitEntity(Vector3 entityPos, float nowSec, out Vector3 exitPos, out bool expired)
        {
            return TryTransitEntityInternal(0UL, enforceEntityCooldown: false, entityPos, nowSec, out exitPos, out expired, out _);
        }

        public bool TryTransitEntity(
            ulong entityKey,
            Vector3 entityPos,
            float nowSec,
            out Vector3 exitPos,
            out bool expired,
            out int pairId)
        {
            return TryTransitEntityInternal(entityKey, enforceEntityCooldown: entityKey != 0UL, entityPos, nowSec, out exitPos, out expired, out pairId);
        }

        private bool TryTransitEntityInternal(
            ulong entityKey,
            bool enforceEntityCooldown,
            Vector3 entityPos,
            float nowSec,
            out Vector3 exitPos,
            out bool expired,
            out int pairId)
        {
            exitPos = Vector3.zero;
            expired = false;
            pairId = 0;

            Tick(nowSec);

            if (enforceEntityCooldown &&
                _entityBounceCooldownUntil.TryGetValue(entityKey, out float readyAt) &&
                nowSec < readyAt)
            {
                return false;
            }

            int bestIndex = -1;
            float bestDistSq = _triggerRadiusSq;
            bool enteredViaA = true;

            for (int i = 0; i < _activePairs.Count; i++)
            {
                PocketPortalPairState pair = _activePairs[i];
                if (nowSec >= pair.ExpiresAtSec || pair.TransitsUsed >= pair.MaxTransits)
                {
                    continue;
                }

                float distASq = (entityPos - pair.AnchorA).sqrMagnitude;
                if (distASq <= bestDistSq)
                {
                    bestDistSq = distASq;
                    bestIndex = i;
                    enteredViaA = true;
                }

                float distBSq = (entityPos - pair.AnchorB).sqrMagnitude;
                if (distBSq <= bestDistSq)
                {
                    bestDistSq = distBSq;
                    bestIndex = i;
                    enteredViaA = false;
                }
            }

            if (bestIndex < 0)
            {
                return false;
            }

            PocketPortalPairState matched = _activePairs[bestIndex];
            exitPos = enteredViaA ? matched.AnchorB : matched.AnchorA;
            pairId = matched.PairId;
            matched.TransitsUsed++;

            if (enforceEntityCooldown && _transitCooldownSec > 0f)
            {
                _entityBounceCooldownUntil[entityKey] = nowSec + _transitCooldownSec;
            }

            if (matched.TransitsUsed >= matched.MaxTransits)
            {
                expired = true;
                _activePairs.RemoveAt(bestIndex);
            }

            return true;
        }

        public void Tick(float nowSec) => Tick(nowSec, null);

        public void Tick(float nowSec, List<int>? expiredPairIds)
        {
            for (int i = _activePairs.Count - 1; i >= 0; i--)
            {
                PocketPortalPairState pair = _activePairs[i];
                if (nowSec >= pair.ExpiresAtSec || pair.TransitsUsed >= pair.MaxTransits)
                {
                    expiredPairIds?.Add(pair.PairId);
                    _activePairs.RemoveAt(i);
                }
            }

            if (_pendingAnchorsByOwner.Count > 0)
            {
                List<ulong>? expiredPending = null;
                foreach (var kvp in _pendingAnchorsByOwner)
                {
                    if (nowSec - kvp.Value.PlacedAtSec >= PendingAnchorTimeoutSec)
                    {
                        expiredPending ??= new List<ulong>();
                        expiredPending.Add(kvp.Key);
                    }
                }

                if (expiredPending != null)
                {
                    for (int i = 0; i < expiredPending.Count; i++)
                    {
                        _pendingAnchorsByOwner.Remove(expiredPending[i]);
                    }
                }
            }

            if (_entityBounceCooldownUntil.Count > 0)
            {
                List<ulong>? expiredCooldowns = null;
                foreach (var kvp in _entityBounceCooldownUntil)
                {
                    if (nowSec >= kvp.Value)
                    {
                        expiredCooldowns ??= new List<ulong>();
                        expiredCooldowns.Add(kvp.Key);
                    }
                }

                if (expiredCooldowns != null)
                {
                    for (int i = 0; i < expiredCooldowns.Count; i++)
                    {
                        _entityBounceCooldownUntil.Remove(expiredCooldowns[i]);
                    }
                }
            }
        }

        public void Reset()
        {
            _pendingAnchorsByOwner.Clear();
            _activePairs.Clear();
            _entityBounceCooldownUntil.Clear();
            _nextPairId = 1;
        }
    }

    /// <summary>
    /// Pure-C# server-authoritative Gjall Tar Flask puddle tracker & Fire Ignition combo engine.
    /// Applies a non-lethal 35% movement slow (0.65x) for 5s on its own, and violently ignites for
    /// 45 bonus burst damage + burning AoE when struck by FireBomb, FlareGun, or FireJetBurst.
    /// </summary>
    public sealed class TarFlaskHazardEngine
    {
        public const float TarFlaskSlowMultiplier = 0.65f;
        public const float TarFlaskDefaultRadiusMeters = 3.8f;
        public const float TarFlaskDefaultDurationSec = 5.0f;
        public const float TarFlaskIgnitionBonusDamage = 45f;
        public const float TarFlaskIgnitionBurnDps = 12f;
        public const float TarFlaskIgnitedDurationSec = 4.0f;
        private const float MaxPlayerVerticalDeltaMeters = 2.5f;
        private const float MaxFireVerticalDeltaMeters = 3.5f;

        public sealed class TarPuddleState
        {
            public int PuddleId { get; }
            public ulong ThrowerSteamId { get; }
            public Vector3 Center { get; }
            public float Radius { get; }
            public float SpawnedAtSec { get; }
            public float ExpiresAtSec { get; internal set; }
            public bool IsIgnited { get; internal set; }
            public float IgnitedAtSec { get; internal set; }
            public ulong IgniterSteamId { get; internal set; }

            public TarPuddleState(
                int puddleId,
                ulong throwerSteamId,
                Vector3 center,
                float radius,
                float spawnedAtSec,
                float expiresAtSec)
            {
                PuddleId = puddleId;
                ThrowerSteamId = throwerSteamId;
                Center = center;
                Radius = radius;
                SpawnedAtSec = spawnedAtSec;
                ExpiresAtSec = expiresAtSec;
            }
        }

        private readonly List<TarPuddleState> _puddles = new List<TarPuddleState>();
        private int _nextPuddleId = 1;

        public int ActivePuddleCount => _puddles.Count;
        public IReadOnlyList<TarPuddleState> ActivePuddles => _puddles;

        public int SpawnTarPuddle(
            ulong throwerSteamId,
            Vector3 pos,
            float nowSec,
            float radius = TarFlaskDefaultRadiusMeters,
            float durationSec = TarFlaskDefaultDurationSec)
        {
            Tick(nowSec);

            float clampedRadius = Math.Max(0.5f, radius);
            float clampedDuration = Math.Max(0.1f, durationSec);
            int id = _nextPuddleId++;

            _puddles.Add(new TarPuddleState(
                id,
                throwerSteamId,
                pos,
                clampedRadius,
                nowSec,
                nowSec + clampedDuration));

            return id;
        }

        public bool IsPlayerTarred(Vector3 pos, float nowSec)
        {
            for (int i = 0; i < _puddles.Count; i++)
            {
                TarPuddleState p = _puddles[i];
                if (nowSec < p.SpawnedAtSec || nowSec >= p.ExpiresAtSec)
                {
                    continue;
                }

                float dy = Math.Abs(pos.y - p.Center.y);
                if (dy > MaxPlayerVerticalDeltaMeters)
                {
                    continue;
                }

                float dx = pos.x - p.Center.x;
                float dz = pos.z - p.Center.z;
                if (dx * dx + dz * dz <= p.Radius * p.Radius)
                {
                    return true;
                }
            }

            return false;
        }

        public float GetMovementSpeedMultiplier(Vector3 pos, float nowSec)
        {
            return IsPlayerTarred(pos, nowSec) ? TarFlaskSlowMultiplier : 1.0f;
        }

        public bool TryIgniteTarAt(
            Vector3 firePos,
            float fireRadius,
            float nowSec,
            out Vector3 ignitedCenter,
            out float bonusDamage)
        {
            return TryIgniteTarAt(firePos, fireRadius, nowSec, igniterSteamId: 0UL, out ignitedCenter, out bonusDamage, out _);
        }

        public bool TryIgniteTarAt(
            Vector3 firePos,
            float fireRadius,
            float nowSec,
            ulong igniterSteamId,
            out Vector3 ignitedCenter,
            out float bonusDamage,
            out int ignitedPuddleId)
        {
            ignitedCenter = Vector3.zero;
            bonusDamage = 0f;
            ignitedPuddleId = 0;

            Tick(nowSec);

            float clampedFireRadius = Math.Max(0f, fireRadius);
            for (int i = 0; i < _puddles.Count; i++)
            {
                TarPuddleState p = _puddles[i];
                if (p.IsIgnited || nowSec >= p.ExpiresAtSec)
                {
                    continue;
                }

                if (Math.Abs(firePos.y - p.Center.y) > MaxFireVerticalDeltaMeters)
                {
                    continue;
                }

                float dx = firePos.x - p.Center.x;
                float dz = firePos.z - p.Center.z;
                float combinedRadius = p.Radius + clampedFireRadius;
                if (dx * dx + dz * dz <= combinedRadius * combinedRadius)
                {
                    p.IsIgnited = true;
                    p.IgnitedAtSec = nowSec;
                    p.IgniterSteamId = igniterSteamId != 0UL ? igniterSteamId : p.ThrowerSteamId;
                    p.ExpiresAtSec = Math.Max(p.ExpiresAtSec, nowSec + TarFlaskIgnitedDurationSec);

                    ignitedCenter = p.Center;
                    bonusDamage = TarFlaskIgnitionBonusDamage;
                    ignitedPuddleId = p.PuddleId;
                    return true;
                }
            }

            return false;
        }

        public bool IsPlayerInIgnitedTar(Vector3 pos, float nowSec, out float burnDps, out ulong igniterSteamId)
        {
            burnDps = 0f;
            igniterSteamId = 0UL;

            for (int i = 0; i < _puddles.Count; i++)
            {
                TarPuddleState p = _puddles[i];
                if (!p.IsIgnited || nowSec < p.IgnitedAtSec || nowSec >= p.ExpiresAtSec)
                {
                    continue;
                }

                if (Math.Abs(pos.y - p.Center.y) > MaxPlayerVerticalDeltaMeters)
                {
                    continue;
                }

                float dx = pos.x - p.Center.x;
                float dz = pos.z - p.Center.z;
                if (dx * dx + dz * dz <= p.Radius * p.Radius)
                {
                    burnDps = TarFlaskIgnitionBurnDps;
                    igniterSteamId = p.IgniterSteamId;
                    return true;
                }
            }

            return false;
        }

        public void Tick(float nowSec) => Tick(nowSec, null);

        public void Tick(float nowSec, List<int>? expiredPuddleIds)
        {
            for (int i = _puddles.Count - 1; i >= 0; i--)
            {
                if (nowSec >= _puddles[i].ExpiresAtSec)
                {
                    expiredPuddleIds?.Add(_puddles[i].PuddleId);
                    _puddles.RemoveAt(i);
                }
            }
        }

        public void Reset()
        {
            _puddles.Clear();
            _nextPuddleId = 1;
        }
    }

    /// <summary>
    /// Pure-C# server-RAM-only state for Loki's Framing Vial.
    /// When a Traitor tags an Innocent within 45s prior to scoring a kill, corpse DNA spoofs the
    /// framed Innocent's SteamId for the first 40s after death, then cleanly decays back to the
    /// true killer's SteamId. Never writes any framing or killer key to any ZDO.
    /// </summary>
    public sealed class FramingVialEngine
    {
        public const float DefaultArmWindowSec = 45f;
        public const float DefaultFalseDnaDurationSec = 40f;
        public const float DefaultTagRangeMeters = 3.0f;

        private readonly struct FrameTagRecord
        {
            public readonly ulong FramedInnocentSteamId;
            public readonly float TaggedAtSec;
            public readonly float ExpiresAtSec;

            public FrameTagRecord(ulong framedInnocentSteamId, float taggedAtSec, float expiresAtSec)
            {
                FramedInnocentSteamId = framedInnocentSteamId;
                TaggedAtSec = taggedAtSec;
                ExpiresAtSec = expiresAtSec;
            }
        }

        private readonly struct CorpseFrameSnapshot
        {
            public readonly ulong TrueKillerSteamId;
            public readonly ulong FramedInnocentSteamId;
            public readonly float KillTimeSec;
            public readonly float FrameExpiresAtSec;

            public CorpseFrameSnapshot(
                ulong trueKillerSteamId,
                ulong framedInnocentSteamId,
                float killTimeSec,
                float frameExpiresAtSec)
            {
                TrueKillerSteamId = trueKillerSteamId;
                FramedInnocentSteamId = framedInnocentSteamId;
                KillTimeSec = killTimeSec;
                FrameExpiresAtSec = frameExpiresAtSec;
            }
        }

        private readonly Dictionary<ulong, FrameTagRecord> _activeTagsByTraitor = new Dictionary<ulong, FrameTagRecord>();
        private readonly Dictionary<ulong, ulong> _sampledInnocentByTraitor = new Dictionary<ulong, ulong>();
        private readonly Dictionary<int, CorpseFrameSnapshot> _corpseFramesByUid = new Dictionary<int, CorpseFrameSnapshot>();

        public bool RecordSample(
            ulong traitorSteamId,
            ulong victimInnocentSteamId,
            float nowSec,
            float windowSec = DefaultArmWindowSec)
        {
            if (!TryApplyFrameTag(traitorSteamId, victimInnocentSteamId, nowSec, windowSec))
            {
                return false;
            }

            _sampledInnocentByTraitor[traitorSteamId] = victimInnocentSteamId;
            return true;
        }

        public bool TryGetRecordedSample(ulong traitorSteamId, out ulong sampledInnocentSteamId)
        {
            sampledInnocentSteamId = 0UL;
            return traitorSteamId != 0UL &&
                   _sampledInnocentByTraitor.TryGetValue(traitorSteamId, out sampledInnocentSteamId) &&
                   sampledInnocentSteamId != 0UL;
        }

        public bool TryPlantSampledDnaOnCorpse(
            ulong traitorSteamId,
            int corpseUid,
            ulong trueKillerSteamId,
            float nowSec,
            float falseDnaDurationSec = DefaultFalseDnaDurationSec)
        {
            if (traitorSteamId == 0UL || corpseUid <= 0 || falseDnaDurationSec <= 0f)
            {
                return false;
            }

            if (!_sampledInnocentByTraitor.TryGetValue(traitorSteamId, out ulong framedInnocentSteamId) ||
                framedInnocentSteamId == 0UL)
            {
                if (!HasActiveFrameTag(traitorSteamId, nowSec, out framedInnocentSteamId) || framedInnocentSteamId == 0UL)
                {
                    return false;
                }
            }

            _sampledInnocentByTraitor.Remove(traitorSteamId);
            _activeTagsByTraitor.Remove(traitorSteamId);
            _corpseFramesByUid[corpseUid] = new CorpseFrameSnapshot(
                trueKillerSteamId,
                framedInnocentSteamId,
                nowSec,
                nowSec + falseDnaDurationSec);
            return true;
        }

        public bool TryApplyFrameTag(
            ulong traitorSteamId,
            ulong victimInnocentSteamId,
            float nowSec,
            float windowSec = DefaultArmWindowSec)
        {
            if (traitorSteamId == 0UL ||
                victimInnocentSteamId == 0UL ||
                traitorSteamId == victimInnocentSteamId ||
                windowSec <= 0f)
            {
                return false;
            }

            _activeTagsByTraitor[traitorSteamId] = new FrameTagRecord(
                victimInnocentSteamId,
                nowSec,
                nowSec + windowSec);
            return true;
        }

        public bool HasActiveFrameTag(ulong traitorSteamId, float nowSec, out ulong framedInnocentSteamId)
        {
            framedInnocentSteamId = 0UL;
            if (!_activeTagsByTraitor.TryGetValue(traitorSteamId, out FrameTagRecord tag))
            {
                return false;
            }

            if (nowSec < tag.TaggedAtSec || nowSec > tag.ExpiresAtSec)
            {
                return false;
            }

            framedInnocentSteamId = tag.FramedInnocentSteamId;
            return true;
        }

        public ulong ResolveEffectiveCorpseDnaKiller(
            ulong trueKillerSteamId,
            float killTimeSec,
            float queryTimeSec,
            out bool isFramed)
        {
            return ResolveEffectiveCorpseDnaKiller(
                trueKillerSteamId,
                killTimeSec,
                queryTimeSec,
                DefaultFalseDnaDurationSec,
                out isFramed);
        }

        public ulong ResolveEffectiveCorpseDnaKiller(
            ulong trueKillerSteamId,
            float killTimeSec,
            float queryTimeSec,
            float falseDnaDurationSec,
            out bool isFramed)
        {
            isFramed = false;
            if (trueKillerSteamId == 0UL || falseDnaDurationSec <= 0f)
            {
                return trueKillerSteamId;
            }

            if (!_activeTagsByTraitor.TryGetValue(trueKillerSteamId, out FrameTagRecord tag))
            {
                return trueKillerSteamId;
            }

            // Kill must have occurred within the Traitor's armed framing window.
            if (killTimeSec < tag.TaggedAtSec || killTimeSec > tag.ExpiresAtSec)
            {
                return trueKillerSteamId;
            }

            float elapsedSinceKill = queryTimeSec - killTimeSec;
            if (elapsedSinceKill >= 0f && elapsedSinceKill < falseDnaDurationSec)
            {
                isFramed = true;
                return tag.FramedInnocentSteamId;
            }

            return trueKillerSteamId;
        }

        public bool TryConsumeFrameForCorpseKill(
            int corpseUid,
            ulong trueKillerSteamId,
            float killTimeSec,
            float falseDnaDurationSec = DefaultFalseDnaDurationSec)
        {
            if (corpseUid <= 0 || trueKillerSteamId == 0UL || falseDnaDurationSec <= 0f)
            {
                return false;
            }

            if (!_activeTagsByTraitor.TryGetValue(trueKillerSteamId, out FrameTagRecord tag))
            {
                return false;
            }

            if (killTimeSec < tag.TaggedAtSec || killTimeSec > tag.ExpiresAtSec)
            {
                return false;
            }

            _activeTagsByTraitor.Remove(trueKillerSteamId);
            _sampledInnocentByTraitor.Remove(trueKillerSteamId);
            _corpseFramesByUid[corpseUid] = new CorpseFrameSnapshot(
                trueKillerSteamId,
                tag.FramedInnocentSteamId,
                killTimeSec,
                killTimeSec + falseDnaDurationSec);
            return true;
        }

        public ulong ResolveCorpseDnaByUid(int corpseUid, ulong fallbackTrueKillerSteamId, float queryTimeSec, out bool isFramed)
        {
            isFramed = false;
            if (!_corpseFramesByUid.TryGetValue(corpseUid, out CorpseFrameSnapshot snap))
            {
                return fallbackTrueKillerSteamId;
            }

            if (queryTimeSec >= snap.KillTimeSec && queryTimeSec < snap.FrameExpiresAtSec)
            {
                isFramed = true;
                return snap.FramedInnocentSteamId;
            }

            return snap.TrueKillerSteamId;
        }

        public void Reset()
        {
            _activeTagsByTraitor.Clear();
            _sampledInnocentByTraitor.Clear();
            _corpseFramesByUid.Clear();
        }
    }

    /// <summary>
    /// Pure-C# Meadhall Hearth Rested Social Hub tracker.
    /// Vikings who gather peacefully near a lit hearth with at least 1 other living Viking for 6s
    /// gain Hearth Rested (+15% stamina regen and +4m fog piercing during NiflheimDenseMist).
    /// </summary>
    public sealed class HearthSocialHubEngine
    {
        public const float HearthGatherRadiusMeters = 4.5f;
        public const float DefaultRequiredGatherSec = 6.0f;
        public const float DefaultRestedBuffDurationSec = 25.0f;
        public const float HearthRestedStaminaRegenBonus = 0.15f;
        public const float HearthRestedStaminaRegenMultiplier = 1.15f;
        public const float HearthRestedFogPierceMeters = 4.0f;

        private sealed class HearthPlayerState
        {
            public float GatherProgressSec;
            public float RestedRemainingSec;
        }

        private readonly Dictionary<ulong, HearthPlayerState> _players = new Dictionary<ulong, HearthPlayerState>();
        private readonly float _restedBuffDurationSec;

        public HearthSocialHubEngine(float restedBuffDurationSec = DefaultRestedBuffDurationSec)
        {
            _restedBuffDurationSec = Math.Max(1.0f, restedBuffDurationSec);
        }

        public bool UpdatePlayerHearthProximity(
            ulong steamId,
            bool nearLitHearth,
            int nearbyLivingVikings,
            float dt,
            float requiredGatherSec = DefaultRequiredGatherSec)
        {
            if (steamId == 0UL)
            {
                return false;
            }

            if (!_players.TryGetValue(steamId, out HearthPlayerState state))
            {
                state = new HearthPlayerState();
                _players[steamId] = state;
            }

            if (dt <= 0f)
            {
                return state.RestedRemainingSec > 0f;
            }

            float required = Math.Max(0.1f, requiredGatherSec);
            if (nearLitHearth && nearbyLivingVikings >= 1)
            {
                state.GatherProgressSec = Math.Min(required, state.GatherProgressSec + dt);
                if (state.GatherProgressSec >= required)
                {
                    state.RestedRemainingSec = _restedBuffDurationSec;
                }
            }
            else
            {
                state.GatherProgressSec = Math.Max(0f, state.GatherProgressSec - dt * 2.0f);
                if (state.RestedRemainingSec > 0f)
                {
                    state.RestedRemainingSec = Math.Max(0f, state.RestedRemainingSec - dt);
                }
            }

            return state.RestedRemainingSec > 0f;
        }

        public bool IsHearthRested(ulong steamId)
        {
            return steamId != 0UL &&
                   _players.TryGetValue(steamId, out HearthPlayerState state) &&
                   state.RestedRemainingSec > 0f;
        }

        public float GetGatherProgressSeconds(ulong steamId)
        {
            return steamId != 0UL && _players.TryGetValue(steamId, out HearthPlayerState state)
                ? state.GatherProgressSec
                : 0f;
        }

        public float GetRestedRemainingSeconds(ulong steamId)
        {
            return steamId != 0UL && _players.TryGetValue(steamId, out HearthPlayerState state)
                ? state.RestedRemainingSec
                : 0f;
        }

        public float GetStaminaRegenMultiplier(ulong steamId)
        {
            return IsHearthRested(steamId) ? HearthRestedStaminaRegenMultiplier : 1.0f;
        }

        public float GetFogPierceBonusMeters(ulong steamId, RoundMutator activeMutators)
        {
            return IsHearthRested(steamId) && (activeMutators & RoundMutator.NiflheimDenseMist) != 0
                ? HearthRestedFogPierceMeters
                : 0f;
        }

        public void NotifyCombatInterrupt(ulong steamId)
        {
            if (steamId != 0UL && _players.TryGetValue(steamId, out HearthPlayerState state))
            {
                state.GatherProgressSec = 0f;
            }
        }

        public void RemovePlayer(ulong steamId)
        {
            if (steamId != 0UL)
            {
                _players.Remove(steamId);
            }
        }

        public void Reset()
        {
            _players.Clear();
        }
    }

    /// <summary>
    /// Pure-C# server-authoritative timer state machine for Traitor Odin's Raven Fog Bank sabotage.
    /// Allows living Traitors during active rounds to unleash a 20-second fog bank over the arena
    /// with a 60-second round-wide cooldown (zero Unity/Valheim runtime dependencies).
    /// </summary>
    public sealed class RavenFogSabotageEngine
    {
        public const float DefaultDurationSec = 20.0f;
        public const float DefaultCooldownSec = 60.0f;

        private bool _hasTriggered;
        private float _activeUntilSec = -1f;
        private float _nextAllowedAtSec;

        public bool IsActiveAt(float nowSec) =>
            _hasTriggered && !float.IsNaN(nowSec) && !float.IsInfinity(nowSec) && nowSec < _activeUntilSec;

        public float GetRemainingDurationSeconds(float nowSec) =>
            IsActiveAt(nowSec) ? Math.Max(0f, _activeUntilSec - nowSec) : 0f;

        public float GetRemainingCooldownSeconds(float nowSec) =>
            _hasTriggered && !float.IsNaN(nowSec) && !float.IsInfinity(nowSec) && nowSec < _nextAllowedAtSec
                ? Math.Max(0f, _nextAllowedAtSec - nowSec)
                : 0f;

        public bool TryTriggerRavenFogCore(
            RoundPhase phase,
            TttRole role,
            bool isAlive,
            float nowSec,
            out string feedback,
            float durationSec = DefaultDurationSec,
            float cooldownSec = DefaultCooldownSec)
        {
            if (phase != RoundPhase.Active)
            {
                feedback = "Odin's Raven Fog can only be unleashed during an active round.";
                return false;
            }

            if (!isAlive || role != TttRole.Traitor)
            {
                feedback = "Only a living Traitor can unleash Odin's Raven Fog.";
                return false;
            }

            if (float.IsNaN(nowSec) || float.IsInfinity(nowSec))
            {
                feedback = "Invalid round timer state.";
                return false;
            }

            if (IsActiveAt(nowSec))
            {
                int remActive = (int)Math.Ceiling(_activeUntilSec - nowSec);
                feedback = $"Odin's Raven Fog is already active ({remActive}s remaining).";
                return false;
            }

            if (_hasTriggered && nowSec < _nextAllowedAtSec)
            {
                int remCd = (int)Math.Ceiling(_nextAllowedAtSec - nowSec);
                feedback = $"Odin's Raven Fog on cooldown ({remCd}s remaining).";
                return false;
            }

            float clampedDur = Math.Max(1.0f, durationSec);
            float clampedCd = Math.Max(clampedDur, cooldownSec);
            _hasTriggered = true;
            _activeUntilSec = nowSec + clampedDur;
            _nextAllowedAtSec = nowSec + clampedCd;
            feedback = TttValheimTwistsRuntime.RavenFogAlertMessage;
            return true;
        }

        public void Reset()
        {
            _hasTriggered = false;
            _activeUntilSec = -1f;
            _nextAllowedAtSec = 0f;
        }
    }

    /// <summary>
    /// Valheim 1.0 3-method Hoverable + Interactable visual marker attached to client-side
    /// zero-ZDO Bifrost Pocket Portal rings, with animated vortex spin (110 deg/s), ±5% breathing
    /// pulse, light shimmer, transit shockwave pop (1.28x), and rapid warning flicker in the
    /// final 4s or 1 remaining transit.
    /// </summary>
    public sealed class BifrostPocketPortalVisual : MonoBehaviour, Hoverable, Interactable
    {
        private const float VortexSpinDegPerSec = 110f;
        private const float WarningSpinDegPerSec = 165f;
        private const float BreathingAmplitude = 0.05f;
        private const float TransitPopScaleMultiplier = 1.28f;
        private const float TransitPopDurationSec = 0.35f;
        private const float WarningRemainingSeconds = 4.0f;

        private static readonly Color BaseCyanColor = new Color(0.25f, 0.85f, 1.0f);
        private static readonly Color WarningAmberColor = new Color(1.0f, 0.52f, 0.14f);

        public int PairId { get; set; }
        public string RingLabel { get; set; } = "A";
        public float RemainingDurationSec { get; set; } = PocketPortalPairEngine.PocketPortalDurationSec;
        public int RemainingTransits { get; set; } = PocketPortalPairEngine.PocketPortalMaxTransits;
        public Transform? VortexTransform { get; set; }
        public Light? GlowLight { get; set; }

        private Vector3 _baseScale = Vector3.one;
        private bool _hasBaseScale;
        private float _baseLightIntensity = 2.2f;
        private float _transitPopTimer;
        private float _elapsed;

        public void InitializeVisualState(Vector3 baseScale, float durationSec, int maxTransits, float baseLightIntensity)
        {
            _baseScale = baseScale;
            _hasBaseScale = true;
            RemainingDurationSec = Mathf.Max(0.5f, durationSec);
            RemainingTransits = Math.Max(1, maxTransits);
            _baseLightIntensity = Mathf.Max(0.5f, baseLightIntensity);
            _transitPopTimer = 0f;
            _elapsed = 0f;
        }

        public void TriggerTransitShockwave(bool decrementRemaining = true)
        {
            _transitPopTimer = TransitPopDurationSec;
            if (decrementRemaining && RemainingTransits > 0)
            {
                RemainingTransits--;
            }
        }

        private void Update()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (!_hasBaseScale)
            {
                _baseScale = transform.localScale;
                _hasBaseScale = true;
            }

            float dt = Time.deltaTime;
            _elapsed += dt;
            RemainingDurationSec = Mathf.Max(0f, RemainingDurationSec - dt);

            bool isWarning = RemainingDurationSec <= WarningRemainingSeconds || RemainingTransits <= 1;

            float spinRate = isWarning ? WarningSpinDegPerSec : VortexSpinDegPerSec;
            if (VortexTransform != null)
            {
                VortexTransform.Rotate(Vector3.up, spinRate * dt, Space.Self);
            }
            else
            {
                transform.Rotate(Vector3.up, spinRate * dt, Space.Self);
            }

            float breathe = 1.0f + Mathf.Sin(_elapsed * 3.0f) * BreathingAmplitude;
            float popScale = 1.0f;
            float popLightBoost = 0f;
            if (_transitPopTimer > 0f)
            {
                _transitPopTimer = Mathf.Max(0f, _transitPopTimer - dt);
                float popT = _transitPopTimer / TransitPopDurationSec;
                popScale = Mathf.Lerp(1.0f, TransitPopScaleMultiplier, popT);
                popLightBoost = popT * 2.6f;
            }

            transform.localScale = _baseScale * (breathe * popScale);

            if (GlowLight != null)
            {
                float shimmer = _baseLightIntensity
                    + Mathf.Sin(_elapsed * 7.5f) * 0.35f
                    + Mathf.Cos(_elapsed * 13.0f) * 0.15f
                    + popLightBoost;

                if (isWarning)
                {
                    float flicker = Mathf.Sin(_elapsed * 28.0f) >= 0f ? 1.35f : 0.25f;
                    GlowLight.intensity = Mathf.Max(0.15f, shimmer * flicker);
                    GlowLight.color = Color.Lerp(BaseCyanColor, WarningAmberColor, 0.5f + 0.5f * Mathf.Sin(_elapsed * 24.0f));
                }
                else
                {
                    GlowLight.intensity = Mathf.Max(0.4f, shimmer);
                    GlowLight.color = BaseCyanColor;
                }
            }
        }

        public string GetHoverText() =>
            $"Bifrost Pocket Portal ({RingLabel})\n[<color=yellow><b>E</b></color>] Step Through (2-Way)";

        public string GetHoverName() => "Bifrost Pocket Portal";

        public float GetHoverOffset() => 0.5f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || user == null || user != Player.m_localPlayer)
            {
                return false;
            }

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                Vector3 pos = transform.position;
                UnicastRpcBus.SendSpecialGadget(
                    SpecialGadgetEvent.TransitPocketPortal,
                    (ulong)Math.Max(0, PairId),
                    pos.x,
                    pos.y,
                    pos.z);
                return true;
            }

            return false;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }

    internal sealed class TarFlaskArcProjectileBehaviour : MonoBehaviour
    {
        private const float FlightDurationSec = 0.25f;

        private int _puddleId;
        private Vector3 _startPos;
        private Vector3 _midPos;
        private Vector3 _endPos;
        private float _radius;
        private float _elapsed;
        private bool _completed;

        public void Launch(int puddleId, Vector3 startPos, Vector3 endPos, float radius)
        {
            _puddleId = puddleId;
            _startPos = startPos;
            _endPos = endPos;
            _radius = radius;
            float dist = Vector3.Distance(startPos, endPos);
            float apexHeight = Mathf.Clamp(dist * 0.22f + 0.75f, 0.85f, 3.0f);
            _midPos = (startPos + endPos) * 0.5f + Vector3.up * apexHeight;
            _elapsed = 0f;
            _completed = false;
            transform.position = startPos;
        }

        private void Update()
        {
            if (_completed)
            {
                return;
            }

            _elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(_elapsed / FlightDurationSec);
            float omt = 1.0f - t;
            transform.position = (omt * omt) * _startPos + (2.0f * omt * t) * _midPos + (t * t) * _endPos;
            transform.Rotate(390f * Time.deltaTime, 250f * Time.deltaTime, 170f * Time.deltaTime, Space.Self);

            if (t >= 1.0f)
            {
                _completed = true;
                TttValheimTwistsRuntime.OnTarFlaskArcArrived(_puddleId, _endPos, _radius);
                Destroy(gameObject);
            }
        }
    }

    internal sealed class SwoopingHuginBehaviour : MonoBehaviour
    {
        private const float FlightDurationSec = 2.2f;

        private Vector3 _anchorPos;
        private Vector3 _baseScale = Vector3.one;
        private float _elapsed;

        public void Launch(Vector3 callerPos)
        {
            _anchorPos = callerPos;
            _baseScale = transform.localScale;
            _elapsed = 0f;
            transform.position = callerPos + Vector3.up * 2.1f;
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(_elapsed / FlightDurationSec);

            float angle = t * Mathf.PI * 2.4f;
            float radius = Mathf.Lerp(1.3f, 3.8f, t);
            float height = Mathf.Lerp(2.1f, 7.6f, t * t * 0.65f + t * 0.35f);
            Vector3 nextPos = _anchorPos + new Vector3(
                Mathf.Cos(angle) * radius,
                height,
                Mathf.Sin(angle) * radius);

            Vector3 velocity = nextPos - transform.position;
            transform.position = nextPos;
            if (velocity.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(velocity.normalized, Vector3.up);
            }

            if (t > 0.80f)
            {
                float fade = Mathf.Clamp01((1.0f - t) / 0.20f);
                transform.localScale = _baseScale * Mathf.Max(0.05f, fade);
            }

            if (t >= 1.0f)
            {
                Destroy(gameObject);
            }
        }
    }

    internal sealed class TransientTwistShimmerBehaviour : MonoBehaviour
    {
        private float _durationSec = 0.65f;
        private float _elapsed;
        private float _riseSpeed = 1.1f;
        private float _spinDegPerSec = 190f;
        private Vector3 _startScale = Vector3.one;
        private Vector3 _endScale = Vector3.one * 1.4f;
        private Light? _light;
        private float _startLightIntensity;

        public void Initialize(
            float durationSec,
            float riseSpeed,
            float spinDegPerSec,
            Vector3 startScale,
            Vector3 endScale,
            Light? light,
            float startLightIntensity)
        {
            _durationSec = Mathf.Max(0.15f, durationSec);
            _riseSpeed = riseSpeed;
            _spinDegPerSec = spinDegPerSec;
            _startScale = startScale;
            _endScale = endScale;
            _light = light;
            _startLightIntensity = startLightIntensity;
            _elapsed = 0f;
            transform.localScale = startScale;
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(_elapsed / _durationSec);
            transform.position += Vector3.up * (_riseSpeed * Time.deltaTime);
            transform.Rotate(Vector3.up, _spinDegPerSec * Time.deltaTime, Space.Self);
            transform.localScale = Vector3.Lerp(_startScale, _endScale, t);

            if (_light != null)
            {
                _light.intensity = _startLightIntensity * (1.0f - t);
            }

            if (t >= 1.0f)
            {
                Destroy(gameObject);
            }
        }
    }

    internal sealed class CrimeSceneRavenOrbitBehaviour : MonoBehaviour
    {
        private Vector3 _centerPos;
        private float _orbitRadius = 1.65f;
        private float _orbitHeight = 2.3f;
        private float _angularSpeedRad = 0.72f;
        private float _phase;
        private float _bobAmplitude = 0.14f;

        public void Initialize(Vector3 centerPos, float orbitRadius, float orbitHeight, float angularSpeedRad, float phase)
        {
            _centerPos = centerPos;
            _orbitRadius = Mathf.Max(0.6f, orbitRadius);
            _orbitHeight = Mathf.Max(1.0f, orbitHeight);
            _angularSpeedRad = angularSpeedRad;
            _phase = phase;
            UpdateOrbitPosition(Time.time);
        }

        private void Update()
        {
            UpdateOrbitPosition(Time.time);
        }

        private void UpdateOrbitPosition(float now)
        {
            float angle = _phase + now * _angularSpeedRad;
            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);
            float bob = Mathf.Sin(now * 1.75f + _phase) * _bobAmplitude;

            transform.position = _centerPos + new Vector3(
                cos * _orbitRadius,
                _orbitHeight + bob,
                sin * _orbitRadius);

            Vector3 tangent = new Vector3(-sin * _angularSpeedRad, 0f, cos * _angularSpeedRad);
            if (tangent.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(tangent.normalized, Vector3.up);
            }
        }
    }

    /// <summary>
    /// Self-contained Valheim 1.0 runtime bridge and zero-ZDO client visual renderer for all four
    /// ValheimTTT v3.5.0 twists (Paired Bifrost Pocket Portals, Gjall Tar Flask + Fire Ignition,
    /// Loki's Framing Vial, and Meadhall Hearth Rested Social Hub).
    /// Zero ZDO writes; all client visuals are guarded behind !GUIManager.IsHeadless() and
    /// ZNetView.m_forceDisableInit = true in try/finally blocks.
    /// </summary>
    public static class TttValheimTwistsRuntime
    {
        public const string RavenFogAlertMessage = "ODIN'S RAVEN FOG DESCENDS! Visibility drops for 20s — watch your back!";
        public const float RavenFogDurationSec = RavenFogSabotageEngine.DefaultDurationSec;
        public const float RavenFogCooldownSec = RavenFogSabotageEngine.DefaultCooldownSec;

        public static PocketPortalPairEngine PocketPortals { get; } = new PocketPortalPairEngine();
        public static TarFlaskHazardEngine TarHazards { get; } = new TarFlaskHazardEngine();
        public static FramingVialEngine FramingVials { get; } = new FramingVialEngine();
        public static HearthSocialHubEngine HearthSocialHub { get; } = new HearthSocialHubEngine();
        public static RavenFogSabotageEngine RavenFog { get; } = new RavenFogSabotageEngine();

        public static bool IsLocalRavenFogActive { get; private set; }
        public static float LocalRavenFogRemainingSeconds { get; private set; }

        private static string _savedPreviousForceEnv = string.Empty;
        private static bool _hasSavedPreviousForceEnv;
        private static string _activeRavenFogEnvName = "Misty";
        private static AudioSource? _ravenFogAudio2D;
        private static AudioClip? _ravenFogAudioClip;

        public static bool TryTriggerRavenFogCore(
            RoundPhase phase,
            TttRole role,
            bool isAlive,
            float nowSec,
            out string feedback,
            float durationSec = RavenFogDurationSec,
            float cooldownSec = RavenFogCooldownSec)
        {
            return RavenFog.TryTriggerRavenFogCore(phase, role, isAlive, nowSec, out feedback, durationSec, cooldownSec);
        }

        public static string ResolveRavenFogEnvironmentName(string? arenaName)
        {
            if (!string.IsNullOrWhiteSpace(arenaName) &&
                arenaName!.IndexOf("DeepNorth", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Twilight_Snow";
            }

            return "Misty";
        }

        public static void ApplyClientRavenFogSync(bool active, float remainingSeconds, string? arenaName = null)
        {
            if (active && remainingSeconds > 0.01f)
            {
                bool wasActive = IsLocalRavenFogActive;
                IsLocalRavenFogActive = true;
                LocalRavenFogRemainingSeconds = remainingSeconds;
                _activeRavenFogEnvName = ResolveRavenFogEnvironmentName(arenaName);

                if (!wasActive)
                {
                    TryStartClientRavenFogLiveSafe();
                }

                return;
            }

            RestoreClientRavenFogIfNeeded();
        }

        public static void TickClientRavenFog(EnvMan? envMan, float dt)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (!IsLocalRavenFogActive)
            {
                if (_hasSavedPreviousForceEnv)
                {
                    RestoreClientRavenFogIfNeeded(envMan);
                }

                return;
            }

            if (!float.IsNaN(dt) && !float.IsInfinity(dt) && dt > 0f)
            {
                LocalRavenFogRemainingSeconds = Math.Max(0f, LocalRavenFogRemainingSeconds - dt);
            }

            if (LocalRavenFogRemainingSeconds <= 0f)
            {
                RestoreClientRavenFogIfNeeded(envMan);
                return;
            }

            if (envMan != null && !string.Equals(envMan.m_forceEnv, _activeRavenFogEnvName, StringComparison.Ordinal))
            {
                if (!_hasSavedPreviousForceEnv)
                {
                    _savedPreviousForceEnv = envMan.m_forceEnv ?? string.Empty;
                    _hasSavedPreviousForceEnv = true;
                }

                envMan.SetForceEnvironment(_activeRavenFogEnvName);
            }
        }

        public static void RestoreClientRavenFogIfNeeded(EnvMan? envMan = null)
        {
            IsLocalRavenFogActive = false;
            LocalRavenFogRemainingSeconds = 0f;

            if (!_hasSavedPreviousForceEnv)
            {
                return;
            }

            string prevEnv = _savedPreviousForceEnv;
            _savedPreviousForceEnv = string.Empty;
            _hasSavedPreviousForceEnv = false;

            TryRestoreClientRavenFogEnvSafe(envMan, prevEnv);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryStartClientRavenFogLiveSafe()
        {
            try
            {
                if (GUIManager.IsHeadless())
                {
                    return;
                }

                EnvMan? envMan = EnvMan.instance;
                if (envMan != null)
                {
                    if (!_hasSavedPreviousForceEnv)
                    {
                        _savedPreviousForceEnv = envMan.m_forceEnv ?? string.Empty;
                        _hasSavedPreviousForceEnv = true;
                    }

                    envMan.SetForceEnvironment(_activeRavenFogEnvName);
                    envMan.ForceInstantEnvironmentSwitch();
                }

                PlayRavenFogAudioSafe();

                Player? localPlayer = Player.m_localPlayer;
                if (localPlayer != null)
                {
                    SpawnClientSwoopingHuginVisual(localPlayer.transform.position);
                }

                TttHudOverlay.NotifyToast(RavenFogAlertMessage, 6.0f);
            }
            catch
            {
                // Ignore in net8.0 unit test host or headless environments.
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryRestoreClientRavenFogEnvSafe(EnvMan? envMan, string previousEnv)
        {
            try
            {
                if (GUIManager.IsHeadless())
                {
                    return;
                }

                EnvMan? em = envMan ?? EnvMan.instance;
                if (em != null)
                {
                    em.SetForceEnvironment(previousEnv ?? string.Empty);
                }
            }
            catch
            {
                // Ignore in net8.0 unit test host or headless environments.
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PlayRavenFogAudioSafe()
        {
            try
            {
                if (GUIManager.IsHeadless())
                {
                    return;
                }

                Player? local = Player.m_localPlayer;
                if (local != null)
                {
                    SpawnClientTransientVfx(local.transform.position, "sfx_raven_flyaway", "sfx_thunder", 3.0f);
                }

                if (_ravenFogAudioClip == null)
                {
                    const int sampleRate = 22050;
                    const int len = 33075; // ~1.5s eerie raven wingbeat/caw + low thunder mist swell
                    float[] samples = new float[len];
                    uint seed = 0x0D14F061u;
                    for (int i = 0; i < len; i++)
                    {
                        float t = i / (float)sampleRate;
                        seed = seed * 1664525u + 1013904223u;
                        float noise = ((seed >> 8) / 16777215f) * 2f - 1f;
                        float cawEnv = t < 0.48f ? Mathf.Sin(Mathf.PI * (t / 0.48f)) : 0f;
                        float cawFreq = 420f - 140f * t + 38f * Mathf.Sin(2f * Mathf.PI * 26f * t);
                        float caw = (Mathf.Sin(2f * Mathf.PI * cawFreq * t) + 0.45f * Mathf.Sin(4f * Mathf.PI * cawFreq * t)) * cawEnv * 0.34f;
                        float thunder = (noise * 0.32f + Mathf.Sin(2f * Mathf.PI * (58f - 14f * t) * t) * 0.45f) * Mathf.Exp(-t * 1.6f);
                        samples[i] = Mathf.Clamp(caw + thunder, -1f, 1f);
                    }

                    _ravenFogAudioClip = AudioClip.Create("TTT_OdinRavenFog", len, 1, sampleRate, stream: false);
                    _ravenFogAudioClip.SetData(samples, 0);
                }

                if (_ravenFogAudio2D == null)
                {
                    var go = new GameObject("ValheimTTT_RavenFogAudio2D");
                    go.hideFlags = HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    AudioSource src = go.AddComponent<AudioSource>();
                    src.spatialBlend = 0f;
                    src.playOnAwake = false;
                    src.loop = false;
                    src.bypassEffects = true;
                    src.bypassListenerEffects = true;
                    src.bypassReverbZones = true;
                    _ravenFogAudio2D = src;
                }

                _ravenFogAudio2D.PlayOneShot(_ravenFogAudioClip, 0.85f);
            }
            catch
            {
                // Ignore audio errors in headless environments.
            }
        }

        private sealed class ClientTarPuddleRecord
        {
            public Vector3 Center;
            public float Radius;
        }

        private static readonly Dictionary<int, (GameObject RingA, GameObject RingB)> ClientPortalVisuals =
            new Dictionary<int, (GameObject RingA, GameObject RingB)>();

        private static readonly Dictionary<int, GameObject> ClientTarPuddleVisuals =
            new Dictionary<int, GameObject>();

        private static readonly Dictionary<int, GameObject> ClientInFlightTarArcs =
            new Dictionary<int, GameObject>();

        private static readonly Dictionary<int, ClientTarPuddleRecord> ClientSyncedTarPuddles =
            new Dictionary<int, ClientTarPuddleRecord>();

        private const float CorpseCrimeSceneDedupRadiusMeters = 1.2f;
        private const int MaxActiveCorpseCrimeScenes = 24;
        private static readonly List<(Vector3 Pos, GameObject Root)> ClientCorpseCrimeScenes =
            new List<(Vector3 Pos, GameObject Root)>();

        private static readonly string[] TarFlaskArcPrefabs = { "BombOoze", "OozeBomb", "SurtlingCore", "Ruby" };
        private static readonly string[] SwoopingRavenPrefabs = { "Hugin", "Munin", "Crow", "Seagal", "vfx_odin_despawn" };
        private static readonly string[] PortalFallbackPrefabs = { "guard_stone", "piece_groundtorch_blue" };
        private static readonly string[] CrimeSceneShieldPrefabs = { "ShieldWood", "ShieldBanded" };
        private static readonly string[] CrimeSceneRavenPrefabs = { "Hugin", "Crow", "Seagal" };

        private static GameObject? _visualRoot;
        private static GameObject? _inactiveStagingHolder;
        private static Material? _sharedParticleMaterial;
        private static Material? _sharedLineMaterial;
        private static float _lastHuginSpawnTime = -10f;
        private static Vector3 _lastHuginSpawnPos;
        private static float _nextLocalHearthPollTime;
        private static float _lastLocalHearthPollTime;
        private static ulong _localHearthSteamId;

        public static bool IsLocalPlayerHearthRested =>
            _localHearthSteamId != 0UL && HearthSocialHub.IsHearthRested(_localHearthSteamId);

        public static float GetLocalHearthStaminaRegenMultiplier() =>
            _localHearthSteamId != 0UL ? HearthSocialHub.GetStaminaRegenMultiplier(_localHearthSteamId) : 1.0f;

        public static void RegisterClientTarPuddle(int puddleId, Vector3 center, float radius = TarFlaskHazardEngine.TarFlaskDefaultRadiusMeters)
        {
            if (puddleId <= 0)
            {
                return;
            }

            ClientSyncedTarPuddles[puddleId] = new ClientTarPuddleRecord
            {
                Center = center,
                Radius = Math.Max(0.5f, radius)
            };
        }

        public static void UnregisterClientTarPuddle(int puddleId)
        {
            ClientSyncedTarPuddles.Remove(puddleId);
        }

        public static float GetClientTarMovementSpeedMultiplier(Vector3 worldPos)
        {
            if (ClientSyncedTarPuddles.Count == 0)
            {
                return 1.0f;
            }

            foreach (ClientTarPuddleRecord p in ClientSyncedTarPuddles.Values)
            {
                if (Math.Abs(worldPos.y - p.Center.y) > 2.5f)
                {
                    continue;
                }

                float dx = worldPos.x - p.Center.x;
                float dz = worldPos.z - p.Center.z;
                if (dx * dx + dz * dz <= p.Radius * p.Radius)
                {
                    float cfgMult = TttBalanceConfig.Current?.TarFlaskSlowMultiplier ?? TarFlaskHazardEngine.TarFlaskSlowMultiplier;
                    return cfgMult > 0.1f && cfgMult <= 1.0f ? cfgMult : TarFlaskHazardEngine.TarFlaskSlowMultiplier;
                }
            }

            return 1.0f;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void UpdateLocalHearthState(Player? localPlayer)
        {
            if (GUIManager.IsHeadless() || localPlayer == null || localPlayer.IsDead())
            {
                return;
            }

            TttBalanceData? balance = TttBalanceConfig.Current;
            if (balance != null && !balance.HearthRestedEnabled)
            {
                return;
            }

            float now = Time.time;
            if (now < _nextLocalHearthPollTime)
            {
                return;
            }

            float dt = _lastLocalHearthPollTime > 0f ? Mathf.Clamp(now - _lastLocalHearthPollTime, 0.05f, 2.0f) : 0.5f;
            _lastLocalHearthPollTime = now;
            _nextLocalHearthPollTime = now + 0.5f;

            ulong localSteamId = 0UL;
            if (!ReticleHealthBracketPatches.TryResolveSteamId(localPlayer, out localSteamId) || localSteamId == 0UL)
            {
                long pid = localPlayer.GetPlayerID();
                localSteamId = pid != 0L ? (ulong)Math.Abs(pid) : 1UL;
            }

            _localHearthSteamId = localSteamId;

            float radius = balance != null ? balance.HearthRestedRadiusMeters : HearthSocialHubEngine.HearthGatherRadiusMeters;
            float gatherSec = balance != null ? balance.HearthRestedGatherSec : HearthSocialHubEngine.DefaultRequiredGatherSec;
            Vector3 localPos = localPlayer.transform.position;
            bool nearLitHearth = IsNearLitArenaHearth(localPos, radius);

            int nearbyLiving = 0;
            if (nearLitHearth)
            {
                float radiusSq = radius * radius;
                List<Player>? allPlayers = Player.GetAllPlayers();
                if (allPlayers != null)
                {
                    for (int i = 0; i < allPlayers.Count; i++)
                    {
                        Player other = allPlayers[i];
                        if (other == null || other == localPlayer || other.IsDead())
                        {
                            continue;
                        }

                        if ((other.transform.position - localPos).sqrMagnitude <= radiusSq)
                        {
                            nearbyLiving++;
                        }
                    }
                }
            }

            bool wasRested = HearthSocialHub.IsHearthRested(localSteamId);
            bool isRested = HearthSocialHub.UpdatePlayerHearthProximity(localSteamId, nearLitHearth, nearbyLiving, dt, gatherSec);
            if (!wasRested && isRested)
            {
                TttHudOverlay.NotifyToast("Hearth Rested! +15% Stamina Regen & +4m Mist Vision", 3.5f);
            }
        }

        public static void ResetAll()
        {
            PocketPortals.Reset();
            TarHazards.Reset();
            FramingVials.Reset();
            HearthSocialHub.Reset();
            RavenFog.Reset();
            ClientSyncedTarPuddles.Clear();
            _nextLocalHearthPollTime = 0f;
            _lastLocalHearthPollTime = 0f;
            _localHearthSteamId = 0UL;
            ClearClientVisuals();
        }

        public static void TickServerEngines(float nowSec)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            PocketPortals.Tick(nowSec);
            TarHazards.Tick(nowSec);
        }

        public static bool IsNearLitArenaHearth(Vector3 worldPos, float radiusMeters = HearthSocialHubEngine.HearthGatherRadiusMeters)
        {
            if (ZNetScene.instance == null)
            {
                return false;
            }

            float radiusSq = radiusMeters * radiusMeters;
            foreach (var kvp in ZNetScene.instance.m_instances)
            {
                ZNetView? view = kvp.Value;
                if (view == null)
                {
                    continue;
                }

                Fireplace? fp = view.GetComponent<Fireplace>();
                if (fp == null || !fp.IsBurning())
                {
                    continue;
                }

                Vector3 delta = view.transform.position - worldPos;
                if (delta.sqrMagnitude <= radiusSq)
                {
                    return true;
                }
            }

            return false;
        }

        public static void SpawnClientPortalPairVisual(int pairId, Vector3 anchorA, Vector3 anchorB)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            RemoveClientPortalPairVisual(pairId);
            EnsureVisualContainers();

            GameObject ringA = CreatePortalRingVisualObject(pairId, "A", anchorA);
            GameObject ringB = CreatePortalRingVisualObject(pairId, "B", anchorB);
            ClientPortalVisuals[pairId] = (ringA, ringB);

            SpawnClientTransientVfx(anchorA, "vfx_portal_teleport", "sfx_portal_teleport", 2.0f);
            SpawnClientTransientVfx(anchorB, "vfx_portal_teleport", "sfx_portal_teleport", 2.0f);
        }

        public static void RemoveClientPortalPairVisual(int pairId)
        {
            if (!ClientPortalVisuals.TryGetValue(pairId, out var pair))
            {
                return;
            }

            ClientPortalVisuals.Remove(pairId);
            if (pair.RingA != null)
            {
                UnityEngine.Object.Destroy(pair.RingA);
            }

            if (pair.RingB != null)
            {
                UnityEngine.Object.Destroy(pair.RingB);
            }
        }

        public static void NotifyClientPortalTransit(int pairId)
        {
            if (GUIManager.IsHeadless() || pairId <= 0)
            {
                return;
            }

            if (!ClientPortalVisuals.TryGetValue(pairId, out var pair))
            {
                return;
            }

            if (pair.RingA != null)
            {
                BifrostPocketPortalVisual? visA = pair.RingA.GetComponent<BifrostPocketPortalVisual>();
                visA?.TriggerTransitShockwave(decrementRemaining: true);
                SpawnClientTransientVfx(pair.RingA.transform.position, "vfx_portal_teleport", "sfx_portal_teleport", 1.5f);
            }

            if (pair.RingB != null)
            {
                BifrostPocketPortalVisual? visB = pair.RingB.GetComponent<BifrostPocketPortalVisual>();
                visB?.TriggerTransitShockwave(decrementRemaining: true);
                SpawnClientTransientVfx(pair.RingB.transform.position, "vfx_portal_teleport", "sfx_portal_teleport", 1.5f);
            }
        }

        public static void SpawnClientTarFlaskArcThenPuddle(
            int puddleId,
            Vector3 originEyePos,
            Vector3 landingPos,
            float radius = TarFlaskHazardEngine.TarFlaskDefaultRadiusMeters)
        {
            RegisterClientTarPuddle(puddleId, landingPos, radius);

            if (GUIManager.IsHeadless())
            {
                return;
            }

            CancelInFlightTarArc(puddleId);
            EnsureVisualContainers();

            GameObject? flaskGo = TryInstantiateStrippedPrefab(
                TarFlaskArcPrefabs,
                originEyePos,
                Quaternion.identity,
                $"TTT_TarFlaskArc_{puddleId}",
                Vector3.one * 0.85f,
                stripAudioAndBirds: true);

            if (flaskGo == null)
            {
                flaskGo = new GameObject($"TTT_TarFlaskArcFallback_{puddleId}");
                flaskGo.hideFlags = HideFlags.HideAndDontSave;
                flaskGo.transform.SetParent(_visualRoot!.transform, worldPositionStays: false);
                flaskGo.transform.position = originEyePos;

                Light amberLight = flaskGo.AddComponent<Light>();
                amberLight.type = LightType.Point;
                amberLight.color = new Color(0.86f, 0.44f, 0.12f);
                amberLight.range = 2.8f;
                amberLight.intensity = 1.3f;

                AddParticleEffect(
                    flaskGo,
                    new Color(0.32f, 0.16f, 0.06f, 0.88f),
                    rateOverTime: 26f,
                    lifetimeMin: 0.18f,
                    lifetimeMax: 0.36f,
                    speedMin: 0.15f,
                    speedMax: 0.45f,
                    sizeMin: 0.12f,
                    sizeMax: 0.24f,
                    shapeRadius: 0.10f,
                    shapeType: ParticleSystemShapeType.Sphere,
                    gravityModifier: 0.12f,
                    maxParticles: 32,
                    worldSpace: true);
            }

            TarFlaskArcProjectileBehaviour arc = flaskGo.AddComponent<TarFlaskArcProjectileBehaviour>();
            arc.Launch(puddleId, originEyePos, landingPos, radius);
            ClientInFlightTarArcs[puddleId] = flaskGo;
        }

        internal static void OnTarFlaskArcArrived(int puddleId, Vector3 center, float radius)
        {
            ClientInFlightTarArcs.Remove(puddleId);
            if (!ClientSyncedTarPuddles.ContainsKey(puddleId))
            {
                return;
            }

            SpawnClientTarPuddleVisualOnly(puddleId, center, radius);
        }

        public static void SpawnClientTarPuddleVisual(int puddleId, Vector3 center, float radius = TarFlaskHazardEngine.TarFlaskDefaultRadiusMeters)
        {
            RegisterClientTarPuddle(puddleId, center, radius);

            if (GUIManager.IsHeadless())
            {
                return;
            }

            CancelInFlightTarArc(puddleId);
            SpawnClientTarPuddleVisualOnly(puddleId, center, radius);
        }

        private static void SpawnClientTarPuddleVisualOnly(int puddleId, Vector3 center, float radius)
        {
            RemoveClientTarPuddleVisualOnly(puddleId);
            EnsureVisualContainers();

            float clampedRadius = Mathf.Max(0.5f, radius);
            var puddleGo = new GameObject($"TTT_TarPuddleVisual_{puddleId}");
            puddleGo.hideFlags = HideFlags.HideAndDontSave;
            puddleGo.transform.SetParent(_visualRoot!.transform, worldPositionStays: false);
            puddleGo.transform.position = center + new Vector3(0f, 0.06f, 0f);

            AddCircleLineRenderer(
                puddleGo,
                clampedRadius,
                width: 0.18f,
                startColor: new Color(0.08f, 0.06f, 0.10f, 0.92f),
                endColor: new Color(0.14f, 0.10f, 0.16f, 0.92f),
                segments: 36);

            AddParticleEffect(
                puddleGo,
                new Color(0.07f, 0.05f, 0.09f, 0.72f),
                rateOverTime: 18f,
                lifetimeMin: 0.85f,
                lifetimeMax: 1.45f,
                speedMin: 0.10f,
                speedMax: 0.30f,
                sizeMin: 0.24f,
                sizeMax: 0.48f,
                shapeRadius: clampedRadius * 0.85f,
                shapeType: ParticleSystemShapeType.Circle,
                gravityModifier: -0.04f,
                maxParticles: 48,
                worldSpace: false);

            Light tarLight = puddleGo.AddComponent<Light>();
            tarLight.type = LightType.Point;
            tarLight.color = new Color(0.28f, 0.18f, 0.12f);
            tarLight.range = clampedRadius + 1.5f;
            tarLight.intensity = 0.85f;

            ClientTarPuddleVisuals[puddleId] = puddleGo;
            SpawnClientTransientVfx(center, "vfx_tar_hit", "sfx_oozebomb_explode", 2.5f);
        }

        public static void SpawnClientSwoopingHuginVisual(Vector3 callerPos)
        {
            if (GUIManager.IsHeadless() || ZNetScene.instance == null)
            {
                return;
            }

            float now = Time.time;
            if ((now - _lastHuginSpawnTime) < 0.45f && (callerPos - _lastHuginSpawnPos).sqrMagnitude < 9.0f)
            {
                return;
            }

            _lastHuginSpawnTime = now;
            _lastHuginSpawnPos = callerPos;

            EnsureVisualContainers();

            Vector3 spawnPos = callerPos + Vector3.up * 2.1f;
            GameObject? clone = TryInstantiateStrippedPrefab(
                SwoopingRavenPrefabs,
                spawnPos,
                Quaternion.identity,
                "TTT_OdinRavenHorn_Hugin",
                Vector3.one,
                stripAudioAndBirds: true);

            if (clone != null)
            {
                Animator? anim = clone.GetComponentInChildren<Animator>(true);
                if (anim != null && anim.isActiveAndEnabled)
                {
                    anim.fireEvents = false;
                    int flyInHash = Animator.StringToHash("flyin");
                    AnimatorControllerParameter[] parameters = anim.parameters;
                    bool hasFlyIn = false;
                    if (parameters != null)
                    {
                        for (int i = 0; i < parameters.Length; i++)
                        {
                            if (parameters[i].nameHash == flyInHash)
                            {
                                hasFlyIn = true;
                                break;
                            }
                        }
                    }

                    if (hasFlyIn)
                    {
                        anim.SetTrigger("flyin");
                    }
                }
            }
            else
            {
                clone = new GameObject("TTT_OdinRavenHorn_Fallback");
                clone.hideFlags = HideFlags.HideAndDontSave;
                clone.transform.SetParent(_visualRoot!.transform, worldPositionStays: false);
                clone.transform.position = spawnPos;

                Light ravenLight = clone.AddComponent<Light>();
                ravenLight.type = LightType.Point;
                ravenLight.color = new Color(0.32f, 0.72f, 1.0f);
                ravenLight.range = 3.5f;
                ravenLight.intensity = 1.45f;

                AddParticleEffect(
                    clone,
                    new Color(0.08f, 0.08f, 0.12f, 0.88f),
                    rateOverTime: 24f,
                    lifetimeMin: 0.35f,
                    lifetimeMax: 0.75f,
                    speedMin: 0.20f,
                    speedMax: 0.60f,
                    sizeMin: 0.14f,
                    sizeMax: 0.28f,
                    shapeRadius: 0.22f,
                    shapeType: ParticleSystemShapeType.Sphere,
                    gravityModifier: 0.05f,
                    maxParticles: 40,
                    worldSpace: true);
            }

            SwoopingHuginBehaviour swoop = clone.AddComponent<SwoopingHuginBehaviour>();
            swoop.Launch(callerPos);
        }

        public static void SpawnClientFramingShimmer(Vector3 worldPos)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            EnsureVisualContainers();

            var ring = new GameObject("TTT_FramingVialShimmer");
            ring.hideFlags = HideFlags.HideAndDontSave;
            ring.transform.SetParent(_visualRoot!.transform, worldPositionStays: false);
            ring.transform.position = worldPos;

            AddCircleLineRenderer(
                ring,
                radius: 0.55f,
                width: 0.07f,
                startColor: new Color(0.92f, 0.26f, 0.80f, 0.94f),
                endColor: new Color(0.74f, 0.18f, 0.68f, 0.90f),
                segments: 28);

            AddParticleEffect(
                ring,
                new Color(0.88f, 0.24f, 0.76f, 0.82f),
                rateOverTime: 22f,
                lifetimeMin: 0.28f,
                lifetimeMax: 0.58f,
                speedMin: 0.25f,
                speedMax: 0.75f,
                sizeMin: 0.09f,
                sizeMax: 0.18f,
                shapeRadius: 0.45f,
                shapeType: ParticleSystemShapeType.Circle,
                gravityModifier: -0.10f,
                maxParticles: 32,
                worldSpace: false,
                burstCount: 12);

            Light light = ring.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.82f, 0.24f, 0.72f);
            light.range = 3.2f;
            light.intensity = 2.0f;

            TransientTwistShimmerBehaviour fx = ring.AddComponent<TransientTwistShimmerBehaviour>();
            fx.Initialize(
                durationSec: 0.72f,
                riseSpeed: 1.05f,
                spinDegPerSec: 220f,
                startScale: Vector3.one * 0.80f,
                endScale: Vector3.one * 1.65f,
                light: light,
                startLightIntensity: 2.0f);
        }

        public static void SpawnClientVenomMistPuff(Vector3 worldPos)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            EnsureVisualContainers();

            Vector3 spawnPos = worldPos + Vector3.up * 0.45f;
            GameObject? mist = TryInstantiateStrippedPrefab(
                new[] { "vfx_poison_aoe" },
                spawnPos,
                Quaternion.identity,
                "TTT_PoisonedMeadMist",
                Vector3.one * 0.35f,
                stripAudioAndBirds: true);

            bool usedVanillaVfx = mist != null;
            if (mist == null)
            {
                mist = new GameObject("TTT_PoisonedMeadMist");
                mist.hideFlags = HideFlags.HideAndDontSave;
                mist.transform.SetParent(_visualRoot!.transform, worldPositionStays: false);
                mist.transform.position = spawnPos;

                AddParticleEffect(
                    mist,
                    new Color(0.28f, 0.92f, 0.42f, 0.78f),
                    rateOverTime: 18f,
                    lifetimeMin: 0.30f,
                    lifetimeMax: 0.55f,
                    speedMin: 0.25f,
                    speedMax: 0.75f,
                    sizeMin: 0.16f,
                    sizeMax: 0.34f,
                    shapeRadius: 0.22f,
                    shapeType: ParticleSystemShapeType.Sphere,
                    gravityModifier: -0.10f,
                    maxParticles: 28,
                    worldSpace: true,
                    burstCount: 14);
            }

            Light light = mist.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.32f, 0.92f, 0.44f);
            light.range = 2.4f;
            light.intensity = 1.4f;

            TransientTwistShimmerBehaviour fx = mist.AddComponent<TransientTwistShimmerBehaviour>();
            fx.Initialize(
                durationSec: usedVanillaVfx ? 0.65f : 0.48f,
                riseSpeed: 0.65f,
                spinDegPerSec: 90f,
                startScale: usedVanillaVfx ? Vector3.one * 0.35f : Vector3.one * 0.85f,
                endScale: usedVanillaVfx ? Vector3.one * 0.60f : Vector3.one * 1.25f,
                light: light,
                startLightIntensity: 1.4f);
        }

        public static void IgniteClientTarPuddleVisual(int puddleId, Vector3 center)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            if (ClientTarPuddleVisuals.TryGetValue(puddleId, out GameObject puddleGo) && puddleGo != null)
            {
                LineRenderer? lr = puddleGo.GetComponent<LineRenderer>();
                if (lr != null)
                {
                    lr.startColor = new Color(1.0f, 0.46f, 0.06f, 0.98f);
                    lr.endColor = new Color(1.0f, 0.20f, 0.03f, 0.95f);
                    lr.startWidth = 0.24f;
                    lr.endWidth = 0.24f;
                }

                ParticleSystem? ps = puddleGo.GetComponent<ParticleSystem>();
                if (ps != null)
                {
                    var main = ps.main;
                    main.startColor = new ParticleSystem.MinMaxGradient(
                        new Color(1.0f, 0.48f, 0.08f, 0.92f),
                        new Color(1.0f, 0.16f, 0.03f, 0.86f));
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.85f, 1.95f);
                    main.gravityModifier = -0.22f;

                    var emission = ps.emission;
                    emission.rateOverTime = 38f;
                }

                Light? light = puddleGo.GetComponent<Light>();
                if (light != null)
                {
                    light.color = new Color(1.0f, 0.36f, 0.06f);
                    light.intensity = 3.2f;
                    light.range = 7.0f;
                }
            }

            SpawnClientTransientVfx(center, "vfx_fireball_explode", "vfx_surtlingfire_hit", 3.0f);
        }

        public const float FallenShieldFloorClearanceMeters = 0.025f;
        public const float FallenShieldFallbackLiftMeters = 0.05f;
        public const float PerchedRavenFloorClearanceMeters = 0.03f;
        public const float PerchedRavenMinFallbackLiftMeters = 0.22f;

        /// <summary>
        /// Pure-C# orientation solver that guarantees a round shield (or any flat disc prop)
        /// lies completely flat in the horizontal XZ plane regardless of which local axis the
        /// source Valheim prefab authors as its disc normal (X, Y, or Z).
        /// </summary>
        public static (float PitchXDeg, float RollZDeg) ComputeFlatDiscOrientationOffsetDeg(
            float sizeX,
            float sizeY,
            float sizeZ)
        {
            if (float.IsNaN(sizeX) || float.IsInfinity(sizeX) ||
                float.IsNaN(sizeY) || float.IsInfinity(sizeY) ||
                float.IsNaN(sizeZ) || float.IsInfinity(sizeZ))
            {
                return (0f, 0f);
            }

            float ax = Math.Abs(sizeX);
            float ay = Math.Abs(sizeY);
            float az = Math.Abs(sizeZ);
            if (ax <= 0.001f && ay <= 0.001f && az <= 0.001f)
            {
                return (0f, 0f);
            }

            // Disc already lies flat in XZ (thin normal axis is local Y).
            if (ay <= ax && ay <= az)
            {
                return (0f, 0f);
            }

            // Disc stands upright in XY (thin normal axis is local Z) -> pitch +90 deg around X.
            if (az <= ax && az <= ay)
            {
                return (90f, 0f);
            }

            // Disc stands upright in YZ (thin normal axis is local X) -> roll +90 deg around Z.
            return (0f, 90f);
        }

        /// <summary>
        /// Pure-C# vertical grounding solver that seats a prop's measured world-space bounds min-Y
        /// cleanly onto <paramref name="floorY"/> + <paramref name="clearanceMeters"/>, falling back
        /// to <paramref name="fallbackLiftMeters"/> when mesh bounds are unavailable or unshifted.
        /// </summary>
        public static float ComputeGroundedPropVerticalLift(
            float floorY,
            float measuredMinY,
            float clearanceMeters,
            float fallbackLiftMeters,
            bool hasMeasuredBounds,
            bool enforceMinLiftWhenAboveFloor = false)
        {
            if (!hasMeasuredBounds ||
                float.IsNaN(floorY) || float.IsInfinity(floorY) ||
                float.IsNaN(measuredMinY) || float.IsInfinity(measuredMinY))
            {
                return fallbackLiftMeters;
            }

            float lift = (floorY + clearanceMeters) - measuredMinY;
            if (float.IsNaN(lift) || float.IsInfinity(lift) || lift < -1.5f || lift > 1.5f)
            {
                return fallbackLiftMeters;
            }

            if (enforceMinLiftWhenAboveFloor && measuredMinY >= floorY - 0.01f)
            {
                return Math.Max(lift, fallbackLiftMeters);
            }

            return lift;
        }

        public static void SpawnCorpseCrimeSceneDressing(Vector3 corpsePos)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            PruneDestroyedCrimeScenes();

            float dedupSq = CorpseCrimeSceneDedupRadiusMeters * CorpseCrimeSceneDedupRadiusMeters;
            for (int i = 0; i < ClientCorpseCrimeScenes.Count; i++)
            {
                if ((ClientCorpseCrimeScenes[i].Pos - corpsePos).sqrMagnitude <= dedupSq)
                {
                    return;
                }
            }

            while (ClientCorpseCrimeScenes.Count >= MaxActiveCorpseCrimeScenes)
            {
                GameObject oldest = ClientCorpseCrimeScenes[0].Root;
                ClientCorpseCrimeScenes.RemoveAt(0);
                if (oldest != null)
                {
                    UnityEngine.Object.Destroy(oldest);
                }
            }

            EnsureVisualContainers();

            var root = new GameObject("TTT_CorpseCrimeScene");
            root.hideFlags = HideFlags.HideAndDontSave;
            root.transform.SetParent(_visualRoot!.transform, worldPositionStays: false);
            root.transform.position = corpsePos;

            float baseAngle = Mathf.Abs(corpsePos.x * 1.37f + corpsePos.z * 2.13f) % (Mathf.PI * 2f);

            // 1. Fallen Viking Round Shield lying flat on top of the floor ~0.85m beside the body.
            Vector3 shieldOffset = new Vector3(Mathf.Cos(baseAngle), 0f, Mathf.Sin(baseAngle)) * 0.85f;
            Vector3 shieldPos = corpsePos + shieldOffset;
            float shieldFloorY = SampleCrimeSceneGroundY(shieldPos, corpsePos.y);
            shieldPos.y = shieldFloorY;
            float shieldYawDeg = baseAngle * Mathf.Rad2Deg + 25f;

            GameObject? shieldGo = TryInstantiateStrippedPrefab(
                CrimeSceneShieldPrefabs,
                shieldPos,
                Quaternion.identity,
                "TTT_CrimeScene_FallenShield",
                Vector3.one,
                stripAudioAndBirds: true,
                parentOverride: root.transform);
            if (shieldGo != null)
            {
                DisableAllCloneAnimators(shieldGo, disableComponent: true);
                bool hasIdentityBounds = TryMeasureCrimeScenePropBounds(shieldGo, out Bounds identityBounds);
                (float pitchX, float rollZ) = hasIdentityBounds
                    ? ComputeFlatDiscOrientationOffsetDeg(identityBounds.size.x, identityBounds.size.y, identityBounds.size.z)
                    : (0f, 0f);
                shieldGo.transform.rotation = Quaternion.Euler(0f, shieldYawDeg, 0f) * Quaternion.Euler(pitchX, 0f, rollZ);

                bool hasFlatBounds = TryMeasureCrimeScenePropBounds(shieldGo, out Bounds flatBounds);
                float shieldLift = ComputeGroundedPropVerticalLift(
                    shieldFloorY,
                    flatBounds.min.y,
                    FallenShieldFloorClearanceMeters,
                    FallenShieldFallbackLiftMeters,
                    hasFlatBounds,
                    enforceMinLiftWhenAboveFloor: false);
                shieldGo.transform.position = new Vector3(shieldPos.x, shieldFloorY + shieldLift, shieldPos.z);
            }

            // 2. Perched & Circling Zero-ZDO Ravens.
            GameObject? ravenPrefab = TryFindTwistPrefab(CrimeSceneRavenPrefabs);
            if (ravenPrefab != null)
            {
                // Perched raven ~1.1m away facing the corpse, with its base lifted cleanly onto the floor tiles.
                float perchAngle = baseAngle + 2.35f;
                Vector3 perchPos = corpsePos + new Vector3(Mathf.Cos(perchAngle), 0f, Mathf.Sin(perchAngle)) * 1.10f;
                float perchFloorY = SampleCrimeSceneGroundY(perchPos, corpsePos.y);
                perchPos.y = perchFloorY;
                Vector3 toCorpse = corpsePos - perchPos;
                toCorpse.y = 0f;
                Quaternion perchRot = toCorpse.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(toCorpse.normalized, Vector3.up)
                    : Quaternion.identity;

                GameObject? perchedRaven = InstantiateStrippedPrefabDirect(
                    ravenPrefab,
                    perchPos,
                    perchRot,
                    "TTT_CrimeScene_PerchedRaven",
                    Vector3.one,
                    stripAudioAndBirds: true,
                    disableAnimators: true,
                    parentOverride: root.transform);
                if (perchedRaven != null)
                {
                    bool hasRavenBounds = TryMeasureCrimeScenePropBounds(perchedRaven, out Bounds ravenBounds);
                    float ravenLift = ComputeGroundedPropVerticalLift(
                        perchFloorY,
                        ravenBounds.min.y,
                        PerchedRavenFloorClearanceMeters,
                        PerchedRavenMinFallbackLiftMeters,
                        hasRavenBounds,
                        enforceMinLiftWhenAboveFloor: true);
                    perchedRaven.transform.position = new Vector3(perchPos.x, perchFloorY + ravenLift, perchPos.z);
                }

                // Second raven slowly circling ~2.3m overhead — keep Animator enabled (with fireEvents=false)
                // so the bird flaps and glides naturally instead of orbiting frozen.
                Vector3 orbitStartPos = corpsePos + new Vector3(1.65f, 2.3f, 0f);
                GameObject? circlingRaven = InstantiateStrippedPrefabDirect(
                    ravenPrefab,
                    orbitStartPos,
                    Quaternion.identity,
                    "TTT_CrimeScene_CirclingRaven",
                    Vector3.one,
                    stripAudioAndBirds: true,
                    disableAnimators: false,
                    parentOverride: root.transform);
                if (circlingRaven != null)
                {
                    Animator[] circlingAnimators = circlingRaven.GetComponentsInChildren<Animator>(true);
                    for (int ai = 0; ai < circlingAnimators.Length; ai++)
                    {
                        if (circlingAnimators[ai] != null)
                        {
                            circlingAnimators[ai].fireEvents = false;
                        }
                    }

                    CrimeSceneRavenOrbitBehaviour orbit = circlingRaven.AddComponent<CrimeSceneRavenOrbitBehaviour>();
                    orbit.Initialize(corpsePos, orbitRadius: 1.65f, orbitHeight: 2.3f, angularSpeedRad: 0.72f, phase: baseAngle);
                }
            }

            ClientCorpseCrimeScenes.Add((corpsePos, root));
        }

        public static void ClearCorpseCrimeSceneDressing()
        {
            for (int i = 0; i < ClientCorpseCrimeScenes.Count; i++)
            {
                if (ClientCorpseCrimeScenes[i].Root != null)
                {
                    UnityEngine.Object.Destroy(ClientCorpseCrimeScenes[i].Root);
                }
            }

            ClientCorpseCrimeScenes.Clear();
        }

        private static void PruneDestroyedCrimeScenes()
        {
            for (int i = ClientCorpseCrimeScenes.Count - 1; i >= 0; i--)
            {
                if (ClientCorpseCrimeScenes[i].Root == null)
                {
                    ClientCorpseCrimeScenes.RemoveAt(i);
                }
            }
        }

        private static float SampleCrimeSceneGroundY(Vector3 probePos, float fallbackY)
        {
            Vector3 origin = new Vector3(probePos.x, fallbackY + 1.25f, probePos.z);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 3.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (hits != null && hits.Length > 0)
            {
                float bestY = float.MinValue;
                bool found = false;
                for (int i = 0; i < hits.Length; i++)
                {
                    Collider? col = hits[i].collider;
                    if (col == null || col.isTrigger)
                    {
                        continue;
                    }

                    if (col.GetComponentInParent<Character>() != null ||
                        col.GetComponentInParent<ValheimTTT.Death.TttCorpseComponent>() != null)
                    {
                        continue;
                    }

                    if (_visualRoot != null && col.transform.IsChildOf(_visualRoot.transform))
                    {
                        continue;
                    }

                    float hy = hits[i].point.y;
                    if (hy >= fallbackY - 1.5f && hy <= fallbackY + 0.95f && hy > bestY)
                    {
                        bestY = hy;
                        found = true;
                    }
                }

                if (found)
                {
                    return bestY;
                }
            }

            return fallbackY;
        }

        private static bool TryMeasureCrimeScenePropBounds(GameObject root, out Bounds combined)
        {
            combined = default;
            if (root == null)
            {
                return false;
            }

            bool hasBounds = false;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(includeInactive: false);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer? r = renderers[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                {
                    continue;
                }

                if (r is SkinnedMeshRenderer smr)
                {
                    bool bakedOk = false;
                    Mesh? baked = null;
                    try
                    {
                        baked = new Mesh();
                        smr.BakeMesh(baked);
                        Bounds bakedBounds = baked.bounds;
                        if (bakedBounds.size.sqrMagnitude > 0.00001f)
                        {
                            Matrix4x4 trs = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                            EncapsulateTransformedBounds(ref combined, ref hasBounds, bakedBounds, trs);
                            bakedOk = true;
                        }
                    }
                    catch
                    {
                        bakedOk = false;
                    }
                    finally
                    {
                        if (baked != null)
                        {
                            UnityEngine.Object.Destroy(baked);
                        }
                    }

                    if (!bakedOk)
                    {
                        Bounds wb = smr.bounds;
                        if (wb.size.sqrMagnitude > 0.00001f)
                        {
                            EncapsulateWorldBounds(ref combined, ref hasBounds, wb);
                        }
                    }

                    continue;
                }

                MeshFilter? mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    Bounds localBounds = mf.sharedMesh.bounds;
                    if (localBounds.size.sqrMagnitude > 0.00001f)
                    {
                        EncapsulateTransformedBounds(ref combined, ref hasBounds, localBounds, mf.transform.localToWorldMatrix);
                        continue;
                    }
                }

                Bounds fallbackWorld = r.bounds;
                if (fallbackWorld.size.sqrMagnitude > 0.00001f)
                {
                    EncapsulateWorldBounds(ref combined, ref hasBounds, fallbackWorld);
                }
            }

            return hasBounds;
        }

        private static void EncapsulateTransformedBounds(
            ref Bounds combined,
            ref bool hasBounds,
            Bounds localBounds,
            Matrix4x4 localToWorld)
        {
            Vector3 c = localBounds.center;
            Vector3 e = localBounds.extents;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3 worldCorner = localToWorld.MultiplyPoint3x4(
                            new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z));
                        if (!hasBounds)
                        {
                            combined = new Bounds(worldCorner, Vector3.zero);
                            hasBounds = true;
                        }
                        else
                        {
                            combined.Encapsulate(worldCorner);
                        }
                    }
                }
            }
        }

        private static void EncapsulateWorldBounds(ref Bounds combined, ref bool hasBounds, Bounds worldBounds)
        {
            if (!hasBounds)
            {
                combined = worldBounds;
                hasBounds = true;
            }
            else
            {
                combined.Encapsulate(worldBounds);
            }
        }

        public static void RemoveClientTarPuddleVisual(int puddleId)
        {
            UnregisterClientTarPuddle(puddleId);
            CancelInFlightTarArc(puddleId);
            RemoveClientTarPuddleVisualOnly(puddleId);
        }

        private static void CancelInFlightTarArc(int puddleId)
        {
            if (ClientInFlightTarArcs.TryGetValue(puddleId, out GameObject? arcGo))
            {
                ClientInFlightTarArcs.Remove(puddleId);
                if (arcGo != null)
                {
                    UnityEngine.Object.Destroy(arcGo);
                }
            }
        }

        private static void RemoveClientTarPuddleVisualOnly(int puddleId)
        {
            if (!ClientTarPuddleVisuals.TryGetValue(puddleId, out GameObject puddleGo))
            {
                return;
            }

            ClientTarPuddleVisuals.Remove(puddleId);
            if (puddleGo != null)
            {
                UnityEngine.Object.Destroy(puddleGo);
            }
        }

        public static void SpawnClientTransientVfx(Vector3 pos, string primaryPrefab, string fallbackPrefab, float destroyAfterSec)
        {
            if (GUIManager.IsHeadless() || ZNetScene.instance == null)
            {
                return;
            }

            GameObject? prefab = ZNetScene.instance.GetPrefab(primaryPrefab);
            if (prefab == null && !string.IsNullOrEmpty(fallbackPrefab))
            {
                prefab = ZNetScene.instance.GetPrefab(fallbackPrefab);
            }

            if (prefab == null)
            {
                return;
            }

            EnsureVisualContainers();

            GameObject? clone = null;
            bool prevDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity, _inactiveStagingHolder!.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevDisable;
            }

            if (clone == null)
            {
                return;
            }

            StripNetworkAndPhysicsComponents(clone);
            clone.transform.SetParent(_visualRoot!.transform, worldPositionStays: true);
            clone.SetActive(true);
            UnityEngine.Object.Destroy(clone, Mathf.Max(0.25f, destroyAfterSec));
        }

        public static void ClearClientVisuals()
        {
            RestoreClientRavenFogIfNeeded();
            ClearCorpseCrimeSceneDressing();
            ClientSyncedTarPuddles.Clear();
            _nextLocalHearthPollTime = 0f;
            _lastLocalHearthPollTime = 0f;
            _localHearthSteamId = 0UL;
            HearthSocialHub.Reset();

            if (_ravenFogAudio2D != null)
            {
                if (_ravenFogAudio2D.gameObject != null)
                {
                    UnityEngine.Object.Destroy(_ravenFogAudio2D.gameObject);
                }

                _ravenFogAudio2D = null;
            }

            if (_ravenFogAudioClip != null)
            {
                UnityEngine.Object.Destroy(_ravenFogAudioClip);
                _ravenFogAudioClip = null;
            }

            if (ClientPortalVisuals.Count > 0)
            {
                foreach (var kvp in ClientPortalVisuals)
                {
                    if (kvp.Value.RingA != null)
                    {
                        UnityEngine.Object.Destroy(kvp.Value.RingA);
                    }

                    if (kvp.Value.RingB != null)
                    {
                        UnityEngine.Object.Destroy(kvp.Value.RingB);
                    }
                }

                ClientPortalVisuals.Clear();
            }

            if (ClientInFlightTarArcs.Count > 0)
            {
                foreach (var kvp in ClientInFlightTarArcs)
                {
                    if (kvp.Value != null)
                    {
                        UnityEngine.Object.Destroy(kvp.Value);
                    }
                }

                ClientInFlightTarArcs.Clear();
            }

            if (ClientTarPuddleVisuals.Count > 0)
            {
                foreach (var kvp in ClientTarPuddleVisuals)
                {
                    if (kvp.Value != null)
                    {
                        UnityEngine.Object.Destroy(kvp.Value);
                    }
                }

                ClientTarPuddleVisuals.Clear();
            }

            if (_visualRoot != null)
            {
                UnityEngine.Object.Destroy(_visualRoot);
                _visualRoot = null;
            }

            if (_inactiveStagingHolder != null)
            {
                UnityEngine.Object.Destroy(_inactiveStagingHolder);
                _inactiveStagingHolder = null;
            }

            if (_sharedParticleMaterial != null)
            {
                UnityEngine.Object.Destroy(_sharedParticleMaterial);
                _sharedParticleMaterial = null;
            }

            if (_sharedLineMaterial != null)
            {
                UnityEngine.Object.Destroy(_sharedLineMaterial);
                _sharedLineMaterial = null;
            }
        }

        private static GameObject CreatePortalRingVisualObject(int pairId, string ringLabel, Vector3 position)
        {
            GameObject? visual = TryInstantiateStrippedPrefab(
                new[] { "portal_wood" },
                position,
                Quaternion.identity,
                $"TTT_BifrostPortal_{pairId}_{ringLabel}",
                Vector3.one * 0.55f,
                stripAudioAndBirds: false);

            if (visual == null)
            {
                visual = TryInstantiateStrippedPrefab(
                    PortalFallbackPrefabs,
                    position,
                    Quaternion.identity,
                    $"TTT_BifrostPortalFallbackProp_{pairId}_{ringLabel}",
                    Vector3.one * 0.85f,
                    stripAudioAndBirds: true);
            }

            if (visual == null)
            {
                visual = new GameObject($"TTT_BifrostPortalFallback_{pairId}_{ringLabel}");
                visual.hideFlags = HideFlags.HideAndDontSave;
                visual.transform.SetParent(_visualRoot!.transform, worldPositionStays: false);
                visual.transform.position = position;

                AddCircleLineRenderer(
                    visual,
                    radius: 0.95f,
                    width: 0.10f,
                    startColor: new Color(0.24f, 0.88f, 1.0f, 0.95f),
                    endColor: new Color(0.56f, 0.42f, 1.0f, 0.90f),
                    segments: 36,
                    verticalXY: true,
                    localCenterOffset: new Vector3(0f, 1.0f, 0f));

                AddParticleEffect(
                    visual,
                    new Color(0.25f, 0.85f, 1.0f, 0.82f),
                    rateOverTime: 20f,
                    lifetimeMin: 0.55f,
                    lifetimeMax: 1.05f,
                    speedMin: 0.15f,
                    speedMax: 0.50f,
                    sizeMin: 0.10f,
                    sizeMax: 0.22f,
                    shapeRadius: 0.80f,
                    shapeType: ParticleSystemShapeType.Sphere,
                    gravityModifier: -0.04f,
                    maxParticles: 36,
                    worldSpace: false);
            }

            SphereCollider hoverTrigger = visual.AddComponent<SphereCollider>();
            hoverTrigger.isTrigger = true;
            hoverTrigger.center = new Vector3(0f, 1.0f, 0f);
            hoverTrigger.radius = 1.1f;

            Light glow = visual.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(0.25f, 0.85f, 1.0f);
            glow.intensity = 2.2f;
            glow.range = 6.0f;

            // Dedicated rotating inner vortex ring (LineRenderer + ParticleSystem wisps)
            // so the 110 deg/s swirl reads clearly on both portal_wood and fallback visuals.
            var vortexRing = new GameObject($"TTT_PortalVortex_{pairId}_{ringLabel}");
            vortexRing.hideFlags = HideFlags.HideAndDontSave;
            vortexRing.transform.SetParent(visual.transform, worldPositionStays: false);
            vortexRing.transform.localPosition = new Vector3(0f, 1.0f, 0f);
            vortexRing.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            AddCircleLineRenderer(
                vortexRing,
                radius: 0.82f,
                width: 0.085f,
                startColor: new Color(0.24f, 0.92f, 1.0f, 0.95f),
                endColor: new Color(0.68f, 0.34f, 1.0f, 0.92f),
                segments: 36,
                rippleAmplitude: 0.09f);

            AddParticleEffect(
                vortexRing,
                new Color(0.32f, 0.90f, 1.0f, 0.78f),
                rateOverTime: 18f,
                lifetimeMin: 0.45f,
                lifetimeMax: 0.95f,
                speedMin: 0.12f,
                speedMax: 0.42f,
                sizeMin: 0.08f,
                sizeMax: 0.18f,
                shapeRadius: 0.76f,
                shapeType: ParticleSystemShapeType.Circle,
                gravityModifier: 0f,
                maxParticles: 32,
                worldSpace: false);

            float durationSec = TttBalanceConfig.Current?.PocketPortalDurationSec ?? PocketPortalPairEngine.PocketPortalDurationSec;
            int maxTransits = TttBalanceConfig.Current?.PocketPortalMaxTransits ?? PocketPortalPairEngine.PocketPortalMaxTransits;

            BifrostPocketPortalVisual hoverComp = visual.AddComponent<BifrostPocketPortalVisual>();
            hoverComp.PairId = pairId;
            hoverComp.RingLabel = ringLabel;
            hoverComp.VortexTransform = vortexRing.transform;
            hoverComp.GlowLight = glow;
            hoverComp.InitializeVisualState(visual.transform.localScale, durationSec, maxTransits, glow.intensity);

            return visual;
        }

        private static GameObject? TryFindTwistPrefab(string[]? candidateNames)
        {
            if (candidateNames == null || candidateNames.Length == 0)
            {
                return null;
            }

            ZNetScene? scene = ZNetScene.instance;
            ObjectDB? odb = ObjectDB.instance;
            for (int i = 0; i < candidateNames.Length; i++)
            {
                string prefabName = candidateNames[i];
                if (string.IsNullOrEmpty(prefabName))
                {
                    continue;
                }

                GameObject? prefab = scene != null ? scene.GetPrefab(prefabName) : null;
                if (prefab == null && odb != null)
                {
                    prefab = odb.GetItemPrefab(prefabName);
                }

                if (prefab != null)
                {
                    return prefab;
                }
            }

            return null;
        }

        private static GameObject? TryInstantiateStrippedPrefab(
            string[] candidateNames,
            Vector3 position,
            Quaternion rotation,
            string instanceName,
            Vector3 scale,
            bool stripAudioAndBirds,
            Transform? parentOverride = null)
        {
            GameObject? prefab = TryFindTwistPrefab(candidateNames);
            if (prefab == null)
            {
                return null;
            }

            return InstantiateStrippedPrefabDirect(
                prefab,
                position,
                rotation,
                instanceName,
                scale,
                stripAudioAndBirds,
                disableAnimators: false,
                parentOverride: parentOverride);
        }

        private static GameObject? InstantiateStrippedPrefabDirect(
            GameObject prefab,
            Vector3 position,
            Quaternion rotation,
            string instanceName,
            Vector3 scale,
            bool stripAudioAndBirds,
            bool disableAnimators,
            Transform? parentOverride = null)
        {
            EnsureVisualContainers();

            GameObject? clone;
            bool prevDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, position, rotation, _inactiveStagingHolder!.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevDisable;
            }

            if (clone == null)
            {
                return null;
            }

            clone.name = instanceName;
            clone.hideFlags = HideFlags.HideAndDontSave;
            StripNetworkAndPhysicsComponents(clone);
            if (stripAudioAndBirds)
            {
                StripComponentsImmediate<Raven>(clone);
                StripComponentsImmediate<RandomFlyingBird>(clone);
                StripComponentsImmediate<CharacterAnimEvent>(clone);
                StripComponentsImmediate<ZSFX>(clone);
                StripComponentsImmediate<AudioSource>(clone);
                DisableAllCloneAnimators(clone, disableAnimators);
            }

            clone.transform.localScale = scale;
            clone.transform.SetParent(parentOverride != null ? parentOverride : _visualRoot!.transform, worldPositionStays: true);
            clone.SetActive(true);
            return clone;
        }

        private static void EnsureVisualContainers()
        {
            if (_visualRoot == null)
            {
                _visualRoot = new GameObject("ValheimTTT_TwistsVisualRoot");
                UnityEngine.Object.DontDestroyOnLoad(_visualRoot);
            }

            if (_inactiveStagingHolder == null)
            {
                _inactiveStagingHolder = new GameObject("ValheimTTT_TwistsStagingHolder");
                _inactiveStagingHolder.SetActive(false);
                _inactiveStagingHolder.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_inactiveStagingHolder);
            }
        }

        private static void DisableAllCloneAnimators(GameObject root, bool disableComponent = false)
        {
            Animator[] animators = root.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < animators.Length; i++)
            {
                Animator? a = animators[i];
                if (a != null)
                {
                    a.fireEvents = false;
                    a.applyRootMotion = false;
                    a.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                    if (disableComponent)
                    {
                        a.enabled = false;
                    }
                }
            }
        }

        private static void StripNetworkAndPhysicsComponents(GameObject root)
        {
            // Dependent behaviors MUST be destroyed before ZNetView.
            StripComponentsImmediate<TeleportWorld>(root);
            StripComponentsImmediate<Fireplace>(root);
            StripComponentsImmediate<CinderSpawner>(root);
            StripComponentsImmediate<SmokeSpawner>(root);
            StripComponentsImmediate<WearNTear>(root);
            StripComponentsImmediate<Piece>(root);
            StripComponentsImmediate<ItemDrop>(root);
            StripComponentsImmediate<Projectile>(root);
            StripComponentsImmediate<Character>(root);
            StripComponentsImmediate<MonsterAI>(root);
            StripComponentsImmediate<AnimalAI>(root);
            StripComponentsImmediate<BaseAI>(root);
            StripComponentsImmediate<EffectArea>(root);
            StripComponentsImmediate<RandomMaterialValues>(root);
            StripComponentsImmediate<MaterialVariation>(root);
            StripComponentsImmediate<StaticPhysics>(root);
            StripComponentsImmediate<TimedDestruction>(root);
            StripComponentsImmediate<ZSyncAnimation>(root);
            StripComponentsImmediate<ZSyncTransform>(root);
            StripComponentsImmediate<ZNetView>(root);
            StripComponentsImmediate<Collider>(root);
            StripComponentsImmediate<Rigidbody>(root);
        }

        private static void StripComponentsImmediate<T>(GameObject root) where T : Component
        {
            T[] components = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(components[i]);
                }
            }
        }

        private static LineRenderer AddCircleLineRenderer(
            GameObject target,
            float radius,
            float width,
            Color startColor,
            Color endColor,
            int segments = 32,
            bool verticalXY = false,
            Vector3 localCenterOffset = default,
            float rippleAmplitude = 0f)
        {
            LineRenderer lr = target.AddComponent<LineRenderer>();
            lr.loop = true;
            lr.useWorldSpace = false;
            lr.positionCount = segments;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.startColor = startColor;
            lr.endColor = endColor;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;

            Material? lineMat = GetOrCreateLineMaterial();
            if (lineMat != null)
            {
                lr.sharedMaterial = lineMat;
            }

            float step = (Mathf.PI * 2f) / segments;
            for (int i = 0; i < segments; i++)
            {
                float angle = i * step;
                float r = rippleAmplitude > 0f
                    ? radius + Mathf.Sin(angle * 3f) * rippleAmplitude
                    : radius;
                float a = Mathf.Cos(angle) * r;
                float b = Mathf.Sin(angle) * r;
                Vector3 pt = verticalXY
                    ? localCenterOffset + new Vector3(a, b, 0f)
                    : localCenterOffset + new Vector3(a, 0f, b);
                lr.SetPosition(i, pt);
            }

            return lr;
        }

        private static ParticleSystem AddParticleEffect(
            GameObject target,
            Color color,
            float rateOverTime,
            float lifetimeMin,
            float lifetimeMax,
            float speedMin,
            float speedMax,
            float sizeMin,
            float sizeMax,
            float shapeRadius,
            ParticleSystemShapeType shapeType,
            float gravityModifier = 0f,
            int maxParticles = 32,
            bool worldSpace = false,
            int burstCount = 0)
        {
            ParticleSystem ps = target.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.simulationSpace = worldSpace ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifetimeMin, lifetimeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startColor = new ParticleSystem.MinMaxGradient(color);
            main.gravityModifier = gravityModifier;
            main.maxParticles = maxParticles;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = rateOverTime;
            if (burstCount > 0)
            {
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Clamp(burstCount, 1, 64)) });
            }

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = shapeType;
            shape.radius = shapeRadius;

            ParticleSystemRenderer? psRenderer = target.GetComponent<ParticleSystemRenderer>();
            Material? mat = GetOrCreateParticleMaterial();
            if (psRenderer != null && mat != null)
            {
                psRenderer.sharedMaterial = mat;
            }

            ps.Play();
            return ps;
        }

        private static Material? GetOrCreateParticleMaterial()
        {
            if (_sharedParticleMaterial == null)
            {
                Shader? shader = Shader.Find("Particles/Standard Unlit")
                    ?? Shader.Find("Sprites/Default")
                    ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    _sharedParticleMaterial = new Material(shader) { color = Color.white };
                }
            }

            return _sharedParticleMaterial;
        }

        private static Material? GetOrCreateLineMaterial()
        {
            if (_sharedLineMaterial == null)
            {
                Shader? shader = Shader.Find("Sprites/Default")
                    ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    _sharedLineMaterial = new Material(shader) { color = Color.white };
                }
            }

            return _sharedLineMaterial;
        }
    }
}
