using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ValheimTTT.Core;
using ValheimTTT.Network;

namespace ValheimTTT.Server
{
    public sealed class TrapAndTesterController
    {
        private const float DefaultTesterCooldownSeconds = 30.0f;
        private const float DefaultTesterScanRadius = 3.5f;

        private sealed class TesterEntry
        {
            public string Id { get; set; } = string.Empty;
            public float X { get; set; }
            public float Y { get; set; }
            public float Z { get; set; }
            public float ScanRadius { get; set; } = DefaultTesterScanRadius;
            public float CooldownSeconds { get; set; } = DefaultTesterCooldownSeconds;
        }

        public static TrapAndTesterController Instance { get; } = new TrapAndTesterController();

        private readonly List<TraitorButtonDef> _buttons = new List<TraitorButtonDef>();
        private readonly List<TesterEntry> _testers = new List<TesterEntry>();
        private readonly List<(string Id, float X, float Y, float Z)> _testerTupleCache =
            new List<(string Id, float X, float Y, float Z)>();
        private readonly Dictionary<string, float> _testerNextReady =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _sabotagedNextScan =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public event Action<TraitorButtonDef>? OnTrapTriggered;
        public event Action<ulong, TraitorButtonDef>? OnTrapTriggeredByPlayer;
        public event Action<string, ulong, TttRole, bool>? OnTesterResult;

        public void RegisterTester(
            string id,
            float x,
            float y,
            float z,
            float scanRadius = DefaultTesterScanRadius,
            float cooldownSeconds = DefaultTesterCooldownSeconds)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return;
            }

            string trimmedId = id.Trim();
            float clampedRadius = Math.Max(0.5f, scanRadius);
            float clampedCooldown = Math.Max(1.0f, cooldownSeconds);

            for (int i = 0; i < _testers.Count; i++)
            {
                if (string.Equals(_testers[i].Id, trimmedId, StringComparison.OrdinalIgnoreCase))
                {
                    _testers[i].X = x;
                    _testers[i].Y = y;
                    _testers[i].Z = z;
                    _testers[i].ScanRadius = clampedRadius;
                    _testers[i].CooldownSeconds = clampedCooldown;
                    _testerTupleCache[i] = (trimmedId, x, y, z);
                    _testerNextReady[trimmedId] = 0f;
                    _sabotagedNextScan[trimmedId] = false;
                    return;
                }
            }

            _testers.Add(new TesterEntry
            {
                Id = trimmedId,
                X = x,
                Y = y,
                Z = z,
                ScanRadius = clampedRadius,
                CooldownSeconds = clampedCooldown
            });
            _testerTupleCache.Add((trimmedId, x, y, z));
            _testerNextReady[trimmedId] = 0f;
            _sabotagedNextScan[trimmedId] = false;
        }

        public void LoadArenaEntities(
            IReadOnlyList<TraitorButtonDef> buttons,
            IReadOnlyList<(string id, float x, float y, float z)> testers)
        {
            _buttons.Clear();
            if (buttons != null)
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    _buttons.Add(buttons[i]);
                }
            }

            _testers.Clear();
            _testerTupleCache.Clear();
            _testerNextReady.Clear();
            _sabotagedNextScan.Clear();

            if (testers != null)
            {
                for (int i = 0; i < testers.Count; i++)
                {
                    RegisterTester(testers[i].id, testers[i].x, testers[i].y, testers[i].z);
                }
            }
        }

        public void LoadArenaEntities(
            IReadOnlyList<TraitorButtonDef> buttons,
            IReadOnlyList<(string id, float x, float y, float z, float scanRadius, float cooldownSeconds)> testers)
        {
            _buttons.Clear();
            if (buttons != null)
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    _buttons.Add(buttons[i]);
                }
            }

            _testers.Clear();
            _testerTupleCache.Clear();
            _testerNextReady.Clear();
            _sabotagedNextScan.Clear();

            if (testers != null)
            {
                for (int i = 0; i < testers.Count; i++)
                {
                    RegisterTester(
                        testers[i].id,
                        testers[i].x,
                        testers[i].y,
                        testers[i].z,
                        testers[i].scanRadius,
                        testers[i].cooldownSeconds);
                }
            }
        }

        public void ResetRoundCooldowns()
        {
            for (int i = 0; i < _buttons.Count; i++)
            {
                _buttons[i].NextReadyWorldTime = 0f;
            }

            for (int i = 0; i < _testers.Count; i++)
            {
                string id = _testers[i].Id;
                _testerNextReady[id] = 0f;
                _sabotagedNextScan[id] = false;
            }
        }

        public bool IsTesterSabotaged(string testerId)
        {
            return !string.IsNullOrWhiteSpace(testerId) &&
                   _sabotagedNextScan.TryGetValue(testerId, out bool armed) &&
                   armed;
        }

        public IReadOnlyList<TraitorButtonDef> GetButtons() => _buttons;

        public IReadOnlyList<(string Id, float X, float Y, float Z)> GetTesters() => _testerTupleCache;

        public float GetTesterScanRadius(string testerId)
        {
            if (string.IsNullOrWhiteSpace(testerId))
            {
                return DefaultTesterScanRadius;
            }

            string trimmed = testerId.Trim();
            for (int i = 0; i < _testers.Count; i++)
            {
                if (string.Equals(_testers[i].Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return _testers[i].ScanRadius;
                }
            }

            return DefaultTesterScanRadius;
        }

        public void ClearButtonsForAllPeers(IEnumerable<PlayerSessionState> sessions, bool suppressNetwork = false)
        {
            if (sessions == null || suppressNetwork || !RoundStateMachine.IsValheimAssemblyAvailable())
            {
                return;
            }

            IReadOnlyList<TraitorButtonClientView> empty = Array.Empty<TraitorButtonClientView>();
            foreach (PlayerSessionState s in sessions)
            {
                if (s.IsBot || s.PeerId == 0L)
                {
                    continue;
                }

                SendTraitorButtonsSafe(s.PeerId, empty);
            }
        }

        public void SendButtonsToTraitors(IEnumerable<PlayerSessionState> sessions, float now, bool suppressNetwork = false)
        {
            if (sessions == null || suppressNetwork || !RoundStateMachine.IsValheimAssemblyAvailable())
            {
                return;
            }

            var views = new List<TraitorButtonClientView>(_buttons.Count);
            for (int i = 0; i < _buttons.Count; i++)
            {
                TraitorButtonDef b = _buttons[i];
                float cdRem = Math.Max(0f, b.NextReadyWorldTime - now);
                views.Add(new TraitorButtonClientView
                {
                    ButtonId = b.ButtonId,
                    Label = b.Label,
                    PosX = b.PosX,
                    PosY = b.PosY,
                    PosZ = b.PosZ,
                    CooldownRemaining = cdRem,
                    Usable = cdRem <= 0.001f
                });
            }

            IReadOnlyList<TraitorButtonClientView> empty = Array.Empty<TraitorButtonClientView>();
            foreach (PlayerSessionState s in sessions)
            {
                // Zero-Leak: only push button updates to Traitors (non-Traitors are cleared at Prep/Post/Wait).
                if (s.IsBot || s.PeerId == 0L || s.Role != TttRole.Traitor)
                {
                    continue;
                }

                if (s.IsAlive)
                {
                    SendTraitorButtonsSafe(s.PeerId, views);
                }
                else
                {
                    SendTraitorButtonsSafe(s.PeerId, empty);
                }
            }
        }

        public bool TryActivateButton(ulong steamId, int buttonId, float now, RoundStateMachine? ownerFsm = null)
        {
            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active)
            {
                return false;
            }

            if (!fsm.TryGetSession(steamId, out PlayerSessionState session) ||
                !session.IsAlive ||
                session.Role != TttRole.Traitor)
            {
                return false;
            }

            TraitorButtonDef? target = null;
            for (int i = 0; i < _buttons.Count; i++)
            {
                if (_buttons[i].ButtonId == buttonId)
                {
                    target = _buttons[i];
                    break;
                }
            }

            if (target == null || now < target.NextReadyWorldTime)
            {
                return false;
            }

            float dx = session.LastX - target.PosX;
            float dy = session.LastY - target.PosY;
            float dz = session.LastZ - target.PosZ;
            float distSq = dx * dx + dy * dy + dz * dz;
            float maxRange = Math.Max(3.5f, target.ActivationRange) + 2.0f;
            if (distSq > maxRange * maxRange)
            {
                return false;
            }

            target.NextReadyWorldTime = now + Math.Max(1f, target.CooldownSeconds);

            if (target.Action == TraitorButtonAction.SabotageTester)
            {
                bool matchedTargetTag = false;
                if (!string.IsNullOrWhiteSpace(target.TargetTag))
                {
                    for (int i = 0; i < _testers.Count; i++)
                    {
                        if (string.Equals(_testers[i].Id, target.TargetTag, StringComparison.OrdinalIgnoreCase))
                        {
                            _sabotagedNextScan[_testers[i].Id] = true;
                            matchedTargetTag = true;
                            break;
                        }
                    }
                }

                if (!matchedTargetTag)
                {
                    for (int i = 0; i < _testers.Count; i++)
                    {
                        _sabotagedNextScan[_testers[i].Id] = true;
                    }
                }
            }

            OnTrapTriggered?.Invoke(target);
            OnTrapTriggeredByPlayer?.Invoke(steamId, target);
            SendButtonsToTraitors(fsm.Sessions.Values, now, !fsm.CanSendNetwork);
            return true;
        }

        public bool TryActivateTester(ulong steamId, string testerId, float now, RoundStateMachine? ownerFsm = null)
        {
            return TryActivateTester(steamId, testerId, now, ownerFsm, out _);
        }

        public bool TryActivateTester(ulong steamId, string testerId, float now, out string failReason)
        {
            return TryActivateTester(steamId, testerId, now, ownerFsm: null, out failReason);
        }

        public bool TryActivateTester(
            ulong steamId,
            string testerId,
            float now,
            RoundStateMachine? ownerFsm,
            out string failReason)
        {
            failReason = string.Empty;
            RoundStateMachine fsm = ownerFsm ?? RoundStateMachine.Instance;
            if (fsm.CurrentPhase != RoundPhase.Active)
            {
                return false;
            }

            if (!fsm.TryGetSession(steamId, out PlayerSessionState activator) ||
                !activator.IsAlive ||
                TttBotManager.IsDraugrThrallSteamId(activator.SteamId))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(testerId))
            {
                return false;
            }

            TesterEntry? tester = null;
            for (int i = 0; i < _testers.Count; i++)
            {
                if (string.Equals(_testers[i].Id, testerId, StringComparison.OrdinalIgnoreCase))
                {
                    tester = _testers[i];
                    break;
                }
            }

            if (tester == null)
            {
                return false;
            }

            // Require activator within interaction range (<= 5.5m) of the tester.
            float adx = activator.LastX - tester.X;
            float ady = activator.LastY - tester.Y;
            float adz = activator.LastZ - tester.Z;
            float activatorDistSq = adx * adx + ady * ady + adz * adz;
            if (activatorDistSq > TttConstants.MaxInteractionDistanceMeters * TttConstants.MaxInteractionDistanceMeters)
            {
                failReason = "Move closer to the Traitor Tester.";
                return false;
            }

            string resolvedId = tester.Id;
            if (_testerNextReady.TryGetValue(resolvedId, out float readyAt) && now < readyAt)
            {
                int remainingSeconds = Math.Max(1, (int)Math.Ceiling(readyAt - now));
                failReason = $"Tester recharging ({remainingSeconds}s)";
                return false;
            }

            // Require exactly 1 living player inside the tester chamber scanRadius.
            PlayerSessionState? subject = null;
            int countInChamber = 0;
            float radiusSq = tester.ScanRadius * tester.ScanRadius;

            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                if (!s.IsAlive || TttBotManager.IsDraugrThrallSteamId(s.SteamId))
                {
                    continue;
                }

                float dx = s.LastX - tester.X;
                float dy = s.LastY - tester.Y;
                float dz = s.LastZ - tester.Z;
                float dSq = dx * dx + dy * dy + dz * dz;
                if (dSq <= radiusSq)
                {
                    countInChamber++;
                    subject = s;
                    if (countInChamber > 1)
                    {
                        break;
                    }
                }
            }

            if (countInChamber == 0 || subject == null)
            {
                failReason = "Tester requires exactly 1 player inside";
                return false;
            }

            if (countInChamber > 1)
            {
                failReason = "Too many players inside tester";
                return false;
            }

            _testerNextReady[resolvedId] = now + tester.CooldownSeconds;

            bool isTraitor = subject.Role == TttRole.Traitor;
            if (_sabotagedNextScan.TryGetValue(resolvedId, out bool sabotaged) && sabotaged)
            {
                isTraitor = !isTraitor;
                _sabotagedNextScan[resolvedId] = false;
            }

            if (OnTesterResult != null)
            {
                OnTesterResult.Invoke(resolvedId, subject.SteamId, subject.Role, isTraitor);
            }
            else if (fsm.CanSendNetwork)
            {
                SendTesterResultAllSafe(resolvedId, isTraitor);
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendTraitorButtonsSafe(long peerId, IReadOnlyList<TraitorButtonClientView> views)
        {
            UnicastRpcBus.SendTraitorButtons(peerId, views);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendTesterResultAllSafe(string testerId, bool isTraitor)
        {
            UnicastRpcBus.SendTesterResultAll(testerId, isTraitor);
        }
    }
}
