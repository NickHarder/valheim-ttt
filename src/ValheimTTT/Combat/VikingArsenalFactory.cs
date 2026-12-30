using System;
using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.UI;

namespace ValheimTTT.Combat
{
    public static class VikingArsenalFactory
    {
        public const string SmokeOccluderName = "TTT_SmokeOccluder";
        public const float DiscombobulatorRadiusMeters = 5.5f;
        public const float DiscombobulatorForce = 260f;

        private static readonly List<ShopItemDef> ShopCatalog = new List<ShopItemDef>
        {
            // Traitor Shop (15 available: 12 TraitorOnly + 3 TraitorOrDetective)
            new ShopItemDef
            {
                ItemId = TttShopItemIds.AssassinDagger,
                DisplayName = "Runic Assassin Dagger",
                Description = "Single-use silent backstab (999 pierce when Dot < -0.35).",
                PrefabName = TttShopItemIds.AssassinDagger,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.BodyArmor,
                DisplayName = "Body Armor Vest",
                Description = "Passive +20 armor (~30% non-headshot mitigation).",
                PrefabName = TttShopItemIds.BodyArmor,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOrDetective,
                MaxPerRound = 1,
                IsPassiveFlag = true
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.SilencedBow,
                DisplayName = "Silenced Bow",
                Description = "Suppressed draw/fire SFX, 45 body / 90 headshot (+24 arrows).",
                PrefabName = TttShopItemIds.SilencedBow,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.RunicC4,
                DisplayName = "Runic C4",
                Description = "Timed explosive armed on placement, defusable by cutting 1 of 4 wires.",
                PrefabName = TttShopItemIds.RunicC4,
                CreditCost = 2,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.Disguiser,
                DisplayName = "Rune Disguiser",
                Description = "Toggleable stealth (B key): hides nameplate and health bracket.",
                PrefabName = TttShopItemIds.Disguiser,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = true
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.Radar,
                DisplayName = "Odin's Raven Radar",
                Description = "Passive periodic pulse revealing living player locations on HUD.",
                PrefabName = TttShopItemIds.Radar,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOrDetective,
                MaxPerRound = 1,
                IsPassiveFlag = true
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.FlareGun,
                DisplayName = "Muspelheim Flare Gun",
                Description = "Single-use corpse incinerator (<=15m) destroying DNA & body evidence.",
                PrefabName = TttShopItemIds.FlareGun,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.Decoy,
                DisplayName = "Loki Decoy Totem",
                Description = "Deployable rune totem redirecting DNA Scanner & Radar pings.",
                PrefabName = TttShopItemIds.Decoy,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.Teleporter,
                DisplayName = "Bifrost Rune Teleporter",
                Description = "3-charge mark (RMB) & recall (LMB) rune stone (20s cooldown).",
                PrefabName = TttShopItemIds.Teleporter,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOrDetective,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.MisfireCrossbow,
                DisplayName = "Cursed Loki Misfire Arbalest",
                Description = "Deploy fake Runic Arbalest floor trap that explodes when fired by Innocents.",
                PrefabName = TttShopItemIds.MisfireCrossbow,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.CorpseBag,
                DisplayName = "Hel's Shroud Body Bag",
                Description = "Passive sack ([J] key): conceal & carry an unconfirmed corpse.",
                PrefabName = TttShopItemIds.CorpseBag,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = true
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.CorpseMine,
                DisplayName = "Draugr Corpse Booby-Trap",
                Description = "Rig an unconfirmed corpse (<=4.5m) to explode when searched.",
                PrefabName = TttShopItemIds.CorpseMine,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.Harpoon,
                DisplayName = "Kraken Abyssal Harpoon",
                Description = "Single-use 250-damage throwable harpoon.",
                PrefabName = TttShopItemIds.Harpoon,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.EclipseBlackout,
                DisplayName = "Fenrir Eclipse Blackout",
                Description = "Plunge the arena into a 20s dark eclipse with thunder (Traitor-only, 60s global cooldown).",
                PrefabName = TttShopItemIds.EclipseBlackout,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = true
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.PoisonedMead,
                DisplayName = "Loki's Venom-Laced Mead",
                Description = "Lace a banquet tankard or deploy a fake one: 8s alibi delay, then 80 silent poison dmg (curable at Healing Station).",
                PrefabName = TttShopItemIds.PoisonedMead,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            // Detective Shop (10 available: 7 DetectiveOnly + 3 TraitorOrDetective)
            // Note: TTT_DnaScanner is registered in WeaponStatRegistry and granted FREE to Detectives at StartActive.
            new ShopItemDef
            {
                ItemId = TttShopItemIds.FrostCrossbow,
                DisplayName = "Frost Cryo-Taser",
                Description = "2-shot cryo crossbow slowing hit targets by 60% for 4s (15 pierce).",
                PrefabName = TttShopItemIds.FrostCrossbow,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.DetectiveOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.HealingStation,
                DisplayName = "Runic Healing Station",
                Description = "Shared 200 HP healing pool (+10 HP/s).",
                PrefabName = TttShopItemIds.HealingStation,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.DetectiveOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.Binoculars,
                DisplayName = "Watcher Binoculars",
                Description = "Long-range zoom and remote corpse identification (26m LOS).",
                PrefabName = TttShopItemIds.Binoculars,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.DetectiveOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.Defuser,
                DisplayName = "Runic Wire Defuser",
                Description = "Passive 100% safe C4 wire cutter leaving planter DNA.",
                PrefabName = TttShopItemIds.Defuser,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.DetectiveOnly,
                MaxPerRound = 1,
                IsPassiveFlag = true
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.GoldenCrossbow,
                DisplayName = "Odin's Golden Judgment",
                Description = "1-shot judgment bolt: instant Traitor smite or Detective backfire.",
                PrefabName = TttShopItemIds.GoldenCrossbow,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.DetectiveOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.WardStone,
                DisplayName = "Hugin's Ward Stone",
                Description = "Deployable rune ward (14m): chimes and pings Detectives on nearby violence or corpse tampering.",
                PrefabName = TttShopItemIds.WardStone,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.DetectiveOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.OdinRavenHorn,
                DisplayName = "Odin's Raven Horn",
                Description = "2-use recon horn: 6s tethered aerial Hugin flight (32m radius) leaving your body vulnerable.",
                PrefabName = TttShopItemIds.OdinRavenHorn,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.DetectiveOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.PocketPortal,
                DisplayName = "Bifrost Pocket Portal",
                Description = "2-Way Bifrost Pocket Portals: place Anchor A & Anchor B (25s or 4 transits).",
                PrefabName = TttShopItemIds.PocketPortal,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOrDetective,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.TarFlask,
                DisplayName = "Gjall Tar Flask",
                Description = "Gjall Tar Flask: creates 4.5m tar pool (55% slow) ignitable by fire into 18 DPS inferno.",
                PrefabName = TttShopItemIds.TarFlask,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            },
            new ShopItemDef
            {
                ItemId = TttShopItemIds.FramingVial,
                DisplayName = "Loki's Framing Vial",
                Description = "Loki's Framing Vial: sample a living player's DNA and plant it on an unconfirmed corpse.",
                PrefabName = TttShopItemIds.FramingVial,
                CreditCost = 1,
                Restriction = ShopRoleRestriction.TraitorOnly,
                MaxPerRound = 1,
                IsPassiveFlag = false
            }
        };

        private static readonly HashSet<string> ShopPrefabIds = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> ShopDisplayNames = new HashSet<string>(StringComparer.Ordinal);
        private static readonly List<GameObject> ActiveSmokeClouds = new List<GameObject>();
        private static readonly List<GameObject> ActiveFireZones = new List<GameObject>();

        private static Dictionary<int, WeaponStatProfile>? _profilesByPrefabHash;
        private static bool _hooksSubscribed;
        private static bool _itemsCreated;
        private static GameObject? _smokeProjectilePrefab;
        private static GameObject? _fireBombProjectilePrefab;
        private static GameObject? _discombobulatorProjectilePrefab;
        private static GameObject? _harpoonProjectilePrefab;
        private static GameObject? _throwingKnifeProjectilePrefab;
        private static GameObject? _frostCrossbowProjectilePrefab;
        private static Material? _cachedSmokeMaterial;
        private static Material? _cachedFireMaterial;
        private static Material? _cachedShockwaveMaterial;
        private static Material? _cachedShardGlowMaterial;

        public static bool HasActiveSmokeClouds
        {
            get
            {
                for (int i = ActiveSmokeClouds.Count - 1; i >= 0; i--)
                {
                    if (ActiveSmokeClouds[i] == null)
                    {
                        ActiveSmokeClouds.RemoveAt(i);
                    }
                }

                return ActiveSmokeClouds.Count > 0;
            }
        }

        static VikingArsenalFactory()
        {
            for (int i = 0; i < ShopCatalog.Count; i++)
            {
                ShopPrefabIds.Add(ShopCatalog[i].ItemId);
                if (!string.IsNullOrEmpty(ShopCatalog[i].PrefabName))
                {
                    ShopPrefabIds.Add(ShopCatalog[i].PrefabName);
                }

                if (!string.IsNullOrEmpty(ShopCatalog[i].DisplayName))
                {
                    ShopDisplayNames.Add(ShopCatalog[i].DisplayName);
                }
            }

            // Keep Detective's free DNA Scanner non-droppable just like shop gadgets.
            ShopPrefabIds.Add(TttShopItemIds.DnaScanner);
            ShopDisplayNames.Add("Odin's Rune DNA Scanner");
        }

        public static IReadOnlyList<ShopItemDef> GetShopCatalog() => ShopCatalog;

        public static bool IsShopItem(ItemDrop.ItemData? item)
        {
            if (item == null)
            {
                return false;
            }

            if (item.m_shared != null && !string.IsNullOrEmpty(item.m_shared.m_name))
            {
                if (ShopDisplayNames.Contains(item.m_shared.m_name))
                {
                    return true;
                }
            }

            return item.m_dropPrefab != null && ShopPrefabIds.Contains(item.m_dropPrefab.name);
        }

        public static bool TryResolveWeaponProfile(ItemDrop.ItemData? item, out WeaponStatProfile profile)
        {
            if (item == null)
            {
                profile = null!;
                return false;
            }

            if (item.m_shared != null && !string.IsNullOrEmpty(item.m_shared.m_name))
            {
                if (WeaponStatRegistry.TryGetByDisplayName(item.m_shared.m_name, out profile))
                {
                    return true;
                }

                if (string.Equals(item.m_shared.m_name, "Runic Arbalest", StringComparison.OrdinalIgnoreCase) &&
                    WeaponStatRegistry.TryGet(TttWeaponIds.Arbalest, out profile))
                {
                    return true;
                }
            }

            if (item.m_dropPrefab != null)
            {
                string rawName = item.m_dropPrefab.name;
                if (!string.IsNullOrEmpty(rawName))
                {
                    if (rawName.EndsWith("(Clone)", StringComparison.Ordinal))
                    {
                        rawName = rawName.Substring(0, rawName.Length - 7).Trim();
                    }

                    if (WeaponStatRegistry.TryGet(rawName, out profile))
                    {
                        return true;
                    }
                }
            }

            profile = null!;
            return false;
        }

        public static bool TryResolveWeaponByPrefabHash(int prefabHash, out WeaponStatProfile profile)
        {
            if (prefabHash == 0)
            {
                profile = null!;
                return false;
            }

            if (_profilesByPrefabHash == null)
            {
                var map = new Dictionary<int, WeaponStatProfile>();
                IReadOnlyList<WeaponStatProfile> all = WeaponStatRegistry.GetAll();
                for (int i = 0; i < all.Count; i++)
                {
                    WeaponStatProfile p = all[i];
                    if (!string.IsNullOrEmpty(p.PrefabId))
                    {
                        map[p.PrefabId.GetStableHashCode()] = p;
                    }
                }
                _profilesByPrefabHash = map;
            }

            return _profilesByPrefabHash.TryGetValue(prefabHash, out profile!);
        }

        public static bool IsFirstPersonRangedTttWeapon(ItemDrop.ItemData? item)
        {
            return TryResolveWeaponProfile(item, out WeaponStatProfile profile) &&
                   profile.FirstPersonConvergence;
        }

        public static void ApplyDynamicCrowbarShoveForce(ItemDrop.ItemData? weapon, RoundMutator activeMutators)
        {
            if (weapon?.m_shared?.m_secondaryAttack == null)
            {
                return;
            }

            float baseMult = WeaponStatRegistry.TryGet(TttWeaponIds.Crowbar, out WeaponStatProfile profile) &&
                             profile.SecondaryForceMultiplier > 0f
                ? profile.SecondaryForceMultiplier
                : 2.4f;
            float mutatorScale = CombatMath.ComputeCrowbarShoveForceMultiplier(activeMutators);
            weapon.m_shared.m_secondaryAttack.m_forceMultiplier = baseMult * mutatorScale;
        }

        public static bool IsItemMatch(ItemDrop.ItemData? item, string prefabId, string displayName)
        {
            if (item == null)
            {
                return false;
            }

            // Check managed shared name first to avoid C++ interop string allocation from m_dropPrefab.name.
            if (item.m_shared != null && !string.IsNullOrEmpty(item.m_shared.m_name))
            {
                if (string.Equals(item.m_shared.m_name, displayName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return item.m_dropPrefab != null &&
                   string.Equals(item.m_dropPrefab.name, prefabId, StringComparison.Ordinal);
        }

        public static ShopItemDef? FindShopItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return null;
            }

            for (int i = 0; i < ShopCatalog.Count; i++)
            {
                if (string.Equals(ShopCatalog[i].ItemId, itemId, StringComparison.Ordinal))
                {
                    return ShopCatalog[i];
                }
            }

            return null;
        }

        public static void RegisterAllWeaponsAndItems()
        {
            if (_hooksSubscribed)
            {
                return;
            }

            _hooksSubscribed = true;
            PrefabManager.OnVanillaPrefabsAvailable += OnVanillaPrefabsAvailable;
            ItemManager.OnItemsRegistered += ApplyArsenalStats;
            TttEffectiveConfig.OnEffectiveConfigChanged += HandleEffectiveConfigChanged;
            TttBalanceConfig.OnBalanceChanged += _ => RefreshArsenalStatsFromEffectiveConfig();

            if (ObjectDB.instance != null && ObjectDB.instance.m_items.Count > 0)
            {
                OnVanillaPrefabsAvailable();
            }
        }

        private static void HandleEffectiveConfigChanged(TttConfigSnapshotPacket _)
        {
            RefreshArsenalStatsFromEffectiveConfig();
        }

        public static void RefreshArsenalStatsFromEffectiveConfig()
        {
            ApplyArsenalStats();

            Player? local = Player.m_localPlayer;
            Inventory? inv = local?.GetInventory();
            if (inv == null)
            {
                return;
            }

            List<ItemDrop.ItemData> items = inv.GetAllItems();
            for (int i = 0; i < items.Count; i++)
            {
                ItemDrop.ItemData item = items[i];
                if (item?.m_shared != null && TryResolveWeaponProfile(item, out WeaponStatProfile profile))
                {
                    ApplyProfileToSharedData(profile, item.m_shared, prefab: null);
                }
            }
        }

        private static void OnVanillaPrefabsAvailable()
        {
            if (_itemsCreated)
            {
                return;
            }

            _itemsCreated = true;
            IReadOnlyList<WeaponStatProfile> profiles = WeaponStatRegistry.GetAll();
            for (int i = 0; i < profiles.Count; i++)
            {
                WeaponStatProfile profile = profiles[i];
                string sourcePrefab = ResolveBasePrefabName(profile.BasePrefab, profile.FallbackPrefab);
                if (string.IsNullOrEmpty(sourcePrefab))
                {
                    continue;
                }

                Sprite? customIcon = !GUIManager.IsHeadless()
                    ? TttIconAtlas.TryGetItemSprite(profile.PrefabId)
                    : null;

                ItemConfig cfg = new ItemConfig
                {
                    Name = profile.DisplayName,
                    Description = BuildEffectiveDescription(profile),
                    Enabled = false
                };

                if (customIcon != null)
                {
                    cfg.Icons = new[] { customIcon };
                }

                CustomItem customItem = new CustomItem(profile.PrefabId, sourcePrefab, cfg);
                ItemManager.Instance.AddItem(customItem);
            }
        }

        private static string ResolveBasePrefabName(string preferred, string fallback)
        {
            if (PrefabManager.Instance.GetPrefab(preferred) != null)
            {
                return preferred;
            }

            if (!string.IsNullOrEmpty(fallback) && PrefabManager.Instance.GetPrefab(fallback) != null)
            {
                return fallback;
            }

            return string.Empty;
        }

        private static string BuildEffectiveDescription(WeaponStatProfile profile)
        {
            TttConfigSnapshotPacket cfg = TttEffectiveConfig.Current;
            if (string.Equals(profile.PrefabId, TttShopItemIds.HealingStation, StringComparison.Ordinal))
            {
                float pool = Mathf.Max(10f, cfg.HealingStationPoolHp);
                float tick = Mathf.Max(1f, cfg.HealingStationTickHp);
                return $"Deployable {pool:0} HP shared healing pool (+{tick:0} HP/s on use).";
            }

            if (string.Equals(profile.PrefabId, TttShopItemIds.RunicC4, StringComparison.Ordinal))
            {
                float minF = Mathf.Max(10f, cfg.C4FuseMinSeconds);
                float maxF = Mathf.Max(minF, cfg.C4FuseMaxSeconds);
                return $"Timed explosive ({minF:0}-{maxF:0}s fuse) armed on placement; defusable via 1-of-4 wire cut.";
            }

            if (string.Equals(profile.PrefabId, TttShopItemIds.FrostCrossbow, StringComparison.Ordinal))
            {
                return "Detective cryo-bolt applying 60% frost slow for 4s on hit (15 pierce, 1.5s reload, 2 shots).";
            }

            float dmgMult = CombatMath.ComputeRandomSkillDamageFactor(cfg.WeaponDamageMultiplier);
            float hsMult = float.IsNaN(cfg.HeadshotMultiplier) || cfg.HeadshotMultiplier < 1f
                ? TttConstants.HeadshotMultiplier
                : Mathf.Clamp(cfg.HeadshotMultiplier, 1f, 3f);

            bool hasCustomScaling = Math.Abs(dmgMult - 1.0f) > 0.01f || Math.Abs(hsMult - 2.0f) > 0.01f;
            if (hasCustomScaling && !profile.ZeroAllDamage && profile.BaseTotalDamage > 1f)
            {
                float effBody = profile.BaseTotalDamage * dmgMult;
                if (profile.CanHeadshot)
                {
                    float effHs = effBody * hsMult;
                    return $"{profile.Description} [Live: {effBody:0} body / {effHs:0} HS]";
                }

                return $"{profile.Description} [Live: {effBody:0} dmg]";
            }

            return profile.Description;
        }

        private static void ApplyArsenalStats()
        {
            ObjectDB? db = ObjectDB.instance;
            if (db == null)
            {
                return;
            }

            IReadOnlyList<WeaponStatProfile> profiles = WeaponStatRegistry.GetAll();
            for (int i = 0; i < profiles.Count; i++)
            {
                WeaponStatProfile profile = profiles[i];
                GameObject? prefab = db.GetItemPrefab(profile.PrefabId);
                if (prefab == null)
                {
                    continue;
                }

                ItemDrop? drop = prefab.GetComponent<ItemDrop>();
                if (drop == null || drop.m_itemData == null || drop.m_itemData.m_shared == null)
                {
                    continue;
                }

                ApplyProfileToSharedData(profile, drop.m_itemData.m_shared, prefab);
            }
        }

        private static void ApplyProfileToSharedData(
            WeaponStatProfile profile,
            ItemDrop.ItemData.SharedData shared,
            GameObject? prefab)
        {
            shared.m_name = profile.DisplayName;
            shared.m_description = BuildEffectiveDescription(profile);
            shared.m_maxStackSize = Math.Max(1, profile.MaxStack);
            shared.m_teleportable = true;
            shared.m_useDurability = false;
            shared.m_attackForce = profile.AttackForce;
            shared.m_movementModifier = profile.MovementModifier;

            // Assign unique procedural icon strictly on ValheimTTT's dedicated Jotunn CustomItem TTT_* prefabs.
            if (!GUIManager.IsHeadless() &&
                profile.PrefabId.StartsWith("TTT_", StringComparison.Ordinal))
            {
                Sprite? customIcon = TttIconAtlas.TryGetItemSprite(profile.PrefabId);
                if (customIcon != null)
                {
                    shared.m_icons = new[] { customIcon };
                    shared.m_variants = 1;
                }
            }

            HitData.DamageTypes dmg = default;
            if (!profile.ZeroAllDamage)
            {
                dmg.m_blunt = profile.Blunt;
                dmg.m_slash = profile.Slash;
                dmg.m_pierce = profile.Pierce;
                dmg.m_fire = profile.Fire;
            }

            shared.m_damages = dmg;
            shared.m_damagesPerLevel = default;

            // Configure Direct LMB Projectile Throw (TTT_ThrowingKnives) BEFORE applying primary attack overrides.
            if (profile.DirectLmbProjectileThrow)
            {
                ConfigureThrowingKnivesLmbThrow(shared);
            }

            if (shared.m_attack != null)
            {
                if (profile.ReloadTimeOverride > 0f)
                {
                    shared.m_attack.m_reloadTime = profile.ReloadTimeOverride;
                }

                if (profile.ProjectileVel > 0f)
                {
                    shared.m_attack.m_projectileVel = profile.ProjectileVel;
                }

                if (profile.ProjectileAccuracy >= 0f)
                {
                    shared.m_attack.m_projectileAccuracy = profile.ProjectileAccuracy;
                }

                if (profile.ProjectileAccuracyMin >= 0f)
                {
                    shared.m_attack.m_projectileAccuracyMin = profile.ProjectileAccuracyMin;
                }

                if (profile.ProjectilesCount > 0 && shared.m_attack.m_attackType == Attack.AttackType.Projectile)
                {
                    shared.m_attack.m_projectiles = profile.ProjectilesCount;
                }

                if (profile.AttackStamina > 0f)
                {
                    shared.m_attack.m_attackStamina = profile.AttackStamina;
                }

                // Zero launch angle and align eye height on direct-fire bows & crossbows (keep lobbing arc on grenades).
                if (profile.FirstPersonConvergence &&
                    profile.Category != WeaponCategory.FloorGrenade &&
                    shared.m_attack.m_attackType == Attack.AttackType.Projectile)
                {
                    shared.m_attack.m_launchAngle = 0f;
                    shared.m_attack.m_attackHeight = 1.58f;
                    shared.m_attack.m_attackOffset = 0.0f;
                }

                if (string.Equals(profile.PrefabId, TttShopItemIds.SilencedBow, StringComparison.Ordinal) ||
                    profile.SilenceEffects)
                {
                    shared.m_attack.m_attackStartNoise = 0f;
                    shared.m_attack.m_attackHitNoise = 0f;
                }
            }

            if (shared.m_secondaryAttack != null)
            {
                if (profile.SecondaryDamageMultiplier > 0f)
                {
                    shared.m_secondaryAttack.m_damageMultiplier = profile.SecondaryDamageMultiplier;
                }

                if (profile.SecondaryForceMultiplier > 0f)
                {
                    shared.m_secondaryAttack.m_forceMultiplier = profile.SecondaryForceMultiplier;
                }
            }

            if (profile.SilenceEffects)
            {
                shared.m_startEffect = new EffectList();
                shared.m_triggerEffect = new EffectList();
                shared.m_trailStartEffect = new EffectList();
                shared.m_holdStartEffect = new EffectList();
            }

            if (profile.StripStatusAndGlow)
            {
                shared.m_attackStatusEffect = null;
                shared.m_attackStatusEffectChance = 0f;
                if (prefab != null)
                {
                    DisableGlowParticles(prefab);
                }
            }

            if (profile.HideEquippedMeshes && prefab != null)
            {
                HideAttachVisuals(prefab);
            }

            if (profile.ForceOneHandedGadget)
            {
                // Force Demister/Wishbone gadgets to OneHandedWeapon so they equip into hotbar slots 1-8
                // and return from player.GetCurrentWeapon(), and strip Wisplight traitor giveaway glow.
                shared.m_itemType = ItemDrop.ItemData.ItemType.OneHandedWeapon;
                shared.m_equipStatusEffect = null;
            }

            if (profile.ClearAmmoAndReload)
            {
                // Allow immediate LMB StartAttack invocation without bolts or reload animation.
                shared.m_ammoType = string.Empty;
                if (shared.m_attack != null)
                {
                    shared.m_attack.m_requiresReload = false;
                }
            }

            if (profile.SingleUseThrowable)
            {
                ConfigureSingleUseHarpoonProjectile(shared, profile);
            }

            if (string.Equals(profile.PrefabId, TttWeaponIds.SmokeBomb, StringComparison.Ordinal))
            {
                ConfigureSmokeBombProjectile(shared);
            }
            else if (string.Equals(profile.PrefabId, TttWeaponIds.FireBomb, StringComparison.Ordinal))
            {
                ConfigureFireBombProjectile(shared);
            }
            else if (string.Equals(profile.PrefabId, TttWeaponIds.Discombobulator, StringComparison.Ordinal))
            {
                ConfigureDiscombobulatorProjectile(shared);
            }
            else if (string.Equals(profile.PrefabId, TttShopItemIds.FrostCrossbow, StringComparison.Ordinal))
            {
                ConfigureFrostCrossbowProjectile(shared);
            }
            else if (string.Equals(profile.PrefabId, TttWeaponIds.RuneShard, StringComparison.Ordinal) && prefab != null)
            {
                ConfigureRuneShardVisuals(prefab);
            }
        }

        private static void DisableGlowParticles(GameObject prefab)
        {
            ParticleSystem[] particles = prefab.GetComponentsInChildren<ParticleSystem>(includeInactive: true);
            for (int i = 0; i < particles.Length; i++)
            {
                if (particles[i] != null)
                {
                    particles[i].gameObject.SetActive(false);
                }
            }

            Light[] lights = prefab.GetComponentsInChildren<Light>(includeInactive: true);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null)
                {
                    lights[i].enabled = false;
                }
            }
        }

        private static void HideAttachVisuals(GameObject prefab)
        {
            Transform? attach = prefab.transform.Find("attach");
            if (attach == null)
            {
                return;
            }

            Renderer[] renderers = attach.GetComponentsInChildren<Renderer>(includeInactive: true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    renderers[i].enabled = false;
                }
            }
        }

        private static void ConfigureThrowingKnivesLmbThrow(ItemDrop.ItemData.SharedData shared)
        {
            if (shared.m_secondaryAttack == null || shared.m_secondaryAttack.m_attackProjectile == null)
            {
                return;
            }

            if (_throwingKnifeProjectilePrefab == null)
            {
                _throwingKnifeProjectilePrefab = UnityEngine.Object.Instantiate(shared.m_secondaryAttack.m_attackProjectile);
                _throwingKnifeProjectilePrefab.name = "TTT_ThrowingKnives_Projectile";
                _throwingKnifeProjectilePrefab.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_throwingKnifeProjectilePrefab);

                Projectile? proj = _throwingKnifeProjectilePrefab.GetComponent<Projectile>();
                if (proj != null)
                {
                    proj.m_respawnItemOnHit = false;
                    proj.m_spawnItem = null;
                    proj.m_hitNoise = 0f;
                }
            }

            Attack lmbThrow = shared.m_secondaryAttack.Clone();
            lmbThrow.m_attackType = Attack.AttackType.Projectile;
            lmbThrow.m_consumeItem = true;
            lmbThrow.m_attackProjectile = _throwingKnifeProjectilePrefab;
            lmbThrow.m_damageMultiplier = 1.0f;
            shared.m_attack = lmbThrow;
        }

        private static void ConfigureSingleUseHarpoonProjectile(
            ItemDrop.ItemData.SharedData shared,
            WeaponStatProfile profile)
        {
            if (shared.m_secondaryAttack == null)
            {
                return;
            }

            if (profile.SecondaryDamageMultiplier > 0f)
            {
                shared.m_secondaryAttack.m_damageMultiplier = profile.SecondaryDamageMultiplier;
            }

            if (shared.m_secondaryAttack.m_attackProjectile == null)
            {
                return;
            }

            if (_harpoonProjectilePrefab == null)
            {
                _harpoonProjectilePrefab = UnityEngine.Object.Instantiate(shared.m_secondaryAttack.m_attackProjectile);
                _harpoonProjectilePrefab.name = "TTT_Harpoon_Projectile";
                _harpoonProjectilePrefab.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_harpoonProjectilePrefab);

                Projectile? proj = _harpoonProjectilePrefab.GetComponent<Projectile>();
                if (proj != null)
                {
                    proj.m_respawnItemOnHit = false;
                    proj.m_spawnItem = null;
                }
            }

            shared.m_secondaryAttack.m_attackProjectile = _harpoonProjectilePrefab;
        }

        private static void ConfigureFrostCrossbowProjectile(ItemDrop.ItemData.SharedData shared)
        {
            if (shared.m_attack == null || shared.m_attack.m_attackProjectile == null)
            {
                return;
            }

            if (_frostCrossbowProjectilePrefab == null)
            {
                _frostCrossbowProjectilePrefab = UnityEngine.Object.Instantiate(shared.m_attack.m_attackProjectile);
                _frostCrossbowProjectilePrefab.name = "TTT_FrostCrossbow_Projectile";
                _frostCrossbowProjectilePrefab.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_frostCrossbowProjectilePrefab);

                if (_frostCrossbowProjectilePrefab.GetComponent<TttFrostProjectileTag>() == null)
                {
                    _frostCrossbowProjectilePrefab.AddComponent<TttFrostProjectileTag>();
                }
            }

            shared.m_attack.m_attackProjectile = _frostCrossbowProjectilePrefab;
        }

        private static void ConfigureSmokeBombProjectile(ItemDrop.ItemData.SharedData shared)
        {
            if (shared.m_attack == null || shared.m_attack.m_attackProjectile == null)
            {
                return;
            }

            if (_smokeProjectilePrefab == null)
            {
                _smokeProjectilePrefab = UnityEngine.Object.Instantiate(shared.m_attack.m_attackProjectile);
                _smokeProjectilePrefab.name = "TTT_SmokeBomb_Projectile";
                _smokeProjectilePrefab.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_smokeProjectilePrefab);

                Projectile? proj = _smokeProjectilePrefab.GetComponent<Projectile>();
                if (proj != null)
                {
                    proj.m_damage = default;
                    proj.m_aoe = 0f;
                    proj.m_spawnOnHit = null;
                    proj.m_randomSpawnOnHit = null;
                    proj.m_statusEffect = string.Empty;
                    proj.m_hitEffects = new EffectList();
                }

                if (_smokeProjectilePrefab.GetComponent<TttSmokeProjectileTag>() == null)
                {
                    _smokeProjectilePrefab.AddComponent<TttSmokeProjectileTag>();
                }
            }

            shared.m_attack.m_attackProjectile = _smokeProjectilePrefab;
        }

        private static void ConfigureFireBombProjectile(ItemDrop.ItemData.SharedData shared)
        {
            if (shared.m_attack == null || shared.m_attack.m_attackProjectile == null)
            {
                return;
            }

            if (_fireBombProjectilePrefab == null)
            {
                _fireBombProjectilePrefab = UnityEngine.Object.Instantiate(shared.m_attack.m_attackProjectile);
                _fireBombProjectilePrefab.name = "TTT_FireBomb_Projectile";
                _fireBombProjectilePrefab.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_fireBombProjectilePrefab);

                Projectile? proj = _fireBombProjectilePrefab.GetComponent<Projectile>();
                if (proj != null)
                {
                    proj.m_damage = default;
                    proj.m_aoe = 0f;
                    proj.m_spawnOnHit = null;
                    proj.m_randomSpawnOnHit = null;
                    proj.m_statusEffect = string.Empty;
                }

                if (_fireBombProjectilePrefab.GetComponent<TttFireBombProjectileTag>() == null)
                {
                    _fireBombProjectilePrefab.AddComponent<TttFireBombProjectileTag>();
                }
            }

            shared.m_attack.m_attackProjectile = _fireBombProjectilePrefab;
        }

        private static void ConfigureDiscombobulatorProjectile(ItemDrop.ItemData.SharedData shared)
        {
            if (shared.m_attack == null || shared.m_attack.m_attackProjectile == null)
            {
                return;
            }

            if (_discombobulatorProjectilePrefab == null)
            {
                _discombobulatorProjectilePrefab = UnityEngine.Object.Instantiate(shared.m_attack.m_attackProjectile);
                _discombobulatorProjectilePrefab.name = "TTT_Discombobulator_Projectile";
                _discombobulatorProjectilePrefab.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_discombobulatorProjectilePrefab);

                Projectile? proj = _discombobulatorProjectilePrefab.GetComponent<Projectile>();
                if (proj != null)
                {
                    proj.m_damage = default;
                    proj.m_aoe = 0f;
                    proj.m_spawnOnHit = null;
                    proj.m_randomSpawnOnHit = null;
                    proj.m_statusEffect = string.Empty;
                    proj.m_hitEffects = new EffectList();
                }

                if (_discombobulatorProjectilePrefab.GetComponent<TttDiscombobulatorProjectileTag>() == null)
                {
                    _discombobulatorProjectilePrefab.AddComponent<TttDiscombobulatorProjectileTag>();
                }
            }

            shared.m_attack.m_attackProjectile = _discombobulatorProjectilePrefab;
        }

        private static void ConfigureRuneShardVisuals(GameObject prefab)
        {
            if (prefab.transform.Find("TTT_RuneShardGlow") != null)
            {
                return;
            }

            var glowGo = new GameObject("TTT_RuneShardGlow");
            glowGo.transform.SetParent(prefab.transform, worldPositionStays: false);
            glowGo.transform.localPosition = new Vector3(0f, 0.25f, 0f);

            var light = glowGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1.0f, 0.84f, 0.22f, 1f);
            light.range = 4.5f;
            light.intensity = 2.2f;

            var ps = glowGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.24f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.86f, 0.28f, 0.92f));
            main.maxParticles = 32;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 12f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.28f;

            ParticleSystemRenderer? renderer = glowGo.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                Material? mat = ResolveShardGlowMaterial();
                if (mat != null)
                {
                    renderer.sharedMaterial = mat;
                }
            }
        }

        private static Material? ResolveShardGlowMaterial()
        {
            if (_cachedShardGlowMaterial != null)
            {
                return _cachedShardGlowMaterial;
            }

            Shader? shader = Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default");
            if (shader != null)
            {
                _cachedShardGlowMaterial = new Material(shader);
                _cachedShardGlowMaterial.color = new Color(1.0f, 0.86f, 0.28f, 0.95f);
            }

            return _cachedShardGlowMaterial;
        }

        private static Material? ResolveShockwaveMaterial()
        {
            if (_cachedShockwaveMaterial != null)
            {
                return _cachedShockwaveMaterial;
            }

            Shader? shader = Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default");
            if (shader != null)
            {
                _cachedShockwaveMaterial = new Material(shader);
                _cachedShockwaveMaterial.color = new Color(0.55f, 0.88f, 1.0f, 0.85f);
            }

            return _cachedShockwaveMaterial;
        }

        public static void SpawnDiscombobulatorBurst(Vector3 position)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            var burstGo = new GameObject("TTT_DiscombobulatorBurst");
            burstGo.transform.position = position + Vector3.up * 0.25f;

            var light = burstGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.45f, 0.85f, 1.0f, 1f);
            light.range = 8.0f;
            light.intensity = 3.2f;

            var ps = burstGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.6f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(8.0f, 16.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.85f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.60f, 0.90f, 1.0f, 0.90f));
            main.maxParticles = 96;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 64) });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.4f;

            ParticleSystemRenderer? renderer = burstGo.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                Material? mat = ResolveShockwaveMaterial();
                if (mat != null)
                {
                    renderer.sharedMaterial = mat;
                }
            }

            ps.Play();
            ShopTransactionService.TttArsenalRuntime.PlayBoomAt(position);
            UnityEngine.Object.Destroy(burstGo, 1.2f);
        }

        public static void ApplyLocalDiscombobulatorImpulse(Vector3 blastPos)
        {
            SpawnDiscombobulatorBurst(blastPos);

            Player? local = Player.m_localPlayer;
            if (local == null || local.IsDead() || FirstPersonEnforcerPatches.IsSpectating)
            {
                return;
            }

            Vector3 playerCenter = local.transform.position + Vector3.up * 0.8f;
            Vector3 delta = playerCenter - blastPos;
            float dist = delta.magnitude;
            if (dist > DiscombobulatorRadiusMeters)
            {
                return;
            }

            Vector3 dir = dist > 0.05f ? (delta / dist) : Vector3.up;
            dir.y = Mathf.Max(dir.y, 0.35f);
            dir.Normalize();

            float falloff = Mathf.Clamp(1f - (dist / (DiscombobulatorRadiusMeters + 0.7f)), 0.35f, 1.0f);
            local.ApplyPushback(dir, DiscombobulatorForce * falloff);

            if (local.m_body != null && !local.m_body.isKinematic)
            {
                local.m_body.AddForce(dir * (14f * falloff), ForceMode.VelocityChange);
            }
        }

        private static Material? ResolveSmokeParticleMaterial()
        {
            if (_cachedSmokeMaterial != null)
            {
                return _cachedSmokeMaterial;
            }

            string[] vanillaCandidates = { "fx_smoke", "vfx_smoke", "vfx_fire_smoke", "fx_bonfire" };
            if (PrefabManager.Instance != null)
            {
                for (int i = 0; i < vanillaCandidates.Length; i++)
                {
                    GameObject? fx = PrefabManager.Instance.GetPrefab(vanillaCandidates[i]);
                    if (fx == null)
                    {
                        continue;
                    }

                    ParticleSystemRenderer? psr = fx.GetComponentInChildren<ParticleSystemRenderer>(includeInactive: true);
                    if (psr != null && psr.sharedMaterial != null)
                    {
                        _cachedSmokeMaterial = new Material(psr.sharedMaterial);
                        _cachedSmokeMaterial.color = new Color(0.58f, 0.60f, 0.64f, 0.88f);
                        return _cachedSmokeMaterial;
                    }
                }
            }

            Shader? shader = Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default");
            if (shader != null)
            {
                _cachedSmokeMaterial = new Material(shader);
                _cachedSmokeMaterial.color = new Color(0.58f, 0.60f, 0.64f, 0.88f);
            }

            return _cachedSmokeMaterial;
        }

        public static void SpawnSmokeCloud(Vector3 position)
        {
            var cloudGo = new GameObject(SmokeOccluderName);
            cloudGo.transform.position = position + Vector3.up * 0.5f;

            // 4.5m trigger occluder collider so ReticleHealthBracketPatches blocks nameplates through smoke.
            SphereCollider occluder = cloudGo.AddComponent<SphereCollider>();
            occluder.radius = 4.5f;
            occluder.isTrigger = true;

            var ps = cloudGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 14f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(5.5f, 7.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.7f);
            main.startSize = new ParticleSystem.MinMaxCurve(4.5f, 6.8f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.54f, 0.56f, 0.60f, 0.92f));
            main.maxParticles = 240;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 24f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 4.0f;

            ParticleSystemRenderer? renderer = cloudGo.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                Material? mat = ResolveSmokeParticleMaterial();
                if (mat != null)
                {
                    renderer.sharedMaterial = mat;
                }
            }

            ps.Play();
            ActiveSmokeClouds.Add(cloudGo);
            UnityEngine.Object.Destroy(cloudGo, 15.5f);
        }

        private static Material? ResolveFireParticleMaterial()
        {
            if (_cachedFireMaterial != null)
            {
                return _cachedFireMaterial;
            }

            Shader? shader = Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default");
            if (shader != null)
            {
                _cachedFireMaterial = new Material(shader);
                _cachedFireMaterial.color = new Color(1.0f, 0.45f, 0.1f, 0.9f);
            }

            return _cachedFireMaterial;
        }

        public static void SpawnFireHazardZone(Vector3 position, Character? owner)
        {
            var fireGo = new GameObject("TTT_FireBombHazard");
            fireGo.transform.position = position + Vector3.up * 0.25f;

            var hazard = fireGo.AddComponent<TttFireHazardBehaviour>();
            hazard.Initialize(owner, radius: 4.0f, damagePerSecond: 15f, durationSeconds: 7f);

            var light = fireGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1.0f, 0.45f, 0.10f, 1f);
            light.range = 7.5f;
            light.intensity = 2.4f;

            var ps = fireGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 7f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.0f, 0.42f, 0.08f, 0.92f));
            main.maxParticles = 160;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 30f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 3.5f;

            ParticleSystemRenderer? renderer = fireGo.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                Material? fireMat = ResolveFireParticleMaterial();
                if (fireMat != null)
                {
                    renderer.sharedMaterial = fireMat;
                }
            }

            ps.Play();
            ActiveFireZones.Add(fireGo);
            UnityEngine.Object.Destroy(fireGo, 7.5f);
        }

        public static void ClearAllSmokeClouds()
        {
            for (int i = 0; i < ActiveSmokeClouds.Count; i++)
            {
                if (ActiveSmokeClouds[i] != null)
                {
                    UnityEngine.Object.Destroy(ActiveSmokeClouds[i]);
                }
            }
            ActiveSmokeClouds.Clear();

            for (int i = 0; i < ActiveFireZones.Count; i++)
            {
                if (ActiveFireZones[i] != null)
                {
                    UnityEngine.Object.Destroy(ActiveFireZones[i]);
                }
            }
            ActiveFireZones.Clear();
        }

        public sealed class TttSmokeProjectileTag : MonoBehaviour
        {
        }

        public sealed class TttFireBombProjectileTag : MonoBehaviour
        {
        }

        public sealed class TttDiscombobulatorProjectileTag : MonoBehaviour
        {
        }

        public sealed class TttFrostProjectileTag : MonoBehaviour
        {
        }

        /// <summary>
        /// Cosmetic-only client flame lifetime tracker; authoritative fire damage,
        /// kill attribution, DNA, and RDM Karma are executed strictly server-side via FireBombDeploy.
        /// </summary>
        public sealed class TttFireHazardBehaviour : MonoBehaviour
        {
            private float _remaining = 7f;

            public void Initialize(Character? owner, float radius, float damagePerSecond, float durationSeconds)
            {
                _remaining = durationSeconds;
            }

            private void Update()
            {
                _remaining -= Time.deltaTime;
                if (_remaining <= 0f)
                {
                    Destroy(gameObject);
                }
            }
        }

        [HarmonyPatch(typeof(Projectile), nameof(Projectile.OnHit), new[] { typeof(Collider), typeof(Vector3), typeof(bool), typeof(Vector3) })]
        public static class ProjectileOnHitSmokePatch
        {
            private static void Postfix(Projectile __instance, Vector3 hitPoint)
            {
                if (__instance == null || !TttSessionGate.IsActiveOrHeadlessTest)
                {
                    return;
                }

                bool isSmoke = __instance.GetComponent<TttSmokeProjectileTag>() != null ||
                               IsItemMatch(__instance.m_weapon, TttWeaponIds.SmokeBomb, "Smoke Bomb");
                if (isSmoke)
                {
                    __instance.m_damage = default;
                    SpawnSmokeCloud(hitPoint);
                    return;
                }

                bool isDiscombobulator = __instance.GetComponent<TttDiscombobulatorProjectileTag>() != null ||
                                         IsItemMatch(__instance.m_weapon, TttWeaponIds.Discombobulator, "Discombobulator");
                if (isDiscombobulator)
                {
                    __instance.m_damage = default;
                    Vector3 blast = hitPoint;
                    if (__instance.m_owner != null && __instance.m_owner == Player.m_localPlayer)
                    {
                        if (ZNet.instance != null && ZRoutedRpc.instance != null)
                        {
                            UnicastRpcBus.SendDeployShopObject(
                                ShopTransactionService.DiscombobulatorBlastItemId,
                                blast.x,
                                blast.y,
                                blast.z);
                        }
                        else
                        {
                            ApplyLocalDiscombobulatorImpulse(blast);
                        }
                    }

                    return;
                }

                bool isFire = __instance.GetComponent<TttFireBombProjectileTag>() != null ||
                              IsItemMatch(__instance.m_weapon, TttWeaponIds.FireBomb, "Fire Bomb");
                if (isFire)
                {
                    Vector3 impact = hitPoint;
                    if (__instance.m_owner != null &&
                        __instance.m_owner == Player.m_localPlayer &&
                        ZNet.instance != null &&
                        ZRoutedRpc.instance != null)
                    {
                        UnicastRpcBus.SendFireBombDeploy(impact.x, impact.y, impact.z);
                    }

                    SpawnFireHazardZone(impact, __instance.m_owner);
                }
            }
        }
    }
}
