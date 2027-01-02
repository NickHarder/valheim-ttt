using System;
using System.Collections.Generic;

namespace ValheimTTT.Server
{
    /// <summary>
    /// Pure-C# evidence-driven per-observer suspicion matrix for TTT AI 2.0 bots.
    /// Evaluates hostility strictly from observable in-round evidence (witnessed attacks,
    /// contraband weapons, corpse tampering, Dvergr Tester results, Detective callouts,
    /// DNA pings, and self-defense) and NEVER inspects ground-truth server roles — guaranteeing
    /// zero RDM even when BotCombatInClassic is enabled.
    /// </summary>
    public sealed class TttBotSuspicionEngine
    {
        public const float HostileThreshold = 80.0f;
        public const float ProvenInnocentThreshold = -50.0f;
        public const float MinSuspicion = -100.0f;
        public const float MaxSuspicion = 150.0f;
        public const float DefaultDecayPerSecond = 2.0f;

        public const float WitnessedAttackDelta = 100.0f;
        public const float ContrabandSightingDelta = 85.0f;
        public const float CorpseTamperingDelta = 95.0f;
        public const float TesterRedDelta = 100.0f;
        public const float TesterGreenDelta = -100.0f;
        public const float DetectiveCalloutDelta = 70.0f;
        public const float SelfDefenseDelta = 100.0f;
        public const float DnaMatchDelta = 100.0f;

        private readonly Dictionary<ulong, Dictionary<ulong, float>> _scoresByObserver =
            new Dictionary<ulong, Dictionary<ulong, float>>();

        private readonly List<ulong> _candidateScratch = new List<ulong>(16);

        public void Reset()
        {
            _scoresByObserver.Clear();
        }

        public void ClearObserver(ulong observerId)
        {
            if (observerId != 0UL)
            {
                _scoresByObserver.Remove(observerId);
            }
        }

        public void ClearCandidate(ulong candidateId)
        {
            if (candidateId == 0UL)
            {
                return;
            }

            foreach (Dictionary<ulong, float> map in _scoresByObserver.Values)
            {
                map.Remove(candidateId);
            }
        }

        public float GetSuspicion(ulong observerId, ulong candidateId)
        {
            if (observerId == 0UL || candidateId == 0UL || observerId == candidateId)
            {
                return 0f;
            }

            if (_scoresByObserver.TryGetValue(observerId, out Dictionary<ulong, float>? map) &&
                map.TryGetValue(candidateId, out float score))
            {
                return score;
            }

            return 0f;
        }

        /// <summary>
        /// Returns true ONLY when the observer has accumulated observable evidence >= 80.
        /// Never inspects candidate roles (zero RDM).
        /// </summary>
        public bool IsConfirmedHostile(ulong observerId, ulong candidateId)
        {
            return GetSuspicion(observerId, candidateId) >= HostileThreshold;
        }

        public bool IsProvenInnocent(ulong observerId, ulong candidateId)
        {
            return GetSuspicion(observerId, candidateId) <= ProvenInnocentThreshold;
        }

        public bool HasAnyConfirmedObserver(ulong candidateId)
        {
            if (candidateId == 0UL)
            {
                return false;
            }

            foreach (KeyValuePair<ulong, Dictionary<ulong, float>> kv in _scoresByObserver)
            {
                if (kv.Key == candidateId)
                {
                    continue;
                }

                if (kv.Value.TryGetValue(candidateId, out float score) && score >= HostileThreshold)
                {
                    return true;
                }
            }

            return false;
        }

        public ulong GetHighestHostileCandidate(ulong observerId)
        {
            return GetHighestHostileCandidate(observerId, isCandidateEligible: null);
        }

        public ulong GetHighestHostileCandidate(ulong observerId, Func<ulong, bool>? isCandidateEligible)
        {
            if (observerId == 0UL ||
                !_scoresByObserver.TryGetValue(observerId, out Dictionary<ulong, float>? map) ||
                map.Count == 0)
            {
                return 0UL;
            }

            ulong bestCandidate = 0UL;
            float bestScore = HostileThreshold - 0.0001f;
            foreach (KeyValuePair<ulong, float> kv in map)
            {
                if (kv.Key == observerId)
                {
                    continue;
                }

                if (isCandidateEligible != null && !isCandidateEligible(kv.Key))
                {
                    continue;
                }

                if (kv.Value >= HostileThreshold)
                {
                    bool isHigher = kv.Value > bestScore + 0.0001f;
                    bool isTieLowerId = bestCandidate != 0UL &&
                                        Math.Abs(kv.Value - bestScore) <= 0.0001f &&
                                        kv.Key < bestCandidate;
                    if (bestCandidate == 0UL || isHigher || isTieLowerId)
                    {
                        bestScore = kv.Value;
                        bestCandidate = kv.Key;
                    }
                }
            }

            return bestCandidate;
        }

        public void RecordWitnessedAttack(ulong observerId, ulong attackerId, float delta = WitnessedAttackDelta)
        {
            ApplyHardEvidence(observerId, attackerId, delta);
        }

        public void RecordSelfDefense(ulong observerId, ulong attackerId, float delta = SelfDefenseDelta)
        {
            ApplyHardEvidence(observerId, attackerId, delta);
        }

        public void RecordContrabandSighting(
            ulong observerId,
            ulong holderId,
            string? weaponName = null,
            float delta = ContrabandSightingDelta)
        {
            if (weaponName != null && !IsContrabandWeapon(weaponName))
            {
                return;
            }

            ApplyHardEvidence(observerId, holderId, delta);
        }

        public void RecordCorpseTampering(ulong observerId, ulong suspectId, float delta = CorpseTamperingDelta)
        {
            ApplyHardEvidence(observerId, suspectId, delta);
        }

        public void RecordTesterRed(ulong observerId, ulong suspectId, float delta = TesterRedDelta)
        {
            ApplyHardEvidence(observerId, suspectId, delta);
        }

        public void RecordTesterGreen(ulong observerId, ulong subjectId, float delta = TesterGreenDelta)
        {
            if (observerId == 0UL || subjectId == 0UL || observerId == subjectId)
            {
                return;
            }

            if (float.IsNaN(delta) || float.IsInfinity(delta))
            {
                return;
            }

            float signedDelta = delta > 0f ? -delta : delta;
            Dictionary<ulong, float> map = GetOrCreateObserverMap(observerId);
            float current = map.TryGetValue(subjectId, out float existing) ? existing : 0f;
            // Clear soft suspicion and establish strong proven-innocent floor.
            float baseline = current > 0f ? 0f : current;
            map[subjectId] = Clamp(baseline + signedDelta, MinSuspicion, MaxSuspicion);
        }

        public void RecordDetectiveCallout(ulong observerId, ulong suspectId, float delta = DetectiveCalloutDelta)
        {
            if (observerId == 0UL || suspectId == 0UL || observerId == suspectId)
            {
                return;
            }

            if (float.IsNaN(delta) || float.IsInfinity(delta) || delta <= 0f)
            {
                return;
            }

            Dictionary<ulong, float> map = GetOrCreateObserverMap(observerId);
            float current = map.TryGetValue(suspectId, out float existing) ? existing : 0f;
            map[suspectId] = Clamp(current + delta, MinSuspicion, MaxSuspicion);
        }

        public void RecordDnaMatch(ulong detectiveObserverId, ulong suspectId, float delta = DnaMatchDelta)
        {
            ApplyHardEvidence(detectiveObserverId, suspectId, delta);
        }

        public void Decay(float dt, float ratePerSecond = DefaultDecayPerSecond)
        {
            if (dt <= 0f || ratePerSecond <= 0f ||
                float.IsNaN(dt) || float.IsInfinity(dt) ||
                float.IsNaN(ratePerSecond) || float.IsInfinity(ratePerSecond))
            {
                return;
            }

            float positiveDecay = dt * ratePerSecond;
            foreach (Dictionary<ulong, float> map in _scoresByObserver.Values)
            {
                if (map.Count == 0)
                {
                    continue;
                }

                _candidateScratch.Clear();
                foreach (ulong candidateId in map.Keys)
                {
                    _candidateScratch.Add(candidateId);
                }

                for (int i = 0; i < _candidateScratch.Count; i++)
                {
                    ulong cid = _candidateScratch[i];
                    float score = map[cid];
                    if (score > 0f)
                    {
                        float next = score - positiveDecay;
                        if (next <= 0.001f)
                        {
                            map.Remove(cid);
                        }
                        else
                        {
                            map[cid] = next;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Identifies contraband Traitor-exclusive weapons/gadgets that justify immediate suspicion
        /// when openly carried in view of Innocents or Detectives.
        /// </summary>
        public static bool IsContrabandWeapon(string? weaponName)
        {
            if (string.IsNullOrWhiteSpace(weaponName))
            {
                return false;
            }

            string trimmed = weaponName!.Trim();
            return trimmed.IndexOf("AssassinDagger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("Assassin Dagger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("CorpseBag", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("Corpse Bag", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("CorpseMine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("Corpse Mine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("FlareGun", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("Flare Gun", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("RunicC4", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("Runic C4", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   string.Equals(trimmed, "C4", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.IndexOf("_C4", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf(" C4", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("FramingVial", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("Framing Vial", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("PoisonedMead", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("Poisoned Mead", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ApplyHardEvidence(ulong observerId, ulong suspectId, float delta)
        {
            if (observerId == 0UL || suspectId == 0UL || observerId == suspectId)
            {
                return;
            }

            if (float.IsNaN(delta) || float.IsInfinity(delta) || delta <= 0f)
            {
                return;
            }

            Dictionary<ulong, float> map = GetOrCreateObserverMap(observerId);
            float current = map.TryGetValue(suspectId, out float existing) ? existing : 0f;
            // Catching even a previously Tester-cleared player red-handed overrides prior green clearance.
            float baseline = current < 0f ? 0f : current;
            map[suspectId] = Clamp(baseline + delta, MinSuspicion, MaxSuspicion);
        }

        private Dictionary<ulong, float> GetOrCreateObserverMap(ulong observerId)
        {
            if (!_scoresByObserver.TryGetValue(observerId, out Dictionary<ulong, float>? map))
            {
                map = new Dictionary<ulong, float>(8);
                _scoresByObserver[observerId] = map;
            }

            return map;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
