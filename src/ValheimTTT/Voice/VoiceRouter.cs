using System;
using System.Collections.Generic;
using ValheimTTT.Core;

namespace ValheimTTT.Voice
{
    public sealed record VoiceRouteQuery(
        RoundPhase Phase,
        bool SpeakerAlive,
        TttRole SpeakerRole,
        VoiceChannel RequestedChannel,
        bool ListenerAlive,
        TttRole ListenerRole,
        float DistanceMeters,
        float MaxProximityMeters = TttConstants.VoiceProximityMeters);

    public sealed record VoiceRouteDecision(
        bool Deliver,
        VoiceChannel DeliveredChannel,
        bool IsSpatial3D);

    internal readonly struct VoiceRouteResult
    {
        public readonly bool Deliver;
        public readonly VoiceChannel OutboundChannel;
        public readonly bool IsSpatial3D;

        public VoiceRouteResult(bool deliver, VoiceChannel channel, bool isSpatial3D)
        {
            Deliver = deliver;
            OutboundChannel = channel;
            IsSpatial3D = isSpatial3D;
        }
    }

    public static class VoiceRouter
    {
        private static readonly HashSet<string> BlockedDeadEmoteCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "sit",
            "wave",
            "point",
            "bow",
            "lay",
            "relax",
            "rest",
            "challenge",
            "cheer",
            "nonono",
            "thumbsup",
            "blowkiss",
            "cower",
            "cry",
            "crying",
            "despair",
            "flex",
            "come",
            "comehere",
            "headbang",
            "kneel",
            "laugh",
            "roar",
            "shrug",
            "dance",
            "toast",
            "vibe",
            "loveyou"
        };

        public static bool CanUseTraitorChannel(TttRole role) =>
            role == TttRole.Traitor || role == TttRole.Infected;

        public static VoiceRouteDecision EvaluateRoute(VoiceRouteQuery q)
        {
            return EvaluateRoute(q, traitorRadioEnabled: true, prepAllTalkEnabled: false);
        }

        public static VoiceRouteDecision EvaluateRoute(
            VoiceRouteQuery q,
            bool traitorRadioEnabled,
            bool prepAllTalkEnabled = false)
        {
            if (q == null)
            {
                throw new ArgumentNullException(nameof(q));
            }

            // Lobby & post-round phases use 2D all-talk across every connected player.
            if (q.Phase == RoundPhase.Wait || q.Phase == RoundPhase.Post)
            {
                return new VoiceRouteDecision(true, VoiceChannel.Proximity, false);
            }

            if (q.Phase != RoundPhase.Prep && q.Phase != RoundPhase.Active)
            {
                return new VoiceRouteDecision(false, VoiceChannel.Proximity, false);
            }

            // Dead speakers can NEVER reach living listeners (0 bytes leaked).
            if (!q.SpeakerAlive)
            {
                return q.ListenerAlive
                    ? new VoiceRouteDecision(false, VoiceChannel.Spectator, false)
                    : new VoiceRouteDecision(true, VoiceChannel.Spectator, false);
            }

            // Optional global 2D all-talk during RoundPhase.Prep for living speakers.
            if (q.Phase == RoundPhase.Prep && prepAllTalkEnabled)
            {
                return new VoiceRouteDecision(true, VoiceChannel.Proximity, false);
            }

            // Alive speaker requesting Traitor / Infected Hive-Mind Radio.
            // Strictly restricted to Traitor or Infected (Glitch, Jester, Phantom, Innocent, Detective, Hunter are blocked).
            if (q.RequestedChannel == VoiceChannel.TraitorRadio)
            {
                if (traitorRadioEnabled && CanUseTraitorChannel(q.SpeakerRole))
                {
                    bool deliverRadio = !q.ListenerAlive ||
                        (CanUseTraitorChannel(q.ListenerRole) && q.ListenerRole == q.SpeakerRole);
                    return new VoiceRouteDecision(deliverRadio, VoiceChannel.TraitorRadio, false);
                }

                // Non-adversary roles (or when radio is disabled) are downgraded to 3D Proximity.
                return EvaluateProximityRoute(q);
            }

            // Alive speaker on Proximity (or spoofed Spectator channel) is strictly enforced as Proximity.
            return EvaluateProximityRoute(q);
        }

        internal static VoiceRouteResult EvaluateRouteFast(
            RoundPhase phase,
            bool speakerAlive,
            TttRole speakerRole,
            VoiceChannel requestedChannel,
            bool listenerAlive,
            TttRole listenerRole,
            float distanceSquaredMeters,
            float maxProximitySquaredMeters)
        {
            return EvaluateRouteFast(
                phase,
                speakerAlive,
                speakerRole,
                requestedChannel,
                listenerAlive,
                listenerRole,
                distanceSquaredMeters,
                maxProximitySquaredMeters,
                traitorRadioEnabled: true,
                prepAllTalkEnabled: false);
        }

        internal static VoiceRouteResult EvaluateRouteFast(
            RoundPhase phase,
            bool speakerAlive,
            TttRole speakerRole,
            VoiceChannel requestedChannel,
            bool listenerAlive,
            TttRole listenerRole,
            float distanceSquaredMeters,
            float maxProximitySquaredMeters,
            bool traitorRadioEnabled,
            bool prepAllTalkEnabled)
        {
            // Lobby & post-round phases use 2D all-talk across every connected player.
            if (phase == RoundPhase.Wait || phase == RoundPhase.Post)
            {
                return new VoiceRouteResult(true, VoiceChannel.Proximity, false);
            }

            if (phase != RoundPhase.Prep && phase != RoundPhase.Active)
            {
                return new VoiceRouteResult(false, VoiceChannel.Proximity, false);
            }

            // Dead speakers can NEVER reach living listeners (0 bytes leaked).
            if (!speakerAlive)
            {
                return listenerAlive
                    ? new VoiceRouteResult(false, VoiceChannel.Spectator, false)
                    : new VoiceRouteResult(true, VoiceChannel.Spectator, false);
            }

            // Optional global 2D all-talk during RoundPhase.Prep for living speakers.
            if (phase == RoundPhase.Prep && prepAllTalkEnabled)
            {
                return new VoiceRouteResult(true, VoiceChannel.Proximity, false);
            }

            // Alive speaker requesting Traitor / Infected Hive-Mind Radio.
            // Strictly restricted to Traitor or Infected (Glitch, Jester, Phantom, Innocent, Detective, Hunter are blocked).
            if (requestedChannel == VoiceChannel.TraitorRadio)
            {
                if (traitorRadioEnabled && CanUseTraitorChannel(speakerRole))
                {
                    bool deliverRadio = !listenerAlive ||
                        (CanUseTraitorChannel(listenerRole) && listenerRole == speakerRole);
                    return new VoiceRouteResult(deliverRadio, VoiceChannel.TraitorRadio, false);
                }

                // Non-adversary roles (or when radio is disabled) are downgraded to 3D Proximity.
                return EvaluateProximityRouteFast(listenerAlive, distanceSquaredMeters, maxProximitySquaredMeters);
            }

            // Alive speaker on Proximity (or spoofed Spectator channel) is strictly enforced as Proximity.
            return EvaluateProximityRouteFast(listenerAlive, distanceSquaredMeters, maxProximitySquaredMeters);
        }

        private static VoiceRouteResult EvaluateProximityRouteFast(
            bool listenerAlive,
            float distanceSquaredMeters,
            float maxProximitySquaredMeters)
        {
            if (!listenerAlive)
            {
                return new VoiceRouteResult(true, VoiceChannel.Proximity, true);
            }

            bool withinRange =
                !float.IsNaN(distanceSquaredMeters) &&
                !float.IsInfinity(distanceSquaredMeters) &&
                !float.IsNaN(maxProximitySquaredMeters) &&
                !float.IsInfinity(maxProximitySquaredMeters) &&
                distanceSquaredMeters >= 0f &&
                maxProximitySquaredMeters >= 0f &&
                distanceSquaredMeters <= maxProximitySquaredMeters;

            return new VoiceRouteResult(withinRange, VoiceChannel.Proximity, true);
        }

        public static bool IsTraitorChatCommand(string? rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return false;
            }

            string trimmed = rawText!.Trim();
            return trimmed.Equals("/t", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("/t ", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsBlockedSlashCommand(string rawText, RoundPhase phase, bool isAlive)
        {
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return false;
            }

            string trimmed = rawText.Trim();
            if (trimmed.Length < 2 || trimmed[0] != '/')
            {
                return false;
            }

            int spaceIdx = trimmed.IndexOf(' ');
            string cmd = spaceIdx > 1
                ? trimmed.Substring(1, spaceIdx - 1)
                : trimmed.Substring(1);

            if (cmd.Length == 0)
            {
                return false;
            }

            bool inRound = phase == RoundPhase.Prep || phase == RoundPhase.Active;
            if (inRound && cmd.Equals("die", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!isAlive && BlockedDeadEmoteCommands.Contains(cmd))
            {
                return true;
            }

            return false;
        }

        public static (ChatChannel Channel, string CleanText) ParseOutgoingChat(
            string rawText,
            bool senderAlive,
            TttRole senderRole)
        {
            string trimmed = (rawText ?? string.Empty).Trim();
            bool hasTraitorPrefix = IsTraitorChatCommand(trimmed);

            string cleanBody = hasTraitorPrefix
                ? (trimmed.Length > 2 ? trimmed.Substring(2).TrimStart() : string.Empty)
                : trimmed;

            if (!senderAlive)
            {
                return (ChatChannel.Spectator, cleanBody);
            }

            if (hasTraitorPrefix)
            {
                if (CanUseTraitorChannel(senderRole))
                {
                    return (ChatChannel.Traitor, cleanBody);
                }

                return (ChatChannel.System, "Traitor chat (/t) is restricted to living Traitors.");
            }

            return (ChatChannel.All, trimmed);
        }

        private static VoiceRouteDecision EvaluateProximityRoute(VoiceRouteQuery q)
        {
            if (!q.ListenerAlive)
            {
                return new VoiceRouteDecision(true, VoiceChannel.Proximity, true);
            }

            bool withinRange =
                !float.IsNaN(q.DistanceMeters) &&
                !float.IsInfinity(q.DistanceMeters) &&
                !float.IsNaN(q.MaxProximityMeters) &&
                q.DistanceMeters >= 0f &&
                q.MaxProximityMeters >= 0f &&
                q.DistanceMeters <= q.MaxProximityMeters;

            return new VoiceRouteDecision(withinRange, VoiceChannel.Proximity, true);
        }
    }
}
