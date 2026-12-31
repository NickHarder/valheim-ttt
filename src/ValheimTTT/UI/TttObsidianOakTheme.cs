using UnityEngine;

namespace ValheimTTT.UI
{
    /// <summary>
    /// High-Contrast Obsidian-Oak UI Theme constants and texture helpers shared across
    /// all ValheimTTT modals and HUD panels ([F6] Host Menu, [M] Buy Menu, [Tab] Scoreboard,
    /// Role Crest, and [Z] Quick-Callout Wheel).
    /// </summary>
    internal static class TttObsidianOakTheme
    {
        public const string PanelHex = "#0D0906";
        public const string CardWellHex = "#16100B";
        public const string BronzeBorderHex = "#A67C37";
        public const string OuterGoldHex = "#FFE082";
        public const string PrimaryTextHex = "#FFFDF7";
        public const string SubtextHex = "#EADBC0";
        public const string AmberGoldHex = "#C9831A";
        public const string PineEmeraldHex = "#1B733E";
        public const string BloodCrimsonHex = "#962424";
        public const string DisabledDarkHex = "#14110E";

        // 98.5% opaque deep obsidian-oak (#0D0906, alpha = 0.985f)
        public static readonly Color PanelBackground = new Color(13f / 255f, 9f / 255f, 6f / 255f, 0.985f);

        // Recessed #16100B card wells
        public static readonly Color CardWellBackground = new Color(22f / 255f, 16f / 255f, 11f / 255f, 0.985f);

        // Elevated neutral interactive button well (clearly distinct over #16100B card wells)
        public static readonly Color NeutralButtonBackground = new Color(34f / 255f, 25f / 255f, 17f / 255f, 0.985f);
        public static readonly Color NeutralButtonHoverBackground = new Color(52f / 255f, 38f / 255f, 24f / 255f, 0.99f);

        // #A67C37 bronze inner/card borders & 2px #FFE082 bright gold outer border
        public static readonly Color BronzeBorder = new Color(166f / 255f, 124f / 255f, 55f / 255f, 1f);
        public static readonly Color OuterGoldBorder = new Color(1f, 224f / 255f, 130f / 255f, 1f);

        // #FFFDF7 pure warm-white primary text & #EADBC0 crisp parchment subtext
        public static readonly Color PrimaryText = new Color(1f, 253f / 255f, 247f / 255f, 1f);
        public static readonly Color SubtextParchment = new Color(234f / 255f, 219f / 255f, 192f / 255f, 1f);
        public static readonly Color PureWhiteText = Color.white;

        // Saturated high-contrast action buttons with bold #FFFFFF text
        public static readonly Color AmberGoldButton = new Color(201f / 255f, 131f / 255f, 26f / 255f, 1f);
        public static readonly Color AmberGoldButtonHover = new Color(224f / 255f, 150f / 255f, 38f / 255f, 1f);
        public static readonly Color PineEmeraldButton = new Color(27f / 255f, 115f / 255f, 62f / 255f, 1f);
        public static readonly Color PineEmeraldButtonHover = new Color(36f / 255f, 140f / 255f, 77f / 255f, 1f);
        public static readonly Color BloodCrimsonButton = new Color(150f / 255f, 36f / 255f, 36f / 255f, 1f);
        public static readonly Color BloodCrimsonButtonHover = new Color(178f / 255f, 46f / 255f, 46f / 255f, 1f);

        // Dark #14110E disabled state
        public static readonly Color DisabledDarkBackground = new Color(20f / 255f, 17f / 255f, 14f / 255f, 0.96f);
        public static readonly Color DisabledBorder = new Color(84f / 255f, 66f / 255f, 42f / 255f, 0.72f);
        public static readonly Color DisabledText = new Color(138f / 255f, 126f / 255f, 110f / 255f, 0.92f);

        // Deep espresso drop-shadow for unboxed transparent banners
        public static readonly Color EspressoShadow = new Color(10f / 255f, 7f / 255f, 4f / 255f, 0.96f);

        public static Texture2D CreateSolidTexture(Color color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.SetPixel(0, 0, color);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }

        public static Texture2D CreateBorderedTexture(Color fill, Color border)
        {
            var tex = new Texture2D(3, 3, TextureFormat.RGBA32, mipChain: false)
            {
                hideFlags = HideFlags.HideAndDontSave,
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

        public static void DrawBorderFrame(Rect rect, float thickness, Texture2D? solidTex)
        {
            if (solidTex == null)
            {
                return;
            }

            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, thickness), solidTex);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), solidTex);
            GUI.DrawTexture(new Rect(rect.x, rect.y, thickness, rect.height), solidTex);
            GUI.DrawTexture(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), solidTex);
        }
    }
}
