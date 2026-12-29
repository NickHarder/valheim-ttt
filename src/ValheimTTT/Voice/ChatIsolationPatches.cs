using System;
using HarmonyLib;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;

namespace ValheimTTT.Voice
{
    [HarmonyPatch]
    public static class ChatIsolationPatches
    {
        public static RoundPhase LocalRoundPhase { get; set; } = RoundPhase.Wait;
        public static bool LocalIsAlive { get; set; } = true;
        public static TttRole LocalRole { get; set; } = TttRole.None;
        public static TttGameMode ActiveMode { get; set; } = TttGameMode.ClassicTtt;

        public static event Action<ChatChannel, string>? OnOutgoingChatRouted;

        public static void UpdateLocalState(RoundStatePacket state)
        {
            if (state == null)
            {
                return;
            }

            LocalRoundPhase = state.Phase;
            LocalIsAlive = !state.LocalIsDead;
            ActiveMode = state.ActiveMode;
            if (state.Phase == RoundPhase.Wait || state.Phase == RoundPhase.Prep)
            {
                LocalRole = TttRole.None;
            }
        }

        public static void UpdateLocalRole(RoleAssignmentPacket rolePacket)
        {
            if (rolePacket == null)
            {
                return;
            }

            LocalRole = rolePacket.Role;
        }

        public static void Reset()
        {
            LocalRoundPhase = RoundPhase.Wait;
            LocalIsAlive = true;
            LocalRole = TttRole.None;
            ActiveMode = TttGameMode.ClassicTtt;
        }

        public static void DisplayIncomingChat(ChatChannel channel, string senderName, byte senderTag, string message)
        {
            if (Chat.instance == null)
            {
                return;
            }

            // Defense-in-depth: living non-Traitors/non-Infected (including Glitch, Jester, Phantom, Hunter) must never see adversary chat.
            if (channel == ChatChannel.Traitor && LocalIsAlive && !VoiceRouter.CanUseTraitorChannel(LocalRole))
            {
                return;
            }

            string prefix = channel switch
            {
                ChatChannel.Traitor => ActiveMode == TttGameMode.Infection
                    ? "<color=#55FF66>[HIVE]</color>"
                    : "<color=#FF4444>[TRAITOR]</color>",
                ChatChannel.Spectator => "<color=#99AAFF>[DEAD]</color>",
                ChatChannel.System => "<color=#FFD24C>[TTT]</color>",
                _ => "<color=#EEEEEE>[ALL]</color>"
            };

            string tagBadge = senderTag == (byte)TttRole.Detective
                ? " <color=#4DA6FF>[D]</color>"
                : string.Empty;

            string safeSender = TttTextSanitizer.SanitizeRichText(senderName, 64);
            if (string.IsNullOrEmpty(safeSender))
            {
                safeSender = "System";
            }

            string safeMessage = TttTextSanitizer.SanitizeRichText(message, 240);
            if (string.IsNullOrEmpty(safeMessage))
            {
                return;
            }

            string line = channel == ChatChannel.System
                ? $"{prefix} {safeMessage}"
                : $"{prefix}{tagBadge} <b>{safeSender}</b>: {safeMessage}";

            Chat.instance.AddString(line);
        }

        private static bool IsPropHuntChatCommand(string trimmed)
        {
            return trimmed.StartsWith("/ph", StringComparison.OrdinalIgnoreCase) &&
                   (trimmed.Length == 3 || char.IsWhiteSpace(trimmed[3]) || trimmed[3] == '_');
        }

        private static bool IsTttChatCommand(string trimmed)
        {
            return trimmed.StartsWith("/ttt", StringComparison.OrdinalIgnoreCase) &&
                   (trimmed.Length == 4 || char.IsWhiteSpace(trimmed[4]) || trimmed[4] == '_');
        }

        [HarmonyPatch(typeof(Chat), nameof(Chat.InputText))]
        [HarmonyPrefix]
        private static bool ChatInputTextPrefix(Chat __instance)
        {
            if (__instance == null || __instance.m_input == null)
            {
                return true;
            }

            string raw = (__instance.m_input.text ?? string.Empty).Trim();
            if (raw.Length == 0)
            {
                return true;
            }

            // Always let Valheim Prop Hunt handle /ph commands cleanly.
            if (IsPropHuntChatCommand(raw))
            {
                return true;
            }

            // Support /ttt ... commands in normal chat without requiring -console.
            if (IsTttChatCommand(raw))
            {
                bool handled = TttAdminCommands.TryExecuteChatCommand(raw, msg => __instance?.AddString(msg));
                if (handled || IsIsolationActive())
                {
                    __instance.m_input.text = string.Empty;
                    return false;
                }

                return true;
            }

            if (!IsIsolationActive())
            {
                return true;
            }

            // Block /die during Prep/Active and slash emotes while dead/spectating.
            if (VoiceRouter.IsBlockedSlashCommand(raw, LocalRoundPhase, LocalIsAlive))
            {
                __instance.m_input.text = string.Empty;
                return false;
            }

            // Intercept /t <msg> before Valheim's Terminal.TryRunCommand consumes unknown slash commands.
            if (VoiceRouter.IsTraitorChatCommand(raw))
            {
                __instance.m_input.text = string.Empty;
                RouteLocalChat(raw);
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(Chat), nameof(Chat.SendText), new[] { typeof(Talker.Type), typeof(string) })]
        [HarmonyPrefix]
        private static bool ChatSendTextPrefix(Chat __instance, Talker.Type type, string text)
        {
            string trimmed = (text ?? string.Empty).Trim();

            // Always let Prop Hunt handle /ph commands cleanly.
            if (IsPropHuntChatCommand(trimmed))
            {
                return true;
            }

            // Support /ttt ... commands directly in normal chat without -console.
            if (IsTttChatCommand(trimmed))
            {
                TttAdminCommands.TryExecuteChatCommand(trimmed, msg => __instance?.AddString(msg));
                return false;
            }

            if (!IsIsolationActive())
            {
                return true;
            }

            if (type == Talker.Type.Ping)
            {
                return false;
            }

            RouteLocalChat(text ?? string.Empty);
            return false;
        }

        [HarmonyPatch(typeof(Chat), nameof(Chat.SendPing), new[] { typeof(Vector3) })]
        [HarmonyPrefix]
        private static bool ChatSendPingPrefix()
        {
            if (IsTttEnabled())
            {
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(Chat), nameof(Chat.AddInworldText))]
        [HarmonyPrefix]
        private static bool ChatAddInworldTextPrefix()
        {
            if (!IsIsolationActive())
            {
                return true;
            }

            if (LocalRoundPhase == RoundPhase.Prep || LocalRoundPhase == RoundPhase.Active)
            {
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(Chat), nameof(Chat.RPC_ChatMessage))]
        [HarmonyPrefix]
        private static bool ChatRpcChatMessagePrefix()
        {
            return !IsIsolationActive();
        }

        [HarmonyPatch(typeof(Talker), nameof(Talker.Say), new[] { typeof(Talker.Type), typeof(string) })]
        [HarmonyPrefix]
        private static bool TalkerSayPrefix(Talker __instance, Talker.Type type, string text)
        {
            if (!IsIsolationActive())
            {
                return true;
            }

            if (__instance == null)
            {
                return false;
            }

            // Only intercept the local player's outgoing Talker.Say calls; drop any non-local speech.
            bool isLocalOwner =
                (__instance.m_nview != null && __instance.m_nview.IsOwner()) ||
                (Player.m_localPlayer != null && __instance.gameObject == Player.m_localPlayer.gameObject);

            if (!isLocalOwner || type == Talker.Type.Ping)
            {
                return false;
            }

            RouteLocalChat(text ?? string.Empty);
            return false;
        }

        [HarmonyPatch(typeof(Talker), nameof(Talker.RPC_Say))]
        [HarmonyPrefix]
        private static bool TalkerRpcSayPrefix()
        {
            return !IsIsolationActive();
        }

        private static bool IsTttEnabled()
        {
            return TttSessionGate.IsActiveOrHeadlessTest;
        }

        private static bool IsIsolationActive()
        {
            if (ZNet.instance == null)
            {
                return false;
            }

            return TttSessionGate.IsActiveOrHeadlessTest;
        }

        private static void RouteLocalChat(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return;
            }

            (ChatChannel channel, string cleanText) = VoiceRouter.ParseOutgoingChat(
                rawText,
                LocalIsAlive,
                LocalRole);

            if (string.IsNullOrWhiteSpace(cleanText))
            {
                return;
            }

            if (channel == ChatChannel.System)
            {
                DisplayIncomingChat(ChatChannel.System, string.Empty, 0, cleanText);
                return;
            }

            OnOutgoingChatRouted?.Invoke(channel, cleanText);
            UnicastRpcBus.SendClientChat(channel, cleanText);
        }
    }
}
