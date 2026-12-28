using System;
using System.Text;
using System.Text.RegularExpressions;

namespace ValheimTTT.Core
{
    public static class TttTextSanitizer
    {
        private static readonly Regex RichTextTagRegex = new Regex(
            @"</?[a-zA-Z][a-zA-Z0-9_-]*(?:=[^<>]*|\s+[^<>]*)?>|<#[0-9a-fA-F]{3,8}>",
            RegexOptions.Compiled,
            TimeSpan.FromMilliseconds(250));

        public static string StripRichTextTags(string? richText)
        {
            if (richText == null || richText.Length == 0)
            {
                return string.Empty;
            }

            return RichTextTagRegex.Replace(richText, string.Empty);
        }

        public static string SanitizeRichText(string? input, int maxLength = 240)
        {
            if (input == null || input.Length == 0 || maxLength <= 0)
            {
                return string.Empty;
            }

            string stripped = StripRichTextTags(input);
            var sb = new StringBuilder(stripped.Length);
            for (int i = 0; i < stripped.Length; i++)
            {
                char c = stripped[i];
                if (c == '<' || c == '>' || c == '\r' || c == '\n' || c == '\t' || char.IsControl(c))
                {
                    continue;
                }

                sb.Append(c);
            }

            string trimmed = sb.ToString().Trim();
            if (trimmed.Length > maxLength)
            {
                return trimmed.Substring(0, maxLength);
            }

            return trimmed;
        }
    }
}
