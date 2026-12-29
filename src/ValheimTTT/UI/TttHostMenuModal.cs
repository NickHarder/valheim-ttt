using System;
using System.Collections.Generic;
using System.Globalization;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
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

        private static readonly string[] PresetNames =
        {
            "Classic",
            "CasualParty",
            "CompetitiveHardcore",
            "Chaos"
        };

        private static readonly Dictionary<string, string> PresetSummaries =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Classic"] = "Balanced Garry's Mod TTT defaults: Haste enabled, 1.0x damage, 2.0x headshots, Karma scaling active.",
                ["CasualParty"] = "Relaxed friend-group rules: extra roles at 5+, free Detective armor, post-round PvP, prep all-talk, no Karma penalty.",
                ["CompetitiveHardcore"] = "High-lethality competitive TTT: Detective-only corpse confirm, tighter Haste, 1.15x dmg / 2.25x HS, Karma auto-kick.",
                ["Chaos"] = "Wild party rounds: frequent Chaos mutators, extra roles, faster pace, and amplified sandbox mayhem."
            };

        private static readonly (TttGameMode Mode, string CommandArg, string Label)[] GameModeOptions =
        {
            (TttGameMode.ClassicTtt, "ClassicTtt", "Classic TTT"),
            (TttGameMode.Infection, "Infection", "Infection"),
            (TttGameMode.Murder, "Murder", "Murder"),
            (TttGameMode.Hunter, "Hunter", "Hunter"),
            (TttGameMode.Duel, "Duel", "Duel"),
            (TttGameMode.JackalHunt, "JackalHunt", "Jackal Hunt")
        };

        private static readonly (RoundMutator Mutator, string CommandArg, string Label)[] MutatorOptions =
        {
            (RoundMutator.None, "None", "None"),
            (RoundMutator.GoldenCrossbowsOnly, "GoldenCrossbowsOnly", "Golden Crossbows"),
            (RoundMutator.LowGravityValkyrieLeap, "LowGravityValkyrieLeap", "Valkyrie Leap"),
            (RoundMutator.NiflheimDenseMist, "NiflheimDenseMist", "Dense Mist"),
            (RoundMutator.DoubleTraitorsParanoia, "DoubleTraitorsParanoia", "Double Traitors"),
            (RoundMutator.SpeedHaste, "SpeedHaste", "Speed Haste"),
            (RoundMutator.AshlandsCinderStorm, "AshlandsCinderStorm", "Cinder Storm"),
            (RoundMutator.ForsakenEikthyrRush, "ForsakenEikthyrRush", "Eikthyr Rush"),
            (RoundMutator.DraugrValkyriePact, "DraugrValkyriePact", "Valkyrie Pact")
        };

        private static readonly (string ArenaId, string Label)[] ArenaOptions =
        {
            ("FjordKeep", "Fjord Keep"),
            ("MeadhallVillage", "Meadhall Village"),
            ("DvergrExcavation", "Dvergr Excavation"),
            ("DrakkarSkyFleet", "Drakkar Sky Fleet"),
            ("AshlandsCitadel", "Ashlands Citadel"),
            ("MistlandsSanctum", "Mistlands Sanctum")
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
                "Solo 3rd faction! Starts with 1 credit and a curated stealth shop (Silenced Bow, Assassin Dagger, Disguiser, Radar, Armor, Teleporter, Frost Crossbow)."),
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

        private static TttHostMenuModal? _instance;
        private static bool _isOpen;
        private static bool _inputBlocked;
        private static int _activeTab;
        private static bool _roundPaused;
        private static string _lastFeedback = string.Empty;
        private static bool _lastFeedbackSuccess = true;
        private static float _lastFeedbackUntil;

        private Vector2 _tab1Scroll;
        private Vector2 _tab2Scroll;

        private GUIStyle? _windowStyle;
        private GUIStyle? _sectionStyle;
        private GUIStyle? _cardStyle;
        private GUIStyle? _titleStyle;
        private GUIStyle? _sectionHeaderStyle;
        private GUIStyle? _bodyStyle;
        private GUIStyle? _smallStyle;
        private GUIStyle? _tabButtonStyle;
        private GUIStyle? _tabActiveStyle;
        private GUIStyle? _buttonStyle;
        private GUIStyle? _activeButtonStyle;
        private GUIStyle? _enableButtonStyle;
        private GUIStyle? _disableButtonStyle;
        private Texture2D? _bgTex;
        private Texture2D? _sectionTex;
        private Texture2D? _cardTex;
        private Texture2D? _btnTex;
        private Texture2D? _btnActiveTex;
        private Texture2D? _btnEnableTex;
        private Texture2D? _btnDisableTex;

        public static bool IsOpen => _isOpen;
        public static int LastEscapeConsumedFrame { get; private set; } = -100;

        public static void EnsureCreated()
        {
            if (_instance != null)
            {
                return;
            }

            var go = new GameObject("ValheimTTT_HostMenuModal");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<TttHostMenuModal>();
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
            _roundPaused = false;
            _lastFeedback = string.Empty;
            _lastFeedbackUntil = 0f;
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
            DestroyTex(ref _btnActiveTex);
            DestroyTex(ref _btnEnableTex);
            DestroyTex(ref _btnDisableTex);
        }

        private static void DestroyTex(ref Texture2D? tex)
        {
            if (tex != null)
            {
                Destroy(tex);
                tex = null;
            }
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
                   TextInput.IsVisible();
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

        private static Texture2D MakeTex(Color c)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, c);
            tex.Apply();
            return tex;
        }

        private void EnsureStyles()
        {
            if (_windowStyle != null)
            {
                return;
            }

            _bgTex = MakeTex(new Color(0.05f, 0.06f, 0.09f, 0.95f));
            _sectionTex = MakeTex(new Color(0.10f, 0.12f, 0.16f, 0.92f));
            _cardTex = MakeTex(new Color(0.12f, 0.14f, 0.19f, 0.94f));
            _btnTex = MakeTex(new Color(0.18f, 0.21f, 0.27f, 0.96f));
            _btnActiveTex = MakeTex(new Color(0.20f, 0.44f, 0.72f, 0.98f));
            _btnEnableTex = MakeTex(new Color(0.14f, 0.50f, 0.24f, 0.98f));
            _btnDisableTex = MakeTex(new Color(0.56f, 0.16f, 0.16f, 0.98f));

            _windowStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _bgTex },
                padding = new RectOffset(18, 18, 14, 14)
            };

            _sectionStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _sectionTex },
                padding = new RectOffset(12, 12, 10, 10)
            };

            _cardStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _cardTex },
                padding = new RectOffset(10, 10, 8, 8)
            };

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { textColor = Color.white }
            };

            _sectionHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { textColor = new Color(0.95f, 0.86f, 0.45f, 1f) }
            };

            _bodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                richText = true,
                wordWrap = true,
                normal = { textColor = new Color(0.92f, 0.93f, 0.96f, 1f) }
            };

            _smallStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                richText = true,
                wordWrap = true,
                normal = { textColor = new Color(0.75f, 0.79f, 0.85f, 1f) }
            };

            _tabButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { background = _btnTex, textColor = new Color(0.84f, 0.88f, 0.94f, 1f) },
                hover = { background = _btnActiveTex, textColor = Color.white }
            };

            _tabActiveStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { background = _btnActiveTex, textColor = Color.white },
                hover = { background = _btnActiveTex, textColor = Color.white }
            };

            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { background = _btnTex, textColor = new Color(0.92f, 0.94f, 0.97f, 1f) },
                hover = { background = _btnActiveTex, textColor = Color.white }
            };

            _activeButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { background = _btnActiveTex, textColor = Color.white },
                hover = { background = _btnActiveTex, textColor = Color.white }
            };

            _enableButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { background = _btnEnableTex, textColor = Color.white },
                hover = { background = _btnEnableTex, textColor = Color.white }
            };

            _disableButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                normal = { background = _btnDisableTex, textColor = Color.white },
                hover = { background = _btnDisableTex, textColor = Color.white }
            };
        }

        private void OnGUI()
        {
            if (!_isOpen || ZNet.instance == null || Player.m_localPlayer == null)
            {
                return;
            }

            EnsureStyles();

            float width = Mathf.Min(920f, Screen.width - 48f);
            float height = Mathf.Min(680f, Screen.height - 48f);
            float x = (Screen.width - width) * 0.5f;
            float y = (Screen.height - height) * 0.5f;

            GUILayout.BeginArea(new Rect(x, y, width, height), _windowStyle);

            // Header bar
            GUILayout.BeginHorizontal();
            string statusBadge = TttSessionGate.IsActiveSession
                ? "<color=#4CFF4C>● TTT ACTIVE</color>"
                : "<color=#FFA64D>○ DORMANT (SURVIVAL)</color>";
            GUILayout.Label($"<b>ValheimTTT Control Center</b>   {statusBadge}", _titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close [Esc]", _buttonStyle, GUILayout.Width(100f), GUILayout.Height(28f)))
            {
                Close();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            // Tab selector bar
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                    "Tab 1 — Host Setup & Match Controls",
                    _activeTab == 0 ? _tabActiveStyle : _tabButtonStyle,
                    GUILayout.Height(32f)))
            {
                _activeTab = 0;
            }

            if (GUILayout.Button(
                    "Tab 2 — Role Guide & Keybinds",
                    _activeTab == 1 ? _tabActiveStyle : _tabButtonStyle,
                    GUILayout.Height(32f)))
            {
                _activeTab = 1;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);

            if (!string.IsNullOrEmpty(_lastFeedback) && Time.unscaledTime <= _lastFeedbackUntil)
            {
                string color = _lastFeedbackSuccess ? "#66FF88" : "#FF6655";
                GUILayout.Label($"<color={color}><b>Status:</b> {_lastFeedback}</color>", _bodyStyle);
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

            GUILayout.EndArea();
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

            _tab1Scroll = GUILayout.BeginScrollView(_tab1Scroll, GUILayout.ExpandHeight(true));

            // 1. Session Toggle
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("1. Session Activation (Zero-Console Toggle)", _sectionHeaderStyle);
            GUILayout.BeginHorizontal();
            bool prevGui = GUI.enabled;
            GUI.enabled = isAdmin;

            if (!sessionActive)
            {
                if (GUILayout.Button("Enable TTT Session", _enableButtonStyle, GUILayout.Height(36f), GUILayout.Width(260f)))
                {
                    RunChatCommand("/ttt enable");
                }
                GUILayout.Space(10f);
                GUILayout.Label("Starts ValheimTTT in this world immediately without restarting or adding -console. Survival saves stay protected.", _smallStyle);
            }
            else
            {
                if (GUILayout.Button("Disable TTT (Return to Survival)", _disableButtonStyle, GUILayout.Height(36f), GUILayout.Width(280f)))
                {
                    RunChatCommand("/ttt disable");
                }
                GUILayout.Space(10f);
                GUILayout.Label($"Active World: <b>{TttTextSanitizer.SanitizeRichText(TttSessionGate.ActiveWorldName, 32)}</b> | Phase: <color=#FFD24C><b>{roundState.Phase}</b></color>", _smallStyle);
            }

            GUI.enabled = prevGui;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 2. 1-Click Presets
            GUILayout.BeginVertical(_sectionStyle);
            string activePreset = string.IsNullOrWhiteSpace(cfg.PresetLabel) ? "Classic" : cfg.PresetLabel;
            GUILayout.Label($"2. 1-Click Ruleset Presets   <color=#99C2FF>(Active: {TttTextSanitizer.SanitizeRichText(activePreset, 28)})</color>", _sectionHeaderStyle);
            GUILayout.BeginHorizontal();
            GUI.enabled = isAdmin;
            for (int i = 0; i < PresetNames.Length; i++)
            {
                string preset = PresetNames[i];
                bool isCurrent = string.Equals(activePreset, preset, StringComparison.OrdinalIgnoreCase);
                string btnLabel = isCurrent ? $"★ {preset}" : preset;
                if (GUILayout.Button(btnLabel, isCurrent ? _activeButtonStyle : _buttonStyle, GUILayout.Height(30f)))
                {
                    RunChatCommand($"/ttt preset {preset}");
                }
            }
            GUI.enabled = prevGui;
            GUILayout.EndHorizontal();

            if (!PresetSummaries.TryGetValue(activePreset, out string? presetDesc))
            {
                presetDesc = "Custom server ruleset configured via /ttt config or BepInEx config file.";
            }
            GUILayout.Label($"<color=#CCCCCC>{presetDesc}</color>", _smallStyle);
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 3. Game Mode
            GUILayout.BeginVertical(_sectionStyle);
            TttGameMode activeMode = sessionActive ? roundState.ActiveMode : cfg.ActiveGameMode;
            GUILayout.Label($"3. Game Mode   <color=#99C2FF>(Active: {TttHudOverlay.FormatGameModeName(activeMode)})</color>", _sectionHeaderStyle);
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
                    string btnLabel = isCurrent ? $"★ {opt.Label}" : opt.Label;
                    if (GUILayout.Button(btnLabel, isCurrent ? _activeButtonStyle : _buttonStyle, GUILayout.Height(28f)))
                    {
                        RunChatCommand($"/ttt mode {opt.CommandArg}");
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = prevGui;
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 4. Chaos Mutator
            GUILayout.BeginVertical(_sectionStyle);
            RoundMutator activeMutator = sessionActive && roundState.ActiveMutators != RoundMutator.None
                ? roundState.ActiveMutators
                : cfg.ActiveMutator;
            string mutDesc = activeMutator == RoundMutator.None
                ? "None"
                : TttHudOverlay.FormatMutatorsLabel(activeMutator);
            GUILayout.Label($"4. Chaos Mutator   <color=#FF9955>(Active: {mutDesc})</color>", _sectionHeaderStyle);
            GUI.enabled = isAdmin;
            int mutatorRows = (MutatorOptions.Length + 2) / 3;
            for (int row = 0; row < mutatorRows; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 3; col++)
                {
                    int idx = row * 3 + col;
                    if (idx >= MutatorOptions.Length)
                    {
                        break;
                    }

                    var opt = MutatorOptions[idx];
                    bool isCurrent = opt.Mutator == RoundMutator.None
                        ? activeMutator == RoundMutator.None
                        : (activeMutator & opt.Mutator) != 0;
                    string btnLabel = isCurrent ? $"★ {opt.Label}" : opt.Label;
                    if (GUILayout.Button(btnLabel, isCurrent ? _activeButtonStyle : _buttonStyle, GUILayout.Height(28f)))
                    {
                        RunChatCommand($"/ttt mutator {opt.CommandArg}");
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = prevGui;
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 5. Sky Arena
            GUILayout.BeginVertical(_sectionStyle);
            string activeArena = string.IsNullOrWhiteSpace(cfg.ActiveArenaName) ? "FjordKeep" : cfg.ActiveArenaName;
            GUILayout.Label($"5. Sky Arena   <color=#4CC3FF>(Active: {TttTextSanitizer.SanitizeRichText(activeArena, 32)})</color>", _sectionHeaderStyle);
            GUI.enabled = isAdmin;
            for (int row = 0; row < 2; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 3; col++)
                {
                    int idx = row * 3 + col;
                    if (idx >= ArenaOptions.Length)
                    {
                        break;
                    }

                    var opt = ArenaOptions[idx];
                    bool isCurrent = string.Equals(activeArena, opt.ArenaId, StringComparison.OrdinalIgnoreCase);
                    string btnLabel = isCurrent ? $"★ {opt.Label}" : opt.Label;
                    if (GUILayout.Button(btnLabel, isCurrent ? _activeButtonStyle : _buttonStyle, GUILayout.Height(28f)))
                    {
                        RunChatCommand($"/ttt map {opt.ArenaId}");
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = prevGui;
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 6. Custom Roles & Sabotage Events
            GUILayout.BeginVertical(_sectionStyle);
            string extraMasterTag = cfg.ExtraRolesEnabled
                ? "<color=#55FF66>Extra Roles Pool: ON</color>"
                : "<color=#FFA64D>Extra Roles Pool: OFF</color>";
            int eclipseDur = Mathf.RoundToInt(cfg.EclipseDurationSeconds > 0f ? cfg.EclipseDurationSeconds : 20f);
            int eclipseCd = Mathf.RoundToInt(cfg.EclipseCooldownSeconds > 0f ? cfg.EclipseCooldownSeconds : 60f);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"6. Custom Roles & Sabotage Events   ({extraMasterTag})", _sectionHeaderStyle);
            GUILayout.FlexibleSpace();
            GUI.enabled = isAdmin;
            string masterBtn = cfg.ExtraRolesEnabled ? "Extra Roles: ON" : "Extra Roles: OFF";
            if (GUILayout.Button(masterBtn, cfg.ExtraRolesEnabled ? _activeButtonStyle : _buttonStyle, GUILayout.Width(145f), GUILayout.Height(24f)))
            {
                RunChatCommand($"/ttt config set EnableExtraRoles {(!cfg.ExtraRolesEnabled ? "true" : "false")}");
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            DrawConfigToggleButton("Jester", "EnableRoleJester", cfg.EnableRoleJester);
            DrawConfigToggleButton("Glitch", "EnableRoleGlitch", cfg.EnableRoleGlitch);
            DrawConfigToggleButton("Phantom", "EnableRolePhantom", cfg.EnableRolePhantom);
            DrawConfigToggleButton("Swapper", "EnableRoleSwapper", cfg.EnableRoleSwapper);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            DrawConfigToggleButton("Deputy", "EnableRoleDeputy", cfg.EnableRoleDeputy);
            DrawConfigToggleButton("Medium", "EnableRoleMedium", cfg.EnableRoleMedium);
            DrawConfigToggleButton("Jackal", "EnableRoleJackal", cfg.EnableRoleJackal);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            DrawConfigToggleButton("Sabotage Events (Eclipse)", "EnableSabotageEvents", cfg.EnableSabotageEvents);
            DrawConfigToggleButton("Mead Hall Feast", "EnableMeadHallFeast", TttEffectiveConfig.EnableMeadHallFeast);
            GUILayout.EndHorizontal();

            GUI.enabled = prevGui;
            GUILayout.Label(
                $"<color=#CCCCCC>Fenrir Eclipse Blackout: {eclipseDur}s duration / {eclipseCd}s global cooldown. Mead Hall Feast spawns interactive arena Mead Kegs & enables Loki's Venom-Laced Mead.</color>",
                _smallStyle);
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 7. Bots, Lobby & Round Controls
            GUILayout.BeginVertical(_sectionStyle);
            int botCount = Math.Max(0, cfg.BotCount);
            int minPlayers = Mathf.Clamp(cfg.MinPlayers, 2, 32);
            bool botCombat = TttConfig.Instance?.BotCombatInClassic.Value ?? false;

            GUILayout.Label($"7. Bots, Lobby & Round Flow   <color=#99C2FF>(Active Bots: {botCount} | MinPlayers: {minPlayers})</color>", _sectionHeaderStyle);
            GUI.enabled = isAdmin;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+1 Bot", _buttonStyle, GUILayout.Height(30f)))
            {
                RunChatCommand($"/ttt bots {Math.Min(15, botCount + 1)}");
            }
            if (GUILayout.Button("Fill to 6 Bots", _buttonStyle, GUILayout.Height(30f)))
            {
                RunChatCommand("/ttt bots 6");
            }
            if (GUILayout.Button("Clear Bots", _buttonStyle, GUILayout.Height(30f)))
            {
                RunChatCommand("/ttt bots 0");
            }

            GUILayout.Space(12f);

            if (GUILayout.Button("-", _buttonStyle, GUILayout.Width(32f), GUILayout.Height(30f)))
            {
                RunChatCommand($"/ttt config set MinPlayers {Math.Max(2, minPlayers - 1)}");
            }
            GUILayout.Label($"<b>MinPlayers: {minPlayers}</b>", _bodyStyle, GUILayout.Width(108f));
            if (GUILayout.Button("+", _buttonStyle, GUILayout.Width(32f), GUILayout.Height(30f)))
            {
                RunChatCommand($"/ttt config set MinPlayers {Math.Min(32, minPlayers + 1)}");
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            string botCombatLabel = botCombat ? "Bot Combat in Classic: ON" : "Bot Combat in Classic: OFF";
            if (GUILayout.Button(botCombatLabel, botCombat ? _activeButtonStyle : _buttonStyle, GUILayout.Height(30f)))
            {
                RunChatCommand($"/ttt config set BotCombatInClassic {(!botCombat ? "true" : "false")}");
            }

            if (GUILayout.Button("Start / Restart Round", _enableButtonStyle, GUILayout.Height(30f)))
            {
                _roundPaused = false;
                RunChatCommand("/ttt round restart");
            }

            string pauseLabel = _roundPaused ? "Resume Round" : "Pause Round";
            if (GUILayout.Button(pauseLabel, _roundPaused ? _activeButtonStyle : _buttonStyle, GUILayout.Height(30f)))
            {
                _roundPaused = !_roundPaused;
                RunChatCommand(_roundPaused ? "/ttt round pause" : "/ttt round resume");
            }
            GUILayout.EndHorizontal();

            GUI.enabled = prevGui;
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private void RenderRoleGuideTab()
        {
            _tab2Scroll = GUILayout.BeginScrollView(_tab2Scroll, GUILayout.ExpandHeight(true));

            // Section A: Role Cards (2 columns)
            GUILayout.Label("Role Guide — Win Conditions & Special Mechanics", _sectionHeaderStyle);
            GUILayout.Space(4f);

            for (int i = 0; i < RoleGuideCards.Length; i += 2)
            {
                GUILayout.BeginHorizontal();
                DrawRoleCard(RoleGuideCards[i]);
                if (i + 1 < RoleGuideCards.Length)
                {
                    DrawRoleCard(RoleGuideCards[i + 1]);
                }
                else
                {
                    GUILayout.FlexibleSpace();
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(4f);
            }

            GUILayout.Space(8f);

            // Section B: Norse Gadgets & Valheim Chaos Mutators
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Norse Equipment Gadgets & Valheim Chaos Mutators", _sectionHeaderStyle);
            GUILayout.Space(4f);
            GUILayout.Label(
                "<color=#4CC3FF><b>• Hugin's Ward Stone</b></color> <color=#8FA0B8>[Detective Shop]</color> — Deploy a runic proximity ward; alerts the Detective (<color=#4CC3FF>[WARD TRIGGERED]</color>) when any non-Detective enters its radius.",
                _smallStyle);
            GUILayout.Label(
                "<color=#AAFF44><b>• Loki's Venom-Laced Mead</b></color> <color=#8FA0B8>[Traitor Shop — Mead Hall Feast]</color> — Lace an arena Mead Keg or place a rigged tankard trap that deals lethal delayed venom to drinkers.",
                _smallStyle);
            GUILayout.Label(
                "<color=#66D2FF><b>• Odin's Raven Horn</b></color> <color=#8FA0B8>[Detective / Traitor Shop]</color> — Release a scouting raven drone for aerial reconnaissance (enemy nameplates hidden beyond 6m; press RMB or ESC to return).",
                _smallStyle);
            GUILayout.Space(4f);
            GUILayout.Label(
                "<color=#FF6633><b>• Ashlands Cinder Storm</b></color> <color=#8FA0B8>[Chaos Mutator]</color> — Periodic scorching cinder showers sweep open arena zones; seek roof cover when the storm warning sounds!",
                _smallStyle);
            GUILayout.Label(
                "<color=#FFD24C><b>• Forsaken Eikthyr Rush</b></color> <color=#8FA0B8>[Chaos Mutator]</color> — Grants every Viking Eikthyr's Forsaken sprint vigor and rapid stamina recovery for fast-paced chases.",
                _smallStyle);
            GUILayout.Label(
                "<color=#B48CFF><b>• Draugr Valkyrie Pact</b></color> <color=#8FA0B8>[Chaos Mutator]</color> — Binds the arena in a volatile Norse blood pact with heightened combat stakes and chaotic twists.",
                _smallStyle);
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Section C: Live Keybinds Table
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("Configured Controls & Keybinds", _sectionHeaderStyle);
            GUILayout.Space(4f);

            TttConfig? cfg = TttConfig.Instance;
            string hostKey = cfg?.HostMenuKeyLabel ?? "F6";
            string helpKey = cfg?.HelpKeyLabel ?? "F1";
            string buyKey = cfg?.BuyMenuKeyLabel ?? "M";
            string disgKey = cfg?.DisguiserKeyLabel ?? "B";
            string calloutKey = cfg?.CalloutWheelKeyLabel ?? "Z";
            string proxKey = cfg?.ProximityPttKeyLabel ?? "V";
            string radioKey = cfg?.TraitorRadioPttKeyLabel ?? "G";
            string dragKey = cfg?.CorpseDragKeyLabel ?? "H";
            string bagKey = cfg?.CorpseBagKeyLabel ?? "J";
            string invKey = cfg?.InventoryKeyLabel ?? "I";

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

            // Section C: Voice UDP Diagnostics
            GUILayout.BeginVertical(_sectionStyle);
            int udpPort = cfg?.VoiceUdpPort.Value ?? 2458;
            string voiceColored = TttHudOverlay.FormatVoiceStatusDisplay(TttHudOverlay.CurrentVoiceStatus);
            GUILayout.Label($"Proximity Voice UDP Status: {voiceColored}   <color=#99AABB>(UDP Port {udpPort})</color>", _sectionHeaderStyle);
            GUILayout.Label(BuildVoiceTroubleshootingHint(TttHudOverlay.CurrentVoiceStatus, udpPort), _smallStyle);
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private void DrawConfigToggleButton(string label, string configKey, bool isOn)
        {
            string stateTag = isOn ? "<color=#66FF88>ON</color>" : "<color=#BBBBBB>OFF</color>";
            if (GUILayout.Button($"{label}: {stateTag}", isOn ? _activeButtonStyle : _buttonStyle, GUILayout.Height(28f)))
            {
                RunChatCommand($"/ttt config set {configKey} {(!isOn ? "true" : "false")}");
            }
        }

        private void DrawRoleCard(RoleCardInfo card)
        {
            GUILayout.BeginVertical(_cardStyle, GUILayout.Width(420f));
            GUILayout.Label($"<color={card.HexColor}><b>{card.Title}</b></color>   <color=#8FA0B8>[{card.ScopeTag}]</color>", _bodyStyle);
            GUILayout.Label($"<b>Win:</b> {card.WinCondition}", _smallStyle);
            GUILayout.Label($"<b>Twist:</b> {card.SpecialTwist}", _smallStyle);
            GUILayout.EndVertical();
        }

        private void DrawKeybindPair(string keyLeft, string descLeft, string keyRight, string descRight)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<color=#FFD24C><b>{keyLeft}</b></color> {descLeft}", _smallStyle, GUILayout.Width(420f));
            GUILayout.Label($"<color=#FFD24C><b>{keyRight}</b></color> {descRight}", _smallStyle, GUILayout.Width(420f));
            GUILayout.EndHorizontal();
        }

        private static string BuildVoiceTroubleshootingHint(string rawStatus, int udpPort)
        {
            string upper = (rawStatus ?? string.Empty).ToUpperInvariant();
            if (upper.Contains("NO MIC"))
            {
                return "Tip: No microphone detected by Unity. You can still hear proximity voice and use Quick-Callouts [Z]; grant OS microphone permission and restart if you want to speak.";
            }

            if (upper.Contains("BLOCKED") || upper.Contains("UNREACHABLE") || upper.Contains("FAILED") || upper.Contains("OFFLINE"))
            {
                return $"Tip: UDP port {udpPort} could not reach the voice server. Forward/allow UDP {udpPort} on the host firewall/router or set VoicePublicHost / VoicePublicPort in config.";
            }

            if (upper.Contains("HANDSHAK") || upper.Contains("CONNECTING"))
            {
                return $"Tip: Handshaking with voice server on UDP {udpPort}. If this persists for >5s, check UDP {udpPort} port forwarding or use [Z] Quick-Callouts.";
            }

            return $"Tip: Spatial 3D proximity voice is active over UDP {udpPort}. Hold Proximity PTT to talk nearby, or Team Radio PTT as Traitor/Infected.";
        }
    }
}
