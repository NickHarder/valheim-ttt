using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ValheimTTT.Core;
using ValheimTTT.Network;

namespace ValheimTTT.Server
{
    public sealed class DnaTracker
    {
        private const float PingIntervalSeconds = 5.0f;

        private readonly Dictionary<int, (ulong KillerSteamId, float ExpireWorldTime)> _corpseDna =
            new Dictionary<int, (ulong KillerSteamId, float ExpireWorldTime)>();

        private readonly List<DnaSampleRecord> _activeSamples = new List<DnaSampleRecord>();

        public IReadOnlyList<DnaSampleRecord> ActiveSamples => _activeSamples;

        /// <summary>
        /// Pure-C# DNA decay lifetime: Max(30f, 120f - killDistanceMeters * 2.5f).
        /// </summary>
        public static float ComputeDnaLifetimeSeconds(float killDistanceMeters)
        {
            return ComputeDnaLifetimeSeconds(killDistanceMeters, 120f, 2.5f, 30f);
        }

        /// <summary>
        /// Configurable pure-C# DNA decay lifetime: Max(minFloorSeconds, baseDurationSeconds - killDistanceMeters * decayPerMeter).
        /// When minFloorSeconds is 0f and computed duration &lt;= 0f, DNA expires immediately (sniper no-DNA floor).
        /// </summary>
        public static float ComputeDnaLifetimeSeconds(
            float killDistanceMeters,
            float baseDurationSeconds,
            float decayPerMeter,
            float minFloorSeconds)
        {
            float clampedDist = Math.Max(0f, killDistanceMeters);
            float baseSec = Math.Max(0f, baseDurationSeconds);
            float decay = Math.Max(0f, decayPerMeter);
            float floorSec = Math.Max(0f, minFloorSeconds);
            return Math.Max(floorSec, baseSec - clampedDist * decay);
        }

        public void Reset()
        {
            _corpseDna.Clear();
            _activeSamples.Clear();
        }

        public void RecordKill(int corpseUid, ulong killerSteamId, float killDistanceMeters, float nowWorldTime)
        {
            RecordKill(corpseUid, killerSteamId, killDistanceMeters, nowWorldTime, 120f, 2.5f, 30f);
        }

        public float RecordKill(
            int corpseUid,
            ulong killerSteamId,
            float killDistanceMeters,
            float nowWorldTime,
            float baseDurationSeconds,
            float decayPerMeter,
            float minFloorSeconds)
        {
            if (killerSteamId == 0UL)
            {
                return 0f;
            }

            float lifetime = ComputeDnaLifetimeSeconds(
                killDistanceMeters,
                baseDurationSeconds,
                decayPerMeter,
                minFloorSeconds);

            if (lifetime <= 0f)
            {
                _corpseDna.Remove(corpseUid);
                return 0f;
            }

            float expireWorldTime = nowWorldTime + lifetime;
            _corpseDna[corpseUid] = (killerSteamId, expireWorldTime);
            return expireWorldTime;
        }

        public void RemoveSamplesForCorpse(
            int corpseUid,
            Action<ulong>? onSampleExpired = null,
            RoundStateMachine? ownerFsm = null)
        {
            _corpseDna.Remove(corpseUid);

            for (int i = _activeSamples.Count - 1; i >= 0; i--)
            {
                DnaSampleRecord sample = _activeSamples[i];
                if (sample.CorpseUid != corpseUid)
                {
                    continue;
                }

                _activeSamples.RemoveAt(i);
                if (onSampleExpired != null)
                {
                    onSampleExpired(sample.DetectiveSteamId);
                }
                else
                {
                    RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
                    if (fsm.CanSendNetwork &&
                        fsm.TryGetSession(sample.DetectiveSteamId, out PlayerSessionState det) &&
                        det.PeerId != 0L)
                    {
                        SendDnaPingSafe(det.PeerId, 0f, 0f, 0f, 0f, expired: true);
                    }
                }
            }
        }

        public bool HasActiveDna(int corpseUid, float nowWorldTime, out float remainingSec)
        {
            remainingSec = 0f;
            if (!_corpseDna.TryGetValue(corpseUid, out var dna))
            {
                return false;
            }

            float rem = dna.ExpireWorldTime - nowWorldTime;
            if (rem <= 0f)
            {
                return false;
            }

            remainingSec = rem;
            return true;
        }

        public bool TryStartSample(ulong detectiveSteamId, int corpseUid, float nowWorldTime, out float remainingSec)
        {
            remainingSec = 0f;
            if (!HasActiveDna(corpseUid, nowWorldTime, out remainingSec))
            {
                return false;
            }

            (ulong killerSteamId, float expireWorldTime) = _corpseDna[corpseUid];

            for (int i = 0; i < _activeSamples.Count; i++)
            {
                DnaSampleRecord existing = _activeSamples[i];
                if (existing.DetectiveSteamId == detectiveSteamId && existing.CorpseUid == corpseUid)
                {
                    existing.ExpireWorldTime = expireWorldTime;
                    // Preserve existing.NextPingTime so re-sampling cannot bypass the 5.0s ping interval.
                    return true;
                }
            }

            _activeSamples.Add(new DnaSampleRecord
            {
                CorpseUid = corpseUid,
                DetectiveSteamId = detectiveSteamId,
                KillerSteamId = killerSteamId,
                ExpireWorldTime = expireWorldTime,
                NextPingTime = nowWorldTime
            });

            return true;
        }

        public void Tick(
            float nowWorldTime,
            Func<ulong, (bool alive, float x, float y, float z)> posLookup,
            Func<ulong, (bool hasDecoy, float x, float y, float z)>? decoyLookup = null,
            Action<ulong, float, float, float, float, bool>? pingSink = null,
            RoundStateMachine? ownerFsm = null)
        {
            if (_activeSamples.Count == 0 || posLookup == null)
            {
                return;
            }

            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;

            for (int i = _activeSamples.Count - 1; i >= 0; i--)
            {
                DnaSampleRecord sample = _activeSamples[i];
                PlayerSessionState? det = null;

                if (pingSink == null)
                {
                    if (!fsm.TryGetSession(sample.DetectiveSteamId, out det) || !det.IsAlive)
                    {
                        _activeSamples.RemoveAt(i);
                        continue;
                    }
                }

                (bool killerAlive, float kx, float ky, float kz) = posLookup(sample.KillerSteamId);
                float remaining = sample.ExpireWorldTime - nowWorldTime;

                if (!killerAlive || remaining <= 0f)
                {
                    if (pingSink != null)
                    {
                        pingSink(sample.DetectiveSteamId, 0f, 0f, 0f, 0f, true);
                    }
                    else if (fsm.CanSendNetwork && det != null)
                    {
                        SendDnaPingSafe(det.PeerId, 0f, 0f, 0f, 0f, expired: true);
                    }

                    _activeSamples.RemoveAt(i);
                    continue;
                }

                if (nowWorldTime >= sample.NextPingTime)
                {
                    sample.NextPingTime = nowWorldTime + PingIntervalSeconds;

                    float pingX = kx;
                    float pingY = ky;
                    float pingZ = kz;

                    if (decoyLookup != null)
                    {
                        (bool hasDecoy, float dx, float dy, float dz) = decoyLookup(sample.KillerSteamId);
                        if (hasDecoy)
                        {
                            pingX = dx;
                            pingY = dy;
                            pingZ = dz;
                        }
                    }
                    else if (fsm.TryGetDecoyPosition(sample.KillerSteamId, out float dx, out float dy, out float dz))
                    {
                        pingX = dx;
                        pingY = dy;
                        pingZ = dz;
                    }

                    if (pingSink != null)
                    {
                        pingSink(sample.DetectiveSteamId, pingX, pingY, pingZ, remaining, false);
                    }
                    else if (fsm.CanSendNetwork && det != null)
                    {
                        SendDnaPingSafe(det.PeerId, pingX, pingY, pingZ, remaining, expired: false);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendDnaPingSafe(long peerId, float x, float y, float z, float remainingSec, bool expired)
        {
            UnicastRpcBus.SendDnaPing(peerId, x, y, z, remainingSec, expired);
        }
    }
}
