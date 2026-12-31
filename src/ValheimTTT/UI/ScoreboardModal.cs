using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;

namespace ValheimTTT.UI
{
    public sealed class ScoreboardModal : MonoBehaviour
    {
        private static readonly KeyCode[] VoteHotkeys = { KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4 };

        private static ScoreboardModal? _instance;
        private static bool _eventsWired;

        private static readonly List<ScoreboardPlayerView> ExplicitRows = new List<ScoreboardPlayerView>();
        private static readonly List<string> ExplicitSafeNames = new List<string>();
        private static readonly List<string> ExplicitKarmaLabels = new List<string>();
        private static readonly List<ScoreboardPlayerView> _displayRowsScratch = new List<ScoreboardPlayerView>(32);
        private static readonly Dictionary<string, string> _sanitizedNameCache = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<int, string> _karmaLabelCache = new Dictionary<int, string>(64);
        private static readonly Dictionary<string, TttRole> ConfirmedRolesByName = new Dictionary<string, TttRole>(StringComparer.Ordinal);
        private static readonly HashSet<ulong> FellowTraitors = new HashSet<ulong>();
        private static readonly HashSet<ulong> KnownDetectives = new HashSet<ulong>();

        private static RoundSummaryData? _summary;
        private static MapVoteStatePacket? _mapVoteState;
        private static int _localVotedArenaIndex = -1;
        private static int _localVotedModeIndex = -1;
        private static TttRole _localRole = TttRole.None;
        private static bool _localIsDead;
        private static RoundPhase _phase = RoundPhase.Wait;
        private static bool _postInputBlocked;

        // Pre-sanitized summary and map-vote caches so OnGUI never runs Regex every frame.
        private static string _cachedSummaryHeader = string.Empty;
        private static string _cachedSummaryMetaLine = string.Empty;
        private static TttGameMode _lastLiveMetaMode = (TttGameMode)255;
        private static RoundMutator _lastLiveMetaMutators = (RoundMutator)ushort.MaxValue;
        private static string _lastLiveMetaPreset = string.Empty;
        private static string _cachedLiveMetaLine = string.Empty;
        private static readonly List<(string SafeName, string RoleStr, string SurvivedStr, string KillsStr, string KarmaStr)> _cachedSummaryRows =
            new List<(string, string, string, string, string)>();
        private static readonly List<(string Title, string Winner, string Detail)> _cachedAccolades =
            new List<(string, string, string)>();
        private static readonly List<string> _cachedTimelineLines = new List<string>();
        private static string _cachedNextArenaLine = string.Empty;
        private static string _cachedVoteHeader = string.Empty;
        private static string[] _cachedVoteArenas = Array.Empty<string>();
        private static string[] _cachedMapVoteButtonLabels = Array.Empty<string>();
        private static string[] _cachedModeVoteLabels = Array.Empty<string>();
        private static string[] _cachedModeVoteButtonLabels = Array.Empty<string>();
        private static string _lastHostKeyLabel = string.Empty;
        private static string _cachedHostSetupButtonLabel = "Host Setup (F6)";
        private static RoundPhase _lastLiveHeaderPhase = (RoundPhase)255;
        private static string _cachedLiveHeaderLine = string.Empty;

        private Vector2 _postScrollPos;
        private Vector2 _timelineScrollPos;

        private GUIStyle? _panelStyle;
        private GUIStyle? _cardStyle;
        private GUIStyle? _headerStyle;
        private GUIStyle? _subHeaderStyle;
        private GUIStyle? _rowStyle;
        private GUIStyle? _colHeaderStyle;
        private GUIStyle? _buttonStyle;
        private GUIStyle? _activeButtonStyle;
        private Texture2D? _bgTex;
        private Texture2D? _cardTex;
        private Texture2D? _btnTex;
        private Texture2D? _btnHoverTex;
        private Texture2D? _btnActiveTex;
        private Texture2D? _goldBorderTex;

        private static bool IsEnabled => TttSessionGate.IsActiveOrHeadlessTest;

        public static bool IsPostSummaryInteractive { get; private set; }

        private static bool IsTabScoreboardHeld()
        {
            if (!Input.GetKey(KeyCode.Tab))
            {
                return false;
            }

            if ((Chat.instance != null && Chat.instance.HasFocus()) ||
                Console.IsVisible() ||
                Menu.IsVisible() ||
                TextInput.IsVisible())
            {
                return false;
            }

            return true;
        }

        public static bool IsOpen =>
            IsEnabled &&
            ZNet.instance != null &&
            !TttHostMenuModal.IsOpen &&
            (IsTabScoreboardHeld() || (_phase == RoundPhase.Post && _summary != null));

        public static void EnsureCreated()
        {
            if (_instance != null)
            {
                return;
            }

            var go = new GameObject("ValheimTTT_ScoreboardModal");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<ScoreboardModal>();
        }

        public static void WireEvents()
        {
            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnRoleAssigned += OnRoleAssigned;
            UnicastRpcBus.OnRoundStateReceived += OnRoundStateReceived;
            UnicastRpcBus.OnRoundSummaryReceived += OnRoundSummaryReceived;
            UnicastRpcBus.OnOpenCorpseUiReceived += OnOpenCorpseUiReceived;
            UnicastRpcBus.OnRosterSyncReceived += OnRosterSyncReceived;
            UnicastRpcBus.OnMapVoteOptionsReceived += OnMapVoteOptionsReceived;
        }

        public static void Reset()
        {
            _summary = null;
            _mapVoteState = null;
            _localVotedArenaIndex = -1;
            _localVotedModeIndex = -1;
            _localRole = TttRole.None;
            _localIsDead = false;
            _phase = RoundPhase.Wait;

            ExplicitRows.Clear();
            ExplicitSafeNames.Clear();
            ExplicitKarmaLabels.Clear();
            _displayRowsScratch.Clear();
            _sanitizedNameCache.Clear();
            _karmaLabelCache.Clear();
            ConfirmedRolesByName.Clear();
            FellowTraitors.Clear();
            KnownDetectives.Clear();
            ClearCachedSummary();
            _lastLiveMetaMode = (TttGameMode)255;
            _lastLiveMetaMutators = (RoundMutator)ushort.MaxValue;
            _lastLiveMetaPreset = string.Empty;
            _cachedLiveMetaLine = string.Empty;
            _lastLiveHeaderPhase = (RoundPhase)255;
            _cachedLiveHeaderLine = string.Empty;
            _lastHostKeyLabel = string.Empty;
            _cachedHostSetupButtonLabel = "Host Setup (F6)";
            _cachedVoteHeader = string.Empty;
            _cachedVoteArenas = Array.Empty<string>();
            _cachedMapVoteButtonLabels = Array.Empty<string>();
            _cachedModeVoteLabels = Array.Empty<string>();
            _cachedModeVoteButtonLabels = Array.Empty<string>();

            ReleasePostInputBlockIfNeeded();
        }

        public static void UpdateData(IReadOnlyList<ScoreboardPlayerView> rows, RoundSummaryData? summary)
        {
            SetExplicitRows(rows);
            _summary = summary;
            CacheSummaryStrings(summary);
        }

        private static void OnRosterSyncReceived(IReadOnlyList<ScoreboardPlayerView> rows)
        {
            SetExplicitRows(rows);
        }

        private static void SetExplicitRows(IReadOnlyList<ScoreboardPlayerView>? rows)
        {
            ExplicitRows.Clear();
            ExplicitSafeNames.Clear();
            ExplicitKarmaLabels.Clear();
            if (rows == null)
            {
                return;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                ScoreboardPlayerView row = rows[i];
                if (row != null)
                {
                    ExplicitRows.Add(row);
                    ExplicitSafeNames.Add(GetSanitizedNameCached(row.Name));
                    ExplicitKarmaLabels.Add(GetCachedKarmaLabel(row.Karma));
                }
            }
        }

        private static string GetCachedKarmaLabel(int karma)
        {
            if (_karmaLabelCache.TryGetValue(karma, out string? cached))
            {
                return cached;
            }

            if (_karmaLabelCache.Count >= 128)
            {
                _karmaLabelCache.Clear();
            }

            string formatted = karma.ToString();
            _karmaLabelCache[karma] = formatted;
            return formatted;
        }

        private static string GetCachedHostSetupButtonLabel()
        {
            string hostKey = TttConfig.Instance?.HostMenuKeyLabel ?? "F6";
            if (!string.Equals(_lastHostKeyLabel, hostKey, StringComparison.Ordinal))
            {
                _lastHostKeyLabel = hostKey;
                _cachedHostSetupButtonLabel = $"Host Setup ({hostKey})";
            }

            return _cachedHostSetupButtonLabel;
        }

        private static string GetSanitizedNameCached(string? rawName)
        {
            string key = rawName ?? string.Empty;
            if (_sanitizedNameCache.TryGetValue(key, out string? cached))
            {
                return cached;
            }

            string clean = TttTextSanitizer.SanitizeRichText(key, 36);
            if (_sanitizedNameCache.Count > 128)
            {
                _sanitizedNameCache.Clear();
            }

            _sanitizedNameCache[key] = clean;
            return clean;
        }

        private static void OnMapVoteOptionsReceived(MapVoteStatePacket pkt)
        {
            _mapVoteState = pkt;
            if (pkt == null || pkt.CandidateArenas == null || pkt.CandidateArenas.Length == 0)
            {
                _cachedVoteHeader = string.Empty;
                _cachedVoteArenas = Array.Empty<string>();
                _cachedMapVoteButtonLabels = Array.Empty<string>();
                return;
            }

            _cachedVoteHeader = string.IsNullOrEmpty(pkt.WinningArena)
                ? "<b>Vote Next Arena (Click or press 1-4):</b>"
                : $"<b>Vote Next Arena (Leading: <color=#FFD97D>{TttTextSanitizer.SanitizeRichText(pkt.WinningArena, 40)}</color>):</b>";

            _cachedVoteArenas = new string[pkt.CandidateArenas.Length];
            for (int i = 0; i < pkt.CandidateArenas.Length; i++)
            {
                _cachedVoteArenas[i] = TttTextSanitizer.SanitizeRichText(pkt.CandidateArenas[i], 36);
            }

            RebuildMapVoteButtonLabels();
        }

        private static void RebuildMapVoteButtonLabels()
        {
            if (_mapVoteState == null || _cachedVoteArenas.Length == 0)
            {
                _cachedMapVoteButtonLabels = Array.Empty<string>();
                return;
            }

            if (_cachedMapVoteButtonLabels.Length != _cachedVoteArenas.Length)
            {
                _cachedMapVoteButtonLabels = new string[_cachedVoteArenas.Length];
            }

            for (int i = 0; i < _cachedVoteArenas.Length; i++)
            {
                int votes = _mapVoteState.VoteCounts != null && i < _mapVoteState.VoteCounts.Length
                    ? _mapVoteState.VoteCounts[i]
                    : 0;
                string marker = _localVotedArenaIndex == i ? " ✓" : string.Empty;
                _cachedMapVoteButtonLabels[i] = $"[{i + 1}] {_cachedVoteArenas[i]} ({votes}){marker}";
            }
        }

        private static void RebuildModeVoteButtonLabels(RoundSummaryData? summary)
        {
            if (summary == null || _cachedModeVoteLabels.Length == 0)
            {
                _cachedModeVoteButtonLabels = Array.Empty<string>();
                return;
            }

            if (_cachedModeVoteButtonLabels.Length != _cachedModeVoteLabels.Length)
            {
                _cachedModeVoteButtonLabels = new string[_cachedModeVoteLabels.Length];
            }

            for (int i = 0; i < _cachedModeVoteLabels.Length; i++)
            {
                int votes = summary.ModeVoteTallies != null && i < summary.ModeVoteTallies.Length
                    ? summary.ModeVoteTallies[i]
                    : 0;
                string marker = _localVotedModeIndex == i ? " ✓" : string.Empty;
                _cachedModeVoteButtonLabels[i] = $"{_cachedModeVoteLabels[i]} ({votes}){marker}";
            }
        }

        private static void OnRoleAssigned(RoleAssignmentPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            _localRole = pkt.Role;
            _localIsDead = false;
            FellowTraitors.Clear();
            KnownDetectives.Clear();

            if (pkt.FellowTraitorSteamIds != null)
            {
                for (int i = 0; i < pkt.FellowTraitorSteamIds.Length; i++)
                {
                    FellowTraitors.Add(pkt.FellowTraitorSteamIds[i]);
                }
            }

            if (pkt.DetectiveSteamIds != null)
            {
                for (int i = 0; i < pkt.DetectiveSteamIds.Length; i++)
                {
                    KnownDetectives.Add(pkt.DetectiveSteamIds[i]);
                }
            }
        }

        private static void OnRoundStateReceived(RoundStatePacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            _phase = pkt.Phase;
            _localIsDead = pkt.LocalIsDead;
            if (pkt.Phase != RoundPhase.Post)
            {
                ReleasePostInputBlockIfNeeded();
            }

            if (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep)
            {
                _localRole = TttRole.None;
                _summary = null;
                _mapVoteState = null;
                _localVotedArenaIndex = -1;
                _localVotedModeIndex = -1;
                ExplicitRows.Clear();
                ExplicitSafeNames.Clear();
                ExplicitKarmaLabels.Clear();
                ConfirmedRolesByName.Clear();
                FellowTraitors.Clear();
                KnownDetectives.Clear();
                ClearCachedSummary();
                _cachedVoteHeader = string.Empty;
                _cachedVoteArenas = Array.Empty<string>();
                _cachedMapVoteButtonLabels = Array.Empty<string>();
                _cachedModeVoteLabels = Array.Empty<string>();
                _cachedModeVoteButtonLabels = Array.Empty<string>();
            }
        }

        private static void OnRoundSummaryReceived(RoundSummaryData summary)
        {
            _summary = summary;
            _localVotedArenaIndex = -1;
            _localVotedModeIndex = -1;
            CacheSummaryStrings(summary);
        }

        private static void ClearCachedSummary()
        {
            _cachedSummaryHeader = string.Empty;
            _cachedSummaryMetaLine = string.Empty;
            _cachedSummaryRows.Clear();
            _cachedAccolades.Clear();
            _cachedTimelineLines.Clear();
            _cachedNextArenaLine = string.Empty;
            _cachedModeVoteLabels = Array.Empty<string>();
            _cachedModeVoteButtonLabels = Array.Empty<string>();
        }

        private static void CacheSummaryStrings(RoundSummaryData? summary)
        {
            ClearCachedSummary();
            if (summary == null)
            {
                return;
            }

            string safeReason = TttTextSanitizer.SanitizeRichText(summary.WinReason, 96);
            string winnerHeadline = summary.Winner switch
            {
                WinningTeam.Traitors => "<color=#FF3333>TRAITORS WIN</color>",
                WinningTeam.Jester => "<color=#FF66CC>JESTER SOLO VICTORY</color>",
                WinningTeam.Jackal => "<color=#1CE8B5>JACKAL VICTORY</color>",
                WinningTeam.Draw => "<color=#FFD24C>DRAW</color>",
                WinningTeam.Infected => "<color=#55FF66>INFECTED OVERRUN</color>",
                WinningTeam.Murderer => "<color=#FF4444>MURDERER WINS</color>",
                WinningTeam.Hunter => "<color=#CC66FF>HUNTER CLAIMS THE ARENA</color>",
                WinningTeam.Duelist => "<color=#FFD700>DUEL CHAMPION</color>",
                _ => "<color=#4CFF4C>INNOCENTS WIN</color>"
            };
            _cachedSummaryHeader = string.IsNullOrEmpty(safeReason)
                ? winnerHeadline
                : $"{winnerHeadline} — {safeReason}";

            string preset = !string.IsNullOrWhiteSpace(summary.PresetLabel)
                ? summary.PresetLabel
                : TttEffectiveConfig.Current.PresetLabel;
            _cachedSummaryMetaLine = TttHudOverlay.BuildModeMutatorPresetPill(summary.ActiveMode, summary.ActiveMutators, preset);

            if (summary.Players != null)
            {
                for (int i = 0; i < summary.Players.Count; i++)
                {
                    RoundSummaryEntry p = summary.Players[i];
                    if (p == null)
                    {
                        continue;
                    }

                    string roleStr = FormatRoleColor(p.Role);
                    string surv = p.Survived ? "<color=#4CFF4C>Yes</color>" : "<color=#FF6666>No</color>";
                    int delta = p.KarmaAfter - p.KarmaBefore;
                    string deltaStr = delta >= 0 ? $"+{delta}" : delta.ToString();
                    string safeName = GetSanitizedNameCached(p.Name);
                    _cachedSummaryRows.Add((safeName, roleStr, surv, p.Kills.ToString(), $"{p.KarmaAfter} ({deltaStr})"));
                }
            }

            if (summary.Accolades != null)
            {
                int count = Math.Min(4, summary.Accolades.Count);
                for (int i = 0; i < count; i++)
                {
                    AccoladeEntry acc = summary.Accolades[i];
                    if (acc == null)
                    {
                        continue;
                    }

                    string title = $"<color=#FFD97D><b>{TttTextSanitizer.SanitizeRichText(acc.Title, 40)}</b></color>";
                    string winner = $"<color=#F2E4C6><b>{TttTextSanitizer.SanitizeRichText(acc.WinnerName, 32)}</b></color>";
                    string rawDetail = TttTextSanitizer.SanitizeRichText(acc.Detail, 60);
                    string detail = string.IsNullOrEmpty(rawDetail) ? string.Empty : $"<color=#C8B696>{rawDetail}</color>";
                    _cachedAccolades.Add((title, winner, detail));
                }
            }

            if (summary.KillTimeline != null)
            {
                for (int i = 0; i < summary.KillTimeline.Count; i++)
                {
                    string safeLine = TttTextSanitizer.SanitizeRichText(summary.KillTimeline[i], 180);
                    if (!string.IsNullOrEmpty(safeLine))
                    {
                        _cachedTimelineLines.Add(FormatTimelineEventLine(safeLine));
                    }
                }
            }

            if (summary.ModeVoteCandidates != null && summary.ModeVoteCandidates.Count > 0)
            {
                _cachedModeVoteLabels = new string[summary.ModeVoteCandidates.Count];
                for (int i = 0; i < summary.ModeVoteCandidates.Count; i++)
                {
                    _cachedModeVoteLabels[i] = FormatModeVoteCandidateLabel(summary.ModeVoteCandidates[i]);
                }
                RebuildModeVoteButtonLabels(summary);
            }
            else
            {
                _cachedModeVoteLabels = Array.Empty<string>();
                _cachedModeVoteButtonLabels = Array.Empty<string>();
            }

            if (!string.IsNullOrEmpty(summary.NextArenaName))
            {
                _cachedNextArenaLine =
                    $"<color=#C8B696><b>Next Arena:</b></color> <color=#FFD97D>{TttTextSanitizer.SanitizeRichText(summary.NextArenaName, 40)}</color>";
            }
        }

        private static string FormatTimelineEventLine(string safeLine)
        {
            string upper = safeLine.ToUpperInvariant();
            if (upper.Contains("JESTER"))
            {
                return $"<color=#FF66CC>• [JESTER]</color> {safeLine}";
            }

            if (upper.Contains("ECLIPSE") || upper.Contains("BLACKOUT"))
            {
                return $"<color=#FFD24C>• [ECLIPSE]</color> {safeLine}";
            }

            if (upper.Contains("SWAP"))
            {
                return $"<color=#E066FF>• [SWAP]</color> {safeLine}";
            }

            if (upper.Contains("DEPUTY") || upper.Contains("PROMOT"))
            {
                return $"<color=#55B8FF>• [DEPUTY]</color> {safeLine}";
            }

            if (upper.Contains("JACKAL"))
            {
                return $"<color=#1CE8B5>• [JACKAL]</color> {safeLine}";
            }

            if (upper.Contains("REVIV") || upper.Contains("PHANTOM"))
            {
                return $"<color=#B48CFF>• [REVIVE]</color> {safeLine}";
            }

            if (upper.Contains("C4") || upper.Contains("EXPLOD") || upper.Contains("DEFUS"))
            {
                return $"<color=#FF7744>• [C4]</color> {safeLine}";
            }

            if (upper.Contains("TESTER"))
            {
                return $"<color=#4CE0FF>• [TESTER]</color> {safeLine}";
            }

            if (upper.Contains("CONFIRM") || upper.Contains("IDENTIF") || upper.Contains("CORPSE"))
            {
                return $"<color=#55B6FF>• [BODY]</color> {safeLine}";
            }

            return $"<color=#FF6666>• [KILL]</color> {safeLine}";
        }

        private static string FormatModeVoteCandidateLabel(string? rawCandidate)
        {
            string clean = TttTextSanitizer.SanitizeRichText(rawCandidate, 32);
            if (Enum.TryParse(clean, ignoreCase: true, out TttGameMode parsed))
            {
                return TttHudOverlay.FormatGameModeName(parsed);
            }

            return string.IsNullOrEmpty(clean) ? "Mode" : clean;
        }

        private static void OnOpenCorpseUiReceived(CorpseMetadata meta, bool isPublicConfirm, bool hasDna, float dnaRemainingSec)
        {
            if (!isPublicConfirm || meta == null || string.IsNullOrEmpty(meta.VictimName))
            {
                return;
            }

            ConfirmedRolesByName[meta.VictimName] = meta.VictimRole;
        }

        public static bool CanViewerSeeMissingInAction(TttRole viewerRole, bool viewerIsDead)
        {
            return viewerIsDead || viewerRole == TttRole.Traitor;
        }

        internal static PlayerLifeStatus MaskLifeStatus(PlayerLifeStatus rawStatus)
        {
            if (rawStatus == PlayerLifeStatus.MissingInAction && !CanViewerSeeMissingInAction(_localRole, _localIsDead))
            {
                return PlayerLifeStatus.Alive;
            }

            return rawStatus;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            WireEvents();
        }

        private void OnDestroy()
        {
            ReleasePostInputBlockIfNeeded();
            DestroyTex(ref _bgTex);
            DestroyTex(ref _cardTex);
            DestroyTex(ref _btnTex);
            DestroyTex(ref _btnHoverTex);
            DestroyTex(ref _btnActiveTex);
            DestroyTex(ref _goldBorderTex);
        }

        private static void DestroyTex(ref Texture2D? tex)
        {
            if (tex != null)
            {
                Destroy(tex);
                tex = null;
            }
        }

        private static bool IsOtherBlockingUiOpen()
        {
            if (Chat.instance != null && Chat.instance.HasFocus())
            {
                return true;
            }

            return Console.IsVisible() ||
                   Menu.IsVisible() ||
                   TextInput.IsVisible() ||
                   InventoryGui.IsVisible() ||
                   BuyMenuModal.IsOpen ||
                   CorpseInspectModal.IsOpen ||
                   ShopTransactionService.TttArsenalRuntime.IsDefuseModalOpen ||
                   TttHostMenuModal.IsOpen ||
                   TttQuickCalloutWheel.IsOpen;
        }

        private static void ReleasePostInputBlockIfNeeded()
        {
            IsPostSummaryInteractive = false;
            if (!_postInputBlocked)
            {
                return;
            }

            _postInputBlocked = false;
            GUIManager.BlockInput(false);

            if (ZNet.instance != null && !IsOtherBlockingUiOpen())
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void Update()
        {
            bool otherBlocking = IsOtherBlockingUiOpen();
            bool shouldBeInteractive = IsEnabled &&
                                       ZNet.instance != null &&
                                       _phase == RoundPhase.Post &&
                                       _summary != null &&
                                       !otherBlocking;

            IsPostSummaryInteractive = shouldBeInteractive;
            if (shouldBeInteractive)
            {
                if (!_postInputBlocked)
                {
                    _postInputBlocked = true;
                    GUIManager.BlockInput(true);
                }

                if (Cursor.lockState != CursorLockMode.None || !Cursor.visible)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
            }
            else
            {
                ReleasePostInputBlockIfNeeded();
            }

            if (!IsEnabled || ZNet.instance == null || _phase != RoundPhase.Post || _mapVoteState == null)
            {
                return;
            }

            if (otherBlocking)
            {
                return;
            }

            string[]? candidates = _mapVoteState.CandidateArenas;
            if (candidates == null || candidates.Length == 0)
            {
                return;
            }

            int maxKeys = Math.Min(VoteHotkeys.Length, candidates.Length);
            for (int i = 0; i < maxKeys; i++)
            {
                if (Input.GetKeyDown(VoteHotkeys[i]))
                {
                    CastVote(i);
                    break;
                }
            }
        }

        private static void CastVote(int index)
        {
            _localVotedArenaIndex = index;
            RebuildMapVoteButtonLabels();
            UnicastRpcBus.SendCastMapVote(index);
        }

        private static void CastModeVote(int index)
        {
            _localVotedModeIndex = index;
            RebuildModeVoteButtonLabels(_summary);
            UnicastRpcBus.SendModeVoteToServer(index);
        }

        private static Texture2D MakeTex(Color c)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, c);
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeBorderedTex(Color fill, Color border)
        {
            var tex = new Texture2D(3, 3, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            for (int y = 0; y < 3; y++)
            {
                for (int x = 0; x < 3; x++)
                {
                    tex.SetPixel(x, y, (x == 1 && y == 1) ? fill : border);
                }
            }
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }

        private void EnsureStyles()
        {
            if (_panelStyle != null)
            {
                return;
            }

            // Weathered Valheim Dark Oak + Hammered Gold + Parchment palette
            Color primaryOak = new Color(0.129f, 0.086f, 0.055f, 0.96f);     // #21160E
            Color secondaryOak = new Color(0.169f, 0.114f, 0.075f, 0.94f);   // #2B1D13
            Color hoverOak = new Color(0.231f, 0.157f, 0.102f, 0.96f);       // #3B281A
            Color activeOak = new Color(0.290f, 0.200f, 0.114f, 0.98f);      // #4A331D
            Color goldBorder = new Color(0.784f, 0.608f, 0.235f, 0.92f);     // #C89B3C
            Color goldSubtle = new Color(0.784f, 0.608f, 0.235f, 0.48f);     // #C89B3C soft
            Color goldBright = new Color(1.0f, 0.851f, 0.490f, 1f);          // #FFD97D
            Color parchment = new Color(0.949f, 0.894f, 0.776f, 1f);         // #F2E4C6
            Color mutedParchment = new Color(0.784f, 0.714f, 0.588f, 1f);    // #C8B696

            _bgTex = MakeTex(primaryOak);
            _goldBorderTex = MakeTex(goldBorder);
            _cardTex = MakeBorderedTex(secondaryOak, goldSubtle);
            _btnTex = MakeBorderedTex(secondaryOak, goldSubtle);
            _btnHoverTex = MakeBorderedTex(hoverOak, goldBorder);
            _btnActiveTex = MakeBorderedTex(activeOak, goldBright);

            _panelStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _bgTex },
                padding = new RectOffset(16, 16, 14, 14)
            };

            _cardStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _cardTex },
                border = new RectOffset(1, 1, 1, 1),
                padding = new RectOffset(10, 10, 8, 8)
            };

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = goldBright }
            };

            _subHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = mutedParchment }
            };

            _colHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { textColor = goldBright }
            };

            _rowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                richText = true,
                normal = { textColor = parchment }
            };

            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnTex, textColor = parchment },
                hover = { background = _btnHoverTex, textColor = goldBright }
            };

            _activeButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnActiveTex, textColor = goldBright },
                hover = { background = _btnActiveTex, textColor = goldBright }
            };
        }

        private void DrawHammeredGoldFrame(Rect rect, float thickness)
        {
            if (_goldBorderTex == null)
            {
                return;
            }

            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, thickness), _goldBorderTex);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), _goldBorderTex);
            GUI.DrawTexture(new Rect(rect.x, rect.y, thickness, rect.height), _goldBorderTex);
            GUI.DrawTexture(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), _goldBorderTex);
        }

        private void DrawGoldDivider(float alpha = 0.50f)
        {
            if (_goldBorderTex == null)
            {
                return;
            }

            Rect r = GUILayoutUtility.GetRect(1f, 1.5f, GUILayout.ExpandWidth(true));
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTexture(r, _goldBorderTex);
            GUI.color = prev;
        }

        private void OnGUI()
        {
            if (GUIManager.IsHeadless() || !IsOpen)
            {
                return;
            }

            EnsureStyles();

            Matrix4x4 prevMatrix = TttUiScale.BeginGuiScale(out float virtualWidth, out float virtualHeight, out _);
            try
            {
                float width = Mathf.Min(820f, virtualWidth - 60f);
                float height = Mathf.Min(620f, virtualHeight - 60f);
                float x = (virtualWidth - width) * 0.5f;
                float y = (virtualHeight - height) * 0.5f;
                Rect panelRect = new Rect(x, y, width, height);

                GUILayout.BeginArea(panelRect, _panelStyle);
                try
                {
                    if (_phase == RoundPhase.Post && _summary != null)
                    {
                        RenderPostSummary(_summary);
                    }
                    else
                    {
                        RenderLiveScoreboard();
                    }
                }
                finally
                {
                    GUILayout.EndArea();
                }

                DrawHammeredGoldFrame(panelRect, 2f);
            }
            finally
            {
                TttUiScale.EndGuiScale(prevMatrix);
            }
        }

        private void RenderLiveScoreboard()
        {
            if (_lastLiveHeaderPhase != _phase || string.IsNullOrEmpty(_cachedLiveHeaderLine))
            {
                _lastLiveHeaderPhase = _phase;
                _cachedLiveHeaderLine = $"<color=#F2E4C6><b>ValheimTTT Scoreboard</b></color>   —   <color=#FFD97D>{_phase}</color>";
            }

            GUILayout.BeginHorizontal();
            GUILayout.Space(150f);
            GUILayout.Label(_cachedLiveHeaderLine, _headerStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(GetCachedHostSetupButtonLabel(), _buttonStyle, GUILayout.Width(150f), GUILayout.Height(28f)))
            {
                TttHostMenuModal.Open(0);
            }
            GUILayout.EndHorizontal();

            RoundStatePacket state = TttHudOverlay.CurrentRoundState;
            string preset = TttEffectiveConfig.Current.PresetLabel ?? "Classic";
            if (_lastLiveMetaMode != state.ActiveMode ||
                _lastLiveMetaMutators != state.ActiveMutators ||
                !string.Equals(_lastLiveMetaPreset, preset, StringComparison.Ordinal))
            {
                _lastLiveMetaMode = state.ActiveMode;
                _lastLiveMetaMutators = state.ActiveMutators;
                _lastLiveMetaPreset = preset;
                _cachedLiveMetaLine = TttHudOverlay.BuildModeMutatorPresetPill(state.ActiveMode, state.ActiveMutators, preset);
            }
            GUILayout.Label(_cachedLiveMetaLine, _subHeaderStyle);
            GUILayout.Space(4f);
            DrawGoldDivider();
            GUILayout.Space(4f);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Player", _colHeaderStyle, GUILayout.Width(280f));
            GUILayout.Label("Status", _colHeaderStyle, GUILayout.Width(130f));
            GUILayout.Label("Role", _colHeaderStyle, GUILayout.Width(150f));
            GUILayout.Label("Karma", _colHeaderStyle, GUILayout.Width(90f));
            GUILayout.EndHorizontal();

            IReadOnlyList<ScoreboardPlayerView> rows = BuildDisplayRows();
            bool useExplicitCaches = ReferenceEquals(rows, ExplicitRows) &&
                                     ExplicitSafeNames.Count == rows.Count &&
                                     ExplicitKarmaLabels.Count == rows.Count;
            for (int i = 0; i < rows.Count; i++)
            {
                ScoreboardPlayerView row = rows[i];
                PlayerLifeStatus visibleStatus = MaskLifeStatus(row.Status);

                string statusLabel = visibleStatus switch
                {
                    PlayerLifeStatus.Alive => "<color=#4CFF4C>Alive</color>",
                    PlayerLifeStatus.MissingInAction => "<color=#FFD24C>MIA</color>",
                    PlayerLifeStatus.ConfirmedDead => "<color=#FF4C4C>Dead</color>",
                    _ => "Alive"
                };

                string roleLabel = FormatVisibleRole(row);
                string safeName = useExplicitCaches ? ExplicitSafeNames[i] : GetSanitizedNameCached(row.Name);
                string karmaLabel = useExplicitCaches ? ExplicitKarmaLabels[i] : GetCachedKarmaLabel(row.Karma);

                GUILayout.BeginHorizontal();
                GUILayout.Label(safeName, _rowStyle, GUILayout.Width(280f));
                GUILayout.Label(statusLabel, _rowStyle, GUILayout.Width(130f));
                GUILayout.Label(roleLabel, _rowStyle, GUILayout.Width(150f));
                GUILayout.Label(karmaLabel, _rowStyle, GUILayout.Width(90f));
                GUILayout.EndHorizontal();
            }
        }

        private void RenderPostSummary(RoundSummaryData summary)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Space(150f);
            GUILayout.Label(_cachedSummaryHeader, _headerStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(GetCachedHostSetupButtonLabel(), _buttonStyle, GUILayout.Width(150f), GUILayout.Height(28f)))
            {
                TttHostMenuModal.Open(0);
            }
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(_cachedSummaryMetaLine))
            {
                GUILayout.Label(_cachedSummaryMetaLine, _subHeaderStyle);
            }
            GUILayout.Space(4f);
            DrawGoldDivider();
            GUILayout.Space(4f);

            _postScrollPos = GUILayout.BeginScrollView(_postScrollPos, GUILayout.ExpandHeight(true));

            // Player roster table with fixed GUILayout.Width columns
            GUILayout.BeginHorizontal();
            GUILayout.Label("Player", _colHeaderStyle, GUILayout.Width(240f));
            GUILayout.Label("Role", _colHeaderStyle, GUILayout.Width(120f));
            GUILayout.Label("Survived", _colHeaderStyle, GUILayout.Width(90f));
            GUILayout.Label("Kills", _colHeaderStyle, GUILayout.Width(70f));
            GUILayout.Label("Karma", _colHeaderStyle, GUILayout.Width(150f));
            GUILayout.EndHorizontal();

            for (int i = 0; i < _cachedSummaryRows.Count; i++)
            {
                var p = _cachedSummaryRows[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(p.SafeName, _rowStyle, GUILayout.Width(240f));
                GUILayout.Label(p.RoleStr, _rowStyle, GUILayout.Width(120f));
                GUILayout.Label(p.SurvivedStr, _rowStyle, GUILayout.Width(90f));
                GUILayout.Label(p.KillsStr, _rowStyle, GUILayout.Width(70f));
                GUILayout.Label(p.KarmaStr, _rowStyle, GUILayout.Width(150f));
                GUILayout.EndHorizontal();
            }

            // Accolade Award Cards
            if (_cachedAccolades.Count > 0)
            {
                GUILayout.Space(10f);
                GUILayout.Label("<b>Round Accolades:</b>", _colHeaderStyle);
                GUILayout.BeginHorizontal();
                for (int i = 0; i < _cachedAccolades.Count; i++)
                {
                    var acc = _cachedAccolades[i];
                    GUILayout.BeginVertical(_cardStyle, GUILayout.ExpandWidth(true));
                    GUILayout.Label(acc.Title, _rowStyle);
                    GUILayout.Label(acc.Winner, _rowStyle);
                    if (!string.IsNullOrEmpty(acc.Detail))
                    {
                        GUILayout.Label(acc.Detail, _rowStyle);
                    }
                    GUILayout.EndVertical();
                }
                GUILayout.EndHorizontal();
            }

            // Scrollable Post-Round Chronological Event Timeline
            GUILayout.Space(10f);
            GUILayout.Label("<b>Post-Round Chronological Event Timeline:</b>", _colHeaderStyle);
            _timelineScrollPos = GUILayout.BeginScrollView(_timelineScrollPos, GUILayout.Height(130f));
            if (_cachedTimelineLines.Count > 0)
            {
                for (int i = 0; i < _cachedTimelineLines.Count; i++)
                {
                    GUILayout.Label(_cachedTimelineLines[i], _rowStyle);
                }
            }
            else
            {
                GUILayout.Label("<color=#C8B696>• No major round events recorded.</color>", _rowStyle);
            }
            GUILayout.EndScrollView();

            // Next Arena Map Vote & Next Game Mode Vote Side-by-Side
            bool hasMapVote = _mapVoteState != null && _cachedVoteArenas.Length > 0;
            bool hasModeVote = TttEffectiveConfig.Current.EnableModeVote &&
                               summary.ModeVoteCandidates != null &&
                               summary.ModeVoteCandidates.Count > 0 &&
                               _cachedModeVoteLabels.Length > 0;

            if (hasMapVote || hasModeVote)
            {
                GUILayout.Space(10f);
                GUILayout.BeginHorizontal();

                if (hasMapVote)
                {
                    GUILayout.BeginVertical(_cardStyle, GUILayout.ExpandWidth(true));
                    GUILayout.Label(_cachedVoteHeader, _colHeaderStyle);
                    int perRow = hasModeVote ? 2 : 4;
                    for (int rowStart = 0; rowStart < _cachedMapVoteButtonLabels.Length; rowStart += perRow)
                    {
                        GUILayout.BeginHorizontal();
                        int rowEnd = Math.Min(rowStart + perRow, _cachedMapVoteButtonLabels.Length);
                        for (int i = rowStart; i < rowEnd; i++)
                        {
                            GUIStyle? voteBtnStyle = _localVotedArenaIndex == i ? _activeButtonStyle : _buttonStyle;
                            if (GUILayout.Button(_cachedMapVoteButtonLabels[i], voteBtnStyle, GUILayout.Height(30f)))
                            {
                                CastVote(i);
                            }
                        }
                        GUILayout.EndHorizontal();
                    }
                    GUILayout.EndVertical();
                }

                if (hasModeVote)
                {
                    GUILayout.BeginVertical(_cardStyle, GUILayout.ExpandWidth(true));
                    GUILayout.Label("<b>Vote Next Game Mode:</b>", _colHeaderStyle);
                    int perRow = hasMapVote ? 2 : 4;
                    for (int rowStart = 0; rowStart < _cachedModeVoteButtonLabels.Length; rowStart += perRow)
                    {
                        GUILayout.BeginHorizontal();
                        int rowEnd = Math.Min(rowStart + perRow, _cachedModeVoteButtonLabels.Length);
                        for (int i = rowStart; i < rowEnd; i++)
                        {
                            GUIStyle? modeBtnStyle = _localVotedModeIndex == i ? _activeButtonStyle : _buttonStyle;
                            if (GUILayout.Button(_cachedModeVoteButtonLabels[i], modeBtnStyle, GUILayout.Height(30f)))
                            {
                                CastModeVote(i);
                            }
                        }
                        GUILayout.EndHorizontal();
                    }
                    GUILayout.EndVertical();
                }

                GUILayout.EndHorizontal();
            }
            else if (!string.IsNullOrEmpty(_cachedNextArenaLine))
            {
                GUILayout.Space(8f);
                GUILayout.Label(_cachedNextArenaLine, _rowStyle);
            }

            GUILayout.EndScrollView();
        }

        private IReadOnlyList<ScoreboardPlayerView> BuildDisplayRows()
        {
            if (ExplicitRows.Count > 0)
            {
                return ExplicitRows;
            }

            _displayRowsScratch.Clear();
            ZNet? net = ZNet.instance;
            if (net == null)
            {
                return _displayRowsScratch;
            }

            var players = net.m_players;
            for (int i = 0; i < players.Count; i++)
            {
                ZNet.PlayerInfo info = players[i];
                ulong steamId = 0UL;
                if (info.m_userInfo.m_id.IsValid && !info.m_userInfo.m_id.TryParseAsUInt64(out steamId))
                {
                    SteamIdResolver.TryParseSteamId64(info.m_userInfo.m_id.ToString(), out steamId);
                }

                PlayerLifeStatus status = PlayerLifeStatus.Alive;
                TttRole revealed = TttRole.None;
                if (ConfirmedRolesByName.TryGetValue(info.m_name, out TttRole confirmedRole))
                {
                    status = PlayerLifeStatus.ConfirmedDead;
                    revealed = confirmedRole;
                }
                else if (KnownDetectives.Contains(steamId))
                {
                    revealed = TttRole.Detective;
                }
                else if (_localRole == TttRole.Traitor && FellowTraitors.Contains(steamId))
                {
                    revealed = TttRole.Traitor;
                }

                _displayRowsScratch.Add(new ScoreboardPlayerView
                {
                    SteamId = steamId,
                    Name = info.m_name,
                    Status = status,
                    RevealedRole = revealed,
                    Karma = TttEffectiveConfig.Current.StartingKarma,
                    IsDetective = KnownDetectives.Contains(steamId)
                });
            }

            return _displayRowsScratch;
        }

        private static string FormatVisibleRole(ScoreboardPlayerView row)
        {
            if (row.IsDetective || row.RevealedRole == TttRole.Detective)
            {
                return "<color=#3B9EFF>Detective</color>";
            }

            if (row.RevealedRole == TttRole.Traitor &&
                (row.Status == PlayerLifeStatus.ConfirmedDead || _localRole == TttRole.Traitor || _phase == RoundPhase.Post))
            {
                return "<color=#FF3333>Traitor</color>";
            }

            if (row.RevealedRole == TttRole.Infected &&
                (row.Status == PlayerLifeStatus.ConfirmedDead || _localRole == TttRole.Infected || _phase == RoundPhase.Post))
            {
                return "<color=#55FF66>Infected</color>";
            }

            if (row.RevealedRole == TttRole.Hunter &&
                (row.Status == PlayerLifeStatus.ConfirmedDead || _localRole == TttRole.Hunter || _localIsDead || _phase == RoundPhase.Post))
            {
                return "<color=#CC66FF>Hunter</color>";
            }

            if (row.RevealedRole == TttRole.Jackal &&
                (row.Status == PlayerLifeStatus.ConfirmedDead || _localRole == TttRole.Jackal || _localIsDead || _phase == RoundPhase.Post))
            {
                return "<color=#1CE8B5>Jackal</color>";
            }

            if ((row.Status == PlayerLifeStatus.ConfirmedDead || _localIsDead || _phase == RoundPhase.Post) &&
                row.RevealedRole != TttRole.None)
            {
                return FormatRoleColor(row.RevealedRole);
            }

            return "<color=#C8B696>Unknown</color>";
        }

        private static string FormatRoleColor(TttRole role)
        {
            return role switch
            {
                TttRole.Traitor => "<color=#FF3333>Traitor</color>",
                TttRole.Detective => "<color=#3B9EFF>Detective</color>",
                TttRole.Innocent => "<color=#4CFF4C>Innocent</color>",
                TttRole.Jester => "<color=#FF66CC>Jester</color>",
                TttRole.Glitch => "<color=#FFA64D>Glitch</color>",
                TttRole.Phantom => "<color=#9B7BFF>Phantom</color>",
                TttRole.Infected => "<color=#55FF66>Infected</color>",
                TttRole.Hunter => "<color=#CC66FF>Hunter</color>",
                TttRole.Swapper => "<color=#E066FF>Swapper</color>",
                TttRole.Deputy => "<color=#55B8FF>Deputy</color>",
                TttRole.Jackal => "<color=#1CE8B5>Jackal</color>",
                TttRole.Medium => "<color=#8A7CFF>Medium</color>",
                _ => "None"
            };
        }
    }
}
