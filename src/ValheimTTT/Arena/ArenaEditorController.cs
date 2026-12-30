using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using ValheimTTT.UI;

namespace ValheimTTT.Arena
{
    /// <summary>
    /// Server-authenticated admin-only in-game /ttt_edit sky-arena builder, live entity marker tool,
    /// structural piece tagger, validator, and PlanBuild + FGD JSON exporter.
    /// </summary>
    public sealed class ArenaEditorController : MonoBehaviour
    {
        public static ArenaEditorController? Instance { get; private set; }

        private const float UnmarkRadiusMeters = 4.5f;
        private const float TagRaycastMaxMeters = 20.0f;
        private const float TagZdoMatchRadiusMeters = 2.5f;
        private const float LiveValidationRefreshSeconds = 1.0f;
        private const float MaxArenaBoundaryMeters = 160.0f;

        private static readonly string[] RejectedTagTokens =
        {
            "ttt",
            "role",
            "credit",
            "traitor",
            "killer",
            "button",
            "dna",
            "mine",
            "disguise",
            "rigged",
            "secret",
            "decoy"
        };

        private static readonly HashSet<long> EditingPeers = new HashSet<long>();
        private static readonly Dictionary<long, ulong> EditingPeerSteamIds = new Dictionary<long, ulong>();
        private static bool _commandsRegistered;

        public static bool IsServerEditModeActive { get; private set; }
        public static bool LocalEditModeActive { get; private set; }

        // Server-side editor session state
        private ArenaDefinition? _serverEditArena;
        private float _serverCenterX;
        private float _serverElevationY = TttConstants.ArenaElevationY;
        private float _serverCenterZ;
        private readonly List<string> _serverValidationErrors = new List<string>();

        // Client-side editor overlay state
        private ArenaDefinition? _clientEditArena;
        private string _clientArenaName = string.Empty;
        private float _clientCenterX;
        private float _clientElevationY = TttConstants.ArenaElevationY;
        private float _clientCenterZ;
        private string _clientStatusMessage = string.Empty;
        private readonly List<string> _clientValidationErrors = new List<string>();
        private float _nextClientValidationRefreshTime;
        private bool _pendingHammerGrant;

        private bool _eventsBound;

        // Cached IMGUI styles & panel texture (zero per-frame alloc)
        private GUIStyle? _gizmoStyle;
        private GUIStyle? _panelHeaderStyle;
        private GUIStyle? _panelBodyStyle;
        private GUIStyle? _panelFooterStyle;
        private Texture2D? _panelBgTex;

        public static ArenaEditorController EnsureInitialized()
        {
            if (Instance != null)
            {
                Instance.BindEvents();
                RegisterConsoleCommands();
                return Instance;
            }

            var go = new GameObject("ValheimTTT_ArenaEditorController");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<ArenaEditorController>();
            Instance.BindEvents();
            RegisterConsoleCommands();
            return Instance;
        }

        public static bool IsPeerEditing(long peerId)
        {
            return IsServerEditModeActive && EditingPeers.Contains(peerId);
        }

        /// <summary>
        /// Pure-C# admin permission evaluator (zero Unity/Valheim dependencies; testable under net8.0).
        /// Listen-host local peer is authorized; dedicated servers strictly require ZNet.m_adminList membership.
        /// </summary>
        internal static bool EvaluateAdminPermission(
            bool isDedicated,
            long senderPeerId,
            long serverPeerId,
            bool inAdminList)
        {
            if (!isDedicated && senderPeerId == serverPeerId)
            {
                return true;
            }

            return inAdminList;
        }

        /// <summary>
        /// Authoritative server-side admin check: listen-host local peer OR ZNet.m_adminList entry.
        /// </summary>
        public static bool IsAuthorizedAdmin(long senderPeerId, ulong steamId)
        {
            ZNet? znet = ZNet.instance;
            ZRoutedRpc? rpc = ZRoutedRpc.instance;
            if (znet == null || rpc == null || !znet.IsServer())
            {
                return false;
            }

            long serverPeerId = rpc.GetServerPeerID();
            bool isDedicated = znet.IsDedicated() || GUIManager.IsHeadless();
            bool inAdminList = false;

            if (znet.m_adminList != null)
            {
                ZNetPeer? peer = znet.GetPeer(senderPeerId);
                string? hostName = peer?.m_socket?.GetHostName();
                if (!string.IsNullOrWhiteSpace(hostName))
                {
                    if (znet.IsAdmin(hostName) || znet.ListContainsId(znet.m_adminList, hostName))
                    {
                        inAdminList = true;
                    }
                }

                ulong sid = steamId;
                if (!inAdminList && sid != 0UL)
                {
                    string idStr = sid.ToString(CultureInfo.InvariantCulture);
                    if (znet.ListContainsId(znet.m_adminList, idStr) ||
                        znet.ListContainsId(znet.m_adminList, "Steam_" + idStr))
                    {
                        inAdminList = true;
                    }
                }
            }

            return EvaluateAdminPermission(isDedicated, senderPeerId, serverPeerId, inAdminList);
        }

        /// <summary>
        /// Pure-C# validator for public structural piece tags (e.g. tester_gate, tester_lantern, trapdoor_1).
        /// Strictly rejects any secret-like or reserved substring so secrets never enter ZDOs.
        /// </summary>
        public static bool IsValidPublicTrapTag(string? rawTag, out string cleanTag, out string rejectReason)
        {
            cleanTag = string.Empty;
            rejectReason = string.Empty;

            if (string.IsNullOrWhiteSpace(rawTag))
            {
                rejectReason = "Trap tag cannot be empty.";
                return false;
            }

            string trimmed = rawTag!.Trim();
            if (trimmed.Length > 48)
            {
                rejectReason = "Trap tag must be 48 characters or fewer.";
                return false;
            }

            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (!((c >= 'a' && c <= 'z') ||
                      (c >= 'A' && c <= 'Z') ||
                      (c >= '0' && c <= '9') ||
                      c == '_' ||
                      c == '-'))
                {
                    rejectReason = "Trap tag may only contain letters, digits, '_' and '-'.";
                    return false;
                }
            }

            string lower = trimmed.ToLowerInvariant();
            for (int i = 0; i < RejectedTagTokens.Length; i++)
            {
                if (lower.IndexOf(RejectedTagTokens[i], StringComparison.Ordinal) >= 0)
                {
                    rejectReason = $"Trap tag '{trimmed}' contains a reserved or forbidden keyword.";
                    return false;
                }
            }

            cleanTag = trimmed;
            return true;
        }

        /// <summary>
        /// Pure-C# entity marker placement helper (testable under net8.0 without UnityEngine).
        /// </summary>
        internal static bool ApplyMarkCommand(
            ArenaDefinition arena,
            string kind,
            string extraArgs,
            float relX,
            float relY,
            float relZ,
            float yaw,
            out string feedback)
        {
            feedback = string.Empty;
            if (arena == null)
            {
                feedback = "No active arena definition.";
                return false;
            }

            string normalizedKind = (kind ?? string.Empty).Trim().ToLowerInvariant();
            string[] tokens = string.IsNullOrWhiteSpace(extraArgs)
                ? Array.Empty<string>()
                : extraArgs.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            switch (normalizedKind)
            {
                case "spawn":
                case "player":
                {
                    arena.PlayerSpawns.Add(new ArenaSpawnDef
                    {
                        X = relX,
                        Y = relY,
                        Z = relZ,
                        Yaw = yaw
                    });
                    feedback = $"Placed player spawn #{arena.PlayerSpawns.Count} at ({relX:F1}, {relY:F1}, {relZ:F1}) yaw={yaw:F0}.";
                    return true;
                }
                case "weapon":
                {
                    float weight = 1.0f;
                    if (tokens.Length >= 1 &&
                        float.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedW))
                    {
                        weight = Math.Max(0.25f, Math.Min(3.0f, parsedW));
                    }

                    arena.WeaponSpawns.Add(new LootMarkerDef
                    {
                        X = relX,
                        Y = relY,
                        Z = relZ,
                        Weight = weight
                    });
                    feedback = $"Placed weapon spawn #{arena.WeaponSpawns.Count} (w={weight:F2}) at ({relX:F1}, {relY:F1}, {relZ:F1}).";
                    return true;
                }
                case "ammo":
                {
                    float weight = 1.0f;
                    if (tokens.Length >= 1 &&
                        float.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedA))
                    {
                        weight = Math.Max(0.25f, Math.Min(3.0f, parsedA));
                    }

                    arena.AmmoSpawns.Add(new LootMarkerDef
                    {
                        X = relX,
                        Y = relY,
                        Z = relZ,
                        Weight = weight
                    });
                    feedback = $"Placed ammo spawn #{arena.AmmoSpawns.Count} (w={weight:F2}) at ({relX:F1}, {relY:F1}, {relZ:F1}).";
                    return true;
                }
                case "tester":
                {
                    string testerId = tokens.Length >= 1 && !string.IsNullOrWhiteSpace(tokens[0])
                        ? tokens[0].Trim()
                        : "tester_" + (arena.Testers.Count + 1);
                    float radius = 2.2f;
                    float cooldown = 30f;

                    if (tokens.Length >= 2 &&
                        float.TryParse(tokens[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedRad))
                    {
                        radius = Math.Max(0.5f, Math.Min(8.0f, parsedRad));
                    }

                    if (tokens.Length >= 3 &&
                        float.TryParse(tokens[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedCd))
                    {
                        cooldown = Math.Max(1f, Math.Min(180f, parsedCd));
                    }

                    arena.Testers.Add(new TesterEntityDef
                    {
                        Id = testerId,
                        X = relX,
                        Y = relY,
                        Z = relZ,
                        Yaw = yaw,
                        Radius = radius,
                        CooldownSeconds = cooldown
                    });
                    feedback = $"Placed tester '{testerId}' at ({relX:F1}, {relY:F1}, {relZ:F1}) r={radius:F1}m cd={cooldown:F0}s.";
                    return true;
                }
                case "button":
                {
                    TraitorButtonAction action = TraitorButtonAction.TrapdoorDrop;
                    if (tokens.Length >= 1 &&
                        (!Enum.TryParse(tokens[0], ignoreCase: true, out action) ||
                         !Enum.IsDefined(typeof(TraitorButtonAction), action)))
                    {
                        feedback = "Invalid button action. Valid: TrapdoorDrop, PoisonVentBurst, SabotageTester, FireJetBurst, ChandelierDrop.";
                        return false;
                    }

                    string targetTag = tokens.Length >= 2 ? tokens[1].Trim() : string.Empty;
                    if (!string.IsNullOrEmpty(targetTag) &&
                        !IsValidPublicTrapTag(targetTag, out targetTag, out string rejectReason))
                    {
                        feedback = rejectReason;
                        return false;
                    }

                    string label = tokens.Length >= 3
                        ? string.Join(" ", tokens, 2, tokens.Length - 2).Trim()
                        : action.ToString();
                    if (string.IsNullOrWhiteSpace(label))
                    {
                        label = action.ToString();
                    }

                    int nextId = 1;
                    for (int i = 0; i < arena.TraitorButtons.Count; i++)
                    {
                        if (arena.TraitorButtons[i].ButtonId >= nextId)
                        {
                            nextId = arena.TraitorButtons[i].ButtonId + 1;
                        }
                    }

                    arena.TraitorButtons.Add(new TraitorButtonDef
                    {
                        ButtonId = nextId,
                        Label = label,
                        Action = action,
                        PosX = relX,
                        PosY = relY,
                        PosZ = relZ,
                        CooldownSeconds = 45f,
                        ActivationRange = 4.5f,
                        TargetTag = targetTag,
                        NextReadyWorldTime = 0f
                    });

                    feedback = $"Placed button #{nextId} ({action}, tag='{targetTag}', label='{label}') at ({relX:F1}, {relY:F1}, {relZ:F1}).";
                    return true;
                }
                default:
                    feedback = "Usage: ttt_mark <spawn|weapon|ammo|tester|button> [args]";
                    return false;
            }
        }

        /// <summary>
        /// Pure-C# nearest entity marker removal helper within maxRadiusMeters (default 4.5m).
        /// </summary>
        internal static bool RemoveNearestMarker(
            ArenaDefinition arena,
            float relX,
            float relY,
            float relZ,
            float maxRadiusMeters,
            out string feedback)
        {
            feedback = string.Empty;
            if (arena == null)
            {
                feedback = "No active arena definition.";
                return false;
            }

            float bestDistSq = maxRadiusMeters * maxRadiusMeters;
            int bestCategory = -1;
            int bestIndex = -1;

            void Consider(int category, int idx, float x, float y, float z)
            {
                float dx = x - relX;
                float dy = y - relY;
                float dz = z - relZ;
                float dSq = dx * dx + dy * dy + dz * dz;
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    bestCategory = category;
                    bestIndex = idx;
                }
            }

            for (int i = 0; i < arena.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef s = arena.PlayerSpawns[i];
                Consider(0, i, s.X, s.Y, s.Z);
            }

            for (int i = 0; i < arena.WeaponSpawns.Count; i++)
            {
                LootMarkerDef w = arena.WeaponSpawns[i];
                Consider(1, i, w.X, w.Y, w.Z);
            }

            for (int i = 0; i < arena.AmmoSpawns.Count; i++)
            {
                LootMarkerDef a = arena.AmmoSpawns[i];
                Consider(2, i, a.X, a.Y, a.Z);
            }

            for (int i = 0; i < arena.Testers.Count; i++)
            {
                TesterEntityDef t = arena.Testers[i];
                Consider(3, i, t.X, t.Y, t.Z);
            }

            for (int i = 0; i < arena.TraitorButtons.Count; i++)
            {
                TraitorButtonDef b = arena.TraitorButtons[i];
                Consider(4, i, b.PosX, b.PosY, b.PosZ);
            }

            if (bestCategory < 0 || bestIndex < 0)
            {
                feedback = $"No entity marker found within {maxRadiusMeters:F1}m.";
                return false;
            }

            float dist = (float)Math.Sqrt(bestDistSq);
            switch (bestCategory)
            {
                case 0:
                    arena.PlayerSpawns.RemoveAt(bestIndex);
                    feedback = $"Removed player spawn marker ({dist:F1}m away). Remaining: {arena.PlayerSpawns.Count}.";
                    return true;
                case 1:
                    arena.WeaponSpawns.RemoveAt(bestIndex);
                    feedback = $"Removed weapon spawn marker ({dist:F1}m away). Remaining: {arena.WeaponSpawns.Count}.";
                    return true;
                case 2:
                    arena.AmmoSpawns.RemoveAt(bestIndex);
                    feedback = $"Removed ammo spawn marker ({dist:F1}m away). Remaining: {arena.AmmoSpawns.Count}.";
                    return true;
                case 3:
                    string removedTesterId = arena.Testers[bestIndex].Id;
                    arena.Testers.RemoveAt(bestIndex);
                    feedback = $"Removed tester '{removedTesterId}' ({dist:F1}m away). Remaining: {arena.Testers.Count}.";
                    return true;
                case 4:
                    int removedBtnId = arena.TraitorButtons[bestIndex].ButtonId;
                    arena.TraitorButtons.RemoveAt(bestIndex);
                    feedback = $"Removed button #{removedBtnId} ({dist:F1}m away). Remaining: {arena.TraitorButtons.Count}.";
                    return true;
                default:
                    feedback = "Failed to remove marker.";
                    return false;
            }
        }

        public static void ResetOnShutdown()
        {
            EditingPeers.Clear();
            EditingPeerSteamIds.Clear();
            IsServerEditModeActive = false;
            LocalEditModeActive = false;
            HandleRoutedRpcFirewall.IsPeerInArenaEditMode = null;

            if (RoundStateMachine.Instance != null)
            {
                RoundStateMachine.Instance.IsArenaEditModePaused = false;
            }

            Player? local = Player.m_localPlayer;
            if (local != null)
            {
                local.SetNoPlacementCost(false);
                local.m_noPlacementCost = false;
            }

            SkyArenaManager.Instance.SetArenaPiecesRemovable(false);
            Instance?.ResetAll();
        }

        public void ResetAll()
        {
            _serverEditArena = null;
            _serverValidationErrors.Clear();
            _clientEditArena = null;
            _clientArenaName = string.Empty;
            _clientStatusMessage = string.Empty;
            _clientValidationErrors.Clear();
            _nextClientValidationRefreshTime = 0f;
            _pendingHammerGrant = false;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            BindEvents();
            RegisterConsoleCommands();
        }

        private void OnDestroy()
        {
            UnbindEvents();
            if (_panelBgTex != null)
            {
                Destroy(_panelBgTex);
                _panelBgTex = null;
            }
        }

        public void BindEvents()
        {
            if (_eventsBound) return;
            _eventsBound = true;

            HandleRoutedRpcFirewall.IsPeerInArenaEditMode = IsPeerEditing;
            UnicastRpcBus.OnServerAdminCommand += HandleServerAdminCommand;
            UnicastRpcBus.OnArenaEditorSyncReceived += HandleClientArenaEditorSync;
            RoundStateMachine.Instance.OnPlayerDisconnected += HandleServerPlayerDisconnected;
        }

        private void UnbindEvents()
        {
            if (!_eventsBound) return;
            _eventsBound = false;

            UnicastRpcBus.OnServerAdminCommand -= HandleServerAdminCommand;
            UnicastRpcBus.OnArenaEditorSyncReceived -= HandleClientArenaEditorSync;
            RoundStateMachine.Instance.OnPlayerDisconnected -= HandleServerPlayerDisconnected;
        }

        [HarmonyPatch(typeof(Terminal), "InitTerminal")]
        private static class TerminalInitPatch
        {
            private static void Postfix()
            {
                _commandsRegistered = false;
                RegisterConsoleCommands();
            }
        }

        public static void RegisterConsoleCommands()
        {
            if (!Terminal.m_terminalInitialized) return;
            if (_commandsRegistered && Terminal.commands.ContainsKey("ttt_edit")) return;
            _commandsRegistered = true;

            new Terminal.ConsoleCommand(
                "ttt_edit",
                "Admin: Enter or exit TTT sky arena editor (/ttt_edit <MapName|off>).",
                args =>
                {
                    if (args.Length < 2)
                    {
                        args.Context?.AddString("Usage: ttt_edit <MapName|off>");
                        return;
                    }

                    string target = args[1].Trim();
                    SendLocalAdminCommand(AdminCommandType.ToggleEditMode, target, string.Empty, args.Context);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false,
                isSecret: false,
                allowInDevBuild: false,
                hideBehindDevCommands: false,
                optionsFetcher: () =>
                {
                    var opts = new List<string>(BlueprintArenaLoader.BuiltInArenaNames);
                    opts.Add("off");
                    return opts;
                });

            new Terminal.ConsoleCommand(
                "ttt_mark",
                "Admin: Place TTT entity marker at your feet (/ttt_mark <spawn|weapon|ammo|tester|button> [args]).",
                args =>
                {
                    if (args.Length < 2)
                    {
                        args.Context?.AddString("Usage: ttt_mark <spawn|weapon|ammo|tester|button> [args]");
                        return;
                    }

                    string kind = args[1].Trim();
                    string extra = args.Length > 2 ? string.Join(" ", args.Args, 2, args.Length - 2) : string.Empty;
                    SendLocalAdminCommand(AdminCommandType.PlaceEntityMarker, kind, extra, args.Context);
                    Instance?.MirrorRemoteClientMarkPreview(kind, extra);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false,
                isSecret: false,
                allowInDevBuild: false,
                hideBehindDevCommands: false,
                optionsFetcher: () => new List<string> { "spawn", "weapon", "ammo", "tester", "button" });

            new Terminal.ConsoleCommand(
                "ttt_unmark",
                "Admin: Remove nearest TTT entity marker within 4.5m.",
                args =>
                {
                    SendLocalAdminCommand(AdminCommandType.RemoveNearestMarker, string.Empty, string.Empty, args.Context);
                    Instance?.MirrorRemoteClientUnmarkPreview();
                });

            new Terminal.ConsoleCommand(
                "ttt_tag",
                "Admin: Tag aimed structural piece (/ttt_tag <tester_gate|tester_lantern|trapdoor_1|...>).",
                args =>
                {
                    if (args.Length < 2)
                    {
                        args.Context?.AddString("Usage: ttt_tag <trapTag>");
                        return;
                    }

                    string tag = args[1].Trim();
                    if (!IsValidPublicTrapTag(tag, out string cleanTag, out string rejectReason))
                    {
                        args.Context?.AddString("[ArenaEditor] " + rejectReason);
                        return;
                    }

                    if (!TryGetAimedPieceWorldPosition(out Vector3 piecePos, out string pieceName))
                    {
                        args.Context?.AddString("[ArenaEditor] Aim directly at a building piece within 20m to tag it.");
                        return;
                    }

                    if (ZRoutedRpc.instance == null)
                    {
                        args.Context?.AddString("[ArenaEditor] Not connected to a Valheim world.");
                        return;
                    }

                    UnicastRpcBus.SendAdminCommand(
                        AdminCommandType.TagAimedPiece,
                        cleanTag,
                        pieceName,
                        piecePos.x,
                        piecePos.y,
                        piecePos.z,
                        0f);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false,
                isSecret: false,
                allowInDevBuild: false,
                hideBehindDevCommands: false,
                optionsFetcher: () => new List<string>
                {
                    "tester_gate",
                    "tester_lantern",
                    "trapdoor_1",
                    "poison_vent_1",
                    "fire_jet_1",
                    "chandelier_1"
                });

            new Terminal.ConsoleCommand(
                "ttt_validate",
                "Admin: Scan and validate the active sky arena against TTT structural & entity rules.",
                args =>
                {
                    SendLocalAdminCommand(AdminCommandType.ValidateArena, string.Empty, string.Empty, args.Context);
                });

            new Terminal.ConsoleCommand(
                "ttt_save",
                "Admin: Scan, validate, and export the active sky arena to BepInEx/config/ValheimTTT/Arenas/.",
                args =>
                {
                    SendLocalAdminCommand(AdminCommandType.SaveArena, string.Empty, string.Empty, args.Context);
                });
        }

        private static void SendLocalAdminCommand(
            AdminCommandType cmd,
            string arg1,
            string arg2,
            Terminal? context)
        {
            if (ZRoutedRpc.instance == null)
            {
                context?.AddString("[ArenaEditor] Not connected to a Valheim world.");
                return;
            }

            float px = 0f;
            float py = 0f;
            float pz = 0f;
            float yaw = 0f;

            Player? local = Player.m_localPlayer;
            if (local != null)
            {
                Vector3 pos = local.transform.position;
                px = pos.x;
                py = pos.y;
                pz = pos.z;
                yaw = local.transform.eulerAngles.y;
            }

            UnicastRpcBus.SendAdminCommand(cmd, arg1, arg2, px, py, pz, yaw);
        }

        private static bool TryGetAimedPieceWorldPosition(out Vector3 piecePos, out string pieceName)
        {
            piecePos = Vector3.zero;
            pieceName = string.Empty;

            Player? local = Player.m_localPlayer;
            if (local != null)
            {
                Piece? hoveringPiece = local.GetHoveringPiece();
                if (hoveringPiece != null && hoveringPiece.m_nview != null && hoveringPiece.m_nview.IsValid())
                {
                    piecePos = hoveringPiece.m_nview.GetZDO().GetPosition();
                    pieceName = hoveringPiece.gameObject.name;
                    return true;
                }

                GameObject? hoverObj = local.GetHoverObject();
                if (hoverObj != null)
                {
                    Piece? parentPiece = hoverObj.GetComponentInParent<Piece>();
                    if (parentPiece != null && parentPiece.m_nview != null && parentPiece.m_nview.IsValid())
                    {
                        piecePos = parentPiece.m_nview.GetZDO().GetPosition();
                        pieceName = parentPiece.gameObject.name;
                        return true;
                    }
                }
            }

            Camera? cam = Utils.GetMainCamera();
            if (cam == null) return false;

            if (Physics.Raycast(
                cam.transform.position,
                cam.transform.forward,
                out RaycastHit hit,
                TagRaycastMaxMeters,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            {
                Piece? rayPiece = hit.collider != null ? hit.collider.GetComponentInParent<Piece>() : null;
                if (rayPiece != null && rayPiece.m_nview != null && rayPiece.m_nview.IsValid())
                {
                    piecePos = rayPiece.m_nview.GetZDO().GetPosition();
                    pieceName = rayPiece.gameObject.name;
                    return true;
                }

                WearNTear? rayWnt = hit.collider != null ? hit.collider.GetComponentInParent<WearNTear>() : null;
                if (rayWnt != null && rayWnt.m_nview != null && rayWnt.m_nview.IsValid())
                {
                    piecePos = rayWnt.m_nview.GetZDO().GetPosition();
                    pieceName = rayWnt.gameObject.name;
                    return true;
                }
            }

            return false;
        }

        private void HandleServerPlayerDisconnected(ulong steamId)
        {
            if (!IsServerEditModeActive) return;

            long peerToRemove = 0L;
            foreach (var kvp in EditingPeerSteamIds)
            {
                if (kvp.Value == steamId)
                {
                    peerToRemove = kvp.Key;
                    break;
                }
            }

            if (peerToRemove != 0L)
            {
                EditingPeers.Remove(peerToRemove);
                EditingPeerSteamIds.Remove(peerToRemove);
                if (EditingPeers.Count == 0)
                {
                    ExitServerEditModeGlobal();
                }
            }
        }

        private void HandleServerAdminCommand(
            ulong senderSteamId,
            long senderPeerId,
            AdminCommandType cmd,
            string arg1,
            string arg2,
            float x,
            float y,
            float z,
            float yaw)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            // Only handle Arena Editor commands here; other commands belong to TttAdminCommands.
            if (cmd != AdminCommandType.ToggleEditMode &&
                cmd != AdminCommandType.SaveArena &&
                cmd != AdminCommandType.PlaceEntityMarker &&
                cmd != AdminCommandType.RemoveNearestMarker &&
                cmd != AdminCommandType.TagAimedPiece &&
                cmd != AdminCommandType.ValidateArena)
            {
                return;
            }

            if (!IsAuthorizedAdmin(senderPeerId, senderSteamId))
            {
                SendEditorFeedback(senderPeerId, "Admin permission required.");
                return;
            }

            switch (cmd)
            {
                case AdminCommandType.ToggleEditMode:
                    HandleServerToggleEditMode(senderSteamId, senderPeerId, arg1);
                    break;
                case AdminCommandType.PlaceEntityMarker:
                    HandleServerPlaceEntityMarker(senderSteamId, senderPeerId, arg1, arg2, x, y, z, yaw);
                    break;
                case AdminCommandType.RemoveNearestMarker:
                    HandleServerRemoveNearestMarker(senderSteamId, senderPeerId, x, y, z);
                    break;
                case AdminCommandType.TagAimedPiece:
                    HandleServerTagAimedPiece(senderPeerId, arg1, x, y, z);
                    break;
                case AdminCommandType.ValidateArena:
                    HandleServerValidateArena(senderPeerId);
                    break;
                case AdminCommandType.SaveArena:
                    HandleServerSaveArena(senderPeerId);
                    break;
            }
        }

        private void HandleServerToggleEditMode(ulong senderSteamId, long senderPeerId, string rawMapArg)
        {
            string trimmed = (rawMapArg ?? string.Empty).Trim();
            bool wantsExit = string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(trimmed, "exit", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(trimmed, "stop", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(trimmed, "0", StringComparison.OrdinalIgnoreCase);

            if (wantsExit)
            {
                EditingPeers.Remove(senderPeerId);
                EditingPeerSteamIds.Remove(senderPeerId);

                if (RoundStateMachine.Instance.TryGetSession(senderSteamId, out PlayerSessionState exitSession))
                {
                    exitSession.IsInArenaEditMode = false;
                }

                if (EditingPeers.Count == 0)
                {
                    ExitServerEditModeGlobal();
                }

                UnicastRpcBus.SendArenaEditorSync(senderPeerId, new ArenaEditorStatePacket
                {
                    Active = false,
                    ArenaName = _serverEditArena?.Name ?? string.Empty,
                    CenterX = _serverCenterX,
                    ElevationY = _serverElevationY,
                    CenterZ = _serverCenterZ,
                    StatusMessage = "Exited TTT Arena Editor."
                });

                SendEditorFeedback(senderPeerId, "Exited TTT Arena Editor. Normal round progression resumed.");
                return;
            }

            string safeName = BlueprintArenaLoader.SanitizeArenaFileName(trimmed);
            if (string.IsNullOrEmpty(safeName))
            {
                SendEditorFeedback(senderPeerId, "Invalid map name. Use letters, digits, '_' or '-' (e.g. /ttt_edit MySkyFort).");
                return;
            }

            _serverCenterX = TttConfig.Instance != null ? TttConfig.Instance.ArenaCenterX.Value : 0f;
            _serverElevationY = TttConfig.Instance != null ? TttConfig.Instance.ArenaElevationY.Value : TttConstants.ArenaElevationY;
            _serverCenterZ = TttConfig.Instance != null ? TttConfig.Instance.ArenaCenterZ.Value : 0f;

            IsServerEditModeActive = true;
            EditingPeers.Add(senderPeerId);
            EditingPeerSteamIds[senderPeerId] = senderSteamId;
            RoundStateMachine.Instance.IsArenaEditModePaused = true;
            HandleRoutedRpcFirewall.IsPeerInArenaEditMode = IsPeerEditing;

            if (RoundStateMachine.Instance.TryGetSession(senderSteamId, out PlayerSessionState editSession))
            {
                editSession.IsInArenaEditMode = true;
            }

            bool existed = BlueprintArenaLoader.ArenaExists(safeName);
            string loadNote;
            if (existed)
            {
                SkyArenaManager.Instance.InvalidateLoadedArenaKey();
                SkyArenaManager.Instance.EnsureArenaLoaded(safeName, _serverCenterX, _serverElevationY, _serverCenterZ);
                _serverEditArena = BlueprintArenaLoader.LoadArena(safeName);
                _serverEditArena.Name = safeName;
                SkyArenaManager.Instance.SetActiveArenaForEditor(_serverEditArena, _serverCenterX, _serverElevationY, _serverCenterZ);
                loadNote = $"Loaded existing arena '{safeName}' ({_serverEditArena.Pieces.Count} pieces).";
            }
            else
            {
                int tiles = SkyArenaManager.Instance.SpawnStarterPlatform(_serverCenterX, _serverElevationY, _serverCenterZ);
                _serverEditArena = new ArenaDefinition { Name = safeName };
                RefreshServerScannedPiecesAndValidate();
                SkyArenaManager.Instance.SetActiveArenaForEditor(_serverEditArena, _serverCenterX, _serverElevationY, _serverCenterZ);
                loadNote = $"Created new arena '{safeName}' with 16x16m starter platform ({tiles} tiles).";
            }

            SkyArenaManager.Instance.SetArenaPiecesRemovable(true);

            UnicastRpcBus.SendTeleportToSpawn(
                senderPeerId,
                _serverCenterX,
                _serverElevationY + 1.5f,
                _serverCenterZ,
                0f);

            string summary = RefreshServerScannedPiecesAndValidate();
            SyncEditorStateToPeer(senderPeerId, active: true, summary);
            SendEditorFeedback(senderPeerId, $"{loadNote} {summary}");
        }

        private void ExitServerEditModeGlobal()
        {
            SkyArenaManager.Instance.StampArenaPieceTagsInBounds(_serverCenterX, _serverElevationY, _serverCenterZ);

            EditingPeers.Clear();
            EditingPeerSteamIds.Clear();
            IsServerEditModeActive = false;
            RoundStateMachine.Instance.IsArenaEditModePaused = false;

            foreach (PlayerSessionState s in RoundStateMachine.Instance.Sessions.Values)
            {
                s.IsInArenaEditMode = false;
            }

            SkyArenaManager.Instance.SetArenaPiecesRemovable(false);
            SkyArenaManager.Instance.LockArenaPieces();
        }

        private void HandleServerPlaceEntityMarker(
            ulong senderSteamId,
            long senderPeerId,
            string kind,
            string extraArgs,
            float rpcX,
            float rpcY,
            float rpcZ,
            float rpcYaw)
        {
            if (!IsPeerEditing(senderPeerId) || _serverEditArena == null)
            {
                SendEditorFeedback(senderPeerId, "Enter edit mode first with /ttt_edit <MapName>.");
                return;
            }

            (float worldX, float worldY, float worldZ, float worldYaw) =
                ResolveAuthoritativeAdminPose(senderSteamId, senderPeerId, rpcX, rpcY, rpcZ, rpcYaw);

            float relX = worldX - _serverCenterX;
            float relY = worldY - _serverElevationY;
            float relZ = worldZ - _serverCenterZ;

            if (!ApplyMarkCommand(_serverEditArena, kind, extraArgs, relX, relY, relZ, worldYaw, out string feedback))
            {
                SendEditorFeedback(senderPeerId, feedback);
                return;
            }

            SkyArenaManager.Instance.SetActiveArenaForEditor(_serverEditArena, _serverCenterX, _serverElevationY, _serverCenterZ);
            string summary = RefreshServerScannedPiecesAndValidate();
            SyncEditorStateToPeer(senderPeerId, active: true, summary);
            SendEditorFeedback(senderPeerId, feedback);
        }

        private void HandleServerRemoveNearestMarker(
            ulong senderSteamId,
            long senderPeerId,
            float rpcX,
            float rpcY,
            float rpcZ)
        {
            if (!IsPeerEditing(senderPeerId) || _serverEditArena == null)
            {
                SendEditorFeedback(senderPeerId, "Enter edit mode first with /ttt_edit <MapName>.");
                return;
            }

            (float worldX, float worldY, float worldZ, _) =
                ResolveAuthoritativeAdminPose(senderSteamId, senderPeerId, rpcX, rpcY, rpcZ, 0f);

            float relX = worldX - _serverCenterX;
            float relY = worldY - _serverElevationY;
            float relZ = worldZ - _serverCenterZ;

            if (!RemoveNearestMarker(_serverEditArena, relX, relY, relZ, UnmarkRadiusMeters, out string feedback))
            {
                SendEditorFeedback(senderPeerId, feedback);
                return;
            }

            SkyArenaManager.Instance.SetActiveArenaForEditor(_serverEditArena, _serverCenterX, _serverElevationY, _serverCenterZ);
            string summary = RefreshServerScannedPiecesAndValidate();
            SyncEditorStateToPeer(senderPeerId, active: true, summary);
            SendEditorFeedback(senderPeerId, feedback);
        }

        private void HandleServerTagAimedPiece(
            long senderPeerId,
            string rawTag,
            float pieceX,
            float pieceY,
            float pieceZ)
        {
            if (!IsPeerEditing(senderPeerId) || _serverEditArena == null)
            {
                SendEditorFeedback(senderPeerId, "Enter edit mode first with /ttt_edit <MapName>.");
                return;
            }

            if (!IsValidPublicTrapTag(rawTag, out string cleanTag, out string rejectReason))
            {
                SendEditorFeedback(senderPeerId, rejectReason);
                return;
            }

            if (ZDOMan.instance == null || ZNetScene.instance == null)
            {
                SendEditorFeedback(senderPeerId, "World ZDO manager is unavailable.");
                return;
            }

            float dxCenter = pieceX - _serverCenterX;
            float dzCenter = pieceZ - _serverCenterZ;
            if (dxCenter * dxCenter + dzCenter * dzCenter > MaxArenaBoundaryMeters * MaxArenaBoundaryMeters ||
                Math.Abs(pieceY - _serverElevationY) > 120f)
            {
                SendEditorFeedback(senderPeerId, "Target piece is outside the active sky arena bounds.");
                return;
            }

            Vector3 targetPos = new Vector3(pieceX, pieceY, pieceZ);
            ZDO? bestZdo = null;
            string bestPrefabName = string.Empty;
            float bestDistSq = TagZdoMatchRadiusMeters * TagZdoMatchRadiusMeters;

            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo == null || !zdo.IsValid()) continue;
                if (ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid)) continue;

                float dSq = (zdo.GetPosition() - targetPos).sqrMagnitude;
                if (dSq > bestDistSq) continue;

                GameObject? prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
                if (prefab == null) continue;
                if (prefab.GetComponent<Piece>() == null && prefab.GetComponent<WearNTear>() == null) continue;

                bestDistSq = dSq;
                bestZdo = zdo;
                bestPrefabName = prefab.name;
            }

            if (bestZdo == null)
            {
                SendEditorFeedback(senderPeerId, "No arena building piece found at the aimed position.");
                return;
            }

            ApplyStructuralTagToZdo(bestZdo, cleanTag);
            SkyArenaManager.Instance.RegisterTaggedArenaZdo(cleanTag, bestZdo.m_uid);

            string summary = RefreshServerScannedPiecesAndValidate();
            SyncEditorStateToPeer(senderPeerId, active: true, summary);
            SendEditorFeedback(senderPeerId, $"Tagged '{bestPrefabName}' with structural tag '{cleanTag}'.");
        }

        /// <summary>
        /// Isolated ZDO mutation helper: writes ONLY allowlisted public structural keys (TttZdoKeys.ArenaPieceTag and TttZdoKeys.ArenaTrapTag).
        /// </summary>
        private static void ApplyStructuralTagToZdo(ZDO zdo, string cleanTag)
        {
            zdo.SetOwner(ZDOMan.GetSessionID());
            zdo.Set(TttZdoKeys.ArenaPieceTag, true);
            zdo.Set(TttZdoKeys.ArenaTrapTag, cleanTag);
        }

        private void HandleServerValidateArena(long senderPeerId)
        {
            if (!IsPeerEditing(senderPeerId) || _serverEditArena == null)
            {
                SendEditorFeedback(senderPeerId, "Enter edit mode first with /ttt_edit <MapName>.");
                return;
            }

            string summary = RefreshServerScannedPiecesAndValidate();
            SyncEditorStateToPeer(senderPeerId, active: true, summary);
            SendEditorFeedback(senderPeerId, summary);

            int reportLimit = Math.Min(6, _serverValidationErrors.Count);
            for (int i = 0; i < reportLimit; i++)
            {
                SendEditorFeedback(senderPeerId, $"  [{i + 1}] {_serverValidationErrors[i]}");
            }

            if (_serverValidationErrors.Count > reportLimit)
            {
                SendEditorFeedback(senderPeerId, $"  ...and {_serverValidationErrors.Count - reportLimit} more issue(s).");
            }
        }

        private void HandleServerSaveArena(long senderPeerId)
        {
            if (!IsPeerEditing(senderPeerId) || _serverEditArena == null)
            {
                SendEditorFeedback(senderPeerId, "Enter edit mode first with /ttt_edit <MapName>.");
                return;
            }

            SkyArenaManager.Instance.StampArenaPieceTagsInBounds(_serverCenterX, _serverElevationY, _serverCenterZ);
            string summary = RefreshServerScannedPiecesAndValidate();
            try
            {
                (string blueprintPath, string entitiesPath) = BlueprintArenaLoader.SaveArenaToConfigDir(_serverEditArena);
                SkyArenaManager.Instance.InvalidateLoadedArenaKey();

                // Refresh map rotation so newly exported custom arenas are immediately discoverable.
                var settings = RoundStateMachine.Instance.Settings;
                RoundStateMachine.Instance.MapRotation.Configure(
                    settings.ArenaRotation,
                    settings.RoundsPerArena,
                    settings.EnableMapVote);

                string status = _serverValidationErrors.Count == 0
                    ? $"SAVED '{_serverEditArena.Name}' (VALID, {_serverEditArena.Pieces.Count} pieces)!"
                    : $"SAVED DRAFT '{_serverEditArena.Name}' ({_serverEditArena.Pieces.Count} pieces, {_serverValidationErrors.Count} validation issue(s)).";

                SyncEditorStateToPeer(senderPeerId, active: true, $"{status} {summary}");
                SendEditorFeedback(senderPeerId, $"{status} Blueprint: {blueprintPath} | Entities: {entitiesPath}");
            }
            catch (Exception ex)
            {
                SendEditorFeedback(senderPeerId, $"Failed to save arena '{_serverEditArena.Name}': {ex.Message}");
            }
        }

        private string RefreshServerScannedPiecesAndValidate()
        {
            if (_serverEditArena == null)
            {
                _serverValidationErrors.Clear();
                return "No arena loaded.";
            }

            List<BlueprintPieceDef> scanned = SkyArenaManager.Instance.ScanArenaPiecesFromZdos(
                _serverCenterX,
                _serverElevationY,
                _serverCenterZ);

            _serverEditArena.Pieces.Clear();
            _serverEditArena.Pieces.AddRange(scanned);

            List<string> errors = BlueprintArenaLoader.ValidateArenaDefinition(_serverEditArena);
            _serverValidationErrors.Clear();
            _serverValidationErrors.AddRange(errors);

            return BuildCompactStatusSummary(_serverEditArena, _serverValidationErrors);
        }

        private static string BuildCompactStatusSummary(ArenaDefinition arena, List<string> errors)
        {
            string header = errors.Count == 0
                ? "VALID (0 errors)"
                : $"{errors.Count} issue(s)";

            return $"{header} | P:{arena.Pieces.Count} S:{arena.PlayerSpawns.Count}/16 W:{arena.WeaponSpawns.Count}/20 A:{arena.AmmoSpawns.Count}/16 T:{arena.Testers.Count}/1 B:{arena.TraitorButtons.Count}/1";
        }

        private void SyncEditorStateToPeer(long peerId, bool active, string statusMessage)
        {
            UnicastRpcBus.SendArenaEditorSync(peerId, new ArenaEditorStatePacket
            {
                Active = active,
                ArenaName = _serverEditArena?.Name ?? string.Empty,
                CenterX = _serverCenterX,
                ElevationY = _serverElevationY,
                CenterZ = _serverCenterZ,
                StatusMessage = statusMessage ?? string.Empty
            });
        }

        private static void SendEditorFeedback(long peerId, string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            UnicastRpcBus.SendReceiveChat(peerId, ChatChannel.System, "ArenaEditor", 0, message);
        }

        private (float x, float y, float z, float yaw) ResolveAuthoritativeAdminPose(
            ulong senderSteamId,
            long senderPeerId,
            float rpcX,
            float rpcY,
            float rpcZ,
            float rpcYaw)
        {
            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                if (!ZNet.instance.IsDedicated() &&
                    !GUIManager.IsHeadless() &&
                    senderPeerId == ZRoutedRpc.instance.GetServerPeerID() &&
                    Player.m_localPlayer != null)
                {
                    Vector3 lp = Player.m_localPlayer.transform.position;
                    return (lp.x, lp.y, lp.z, Player.m_localPlayer.transform.eulerAngles.y);
                }

                ZNetPeer? peer = ZNet.instance.GetPeer(senderPeerId);
                if (peer != null && peer.m_characterID != ZDOID.None && ZDOMan.instance != null)
                {
                    ZDO? charZdo = ZDOMan.instance.GetZDO(peer.m_characterID);
                    if (charZdo != null && charZdo.IsValid())
                    {
                        Vector3 zp = charZdo.GetPosition();
                        float zYaw = charZdo.GetRotation().eulerAngles.y;
                        return (zp.x, zp.y, zp.z, zYaw);
                    }
                }
            }

            if (RoundStateMachine.Instance.TryGetSession(senderSteamId, out PlayerSessionState session))
            {
                return (session.LastX, session.LastY, session.LastZ, rpcYaw);
            }

            return (rpcX, rpcY, rpcZ, rpcYaw);
        }

        private void HandleClientArenaEditorSync(ArenaEditorStatePacket pkt)
        {
            if (pkt == null) return;

            LocalEditModeActive = pkt.Active;
            _clientArenaName = pkt.ArenaName ?? string.Empty;
            _clientCenterX = pkt.CenterX;
            _clientElevationY = pkt.ElevationY;
            _clientCenterZ = pkt.CenterZ;
            _clientStatusMessage = pkt.StatusMessage ?? string.Empty;

            Player? local = Player.m_localPlayer;
            if (pkt.Active)
            {
                if (local != null)
                {
                    EnsureLocalHammer(local);
                    local.SetNoPlacementCost(true);
                    local.m_noPlacementCost = true;
                    _pendingHammerGrant = false;
                }
                else
                {
                    _pendingHammerGrant = true;
                }

                SkyArenaManager.Instance.SetArenaPiecesRemovable(true);

                // On listen-host, use the live server definition directly; on remote clients, seed preview from loader.
                if (ZNet.instance != null && ZNet.instance.IsServer() && _serverEditArena != null)
                {
                    _clientEditArena = _serverEditArena;
                }
                else if (_clientEditArena == null ||
                         !string.Equals(_clientEditArena.Name, _clientArenaName, StringComparison.OrdinalIgnoreCase))
                {
                    _clientEditArena = BlueprintArenaLoader.ArenaExists(_clientArenaName)
                        ? BlueprintArenaLoader.LoadArena(_clientArenaName)
                        : new ArenaDefinition { Name = _clientArenaName };
                }

                _nextClientValidationRefreshTime = 0f;
                TttHudOverlay.NotifyToast($"Arena Editor ON: {_clientArenaName} (Hammer + NoCost)", 4.0f);
            }
            else
            {
                if (local != null)
                {
                    local.SetNoPlacementCost(false);
                    local.m_noPlacementCost = false;
                }

                SkyArenaManager.Instance.SetArenaPiecesRemovable(false);
                _clientEditArena = null;
                _clientValidationErrors.Clear();
                _pendingHammerGrant = false;
                TttHudOverlay.NotifyToast("Arena Editor OFF", 3.0f);
            }
        }

        private void MirrorRemoteClientMarkPreview(string kind, string extraArgs)
        {
            if (!LocalEditModeActive || _clientEditArena == null) return;
            if (ZNet.instance != null && ZNet.instance.IsServer()) return;

            Player? local = Player.m_localPlayer;
            if (local == null) return;

            Vector3 pos = local.transform.position;
            ApplyMarkCommand(
                _clientEditArena,
                kind,
                extraArgs,
                pos.x - _clientCenterX,
                pos.y - _clientElevationY,
                pos.z - _clientCenterZ,
                local.transform.eulerAngles.y,
                out _);
            _nextClientValidationRefreshTime = 0f;
        }

        private void MirrorRemoteClientUnmarkPreview()
        {
            if (!LocalEditModeActive || _clientEditArena == null) return;
            if (ZNet.instance != null && ZNet.instance.IsServer()) return;

            Player? local = Player.m_localPlayer;
            if (local == null) return;

            Vector3 pos = local.transform.position;
            RemoveNearestMarker(
                _clientEditArena,
                pos.x - _clientCenterX,
                pos.y - _clientElevationY,
                pos.z - _clientCenterZ,
                UnmarkRadiusMeters,
                out _);
            _nextClientValidationRefreshTime = 0f;
        }

        private static void EnsureLocalHammer(Player local)
        {
            Inventory? inv = local.GetInventory();
            if (inv == null) return;

            if (inv.GetItem("Hammer", -1, isPrefabName: true) != null || inv.HaveItem("$item_hammer", false))
            {
                return;
            }

            GameObject? hammerPrefab = ObjectDB.instance != null
                ? ObjectDB.instance.GetItemPrefab("Hammer")
                : null;
            if (hammerPrefab == null && ZNetScene.instance != null)
            {
                hammerPrefab = ZNetScene.instance.GetPrefab("Hammer");
            }

            if (hammerPrefab != null)
            {
                inv.AddItem(hammerPrefab, 1);
            }
        }

        private void Update()
        {
            if (!LocalEditModeActive) return;

            Player? local = Player.m_localPlayer;
            if (local != null)
            {
                if (_pendingHammerGrant)
                {
                    EnsureLocalHammer(local);
                    _pendingHammerGrant = false;
                }

                if (!local.m_noPlacementCost)
                {
                    local.SetNoPlacementCost(true);
                    local.m_noPlacementCost = true;
                }
            }

            if (Time.unscaledTime < _nextClientValidationRefreshTime) return;
            _nextClientValidationRefreshTime = Time.unscaledTime + LiveValidationRefreshSeconds;

            ArenaDefinition? activeDef = GetActiveClientPreviewArena();
            if (activeDef == null) return;

            if (ZNet.instance != null && ZNet.instance.IsServer() && _serverEditArena != null)
            {
                _clientStatusMessage = RefreshServerScannedPiecesAndValidate();
                _clientValidationErrors.Clear();
                _clientValidationErrors.AddRange(_serverValidationErrors);
            }
            else
            {
                List<BlueprintPieceDef> scanned = SkyArenaManager.Instance.ScanArenaPiecesFromZdos(
                    _clientCenterX,
                    _clientElevationY,
                    _clientCenterZ);
                activeDef.Pieces.Clear();
                activeDef.Pieces.AddRange(scanned);

                List<string> errors = BlueprintArenaLoader.ValidateArenaDefinition(activeDef);
                _clientValidationErrors.Clear();
                _clientValidationErrors.AddRange(errors);
            }
        }

        private ArenaDefinition? GetActiveClientPreviewArena()
        {
            if (ZNet.instance != null && ZNet.instance.IsServer() && _serverEditArena != null)
            {
                return _serverEditArena;
            }

            return _clientEditArena;
        }

        private void OnGUI()
        {
            if (GUIManager.IsHeadless() || !LocalEditModeActive) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            Camera? cam = Utils.GetMainCamera();
            ArenaDefinition? arena = GetActiveClientPreviewArena();
            EnsureGuiStyles();

            Matrix4x4 prevMatrix = TttUiScale.BeginGuiScale(out float virtualWidth, out float virtualHeight, out float scale);
            try
            {
                if (cam != null && arena != null)
                {
                    DrawEntityGizmos(cam, arena, virtualWidth, virtualHeight, scale);
                }

                DrawChecklistHud(arena, virtualWidth);
            }
            finally
            {
                TttUiScale.EndGuiScale(prevMatrix);
            }
        }

        private void DrawEntityGizmos(Camera cam, ArenaDefinition arena, float virtualWidth, float virtualHeight, float scale)
        {
            Vector3 origin = new Vector3(_clientCenterX, _clientElevationY, _clientCenterZ);

            for (int i = 0; i < arena.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef s = arena.PlayerSpawns[i];
                DrawWorldMarker(
                    cam,
                    origin + new Vector3(s.X, s.Y + 0.8f, s.Z),
                    $"[SPAWN #{i + 1}]",
                    new Color(0.25f, 1.0f, 0.45f, 0.95f),
                    virtualWidth,
                    virtualHeight,
                    scale);
            }

            for (int i = 0; i < arena.WeaponSpawns.Count; i++)
            {
                LootMarkerDef w = arena.WeaponSpawns[i];
                DrawWorldMarker(
                    cam,
                    origin + new Vector3(w.X, w.Y + 0.6f, w.Z),
                    $"[WEAPON #{i + 1} w={w.Weight:F1}]",
                    new Color(0.25f, 0.85f, 1.0f, 0.95f),
                    virtualWidth,
                    virtualHeight,
                    scale);
            }

            for (int i = 0; i < arena.AmmoSpawns.Count; i++)
            {
                LootMarkerDef a = arena.AmmoSpawns[i];
                DrawWorldMarker(
                    cam,
                    origin + new Vector3(a.X, a.Y + 0.5f, a.Z),
                    $"[AMMO #{i + 1} w={a.Weight:F1}]",
                    new Color(1.0f, 0.9f, 0.25f, 0.95f),
                    virtualWidth,
                    virtualHeight,
                    scale);
            }

            for (int i = 0; i < arena.Testers.Count; i++)
            {
                TesterEntityDef t = arena.Testers[i];
                DrawWorldMarker(
                    cam,
                    origin + new Vector3(t.X, t.Y + 1.2f, t.Z),
                    $"[TESTER: {t.Id} r={t.Radius:F1}m]",
                    new Color(0.95f, 0.4f, 1.0f, 1.0f),
                    virtualWidth,
                    virtualHeight,
                    scale);
            }

            for (int i = 0; i < arena.TraitorButtons.Count; i++)
            {
                TraitorButtonDef b = arena.TraitorButtons[i];
                string tagPart = string.IsNullOrEmpty(b.TargetTag) ? string.Empty : $" -> {b.TargetTag}";
                DrawWorldMarker(
                    cam,
                    origin + new Vector3(b.PosX, b.PosY + 0.9f, b.PosZ),
                    $"[BTN #{b.ButtonId}: {b.Action}{tagPart}]",
                    new Color(1.0f, 0.35f, 0.2f, 1.0f),
                    virtualWidth,
                    virtualHeight,
                    scale);
            }
        }

        private void DrawWorldMarker(
            Camera cam,
            Vector3 worldPos,
            string label,
            Color color,
            float virtualWidth,
            float virtualHeight,
            float scale)
        {
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            if (screenPos.z <= 0.1f || screenPos.z > 90f) return;

            float guiX = screenPos.x / scale;
            float guiY = (Screen.height - screenPos.y) / scale;
            if (guiX < -100f || guiX > virtualWidth + 100f || guiY < -40f || guiY > virtualHeight + 40f)
            {
                return;
            }

            Color prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.Label(new Rect(guiX - 109f, guiY - 11f, 220f, 24f), label, _gizmoStyle);
            GUI.color = color;
            GUI.Label(new Rect(guiX - 110f, guiY - 12f, 220f, 24f), label, _gizmoStyle);
            GUI.color = prev;
        }

        private void DrawChecklistHud(ArenaDefinition? arena, float virtualWidth)
        {
            const float width = 360f;
            float x = virtualWidth - width - 16f;
            float y = 16f;

            var sb = new StringBuilder(512);
            if (arena != null)
            {
                float spanX = 0f;
                float spanZ = 0f;
                if (arena.Pieces.Count > 0)
                {
                    float minX = float.MaxValue, maxX = float.MinValue;
                    float minZ = float.MaxValue, maxZ = float.MinValue;
                    for (int i = 0; i < arena.Pieces.Count; i++)
                    {
                        BlueprintPieceDef p = arena.Pieces[i];
                        if (p.PosX < minX) minX = p.PosX;
                        if (p.PosX > maxX) maxX = p.PosX;
                        if (p.PosZ < minZ) minZ = p.PosZ;
                        if (p.PosZ > maxZ) maxZ = p.PosZ;
                    }

                    spanX = maxX - minX;
                    spanZ = maxZ - minZ;
                }

                sb.AppendLine($"Pieces: {arena.Pieces.Count}  |  Footprint: {spanX:F0}m x {spanZ:F0}m (min 64x54)");
                sb.AppendLine($"Spawns:  {arena.PlayerSpawns.Count,2} / 16+   |  Weapons: {arena.WeaponSpawns.Count,2} / 20+");
                sb.AppendLine($"Ammo:    {arena.AmmoSpawns.Count,2} / 16+   |  Testers: {arena.Testers.Count,2} / 1+");
                sb.AppendLine($"Buttons: {arena.TraitorButtons.Count,2} / 1+");

                if (_clientValidationErrors.Count == 0)
                {
                    sb.AppendLine("Validation: READY (0 errors)");
                }
                else
                {
                    sb.AppendLine($"Validation: {_clientValidationErrors.Count} issue(s)");
                    int shown = Math.Min(3, _clientValidationErrors.Count);
                    for (int i = 0; i < shown; i++)
                    {
                        string err = _clientValidationErrors[i];
                        if (err.Length > 52) err = err.Substring(0, 49) + "...";
                        sb.Append(" • ").AppendLine(err);
                    }
                }
            }
            else if (!string.IsNullOrEmpty(_clientStatusMessage))
            {
                sb.AppendLine(_clientStatusMessage);
            }

            float height = 195f;
            if (_clientValidationErrors.Count > 0)
            {
                height += Math.Min(3, _clientValidationErrors.Count) * 16f;
            }

            Rect panelRect = new Rect(x, y, width, height);
            Color prev = GUI.color;

            if (_panelBgTex != null)
            {
                GUI.DrawTexture(panelRect, _panelBgTex);
            }

            GUI.color = _clientValidationErrors.Count == 0
                ? new Color(0.35f, 1.0f, 0.55f, 1.0f)
                : new Color(1.0f, 0.82f, 0.3f, 1.0f);
            GUI.Label(
                new Rect(x + 12f, y + 8f, width - 24f, 24f),
                $"TTT ARENA EDITOR — {_clientArenaName}",
                _panelHeaderStyle);

            GUI.color = new Color(0.92f, 0.95f, 1.0f, 0.96f);
            GUI.Label(new Rect(x + 12f, y + 34f, width - 24f, height - 62f), sb.ToString(), _panelBodyStyle);

            GUI.color = new Color(0.7f, 0.8f, 0.92f, 0.9f);
            GUI.Label(
                new Rect(x + 12f, y + height - 26f, width - 24f, 22f),
                "/ttt_mark | /ttt_unmark | /ttt_tag | /ttt_validate | /ttt_save | /ttt_edit off",
                _panelFooterStyle);

            GUI.color = prev;
        }

        private void EnsureGuiStyles()
        {
            if (_panelBgTex == null)
            {
                _panelBgTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _panelBgTex.SetPixel(0, 0, new Color(0.06f, 0.08f, 0.12f, 0.82f));
                _panelBgTex.Apply();
            }

            if (_gizmoStyle == null)
            {
                _gizmoStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 12,
                    fontStyle = FontStyle.Bold
                };
            }

            if (_panelHeaderStyle == null)
            {
                _panelHeaderStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 14,
                    fontStyle = FontStyle.Bold
                };
            }

            if (_panelBodyStyle == null)
            {
                _panelBodyStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperLeft,
                    fontSize = 12,
                    wordWrap = true
                };
            }

            if (_panelFooterStyle == null)
            {
                _panelFooterStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 10
                };
            }
        }
    }
}
