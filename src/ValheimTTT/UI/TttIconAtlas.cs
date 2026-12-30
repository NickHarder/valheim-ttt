using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Core;

namespace ValheimTTT.UI
{
    public enum TttIconAccent
    {
        NeutralSteel = 0,
        TraitorCrimson = 1,
        DetectiveAzure = 2,
        SharedGold = 3,
        ModeViolet = 4
    }

    public enum TttItemMotif
    {
        // Floor / Starter Weapons (11)
        Crowbar = 0,
        Arbalest = 1,
        HuntsmanBow = 2,
        DvergrRepeater = 3,
        Blunderbuss = 4,
        Battleaxe = 5,
        SkirmishSpear = 6,
        ThrowingKnives = 7,
        SmokeBomb = 8,
        FireBomb = 9,
        Discombobulator = 10,

        // Shop Weapons (5)
        SilencedBow = 11,
        AssassinDagger = 12,
        Harpoon = 13,
        FrostCrossbow = 14,
        GoldenCrossbow = 15,

        // Shop Gadgets (16)
        RunicC4 = 16,
        FlareGun = 17,
        Decoy = 18,
        Teleporter = 19,
        MisfireCrossbow = 20,
        CorpseMine = 21,
        DnaScanner = 22,
        HealingStation = 23,
        Binoculars = 24,
        EclipseBlackout = 25,
        WardStone = 26,
        PoisonedMead = 27,
        OdinRavenHorn = 28,
        PocketPortal = 29,
        TarFlask = 30,
        FramingVial = 31,

        // Mode-Only Weapons & Collectibles (5)
        DraugrClaws = 32,
        MurderKnife = 33,
        MurderCrossbow = 34,
        InstagibCrossbow = 35,
        RuneShard = 36,

        // Passive Shop Items (5)
        BodyArmor = 37,
        Disguiser = 38,
        Radar = 39,
        CorpseBag = 40,
        Defuser = 41
    }

    public enum TttHudBadgeKind
    {
        Armor = 0,
        DisguiserOn = 1,
        DisguiserOff = 2,
        Radar = 3,
        Defuser = 4,
        BodyBag = 5,
        Dna = 6,
        C4 = 7,
        Eclipse = 8
    }

    public enum TttRadarLegendKind
    {
        You = 0,
        Tester = 1,
        Hearth = 2,
        Corpse = 3,
        Intel = 4,
        Traitor = 5
    }

    public readonly struct TttIconSpec
    {
        public string ItemId { get; }
        public TttItemMotif Motif { get; }
        public TttIconAccent Accent { get; }
        public string BorderHex { get; }

        public TttIconSpec(string itemId, TttItemMotif motif, TttIconAccent accent, string borderHex)
        {
            ItemId = itemId;
            Motif = motif;
            Accent = accent;
            BorderHex = borderHex;
        }
    }

    /// <summary>
    /// Procedural 4x-SSAA 64x64 SDF/vector icon atlas for all 42 ValheimTTT weapons,
    /// gadgets, and passive shop upgrades, plus 8 [Z] Quick-Callout radial glyphs,
    /// HUD passive status badges, and compact Tactical Radar legend glyphs.
    /// Zero GPU allocations under <see cref="GUIManager.IsHeadless"/>.
    /// </summary>
    public static class TttIconAtlas
    {
        public const int IconSize = 64;
        private const int Supersample = 4;

        private const string TraitorHex = "#FF4C4C";
        private const string DetectiveHex = "#3B9EFF";
        private const string SharedHex = "#FFD24C";
        private const string NeutralHex = "#A8B8CC";
        private const string ModeHex = "#A855F7";

        private readonly struct Rgba
        {
            public readonly float R;
            public readonly float G;
            public readonly float B;
            public readonly float A;

            public Rgba(float r, float g, float b, float a = 1f)
            {
                R = r;
                G = g;
                B = b;
                A = a;
            }
        }

        private static readonly TttIconSpec[] ItemSpecs =
        {
            // Floor / Starter Weapons (11)
            new TttIconSpec(TttWeaponIds.Crowbar, TttItemMotif.Crowbar, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.Arbalest, TttItemMotif.Arbalest, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.HuntsmanBow, TttItemMotif.HuntsmanBow, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.DvergrRepeater, TttItemMotif.DvergrRepeater, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.Blunderbuss, TttItemMotif.Blunderbuss, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.Battleaxe, TttItemMotif.Battleaxe, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.SkirmishSpear, TttItemMotif.SkirmishSpear, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.ThrowingKnives, TttItemMotif.ThrowingKnives, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.SmokeBomb, TttItemMotif.SmokeBomb, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.FireBomb, TttItemMotif.FireBomb, TttIconAccent.NeutralSteel, NeutralHex),
            new TttIconSpec(TttWeaponIds.Discombobulator, TttItemMotif.Discombobulator, TttIconAccent.NeutralSteel, NeutralHex),

            // Shop Weapons (5)
            new TttIconSpec(TttShopItemIds.SilencedBow, TttItemMotif.SilencedBow, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.AssassinDagger, TttItemMotif.AssassinDagger, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.Harpoon, TttItemMotif.Harpoon, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.FrostCrossbow, TttItemMotif.FrostCrossbow, TttIconAccent.DetectiveAzure, DetectiveHex),
            new TttIconSpec(TttShopItemIds.GoldenCrossbow, TttItemMotif.GoldenCrossbow, TttIconAccent.DetectiveAzure, DetectiveHex),

            // Shop Gadgets (16)
            new TttIconSpec(TttShopItemIds.RunicC4, TttItemMotif.RunicC4, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.FlareGun, TttItemMotif.FlareGun, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.Decoy, TttItemMotif.Decoy, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.Teleporter, TttItemMotif.Teleporter, TttIconAccent.SharedGold, SharedHex),
            new TttIconSpec(TttShopItemIds.MisfireCrossbow, TttItemMotif.MisfireCrossbow, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.CorpseMine, TttItemMotif.CorpseMine, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.DnaScanner, TttItemMotif.DnaScanner, TttIconAccent.DetectiveAzure, DetectiveHex),
            new TttIconSpec(TttShopItemIds.HealingStation, TttItemMotif.HealingStation, TttIconAccent.DetectiveAzure, DetectiveHex),
            new TttIconSpec(TttShopItemIds.Binoculars, TttItemMotif.Binoculars, TttIconAccent.DetectiveAzure, DetectiveHex),
            new TttIconSpec(TttShopItemIds.EclipseBlackout, TttItemMotif.EclipseBlackout, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.WardStone, TttItemMotif.WardStone, TttIconAccent.DetectiveAzure, DetectiveHex),
            new TttIconSpec(TttShopItemIds.PoisonedMead, TttItemMotif.PoisonedMead, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.OdinRavenHorn, TttItemMotif.OdinRavenHorn, TttIconAccent.DetectiveAzure, DetectiveHex),
            new TttIconSpec(TttShopItemIds.PocketPortal, TttItemMotif.PocketPortal, TttIconAccent.SharedGold, SharedHex),
            new TttIconSpec(TttShopItemIds.TarFlask, TttItemMotif.TarFlask, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.FramingVial, TttItemMotif.FramingVial, TttIconAccent.TraitorCrimson, TraitorHex),

            // Mode-Only Weapons & Collectibles (5)
            new TttIconSpec(TttWeaponIds.DraugrClaws, TttItemMotif.DraugrClaws, TttIconAccent.ModeViolet, ModeHex),
            new TttIconSpec(TttWeaponIds.MurderKnife, TttItemMotif.MurderKnife, TttIconAccent.ModeViolet, ModeHex),
            new TttIconSpec(TttWeaponIds.MurderCrossbow, TttItemMotif.MurderCrossbow, TttIconAccent.ModeViolet, ModeHex),
            new TttIconSpec(TttWeaponIds.InstagibCrossbow, TttItemMotif.InstagibCrossbow, TttIconAccent.ModeViolet, ModeHex),
            new TttIconSpec(TttWeaponIds.RuneShard, TttItemMotif.RuneShard, TttIconAccent.ModeViolet, ModeHex),

            // Passive Shop Items (5)
            new TttIconSpec(TttShopItemIds.BodyArmor, TttItemMotif.BodyArmor, TttIconAccent.SharedGold, SharedHex),
            new TttIconSpec(TttShopItemIds.Disguiser, TttItemMotif.Disguiser, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.Radar, TttItemMotif.Radar, TttIconAccent.SharedGold, SharedHex),
            new TttIconSpec(TttShopItemIds.CorpseBag, TttItemMotif.CorpseBag, TttIconAccent.TraitorCrimson, TraitorHex),
            new TttIconSpec(TttShopItemIds.Defuser, TttItemMotif.Defuser, TttIconAccent.DetectiveAzure, DetectiveHex)
        };

        private static readonly Dictionary<string, TttIconSpec> SpecById =
            new Dictionary<string, TttIconSpec>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] AllItemIdsArray;
        private static readonly int[] AllCalloutIdsArray = { 1, 2, 3, 4, 5, 6, 7, 8 };

        private static readonly Dictionary<string, Texture2D> ItemTextures =
            new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, Sprite> ItemSprites =
            new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<int, Texture2D> CalloutTextures =
            new Dictionary<int, Texture2D>(8);

        private static readonly Dictionary<TttHudBadgeKind, Texture2D> HudBadgeTextures =
            new Dictionary<TttHudBadgeKind, Texture2D>(9);

        private static readonly Dictionary<TttRadarLegendKind, Texture2D> RadarLegendTextures =
            new Dictionary<TttRadarLegendKind, Texture2D>(6);

        static TttIconAtlas()
        {
            AllItemIdsArray = new string[ItemSpecs.Length];
            for (int i = 0; i < ItemSpecs.Length; i++)
            {
                TttIconSpec spec = ItemSpecs[i];
                SpecById[spec.ItemId] = spec;
                AllItemIdsArray[i] = spec.ItemId;
            }
        }

        public static IReadOnlyCollection<string> AllItemIconIds => AllItemIdsArray;

        public static IReadOnlyCollection<int> AllCalloutGlyphIds => AllCalloutIdsArray;

        public static bool HasItemIcon(string? itemId)
        {
            return !string.IsNullOrWhiteSpace(itemId) && SpecById.ContainsKey(itemId!.Trim());
        }

        public static bool TryGetItemIconSpec(string? itemId, out TttIconSpec spec)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                spec = default;
                return false;
            }

            return SpecById.TryGetValue(itemId!.Trim(), out spec);
        }

        public static Texture2D? TryGetItemTexture(string? itemId)
        {
            if (GUIManager.IsHeadless() || string.IsNullOrWhiteSpace(itemId))
            {
                return null;
            }

            string key = itemId!.Trim();
            if (!SpecById.TryGetValue(key, out TttIconSpec spec))
            {
                return null;
            }

            if (ItemTextures.TryGetValue(spec.ItemId, out Texture2D? existing) && existing != null)
            {
                return existing;
            }

            byte[] rgba = RasterizeItemSpecRgba(spec);
            Texture2D? tex = CreateGpuTexture(rgba);
            if (tex == null)
            {
                return null;
            }

            ItemTextures[spec.ItemId] = tex;
            return tex;
        }

        public static Sprite? TryGetItemSprite(string? itemId)
        {
            if (GUIManager.IsHeadless() || string.IsNullOrWhiteSpace(itemId))
            {
                return null;
            }

            string key = itemId!.Trim();
            if (!SpecById.TryGetValue(key, out TttIconSpec spec))
            {
                return null;
            }

            if (ItemSprites.TryGetValue(spec.ItemId, out Sprite? existing) && existing != null)
            {
                return existing;
            }

            Texture2D? tex = TryGetItemTexture(spec.ItemId);
            if (tex == null)
            {
                return null;
            }

            Sprite sprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, IconSize, IconSize),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            ItemSprites[spec.ItemId] = sprite;
            return sprite;
        }

        public static Texture2D? TryGetCalloutTexture(int calloutId)
        {
            if (GUIManager.IsHeadless() || !TttCalloutCatalog.IsValidId(calloutId))
            {
                return null;
            }

            if (CalloutTextures.TryGetValue(calloutId, out Texture2D? existing) && existing != null)
            {
                return existing;
            }

            byte[] rgba = RasterizeCalloutGlyphRgba(calloutId);
            Texture2D? tex = CreateGpuTexture(rgba);
            if (tex == null)
            {
                return null;
            }

            CalloutTextures[calloutId] = tex;
            return tex;
        }

        public static Texture2D? TryGetHudBadgeTexture(TttHudBadgeKind kind)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (HudBadgeTextures.TryGetValue(kind, out Texture2D? existing) && existing != null)
            {
                return existing;
            }

            byte[] rgba = RasterizeHudBadgeRgba(kind);
            Texture2D? tex = CreateGpuTexture(rgba);
            if (tex == null)
            {
                return null;
            }

            HudBadgeTextures[kind] = tex;
            return tex;
        }

        public static Texture2D? TryGetRadarLegendTexture(TttRadarLegendKind kind)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (RadarLegendTextures.TryGetValue(kind, out Texture2D? existing) && existing != null)
            {
                return existing;
            }

            byte[] rgba = RasterizeRadarLegendRgba(kind);
            Texture2D? tex = CreateGpuTexture(rgba);
            if (tex == null)
            {
                return null;
            }

            RadarLegendTextures[kind] = tex;
            return tex;
        }

        public static void Dispose()
        {
            if (GUIManager.IsHeadless())
            {
                ItemSprites.Clear();
                ItemTextures.Clear();
                CalloutTextures.Clear();
                HudBadgeTextures.Clear();
                RadarLegendTextures.Clear();
                return;
            }

            foreach (KeyValuePair<string, Sprite> kv in ItemSprites)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }

            foreach (KeyValuePair<string, Texture2D> kv in ItemTextures)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }

            foreach (KeyValuePair<int, Texture2D> kv in CalloutTextures)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }

            foreach (KeyValuePair<TttHudBadgeKind, Texture2D> kv in HudBadgeTextures)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }

            foreach (KeyValuePair<TttRadarLegendKind, Texture2D> kv in RadarLegendTextures)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }

            ItemSprites.Clear();
            ItemTextures.Clear();
            CalloutTextures.Clear();
            HudBadgeTextures.Clear();
            RadarLegendTextures.Clear();
        }

        private static Texture2D? CreateGpuTexture(byte[] rgba)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            int pixelCount = IconSize * IconSize;
            Color32[] pixels = new Color32[pixelCount];
            for (int i = 0; i < pixelCount; i++)
            {
                int o = i * 4;
                pixels[i] = new Color32(rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]);
            }

            var tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }

        // ------------------------------------------------------------------
        // Pure-C# 4x-SSAA SDF Rasterizer (Zero Unity Dependencies)
        // ------------------------------------------------------------------

        internal static byte[] RasterizeItemIconRgba(string itemId)
        {
            if (!TryGetItemIconSpec(itemId, out TttIconSpec spec))
            {
                throw new ArgumentException($"Unknown TTT icon item ID '{itemId}'.", nameof(itemId));
            }

            return RasterizeItemSpecRgba(spec);
        }

        internal static byte[] RasterizeCalloutGlyphRgba(int calloutId)
        {
            if (!TttCalloutCatalog.IsValidId(calloutId))
            {
                throw new ArgumentOutOfRangeException(nameof(calloutId), $"Invalid callout ID {calloutId}.");
            }

            return Rasterize4xSsaa((nx, ny) => EvaluateCalloutSample(calloutId, nx, ny));
        }

        internal static byte[] RasterizeHudBadgeRgba(TttHudBadgeKind kind)
        {
            return Rasterize4xSsaa((nx, ny) => EvaluateHudBadgeSample(kind, nx, ny));
        }

        internal static byte[] RasterizeRadarLegendRgba(TttRadarLegendKind kind)
        {
            return Rasterize4xSsaa((nx, ny) => EvaluateRadarLegendSample(kind, nx, ny));
        }

        private static byte[] RasterizeItemSpecRgba(TttIconSpec spec)
        {
            return Rasterize4xSsaa((nx, ny) => EvaluateItemSample(spec, nx, ny));
        }

        private static byte[] Rasterize4xSsaa(Func<float, float, Rgba> sampleFn)
        {
            byte[] rgba = new byte[IconSize * IconSize * 4];
            const float invSub = 1f / Supersample;
            const float invSamples = 1f / (Supersample * Supersample);
            const float invSize = 1f / IconSize;

            for (int py = 0; py < IconSize; py++)
            {
                for (int px = 0; px < IconSize; px++)
                {
                    float sumR = 0f;
                    float sumG = 0f;
                    float sumB = 0f;
                    float sumA = 0f;

                    for (int sy = 0; sy < Supersample; sy++)
                    {
                        float v = (py + (sy + 0.5f) * invSub) * invSize;
                        float ny = v * 2f - 1f; // -1 bottom .. +1 top (Unity Texture2D Y-up)
                        for (int sx = 0; sx < Supersample; sx++)
                        {
                            float u = (px + (sx + 0.5f) * invSub) * invSize;
                            float nx = u * 2f - 1f; // -1 left .. +1 right
                            Rgba c = sampleFn(nx, ny);
                            float a = Clamp01(c.A);
                            sumR += Clamp01(c.R) * a;
                            sumG += Clamp01(c.G) * a;
                            sumB += Clamp01(c.B) * a;
                            sumA += a;
                        }
                    }

                    float outA = sumA * invSamples;
                    float outR = outA > 0.0001f ? sumR / sumA : 0f;
                    float outG = outA > 0.0001f ? sumG / sumA : 0f;
                    float outB = outA > 0.0001f ? sumB / sumA : 0f;

                    int idx = (py * IconSize + px) * 4;
                    rgba[idx] = ToByte(outR);
                    rgba[idx + 1] = ToByte(outG);
                    rgba[idx + 2] = ToByte(outB);
                    rgba[idx + 3] = ToByte(outA);
                }
            }

            return rgba;
        }

        // ------------------------------------------------------------------
        // Shared Nordic Badge Frame & Role Accent Colors
        // ------------------------------------------------------------------

        private static void GetAccentColors(TttIconAccent accent, out Rgba border, out Rgba cornerPip, out Rgba glow)
        {
            switch (accent)
            {
                case TttIconAccent.TraitorCrimson:
                    border = new Rgba(1.00f, 0.30f, 0.30f, 1f); // #FF4C4C
                    cornerPip = new Rgba(1.00f, 0.82f, 0.30f, 1f); // #FFD24C
                    glow = new Rgba(0.75f, 0.14f, 0.16f, 0.32f);
                    break;
                case TttIconAccent.DetectiveAzure:
                    border = new Rgba(0.23f, 0.62f, 1.00f, 1f); // #3B9EFF
                    cornerPip = new Rgba(0.49f, 0.91f, 1.00f, 1f);
                    glow = new Rgba(0.12f, 0.42f, 0.78f, 0.32f);
                    break;
                case TttIconAccent.SharedGold:
                    border = new Rgba(1.00f, 0.82f, 0.30f, 1f); // #FFD24C
                    cornerPip = new Rgba(0.32f, 0.90f, 1.00f, 1f);
                    glow = new Rgba(0.75f, 0.56f, 0.14f, 0.28f);
                    break;
                case TttIconAccent.ModeViolet:
                    border = new Rgba(0.66f, 0.33f, 0.97f, 1f); // #A855F7
                    cornerPip = new Rgba(1.00f, 0.82f, 0.30f, 1f);
                    glow = new Rgba(0.45f, 0.16f, 0.72f, 0.32f);
                    break;
                default:
                    border = new Rgba(0.66f, 0.72f, 0.80f, 1f); // Nordic steel #A8B8CC
                    cornerPip = new Rgba(0.86f, 0.72f, 0.36f, 1f); // Nordic gold accent
                    glow = new Rgba(0.26f, 0.35f, 0.46f, 0.24f);
                    break;
            }
        }

        private static Rgba EvaluateFramedBackdrop(float x, float y, TttIconAccent accent)
        {
            float dOuter = SdRoundedBox(x, y, 0.94f, 0.94f, 0.16f);
            if (dOuter > 0.02f)
            {
                return new Rgba(0f, 0f, 0f, 0f);
            }

            GetAccentColors(accent, out Rgba borderCol, out Rgba pipCol, out Rgba glowCol);

            float outerMask = SmoothCoverage(dOuter, 0.018f);
            float radial = Clamp01(1f - Len(x, y) * 0.85f);
            float verticalShade = Clamp01(0.5f + y * 0.35f);

            // Dark slate metallic badge gradient
            Rgba bg = new Rgba(
                0.08f + 0.06f * radial + 0.03f * verticalShade,
                0.10f + 0.07f * radial + 0.03f * verticalShade,
                0.15f + 0.09f * radial + 0.04f * verticalShade,
                outerMask);

            // Role-coded subtle inner radial glow
            bg = Over(bg, new Rgba(glowCol.R, glowCol.G, glowCol.B, glowCol.A * radial * outerMask));

            // Crisp outer role-colored border ring (3px thick)
            float dInner = SdRoundedBox(x, y, 0.84f, 0.84f, 0.10f);
            float borderMask = Clamp01(outerMask - SmoothCoverage(dInner, 0.018f));
            if (borderMask > 0.001f)
            {
                float bevel = 0.82f + 0.18f * Clamp01(0.5f + (y - x * 0.4f) * 0.6f);
                bg = Over(bg, new Rgba(borderCol.R * bevel, borderCol.G * bevel, borderCol.B * bevel, borderMask));
            }

            // Inner hairline dark groove
            float dGroove = Math.Abs(SdRoundedBox(x, y, 0.80f, 0.80f, 0.09f)) - 0.012f;
            bg = Over(bg, new Rgba(0.03f, 0.04f, 0.06f, 0.65f * SmoothCoverage(dGroove, 0.012f)));

            // 4 Nordic corner rune pips
            float pipD = Min4(
                SdCircle(x - 0.72f, y - 0.72f, 0.055f),
                SdCircle(x + 0.72f, y - 0.72f, 0.055f),
                SdCircle(x - 0.72f, y + 0.72f, 0.055f),
                SdCircle(x + 0.72f, y + 0.72f, 0.055f));
            bg = Over(bg, new Rgba(pipCol.R, pipCol.G, pipCol.B, 0.92f * SmoothCoverage(pipD, 0.015f)));

            return bg;
        }

        private static Rgba EvaluateItemSample(TttIconSpec spec, float x, float y)
        {
            Rgba col = EvaluateFramedBackdrop(x, y, spec.Accent);
            if (col.A <= 0.001f)
            {
                return col;
            }

            Rgba motif = EvaluateItemMotif(spec.Motif, x, y);
            return Over(col, motif);
        }

        private static Rgba EvaluateItemMotif(TttItemMotif motif, float x, float y)
        {
            Rgba steel = new Rgba(0.84f, 0.88f, 0.94f, 1f);
            Rgba steelDark = new Rgba(0.48f, 0.54f, 0.62f, 1f);
            Rgba wood = new Rgba(0.68f, 0.44f, 0.24f, 1f);
            Rgba gold = new Rgba(1.00f, 0.82f, 0.30f, 1f);
            Rgba crimson = new Rgba(0.96f, 0.26f, 0.26f, 1f);
            Rgba cyan = new Rgba(0.32f, 0.88f, 1.00f, 1f);
            Rgba emerald = new Rgba(0.28f, 0.92f, 0.52f, 1f);
            Rgba violet = new Rgba(0.76f, 0.44f, 1.00f, 1f);
            Rgba bone = new Rgba(0.92f, 0.90f, 0.84f, 1f);

            switch (motif)
            {
                // ----------------------------------------------------------
                // FLOOR / STARTER WEAPONS (11)
                // ----------------------------------------------------------
                case TttItemMotif.Crowbar:
                {
                    // Diagonal forged Viking iron prybar with curved claw hook
                    float shaft = SdSegment(x, y, -0.52f, -0.54f, 0.36f, 0.38f, 0.075f);
                    float hook = SdArc(x - 0.34f, y - 0.24f, 0.22f, 0.065f, 0.25f, 2.75f);
                    float chisel = SdSegment(x, y, -0.52f, -0.54f, -0.64f, -0.44f, 0.065f);
                    float grip = SdSegment(x, y, -0.34f, -0.35f, -0.02f, -0.02f, 0.095f);
                    Rgba c = Paint(steel, Math.Min(Math.Min(shaft, hook), chisel));
                    c = Over(c, Paint(crimson, grip));
                    float notch = SdSegment(x, y, 0.46f, 0.42f, 0.56f, 0.34f, 0.022f);
                    return Over(c, Paint(new Rgba(0.10f, 0.12f, 0.16f, 1f), notch));
                }

                case TttItemMotif.Arbalest:
                {
                    // Marksman crossbow + upper-right sniper crosshair reticle
                    Rgba c = DrawCrossbowBase(x - 0.04f, y - 0.04f, wood, steel, steelDark, 0.95f);
                    float ring = Math.Abs(SdCircle(x - 0.38f, y - 0.38f, 0.22f)) - 0.030f;
                    float hTick = SdSegment(x, y, 0.10f, 0.38f, 0.66f, 0.38f, 0.022f);
                    float vTick = SdSegment(x, y, 0.38f, 0.10f, 0.38f, 0.66f, 0.022f);
                    float dot = SdCircle(x - 0.38f, y - 0.38f, 0.045f);
                    c = Over(c, Paint(gold, Math.Min(ring, Math.Min(hTick, vTick))));
                    return Over(c, Paint(crimson, dot));
                }

                case TttItemMotif.HuntsmanBow:
                {
                    // Recurved ashwood bow + bowstring + steel-tipped arrow
                    float bowArc = SdArc(x + 0.12f, y, 0.52f, 0.062f, -1.25f, 1.25f);
                    float stringSeg = SdSegment(x, y, 0.04f, -0.49f, 0.04f, 0.49f, 0.018f);
                    float arrowShaft = SdSegment(x, y, -0.48f, -0.18f, 0.52f, 0.26f, 0.032f);
                    float head1 = SdSegment(x, y, 0.52f, 0.26f, 0.34f, 0.30f, 0.035f);
                    float head2 = SdSegment(x, y, 0.52f, 0.26f, 0.40f, 0.10f, 0.035f);
                    float fletch = SdSegment(x, y, -0.48f, -0.18f, -0.58f, -0.04f, 0.035f);
                    Rgba c = Paint(new Rgba(0.82f, 0.84f, 0.88f, 0.85f), stringSeg);
                    c = Over(c, Paint(wood, bowArc));
                    c = Over(c, Paint(bone, fletch));
                    c = Over(c, Paint(steel, Math.Min(arrowShaft, Math.Min(head1, head2))));
                    return c;
                }

                case TttItemMotif.DvergrRepeater:
                {
                    // Compact brass crossbow + twin stacked rapid bolts + gear wheel
                    Rgba c = DrawCrossbowBase(x - 0.08f, y - 0.06f, new Rgba(0.76f, 0.58f, 0.24f, 1f), gold, steelDark, 0.85f);
                    float bolt1 = SdSegment(x, y, -0.10f, 0.38f, 0.56f, 0.54f, 0.036f);
                    float bolt2 = SdSegment(x, y, -0.02f, 0.20f, 0.62f, 0.36f, 0.036f);
                    float gearRing = Math.Abs(SdCircle(x - 0.36f, y + 0.34f, 0.16f)) - 0.045f;
                    float gearSpoke1 = SdSegment(x, y, 0.16f, -0.34f, 0.56f, -0.34f, 0.032f);
                    float gearSpoke2 = SdSegment(x, y, 0.36f, -0.54f, 0.36f, -0.14f, 0.032f);
                    c = Over(c, Paint(gold, Math.Min(gearRing, Math.Min(gearSpoke1, gearSpoke2))));
                    c = Over(c, Paint(cyan, Math.Min(bolt1, bolt2)));
                    return c;
                }

                case TttItemMotif.Blunderbuss:
                {
                    // Flared scatter barrel + 5 golden buckshot pellets fanning outward
                    float stock = SdSegment(x, y, -0.60f, -0.40f, -0.18f, -0.14f, 0.09f);
                    float barrel = SdSegment(x, y, -0.22f, -0.16f, 0.16f, 0.12f, 0.085f);
                    float bell1 = SdSegment(x, y, 0.08f, 0.06f, 0.26f, 0.28f, 0.065f);
                    float bell2 = SdSegment(x, y, 0.08f, 0.06f, 0.30f, 0.08f, 0.065f);
                    Rgba c = Paint(wood, stock);
                    c = Over(c, Paint(steel, Math.Min(barrel, Math.Min(bell1, bell2))));
                    float p1 = SdCircle(x - 0.44f, y - 0.46f, 0.055f);
                    float p2 = SdCircle(x - 0.58f, y - 0.28f, 0.055f);
                    float p3 = SdCircle(x - 0.54f, y - 0.04f, 0.055f);
                    float p4 = SdCircle(x - 0.36f, y - 0.26f, 0.045f);
                    float p5 = SdCircle(x - 0.62f, y - 0.48f, 0.042f);
                    float pellets = Math.Min(Min4(p1, p2, p3, p4), p5);
                    return Over(c, Paint(gold, pellets));
                }

                case TttItemMotif.Battleaxe:
                {
                    // Double-bitted Viking huskarl battleaxe
                    float haft = SdSegment(x, y, -0.42f, -0.58f, 0.42f, 0.54f, 0.058f);
                    Rotate(x - 0.16f, y - 0.22f, -0.64f, out float rx, out float ry);
                    float bladeL = Math.Max(SdCircle(rx + 0.20f, ry, 0.36f), -SdCircle(rx + 0.34f, ry, 0.24f));
                    float bladeR = Math.Max(SdCircle(rx - 0.20f, ry, 0.36f), -SdCircle(rx - 0.34f, ry, 0.24f));
                    float collar = SdRoundedBox(rx, ry, 0.12f, 0.14f, 0.04f);
                    Rgba c = Paint(wood, haft);
                    c = Over(c, Paint(steel, Math.Min(bladeL, bladeR)));
                    return Over(c, Paint(gold, collar));
                }

                case TttItemMotif.SkirmishSpear:
                {
                    // Diagonal ashwood shaft + leaf-shaped steel spearhead + iron ferrule
                    float shaft = SdSegment(x, y, -0.58f, -0.58f, 0.24f, 0.24f, 0.044f);
                    Rotate(x - 0.34f, y - 0.34f, -0.785f, out float rx, out float ry);
                    float blade = SdDiamond(rx * 1.8f, ry * 0.85f, 0.30f);
                    float ferrule = SdCircle(x - 0.16f, y - 0.16f, 0.075f);
                    Rgba c = Paint(wood, shaft);
                    c = Over(c, Paint(gold, ferrule));
                    return Over(c, Paint(steel, blade));
                }

                case TttItemMotif.ThrowingKnives:
                {
                    // Fan of 3 sleek throwing blades
                    Rgba c = DrawSingleDagger(x, y, -0.42f, 0.14f, -0.10f, steel, gold);
                    c = Over(c, DrawSingleDagger(x, y, 0.0f, 0.0f, 0.04f, steel, gold));
                    c = Over(c, DrawSingleDagger(x, y, 0.42f, -0.14f, -0.10f, steel, gold));
                    return c;
                }

                case TttItemMotif.SmokeBomb:
                {
                    // Silver canister + billowing pale smoke puffs
                    float body = SdRoundedBox(x + 0.18f, y + 0.28f, 0.18f, 0.26f, 0.06f);
                    float cap = SdRoundedBox(x + 0.18f, y - 0.02f, 0.11f, 0.06f, 0.02f);
                    float puff1 = SdCircle(x - 0.02f, y - 0.20f, 0.22f);
                    float puff2 = SdCircle(x - 0.26f, y - 0.34f, 0.24f);
                    float puff3 = SdCircle(x + 0.12f, y - 0.42f, 0.20f);
                    float puff4 = SdCircle(x - 0.38f, y - 0.12f, 0.16f);
                    Rgba smokeCol = new Rgba(0.76f, 0.84f, 0.90f, 0.92f);
                    Rgba c = Paint(smokeCol, Min4(puff1, puff2, puff3, puff4));
                    c = Over(c, Paint(steelDark, body));
                    c = Over(c, Paint(steel, cap));
                    float band = SdRoundedBox(x + 0.18f, y + 0.28f, 0.18f, 0.05f, 0.01f);
                    return Over(c, Paint(cyan, band));
                }

                case TttItemMotif.FireBomb:
                {
                    // Rounded oil flask + roaring layered orange-yellow flame plume
                    float flask = SdCircle(x, y + 0.28f, 0.28f);
                    float neck = SdRoundedBox(x, y - 0.02f, 0.09f, 0.09f, 0.03f);
                    float flameOuter = Math.Min(
                        SdTriangle(x, y - 0.24f, 0f, 0.36f, -0.26f, -0.18f, 0.26f, -0.18f),
                        SdCircle(x, y - 0.16f, 0.22f));
                    float flameInner = SdTriangle(x, y - 0.20f, 0f, 0.22f, -0.13f, -0.12f, 0.13f, -0.12f);
                    Rgba c = Paint(new Rgba(0.62f, 0.32f, 0.14f, 1f), Math.Min(flask, neck));
                    c = Over(c, Paint(new Rgba(1.00f, 0.42f, 0.12f, 1f), flameOuter));
                    return Over(c, Paint(new Rgba(1.00f, 0.88f, 0.28f, 1f), flameInner));
                }

                case TttItemMotif.Discombobulator:
                {
                    // Glowing cyan shockwave orb + 4 bold outward knockback chevrons
                    float core = SdCircle(x, y, 0.24f);
                    float ring = Math.Abs(SdCircle(x, y, 0.38f)) - 0.032f;
                    float a1 = SdSegment(x, y, 0.34f, 0.34f, 0.56f, 0.56f, 0.042f);
                    float a2 = SdSegment(x, y, -0.34f, 0.34f, -0.56f, 0.56f, 0.042f);
                    float a3 = SdSegment(x, y, 0.34f, -0.34f, 0.56f, -0.56f, 0.042f);
                    float a4 = SdSegment(x, y, -0.34f, -0.34f, -0.56f, -0.56f, 0.042f);
                    Rgba c = Paint(cyan, Math.Min(ring, Min4(a1, a2, a3, a4)));
                    return Over(c, Paint(new Rgba(0.88f, 0.98f, 1.00f, 1f), core));
                }

                // ----------------------------------------------------------
                // SHOP WEAPONS (5)
                // ----------------------------------------------------------
                case TttItemMotif.SilencedBow:
                {
                    // Shadow-black tactical recurve bow + crimson mute slash over soundwaves
                    float bowArc = SdArc(x + 0.18f, y, 0.50f, 0.062f, -1.25f, 1.25f);
                    float str = SdSegment(x, y, -0.02f, -0.47f, -0.02f, 0.47f, 0.018f);
                    float arrow = SdSegment(x, y, -0.52f, 0f, 0.28f, 0f, 0.030f);
                    float w1 = SdArc(x - 0.24f, y, 0.18f, 0.028f, -0.75f, 0.75f);
                    float w2 = SdArc(x - 0.24f, y, 0.30f, 0.028f, -0.75f, 0.75f);
                    float slash = SdSegment(x, y, 0.20f, -0.34f, 0.58f, 0.34f, 0.042f);
                    Rgba c = Paint(steelDark, str);
                    c = Over(c, Paint(new Rgba(0.24f, 0.28f, 0.36f, 1f), bowArc));
                    c = Over(c, Paint(steel, arrow));
                    c = Over(c, Paint(new Rgba(0.75f, 0.78f, 0.85f, 0.85f), Math.Min(w1, w2)));
                    return Over(c, Paint(crimson, slash));
                }

                case TttItemMotif.AssassinDagger:
                {
                    // Curved crimson-edged kris backstab dagger + falling blood drop
                    float blade = Math.Min(
                        SdSegment(x, y, -0.42f, -0.42f, 0.16f, 0.16f, 0.070f),
                        SdSegment(x, y, 0.16f, 0.16f, 0.56f, 0.52f, 0.045f));
                    float guard = SdSegment(x, y, -0.26f, -0.02f, -0.02f, -0.26f, 0.055f);
                    float hilt = SdSegment(x, y, -0.52f, -0.52f, -0.18f, -0.18f, 0.050f);
                    float drop = Math.Min(
                        SdCircle(x - 0.40f, y + 0.34f, 0.11f),
                        SdTriangle(x - 0.40f, y + 0.34f, 0f, 0.22f, -0.09f, 0.02f, 0.09f, 0.02f));
                    Rgba c = Paint(steel, blade);
                    c = Over(c, Paint(gold, guard));
                    c = Over(c, Paint(new Rgba(0.32f, 0.16f, 0.16f, 1f), hilt));
                    return Over(c, Paint(crimson, drop));
                }

                case TttItemMotif.Harpoon:
                {
                    // Barbed abyssal harpoon spearhead + coiled rope loop
                    float shaft = SdSegment(x, y, -0.54f, -0.54f, 0.48f, 0.48f, 0.048f);
                    float barb1 = SdSegment(x, y, 0.50f, 0.50f, 0.16f, 0.44f, 0.048f);
                    float barb2 = SdSegment(x, y, 0.50f, 0.50f, 0.44f, 0.16f, 0.048f);
                    float barb3 = SdSegment(x, y, 0.28f, 0.28f, 0.02f, 0.26f, 0.036f);
                    float rope1 = Math.Abs(SdCircle(x + 0.26f, y - 0.28f, 0.17f)) - 0.034f;
                    float rope2 = Math.Abs(SdCircle(x + 0.26f, y - 0.28f, 0.09f)) - 0.028f;
                    Rgba c = Paint(new Rgba(0.84f, 0.68f, 0.40f, 1f), Math.Min(rope1, rope2));
                    return Over(c, Paint(cyan, Min4(shaft, barb1, barb2, barb3)));
                }

                case TttItemMotif.FrostCrossbow:
                {
                    // Cryo-cyan crossbow + 6-pointed snowflake crystal
                    Rgba c = DrawCrossbowBase(x - 0.06f, y - 0.06f, new Rgba(0.24f, 0.52f, 0.84f, 1f), cyan, steel, 0.86f);
                    float sx = x - 0.36f;
                    float sy = y - 0.34f;
                    float f1 = SdSegment(sx, sy, -0.22f, 0f, 0.22f, 0f, 0.028f);
                    float f2 = SdSegment(sx, sy, -0.11f, -0.19f, 0.11f, 0.19f, 0.028f);
                    float f3 = SdSegment(sx, sy, -0.11f, 0.19f, 0.11f, -0.19f, 0.028f);
                    return Over(c, Paint(new Rgba(0.86f, 0.98f, 1.00f, 1f), Math.Min(f1, Math.Min(f2, f3))));
                }

                case TttItemMotif.GoldenCrossbow:
                {
                    // Radiant gold judgment crossbow + 3-point Odin crown crest
                    Rgba c = DrawCrossbowBase(x, y + 0.10f, new Rgba(0.76f, 0.52f, 0.12f, 1f), gold, new Rgba(1f, 0.94f, 0.68f, 1f), 0.92f);
                    float crownBase = SdRoundedBox(x, y - 0.38f, 0.28f, 0.06f, 0.02f);
                    float pL = SdTriangle(x, y - 0.44f, -0.26f, 0.20f, -0.26f, -0.02f, -0.06f, -0.02f);
                    float pC = SdTriangle(x, y - 0.44f, 0.00f, 0.26f, -0.12f, -0.02f, 0.12f, -0.02f);
                    float pR = SdTriangle(x, y - 0.44f, 0.26f, 0.20f, 0.06f, -0.02f, 0.26f, -0.02f);
                    return Over(c, Paint(new Rgba(1.00f, 0.90f, 0.36f, 1f), Min4(crownBase, pL, pC, pR)));
                }

                // ----------------------------------------------------------
                // SHOP GADGETS (16)
                // ----------------------------------------------------------
                case TttItemMotif.RunicC4:
                {
                    // Timed explosive satchel + blinking crimson LED + 4 distinct wires
                    float box = SdRoundedBox(x, y + 0.06f, 0.48f, 0.34f, 0.07f);
                    float display = SdRoundedBox(x - 0.12f, y - 0.04f, 0.22f, 0.12f, 0.03f);
                    float led = SdCircle(x + 0.24f, y - 0.04f, 0.075f);
                    Rgba c = Paint(new Rgba(0.28f, 0.30f, 0.34f, 1f), box);
                    c = Over(c, Paint(new Rgba(0.08f, 0.12f, 0.10f, 1f), display));
                    c = Over(c, Paint(crimson, led));
                    // 4 defuse wires arcing across the top
                    c = Over(c, Paint(crimson, SdSegment(x, y, -0.34f, 0.28f, -0.34f, 0.56f, 0.036f)));
                    c = Over(c, Paint(cyan, SdSegment(x, y, -0.12f, 0.28f, -0.12f, 0.58f, 0.036f)));
                    c = Over(c, Paint(emerald, SdSegment(x, y, 0.12f, 0.28f, 0.12f, 0.58f, 0.036f)));
                    c = Over(c, Paint(gold, SdSegment(x, y, 0.34f, 0.28f, 0.34f, 0.56f, 0.036f)));
                    return c;
                }

                case TttItemMotif.FlareGun:
                {
                    // Short flare pistol + crimson 8-ray starburst flare
                    float grip = SdSegment(x, y, -0.44f, -0.44f, -0.28f, -0.12f, 0.075f);
                    float barrel = SdSegment(x, y, -0.30f, -0.12f, 0.16f, -0.02f, 0.078f);
                    Rgba c = Paint(new Rgba(0.72f, 0.22f, 0.18f, 1f), Math.Min(grip, barrel));
                    float sx = x - 0.36f;
                    float sy = y - 0.30f;
                    float s1 = SdSegment(sx, sy, -0.26f, 0f, 0.26f, 0f, 0.032f);
                    float s2 = SdSegment(sx, sy, 0f, -0.26f, 0f, 0.26f, 0.032f);
                    float s3 = SdSegment(sx, sy, -0.18f, -0.18f, 0.18f, 0.18f, 0.026f);
                    float s4 = SdSegment(sx, sy, -0.18f, 0.18f, 0.18f, -0.18f, 0.026f);
                    c = Over(c, Paint(new Rgba(1.00f, 0.36f, 0.20f, 1f), Min4(s1, s2, s3, s4)));
                    return Over(c, Paint(new Rgba(1.00f, 0.94f, 0.65f, 1f), SdCircle(sx, sy, 0.10f)));
                }

                case TttItemMotif.Decoy:
                {
                    // Wooden Loki totem pillar + radiating fake radar arcs
                    float pillar = SdRoundedBox(x, y + 0.12f, 0.15f, 0.42f, 0.04f);
                    float hornL = SdSegment(x, y, -0.10f, 0.30f, -0.32f, 0.56f, 0.045f);
                    float hornR = SdSegment(x, y, 0.10f, 0.30f, 0.32f, 0.56f, 0.045f);
                    float eyeL = SdCircle(x + 0.06f, y - 0.08f, 0.035f);
                    float eyeR = SdCircle(x - 0.06f, y - 0.08f, 0.035f);
                    float waveL = SdArc(x, y - 0.08f, 0.42f, 0.028f, 2.35f, 3.95f);
                    float waveR = SdArc(x, y - 0.08f, 0.42f, 0.028f, -0.80f, 0.80f);
                    float waveL2 = SdArc(x, y - 0.08f, 0.58f, 0.024f, 2.45f, 3.85f);
                    float waveR2 = SdArc(x, y - 0.08f, 0.58f, 0.024f, -0.70f, 0.70f);
                    Rgba c = Paint(gold, Min4(waveL, waveR, waveL2, waveR2));
                    c = Over(c, Paint(wood, Math.Min(pillar, Math.Min(hornL, hornR))));
                    return Over(c, Paint(crimson, Math.Min(eyeL, eyeR)));
                }

                case TttItemMotif.Teleporter:
                {
                    // Bifrost recall swirl + twin opposing recall arcs
                    float outer = Math.Abs(SdCircle(x, y, 0.48f)) - 0.045f;
                    float mid = Math.Abs(SdCircle(x, y, 0.30f)) - 0.040f;
                    float core = SdCircle(x, y, 0.12f);
                    float arrowTop = SdTriangle(x, y, 0.16f, 0.56f, -0.04f, 0.44f, 0.14f, 0.34f);
                    float arrowBot = SdTriangle(x, y, -0.16f, -0.56f, 0.04f, -0.44f, -0.14f, -0.34f);
                    Rgba c = Paint(cyan, Math.Min(outer, Math.Min(arrowTop, arrowBot)));
                    c = Over(c, Paint(gold, mid));
                    return Over(c, Paint(new Rgba(0.95f, 0.98f, 1.00f, 1f), core));
                }

                case TttItemMotif.MisfireCrossbow:
                {
                    // Cracked red-accented rigged crossbow + jagged yellow hazard bolt
                    Rgba c = DrawCrossbowBase(x, y, new Rgba(0.45f, 0.18f, 0.18f, 1f), crimson, steelDark, 0.92f);
                    float z1 = SdSegment(x, y, -0.14f, 0.52f, 0.12f, 0.08f, 0.048f);
                    float z2 = SdSegment(x, y, 0.12f, 0.08f, -0.08f, 0.04f, 0.048f);
                    float z3 = SdSegment(x, y, -0.08f, 0.04f, 0.18f, -0.48f, 0.048f);
                    return Over(c, Paint(gold, Math.Min(z1, Math.Min(z2, z3))));
                }

                case TttItemMotif.CorpseMine:
                {
                    // Pale skull + 6 crimson proximity-mine spikes
                    float s1 = SdSegment(x, y, -0.60f, 0f, 0.60f, 0f, 0.042f);
                    float s2 = SdSegment(x, y, 0f, -0.60f, 0f, 0.60f, 0.042f);
                    float s3 = SdSegment(x, y, -0.44f, -0.44f, 0.44f, 0.44f, 0.038f);
                    float s4 = SdSegment(x, y, -0.44f, 0.44f, 0.44f, -0.44f, 0.038f);
                    Rgba c = Paint(crimson, Min4(s1, s2, s3, s4));
                    float cranium = SdCircle(x, y - 0.06f, 0.30f);
                    float jaw = SdRoundedBox(x, y + 0.22f, 0.17f, 0.13f, 0.04f);
                    c = Over(c, Paint(bone, Math.Min(cranium, jaw)));
                    float eyeL = SdCircle(x + 0.11f, y - 0.06f, 0.072f);
                    float eyeR = SdCircle(x - 0.11f, y - 0.06f, 0.072f);
                    return Over(c, Paint(crimson, Math.Min(eyeL, eyeR)));
                }

                case TttItemMotif.DnaScanner:
                {
                    // Glowing cyan double-helix DNA strand + circular scan ring
                    float ring = Math.Abs(SdCircle(x, y, 0.56f)) - 0.032f;
                    float waveA = Math.Abs(x - 0.22f * (float)Math.Sin(y * 5.2f)) - 0.045f;
                    float waveB = Math.Abs(x + 0.22f * (float)Math.Sin(y * 5.2f)) - 0.045f;
                    float clipY = Math.Abs(y) - 0.46f;
                    float helixA = Math.Max(waveA, clipY);
                    float helixB = Math.Max(waveB, clipY);
                    float rung1 = SdSegment(x, y, -0.18f, -0.28f, 0.18f, -0.28f, 0.025f);
                    float rung2 = SdSegment(x, y, -0.18f, 0.00f, 0.18f, 0.00f, 0.025f);
                    float rung3 = SdSegment(x, y, -0.18f, 0.28f, 0.18f, 0.28f, 0.025f);
                    Rgba c = Paint(new Rgba(0.24f, 0.62f, 1.00f, 0.85f), ring);
                    c = Over(c, Paint(gold, Math.Min(rung1, Math.Min(rung2, rung3))));
                    c = Over(c, Paint(cyan, helixA));
                    return Over(c, Paint(new Rgba(0.86f, 0.96f, 1.00f, 1f), helixB));
                }

                case TttItemMotif.HealingStation:
                {
                    // Emerald rune cross inside glowing healing ring
                    float ring = Math.Abs(SdCircle(x, y, 0.54f)) - 0.042f;
                    float vBar = SdRoundedBox(x, y, 0.13f, 0.36f, 0.04f);
                    float hBar = SdRoundedBox(x, y, 0.36f, 0.13f, 0.04f);
                    Rgba c = Paint(cyan, ring);
                    return Over(c, Paint(emerald, Math.Min(vBar, hBar)));
                }

                case TttItemMotif.Binoculars:
                {
                    // Twin brass binocular lenses + center bridge + cyan glass glint
                    float bridge = SdRoundedBox(x, y - 0.08f, 0.20f, 0.08f, 0.03f);
                    float bodyL = SdCircle(x + 0.28f, y + 0.02f, 0.27f);
                    float bodyR = SdCircle(x - 0.28f, y + 0.02f, 0.27f);
                    float lensL = SdCircle(x + 0.28f, y + 0.02f, 0.17f);
                    float lensR = SdCircle(x - 0.28f, y + 0.02f, 0.17f);
                    float glintL = SdCircle(x + 0.33f, y - 0.05f, 0.055f);
                    float glintR = SdCircle(x - 0.23f, y - 0.05f, 0.055f);
                    Rgba c = Paint(new Rgba(0.76f, 0.62f, 0.32f, 1f), Math.Min(bridge, Math.Min(bodyL, bodyR)));
                    c = Over(c, Paint(new Rgba(0.14f, 0.44f, 0.82f, 1f), Math.Min(lensL, lensR)));
                    return Over(c, Paint(cyan, Math.Min(glintL, glintR)));
                }

                case TttItemMotif.EclipseBlackout:
                {
                    // Dark occluded sun disc + blazing amber-crimson solar corona
                    float corona = SdCircle(x, y, 0.48f);
                    float r1 = SdSegment(x, y, -0.64f, 0f, 0.64f, 0f, 0.026f);
                    float r2 = SdSegment(x, y, 0f, -0.64f, 0f, 0.64f, 0.026f);
                    float r3 = SdSegment(x, y, -0.46f, -0.46f, 0.46f, 0.46f, 0.024f);
                    float r4 = SdSegment(x, y, -0.46f, 0.46f, 0.46f, -0.46f, 0.024f);
                    Rgba c = Paint(new Rgba(1.00f, 0.56f, 0.16f, 0.95f), Math.Min(corona, Min4(r1, r2, r3, r4)));
                    float rim = Math.Abs(SdCircle(x, y, 0.38f)) - 0.045f;
                    c = Over(c, Paint(gold, rim));
                    float moon = SdCircle(x - 0.04f, y - 0.02f, 0.35f);
                    return Over(c, Paint(new Rgba(0.05f, 0.04f, 0.08f, 1f), moon));
                }

                case TttItemMotif.WardStone:
                {
                    // Tall carved runestone obelisk + glowing cyan center rune + alert arcs
                    float stone = SdTriangle(x, y, 0f, 0.56f, -0.24f, -0.48f, 0.24f, -0.48f);
                    float baseBox = SdRoundedBox(x, y + 0.32f, 0.26f, 0.18f, 0.04f);
                    float runeV = SdSegment(x, y, 0f, -0.24f, 0f, 0.26f, 0.036f);
                    float runeD = SdSegment(x, y, 0f, 0.18f, 0.12f, 0.02f, 0.030f);
                    float arcL = SdArc(x, y - 0.10f, 0.46f, 0.030f, 2.50f, 3.80f);
                    float arcR = SdArc(x, y - 0.10f, 0.46f, 0.030f, -0.65f, 0.65f);
                    Rgba c = Paint(cyan, Math.Min(arcL, arcR));
                    c = Over(c, Paint(steelDark, Math.Min(stone, baseBox)));
                    return Over(c, Paint(cyan, Math.Min(runeV, runeD)));
                }

                case TttItemMotif.PoisonedMead:
                {
                    // Wooden-and-brass banded mead tankard + glowing green venom foam/drop
                    float mug = SdRoundedBox(x + 0.08f, y + 0.10f, 0.28f, 0.36f, 0.06f);
                    float handle = Math.Abs(SdCircle(x - 0.28f, y + 0.08f, 0.16f)) - 0.048f;
                    float band = SdRoundedBox(x + 0.08f, y + 0.24f, 0.28f, 0.05f, 0.01f);
                    float foam1 = SdCircle(x + 0.18f, y - 0.32f, 0.14f);
                    float foam2 = SdCircle(x + 0.02f, y - 0.36f, 0.15f);
                    float foam3 = SdCircle(x - 0.12f, y - 0.30f, 0.12f);
                    float skull = SdCircle(x + 0.08f, y + 0.06f, 0.12f);
                    Rgba c = Paint(gold, handle);
                    c = Over(c, Paint(wood, mug));
                    c = Over(c, Paint(gold, band));
                    c = Over(c, Paint(emerald, Math.Min(foam1, Math.Min(foam2, foam3))));
                    return Over(c, Paint(emerald, skull));
                }

                case TttItemMotif.OdinRavenHorn:
                {
                    // Curved golden-ivory war horn + soaring raven wings above
                    float horn = SdArc(x + 0.04f, y + 0.12f, 0.38f, 0.085f, -2.55f, -0.35f);
                    float bell = SdCircle(x - 0.34f, y + 0.24f, 0.13f);
                    float wingL = SdSegment(x, y, 0.00f, 0.28f, -0.44f, 0.48f, 0.052f);
                    float wingR = SdSegment(x, y, 0.00f, 0.28f, 0.44f, 0.48f, 0.052f);
                    float ravenBody = SdCircle(x, y - 0.30f, 0.10f);
                    Rgba c = Paint(bone, Math.Min(horn, bell));
                    c = Over(c, Paint(gold, Math.Abs(SdCircle(x - 0.34f, y + 0.24f, 0.13f)) - 0.028f));
                    return Over(c, Paint(cyan, Math.Min(ravenBody, Math.Min(wingL, wingR))));
                }

                case TttItemMotif.PocketPortal:
                {
                    // Paired 2-way portals (left cyan oval, right gold oval) + warp bridge
                    float pL = Math.Abs(Len((x + 0.30f) * 1.45f, y * 0.85f) - 0.32f) - 0.050f;
                    float pR = Math.Abs(Len((x - 0.30f) * 1.45f, y * 0.85f) - 0.32f) - 0.050f;
                    float bridge = SdSegment(x, y, -0.22f, 0f, 0.22f, 0f, 0.036f);
                    float dotL = SdCircle(x + 0.30f, y, 0.10f);
                    float dotR = SdCircle(x - 0.30f, y, 0.10f);
                    Rgba c = Paint(new Rgba(0.95f, 0.98f, 1.00f, 0.92f), bridge);
                    c = Over(c, Paint(cyan, Math.Min(pL, dotL)));
                    return Over(c, Paint(gold, Math.Min(pR, dotR)));
                }

                case TttItemMotif.TarFlask:
                {
                    // Dark-amber tar bottle + dripping black viscous tar puddle
                    float bottle = SdCircle(x, y - 0.02f, 0.30f);
                    float neck = SdRoundedBox(x, y - 0.34f, 0.11f, 0.12f, 0.03f);
                    float puddle = SdRoundedBox(x, y + 0.44f, 0.48f, 0.09f, 0.06f);
                    float drip = SdSegment(x, y, 0.20f, -0.10f, 0.24f, -0.40f, 0.048f);
                    Rgba tarDark = new Rgba(0.14f, 0.11f, 0.16f, 1f);
                    Rgba amber = new Rgba(0.86f, 0.48f, 0.14f, 1f);
                    Rgba c = Paint(amber, Math.Min(bottle, neck));
                    c = Over(c, Paint(tarDark, Math.Min(puddle, Math.Min(drip, SdCircle(x, y + 0.06f, 0.22f)))));
                    return Over(c, Paint(gold, SdCircle(x + 0.10f, y - 0.08f, 0.055f)));
                }

                case TttItemMotif.FramingVial:
                {
                    // Tapered crimson-violet apothecary vial + concentric DNA fingerprint ring
                    float vialBody = SdTriangle(x + 0.14f, y + 0.08f, 0f, 0.42f, -0.28f, -0.36f, 0.28f, -0.36f);
                    float neck = SdRoundedBox(x + 0.14f, y - 0.42f, 0.09f, 0.10f, 0.03f);
                    float print1 = Math.Abs(SdCircle(x - 0.28f, y - 0.04f, 0.24f)) - 0.028f;
                    float print2 = Math.Abs(SdCircle(x - 0.28f, y - 0.04f, 0.14f)) - 0.026f;
                    float printDot = SdCircle(x - 0.28f, y - 0.04f, 0.055f);
                    Rgba c = Paint(violet, Math.Min(vialBody, neck));
                    c = Over(c, Paint(crimson, SdRoundedBox(x + 0.14f, y + 0.18f, 0.18f, 0.14f, 0.04f)));
                    return Over(c, Paint(crimson, Math.Min(print1, Math.Min(print2, printDot))));
                }

                // ----------------------------------------------------------
                // MODE-ONLY WEAPONS & COLLECTIBLES (5)
                // ----------------------------------------------------------
                case TttItemMotif.DraugrClaws:
                {
                    // 3 parallel diagonal glowing emerald claw slash gashes
                    float s1 = SdSegment(x, y, -0.52f, 0.28f, 0.24f, -0.48f, 0.058f);
                    float s2 = SdSegment(x, y, -0.34f, 0.48f, 0.44f, -0.30f, 0.064f);
                    float s3 = SdSegment(x, y, -0.14f, 0.56f, 0.56f, -0.14f, 0.056f);
                    Rgba c = Paint(emerald, Math.Min(s1, Math.Min(s2, s3)));
                    float core = SdSegment(x, y, -0.30f, 0.44f, 0.40f, -0.26f, 0.024f);
                    return Over(c, Paint(new Rgba(0.84f, 1.00f, 0.88f, 1f), core));
                }

                case TttItemMotif.MurderKnife:
                {
                    // Slim violet-silver ritual stiletto dagger
                    float blade = SdTriangle(x, y, 0.56f, 0.56f, -0.16f, -0.02f, 0.02f, -0.16f);
                    float guard = SdSegment(x, y, -0.26f, 0.06f, 0.06f, -0.26f, 0.046f);
                    float grip = SdSegment(x, y, -0.54f, -0.54f, -0.12f, -0.12f, 0.055f);
                    Rgba c = Paint(steel, blade);
                    c = Over(c, Paint(violet, guard));
                    return Over(c, Paint(crimson, grip));
                }

                case TttItemMotif.MurderCrossbow:
                {
                    // Violet-silver lawbringer duelist crossbow + gleaming heavy bolt
                    Rgba c = DrawCrossbowBase(x, y, new Rgba(0.38f, 0.22f, 0.56f, 1f), violet, steel, 0.96f);
                    float star = SdDiamond(x - 0.36f, y - 0.36f, 0.17f);
                    return Over(c, Paint(gold, star));
                }

                case TttItemMotif.InstagibCrossbow:
                {
                    // Sleek rail-crossbow + blazing cyan-gold lightning beam
                    Rgba c = DrawCrossbowBase(x + 0.06f, y + 0.06f, steelDark, cyan, steel, 0.88f);
                    float beam = SdSegment(x, y, -0.44f, -0.44f, 0.58f, 0.58f, 0.052f);
                    float core = SdSegment(x, y, -0.44f, -0.44f, 0.58f, 0.58f, 0.022f);
                    c = Over(c, Paint(cyan, beam));
                    return Over(c, Paint(new Rgba(1f, 1f, 1f, 1f), core));
                }

                case TttItemMotif.RuneShard:
                {
                    // Glowing faceted violet crystal shard + Elder Futhark inner rune
                    float shard = SdDiamond(x * 1.45f, y * 0.85f, 0.54f);
                    float inner = SdDiamond(x * 1.45f, y * 0.85f, 0.30f);
                    float runeV = SdSegment(x, y, 0f, -0.26f, 0f, 0.26f, 0.030f);
                    float runeA = SdSegment(x, y, 0f, 0.08f, 0.14f, 0.20f, 0.026f);
                    float runeB = SdSegment(x, y, 0f, -0.04f, 0.14f, 0.08f, 0.026f);
                    Rgba c = Paint(violet, shard);
                    c = Over(c, Paint(cyan, inner));
                    return Over(c, Paint(new Rgba(0.96f, 0.96f, 1.00f, 1f), Math.Min(runeV, Math.Min(runeA, runeB))));
                }

                // ----------------------------------------------------------
                // PASSIVE SHOP ITEMS (5)
                // ----------------------------------------------------------
                case TttItemMotif.BodyArmor:
                {
                    // Riveted Viking lamellar chestplate / heater shield crest
                    float upper = SdRoundedBox(x, y - 0.10f, 0.42f, 0.30f, 0.08f);
                    float lower = SdTriangle(x, y, -0.42f, -0.04f, 0.42f, -0.04f, 0f, -0.58f);
                    float shield = Math.Min(upper, lower);
                    float chevronL = SdSegment(x, y, -0.22f, 0.10f, 0f, -0.14f, 0.048f);
                    float chevronR = SdSegment(x, y, 0.22f, 0.10f, 0f, -0.14f, 0.048f);
                    Rgba c = Paint(steel, shield);
                    c = Over(c, Paint(new Rgba(0.24f, 0.46f, 0.72f, 1f), shield + 0.09f));
                    return Over(c, Paint(gold, Math.Min(chevronL, chevronR)));
                }

                case TttItemMotif.Disguiser:
                {
                    // Shadowy hooded phantom cloak + glowing violet stealth eyes
                    float hood = Math.Min(
                        SdCircle(x, y - 0.04f, 0.44f),
                        SdTriangle(x, y, 0f, 0.58f, -0.48f, -0.46f, 0.48f, -0.46f));
                    float voidFace = SdCircle(x, y + 0.02f, 0.28f);
                    float eyeL = SdSegment(x, y, -0.18f, 0.06f, -0.06f, 0.00f, 0.036f);
                    float eyeR = SdSegment(x, y, 0.18f, 0.06f, 0.06f, 0.00f, 0.036f);
                    Rgba c = Paint(new Rgba(0.30f, 0.20f, 0.44f, 1f), hood);
                    c = Over(c, Paint(new Rgba(0.05f, 0.04f, 0.08f, 1f), voidFace));
                    return Over(c, Paint(violet, Math.Min(eyeL, eyeR)));
                }

                case TttItemMotif.Radar:
                {
                    // Sweeping emerald-gold radar compass rings + ping blips
                    float r1 = Math.Abs(SdCircle(x, y, 0.54f)) - 0.034f;
                    float r2 = Math.Abs(SdCircle(x, y, 0.34f)) - 0.028f;
                    float r3 = Math.Abs(SdCircle(x, y, 0.14f)) - 0.024f;
                    float sweep = SdSegment(x, y, 0f, 0f, 0.38f, 0.38f, 0.040f);
                    float b1 = SdCircle(x - 0.24f, y - 0.18f, 0.065f);
                    float b2 = SdCircle(x + 0.28f, y + 0.16f, 0.058f);
                    Rgba c = Paint(emerald, Math.Min(r1, Math.Min(r2, r3)));
                    c = Over(c, Paint(gold, sweep));
                    return Over(c, Paint(crimson, Math.Min(b1, b2)));
                }

                case TttItemMotif.CorpseBag:
                {
                    // Tied dark-charcoal burial shroud sack + gold rope cinch + faint skull
                    float sack = SdCircle(x, y + 0.14f, 0.38f);
                    float topFrill = SdTriangle(x, y, 0f, 0.20f, -0.22f, 0.52f, 0.22f, 0.52f);
                    float tie = SdRoundedBox(x, y - 0.24f, 0.18f, 0.05f, 0.02f);
                    float skull = SdCircle(x, y + 0.16f, 0.13f);
                    Rgba c = Paint(new Rgba(0.28f, 0.24f, 0.30f, 1f), Math.Min(sack, topFrill));
                    c = Over(c, Paint(gold, tie));
                    return Over(c, Paint(bone, skull));
                }

                case TttItemMotif.Defuser:
                {
                    // Crossed precision wire-cutter pliers + crisp cyan electric spark
                    float jaw1 = SdSegment(x, y, -0.38f, -0.48f, 0.22f, 0.30f, 0.056f);
                    float jaw2 = SdSegment(x, y, 0.38f, -0.48f, -0.22f, 0.30f, 0.056f);
                    float pivot = SdCircle(x, y - 0.06f, 0.085f);
                    float spark1 = SdSegment(x, y, 0f, 0.26f, 0f, 0.58f, 0.032f);
                    float spark2 = SdSegment(x, y, -0.16f, 0.42f, 0.16f, 0.42f, 0.032f);
                    Rgba c = Paint(steel, Math.Min(jaw1, jaw2));
                    c = Over(c, Paint(gold, pivot));
                    return Over(c, Paint(cyan, Math.Min(spark1, spark2)));
                }

                default:
                    return Paint(steel, SdCircle(x, y, 0.35f));
            }
        }

        private static Rgba DrawCrossbowBase(
            float x,
            float y,
            Rgba stockColor,
            Rgba limbColor,
            Rgba boltColor,
            float scale)
        {
            float sx = x / scale;
            float sy = y / scale;
            float stock = SdSegment(sx, sy, -0.50f, -0.48f, 0.42f, 0.44f, 0.062f);
            float limb = SdSegment(sx, sy, -0.22f, 0.48f, 0.48f, -0.22f, 0.058f);
            float str1 = SdSegment(sx, sy, -0.22f, 0.48f, -0.14f, -0.14f, 0.018f);
            float str2 = SdSegment(sx, sy, 0.48f, -0.22f, -0.14f, -0.14f, 0.018f);
            float bolt = SdSegment(sx, sy, -0.14f, -0.14f, 0.56f, 0.56f, 0.032f);

            Rgba c = Paint(new Rgba(0.84f, 0.86f, 0.90f, 0.80f), Math.Min(str1, str2));
            c = Over(c, Paint(stockColor, stock));
            c = Over(c, Paint(limbColor, limb));
            return Over(c, Paint(boltColor, bolt));
        }

        private static Rgba DrawSingleDagger(float x, float y, float angleRad, float ox, float oy, Rgba bladeCol, Rgba hiltCol)
        {
            Rotate(x - ox, y - oy, angleRad, out float rx, out float ry);
            float blade = SdTriangle(rx, ry, 0f, 0.54f, -0.07f, -0.06f, 0.07f, -0.06f);
            float guard = SdRoundedBox(rx, ry + 0.08f, 0.14f, 0.035f, 0.015f);
            float hilt = SdRoundedBox(rx, ry + 0.28f, 0.042f, 0.16f, 0.02f);
            Rgba c = Paint(bladeCol, blade);
            return Over(c, Paint(hiltCol, Math.Min(guard, hilt)));
        }

        // ------------------------------------------------------------------
        // 8 [Z] Quick-Callout Radial Glyphs
        // ------------------------------------------------------------------

        private static Rgba EvaluateCalloutSample(int calloutId, float x, float y)
        {
            float disc = SdCircle(x, y, 0.92f);
            if (disc > 0.02f)
            {
                return new Rgba(0f, 0f, 0f, 0f);
            }

            float discMask = SmoothCoverage(disc, 0.02f);
            Rgba bg = new Rgba(0.08f, 0.11f, 0.16f, 0.92f * discMask);
            Rgba accent = calloutId switch
            {
                1 => new Rgba(1.00f, 0.36f, 0.28f, 1f), // Under Attack
                2 => new Rgba(0.30f, 0.96f, 0.42f, 1f), // Proven Innocent
                3 => new Rgba(1.00f, 0.24f, 0.24f, 1f), // Traitor!
                4 => new Rgba(0.76f, 0.82f, 0.90f, 1f), // Body Found
                5 => new Rgba(1.00f, 0.66f, 0.24f, 1f), // Suspicious
                6 => new Rgba(0.38f, 0.82f, 1.00f, 1f), // With Ally
                7 => new Rgba(0.30f, 0.90f, 1.00f, 1f), // To Tester
                _ => new Rgba(0.40f, 0.98f, 0.56f, 1f)  // All Clear
            };

            float rim = Math.Abs(SdCircle(x, y, 0.84f)) - 0.055f;
            bg = Over(bg, new Rgba(accent.R, accent.G, accent.B, 0.92f * SmoothCoverage(rim, 0.02f)));

            Rgba glyph;
            switch (calloutId)
            {
                case 1: // Crossed Swords (Under Attack)
                {
                    float s1 = SdSegment(x, y, -0.46f, -0.46f, 0.46f, 0.46f, 0.068f);
                    float s2 = SdSegment(x, y, 0.46f, -0.46f, -0.46f, 0.46f, 0.068f);
                    float g1 = SdSegment(x, y, -0.36f, -0.16f, -0.16f, -0.36f, 0.048f);
                    float g2 = SdSegment(x, y, 0.36f, -0.16f, 0.16f, -0.36f, 0.048f);
                    glyph = Paint(accent, Min4(s1, s2, g1, g2));
                    break;
                }
                case 2: // Shield + Checkmark (Proven Innocent)
                {
                    float c1 = SdSegment(x, y, -0.42f, -0.02f, -0.12f, -0.34f, 0.088f);
                    float c2 = SdSegment(x, y, -0.12f, -0.34f, 0.46f, 0.34f, 0.088f);
                    glyph = Paint(accent, Math.Min(c1, c2));
                    break;
                }
                case 3: // Warning Triangle + Exclamation (Traitor!)
                {
                    float tri = Math.Abs(SdTriangle(x, y, 0f, 0.56f, -0.52f, -0.40f, 0.52f, -0.40f)) - 0.055f;
                    float bar = SdSegment(x, y, 0f, 0.24f, 0f, -0.10f, 0.062f);
                    float dot = SdCircle(x, y + 0.26f, 0.065f);
                    glyph = Paint(accent, Math.Min(tri, Math.Min(bar, dot)));
                    break;
                }
                case 4: // Tombstone / Corpse (Body Found)
                {
                    float top = SdCircle(x, y - 0.10f, 0.34f);
                    float body = SdRoundedBox(x, y + 0.16f, 0.34f, 0.28f, 0.04f);
                    float crossV = SdSegment(x, y, 0f, 0.26f, 0f, -0.14f, 0.045f);
                    float crossH = SdSegment(x, y, -0.16f, 0.12f, 0.16f, 0.12f, 0.045f);
                    glyph = Paint(accent, Math.Min(top, body));
                    glyph = Over(glyph, Paint(new Rgba(0.08f, 0.10f, 0.15f, 1f), Math.Min(crossV, crossH)));
                    break;
                }
                case 5: // Narrowed Watchful Eye (Suspicious)
                {
                    float eyeOuter = Math.Max(SdCircle(x, y + 0.36f, 0.68f), SdCircle(x, y - 0.36f, 0.68f));
                    float outline = Math.Abs(eyeOuter) - 0.065f;
                    float pupil = SdCircle(x, y, 0.16f);
                    glyph = Paint(accent, Math.Min(outline, pupil));
                    break;
                }
                case 6: // Twin Linked Shields (With Ally)
                {
                    float left = SdCircle(x + 0.22f, y, 0.28f);
                    float right = SdCircle(x - 0.22f, y, 0.28f);
                    float link = SdSegment(x, y, -0.22f, 0f, 0.22f, 0f, 0.09f);
                    glyph = Paint(accent, Math.Min(left, Math.Min(right, link)));
                    break;
                }
                case 7: // Cyan Rune Arch Gate (To Tester)
                {
                    float arch = SdArc(x, y - 0.04f, 0.38f, 0.080f, 0f, (float)Math.PI);
                    float postL = SdSegment(x, y, -0.38f, 0.04f, -0.38f, -0.44f, 0.080f);
                    float postR = SdSegment(x, y, 0.38f, 0.04f, 0.38f, -0.44f, 0.080f);
                    float core = SdDiamond(x, y + 0.08f, 0.18f);
                    glyph = Paint(accent, Min4(arch, postL, postR, core));
                    break;
                }
                default: // Calm Beacon Ring (All Clear)
                {
                    float ring = Math.Abs(SdCircle(x, y, 0.44f)) - 0.062f;
                    float core = SdCircle(x, y, 0.18f);
                    glyph = Paint(accent, Math.Min(ring, core));
                    break;
                }
            }

            return Over(bg, glyph);
        }

        // ------------------------------------------------------------------
        // HUD Passive / Status Badges (18x18 display, 64x64 4x-SSAA source)
        // ------------------------------------------------------------------

        private static Rgba EvaluateHudBadgeSample(TttHudBadgeKind kind, float x, float y)
        {
            switch (kind)
            {
                case TttHudBadgeKind.Armor:
                    return EvaluateItemSample(new TttIconSpec(TttShopItemIds.BodyArmor, TttItemMotif.BodyArmor, TttIconAccent.DetectiveAzure, DetectiveHex), x, y);
                case TttHudBadgeKind.DisguiserOn:
                    return EvaluateItemSample(new TttIconSpec(TttShopItemIds.Disguiser, TttItemMotif.Disguiser, TttIconAccent.ModeViolet, ModeHex), x, y);
                case TttHudBadgeKind.DisguiserOff:
                    return EvaluateItemSample(new TttIconSpec(TttShopItemIds.Disguiser, TttItemMotif.Disguiser, TttIconAccent.NeutralSteel, NeutralHex), x, y);
                case TttHudBadgeKind.Radar:
                    return EvaluateItemSample(new TttIconSpec(TttShopItemIds.Radar, TttItemMotif.Radar, TttIconAccent.SharedGold, SharedHex), x, y);
                case TttHudBadgeKind.Defuser:
                    return EvaluateItemSample(new TttIconSpec(TttShopItemIds.Defuser, TttItemMotif.Defuser, TttIconAccent.DetectiveAzure, DetectiveHex), x, y);
                case TttHudBadgeKind.BodyBag:
                    return EvaluateItemSample(new TttIconSpec(TttShopItemIds.CorpseBag, TttItemMotif.CorpseBag, TttIconAccent.TraitorCrimson, TraitorHex), x, y);
                case TttHudBadgeKind.Dna:
                    return EvaluateItemSample(new TttIconSpec(TttShopItemIds.DnaScanner, TttItemMotif.DnaScanner, TttIconAccent.DetectiveAzure, DetectiveHex), x, y);
                case TttHudBadgeKind.C4:
                    return EvaluateItemSample(new TttIconSpec(TttShopItemIds.RunicC4, TttItemMotif.RunicC4, TttIconAccent.TraitorCrimson, TraitorHex), x, y);
                default:
                    return EvaluateItemSample(new TttIconSpec(TttShopItemIds.EclipseBlackout, TttItemMotif.EclipseBlackout, TttIconAccent.TraitorCrimson, TraitorHex), x, y);
            }
        }

        // ------------------------------------------------------------------
        // Compact Tactical Radar Legend Glyphs
        // ------------------------------------------------------------------

        private static Rgba EvaluateRadarLegendSample(TttRadarLegendKind kind, float x, float y)
        {
            float bgD = SdCircle(x, y, 0.88f);
            Rgba bg = new Rgba(0.06f, 0.08f, 0.12f, 0.85f * SmoothCoverage(bgD, 0.03f));

            switch (kind)
            {
                case TttRadarLegendKind.You:
                {
                    float tri = SdTriangle(x, y, 0f, 0.62f, -0.46f, -0.46f, 0.46f, -0.46f);
                    return Over(bg, Paint(new Rgba(1f, 1f, 1f, 1f), tri));
                }
                case TttRadarLegendKind.Tester:
                {
                    float diamond = SdDiamond(x, y, 0.56f);
                    return Over(bg, Paint(new Rgba(0.28f, 0.89f, 1.00f, 1f), diamond));
                }
                case TttRadarLegendKind.Hearth:
                {
                    float outer = Math.Min(
                        SdTriangle(x, y, 0f, 0.62f, -0.44f, -0.26f, 0.44f, -0.26f),
                        SdCircle(x, y + 0.20f, 0.36f));
                    float inner = SdCircle(x, y + 0.18f, 0.18f);
                    Rgba c = Over(bg, Paint(new Rgba(1.00f, 0.66f, 0.18f, 1f), outer));
                    return Over(c, Paint(new Rgba(1.00f, 0.92f, 0.56f, 1f), inner));
                }
                case TttRadarLegendKind.Corpse:
                {
                    float s1 = SdSegment(x, y, -0.44f, -0.44f, 0.44f, 0.44f, 0.12f);
                    float s2 = SdSegment(x, y, -0.44f, 0.44f, 0.44f, -0.44f, 0.12f);
                    return Over(bg, Paint(new Rgba(0.76f, 0.80f, 0.86f, 1f), Math.Min(s1, s2)));
                }
                case TttRadarLegendKind.Intel:
                {
                    float ring = Math.Abs(SdCircle(x, y, 0.50f)) - 0.10f;
                    float dot = SdCircle(x, y, 0.20f);
                    Rgba c = Over(bg, Paint(new Rgba(0.30f, 0.76f, 1.00f, 1f), ring));
                    return Over(c, Paint(new Rgba(1.00f, 0.84f, 0.28f, 1f), dot));
                }
                default: // Traitor
                {
                    float ring = SdCircle(x, y, 0.54f);
                    float inner = SdCircle(x, y, 0.20f);
                    Rgba c = Over(bg, Paint(new Rgba(1.00f, 0.25f, 0.23f, 1f), ring));
                    return Over(c, Paint(new Rgba(1.00f, 0.86f, 0.84f, 1f), inner));
                }
            }
        }

        // ------------------------------------------------------------------
        // Analytical SDF Primitives & Compositing Helpers
        // ------------------------------------------------------------------

        private static Rgba Paint(Rgba color, float signedDistance)
        {
            float cov = SmoothCoverage(signedDistance, 0.022f);
            return new Rgba(color.R, color.G, color.B, color.A * cov);
        }

        private static Rgba Over(Rgba dst, Rgba src)
        {
            float sa = Clamp01(src.A);
            float da = Clamp01(dst.A);
            float outA = sa + da * (1f - sa);
            if (outA <= 0.0001f)
            {
                return new Rgba(0f, 0f, 0f, 0f);
            }

            float inv = 1f / outA;
            return new Rgba(
                (src.R * sa + dst.R * da * (1f - sa)) * inv,
                (src.G * sa + dst.G * da * (1f - sa)) * inv,
                (src.B * sa + dst.B * da * (1f - sa)) * inv,
                outA);
        }

        private static float SmoothCoverage(float d, float aa)
        {
            float t = Clamp01((aa - d) / (2f * aa));
            return t * t * (3f - 2f * t);
        }

        private static float SdCircle(float x, float y, float r)
        {
            return Len(x, y) - r;
        }

        private static float SdDiamond(float x, float y, float r)
        {
            return (Math.Abs(x) + Math.Abs(y) - r) * 0.70710678f;
        }

        private static float SdRoundedBox(float x, float y, float halfW, float halfH, float r)
        {
            float qx = Math.Abs(x) - (halfW - r);
            float qy = Math.Abs(y) - (halfH - r);
            float ox = qx > 0f ? qx : 0f;
            float oy = qy > 0f ? qy : 0f;
            float inside = Math.Min(Math.Max(qx, qy), 0f);
            return Len(ox, oy) + inside - r;
        }

        private static float SdSegment(float px, float py, float ax, float ay, float bx, float by, float radius)
        {
            float pax = px - ax;
            float pay = py - ay;
            float bax = bx - ax;
            float bay = by - ay;
            float denom = bax * bax + bay * bay;
            float h = denom > 1e-6f ? Clamp01((pax * bax + pay * bay) / denom) : 0f;
            return Len(pax - bax * h, pay - bay * h) - radius;
        }

        private static float SdArc(float x, float y, float radius, float thickness, float startAngle, float endAngle)
        {
            float a = (float)Math.Atan2(y, x);
            float mid = 0.5f * (startAngle + endAngle);
            float halfSpan = Math.Abs(endAngle - startAngle) * 0.5f;
            float diff = WrapAngle(a - mid);
            if (Math.Abs(diff) <= halfSpan)
            {
                return Math.Abs(Len(x, y) - radius) - thickness;
            }

            float sx = (float)Math.Cos(startAngle) * radius;
            float sy = (float)Math.Sin(startAngle) * radius;
            float ex = (float)Math.Cos(endAngle) * radius;
            float ey = (float)Math.Sin(endAngle) * radius;
            return Math.Min(Len(x - sx, y - sy), Len(x - ex, y - ey)) - thickness;
        }

        private static float SdTriangle(float px, float py, float ax, float ay, float bx, float by, float cx, float cy)
        {
            float e0x = bx - ax, e0y = by - ay;
            float e1x = cx - bx, e1y = cy - by;
            float e2x = ax - cx, e2y = ay - cy;

            float v0x = px - ax, v0y = py - ay;
            float v1x = px - bx, v1y = py - by;
            float v2x = px - cx, v2y = py - cy;

            float t0 = Clamp01((v0x * e0x + v0y * e0y) / Math.Max(1e-6f, e0x * e0x + e0y * e0y));
            float t1 = Clamp01((v1x * e1x + v1y * e1y) / Math.Max(1e-6f, e1x * e1x + e1y * e1y));
            float t2 = Clamp01((v2x * e2x + v2y * e2y) / Math.Max(1e-6f, e2x * e2x + e2y * e2y));

            float pq0x = v0x - e0x * t0, pq0y = v0y - e0y * t0;
            float pq1x = v1x - e1x * t1, pq1y = v1y - e1y * t1;
            float pq2x = v2x - e2x * t2, pq2y = v2y - e2y * t2;

            float dSq = Math.Min(
                pq0x * pq0x + pq0y * pq0y,
                Math.Min(pq1x * pq1x + pq1y * pq1y, pq2x * pq2x + pq2y * pq2y));

            float s = (e0x * e2y - e0y * e2x) >= 0f ? 1f : -1f;
            float s0 = s * (v0x * e0y - v0y * e0x);
            float s1 = s * (v1x * e1y - v1y * e1x);
            float s2 = s * (v2x * e2y - v2y * e2x);
            bool inside = s0 >= 0f && s1 >= 0f && s2 >= 0f;
            float dist = (float)Math.Sqrt(dSq);
            return inside ? -dist : dist;
        }

        private static void Rotate(float x, float y, float radians, out float rx, out float ry)
        {
            float c = (float)Math.Cos(radians);
            float s = (float)Math.Sin(radians);
            rx = x * c - y * s;
            ry = x * s + y * c;
        }

        private static float WrapAngle(float a)
        {
            const float pi = (float)Math.PI;
            const float twoPi = (float)(2.0 * Math.PI);
            while (a > pi) a -= twoPi;
            while (a < -pi) a += twoPi;
            return a;
        }

        private static float Len(float x, float y) => (float)Math.Sqrt(x * x + y * y);

        private static float Min4(float a, float b, float c, float d) => Math.Min(Math.Min(a, b), Math.Min(c, d));

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        private static byte ToByte(float v)
        {
            int n = (int)(Clamp01(v) * 255f + 0.5f);
            return (byte)(n < 0 ? 0 : (n > 255 ? 255 : n));
        }
    }
}
