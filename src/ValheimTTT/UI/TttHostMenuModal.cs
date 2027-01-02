using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;
using ValheimTTT.Server;

namespace ValheimTTT.UI
{
    /// <summary>
    /// Zero-console Host & Match Setup Wizard + Role Guide modal.
    /// Toggled with HostMenuKeyCode (default F6) in ANY loaded world — including dormant survival worlds —
    /// and HelpKeyCode (default F1) during active TTT sessions to open the Role Guide directly.
    /// </summary>
    public sealed class TttHostMenuModal : MonoBehaviour
    {
        private readonly struct RoleCardInfo
        {
            public readonly string Title;
            public readonly string HexColor;
            public readonly string ScopeTag;
            public readonly string WinCondition;
            public readonly string SpecialTwist;

            public RoleCardInfo(string title, string hexColor, string scopeTag, string winCondition, string specialTwist)
            {
                Title = title;
                HexColor = hexColor;
                ScopeTag = scopeTag;
                WinCondition = winCondition;
                SpecialTwist = specialTwist;
            }
        }

        private readonly struct ArenaButtonEntry
        {
            public readonly string ArenaId;
            public readonly string Label;
            public readonly string ActiveLabel;

            public ArenaButtonEntry(string arenaId, string label)
            {
                ArenaId = arenaId;
                Label = label;
                ActiveLabel = "★ " + label;
            }
        }

        private static readonly (string Name, string ActiveLabel)[] PresetOptions =
        {
            ("Classic", "★ Classic"),
            ("CasualParty", "★ CasualParty"),
            ("CompetitiveHardcore", "★ CompetitiveHardcore"),
            ("Chaos", "★ Chaos")
        };

        private static readonly Dictionary<string, string> PresetSummaries =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Classic"] = "<color=#EADBC0>Balanced Garry's Mod TTT defaults: Haste enabled, 1.0x damage, 2.0x headshots, Karma scaling active.</color>",
                ["CasualParty"] = "<color=#EADBC0>Relaxed friend-group rules: extra roles at 5+, free Detective armor, post-round PvP, prep all-talk, no Karma penalty.</color>",
                ["CompetitiveHardcore"] = "<color=#EADBC0>High-lethality competitive TTT: Detective-only corpse confirm, tighter Haste, 1.15x dmg / 2.25x HS, Karma auto-kick.</color>",
                ["Chaos"] = "<color=#EADBC0>Wild party rounds: frequent Chaos mutators, extra roles, faster pace, and amplified sandbox mayhem.</color>"
            };

        private const string CustomPresetSummary =
            "<color=#EADBC0>Custom server ruleset configured via Live Balance Studio, /ttt config, or BepInEx config file.</color>";

        private static readonly (TttGameMode Mode, string CommandArg, string Label, string ActiveLabel)[] GameModeOptions =
        {
            (TttGameMode.ClassicTtt, "ClassicTtt", "Classic TTT", "★ Classic TTT"),
            (TttGameMode.Infection, "Infection", "Infection", "★ Infection"),
            (TttGameMode.Murder, "Murder", "Murder", "★ Murder"),
            (TttGameMode.Hunter, "Hunter", "Hunter", "★ Hunter"),
            (TttGameMode.Duel, "Duel", "Duel", "★ Duel"),
            (TttGameMode.JackalHunt, "JackalHunt", "Jackal Hunt", "★ Jackal Hunt")
        };

        private static readonly (RoundMutator Mutator, string CommandArg, string Label, string ActiveLabel)[] MutatorOptions =
        {
            (RoundMutator.GoldenCrossbowsOnly, "GoldenCrossbowsOnly", "Golden Crossbows", "★ Golden Crossbows"),
            (RoundMutator.LowGravityValkyrieLeap, "LowGravityValkyrieLeap", "Valkyrie Leap", "★ Valkyrie Leap"),
            (RoundMutator.NiflheimDenseMist, "NiflheimDenseMist", "Dense Mist", "★ Dense Mist"),
            (RoundMutator.DoubleTraitorsParanoia, "DoubleTraitorsParanoia", "Double Traitors", "★ Double Traitors"),
            (RoundMutator.SpeedHaste, "SpeedHaste", "Speed Haste", "★ Speed Haste"),
            (RoundMutator.AshlandsCinderStorm, "AshlandsCinderStorm", "Cinder Storm", "★ Cinder Storm"),
            (RoundMutator.ForsakenEikthyrRush, "ForsakenEikthyrRush", "Eikthyr Rush", "★ Eikthyr Rush"),
            (RoundMutator.DraugrValkyriePact, "DraugrValkyriePact", "Valkyrie Pact", "★ Valkyrie Pact")
        };

        private static readonly (string Mode, string Label, string ActiveLabel)[] PlacementModeOptions =
        {
            (TttGroundedSiteLocator.PlacementModeGrounded, "Grounded", "★ Grounded"),
            (TttGroundedSiteLocator.PlacementModeOpenWorld, "OpenWorld", "★ OpenWorld"),
            (TttGroundedSiteLocator.PlacementModeSkyPlatform, "SkyPlatform", "★ SkyPlatform")
        };

        private static readonly Dictionary<string, string> BuiltInArenaDisplayNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["FjordKeep"] = "Fjord Keep",
                ["MeadhallVillage"] = "Meadhall Village",
                ["DvergrExcavation"] = "Dvergr Excavation",
                ["DrakkarSkyFleet"] = "Drakkar Sky Fleet",
                ["AshlandsCitadel"] = "Ashlands Citadel",
                ["MistlandsSanctum"] = "Mistlands Sanctum",
                ["DeepNorthBastion"] = "Deep North Bastion",
                ["SunkenCatacombs"] = "Sunken Catacombs",
                ["OpenWorldHere"] = "Open World (Here)",
                ["OpenWorldRealVillage"] = "Real Valheim Village",
                ["OpenWorldMeadowsVillage"] = "Open World: Meadows Village",
                ["OpenWorldForestOutpost"] = "Open World: Forest Outpost"
            };

        private static readonly RoleCardInfo[] RoleGuideCards =
        {
            new RoleCardInfo(
                "Innocent",
                "#4CFF4C",
                "Classic TTT",
                "Survive until time expires or eliminate every Traitor.",
                "Use the Dvergr Tester, inspect corpses [E], and watch for shady behavior — avoid RDM to protect Karma."),
            new RoleCardInfo(
                "Traitor",
                "#FF3333",
                "Classic TTT",
                "Eliminate all Innocents & Detectives before time runs out.",
                "Buy covert gear & Fenrir Eclipse Blackout sabotage [Shop], trigger red [T] traps, covert-search corpses [LeftAlt+E], and use Traitor Radio."),
            new RoleCardInfo(
                "Detective",
                "#3B9EFF",
                "Classic TTT",
                "Lead the Innocents and expose every Traitor.",
                "Visible blue Odin halo, free DNA Scanner on corpses to track killers, and access to Detective Shop tools."),
            new RoleCardInfo(
                "Jester",
                "#FF66CC",
                "Extra Role (Solo)",
                "Trick an Innocent/Detective into killing you to win solo immediately!",
                "You deal 0 damage and look suspicious — bait trigger-happy players without getting killed by Traitors."),
            new RoleCardInfo(
                "Glitch",
                "#FFA64D",
                "Extra Role (Innocent)",
                "Win with the Innocents by sabotaging Traitor trust from inside.",
                "Traitors see you with a fake [T] tag! Seed paranoia so Traitors hesitate or turn on each other."),
            new RoleCardInfo(
                "Phantom",
                "#9B7BFF",
                "Extra Role (Innocent)",
                "Win with the Innocents — even after death.",
                "Your killer emits black phantom smoke; if they die before your corpse is burned, you REVIVE at 50 HP!"),
            new RoleCardInfo(
                "Swapper",
                "#E066FF",
                "Extra Role (Solo)",
                "Get killed by another player to steal their role & life and win with their team!",
                "Deals 0 damage. If killed by another player, you steal their role and life while the killer falls in your place!"),
            new RoleCardInfo(
                "Deputy",
                "#55B8FF",
                "Extra Role (Innocent)",
                "Win with the Innocents and take command if the Detective falls.",
                "Innocent-team backup. Automatically promoted to Detective (+1 credit & DNA Scanner) if the Detective falls."),
            new RoleCardInfo(
                "Jackal",
                "#1CE8B5",
                "Solo 3rd Faction",
                "Eliminate ALL Traitors and Innocents to claim a solo victory!",
                "Solo 3rd faction! Starts with 1 credit and a curated 8-item stealth shop (Body Armor, Radar, Teleporter, Assassin Dagger, Silenced Bow, Flare Gun, Disguiser, Odin's Raven Horn)."),
            new RoleCardInfo(
                "Medium",
                "#8A7CFF",
                "Extra Role (Innocent)",
                "Win with the Innocents by channeling clues from the fallen.",
                "Innocent-team seer. Senses unconfirmed corpses within 22m every 10s as Spirit Echoes and sees how many living witnesses were near the victim at death."),
            new RoleCardInfo(
                "Infected",
                "#55FF66",
                "Draugr Outbreak",
                "Claw and infect all Survivors before the timer runs out.",
                "Melee-only Draugr Claws, green miasma aura, Hive Radio, and slain Survivors reanimate onto your hive."),
            new RoleCardInfo(
                "Murderer",
                "#FF4444",
                "Murder Mode",
                "Secretly eliminate every Bystander and the Lawbringer.",
                "Wield a lethal concealed Murder Knife while blending into the crowd — watch for players collecting 5 Rune Shards."),
            new RoleCardInfo(
                "Lawbringer",
                "#3B9EFF",
                "Murder Mode",
                "Identify and execute the hidden Murderer before everyone falls.",
                "Starts armed with a 1-shot Crossbow; shooting an innocent Bystander triggers a severe blind penalty!"),
            new RoleCardInfo(
                "Hunter",
                "#CC66FF",
                "Niflheim Hunter",
                "Stalk and eliminate every Viking Survivor in the arena.",
                "Toggle Shadow Cloak [Disguiser key] to become nearly invisible beyond 4m while hunting Survivors.")
        };

        private const string HeaderTitleActive = "<color=#FFE082><b>ValheimTTT Control Center</b></color>   <color=#55E86A>● TTT ACTIVE</color>";
        private const string HeaderTitleDormant = "<color=#FFE082><b>ValheimTTT Control Center</b></color>   <color=#E8A44A>○ DORMANT (SURVIVAL)</color>";

        private static TttHostMenuModal? _instance;
        private static bool _isOpen;
        private static bool _inputBlocked;
        private static int _activeTab;
        private static string _lastFeedback = string.Empty;
        private static bool _lastFeedbackSuccess = true;
        private static float _lastFeedbackUntil;

        // Cached dynamic lists (refreshed on Open and on explicit Refresh/Save/Reset)
        private static readonly List<ArenaButtonEntry> _cachedArenas = new List<ArenaButtonEntry>(16);
        private static readonly List<string> _cachedProfiles = new List<string>(16);
        private static string _cachedRemoteProfilesCsv = string.Empty;
        private static string _profileNameInput = "Custom";
        private static int _selectedProfileIndex = -1;

        // Zero-GC OnGUI display string caches
        private static string _cachedFeedbackRaw = string.Empty;
        private static bool _cachedFeedbackOk = true;
        private static string _cachedFeedbackLine = string.Empty;

        private static string _cachedWorldName = string.Empty;
        private static RoundPhase _cachedPhase = (RoundPhase)255;
        private static string _cachedActiveWorldLine = string.Empty;

        private static string _cachedPresetKey = string.Empty;
        private static string _cachedPresetHeader = string.Empty;

        private static TttGameMode _cachedMode = (TttGameMode)255;
        private static string _cachedModeHeader = string.Empty;

        private static RoundMutator _cachedMutator = (RoundMutator)ushort.MaxValue;
        private static string _cachedMutatorHeader = string.Empty;

        private static string _cachedArenaKey = string.Empty;
        private static string _cachedArenaHeader = string.Empty;
        private static string _lastRequestedPlacementMode = string.Empty;

        // Throttled (2.0s) live venue readiness telemetry cache (never scanned per-frame in OnGUI)
        private const float LiveVenueRefreshIntervalSeconds = 2.0f;
        private static float _nextLiveVenueRefreshTime;
        private static string _cachedLiveBiome = "Unknown";
        private static float _cachedLiveElevY;
        private static bool _cachedLiveWardClear = true;
        private static string _cachedLiveVillageName = string.Empty;
        private static float _cachedLiveVillageDistMeters = -1f;
        private static string _cachedLiveVenuePlacementMode = string.Empty;
        private static string _cachedLiveVenueRichLine = string.Empty;

        private static int _cachedEclipseDur = -1;
        private static int _cachedEclipseCd = -1;
        private static string _cachedSabotageFooter = string.Empty;

        private static int _cachedBotCount = -1;
        private static int _cachedMinPlayers = -1;
        private static string _cachedBotsHeader = string.Empty;
        private static string _cachedMinPlayersLabel = string.Empty;

        private static int _cachedPrepSec = -1;
        private static string _cachedPrepLabel = string.Empty;
        private static int _cachedRoundSec = -1;
        private static string _cachedRoundLabel = string.Empty;
        private static int _cachedTraitorRatioPct = -1;
        private static string _cachedTraitorRatioLabel = string.Empty;
        private static int _cachedTraitorCr = -1;
        private static string _cachedTraitorCrLabel = string.Empty;
        private static int _cachedDetectiveCr = -1;
        private static string _cachedDetectiveCrLabel = string.Empty;
        private static int _cachedDmgMultHundredths = -1;
        private static string _cachedDmgMultLabel = string.Empty;
        private static int _cachedHsMultHundredths = -1;
        private static string _cachedHsMultLabel = string.Empty;
        private static int _cachedArmorVal = -1;
        private static string _cachedArmorLabel = string.Empty;

        private static int _cachedProfileSelIdx = -2;
        private static int _cachedProfileSelCount = -1;
        private static string _cachedProfileSelName = string.Empty;
        private static string _cachedProfileSelLabel = string.Empty;

        private static string _cachedVoiceStatusRaw = string.Empty;
        private static int _cachedVoicePort = -1;
        private static string _cachedVoiceCalloutKey = string.Empty;
        private static string _cachedVoiceHeader = string.Empty;
        private static string _cachedVoiceHint = string.Empty;

        private static string _cachedRoleCardBuyKey = string.Empty;
        private static string _cachedRoleCardDisgKey = string.Empty;
        private static string[]? _cachedRoleCardTwists;

        private static string _cachedRitualsDragKey = string.Empty;
        private static string _cachedRitualsBagKey = string.Empty;
        private static string _cachedArenaRitualsText = string.Empty;

        private Vector2 _tab1Scroll;
        private Vector2 _tab2Scroll;

        private GUIStyle? _windowStyle;
        private GUIStyle? _sectionStyle;
        private GUIStyle? _cardStyle;
        private GUIStyle? _titleStyle;
        private GUIStyle? _sectionHeaderStyle;
        private GUIStyle? _bodyStyle;
        private GUIStyle? _smallStyle;
        private GUIStyle? _stepperValueStyle;
        private GUIStyle? _textFieldStyle;
        private GUIStyle? _tabButtonStyle;
        private GUIStyle? _tabActiveStyle;
        private GUIStyle? _buttonStyle;
        private GUIStyle? _disabledButtonStyle;
        private GUIStyle? _activeButtonStyle;
        private GUIStyle? _enableButtonStyle;
        private GUIStyle? _disableButtonStyle;
        private GUIStyle? _disableSmallButtonStyle;
        private Texture2D? _bgTex;
        private Texture2D? _sectionTex;
        private Texture2D? _cardTex;
        private Texture2D? _btnTex;
        private Texture2D? _btnHoverTex;
        private Texture2D? _btnDisabledTex;
        private Texture2D? _btnActiveTex;
        private Texture2D? _btnActiveHoverTex;
        private Texture2D? _btnEnableTex;
        private Texture2D? _btnEnableHoverTex;
        private Texture2D? _btnDisableTex;
        private Texture2D? _btnDisableHoverTex;
        private Texture2D? _goldBorderTex;

        private static class LayoutOptions
        {
            public static readonly GUILayoutOption[] ExpandHeightTrue = { GUILayout.ExpandHeight(true) };
            public static readonly GUILayoutOption[] Height26 = { GUILayout.Height(26f) };
            public static readonly GUILayoutOption[] Height28 = { GUILayout.Height(28f) };
            public static readonly GUILayoutOption[] Height30 = { GUILayout.Height(30f) };
            public static readonly GUILayoutOption[] Height32 = { GUILayout.Height(32f) };
            public static readonly GUILayoutOption[] Width84 = { GUILayout.Width(84f) };
            public static readonly GUILayoutOption[] Width108 = { GUILayout.Width(108f) };
            public static readonly GUILayoutOption[] Width420 = { GUILayout.Width(420f) };
            public static readonly GUILayoutOption[] Width100Height28 = { GUILayout.Width(100f), GUILayout.Height(28f) };
            public static readonly GUILayoutOption[] Width260Height36 = { GUILayout.Height(36f), GUILayout.Width(260f) };
            public static readonly GUILayoutOption[] Width280Height36 = { GUILayout.Height(36f), GUILayout.Width(280f) };
            public static readonly GUILayoutOption[] Width170Height25 = { GUILayout.Width(170f), GUILayout.Height(25f) };
            public static readonly GUILayoutOption[] Width105Height25 = { GUILayout.Width(105f), GUILayout.Height(25f) };
            public static readonly GUILayoutOption[] Width118Height25 = { GUILayout.Width(118f), GUILayout.Height(25f) };
            public static readonly GUILayoutOption[] Width28Height25 = { GUILayout.Width(28f), GUILayout.Height(25f) };
            public static readonly GUILayoutOption[] Width210Height25 = { GUILayout.Width(210f), GUILayout.Height(25f) };
            public static readonly GUILayoutOption[] Width72Height25 = { GUILayout.Width(72f), GUILayout.Height(25f) };
            public static readonly GUILayoutOption[] Width124Height24 = { GUILayout.Width(124f), GUILayout.Height(24f) };
            public static readonly GUILayoutOption[] Width76Height26 = { GUILayout.Width(76f), GUILayout.Height(26f) };
            public static readonly GUILayoutOption[] Width145Height24 = { GUILayout.Width(145f), GUILayout.Height(24f) };
            public static readonly GUILayoutOption[] Width32Height30 = { GUILayout.Width(32f), GUILayout.Height(30f) };
            public static readonly GUILayoutOption[] Width28Height26 = { GUILayout.Width(28f), GUILayout.Height(26f) };
            public static readonly GUILayoutOption[] Width138Height26 = { GUILayout.Width(138f), GUILayout.Height(26f) };
        }

        public static bool IsOpen => _isOpen;
        public static int LastEscapeConsumedFrame { get; private set; } = -100;

        public static void EnsureCreated()
        {
            if (_instance != null)
            {
                return;
            }

            var go = new GameObject("ValheimTTT_HostMenuModal")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<TttHostMenuModal>();
        }

        internal static void Dispose()
        {
            Reset();
            if (_instance != null)
            {
                GameObject go = _instance.gameObject;
                _instance = null;
                if (go != null)
                {
                    Destroy(go);
                }
            }
        }

        public static void Toggle()
        {
            if (_isOpen)
            {
                Close();
            }
            else
            {
                Open(0);
            }
        }

        public static void Open(int initialTab = 0)
        {
            if (ZNet.instance == null || Player.m_localPlayer == null)
            {
                return;
            }

            EnsureCreated();

            if (BuyMenuModal.IsOpen)
            {
                BuyMenuModal.Close();
            }

            _activeTab = initialTab == 1 ? 1 : 0;
            _isOpen = true;
            RefreshArenaList();
            RefreshProfileList();
            RefreshLiveVenueReadinessSnapshot(force: true);

            if (!_inputBlocked)
            {
                _inputBlocked = true;
                GUIManager.BlockInput(true);
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public static void OpenRoleGuide()
        {
            Open(1);
        }

        public static void Close()
        {
            if (!_isOpen && !_inputBlocked)
            {
                return;
            }

            _isOpen = false;
            if (_inputBlocked)
            {
                _inputBlocked = false;
                GUIManager.BlockInput(false);
            }

            if (ZNet.instance != null && !IsOtherBlockingUiOpen())
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        public static void Reset()
        {
            Close();
            _activeTab = 0;
            _lastFeedback = string.Empty;
            _lastFeedbackUntil = 0f;
            _cachedArenas.Clear();
            _cachedProfiles.Clear();
            _cachedRemoteProfilesCsv = string.Empty;
            _selectedProfileIndex = -1;
            _profileNameInput = "Custom";
            _cachedFeedbackRaw = string.Empty;
            _cachedFeedbackLine = string.Empty;
            _cachedWorldName = string.Empty;
            _cachedPhase = (RoundPhase)255;
            _cachedPresetKey = string.Empty;
            _cachedMode = (TttGameMode)255;
            _cachedMutator = (RoundMutator)ushort.MaxValue;
            _cachedArenaKey = string.Empty;
            _lastRequestedPlacementMode = string.Empty;
            _nextLiveVenueRefreshTime = 0f;
            _cachedLiveBiome = "Unknown";
            _cachedLiveElevY = 0f;
            _cachedLiveWardClear = true;
            _cachedLiveVillageName = string.Empty;
            _cachedLiveVillageDistMeters = -1f;
            _cachedLiveVenuePlacementMode = string.Empty;
            _cachedLiveVenueRichLine = string.Empty;
            _cachedEclipseDur = -1;
            _cachedEclipseCd = -1;
            _cachedBotCount = -1;
            _cachedMinPlayers = -1;
            _cachedPrepSec = -1;
            _cachedRoundSec = -1;
            _cachedTraitorRatioPct = -1;
            _cachedTraitorCr = -1;
            _cachedDetectiveCr = -1;
            _cachedDmgMultHundredths = -1;
            _cachedHsMultHundredths = -1;
            _cachedArmorVal = -1;
            _cachedProfileSelIdx = -2;
            _cachedProfileSelCount = -1;
            _cachedProfileSelName = string.Empty;
            _cachedVoiceStatusRaw = string.Empty;
            _cachedVoicePort = -1;
            _cachedVoiceCalloutKey = string.Empty;
            _cachedVoiceHeader = string.Empty;
            _cachedVoiceHint = string.Empty;
            _cachedRoleCardBuyKey = string.Empty;
            _cachedRoleCardDisgKey = string.Empty;
            _cachedRoleCardTwists = null;
            _cachedRitualsDragKey = string.Empty;
            _cachedRitualsBagKey = string.Empty;
            _cachedArenaRitualsText = string.Empty;
        }

        private static void RefreshArenaList()
        {
            _cachedArenas.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                IReadOnlyList<string>? discovered = BlueprintArenaLoader.ListAvailableArenas();
                if (discovered != null)
                {
                    for (int i = 0; i < discovered.Count; i++)
                    {
                        string raw = discovered[i];
                        if (string.IsNullOrWhiteSpace(raw))
                        {
                            continue;
                        }

                        string arenaId = raw.Trim();
                        if (!seen.Add(arenaId))
                        {
                            continue;
                        }

                        string display = BuiltInArenaDisplayNames.TryGetValue(arenaId, out string? pretty)
                            ? pretty
                            : TttTextSanitizer.SanitizeRichText(arenaId, 28);
                        _cachedArenas.Add(new ArenaButtonEntry(arenaId, display));
                    }
                }
            }
            catch
            {
                // Fall back to built-in arena catalog if filesystem scan fails.
            }

            if (_cachedArenas.Count == 0)
            {
                for (int i = 0; i < BlueprintArenaLoader.BuiltInArenaNames.Length; i++)
                {
                    string arenaId = BlueprintArenaLoader.BuiltInArenaNames[i];
                    string display = BuiltInArenaDisplayNames.TryGetValue(arenaId, out string? pretty)
                        ? pretty
                        : arenaId;
                    _cachedArenas.Add(new ArenaButtonEntry(arenaId, display));
                }
            }
        }

        private static bool IsRemoteClientConnected()
        {
            return ZNet.instance != null && !ZNet.instance.IsServer();
        }

        private static void RefreshProfileList(string? preferredName = null)
        {
            string prevSelected = (_selectedProfileIndex >= 0 && _selectedProfileIndex < _cachedProfiles.Count)
                ? _cachedProfiles[_selectedProfileIndex]
                : string.Empty;
            string wantName = !string.IsNullOrWhiteSpace(preferredName) ? preferredName!.Trim() : prevSelected;

            _cachedProfiles.Clear();
            try
            {
                if (IsRemoteClientConnected())
                {
                    string remoteCsv = TttEffectiveConfig.Current.ServerProfileNamesCsv ?? string.Empty;
                    _cachedRemoteProfilesCsv = remoteCsv;
                    if (!string.IsNullOrWhiteSpace(remoteCsv))
                    {
                        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        string[] parts = remoteCsv.Split(',');
                        for (int i = 0; i < parts.Length; i++)
                        {
                            string p = parts[i].Trim();
                            if (!string.IsNullOrEmpty(p) && seen.Add(p))
                            {
                                _cachedProfiles.Add(p);
                            }
                        }
                    }
                }
                else
                {
                    _cachedRemoteProfilesCsv = string.Empty;
                    IReadOnlyList<string>? listed = TttProfileManager.ListProfiles();
                    if (listed != null)
                    {
                        for (int i = 0; i < listed.Count; i++)
                        {
                            string p = listed[i];
                            if (!string.IsNullOrWhiteSpace(p))
                            {
                                _cachedProfiles.Add(p.Trim());
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore disk/profile scan errors in restricted or headless environments.
            }

            if (_cachedProfiles.Count == 0)
            {
                _selectedProfileIndex = -1;
                return;
            }

            int found = -1;
            if (!string.IsNullOrEmpty(wantName))
            {
                for (int i = 0; i < _cachedProfiles.Count; i++)
                {
                    if (string.Equals(_cachedProfiles[i], wantName, StringComparison.OrdinalIgnoreCase))
                    {
                        found = i;
                        break;
                    }
                }
            }

            _selectedProfileIndex = found >= 0 ? found : 0;
        }

        private static string SanitizeProfileName(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            string trimmed = raw!.Trim();
            var sb = new StringBuilder(trimmed.Length);
            for (int i = 0; i < trimmed.Length && sb.Length < 32; i++)
            {
                char c = trimmed[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static string FormatMutatorFlagsArg(RoundMutator flags)
        {
            if (flags == RoundMutator.None)
            {
                return "None";
            }

            var parts = new List<string>(8);
            for (int i = 0; i < MutatorOptions.Length; i++)
            {
                var opt = MutatorOptions[i];
                if ((flags & opt.Mutator) != 0)
                {
                    parts.Add(opt.CommandArg);
                }
            }

            return parts.Count > 0 ? string.Join(",", parts) : "None";
        }

        private static void DispatchAdminCommandDirect(AdminCommandType cmd, string arg1, string arg2)
        {
            ZNet? znet = ZNet.instance;
            ZRoutedRpc? routedRpc = ZRoutedRpc.instance;
            if (znet == null || routedRpc == null)
            {
                SetLocalFeedback("Must be in an active world to run TTT commands.", success: false);
                return;
            }

            if (znet.IsServer())
            {
                long serverPeerId = routedRpc.GetServerPeerID();
                ulong localSteamId = SteamIdResolver.ResolveFromPeerId(serverPeerId);
                (bool ok, string msg) = TttAdminCommands.ExecuteServerAdminCommandCore(
                    RoundStateMachine.Instance,
                    localSteamId,
                    cmd,
                    arg1,
                    arg2);
                SetLocalFeedback(msg, ok);
                if (!string.IsNullOrWhiteSpace(msg))
                {
                    TttHudOverlay.NotifyToast(msg, 3.0f);
                }
                return;
            }

            Vector3 pos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
            float yaw = Player.m_localPlayer != null ? Player.m_localPlayer.transform.eulerAngles.y : 0f;
            UnicastRpcBus.SendAdminCommand(cmd, arg1, arg2, pos.x, pos.y, pos.z, yaw);
            SetLocalFeedback($"Sent {cmd} ({arg1}) to server.", success: true);
        }

        private static void SetLocalFeedback(string display, bool success)
        {
            _lastFeedback = TttTextSanitizer.SanitizeRichText(display, 140);
            _lastFeedbackSuccess = success;
            _lastFeedbackUntil = Time.unscaledTime + 6.0f;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
        }

        private void OnDestroy()
        {
            Close();
            DestroyTex(ref _bgTex);
            DestroyTex(ref _sectionTex);
            DestroyTex(ref _cardTex);
            DestroyTex(ref _btnTex);
            DestroyTex(ref _btnHoverTex);
            DestroyTex(ref _btnDisabledTex);
            DestroyTex(ref _btnActiveTex);
            DestroyTex(ref _btnActiveHoverTex);
            DestroyTex(ref _btnEnableTex);
            DestroyTex(ref _btnEnableHoverTex);
            DestroyTex(ref _btnDisableTex);
            DestroyTex(ref _btnDisableHoverTex);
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

        private static void RefreshLiveVenueReadinessSnapshot(bool force)
        {
            float now = Time.unscaledTime;
            if (!force && now < _nextLiveVenueRefreshTime)
            {
                return;
            }

            _nextLiveVenueRefreshTime = now + LiveVenueRefreshIntervalSeconds;

            Player? local = Player.m_localPlayer;
            if (local == null)
            {
                _cachedLiveBiome = "Unknown";
                _cachedLiveElevY = 0f;
                _cachedLiveWardClear = true;
                _cachedLiveVillageName = string.Empty;
                _cachedLiveVillageDistMeters = -1f;
                _cachedLiveVenuePlacementMode = string.Empty;
                return;
            }

            try
            {
                Vector3 pos = local.transform.position;
                _cachedLiveBiome = TttGroundedSiteLocator.SampleLivePlayerBiomeName(local);
                _cachedLiveElevY = pos.y;
                _cachedLiveWardClear = TttGroundedSiteLocator.IsPositionWardClearLive(
                    pos.x,
                    pos.z,
                    TttGroundedSiteLocator.RealVillagePrivateAreaExclusionRadiusMeters);

                if (TttGroundedSiteLocator.TryLocateRealWorldVillage(
                        out GroundedSiteResult villageSite,
                        out string matchedPrefab,
                        pos.x,
                        pos.z))
                {
                    float dx = villageSite.CenterX - pos.x;
                    float dz = villageSite.CenterZ - pos.z;
                    _cachedLiveVillageName = matchedPrefab;
                    _cachedLiveVillageDistMeters = Mathf.Sqrt(dx * dx + dz * dz);
                }
                else
                {
                    _cachedLiveVillageName = string.Empty;
                    _cachedLiveVillageDistMeters = -1f;
                }
            }
            catch
            {
                _cachedLiveVillageName = string.Empty;
                _cachedLiveVillageDistMeters = -1f;
            }

            _cachedLiveVenuePlacementMode = string.Empty;
        }

        private void Update()
        {
            if (ZNet.instance == null || Player.m_localPlayer == null)
            {
                if (_isOpen)
                {
                    Close();
                }

                return;
            }

            if (_isOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    LastEscapeConsumedFrame = Time.frameCount;
                    AnonymityHudPatches.MarkEscapeConsumed();
                    Close();
                    return;
                }

                if (Cursor.lockState != CursorLockMode.None || !Cursor.visible)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }

                if (_activeTab == 0)
                {
                    RefreshLiveVenueReadinessSnapshot(force: false);
                }
            }

            if (IsTextOrSystemUiBlockingHotkey())
            {
                return;
            }

            KeyCode hostKey = TttConfig.Instance?.HostMenuKeyCode ?? KeyCode.F6;
            if (Input.GetKeyDown(hostKey))
            {
                Toggle();
                return;
            }

            if (TttSessionGate.IsActiveSession)
            {
                KeyCode helpKey = TttConfig.Instance?.HelpKeyCode ?? KeyCode.F1;
                if (Input.GetKeyDown(helpKey))
                {
                    if (_isOpen && _activeTab == 1)
                    {
                        Close();
                    }
                    else
                    {
                        OpenRoleGuide();
                    }
                }
            }
        }

        private static bool IsTextOrSystemUiBlockingHotkey()
        {
            if (Chat.instance != null && Chat.instance.HasFocus())
            {
                return true;
            }

            return Console.IsVisible() ||
                   Menu.IsVisible() ||
                   TextInput.IsVisible() ||
                   Minimap.IsOpen();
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
                   Minimap.IsOpen() ||
                   InventoryGui.IsVisible() ||
                   BuyMenuModal.IsOpen ||
                   CorpseInspectModal.IsOpen ||
                   ShopTransactionService.TttArsenalRuntime.IsDefuseModalOpen ||
                   ScoreboardModal.IsPostSummaryInteractive ||
                   TttQuickCalloutWheel.IsOpen;
        }

        private static bool IsLocalHostOrAdmin()
        {
            ZNet? znet = ZNet.instance;
            if (znet == null)
            {
                return false;
            }

            if (znet.IsServer())
            {
                return true;
            }

            SyncedList? adminList = znet.m_adminList;
            if (adminList != null &&
                Player.m_localPlayer != null &&
                ReticleHealthBracketPatches.TryResolveSteamId(Player.m_localPlayer, out ulong sid) &&
                sid != 0UL)
            {
                string raw = sid.ToString(CultureInfo.InvariantCulture);
                if (adminList.Contains(raw) || adminList.Contains("Steam_" + raw))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RunChatCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                return;
            }

            string feedback = string.Empty;
            bool ok = TttAdminCommands.TryExecuteChatCommand(command, reply =>
            {
                if (!string.IsNullOrWhiteSpace(reply))
                {
                    feedback = reply;
                }
            });

            string display = string.IsNullOrWhiteSpace(feedback)
                ? (ok ? $"Executed: {command}" : $"Rejected: {command}")
                : feedback;

            _lastFeedback = TttTextSanitizer.SanitizeRichText(display, 140);
            _lastFeedbackSuccess = ok;
            _lastFeedbackUntil = Time.unscaledTime + 6.0f;

            if (!string.IsNullOrWhiteSpace(feedback))
            {
                TttHudOverlay.NotifyToast(feedback, 3.0f);
            }
        }

        private void EnsureStyles()
        {
            if (_windowStyle != null)
            {
                return;
            }

            // High-Contrast Obsidian-Oak UI Theme
            Color panelBg = TttObsidianOakTheme.PanelBackground;              // #0D0906 @ 98.5%
            Color cardWell = TttObsidianOakTheme.CardWellBackground;          // #16100B
            Color neutralBtn = TttObsidianOakTheme.NeutralButtonBackground;
            Color neutralHover = TttObsidianOakTheme.NeutralButtonHoverBackground;
            Color bronzeBorder = TttObsidianOakTheme.BronzeBorder;            // #A67C37
            Color outerGold = TttObsidianOakTheme.OuterGoldBorder;            // #FFE082
            Color primaryText = TttObsidianOakTheme.PrimaryText;              // #FFFDF7
            Color subtext = TttObsidianOakTheme.SubtextParchment;             // #EADBC0
            Color whiteText = TttObsidianOakTheme.PureWhiteText;              // #FFFFFF

            _bgTex = TttObsidianOakTheme.CreateSolidTexture(panelBg);
            _goldBorderTex = TttObsidianOakTheme.CreateSolidTexture(outerGold);
            _sectionTex = TttObsidianOakTheme.CreateBorderedTexture(cardWell, bronzeBorder);
            _cardTex = TttObsidianOakTheme.CreateBorderedTexture(cardWell, bronzeBorder);
            _btnTex = TttObsidianOakTheme.CreateBorderedTexture(neutralBtn, bronzeBorder);
            _btnHoverTex = TttObsidianOakTheme.CreateBorderedTexture(neutralHover, outerGold);
            _btnDisabledTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.DisabledDarkBackground,
                TttObsidianOakTheme.DisabledBorder);
            _btnActiveTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.AmberGoldButton,
                outerGold);
            _btnActiveHoverTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.AmberGoldButtonHover,
                outerGold);
            _btnEnableTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.PineEmeraldButton,
                outerGold);
            _btnEnableHoverTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.PineEmeraldButtonHover,
                outerGold);
            _btnDisableTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.BloodCrimsonButton,
                outerGold);
            _btnDisableHoverTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.BloodCrimsonButtonHover,
                outerGold);

            _windowStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _bgTex },
                padding = new RectOffset(18, 18, 14, 14)
            };

            _sectionStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _sectionTex },
                border = new RectOffset(1, 1, 1, 1),
                padding = new RectOffset(12, 12, 10, 10)
            };

            _cardStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _cardTex },
                border = new RectOffset(1, 1, 1, 1),
                padding = new RectOffset(10, 10, 8, 8)
            };

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { textColor = outerGold }
            };

            _sectionHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { textColor = outerGold }
            };

            _bodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                richText = true,
                wordWrap = true,
                normal = { textColor = primaryText }
            };

            _smallStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                richText = true,
                wordWrap = true,
                normal = { textColor = subtext }
            };

            _stepperValueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = primaryText }
            };

            _textFieldStyle = new GUIStyle(GUI.skin.textField)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _cardTex, textColor = primaryText },
                focused = { background = _btnHoverTex, textColor = outerGold }
            };

            _tabButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnTex, textColor = subtext },
                hover = { background = _btnHoverTex, textColor = whiteText }
            };

            _tabActiveStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnActiveTex, textColor = whiteText },
                hover = { background = _btnActiveHoverTex, textColor = whiteText }
            };

            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnTex, textColor = primaryText },
                hover = { background = _btnHoverTex, textColor = whiteText }
            };

            _disabledButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnDisabledTex, textColor = TttObsidianOakTheme.DisabledText },
                hover = { background = _btnDisabledTex, textColor = TttObsidianOakTheme.DisabledText }
            };

            _activeButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnActiveTex, textColor = whiteText },
                hover = { background = _btnActiveHoverTex, textColor = whiteText }
            };

            _enableButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnEnableTex, textColor = whiteText },
                hover = { background = _btnEnableHoverTex, textColor = whiteText }
            };

            _disableButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnDisableTex, textColor = whiteText },
                hover = { background = _btnDisableHoverTex, textColor = whiteText }
            };

            _disableSmallButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _btnDisableTex, textColor = whiteText },
                hover = { background = _btnDisableHoverTex, textColor = whiteText }
            };
        }

        private GUIStyle? ResolveInteractiveStyle(GUIStyle? enabledStyle, bool canInteract)
        {
            return canInteract ? enabledStyle : (_disabledButtonStyle ?? enabledStyle);
        }

        private void DrawHammeredGoldFrame(Rect rect, float thickness)
        {
            TttObsidianOakTheme.DrawBorderFrame(rect, thickness, _goldBorderTex);
        }

        private void OnGUI()
        {
            if (GUIManager.IsHeadless() || !_isOpen || ZNet.instance == null || Player.m_localPlayer == null)
            {
                return;
            }

            EnsureStyles();

            Matrix4x4 prevMatrix = TttUiScale.BeginGuiScale(out float virtualWidth, out float virtualHeight, out _);
            try
            {
                float width = Mathf.Min(920f, virtualWidth - 48f);
                float height = Mathf.Min(680f, virtualHeight - 48f);
                float x = (virtualWidth - width) * 0.5f;
                float y = (virtualHeight - height) * 0.5f;

                Rect windowRect = new Rect(x, y, width, height);
                GUILayout.BeginArea(windowRect, _windowStyle);
                try
                {
                    // Header bar
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(TttSessionGate.IsActiveSession ? HeaderTitleActive : HeaderTitleDormant, _titleStyle);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Close [Esc]", _buttonStyle, LayoutOptions.Width100Height28))
                    {
                        Close();
                    }
                    GUILayout.EndHorizontal();

                    GUILayout.Space(6f);

                    // Tab selector bar
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(
                            "Tab 1 — Host Setup & Live Balance Studio",
                            _activeTab == 0 ? _tabActiveStyle : _tabButtonStyle,
                            LayoutOptions.Height32))
                    {
                        _activeTab = 0;
                    }

                    if (GUILayout.Button(
                            "Tab 2 — Role Guide & Keybinds",
                            _activeTab == 1 ? _tabActiveStyle : _tabButtonStyle,
                            LayoutOptions.Height32))
                    {
                        _activeTab = 1;
                    }
                    GUILayout.EndHorizontal();

                    GUILayout.Space(8f);

                    if (!string.IsNullOrEmpty(_lastFeedback) && Time.unscaledTime <= _lastFeedbackUntil)
                    {
                        if (!string.Equals(_cachedFeedbackRaw, _lastFeedback, StringComparison.Ordinal) ||
                            _cachedFeedbackOk != _lastFeedbackSuccess)
                        {
                            _cachedFeedbackRaw = _lastFeedback;
                            _cachedFeedbackOk = _lastFeedbackSuccess;
                            string color = _lastFeedbackSuccess ? "#66FF88" : "#FF6655";
                            _cachedFeedbackLine = $"<color={color}><b>Status:</b> {_lastFeedback}</color>";
                        }

                        GUILayout.Label(_cachedFeedbackLine, _bodyStyle);
                        GUILayout.Space(4f);
                    }

                    if (_activeTab == 0)
                    {
                        RenderHostSetupTab();
                    }
                    else
                    {
                        RenderRoleGuideTab();
                    }
                }
                finally
                {
                    GUILayout.EndArea();
                }

                DrawHammeredGoldFrame(windowRect, 2f);
            }
            finally
            {
                TttUiScale.EndGuiScale(prevMatrix);
            }
        }

        private void RenderHostSetupTab()
        {
            TttConfigSnapshotPacket cfg = TttEffectiveConfig.Current;
            RoundStatePacket roundState = TttHudOverlay.CurrentRoundState;
            bool isAdmin = IsLocalHostOrAdmin();
            bool sessionActive = TttSessionGate.IsActiveSession;

            if (!isAdmin)
            {
                GUILayout.BeginVertical(_sectionStyle);
                GUILayout.Label("<color=#FFA64D><b>Read-Only Match Overview — Admin/Host only</b></color> (Only the listen-host or server admins can change live settings.)", _bodyStyle);
                GUILayout.EndVertical();
                GUILayout.Space(6f);
            }

            _tab1Scroll = GUILayout.BeginScrollView(_tab1Scroll, LayoutOptions.ExpandHeightTrue);

            // 1. Session Toggle
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("1. Session Activation (Zero-Console Toggle)", _sectionHeaderStyle);
            GUILayout.BeginHorizontal();
            bool prevGui = GUI.enabled;
            GUI.enabled = isAdmin;

            if (!sessionActive)
            {
                if (GUILayout.Button("Enable TTT Session", _enableButtonStyle, LayoutOptions.Width260Height36))
                {
                    RunChatCommand("/ttt enable");
                }
                GUILayout.Space(10f);
                GUILayout.Label("Starts ValheimTTT in this world immediately without restarting or adding -console. Survival saves stay protected.", _smallStyle);
            }
            else
            {
                if (GUILayout.Button("Disable TTT (Return to Survival)", _disableButtonStyle, LayoutOptions.Width280Height36))
                {
                    RunChatCommand("/ttt disable");
                }
                GUILayout.Space(10f);
                string activeWorld = TttSessionGate.ActiveWorldName ?? string.Empty;
                if (!string.Equals(_cachedWorldName, activeWorld, StringComparison.Ordinal) ||
                    _cachedPhase != roundState.Phase)
                {
                    _cachedWorldName = activeWorld;
                    _cachedPhase = roundState.Phase;
                    _cachedActiveWorldLine =
                        $"Active World: <b>{TttTextSanitizer.SanitizeRichText(activeWorld, 32)}</b> | Phase: <color=#FFD24C><b>{roundState.Phase}</b></color>";
                }
                GUILayout.Label(_cachedActiveWorldLine, _smallStyle);
            }

            GUI.enabled = prevGui;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 2. 1-Click Presets & Saved Profiles
            GUILayout.BeginVertical(_sectionStyle);
            string activePreset = string.IsNullOrWhiteSpace(cfg.PresetLabel) ? "Classic" : cfg.PresetLabel;
            if (!string.Equals(_cachedPresetKey, activePreset, StringComparison.Ordinal))
            {
                _cachedPresetKey = activePreset;
                _cachedPresetHeader =
                    $"2. 1-Click Ruleset Presets & Profiles   <color=#EADBC0>(Active: {TttTextSanitizer.SanitizeRichText(activePreset, 28)})</color>";
            }
            GUILayout.Label(_cachedPresetHeader, _sectionHeaderStyle);
            GUILayout.BeginHorizontal();
            GUI.enabled = isAdmin;
            for (int i = 0; i < PresetOptions.Length; i++)
            {
                var preset = PresetOptions[i];
                bool isCurrent = string.Equals(activePreset, preset.Name, StringComparison.OrdinalIgnoreCase);
                if (GUILayout.Button(isCurrent ? preset.ActiveLabel : preset.Name, isCurrent ? _activeButtonStyle : _buttonStyle, LayoutOptions.Height28))
                {
                    RunChatCommand($"/ttt preset {preset.Name}");
                }
            }
            GUI.enabled = prevGui;
            GUILayout.EndHorizontal();

            if (!PresetSummaries.TryGetValue(activePreset, out string? presetDesc))
            {
                presetDesc = CustomPresetSummary;
            }
            GUILayout.Label(presetDesc, _smallStyle);

            // Compact Profile Save / Load Bar
            GUILayout.Space(4f);
            GUI.enabled = isAdmin;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Profile Name:", _smallStyle, LayoutOptions.Width84);
            _profileNameInput = GUILayout.TextField(_profileNameInput ?? string.Empty, 32, _textFieldStyle, LayoutOptions.Width170Height25);
            if (GUILayout.Button("Save Profile", _buttonStyle, LayoutOptions.Width105Height25))
            {
                string safeName = SanitizeProfileName(_profileNameInput);
                if (string.IsNullOrEmpty(safeName))
                {
                    SetLocalFeedback("Enter a valid profile name (letters, digits, _, -).", success: false);
                }
                else
                {
                    _profileNameInput = safeName;
                    DispatchAdminCommandDirect(AdminCommandType.ManageProfile, "save", safeName);
                    RefreshProfileList(safeName);
                }
            }

            GUILayout.Space(8f);
            if (GUILayout.Button("Reset Defaults", _disableSmallButtonStyle, LayoutOptions.Width118Height25))
            {
                DispatchAdminCommandDirect(AdminCommandType.ManageProfile, "reset", string.Empty);
                RefreshProfileList();
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            if (IsRemoteClientConnected())
            {
                string currentRemoteCsv = cfg.ServerProfileNamesCsv ?? string.Empty;
                if (!string.Equals(_cachedRemoteProfilesCsv, currentRemoteCsv, StringComparison.Ordinal))
                {
                    RefreshProfileList();
                }
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Saved Profiles:", _smallStyle, LayoutOptions.Width84);
            bool hasProfiles = _cachedProfiles.Count > 0;
            string selectedProfile = (hasProfiles && _selectedProfileIndex >= 0 && _selectedProfileIndex < _cachedProfiles.Count)
                ? _cachedProfiles[_selectedProfileIndex]
                : string.Empty;

            if (_cachedProfileSelIdx != _selectedProfileIndex ||
                _cachedProfileSelCount != _cachedProfiles.Count ||
                !string.Equals(_cachedProfileSelName, selectedProfile, StringComparison.Ordinal))
            {
                _cachedProfileSelIdx = _selectedProfileIndex;
                _cachedProfileSelCount = _cachedProfiles.Count;
                _cachedProfileSelName = selectedProfile;
                _cachedProfileSelLabel = hasProfiles
                    ? $"<b>{TttTextSanitizer.SanitizeRichText(selectedProfile, 26)}</b> <color=#EADBC0>({_selectedProfileIndex + 1}/{_cachedProfiles.Count})</color>"
                    : "<color=#EADBC0>(No saved profiles)</color>";
            }

            GUI.enabled = isAdmin && hasProfiles;
            if (GUILayout.Button("<", ResolveInteractiveStyle(_buttonStyle, isAdmin && hasProfiles), LayoutOptions.Width28Height25))
            {
                _selectedProfileIndex = (_selectedProfileIndex - 1 + _cachedProfiles.Count) % _cachedProfiles.Count;
            }

            GUI.enabled = prevGui;
            GUILayout.Label(_cachedProfileSelLabel, _stepperValueStyle, LayoutOptions.Width210Height25);

            GUI.enabled = isAdmin && hasProfiles;
            if (GUILayout.Button(">", ResolveInteractiveStyle(_buttonStyle, isAdmin && hasProfiles), LayoutOptions.Width28Height25))
            {
                _selectedProfileIndex = (_selectedProfileIndex + 1) % _cachedProfiles.Count;
            }

            if (GUILayout.Button("Load", ResolveInteractiveStyle(_activeButtonStyle, isAdmin && hasProfiles), LayoutOptions.Width72Height25) && !string.IsNullOrEmpty(selectedProfile))
            {
                DispatchAdminCommandDirect(AdminCommandType.ManageProfile, "load", selectedProfile);
            }

            GUI.enabled = isAdmin;
            if (GUILayout.Button("Refresh", _buttonStyle, LayoutOptions.Width72Height25))
            {
                RefreshProfileList();
            }

            GUILayout.FlexibleSpace();
            GUI.enabled = prevGui;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 3. Live Balance Studio (Steppers & Rule Toggles)
            RenderLiveBalanceStudioSection(cfg, isAdmin, prevGui);
            GUILayout.Space(6f);

            // 4. Game Mode
            GUILayout.BeginVertical(_sectionStyle);
            TttGameMode activeMode = sessionActive ? roundState.ActiveMode : cfg.ActiveGameMode;
            if (_cachedMode != activeMode)
            {
                _cachedMode = activeMode;
                _cachedModeHeader = $"4. Game Mode   <color=#EADBC0>(Active: {TttHudOverlay.FormatGameModeName(activeMode)})</color>";
            }
            GUILayout.Label(_cachedModeHeader, _sectionHeaderStyle);
            GUI.enabled = isAdmin;
            for (int row = 0; row < 2; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 3; col++)
                {
                    int idx = row * 3 + col;
                    if (idx >= GameModeOptions.Length)
                    {
                        break;
                    }

                    var opt = GameModeOptions[idx];
                    bool isCurrent = activeMode == opt.Mode;
                    if (GUILayout.Button(isCurrent ? opt.ActiveLabel : opt.Label, isCurrent ? _activeButtonStyle : _buttonStyle, LayoutOptions.Height28))
                    {
                        RunChatCommand($"/ttt mode {opt.CommandArg}");
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = prevGui;
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 5. Chaos Mutators (Multi-Flag Toggles)
            GUILayout.BeginVertical(_sectionStyle);
            RoundMutator activeMutator = sessionActive && roundState.ActiveMutators != RoundMutator.None
                ? roundState.ActiveMutators
                : cfg.ActiveMutator;
            if (_cachedMutator != activeMutator)
            {
                _cachedMutator = activeMutator;
                string mutDesc = activeMutator == RoundMutator.None
                    ? "None"
                    : TttHudOverlay.FormatMutatorsLabel(activeMutator);
                _cachedMutatorHeader = $"5. Chaos Mutators (Multi-Toggle)   <color=#FF9955>(Active: {mutDesc})</color>";
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(_cachedMutatorHeader, _sectionHeaderStyle);
            GUILayout.FlexibleSpace();
            GUI.enabled = isAdmin;
            if (GUILayout.Button(
                    "Clear Mutators",
                    activeMutator != RoundMutator.None ? _disableSmallButtonStyle : _buttonStyle,
                    LayoutOptions.Width124Height24))
            {
                DispatchAdminCommandDirect(AdminCommandType.SetMutator, "None", string.Empty);
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            int mutatorRows = (MutatorOptions.Length + 3) / 4;
            for (int row = 0; row < mutatorRows; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 4; col++)
                {
                    int idx = row * 4 + col;
                    if (idx >= MutatorOptions.Length)
                    {
                        break;
                    }

                    var opt = MutatorOptions[idx];
                    bool isCurrent = (activeMutator & opt.Mutator) != 0;
                    if (GUILayout.Button(isCurrent ? opt.ActiveLabel : opt.Label, isCurrent ? _activeButtonStyle : _buttonStyle, LayoutOptions.Height28))
                    {
                        RoundMutator toggled = activeMutator ^ opt.Mutator;
                        DispatchAdminCommandDirect(AdminCommandType.SetMutator, FormatMutatorFlagsArg(toggled), string.Empty);
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = prevGui;
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 6. Grounded Citadel & Open-World Town (Dynamic Blueprint & World Village Discovery)
            if (_cachedArenas.Count == 0)
            {
                RefreshArenaList();
            }

            GUILayout.BeginVertical(_sectionStyle);
            string activeArena = string.IsNullOrWhiteSpace(cfg.ActiveArenaName) ? "FjordKeep" : cfg.ActiveArenaName;
            if (!string.Equals(_cachedArenaKey, activeArena, StringComparison.Ordinal))
            {
                _cachedArenaKey = activeArena;
                _cachedArenaHeader =
                    $"6. Grounded Citadel & Open-World Town   <color=#FFE082>(Active: {TttTextSanitizer.SanitizeRichText(activeArena, 32)})</color>";
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(_cachedArenaHeader, _sectionHeaderStyle);
            GUILayout.FlexibleSpace();
            GUI.enabled = isAdmin;
            if (GUILayout.Button("Refresh Arenas", _buttonStyle, LayoutOptions.Width124Height24))
            {
                RefreshArenaList();
            }
            GUILayout.EndHorizontal();

            string activePlacement = !IsRemoteClientConnected()
                ? TttGroundedSiteLocator.NormalizePlacementMode(TttConfig.Instance?.ArenaPlacementMode.Value)
                : (!string.IsNullOrEmpty(_lastRequestedPlacementMode)
                    ? _lastRequestedPlacementMode
                    : TttGroundedSiteLocator.NormalizePlacementMode(TttConfig.Instance?.ArenaPlacementMode.Value));

            // Throttled (2.0s cached in Update) live biome, ward, & nearest real village readiness strip
            if (!string.Equals(_cachedLiveVenuePlacementMode, activePlacement, StringComparison.Ordinal) ||
                string.IsNullOrEmpty(_cachedLiveVenueRichLine))
            {
                _cachedLiveVenuePlacementMode = activePlacement;
                string readinessPlain = TttGroundedSiteLocator.FormatLiveVenueReadinessLine(
                    _cachedLiveBiome,
                    _cachedLiveElevY,
                    _cachedLiveWardClear,
                    _cachedLiveVillageName,
                    _cachedLiveVillageDistMeters,
                    activePlacement);
                string badgeDot = _cachedLiveWardClear
                    ? "<color=#66FF88><b>●</b></color>"
                    : "<color=#FFA64D><b>●</b></color>";
                _cachedLiveVenueRichLine = $"{badgeDot} {readinessPlain}";
            }

            GUILayout.Space(4f);
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.Label(_cachedLiveVenueRichLine, _smallStyle);
            GUILayout.EndVertical();

            // 1-Click Open-World Quick Actions
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            bool isHereActive = string.Equals(activeArena, TttGroundedSiteLocator.OpenWorldHere, StringComparison.OrdinalIgnoreCase);
            if (GUILayout.Button(
                    isHereActive ? "★ Play Right Here (Open World)" : "Play Right Here (Open World)",
                    isHereActive ? _activeButtonStyle : _enableButtonStyle,
                    LayoutOptions.Height30))
            {
                RunChatCommand("/ttt here");
            }

            bool isRealVillageActive = string.Equals(activeArena, TttGroundedSiteLocator.OpenWorldRealVillage, StringComparison.OrdinalIgnoreCase);
            if (GUILayout.Button(
                    isRealVillageActive ? "★ Real Valheim Village" : "Real Valheim Village",
                    isRealVillageActive ? _activeButtonStyle : _buttonStyle,
                    LayoutOptions.Height30))
            {
                RunChatCommand($"/ttt map {TttGroundedSiteLocator.OpenWorldRealVillage}");
            }
            GUILayout.EndHorizontal();

            // 1-Click Arena Placement Mode Bar: Placement: Grounded | OpenWorld | SkyPlatform
            GUILayout.Space(4f);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Placement:", _smallStyle, LayoutOptions.Width76Height26);
            for (int i = 0; i < PlacementModeOptions.Length; i++)
            {
                var pm = PlacementModeOptions[i];
                bool isCurrentMode = string.Equals(activePlacement, pm.Mode, StringComparison.OrdinalIgnoreCase);
                if (GUILayout.Button(
                        isCurrentMode ? pm.ActiveLabel : pm.Label,
                        isCurrentMode ? _activeButtonStyle : _buttonStyle,
                        LayoutOptions.Height26))
                {
                    _lastRequestedPlacementMode = pm.Mode;
                    RunChatCommand($"/ttt config set ArenaPlacementMode {pm.Mode}");
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            int arenaRows = (_cachedArenas.Count + 2) / 3;
            for (int row = 0; row < arenaRows; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 3; col++)
                {
                    int idx = row * 3 + col;
                    if (idx >= _cachedArenas.Count)
                    {
                        break;
                    }

                    ArenaButtonEntry opt = _cachedArenas[idx];
                    bool isCurrent = string.Equals(activeArena, opt.ArenaId, StringComparison.OrdinalIgnoreCase);
                    if (GUILayout.Button(isCurrent ? opt.ActiveLabel : opt.Label, isCurrent ? _activeButtonStyle : _buttonStyle, LayoutOptions.Height28))
                    {
                        RunChatCommand($"/ttt map {opt.ArenaId}");
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = prevGui;
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 7. Custom Roles & Sabotage Events
            GUILayout.BeginVertical(_sectionStyle);
            int eclipseDur = Mathf.RoundToInt(cfg.EclipseDurationSeconds > 0f ? cfg.EclipseDurationSeconds : 20f);
            int eclipseCd = Mathf.RoundToInt(cfg.EclipseCooldownSeconds > 0f ? cfg.EclipseCooldownSeconds : 60f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(
                cfg.ExtraRolesEnabled
                    ? "7. Custom Roles & Sabotage Events   (<color=#55FF66>Extra Roles Pool: ON</color>)"
                    : "7. Custom Roles & Sabotage Events   (<color=#FFA64D>Extra Roles Pool: OFF</color>)",
                _sectionHeaderStyle);
            GUILayout.FlexibleSpace();
            GUI.enabled = isAdmin;
            if (GUILayout.Button(
                    cfg.ExtraRolesEnabled ? "Extra Roles: ON" : "Extra Roles: OFF",
                    cfg.ExtraRolesEnabled ? _activeButtonStyle : _buttonStyle,
                    LayoutOptions.Width145Height24))
            {
                RunChatCommand(cfg.ExtraRolesEnabled ? "/ttt config set EnableExtraRoles false" : "/ttt config set EnableExtraRoles true");
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            DrawConfigToggleButton("Jester: <color=#66FF88>ON</color>", "Jester: <color=#BBBBBB>OFF</color>", "EnableRoleJester", cfg.EnableRoleJester);
            DrawConfigToggleButton("Glitch: <color=#66FF88>ON</color>", "Glitch: <color=#BBBBBB>OFF</color>", "EnableRoleGlitch", cfg.EnableRoleGlitch);
            DrawConfigToggleButton("Phantom: <color=#66FF88>ON</color>", "Phantom: <color=#BBBBBB>OFF</color>", "EnableRolePhantom", cfg.EnableRolePhantom);
            DrawConfigToggleButton("Swapper: <color=#66FF88>ON</color>", "Swapper: <color=#BBBBBB>OFF</color>", "EnableRoleSwapper", cfg.EnableRoleSwapper);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            DrawConfigToggleButton("Deputy: <color=#66FF88>ON</color>", "Deputy: <color=#BBBBBB>OFF</color>", "EnableRoleDeputy", cfg.EnableRoleDeputy);
            DrawConfigToggleButton("Medium: <color=#66FF88>ON</color>", "Medium: <color=#BBBBBB>OFF</color>", "EnableRoleMedium", cfg.EnableRoleMedium);
            DrawConfigToggleButton("Jackal: <color=#66FF88>ON</color>", "Jackal: <color=#BBBBBB>OFF</color>", "EnableRoleJackal", cfg.EnableRoleJackal);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            DrawConfigToggleButton("Sabotage Events (Eclipse): <color=#66FF88>ON</color>", "Sabotage Events (Eclipse): <color=#BBBBBB>OFF</color>", "EnableSabotageEvents", cfg.EnableSabotageEvents);
            DrawConfigToggleButton("Mead Hall Feast: <color=#66FF88>ON</color>", "Mead Hall Feast: <color=#BBBBBB>OFF</color>", "EnableMeadHallFeast", TttEffectiveConfig.EnableMeadHallFeast);
            GUILayout.EndHorizontal();

            GUI.enabled = prevGui;
            if (_cachedEclipseDur != eclipseDur || _cachedEclipseCd != eclipseCd)
            {
                _cachedEclipseDur = eclipseDur;
                _cachedEclipseCd = eclipseCd;
                _cachedSabotageFooter =
                    $"<color=#EADBC0>Fenrir Eclipse Blackout: {eclipseDur}s duration / {eclipseCd}s global cooldown. Mead Hall Feast spawns interactive arena Mead Kegs & enables Loki's Venom-Laced Mead.</color>";
            }
            GUILayout.Label(_cachedSabotageFooter, _smallStyle);
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 8. Bots, Lobby & Round Controls
            GUILayout.BeginVertical(_sectionStyle);
            int botCount = Math.Max(0, cfg.BotCount);
            int minPlayers = Mathf.Clamp(cfg.MinPlayers, 2, 32);
            bool botCombat = cfg.BotCombatInClassic;

            if (_cachedBotCount != botCount || _cachedMinPlayers != minPlayers)
            {
                _cachedBotCount = botCount;
                _cachedMinPlayers = minPlayers;
                _cachedBotsHeader = $"8. Bots, Lobby & Round Flow   <color=#EADBC0>(Active Bots: {botCount} | MinPlayers: {minPlayers})</color>";
                _cachedMinPlayersLabel = $"<b>MinPlayers: {minPlayers}</b>";
            }

            GUILayout.Label(_cachedBotsHeader, _sectionHeaderStyle);
            GUI.enabled = isAdmin;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+1 Bot", _buttonStyle, LayoutOptions.Height30))
            {
                RunChatCommand($"/ttt bots {Math.Min(15, botCount + 1)}");
            }
            if (GUILayout.Button("Fill to 6 Bots", _buttonStyle, LayoutOptions.Height30))
            {
                RunChatCommand("/ttt bots 6");
            }
            if (GUILayout.Button("Clear Bots", _buttonStyle, LayoutOptions.Height30))
            {
                RunChatCommand("/ttt bots 0");
            }

            GUILayout.Space(12f);

            if (GUILayout.Button("-", _buttonStyle, LayoutOptions.Width32Height30))
            {
                RunChatCommand($"/ttt config set MinPlayers {Math.Max(2, minPlayers - 1)}");
            }
            GUILayout.Label(_cachedMinPlayersLabel, _bodyStyle, LayoutOptions.Width108);
            if (GUILayout.Button("+", _buttonStyle, LayoutOptions.Width32Height30))
            {
                RunChatCommand($"/ttt config set MinPlayers {Math.Min(32, minPlayers + 1)}");
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                    botCombat ? "Bot Combat in Classic: ON" : "Bot Combat in Classic: OFF",
                    botCombat ? _activeButtonStyle : _buttonStyle,
                    LayoutOptions.Height30))
            {
                RunChatCommand(botCombat ? "/ttt config set BotCombatInClassic false" : "/ttt config set BotCombatInClassic true");
            }

            if (GUILayout.Button("Start / Restart Round", _enableButtonStyle, LayoutOptions.Height30))
            {
                RunChatCommand("/ttt round restart");
            }

            bool roundPaused = cfg.RoundPaused;
            if (GUILayout.Button(
                    roundPaused ? "Resume Round" : "Pause Round",
                    roundPaused ? _activeButtonStyle : _buttonStyle,
                    LayoutOptions.Height30))
            {
                RunChatCommand(roundPaused ? "/ttt round resume" : "/ttt round pause");
            }
            GUILayout.EndHorizontal();

            GUI.enabled = prevGui;
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private void RenderLiveBalanceStudioSection(TttConfigSnapshotPacket cfg, bool isAdmin, bool prevGui)
        {
            int prepSec = Mathf.Clamp(Mathf.RoundToInt(cfg.PrepSeconds), 3, 120);
            int roundSec = Mathf.Clamp(Mathf.RoundToInt(cfg.RoundSeconds), 30, 1200);
            float traitorRatio = cfg.TraitorRatio > 0.001f ? cfg.TraitorRatio : 0.25f;
            int traitorRatioPct = Mathf.Clamp(Mathf.RoundToInt(traitorRatio * 100f), 10, 60);
            int traitorCr = Mathf.Clamp(cfg.TraitorStartingCredits, 0, 10);
            int detectiveCr = Mathf.Clamp(cfg.DetectiveStartingCredits, 0, 10);
            float dmgMult = cfg.WeaponDamageMultiplier > 0.001f ? cfg.WeaponDamageMultiplier : 1.0f;
            int dmgMultHundredths = Mathf.Clamp(Mathf.RoundToInt(dmgMult * 100f), 25, 300);
            float hsMult = cfg.HeadshotMultiplier > 0.001f ? cfg.HeadshotMultiplier : 2.0f;
            int hsMultHundredths = Mathf.Clamp(Mathf.RoundToInt(hsMult * 100f), 100, 300);
            int armorVal = Mathf.Clamp(Mathf.RoundToInt(cfg.BodyArmorValue), 0, 50);
            bool spectatorsSeeAllRoles = cfg.SpectatorsSeeAllRoles;

            if (_cachedPrepSec != prepSec)
            {
                _cachedPrepSec = prepSec;
                _cachedPrepLabel = $"Prep: <b>{prepSec}s</b>";
            }

            if (_cachedRoundSec != roundSec)
            {
                _cachedRoundSec = roundSec;
                _cachedRoundLabel = $"Round: <b>{roundSec}s</b>";
            }

            if (_cachedTraitorRatioPct != traitorRatioPct)
            {
                _cachedTraitorRatioPct = traitorRatioPct;
                _cachedTraitorRatioLabel = $"Traitor Ratio: <b>{traitorRatioPct}%</b>";
            }

            if (_cachedTraitorCr != traitorCr)
            {
                _cachedTraitorCr = traitorCr;
                _cachedTraitorCrLabel = $"Traitor CR: <b>{traitorCr}</b>";
            }

            if (_cachedDetectiveCr != detectiveCr)
            {
                _cachedDetectiveCr = detectiveCr;
                _cachedDetectiveCrLabel = $"Detective CR: <b>{detectiveCr}</b>";
            }

            if (_cachedDmgMultHundredths != dmgMultHundredths)
            {
                _cachedDmgMultHundredths = dmgMultHundredths;
                _cachedDmgMultLabel = $"Weapon Dmg: <b>{(dmgMultHundredths / 100f).ToString("0.00", CultureInfo.InvariantCulture)}x</b>";
            }

            if (_cachedHsMultHundredths != hsMultHundredths)
            {
                _cachedHsMultHundredths = hsMultHundredths;
                _cachedHsMultLabel = $"Headshot: <b>{(hsMultHundredths / 100f).ToString("0.00", CultureInfo.InvariantCulture)}x</b>";
            }

            if (_cachedArmorVal != armorVal)
            {
                _cachedArmorVal = armorVal;
                _cachedArmorLabel = $"Body Armor: <b>{armorVal}</b>";
            }

            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("3. Live Balance Studio (Real-Time Server Tuning)", _sectionHeaderStyle);
            GUI.enabled = isAdmin;

            // Row 1: Timers & Haste
            GUILayout.BeginHorizontal();
            DrawIntStepper(_cachedPrepLabel, "PrepSeconds", prepSec, -5, 5, 3, 120);
            GUILayout.Space(8f);
            DrawIntStepper(_cachedRoundLabel, "RoundSeconds", roundSec, -30, 30, 30, 1200);
            GUILayout.Space(8f);
            DrawConfigToggleButton("Haste Mode: <color=#66FF88>ON</color>", "Haste Mode: <color=#BBBBBB>OFF</color>", "HasteEnabled", cfg.HasteEnabled);
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // Row 2: Role Ratio & Starting Credits
            GUILayout.BeginHorizontal();
            DrawFloatStepper(_cachedTraitorRatioLabel, "TraitorRatio", traitorRatio, -0.05f, 0.05f, 0.10f, 0.60f);
            GUILayout.Space(8f);
            DrawIntStepper(_cachedTraitorCrLabel, "TraitorStartingCredits", traitorCr, -1, 1, 0, 10);
            GUILayout.Space(8f);
            DrawIntStepper(_cachedDetectiveCrLabel, "DetectiveStartingCredits", detectiveCr, -1, 1, 0, 10);
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // Row 3: Combat Multipliers & Armor
            GUILayout.BeginHorizontal();
            DrawFloatStepper(_cachedDmgMultLabel, "WeaponDamageMultiplier", dmgMult, -0.10f, 0.10f, 0.25f, 3.00f);
            GUILayout.Space(8f);
            DrawFloatStepper(_cachedHsMultLabel, "HeadshotMultiplier", hsMult, -0.10f, 0.10f, 1.00f, 3.00f);
            GUILayout.Space(8f);
            DrawIntStepper(_cachedArmorLabel, "BodyArmorValue", armorVal, -5, 5, 0, 50);
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // Row 4: Match & Social Rules
            GUILayout.BeginHorizontal();
            bool detectiveOnly = cfg.CorpseConfirmMode == CorpseConfirmMode.DetectiveOnly;
            if (GUILayout.Button(
                    detectiveOnly
                        ? "Corpse Confirm: <color=#3B9EFF>DetectiveOnly</color>"
                        : "Corpse Confirm: <color=#66FF88>Anyone</color>",
                    detectiveOnly ? _activeButtonStyle : _buttonStyle,
                    LayoutOptions.Height26))
            {
                RunChatCommand(detectiveOnly
                    ? "/ttt config set CorpseConfirmMode Anyone"
                    : "/ttt config set CorpseConfirmMode DetectiveOnly");
            }

            DrawConfigToggleButton("Post-Round PvP: <color=#66FF88>ON</color>", "Post-Round PvP: <color=#BBBBBB>OFF</color>", "PostRoundPvpEnabled", cfg.PostRoundPvpEnabled);
            DrawConfigToggleButton("Prep All-Talk: <color=#66FF88>ON</color>", "Prep All-Talk: <color=#BBBBBB>OFF</color>", "PrepAllTalkEnabled", cfg.PrepAllTalkEnabled);
            DrawConfigToggleButton("Spec See Roles: <color=#66FF88>ON</color>", "Spec See Roles: <color=#BBBBBB>OFF</color>", "SpectatorsSeeAllRoles", spectatorsSeeAllRoles);
            GUILayout.EndHorizontal();

            GUI.enabled = prevGui;
            GUILayout.EndVertical();
        }

        private void DrawIntStepper(string cachedLabel, string configKey, int currentValue, int stepDown, int stepUp, int minVal, int maxVal)
        {
            if (GUILayout.Button("-", _buttonStyle, LayoutOptions.Width28Height26))
            {
                int next = Mathf.Clamp(currentValue + stepDown, minVal, maxVal);
                RunChatCommand($"/ttt config set {configKey} {next.ToString(CultureInfo.InvariantCulture)}");
            }

            GUILayout.Label(cachedLabel, _stepperValueStyle, LayoutOptions.Width138Height26);

            if (GUILayout.Button("+", _buttonStyle, LayoutOptions.Width28Height26))
            {
                int next = Mathf.Clamp(currentValue + stepUp, minVal, maxVal);
                RunChatCommand($"/ttt config set {configKey} {next.ToString(CultureInfo.InvariantCulture)}");
            }
        }

        private void DrawFloatStepper(string cachedLabel, string configKey, float currentValue, float stepDown, float stepUp, float minVal, float maxVal)
        {
            if (GUILayout.Button("-", _buttonStyle, LayoutOptions.Width28Height26))
            {
                float next = (float)Math.Round(Mathf.Clamp(currentValue + stepDown, minVal, maxVal), 2);
                RunChatCommand($"/ttt config set {configKey} {next.ToString("0.00", CultureInfo.InvariantCulture)}");
            }

            GUILayout.Label(cachedLabel, _stepperValueStyle, LayoutOptions.Width138Height26);

            if (GUILayout.Button("+", _buttonStyle, LayoutOptions.Width28Height26))
            {
                float next = (float)Math.Round(Mathf.Clamp(currentValue + stepUp, minVal, maxVal), 2);
                RunChatCommand($"/ttt config set {configKey} {next.ToString("0.00", CultureInfo.InvariantCulture)}");
            }
        }

        private void RenderRoleGuideTab()
        {
            TttConfig? cfg = TttConfig.Instance;
            string hostKey = cfg?.HostMenuKeyLabel ?? "F6";
            string helpKey = cfg?.HelpKeyLabel ?? "F1";
            string buyKey = cfg?.BuyMenuKeyLabel ?? "M";
            string disgKey = cfg?.DisguiserKeyLabel ?? "B";
            string calloutKey = cfg?.CalloutWheelKeyLabel ?? "Z";
            string proxKey = cfg?.ProximityPttKeyLabel ?? "V";
            string radioKey = cfg?.TraitorRadioPttKeyLabel ?? "Y";
            string dragKey = cfg?.CorpseDragKeyLabel ?? "H";
            string bagKey = cfg?.CorpseBagKeyLabel ?? "J";
            string invKey = cfg?.InventoryKeyLabel ?? "I";

            if (_cachedRoleCardTwists == null ||
                !string.Equals(_cachedRoleCardBuyKey, buyKey, StringComparison.Ordinal) ||
                !string.Equals(_cachedRoleCardDisgKey, disgKey, StringComparison.Ordinal))
            {
                _cachedRoleCardBuyKey = buyKey;
                _cachedRoleCardDisgKey = disgKey;
                _cachedRoleCardTwists = new string[RoleGuideCards.Length];
                for (int c = 0; c < RoleGuideCards.Length; c++)
                {
                    _cachedRoleCardTwists[c] = FormatRoleCardSpecialTwist(RoleGuideCards[c].SpecialTwist, buyKey, disgKey);
                }
            }

            if (string.IsNullOrEmpty(_cachedArenaRitualsText) ||
                !string.Equals(_cachedRitualsDragKey, dragKey, StringComparison.Ordinal) ||
                !string.Equals(_cachedRitualsBagKey, bagKey, StringComparison.Ordinal))
            {
                _cachedRitualsDragKey = dragKey;
                _cachedRitualsBagKey = bagKey;
                _cachedArenaRitualsText = BuildRoleGuideArenaRitualsText(dragKey, bagKey);
            }

            _tab2Scroll = GUILayout.BeginScrollView(_tab2Scroll, LayoutOptions.ExpandHeightTrue);

            // Section A: Role Cards (2 columns)
            GUILayout.Label("Role Guide — Win Conditions & Special Mechanics", _sectionHeaderStyle);
            GUILayout.Space(4f);

            for (int i = 0; i < RoleGuideCards.Length; i += 2)
            {
                GUILayout.BeginHorizontal();
                DrawRoleCard(RoleGuideCards[i], _cachedRoleCardTwists[i]);
                if (i + 1 < RoleGuideCards.Length)
                {
                    DrawRoleCard(RoleGuideCards[i + 1], _cachedRoleCardTwists[i + 1]);
                }
                else
                {
                    GUILayout.FlexibleSpace();
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(4f);
            }

            GUILayout.Space(8f);

            // Section A2: Arena Rituals, Blood-Oath Tester & Corpse Forensics
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Arena Rituals, Blood-Oath Tester & Corpse Forensics", _sectionHeaderStyle);
            GUILayout.Space(4f);
            GUILayout.Label(_cachedArenaRitualsText, _smallStyle);
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Section B: Norse Gadgets & Valheim Chaos Mutators
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Norse Equipment Gadgets & Valheim Chaos Mutators", _sectionHeaderStyle);
            GUILayout.Space(4f);
            GUILayout.Label(
                "<color=#4CC3FF><b>• Hugin's Ward Stone</b></color> <color=#8FA0B8>[Detective Shop]</color> — Deploy a runic ward that detects violence and corpse tampering within 14m, alerting the Detective (<color=#4CC3FF>[WARD]</color>). Traitors and Jackals can shatter it with [E].",
                _smallStyle);
            GUILayout.Label(
                "<color=#AAFF44><b>• Loki's Venom-Laced Mead</b></color> <color=#8FA0B8>[Traitor Shop — Mead Hall Feast]</color> — Lace an arena Mead Keg or place a rigged tankard trap that deals lethal delayed venom to drinkers.",
                _smallStyle);
            GUILayout.Label(
                "<color=#66D2FF><b>• Odin's Raven Horn</b></color> <color=#8FA0B8>[Detective / Jackal]</color> — Release a scouting raven drone for aerial reconnaissance (enemy nameplates hidden beyond 6m; press RMB or ESC to return).",
                _smallStyle);
            GUILayout.Space(4f);
            GUILayout.Label(
                "<color=#FF6633><b>• Ashlands Cinder Storm</b></color> <color=#8FA0B8>[Chaos Mutator]</color> — Periodic scorching cinder showers sweep open arena zones; seek roof cover when the storm warning sounds!",
                _smallStyle);
            GUILayout.Label(
                "<color=#FFD24C><b>• Forsaken Eikthyr Rush</b></color> <color=#8FA0B8>[Chaos Mutator]</color> — Grants every Viking Eikthyr's Forsaken sprint vigor and rapid stamina recovery for fast-paced chases.",
                _smallStyle);
            GUILayout.Label(
                "<color=#B48CFF><b>• Draugr Valkyrie Pact</b></color> <color=#8FA0B8>[Chaos Mutator]</color> — Unconfirmed corpses rise after 45s as hostile Draugr Thralls that hunt nearby survivors; confirm or burn bodies to stop the horde!",
                _smallStyle);
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Section C: Live Keybinds Table
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Configured Controls & Keybinds", _sectionHeaderStyle);
            GUILayout.Space(4f);

            DrawKeybindPair($"[{hostKey}]", "Host Setup & Match Controls", $"[{helpKey}]", "Open Role Guide & Keybinds");
            DrawKeybindPair($"[{buyKey}]", "Traitor / Detective / Jackal Buy Menu", $"[{disgKey}]", "Toggle Disguiser / Hunter Cloak");
            DrawKeybindPair($"[Hold {calloutKey}]", "Quick-Callout Wheel (+Shift = Team Radio)", $"[{proxKey}]", "Proximity Voice Push-to-Talk");
            DrawKeybindPair($"[{radioKey}]", "Traitor / Infected Team Radio PTT", $"[Hold {dragKey}]", "Drag Corpse");
            DrawKeybindPair($"[{bagKey}]", "Bag / Dump Corpse (Hel's Shroud)", $"[{invKey}]", "Open TTT Inventory");
            DrawKeybindPair("[Hold Tab]", "Scoreboard & Post-Round Voting", "[E] / [LeftAlt+E]", "Confirm Corpse / Covert Search");
            GUILayout.Space(4f);
            GUILayout.Label(
                "<color=#FFD24C><b>Traitor Sabotage Tip:</b></color> Purchase <color=#FF7766><b>Fenrir Eclipse Blackout</b></color> in the Traitor Shop to plunge the arena into darkness and mask ambushes (when Sabotage Events are enabled).",
                _smallStyle);
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Section D: Voice UDP Diagnostics
            GUILayout.BeginVertical(_sectionStyle);
            int udpPort = cfg?.VoiceUdpPort.Value ?? 2458;
            string rawVoice = TttHudOverlay.CurrentVoiceStatus ?? string.Empty;
            if (!string.Equals(_cachedVoiceStatusRaw, rawVoice, StringComparison.Ordinal) ||
                _cachedVoicePort != udpPort ||
                !string.Equals(_cachedVoiceCalloutKey, calloutKey, StringComparison.Ordinal))
            {
                _cachedVoiceStatusRaw = rawVoice;
                _cachedVoicePort = udpPort;
                _cachedVoiceCalloutKey = calloutKey;
                string voiceColored = TttHudOverlay.FormatVoiceStatusDisplay(rawVoice);
                _cachedVoiceHeader = $"Proximity Voice UDP Status: {voiceColored}   <color=#EADBC0>(UDP Port {udpPort})</color>";
                _cachedVoiceHint = BuildVoiceTroubleshootingHint(rawVoice, udpPort, calloutKey);
            }
            GUILayout.Label(_cachedVoiceHeader, _sectionHeaderStyle);
            GUILayout.Label(_cachedVoiceHint, _smallStyle);
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private void DrawConfigToggleButton(string labelOn, string labelOff, string configKey, bool isOn)
        {
            if (GUILayout.Button(isOn ? labelOn : labelOff, isOn ? _activeButtonStyle : _buttonStyle, LayoutOptions.Height26))
            {
                RunChatCommand($"/ttt config set {configKey} {(!isOn ? "true" : "false")}");
            }
        }

        internal static string FormatRoleCardSpecialTwist(string rawTwist, string buyKey, string disgKey)
        {
            if (string.IsNullOrEmpty(rawTwist))
            {
                return string.Empty;
            }

            string buy = string.IsNullOrWhiteSpace(buyKey) ? "M" : buyKey;
            string disg = string.IsNullOrWhiteSpace(disgKey) ? "B" : disgKey;
            return rawTwist
                .Replace("[Shop]", $"[{buy}] Armory")
                .Replace("[Disguiser key]", $"[{disg}]");
        }

        internal static string BuildRoleGuideArenaRitualsText(string dragKey, string bagKey)
        {
            string drag = string.IsNullOrWhiteSpace(dragKey) ? "H" : dragKey;
            string bag = string.IsNullOrWhiteSpace(bagKey) ? "J" : bagKey;

            return
                "<color=#FF8866><b>• Blood-Oath Runestone (Traitor Tester)</b></color> — Step into the runic ring (1 Viking) and press <color=#FFE082><b>[E]</b></color> on the Blood-Oath Runestone — <color=#4DA6FF><b>Sapphire Blue = Innocent</b></color>, <color=#FF4C4C><b>Crimson Red = Traitor</b></color> (beware Traitor sabotage!).\n" +
                "<color=#FFD24C><b>• Runic Diviner (Detective Astrolabe)</b></color> — Press <color=#FFE082><b>[E]</b></color> on the brass astrolabe in blueprint tester chambers to attune and sense the compass direction & distance to the nearest unsearched corpse (15s cooldown).\n" +
                $"<color=#66E0FF><b>• Corpse Inspection ([E] Kneel)</b></color> — Kneel beside a fallen Viking with <color=#FFE082><b>[E]</b></color> to confirm their role & cause of death; <color=#FFE082><b>[LeftAlt+E]</b></color> covert search (Traitors/Spectators), <color=#FFE082><b>[Hold {drag}]</b></color> drag body, <color=#FFE082><b>[{bag}]</b></color> bag/dump corpse.";
        }

        private void DrawRoleCard(RoleCardInfo card, string formattedTwist)
        {
            GUILayout.BeginVertical(_cardStyle, LayoutOptions.Width420);
            GUILayout.Label($"<color={card.HexColor}><b>{card.Title}</b></color>   <color=#EADBC0>[{card.ScopeTag}]</color>", _bodyStyle);
            GUILayout.Label($"<color=#FFFDF7><b>Win:</b></color> {card.WinCondition}", _smallStyle);
            GUILayout.Label($"<color=#FFFDF7><b>Twist:</b></color> {formattedTwist}", _smallStyle);
            GUILayout.EndVertical();
        }

        private void DrawKeybindPair(string keyLeft, string descLeft, string keyRight, string descRight)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<color=#FFE082><b>{keyLeft}</b></color> <color=#FFFDF7>{descLeft}</color>", _smallStyle, LayoutOptions.Width420);
            GUILayout.Label($"<color=#FFE082><b>{keyRight}</b></color> <color=#FFFDF7>{descRight}</color>", _smallStyle, LayoutOptions.Width420);
            GUILayout.EndHorizontal();
        }

        internal static string BuildVoiceTroubleshootingHint(string rawStatus, int udpPort)
        {
            string calloutKey = TttConfig.Instance?.CalloutWheelKeyLabel ?? "Z";
            return BuildVoiceTroubleshootingHint(rawStatus, udpPort, calloutKey);
        }

        internal static string BuildVoiceTroubleshootingHint(string rawStatus, int udpPort, string calloutKeyLabel)
        {
            string calloutKey = string.IsNullOrWhiteSpace(calloutKeyLabel) ? "Z" : calloutKeyLabel;
            string upper = (rawStatus ?? string.Empty).ToUpperInvariant();
            if (upper.Contains("NO MIC"))
            {
                return $"Tip: No microphone detected by Unity. You can still hear proximity voice and use Quick-Callouts [{calloutKey}]; grant OS microphone permission and restart if you want to speak.";
            }

            if (upper.Contains("BLOCKED") || upper.Contains("UNREACHABLE") || upper.Contains("FAILED") || upper.Contains("OFFLINE"))
            {
                return $"Tip: UDP port {udpPort} could not reach the voice server. Forward/allow UDP {udpPort} on the host firewall/router or set VoicePublicHost / VoicePublicPort in config.";
            }

            if (upper.Contains("HANDSHAK") || upper.Contains("CONNECTING"))
            {
                return $"Tip: Handshaking with voice server on UDP {udpPort}. If this persists for >5s, check UDP {udpPort} port forwarding or use [{calloutKey}] Quick-Callouts.";
            }

            return $"Tip: Spatial 3D proximity voice is active over UDP {udpPort}. Hold Proximity PTT to talk nearby, or Team Radio PTT as Traitor/Infected.";
        }
    }
}
