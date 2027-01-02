using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;

namespace ValheimTTT.Server
{
    /// <summary>
    /// Server-authenticated admin console commands:
    /// ttt_bots, ttt_clearbots, ttt_map, ttt_forcerole, ttt_addcredits,
    /// ttt_preset, ttt_config, ttt_round, ttt_mode, ttt_mutator, ttt_enable.
    /// Non-admin clients are strictly rejected server-side with "Admin permission required.".
    /// </summary>
    public static class TttAdminCommands
    {
        public const string PermissionDeniedMessage = "Admin permission required.";

        public static event Action? OnLocalOpenMenuRequested;

        private static bool _rpcSubscribed;
        private static bool _commandsRegistered;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsDedicatedOrHeadlessSafe(ZNet znet)
        {
            return znet.IsDedicated() || Jotunn.Managers.GUIManager.IsHeadless();
        }

        /// <summary>
        /// Pure-C# admin permission evaluator (zero Unity/Valheim runtime dependencies).
        /// Returns true ONLY when the caller is the local listen-host peer (non-dedicated) OR appears in m_adminList.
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
        /// Authoritative server-side admin check.
        /// Grants access ONLY to the listen-host local peer (!IsDedicated && senderPeerId == serverPeerId)
        /// or a peer whose ID/socket hostname is present in ZNet.instance.m_adminList.
        /// </summary>
        public static bool IsAuthorizedAdmin(long senderPeerId, ulong steamId)
        {
            ZNet? znet = ZNet.instance;
            ZRoutedRpc? routedRpc = ZRoutedRpc.instance;
            if (znet == null || routedRpc == null)
            {
                return false;
            }

            bool isDedicated = IsDedicatedOrHeadlessSafe(znet);
            long serverPeerId = routedRpc.GetServerPeerID();
            if (!isDedicated && senderPeerId == serverPeerId)
            {
                return EvaluateAdminPermission(isDedicated: false, senderPeerId, serverPeerId, inAdminList: false);
            }

            bool inAdminList = false;
            SyncedList? adminList = znet.m_adminList;

            ZNetPeer? peer = znet.GetPeer(senderPeerId);
            if (peer != null)
            {
                string? hostName = peer.m_socket?.GetHostName();
                if (!string.IsNullOrWhiteSpace(hostName))
                {
                    if (znet.IsAdmin(hostName) || (adminList != null && adminList.Contains(hostName)))
                    {
                        inAdminList = true;
                    }
                    else if (adminList != null)
                    {
                        string stripped = SteamIdResolver.StripSteamPrefix(hostName);
                        if (!string.IsNullOrEmpty(stripped) &&
                            (adminList.Contains(stripped) || adminList.Contains("Steam_" + stripped)))
                        {
                            inAdminList = true;
                        }
                    }
                }
            }

            if (!inAdminList && steamId != 0UL && adminList != null)
            {
                ulong sid = steamId;
                string rawId = sid.ToString(CultureInfo.InvariantCulture);
                if (adminList.Contains(rawId) || adminList.Contains("Steam_" + rawId))
                {
                    inAdminList = true;
                }
            }

            return EvaluateAdminPermission(isDedicated, senderPeerId, serverPeerId, inAdminList);
        }

        public static void Register()
        {
            if (!_rpcSubscribed)
            {
                _rpcSubscribed = true;
                UnicastRpcBus.OnServerAdminCommand -= HandleServerAdminCommand;
                UnicastRpcBus.OnServerAdminCommand += HandleServerAdminCommand;
            }

            if (RoundStateMachine.IsValheimAssemblyAvailable())
            {
                TryRegisterIfTerminalReadySafe();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryRegisterIfTerminalReadySafe()
        {
            if (Terminal.m_terminalInitialized)
            {
                RegisterTerminalCommandsSafe();
            }
        }

        [HarmonyPatch(typeof(Terminal), "InitTerminal")]
        private static class TerminalInitPatch
        {
            [HarmonyPostfix]
            private static void Postfix()
            {
                _commandsRegistered = false;
                RegisterTerminalCommandsSafe();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RegisterTerminalCommandsSafe()
        {
            if (_commandsRegistered)
            {
                return;
            }

            _commandsRegistered = true;

            _ = new Terminal.ConsoleCommand(
                "ttt_bots",
                "Spawn 0-15 ValheimTTT test bots (ttt_bots <count>). Admin only.",
                args =>
                {
                    string arg1 = args.Length >= 2 ? args[1] : string.Empty;
                    DispatchCommandFromConsole(args.Context, AdminCommandType.SpawnBots, arg1, string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_clearbots",
                "Remove all spawned ValheimTTT test bots. Admin only.",
                args =>
                {
                    DispatchCommandFromConsole(args.Context, AdminCommandType.ClearBots, string.Empty, string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_map",
                "Switch active ValheimTTT arena and start Prep (ttt_map <arenaName>). Admin only.",
                args =>
                {
                    string arg1 = args.Length >= 2 ? args[1] : string.Empty;
                    DispatchCommandFromConsole(args.Context, AdminCommandType.SetMap, arg1, string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_here",
                "Start an Open-World TTT match anchored at your current ground position (ttt_here [radius]). Admin only.",
                args =>
                {
                    string radiusArg = args.Length >= 2 ? args[1] : string.Empty;
                    DispatchCommandFromConsole(args.Context, AdminCommandType.SetMap, ValheimTTT.Arena.TttGroundedSiteLocator.OpenWorldHere, radiusArg);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_forcerole",
                "Force a player's TTT role (ttt_forcerole <role> [target]). Admin only.",
                args =>
                {
                    string arg1 = args.Length >= 2 ? args[1] : string.Empty;
                    string arg2 = args.Length >= 3 ? JoinTrailingArgs(args.Args, 2) : string.Empty;
                    DispatchCommandFromConsole(args.Context, AdminCommandType.ForceRole, arg1, arg2);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_addcredits",
                "Add shop credits to a player (ttt_addcredits <amount> [target]). Admin only.",
                args =>
                {
                    string arg1 = args.Length >= 2 ? args[1] : string.Empty;
                    string arg2 = args.Length >= 3 ? JoinTrailingArgs(args.Args, 2) : string.Empty;
                    DispatchCommandFromConsole(args.Context, AdminCommandType.AddCredits, arg1, arg2);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_preset",
                "List or apply a TTT ruleset preset (ttt_preset [list|Classic|CasualParty|CompetitiveHardcore|Chaos]). Admin only.",
                args =>
                {
                    string arg1 = args.Length >= 2 ? args[1] : "list";
                    DispatchCommandFromConsole(args.Context, AdminCommandType.ApplyPreset, arg1, string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_config",
                "Inspect or modify server TTT config live (ttt_config <list|get <key>|set <key> <value>|reload|reset>). Admin only.",
                args =>
                {
                    string sub = args.Length >= 2 ? args[1] : "list";
                    string rest = args.Length >= 3 ? JoinTrailingArgs(args.Args, 2) : string.Empty;
                    AdminCommandType cmdType = string.Equals(sub, "reload", StringComparison.OrdinalIgnoreCase)
                        ? AdminCommandType.ReloadConfig
                        : AdminCommandType.SetConfig;
                    DispatchCommandFromConsole(args.Context, cmdType, sub, rest);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_round",
                "Control active round lifecycle (ttt_round <restart|end [innocents|traitors|draw]|pause|resume>). Admin only.",
                args =>
                {
                    string arg1 = args.Length >= 2 ? args[1] : string.Empty;
                    string arg2 = args.Length >= 3 ? JoinTrailingArgs(args.Args, 2) : string.Empty;
                    DispatchCommandFromConsole(args.Context, AdminCommandType.ControlRound, arg1, arg2);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_mode",
                "Switch active TTT game mode and start Prep (ttt_mode <ClassicTtt|Murder|Infection|Hunter|Duel|JackalHunt>). Admin only.",
                args =>
                {
                    string arg1 = args.Length >= 2 ? args[1] : string.Empty;
                    DispatchCommandFromConsole(args.Context, AdminCommandType.SetGameMode, arg1, string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_eclipse",
                "Trigger Fenrir Eclipse blackout sabotage during an active round. Admin/Traitor only.",
                args =>
                {
                    DispatchCommandFromConsole(args.Context, AdminCommandType.ControlRound, "eclipse", string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_fog",
                "Unleash a 20s Odin's Raven Fog Bank over the arena (living Traitors, 60s cooldown).",
                args =>
                {
                    DispatchCommandFromConsole(args.Context, AdminCommandType.ControlRound, "fog", string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_mutator",
                "Set round mutator for next/active round (ttt_mutator <None|GoldenCrossbowsOnly|LowGravityValkyrieLeap|NiflheimDenseMist|DoubleTraitorsParanoia|SpeedHaste|AshlandsCinderStorm|ForsakenEikthyrRush|DraugrValkyriePact>). Admin only.",
                args =>
                {
                    string arg1 = args.Length >= 2 ? JoinTrailingArgs(args.Args, 1) : string.Empty;
                    DispatchCommandFromConsole(args.Context, AdminCommandType.SetMutator, arg1, string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_enable",
                "Force-activate ValheimTTT on the current world for this session. Admin only.",
                args =>
                {
                    DispatchCommandFromConsole(args.Context, AdminCommandType.EnableWorldTtt, string.Empty, string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_disable",
                "Deactivate ValheimTTT on the current world, stop rounds, and restore survival state. Admin only.",
                args =>
                {
                    DispatchCommandFromConsole(args.Context, AdminCommandType.EnableWorldTtt, "disable", string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_stop",
                "Alias for ttt_disable: deactivate ValheimTTT and restore survival state. Admin only.",
                args =>
                {
                    DispatchCommandFromConsole(args.Context, AdminCommandType.EnableWorldTtt, "disable", string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_start",
                "Enable ValheimTTT on the current world and start a round into Prep immediately. Admin only.",
                args =>
                {
                    DispatchCommandFromConsole(args.Context, AdminCommandType.EnableWorldTtt, "start", string.Empty);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);

            _ = new Terminal.ConsoleCommand(
                "ttt_profile",
                "Manage ValheimTTT rule + balance profiles (ttt_profile <save <name>|load <name>|list|reset>). Admin only.",
                args =>
                {
                    string arg1 = args.Length >= 2 ? args[1] : "list";
                    string arg2 = args.Length >= 3 ? JoinTrailingArgs(args.Args, 2) : string.Empty;
                    DispatchCommandFromConsole(args.Context, AdminCommandType.ManageProfile, arg1, arg2);
                },
                isCheat: false,
                isNetwork: false,
                onlyServer: false);
        }

        /// <summary>
        /// Parses and executes a Valheim chat slash command (/ttt &lt;subcommand&gt; [args] or /ttt_&lt;cmd&gt;)
        /// so players can control TTT or open the [F6] Host Menu without enabling -console / F5.
        /// Returns true if the message was a TTT chat command and should be consumed.
        /// </summary>
        public static bool TryExecuteChatCommand(string rawText, Action<string> reply)
        {
            if (!TryParseChatCommand(
                    rawText,
                    out bool isMenuCommand,
                    out bool isHelpCommand,
                    out AdminCommandType cmd,
                    out string arg1,
                    out string arg2))
            {
                return false;
            }

            if (isHelpCommand)
            {
                reply?.Invoke(
                    "TTT commands: /ttt menu | enable | disable | stop | start | here [radius] | bots <n> | preset <p> | mode <m> | mutator <m> | map <name> | forcerole <role> [player] | fog | eclipse | round <restart|end|pause|resume> | config <list|get|set|reload|reset> | profile <save|load|list|reset> [name]");
                return true;
            }

            if (isMenuCommand)
            {
                OnLocalOpenMenuRequested?.Invoke();
                reply?.Invoke("Toggled ValheimTTT Host Menu [F6].");
                return true;
            }

            if (RoundStateMachine.IsValheimAssemblyAvailable())
            {
                DispatchChatCommandLiveSafe(cmd, arg1, arg2, reply);
                return true;
            }

            (_, string msg) = ExecuteServerAdminCommandCore(
                RoundStateMachine.Instance,
                0UL,
                cmd,
                arg1,
                arg2);
            reply?.Invoke(msg);
            return true;
        }

        internal static bool TryParseChatCommand(
            string? rawText,
            out bool isMenuCommand,
            out bool isHelpCommand,
            out AdminCommandType cmd,
            out string arg1,
            out string arg2)
        {
            isMenuCommand = false;
            isHelpCommand = false;
            cmd = AdminCommandType.EnableWorldTtt;
            arg1 = string.Empty;
            arg2 = string.Empty;

            if (string.IsNullOrWhiteSpace(rawText))
            {
                return false;
            }

            string trimmed = rawText!.Trim();
            if (!trimmed.StartsWith("/ttt", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string[] tokens = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                return false;
            }

            string head = tokens[0].ToLowerInvariant();
            string sub;
            int argStartIdx;

            if (head == "/ttt")
            {
                if (tokens.Length < 2)
                {
                    isHelpCommand = true;
                    return true;
                }

                sub = tokens[1].ToLowerInvariant();
                argStartIdx = 2;
            }
            else if (head.StartsWith("/ttt_", StringComparison.Ordinal))
            {
                sub = head.Substring("/ttt_".Length);
                argStartIdx = 1;
            }
            else
            {
                return false;
            }

            string firstArg = argStartIdx < tokens.Length ? tokens[argStartIdx] : string.Empty;
            string secondArg = (argStartIdx + 1) < tokens.Length ? JoinTrailingArgs(tokens, argStartIdx + 1) : string.Empty;
            string allArgs = argStartIdx < tokens.Length ? JoinTrailingArgs(tokens, argStartIdx) : string.Empty;

            switch (sub)
            {
                case "help":
                case "?":
                    isHelpCommand = true;
                    return true;

                case "menu":
                case "ui":
                case "hostmenu":
                    isMenuCommand = true;
                    return true;

                case "enable":
                    cmd = AdminCommandType.EnableWorldTtt;
                    arg1 = string.Empty;
                    arg2 = string.Empty;
                    return true;

                case "disable":
                case "stop":
                    cmd = AdminCommandType.EnableWorldTtt;
                    arg1 = "disable";
                    arg2 = string.Empty;
                    return true;

                case "start":
                    cmd = AdminCommandType.EnableWorldTtt;
                    arg1 = "start";
                    arg2 = string.Empty;
                    return true;

                case "bots":
                    if (string.Equals(firstArg, "clear", StringComparison.OrdinalIgnoreCase))
                    {
                        cmd = AdminCommandType.ClearBots;
                        arg1 = string.Empty;
                    }
                    else
                    {
                        cmd = AdminCommandType.SpawnBots;
                        arg1 = firstArg;
                    }
                    return true;

                case "clearbots":
                    cmd = AdminCommandType.ClearBots;
                    return true;

                case "preset":
                    cmd = AdminCommandType.ApplyPreset;
                    arg1 = string.IsNullOrEmpty(firstArg) ? "list" : firstArg;
                    return true;

                case "mode":
                    cmd = AdminCommandType.SetGameMode;
                    arg1 = firstArg;
                    return true;

                case "mutator":
                    cmd = AdminCommandType.SetMutator;
                    arg1 = allArgs;
                    return true;

                case "map":
                    cmd = AdminCommandType.SetMap;
                    arg1 = firstArg;
                    arg2 = secondArg;
                    return true;

                case "here":
                    cmd = AdminCommandType.SetMap;
                    arg1 = ValheimTTT.Arena.TttGroundedSiteLocator.OpenWorldHere;
                    arg2 = firstArg;
                    return true;

                case "round":
                    cmd = AdminCommandType.ControlRound;
                    arg1 = firstArg;
                    arg2 = secondArg;
                    return true;

                case "config":
                    string cfgSub = string.IsNullOrEmpty(firstArg) ? "list" : firstArg;
                    cmd = string.Equals(cfgSub, "reload", StringComparison.OrdinalIgnoreCase)
                        ? AdminCommandType.ReloadConfig
                        : AdminCommandType.SetConfig;
                    arg1 = cfgSub;
                    arg2 = secondArg;
                    return true;

                case "forcerole":
                    cmd = AdminCommandType.ForceRole;
                    arg1 = firstArg;
                    arg2 = secondArg;
                    return true;

                case "addcredits":
                    cmd = AdminCommandType.AddCredits;
                    arg1 = firstArg;
                    arg2 = secondArg;
                    return true;

                case "eclipse":
                    cmd = AdminCommandType.ControlRound;
                    arg1 = "eclipse";
                    arg2 = string.Empty;
                    return true;

                case "fog":
                case "ravenfog":
                    cmd = AdminCommandType.ControlRound;
                    arg1 = "fog";
                    arg2 = string.Empty;
                    return true;

                case "profile":
                    cmd = AdminCommandType.ManageProfile;
                    arg1 = string.IsNullOrEmpty(firstArg) ? "list" : firstArg;
                    arg2 = secondArg;
                    return true;

                default:
                    isHelpCommand = true;
                    return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DispatchChatCommandLiveSafe(
            AdminCommandType cmd,
            string arg1,
            string arg2,
            Action<string>? reply)
        {
            ZNet? znet = ZNet.instance;
            ZRoutedRpc? routedRpc = ZRoutedRpc.instance;

            if (znet == null || routedRpc == null)
            {
                reply?.Invoke("Must be in an active world to run TTT commands.");
                return;
            }

            Vector3 pos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
            float yaw = Player.m_localPlayer != null ? Player.m_localPlayer.transform.eulerAngles.y : 0f;

            if (cmd == AdminCommandType.ControlRound &&
                string.Equals(arg1, "fog", StringComparison.OrdinalIgnoreCase) &&
                !znet.IsServer())
            {
                // Route through TTT_SpecialGadget so any living non-admin Traitor can trigger /ttt_fog.
                UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.TriggerRavenFog, 0UL, pos.x, pos.y, pos.z);
                return;
            }

            if (znet.IsServer())
            {
                long serverPeerId = routedRpc.GetServerPeerID();
                ulong localSteamId = SteamIdResolver.ResolveFromPeerId(serverPeerId);
                (_, string msg) = ExecuteServerAdminCommandCore(
                    RoundStateMachine.Instance,
                    localSteamId,
                    cmd,
                    arg1,
                    arg2,
                    botManager: null,
                    anchorPos: (pos.x, pos.y, pos.z));
                reply?.Invoke(msg);
                return;
            }

            UnicastRpcBus.SendAdminCommand(cmd, arg1, arg2, pos.x, pos.y, pos.z, yaw);
        }

        private static string JoinTrailingArgs(string[]? args, int startIndex)
        {
            if (args == null || startIndex >= args.Length)
            {
                return string.Empty;
            }

            return string.Join(" ", args, startIndex, args.Length - startIndex).Trim();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DispatchCommandFromConsole(
            Terminal? context,
            AdminCommandType cmd,
            string arg1,
            string arg2)
        {
            ZNet? znet = ZNet.instance;
            ZRoutedRpc? routedRpc = ZRoutedRpc.instance;

            if (znet == null || routedRpc == null)
            {
                context?.AddString("[ValheimTTT] Must be in an active world to run TTT admin commands.");
                return;
            }

            Vector3 pos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
            float yaw = Player.m_localPlayer != null ? Player.m_localPlayer.transform.eulerAngles.y : 0f;

            if (cmd == AdminCommandType.ControlRound &&
                string.Equals(arg1, "fog", StringComparison.OrdinalIgnoreCase) &&
                !znet.IsServer())
            {
                UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.TriggerRavenFog, 0UL, pos.x, pos.y, pos.z);
                return;
            }

            if (znet.IsServer())
            {
                long serverPeerId = routedRpc.GetServerPeerID();
                ulong localSteamId = SteamIdResolver.ResolveFromPeerId(serverPeerId);
                (bool _, string msg) = ExecuteServerAdminCommandCore(
                    RoundStateMachine.Instance,
                    localSteamId,
                    cmd,
                    arg1,
                    arg2,
                    botManager: null,
                    anchorPos: (pos.x, pos.y, pos.z));
                context?.AddString($"[ValheimTTT] {msg}");
                if (!IsDedicatedOrHeadlessSafe(znet))
                {
                    SendAdminReplySafe(serverPeerId, msg);
                }
                return;
            }

            // Remote client forwards command to server for strict server-side IsAuthorizedAdmin verification.
            UnicastRpcBus.SendAdminCommand(cmd, arg1, arg2, pos.x, pos.y, pos.z, yaw);
        }

        private static bool IsHandledByAdminCommands(AdminCommandType cmd) =>
            cmd == AdminCommandType.SpawnBots ||
            cmd == AdminCommandType.ClearBots ||
            cmd == AdminCommandType.SetMap ||
            cmd == AdminCommandType.ForceRole ||
            cmd == AdminCommandType.AddCredits ||
            cmd == AdminCommandType.SetConfig ||
            cmd == AdminCommandType.ReloadConfig ||
            cmd == AdminCommandType.ApplyPreset ||
            cmd == AdminCommandType.ControlRound ||
            cmd == AdminCommandType.SetGameMode ||
            cmd == AdminCommandType.SetMutator ||
            cmd == AdminCommandType.EnableWorldTtt ||
            cmd == AdminCommandType.ManageProfile;

        private static void HandleServerAdminCommand(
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
            _ = x;
            _ = y;
            _ = z;
            _ = yaw;

            if (!IsHandledByAdminCommands(cmd))
            {
                return;
            }

            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                return;
            }

            if (!IsAuthorizedAdmin(senderPeerId, senderSteamId))
            {
                SendAdminReplySafe(senderPeerId, PermissionDeniedMessage);
                return;
            }

            (bool _, string message) = ExecuteServerAdminCommandCore(
                RoundStateMachine.Instance,
                senderSteamId,
                cmd,
                arg1,
                arg2,
                botManager: null,
                anchorPos: (x, y, z));

            SendAdminReplySafe(senderPeerId, message);
        }

        /// <summary>
        /// Pure-C# server execution core for /ttt_bots, /ttt_clearbots, /ttt_map, /ttt_here, /ttt_forcerole, and /ttt_addcredits.
        /// Directly callable from net8.0 xUnit tests.
        /// </summary>
        internal static (bool Success, string Message) ExecuteServerAdminCommandCore(
            RoundStateMachine fsm,
            ulong senderSteamId,
            AdminCommandType cmd,
            string arg1,
            string arg2,
            TttBotManager? botManager = null,
            (float x, float y, float z)? anchorPos = null)
        {
            if (fsm == null)
            {
                return (false, "RoundStateMachine unavailable.");
            }

            TttBotManager bots = botManager ?? TttBotManager.Instance;
            string safeArg1 = (arg1 ?? string.Empty).Trim();
            string safeArg2 = (arg2 ?? string.Empty).Trim();

            switch (cmd)
            {
                case AdminCommandType.SpawnBots:
                {
                    if (!int.TryParse(safeArg1, NumberStyles.Integer, CultureInfo.InvariantCulture, out int requestedCount))
                    {
                        return (false, "Usage: ttt_bots <0-15>");
                    }

                    int clamped = Math.Max(0, Math.Min(TttBotManager.MaxBots, requestedCount));
                    if (clamped == 0)
                    {
                        int cleared = bots.ClearBots(fsm);
                        return (true, $"Cleared {cleared} TTT bot(s).");
                    }

                    int spawned = bots.SpawnBots(clamped, fsm);
                    return (true, $"Spawned {spawned} TTT bot(s).");
                }

                case AdminCommandType.ClearBots:
                {
                    int cleared = bots.ClearBots(fsm);
                    return (true, $"Cleared {cleared} TTT bot(s).");
                }

                case AdminCommandType.SetMap:
                {
                    if (string.IsNullOrWhiteSpace(safeArg1))
                    {
                        return (false, "Usage: ttt_map <arenaName>");
                    }

                    if (string.Equals(safeArg1, ValheimTTT.Arena.TttGroundedSiteLocator.OpenWorldHere, StringComparison.OrdinalIgnoreCase))
                    {
                        float? parsedRadius = null;
                        if (!string.IsNullOrWhiteSpace(safeArg2))
                        {
                            if (!float.TryParse(safeArg2, NumberStyles.Float, CultureInfo.InvariantCulture, out float rawRadius) ||
                                float.IsNaN(rawRadius) || float.IsInfinity(rawRadius))
                            {
                                return (false, "Usage: ttt_here [radius 35-120]");
                            }

                            parsedRadius = Math.Max(
                                ValheimTTT.Arena.TttGroundedSiteLocator.MinOpenWorldBoundaryRadius,
                                Math.Min(ValheimTTT.Arena.TttGroundedSiteLocator.MaxOpenWorldBoundaryRadius, rawRadius));
                        }

                        float effectiveRadius = parsedRadius ?? fsm.Settings.OpenWorldBoundaryRadius;
                        fsm.Settings.OpenWorldBoundaryRadius = effectiveRadius;
                        fsm.Settings.ActiveOpenWorldRadius = effectiveRadius;

                        if (anchorPos.HasValue)
                        {
                            fsm.Settings.ArenaCenterX = anchorPos.Value.x;
                            fsm.Settings.ArenaElevationY = anchorPos.Value.y;
                            fsm.Settings.ArenaCenterZ = anchorPos.Value.z;
                            if (RoundStateMachine.IsValheimAssemblyAvailable())
                            {
                                SetOpenWorldHereAnchorSafe(anchorPos.Value.x, anchorPos.Value.y, anchorPos.Value.z, parsedRadius);
                            }
                        }

                        if (!fsm.ForceSwitchArenaAndStartPrep(ValheimTTT.Arena.TttGroundedSiteLocator.OpenWorldHere))
                        {
                            return (false, "Failed to start OpenWorldHere arena.");
                        }

                        return (true, $"Started Open-World TTT here (radius {effectiveRadius:F0}m) and entered Prep.");
                    }

                    if (!fsm.ForceSwitchArenaAndStartPrep(safeArg1))
                    {
                        return (false, $"Failed to switch arena to '{safeArg1}'.");
                    }

                    return (true, $"Switched arena to '{fsm.Settings.ActiveArenaName}' and started Prep.");
                }

                case AdminCommandType.ForceRole:
                {
                    if (!Enum.TryParse(safeArg1, ignoreCase: true, out TttRole targetRole) ||
                        targetRole == TttRole.None ||
                        !Enum.IsDefined(typeof(TttRole), targetRole))
                    {
                        return (false, "Usage: ttt_forcerole <Innocent|Detective|Traitor|Jester|Glitch|Phantom|Swapper|Deputy|Jackal|Medium|Infected|Hunter> [player]");
                    }

                    if (!TryResolveTargetSession(fsm, senderSteamId, safeArg2, out PlayerSessionState? target))
                    {
                        return (false, $"Player '{safeArg2}' not found.");
                    }

                    bool ok = fsm.ForceSetRole(target!.SteamId, targetRole, out string status);
                    return (ok, status);
                }

                case AdminCommandType.AddCredits:
                {
                    if (!int.TryParse(safeArg1, NumberStyles.Integer, CultureInfo.InvariantCulture, out int amount))
                    {
                        return (false, "Usage: ttt_addcredits <amount> [player]");
                    }

                    int clampedAmount = Math.Max(-100, Math.Min(100, amount));
                    if (!TryResolveTargetSession(fsm, senderSteamId, safeArg2, out PlayerSessionState? target))
                    {
                        return (false, $"Player '{safeArg2}' not found.");
                    }

                    bool ok = fsm.AddCredits(target!.SteamId, clampedAmount, out string status);
                    return (ok, status);
                }

                case AdminCommandType.ApplyPreset:
                {
                    if (string.IsNullOrWhiteSpace(safeArg1) ||
                        string.Equals(safeArg1, "list", StringComparison.OrdinalIgnoreCase))
                    {
                        var sb = new StringBuilder("Presets: ");
                        IReadOnlyList<TttPresetProfile> all = TttPresetCatalog.GetAll();
                        for (int i = 0; i < all.Count; i++)
                        {
                            if (i > 0) sb.Append(", ");
                            sb.Append(all[i].Name);
                        }

                        return (true, sb.ToString());
                    }

                    if (!TttPresetCatalog.TryParsePreset(safeArg1, out TttPresetId presetId) ||
                        presetId == TttPresetId.Custom)
                    {
                        return (false, "Usage: ttt_preset [list|Classic|CasualParty|CompetitiveHardcore|Chaos]");
                    }

                    if (fsm.CanSendNetwork)
                    {
                        ApplyPresetToLiveConfigSafe(presetId);
                    }

                    fsm.ApplyPresetToSettings(presetId);
                    fsm.SyncSettingsFromConfigNow();
                    fsm.MarkConfigDirty();
                    fsm.BroadcastConfigSync();

                    string toast = $"Applied preset '{presetId}'.";
                    if (fsm.CanSendNetwork)
                    {
                        BroadcastSystemToastSafe(fsm, toast);
                    }

                    return (true, toast);
                }

                case AdminCommandType.ReloadConfig:
                {
                    if (fsm.CanSendNetwork)
                    {
                        ReloadLiveConfigSafe();
                    }

                    fsm.SyncSettingsFromConfigNow();
                    fsm.MarkConfigDirty();
                    fsm.BroadcastConfigSync();
                    return (true, $"Reloaded config from disk (rev {fsm.ConfigRevision}).");
                }

                case AdminCommandType.SetConfig:
                {
                    return ExecuteConfigSubcommand(fsm, safeArg1, safeArg2);
                }

                case AdminCommandType.ControlRound:
                {
                    if (string.IsNullOrWhiteSpace(safeArg1))
                    {
                        return (false, "Usage: ttt_round <restart|end [innocents|traitors|draw]|pause|resume>");
                    }

                    if (string.Equals(safeArg1, "restart", StringComparison.OrdinalIgnoreCase))
                    {
                        fsm.AdminRestartRound();
                        return (true, "Restarted round into Prep.");
                    }

                    if (string.Equals(safeArg1, "pause", StringComparison.OrdinalIgnoreCase))
                    {
                        fsm.AdminPauseRound();
                        return (true, "Round paused.");
                    }

                    if (string.Equals(safeArg1, "resume", StringComparison.OrdinalIgnoreCase))
                    {
                        fsm.AdminResumeRound();
                        return (true, "Round resumed.");
                    }

                    if (string.Equals(safeArg1, "eclipse", StringComparison.OrdinalIgnoreCase))
                    {
                        if (fsm.TryTriggerEclipseBlackout(senderSteamId, out string eclipseErr))
                        {
                            return (true, "Triggered Fenrir Eclipse blackout!");
                        }

                        if (fsm.ForceTriggerEclipseBlackoutForAdmin(out string adminErr))
                        {
                            return (true, "Admin triggered Fenrir Eclipse blackout!");
                        }

                        return (false, !string.IsNullOrEmpty(adminErr) ? adminErr : eclipseErr);
                    }

                    if (string.Equals(safeArg1, "fog", StringComparison.OrdinalIgnoreCase))
                    {
                        bool fogOk = fsm.TryTriggerRavenFog(senderSteamId, out string fogFeedback);
                        return (fogOk, fogFeedback);
                    }

                    if (string.Equals(safeArg1, "end", StringComparison.OrdinalIgnoreCase))
                    {
                        WinningTeam winner = WinningTeam.Draw;
                        if (!string.IsNullOrWhiteSpace(safeArg2))
                        {
                            if (!TryParseWinningTeam(safeArg2, out winner))
                            {
                                return (false, "Usage: ttt_round end [innocents|traitors|draw|jester|infected|murderer|hunter|duelist|jackal]");
                            }
                        }

                        if (!fsm.AdminEndRound(winner, $"Round ended by Admin ({winner})."))
                        {
                            return (false, $"Cannot end round during phase {fsm.CurrentPhase}.");
                        }

                        return (true, $"Ended round with winner: {winner}.");
                    }

                    return (false, "Usage: ttt_round <restart|end [innocents|traitors|draw]|pause|resume|eclipse>");
                }

                case AdminCommandType.SetGameMode:
                {
                    if (!TryParseGameMode(safeArg1, out TttGameMode mode))
                    {
                        return (false, "Usage: ttt_mode <ClassicTtt|Murder|Infection|Hunter|Duel|JackalHunt>");
                    }

                    if (!fsm.ForceSwitchGameModeAndStartPrep(mode))
                    {
                        return (false, $"Failed to switch game mode to '{safeArg1}'.");
                    }

                    string msg = $"Switched game mode to {mode} and started Prep.";
                    if (fsm.CanSendNetwork)
                    {
                        BroadcastSystemToastSafe(fsm, msg);
                    }

                    return (true, msg);
                }

                case AdminCommandType.SetMutator:
                {
                    if (!TryParseMutatorFlags(safeArg1, out RoundMutator mutator))
                    {
                        return (false, "Usage: ttt_mutator <None|GoldenCrossbowsOnly|LowGravityValkyrieLeap|NiflheimDenseMist|DoubleTraitorsParanoia|SpeedHaste|AshlandsCinderStorm|ForsakenEikthyrRush|DraugrValkyriePact>");
                    }

                    fsm.SetMutator(mutator, applyToCurrentRound: true);
                    string msg = mutator == RoundMutator.None
                        ? "Cleared round mutators."
                        : $"Set round mutator to {mutator}.";
                    if (fsm.CanSendNetwork)
                    {
                        BroadcastSystemToastSafe(fsm, msg);
                    }

                    return (true, msg);
                }

                case AdminCommandType.EnableWorldTtt:
                {
                    if (string.Equals(safeArg1, "disable", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(safeArg1, "stop", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(safeArg1, "off", StringComparison.OrdinalIgnoreCase))
                    {
                        fsm.DeactivateSessionAndReset();
                        return (true, "ValheimTTT disabled for this session. Restoring survival state.");
                    }

                    bool startImmediately = string.Equals(safeArg1, "start", StringComparison.OrdinalIgnoreCase);

                    bool active;
                    if (fsm.CanSendNetwork)
                    {
                        active = EnableWorldTttLiveSafe();
                    }
                    else
                    {
                        active = TttSessionGate.ActivateServerSession(
                            configEnabled: true,
                            mode: WorldActivationMode.TttWorldsOnly,
                            isDedicated: false,
                            worldName: string.IsNullOrEmpty(TttSessionGate.ActiveWorldName) ? "CurrentWorld" : TttSessionGate.ActiveWorldName,
                            cliOrEnvForce: false,
                            runtimeForce: true);
                    }

                    fsm.Settings.Enabled = true;
                    fsm.MarkConfigDirty();
                    fsm.BroadcastConfigSync();

                    if (startImmediately)
                    {
                        fsm.AdminRestartRound();
                        return (active, active
                            ? "ValheimTTT enabled and round started into Prep."
                            : "Failed to enable ValheimTTT for the current world session.");
                    }

                    return (active, active
                        ? "ValheimTTT enabled for the current world session."
                        : "Failed to enable ValheimTTT for the current world session.");
                }

                case AdminCommandType.ManageProfile:
                {
                    return ExecuteProfileSubcommand(fsm, safeArg1, safeArg2);
                }

                default:
                    return (false, $"Unsupported admin command: {cmd}");
            }
        }

        internal static (bool Success, string Message) ExecuteProfileSubcommand(
            RoundStateMachine fsm,
            string subcommand,
            string profileName,
            string? configRoot = null)
        {
            string action = (subcommand ?? string.Empty).Trim();
            string name = (profileName ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(action) ||
                string.Equals(action, "list", StringComparison.OrdinalIgnoreCase))
            {
                List<string> profiles = TttProfileManager.ListProfiles(configRoot);
                if (profiles.Count == 0)
                {
                    return (true, "No saved profiles.");
                }

                return (true, "Profiles: " + string.Join(", ", profiles));
            }

            if (string.Equals(action, "save", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    return (false, "Usage: ttt_profile save <name>");
                }

                IDictionary<string, string>? rules = null;
                if (fsm.CanSendNetwork)
                {
                    rules = TryExportLiveRuleKeyValuesSafe();
                }

                rules ??= ExportServerSettingsFallback(fsm.Settings);
                bool saved = TttProfileManager.SaveProfile(
                    name,
                    rules,
                    TttBalanceConfig.Current,
                    out string saveFeedback,
                    configRoot);
                if (saved)
                {
                    fsm.MarkConfigDirty();
                    fsm.BroadcastConfigSnapshotToAll();
                }

                return (saved, saveFeedback);
            }

            if (string.Equals(action, "load", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    return (false, "Usage: ttt_profile load <name>");
                }

                if (!TttProfileManager.TryLoadProfile(
                        name,
                        out Dictionary<string, string> ruleValues,
                        out TttBalanceData loadedBalance,
                        out string loadFeedback,
                        configRoot))
                {
                    return (false, loadFeedback);
                }

                if (fsm.CanSendNetwork)
                {
                    ApplyRuleValuesToLiveConfigSafe(ruleValues);
                    fsm.SyncSettingsFromConfigNow();
                }
                else
                {
                    foreach (KeyValuePair<string, string> kv in ruleValues)
                    {
                        TrySetServerSettingFallback(fsm.Settings, kv.Key, kv.Value, out _);
                    }
                }

                if (!TttBalanceConfig.ApplyData(loadedBalance, saveToDisk: true, out string balanceStatus, configRoot))
                {
                    return (false, balanceStatus);
                }

                fsm.MarkConfigDirty();
                fsm.BroadcastConfigSync();
                if (fsm.CanSendNetwork)
                {
                    BroadcastBalanceSyncSafe(TttBalanceConfig.ToCompressedBytes());
                    BroadcastSystemToastSafe(fsm, loadFeedback);
                }

                return (true, loadFeedback);
            }

            if (string.Equals(action, "reset", StringComparison.OrdinalIgnoreCase))
            {
                bool resetBalanceOk = TttBalanceConfig.ResetToDefaults(saveToDisk: true, out string balanceStatus, configRoot);

                if (fsm.CanSendNetwork)
                {
                    ResetLiveConfigSafe();
                    fsm.SyncSettingsFromConfigNow();
                }
                else
                {
                    fsm.ApplyPresetToSettings(TttPresetId.Classic);
                }

                fsm.MarkConfigDirty();
                fsm.BroadcastConfigSync();
                if (fsm.CanSendNetwork)
                {
                    BroadcastBalanceSyncSafe(TttBalanceConfig.ToCompressedBytes());
                    BroadcastSystemToastSafe(fsm, "Reset TTT rules and balance config to defaults.");
                }

                return (resetBalanceOk, resetBalanceOk
                    ? "Reset TTT rules and balance config to defaults."
                    : balanceStatus);
            }

            return (false, "Usage: ttt_profile <save <name>|load <name>|list|reset>");
        }

        private static Dictionary<string, string> ExportServerSettingsFallback(RoundStateMachine.ServerSettings settings)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            PropertyInfo[] props = typeof(RoundStateMachine.ServerSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo prop = props[i];
                if (!prop.CanRead || !prop.CanWrite)
                {
                    continue;
                }

                object? boxed = prop.GetValue(settings);
                string formatted = boxed switch
                {
                    float f => f.ToString(CultureInfo.InvariantCulture),
                    int n => n.ToString(CultureInfo.InvariantCulture),
                    ushort u => u.ToString(CultureInfo.InvariantCulture),
                    bool b => b ? "true" : "false",
                    null => string.Empty,
                    _ => boxed.ToString() ?? string.Empty
                };
                dict[prop.Name] = formatted;
            }

            return dict;
        }

        private static (bool Success, string Message) ExecuteConfigSubcommand(
            RoundStateMachine fsm,
            string subcommand,
            string rest)
        {
            string sub = (subcommand ?? string.Empty).Trim();
            string args = (rest ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(sub) || string.Equals(sub, "list", StringComparison.OrdinalIgnoreCase))
            {
                if (fsm.CanSendNetwork && TryListLiveConfigKeysSafe(out string keysList))
                {
                    return (true, keysList);
                }

                PropertyInfo[] props = typeof(RoundStateMachine.ServerSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance);
                var names = new List<string>(props.Length);
                for (int i = 0; i < props.Length; i++)
                {
                    names.Add(props[i].Name);
                }
                names.Sort(StringComparer.OrdinalIgnoreCase);
                return (true, "Config keys: " + string.Join(", ", names));
            }

            if (string.Equals(sub, "reload", StringComparison.OrdinalIgnoreCase))
            {
                if (fsm.CanSendNetwork)
                {
                    ReloadLiveConfigSafe();
                }

                bool balanceReloaded = TttBalanceConfig.ReloadFromDisk(out string balanceStatus);
                fsm.SyncSettingsFromConfigNow();
                fsm.MarkConfigDirty();
                fsm.BroadcastConfigSnapshotToAll();
                if (fsm.CanSendNetwork)
                {
                    BroadcastBalanceSyncSafe(TttBalanceConfig.ToCompressedBytes());
                }

                string msg = balanceReloaded
                    ? $"Reloaded config and WeaponAndGadgetBalance.json from disk (rev {fsm.ConfigRevision})."
                    : $"Reloaded config from disk (rev {fsm.ConfigRevision}). {balanceStatus}";
                return (true, msg);
            }

            if (string.Equals(sub, "reset", StringComparison.OrdinalIgnoreCase))
            {
                if (fsm.CanSendNetwork)
                {
                    ResetLiveConfigSafe();
                }

                fsm.ApplyPresetToSettings(TttPresetId.Classic);
                fsm.SyncSettingsFromConfigNow();
                fsm.MarkConfigDirty();
                fsm.BroadcastConfigSync();
                return (true, "Reset ValheimTTT config to defaults.");
            }

            if (string.Equals(sub, "get", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(args))
                {
                    return (false, "Usage: ttt_config get <key>");
                }

                if (fsm.CanSendNetwork && TryGetLiveConfigKeySafe(args, out string liveVal))
                {
                    return (true, $"{args} = {liveVal}");
                }

                if (TryGetServerSettingFallback(fsm.Settings, args, out string fallbackVal))
                {
                    return (true, $"{args} = {fallbackVal}");
                }

                return (false, $"Unknown config key '{args}'.");
            }

            if (string.Equals(sub, "set", StringComparison.OrdinalIgnoreCase))
            {
                int spaceIdx = args.IndexOf(' ');
                if (spaceIdx <= 0 || spaceIdx >= args.Length - 1)
                {
                    return (false, "Usage: ttt_config set <key> <value>");
                }

                string key = args.Substring(0, spaceIdx).Trim();
                string rawValue = args.Substring(spaceIdx + 1).Trim();

                if (fsm.CanSendNetwork)
                {
                    if (!TrySetLiveConfigKeySafe(key, rawValue, out string liveMsg))
                    {
                        return (false, liveMsg);
                    }

                    fsm.SyncSettingsFromConfigNow();
                    fsm.MarkConfigDirty();
                    fsm.BroadcastConfigSync();
                    return (true, liveMsg);
                }

                if (!TrySetServerSettingFallback(fsm.Settings, key, rawValue, out string fallbackMsg))
                {
                    return (false, fallbackMsg);
                }

                fsm.MarkConfigDirty();
                fsm.BroadcastConfigSync();
                return (true, fallbackMsg);
            }

            return (false, "Usage: ttt_config <list|get <key>|set <key> <value>|reload|reset>");
        }

        private static bool TryGetServerSettingFallback(RoundStateMachine.ServerSettings settings, string key, out string value)
        {
            string normalizedKey = key.IndexOf('.') >= 0 ? key.Substring(key.LastIndexOf('.') + 1) : key;
            PropertyInfo? prop = typeof(RoundStateMachine.ServerSettings).GetProperty(
                normalizedKey,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop == null)
            {
                value = string.Empty;
                return false;
            }

            object? boxed = prop.GetValue(settings);
            value = boxed switch
            {
                float f => f.ToString(CultureInfo.InvariantCulture),
                int n => n.ToString(CultureInfo.InvariantCulture),
                ushort u => u.ToString(CultureInfo.InvariantCulture),
                bool b => b ? "true" : "false",
                null => string.Empty,
                _ => boxed.ToString() ?? string.Empty
            };
            return true;
        }

        private static bool TrySetServerSettingFallback(
            RoundStateMachine.ServerSettings settings,
            string key,
            string rawValue,
            out string message)
        {
            string normalizedKey = key.IndexOf('.') >= 0 ? key.Substring(key.LastIndexOf('.') + 1) : key;
            PropertyInfo? prop = typeof(RoundStateMachine.ServerSettings).GetProperty(
                normalizedKey,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop == null || !prop.CanWrite)
            {
                message = $"Unknown config key '{key}'.";
                return false;
            }

            Type t = prop.PropertyType;
            if (t == typeof(bool))
            {
                bool b;
                if (bool.TryParse(rawValue, out bool parsedBool))
                {
                    b = parsedBool;
                }
                else if (rawValue == "1" ||
                         string.Equals(rawValue, "on", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(rawValue, "yes", StringComparison.OrdinalIgnoreCase))
                {
                    b = true;
                }
                else if (rawValue == "0" ||
                         string.Equals(rawValue, "off", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(rawValue, "no", StringComparison.OrdinalIgnoreCase))
                {
                    b = false;
                }
                else
                {
                    message = $"Invalid boolean value '{rawValue}' for {prop.Name}.";
                    return false;
                }

                prop.SetValue(settings, b);
                message = $"{prop.Name} = {b}";
                return true;
            }

            if (t == typeof(int))
            {
                if (!int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                {
                    message = $"Invalid integer value '{rawValue}' for {prop.Name}.";
                    return false;
                }

                prop.SetValue(settings, n);
                message = $"{prop.Name} = {n}";
                return true;
            }

            if (t == typeof(float))
            {
                if (!float.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ||
                    float.IsNaN(f) || float.IsInfinity(f))
                {
                    message = $"Invalid float value '{rawValue}' for {prop.Name}.";
                    return false;
                }

                prop.SetValue(settings, f);
                message = $"{prop.Name} = {f.ToString(CultureInfo.InvariantCulture)}";
                return true;
            }

            if (t.IsEnum)
            {
                try
                {
                    object parsed = Enum.Parse(t, rawValue, ignoreCase: true);
                    if (!Enum.IsDefined(t, parsed))
                    {
                        message = $"Invalid value '{rawValue}' for {prop.Name}.";
                        return false;
                    }

                    prop.SetValue(settings, parsed);
                    message = $"{prop.Name} = {parsed}";
                    return true;
                }
                catch
                {
                    message = $"Invalid value '{rawValue}' for {prop.Name}.";
                    return false;
                }
            }

            if (t == typeof(string))
            {
                prop.SetValue(settings, rawValue);
                message = $"{prop.Name} = {rawValue}";
                return true;
            }

            message = $"Unsupported config type '{t.Name}' for {prop.Name}.";
            return false;
        }

        private static bool TryParseWinningTeam(string raw, out WinningTeam winner)
        {
            if (Enum.TryParse(raw, ignoreCase: true, out winner) &&
                winner != WinningTeam.None &&
                Enum.IsDefined(typeof(WinningTeam), winner))
            {
                return true;
            }

            winner = WinningTeam.Draw;
            return false;
        }

        private static bool TryParseGameMode(string raw, out TttGameMode mode)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                mode = TttGameMode.ClassicTtt;
                return false;
            }

            string trimmed = raw.Trim();
            if (string.Equals(trimmed, "classic", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "ttt", StringComparison.OrdinalIgnoreCase))
            {
                mode = TttGameMode.ClassicTtt;
                return true;
            }

            if (string.Equals(trimmed, "jackal", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "jackalhunt", StringComparison.OrdinalIgnoreCase))
            {
                mode = TttGameMode.JackalHunt;
                return true;
            }

            return Enum.TryParse(trimmed, ignoreCase: true, out mode) && Enum.IsDefined(typeof(TttGameMode), mode);
        }

        private static bool TryParseMutatorFlags(string raw, out RoundMutator mutator)
        {
            mutator = RoundMutator.None;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string trimmed = raw.Trim();
            if (string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "clear", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
            {
                mutator = RoundMutator.None;
                return true;
            }

            string[] tokens = trimmed.Split(new[] { ',', '|', '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                return false;
            }

            RoundMutator combined = RoundMutator.None;
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i].Trim();
                RoundMutator part;
                if (string.Equals(tok, "ashlandscinderstorm", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tok, "cinderstorm", StringComparison.OrdinalIgnoreCase))
                {
                    part = RoundMutator.AshlandsCinderStorm;
                }
                else if (string.Equals(tok, "forsakeneikthyr", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(tok, "forsakeneikthyrrush", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(tok, "eikthyrrush", StringComparison.OrdinalIgnoreCase))
                {
                    part = RoundMutator.ForsakenEikthyrRush;
                }
                else if (string.Equals(tok, "draugrvalkyrie", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(tok, "draugrvalkyriepact", StringComparison.OrdinalIgnoreCase))
                {
                    part = RoundMutator.DraugrValkyriePact;
                }
                else if (!Enum.TryParse(tok, ignoreCase: true, out part) ||
                         !Enum.IsDefined(typeof(RoundMutator), part))
                {
                    return false;
                }

                combined |= part;
            }

            mutator = combined;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyPresetToLiveConfigSafe(TttPresetId presetId)
        {
            if (TttConfig.Instance != null)
            {
                TttConfig.Instance.ApplyPreset(presetId);
                try { TttConfig.Instance.ConfigFile.Save(); } catch { }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReloadLiveConfigSafe()
        {
            TttConfig.Instance?.ReloadFromDisk();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ResetLiveConfigSafe()
        {
            TttConfig.Instance?.ResetToDefaults();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<string, string>? TryExportLiveRuleKeyValuesSafe()
        {
            return TttConfig.Instance?.ExportRuleKeyValues();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyRuleValuesToLiveConfigSafe(IDictionary<string, string> ruleValues)
        {
            if (TttConfig.Instance == null || ruleValues == null)
            {
                return;
            }

            TttConfig.Instance.ApplyRuleKeyValues(ruleValues);
            try { TttConfig.Instance.ConfigFile.Save(); } catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BroadcastBalanceSyncSafe(byte[] compressedBytes)
        {
            UnicastRpcBus.BroadcastBalanceSync(compressedBytes);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryListLiveConfigKeysSafe(out string formatted)
        {
            if (TttConfig.Instance == null)
            {
                formatted = string.Empty;
                return false;
            }

            formatted = "Config keys: " + string.Join(", ", TttConfig.Instance.ListConfigKeys());
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryGetLiveConfigKeySafe(string key, out string value)
        {
            if (TttConfig.Instance == null)
            {
                value = string.Empty;
                return false;
            }

            return TttConfig.Instance.TryGetConfigByKey(key, out value);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TrySetLiveConfigKeySafe(string key, string rawValue, out string message)
        {
            if (TttConfig.Instance == null)
            {
                message = "TttConfig not initialized.";
                return false;
            }

            bool ok = TttConfig.Instance.TrySetConfigByKey(key, rawValue, out message);
            if (ok)
            {
                try { TttConfig.Instance.ConfigFile.Save(); } catch { }
            }

            return ok;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EnableWorldTttLiveSafe()
        {
            if (TttConfig.Instance != null)
            {
                TttConfig.Instance.Enabled.Value = true;
                try { TttConfig.Instance.ConfigFile.Save(); } catch { }
            }

            string worldName = ZNet.instance != null ? ZNet.instance.GetWorldName() : string.Empty;
            bool isDedicated = ZNet.instance != null && IsDedicatedOrHeadlessSafe(ZNet.instance);
            return TttSessionGate.ActivateServerSession(worldName, isDedicated, runtimeForce: true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BroadcastSystemToastSafe(RoundStateMachine fsm, string message)
        {
            if (ZRoutedRpc.instance == null)
            {
                return;
            }

            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                if (!s.IsBot && s.PeerId != 0L)
                {
                    UnicastRpcBus.SendReceiveChat(s.PeerId, ChatChannel.System, "Admin", 0, message ?? string.Empty);
                }
            }
        }

        private static string StripOptionalBotPrefix(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            string trimmed = value!.Trim();
            if (trimmed.StartsWith("Bot ", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 4)
            {
                return trimmed.Substring(4).Trim();
            }

            return trimmed;
        }

        internal static bool TryResolveTargetSession(
            RoundStateMachine fsm,
            ulong defaultSteamId,
            string targetQuery,
            out PlayerSessionState? session)
        {
            session = null;
            if (fsm == null)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(targetQuery))
            {
                return defaultSteamId != 0UL && fsm.TryGetSession(defaultSteamId, out session);
            }

            string q = targetQuery.Trim();
            string normalizedQ = StripOptionalBotPrefix(q);

            // 1. Exact numeric SteamID64 match
            if (ulong.TryParse(q, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong parsedId) &&
                fsm.TryGetSession(parsedId, out session))
            {
                return true;
            }

            // 2. Exact PlayerName match (case-insensitive)
            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                if (string.Equals(s.PlayerName, q, StringComparison.OrdinalIgnoreCase))
                {
                    session = s;
                    return true;
                }
            }

            // 2b. Normalized exact match stripping optional leading "Bot " prefix (e.g. "Bot Erik" -> "Erik")
            if (!string.IsNullOrEmpty(normalizedQ))
            {
                foreach (PlayerSessionState s in fsm.Sessions.Values)
                {
                    if (string.Equals(StripOptionalBotPrefix(s.PlayerName), normalizedQ, StringComparison.OrdinalIgnoreCase))
                    {
                        session = s;
                        return true;
                    }
                }
            }

            // 3. Prefix match on PlayerName (case-insensitive)
            foreach (PlayerSessionState s in fsm.Sessions.Values)
            {
                if (!string.IsNullOrEmpty(s.PlayerName) &&
                    s.PlayerName.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                {
                    session = s;
                    return true;
                }
            }

            // 3b. Normalized prefix match stripping optional leading "Bot " prefix
            if (!string.IsNullOrEmpty(normalizedQ) &&
                !string.Equals(normalizedQ, q, StringComparison.OrdinalIgnoreCase))
            {
                foreach (PlayerSessionState s in fsm.Sessions.Values)
                {
                    string candidate = StripOptionalBotPrefix(s.PlayerName);
                    if (!string.IsNullOrEmpty(candidate) &&
                        candidate.StartsWith(normalizedQ, StringComparison.OrdinalIgnoreCase))
                    {
                        session = s;
                        return true;
                    }
                }
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetOpenWorldHereAnchorSafe(float x, float y, float z, float? radius)
        {
            ValheimTTT.Arena.SkyArenaManager.Instance.SetOpenWorldHereAnchor(x, y, z, radius);
            if (radius.HasValue && TttConfig.Instance != null)
            {
                TttConfig.Instance.OpenWorldBoundaryRadius.Value = radius.Value;
                try { TttConfig.Instance.ConfigFile.Save(); } catch { }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendAdminReplySafe(long peerId, string message)
        {
            if (peerId != 0L && ZRoutedRpc.instance != null)
            {
                UnicastRpcBus.SendReceiveChat(peerId, ChatChannel.System, "Admin", 0, message ?? string.Empty);
            }
        }
    }
}
