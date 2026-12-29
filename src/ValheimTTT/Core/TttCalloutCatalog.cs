using System;
using System.Collections.Generic;

namespace ValheimTTT.Core
{
    /// <summary>
    /// Immutable definition for one entry on the [Z] Tactical Quick-Callout Wheel.
    /// Shared by both TttQuickCalloutWheel (client UI) and RoundStateMachine (server broadcast)
    /// so IDs 1..8 remain 100% 1:1 aligned.
    /// </summary>
    public readonly struct TttCalloutEntry
    {
        public int Id { get; }
        public string ShortLabel { get; }
        public string LabelTemplate { get; }
        public string BroadcastTemplate { get; }
        public bool RequiresTarget { get; }

        public TttCalloutEntry(
            int id,
            string shortLabel,
            string labelTemplate,
            string broadcastTemplate,
            bool requiresTarget)
        {
            Id = id;
            ShortLabel = shortLabel ?? string.Empty;
            LabelTemplate = labelTemplate ?? string.Empty;
            BroadcastTemplate = broadcastTemplate ?? string.Empty;
            RequiresTarget = requiresTarget;
        }
    }

    /// <summary>
    /// Single authoritative source of truth for [Z] Quick-Callout Wheel IDs 1..8.
    /// Pure C# with zero Unity or Valheim runtime dependencies.
    /// </summary>
    public static class TttCalloutCatalog
    {
        public const int MinId = 1;
        public const int MaxId = 8;

        private const string SenderPlaceholder = "{sender}";
        private const string TargetPlaceholder = "{target}";
        private const string SenderPrefix = "{sender}: ";

        private static readonly TttCalloutEntry[] Entries =
        {
            new TttCalloutEntry(
                id: 1,
                shortLabel: "UNDER ATTACK",
                labelTemplate: "Help! Under attack!",
                broadcastTemplate: "{sender}: HELP! I'm under attack!",
                requiresTarget: false),
            new TttCalloutEntry(
                id: 2,
                shortLabel: "PROVEN INNOCENT",
                labelTemplate: "{target} is proven Innocent!",
                broadcastTemplate: "{sender}: {target} is proven Innocent!",
                requiresTarget: true),
            new TttCalloutEntry(
                id: 3,
                shortLabel: "TRAITOR!",
                labelTemplate: "{target} is a TRAITOR!",
                broadcastTemplate: "{sender}: {target} is a TRAITOR!",
                requiresTarget: true),
            new TttCalloutEntry(
                id: 4,
                shortLabel: "BODY FOUND",
                labelTemplate: "Found a body here!",
                broadcastTemplate: "{sender}: Found a body here!",
                requiresTarget: false),
            new TttCalloutEntry(
                id: 5,
                shortLabel: "SUSPICIOUS",
                labelTemplate: "{target} is suspicious...",
                broadcastTemplate: "{sender}: {target} is suspicious...",
                requiresTarget: true),
            new TttCalloutEntry(
                id: 6,
                shortLabel: "WITH ALLY",
                labelTemplate: "I'm with {target}.",
                broadcastTemplate: "{sender}: I'm with {target}.",
                requiresTarget: true),
            new TttCalloutEntry(
                id: 7,
                shortLabel: "TO TESTER",
                labelTemplate: "Group up at Tester!",
                broadcastTemplate: "{sender}: Group up at the Dvergr Tester!",
                requiresTarget: false),
            new TttCalloutEntry(
                id: 8,
                shortLabel: "ALL CLEAR",
                labelTemplate: "All clear here.",
                broadcastTemplate: "{sender}: All clear here.",
                requiresTarget: false)
        };

        public static bool IsValidId(int id)
        {
            return id >= MinId && id <= MaxId;
        }

        public static IReadOnlyList<TttCalloutEntry> GetEntries()
        {
            return Entries;
        }

        public static bool TryGetEntry(int id, out TttCalloutEntry entry)
        {
            if (id >= MinId && id <= MaxId)
            {
                entry = Entries[id - 1];
                return true;
            }

            entry = default;
            return false;
        }

        public static string GetShortLabel(int id)
        {
            return TryGetEntry(id, out TttCalloutEntry entry)
                ? entry.ShortLabel
                : Entries[0].ShortLabel;
        }

        public static string FormatWheelLabel(int id, string? targetName)
        {
            if (!TryGetEntry(id, out TttCalloutEntry entry))
            {
                return string.Empty;
            }

            if (!entry.RequiresTarget)
            {
                return entry.LabelTemplate;
            }

            string cleanTarget = NormalizeTarget(targetName);
            return entry.LabelTemplate.Replace(TargetPlaceholder, cleanTarget);
        }

        public static string FormatBroadcastMessage(int id, string senderName, string? targetName)
        {
            if (!TryGetEntry(id, out TttCalloutEntry entry))
            {
                return string.Empty;
            }

            string cleanSender = NormalizeSender(senderName);
            string message = entry.BroadcastTemplate.Replace(SenderPlaceholder, cleanSender);
            if (entry.RequiresTarget)
            {
                string cleanTarget = NormalizeTarget(targetName);
                message = message.Replace(TargetPlaceholder, cleanTarget);
            }

            return message;
        }

        /// <summary>
        /// Formats the callout body without the "{sender}: " prefix for packets and banners
        /// that render SenderName separately.
        /// </summary>
        public static string FormatCalloutBody(int id, string? targetName)
        {
            if (!TryGetEntry(id, out TttCalloutEntry entry))
            {
                return string.Empty;
            }

            string template = entry.BroadcastTemplate.StartsWith(SenderPrefix, StringComparison.Ordinal)
                ? entry.BroadcastTemplate.Substring(SenderPrefix.Length)
                : entry.BroadcastTemplate;

            if (!entry.RequiresTarget)
            {
                return template;
            }

            string cleanTarget = NormalizeTarget(targetName);
            return template.Replace(TargetPlaceholder, cleanTarget);
        }

        private static string NormalizeSender(string? senderName)
        {
            string clean = TttTextSanitizer.SanitizeRichText(senderName, 36);
            return clean.Length > 0 ? clean : "Viking";
        }

        private static string NormalizeTarget(string? targetName)
        {
            string clean = TttTextSanitizer.SanitizeRichText(targetName, 36);
            return clean.Length > 0 ? clean : "someone";
        }
    }
}
