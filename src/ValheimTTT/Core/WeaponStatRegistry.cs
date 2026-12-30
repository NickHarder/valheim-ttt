using System;
using System.Collections.Generic;

namespace ValheimTTT.Core
{
    /// <summary>
    /// Authoritative pure-C# weapon & gadget specification used by both the runtime
    /// arsenal factory and server-side anti-cheat / unit tests without Unity dependencies.
    /// </summary>
    public sealed class WeaponStatProfile
    {
        public string PrefabId { get; set; } = string.Empty;
        public string BasePrefab { get; set; } = string.Empty;
        public string FallbackPrefab { get; set; } = "Club";
        public string DisplayName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public WeaponCategory Category { get; set; }

        public float Blunt { get; set; }
        public float Slash { get; set; }
        public float Pierce { get; set; }
        public float Fire { get; set; }
        public float AttackForce { get; set; } = 30f;

        public float ReloadTimeOverride { get; set; } = -1f;
        public float ProjectileVel { get; set; } = -1f;
        public float ProjectileAccuracy { get; set; } = -1f;
        public float ProjectileAccuracyMin { get; set; } = -1f;
        public int ProjectilesCount { get; set; } = 1;

        public float MovementModifier { get; set; }
        public float AttackStamina { get; set; } = -1f;
        public float SecondaryDamageMultiplier { get; set; } = -1f;
        public float SecondaryForceMultiplier { get; set; } = -1f;

        public int MaxStack { get; set; } = 1;
        public int FloorSpawnStackCount { get; set; } = 1;

        public bool FirstPersonConvergence { get; set; }
        public bool SilenceEffects { get; set; }
        public bool ZeroAllDamage { get; set; }
        public bool StripStatusAndGlow { get; set; }
        public bool SingleUseThrowable { get; set; }
        public bool ForceOneHandedGadget { get; set; }
        public bool ClearAmmoAndReload { get; set; }
        public bool HideEquippedMeshes { get; set; }
        public bool DirectLmbProjectileThrow { get; set; }

        public float ServerMaxRangeMeters { get; set; }
        public bool CanHeadshot { get; set; }
        public bool IsFloorWeapon { get; set; }
        public bool IsModeOnlyWeapon { get; set; }

        public float BaseTotalDamage => ZeroAllDamage ? 0f : (Blunt + Slash + Pierce + Fire);
    }

    /// <summary>
    /// Pure-C# registry of all ValheimTTT v3.0 floor weapons, shop weapons/gadgets, and mode-only items.
    /// </summary>
    public static class WeaponStatRegistry
    {
        private static readonly List<WeaponStatProfile> AllProfiles = new List<WeaponStatProfile>
        {
            // Default Starter Melee
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.Crowbar,
                BasePrefab = "AxeBronze",
                FallbackPrefab = "Club",
                DisplayName = "Viking Crowbar",
                Description = "Standard issue melee (18 blunt, +3% move) + heavy secondary shove (MMB, 8s CD).",
                Category = WeaponCategory.FloorMelee,
                Blunt = 18f,
                AttackForce = 90f,
                MovementModifier = 0.03f,
                SecondaryDamageMultiplier = 0.30f,
                SecondaryForceMultiplier = 2.4f,
                MaxStack = 1,
                FloorSpawnStackCount = 1,
                CanHeadshot = false,
                IsFloorWeapon = false
            },

            // Floor Primaries
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.Arbalest,
                BasePrefab = "CrossbowArbalest",
                FallbackPrefab = "BowHuntsman",
                DisplayName = "Marksman Arbalest",
                Description = "High-burst marksman crossbow (55 body / 110 lethal headshot, 200 m/s, 0 deg spread).",
                Category = WeaponCategory.FloorPrimary,
                Pierce = 55f,
                AttackForce = 35f,
                ProjectileVel = 200f,
                ProjectileAccuracy = 0f,
                ProjectileAccuracyMin = 0f,
                ProjectilesCount = 1,
                MovementModifier = -0.06f,
                FirstPersonConvergence = true,
                CanHeadshot = true,
                IsFloorWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.HuntsmanBow,
                BasePrefab = "BowHuntsman",
                FallbackPrefab = "Bow",
                DisplayName = "Huntsman Bow",
                Description = "Balanced mid-range bow (34 body / 68 headshot, 55 m/s).",
                Category = WeaponCategory.FloorPrimary,
                Pierce = 34f,
                AttackForce = 20f,
                ProjectileVel = 55f,
                ProjectilesCount = 1,
                MovementModifier = -0.03f,
                FirstPersonConvergence = true,
                CanHeadshot = true,
                IsFloorWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.DvergrRepeater,
                BasePrefab = "CrossbowArbalest",
                FallbackPrefab = "BowHuntsman",
                DisplayName = "Dvergr Repeater",
                Description = "Rapid close-quarters repeater (24 body / 48 headshot, 0.8s reload, 6.5 deg spread).",
                Category = WeaponCategory.FloorPrimary,
                Pierce = 24f,
                AttackForce = 18f,
                ReloadTimeOverride = 0.80f,
                ProjectileVel = 115f,
                ProjectileAccuracy = 6.5f,
                ProjectileAccuracyMin = 6.5f,
                ProjectilesCount = 1,
                MovementModifier = 0.0f,
                FirstPersonConvergence = true,
                CanHeadshot = true,
                IsFloorWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.Blunderbuss,
                BasePrefab = "CrossbowArbalest",
                FallbackPrefab = "BowHuntsman",
                DisplayName = "Dvergr Blunderbuss",
                Description = "Close-quarters scattergun firing 8 pellets (9 pierce each, 72 point-blank, 2.4s reload).",
                Category = WeaponCategory.FloorPrimary,
                Pierce = 9f,
                AttackForce = 45f,
                ReloadTimeOverride = 2.4f,
                ProjectileVel = 85f,
                ProjectileAccuracy = 10.0f,
                ProjectileAccuracyMin = 10.0f,
                ProjectilesCount = 8,
                MovementModifier = -0.08f,
                FirstPersonConvergence = true,
                CanHeadshot = true,
                IsFloorWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.Battleaxe,
                BasePrefab = "Battleaxe",
                FallbackPrefab = "AxeIron",
                DisplayName = "Huskarl Battleaxe",
                Description = "Heavy two-handed cleaver (62 slash, high knockback, -10% move speed).",
                Category = WeaponCategory.FloorPrimary,
                Slash = 62f,
                AttackForce = 70f,
                MovementModifier = -0.10f,
                CanHeadshot = false,
                IsFloorWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.SkirmishSpear,
                BasePrefab = "SpearCarapace",
                FallbackPrefab = "SpearFlint",
                DisplayName = "Skirmish Spear",
                Description = "Versatile melee/throw spear (28 melee / 48 throw / 96 headshot).",
                Category = WeaponCategory.FloorPrimary,
                Pierce = 28f,
                AttackForce = 40f,
                SecondaryDamageMultiplier = 48f / 28f,
                MovementModifier = -0.03f,
                FirstPersonConvergence = true,
                CanHeadshot = true,
                IsFloorWeapon = true
            },

            // Floor Secondary & Grenades
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.ThrowingKnives,
                BasePrefab = "SpearCarapace",
                FallbackPrefab = "SpearFlint",
                DisplayName = "Throwing Knives",
                Description = "Quiet LMB-thrown blades (36 body / 72 headshot, stack of 3, +5% move).",
                Category = WeaponCategory.FloorSecondary,
                Pierce = 36f,
                AttackForce = 15f,
                MovementModifier = 0.05f,
                MaxStack = 3,
                FloorSpawnStackCount = 3,
                FirstPersonConvergence = true,
                SilenceEffects = true,
                DirectLmbProjectileThrow = true,
                CanHeadshot = true,
                IsFloorWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.SmokeBomb,
                BasePrefab = "BombOoze",
                FallbackPrefab = "BombOoze",
                DisplayName = "Smoke Bomb",
                Description = "Thick line-of-sight smoke screen (14s, zero damage).",
                Category = WeaponCategory.FloorGrenade,
                ZeroAllDamage = true,
                MaxStack = 3,
                FloorSpawnStackCount = 1,
                FirstPersonConvergence = true,
                CanHeadshot = false,
                IsFloorWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.FireBomb,
                BasePrefab = "BombBile",
                FallbackPrefab = "BombOoze",
                DisplayName = "Fire Bomb",
                Description = "Area-denial incendiary hazard (15 HP/s for 7s).",
                Category = WeaponCategory.FloorGrenade,
                Fire = 15f,
                MaxStack = 2,
                FloorSpawnStackCount = 1,
                FirstPersonConvergence = true,
                CanHeadshot = false,
                IsFloorWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.Discombobulator,
                BasePrefab = "BombOoze",
                FallbackPrefab = "BombOoze",
                DisplayName = "Discombobulator",
                Description = "High-impulse knockback grenade (zero damage, 260 force blast).",
                Category = WeaponCategory.FloorGrenade,
                ZeroAllDamage = true,
                AttackForce = 260f,
                MaxStack = 2,
                FloorSpawnStackCount = 1,
                FirstPersonConvergence = true,
                CanHeadshot = false,
                IsFloorWeapon = true
            },

            // Shop Weapons
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.SilencedBow,
                BasePrefab = "BowDraugrFang",
                FallbackPrefab = "BowHuntsman",
                DisplayName = "Silenced Bow",
                Description = "Suppressed bow with muted report and no poison/glow (45 body / 90 headshot).",
                Category = WeaponCategory.ShopWeapon,
                Pierce = 45f,
                AttackForce = 18f,
                ProjectileVel = 65f,
                FirstPersonConvergence = true,
                SilenceEffects = true,
                StripStatusAndGlow = true,
                CanHeadshot = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.AssassinDagger,
                BasePrefab = "KnifeSkollAndHati",
                FallbackPrefab = "KnifeFlint",
                DisplayName = "Runic Assassin Dagger",
                Description = "Single-use silent instant-kill backstab from behind (25 frontal / 999 backstab).",
                Category = WeaponCategory.ShopWeapon,
                Pierce = 15f,
                Slash = 10f,
                AttackForce = 10f,
                MovementModifier = 0.05f,
                SilenceEffects = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.Harpoon,
                BasePrefab = "SpearCarapace",
                FallbackPrefab = "SpearFlint",
                DisplayName = "Kraken Abyssal Harpoon",
                Description = "Single-use 250-damage throwable heavy harpoon (MMB throw; 28 melee).",
                Category = WeaponCategory.ShopWeapon,
                Pierce = 28f,
                AttackForce = 75f,
                SecondaryDamageMultiplier = 250f / 28f,
                SingleUseThrowable = true,
                FirstPersonConvergence = true,
                ServerMaxRangeMeters = 38f,
                CanHeadshot = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.FrostCrossbow,
                BasePrefab = "CrossbowArbalest",
                FallbackPrefab = "BowHuntsman",
                DisplayName = "Frost Cryo-Taser",
                Description = "Detective cryo-bolt applying heavy frost slow on hit (15 pierce, 1.5s reload, 2 shots).",
                Category = WeaponCategory.ShopWeapon,
                Pierce = 15f,
                AttackForce = 20f,
                ReloadTimeOverride = 1.5f,
                ProjectileVel = 160f,
                FirstPersonConvergence = true,
                CanHeadshot = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.GoldenCrossbow,
                BasePrefab = "CrossbowArbalest",
                FallbackPrefab = "BowHuntsman",
                DisplayName = "Odin's Golden Judgment",
                Description = "Single-shot judgment crossbow: instant smite on a Traitor, fatal backfire on an Innocent.",
                Category = WeaponCategory.ShopWeapon,
                Pierce = 1f,
                AttackForce = 10f,
                FirstPersonConvergence = true,
                ServerMaxRangeMeters = 45f,
                CanHeadshot = true
            },

            // Shop Gadgets
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.RunicC4,
                BasePrefab = "Demister",
                FallbackPrefab = "Wishbone",
                DisplayName = "Runic C4",
                Description = "Timed 45s explosive armed on placement; defusable via 1-of-4 wire cut.",
                Category = WeaponCategory.ShopGadget,
                Blunt = 1f,
                ForceOneHandedGadget = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.FlareGun,
                BasePrefab = "CrossbowArbalest",
                FallbackPrefab = "Bow",
                DisplayName = "Muspelheim Flare Gun",
                Description = "Single-use corpse incinerator: aim at corpse (<=15m) and fire to erase evidence.",
                Category = WeaponCategory.ShopGadget,
                Fire = 5f,
                AttackForce = 5f,
                ClearAmmoAndReload = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.Decoy,
                BasePrefab = "Demister",
                FallbackPrefab = "Wishbone",
                DisplayName = "Loki Decoy Totem",
                Description = "Deployable rune totem redirecting Detective DNA & Radar pings.",
                Category = WeaponCategory.ShopGadget,
                Blunt = 1f,
                ForceOneHandedGadget = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.Teleporter,
                BasePrefab = "Wishbone",
                FallbackPrefab = "Club",
                DisplayName = "Bifrost Rune Teleporter",
                Description = "3-charge mark (RMB) and recall (LMB) rune stone (20s CD).",
                Category = WeaponCategory.ShopGadget,
                Blunt = 1f,
                ForceOneHandedGadget = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.MisfireCrossbow,
                BasePrefab = "CrossbowArbalest",
                FallbackPrefab = "BowHuntsman",
                DisplayName = "Cursed Loki Misfire Arbalest",
                Description = "Deploy a rigged fake Runic Arbalest floor trap that explodes when an Innocent fires it.",
                Category = WeaponCategory.ShopGadget,
                Blunt = 1f,
                ClearAmmoAndReload = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.CorpseMine,
                BasePrefab = "Demister",
                FallbackPrefab = "Wishbone",
                DisplayName = "Draugr Corpse Booby-Trap",
                Description = "Rig an unconfirmed corpse (<=4.5m) to detonate when someone searches it.",
                Category = WeaponCategory.ShopGadget,
                Blunt = 1f,
                ForceOneHandedGadget = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.DnaScanner,
                BasePrefab = "Wishbone",
                FallbackPrefab = "Wishbone",
                DisplayName = "Odin's Rune DNA Scanner",
                Description = "Samples killer DNA from corpses for 5s server tracking pings.",
                Category = WeaponCategory.ShopGadget,
                Blunt = 1f,
                ForceOneHandedGadget = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.HealingStation,
                BasePrefab = "Wishbone",
                FallbackPrefab = "Club",
                DisplayName = "Runic Healing Station",
                Description = "Deployable 200 HP shared healing pool (+10 HP/s on use).",
                Category = WeaponCategory.ShopGadget,
                Blunt = 1f,
                ForceOneHandedGadget = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.Binoculars,
                BasePrefab = "Wishbone",
                FallbackPrefab = "Club",
                DisplayName = "Watcher Binoculars",
                Description = "Long-range zoom (RMB) and remote corpse identification (26m LOS [E]).",
                Category = WeaponCategory.ShopGadget,
                Blunt = 1f,
                HideEquippedMeshes = true,
                ForceOneHandedGadget = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.EclipseBlackout,
                BasePrefab = "Demister",
                FallbackPrefab = "Wishbone",
                DisplayName = "Fenrir Eclipse Blackout",
                Description = "Plunges the sky arena into a 20s dark eclipse with thunderclaps (Traitor-only, 60s global cooldown).",
                Category = WeaponCategory.ShopGadget,
                ZeroAllDamage = true,
                ClearAmmoAndReload = true,
                ForceOneHandedGadget = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.WardStone,
                BasePrefab = "Hammer",
                FallbackPrefab = "Club",
                DisplayName = "Hugin's Ward Stone",
                Description = "Deployable detective ward stone that emits an alert ping when triggered.",
                Category = WeaponCategory.ShopGadget,
                ZeroAllDamage = true,
                ForceOneHandedGadget = true,
                ClearAmmoAndReload = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.PoisonedMead,
                BasePrefab = "Tankard",
                FallbackPrefab = "Club",
                DisplayName = "Loki's Venom-Laced Mead",
                Description = "Traitor gadget used to lace an arena banquet mead keg with delayed-onset venom.",
                Category = WeaponCategory.ShopGadget,
                ZeroAllDamage = true,
                ForceOneHandedGadget = true,
                ClearAmmoAndReload = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.OdinRavenHorn,
                BasePrefab = "TankardOdin",
                FallbackPrefab = "Tankard",
                DisplayName = "Odin's Raven Horn",
                Description = "Summons a scouting raven overhead for brief aerial reconnaissance.",
                Category = WeaponCategory.ShopGadget,
                ZeroAllDamage = true,
                ForceOneHandedGadget = true,
                ClearAmmoAndReload = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.PocketPortal,
                BasePrefab = "Wishbone",
                FallbackPrefab = "Club",
                DisplayName = "Bifrost Pocket Portal",
                Description = "2-Way Bifrost Pocket Portals: place Anchor A & Anchor B (25s or 4 transits).",
                Category = WeaponCategory.ShopGadget,
                ZeroAllDamage = true,
                ForceOneHandedGadget = true,
                ClearAmmoAndReload = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.TarFlask,
                BasePrefab = "BombOoze",
                FallbackPrefab = "Tankard",
                DisplayName = "Gjall Tar Flask",
                Description = "Gjall Tar Flask: creates 4.5m tar pool (55% slow) ignitable by fire into 18 DPS inferno.",
                Category = WeaponCategory.ShopGadget,
                ZeroAllDamage = true,
                ForceOneHandedGadget = true,
                ClearAmmoAndReload = true,
                CanHeadshot = false
            },
            new WeaponStatProfile
            {
                PrefabId = TttShopItemIds.FramingVial,
                BasePrefab = "Tankard",
                FallbackPrefab = "Wishbone",
                DisplayName = "Loki's Framing Vial",
                Description = "Loki's Framing Vial: sample a living player's DNA and plant it on an unconfirmed corpse.",
                Category = WeaponCategory.ShopGadget,
                ZeroAllDamage = true,
                ForceOneHandedGadget = true,
                ClearAmmoAndReload = true,
                CanHeadshot = false
            },

            // Mode-Only Weapons & Collectibles
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.DraugrClaws,
                BasePrefab = "KnifeSkollAndHati",
                FallbackPrefab = "KnifeFlint",
                DisplayName = "Draugr Claws",
                Description = "Fast Infected melee claws (35 slash, +25% move speed).",
                Category = WeaponCategory.ModeWeapon,
                Slash = 35f,
                AttackForce = 25f,
                MovementModifier = 0.25f,
                CanHeadshot = false,
                IsModeOnlyWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.MurderKnife,
                BasePrefab = "KnifeSkollAndHati",
                FallbackPrefab = "KnifeFlint",
                DisplayName = "Murderer's Blade",
                Description = "Silent lethal blade for Murder mode (999 pierce, +5% move speed).",
                Category = WeaponCategory.ModeWeapon,
                Pierce = 999f,
                AttackForce = 15f,
                MovementModifier = 0.05f,
                FirstPersonConvergence = true,
                SilenceEffects = true,
                CanHeadshot = false,
                IsModeOnlyWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.MurderCrossbow,
                BasePrefab = "CrossbowArbalest",
                FallbackPrefab = "BowHuntsman",
                DisplayName = "Vigilante Crossbow",
                Description = "One-shot lethal crossbow for Murder mode (250 pierce, 1.6s reload).",
                Category = WeaponCategory.ModeWeapon,
                Pierce = 250f,
                AttackForce = 35f,
                ReloadTimeOverride = 1.6f,
                FirstPersonConvergence = true,
                CanHeadshot = true,
                IsModeOnlyWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.InstagibCrossbow,
                BasePrefab = "CrossbowArbalest",
                FallbackPrefab = "BowHuntsman",
                DisplayName = "Valkyrie Instagib Crossbow",
                Description = "Fast-reloading lethal crossbow for Duel and Hunter modes (250 pierce, 1.1s reload).",
                Category = WeaponCategory.ModeWeapon,
                Pierce = 250f,
                AttackForce = 35f,
                ReloadTimeOverride = 1.1f,
                FirstPersonConvergence = true,
                CanHeadshot = true,
                IsModeOnlyWeapon = true
            },
            new WeaponStatProfile
            {
                PrefabId = TttWeaponIds.RuneShard,
                BasePrefab = "Wishbone",
                FallbackPrefab = "AmberPearl",
                DisplayName = "Rune Shard",
                Description = "Glowing clue shard for Murder mode (collect 5 to earn a Vigilante Crossbow).",
                Category = WeaponCategory.ModeWeapon,
                ZeroAllDamage = true,
                ForceOneHandedGadget = false,
                CanHeadshot = false,
                IsModeOnlyWeapon = true
            }
        };

        private static readonly object OverrideLock = new object();

        private static readonly Dictionary<string, WeaponStatProfile> ByPrefabId =
            new Dictionary<string, WeaponStatProfile>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, WeaponStatProfile> ByDisplayName =
            new Dictionary<string, WeaponStatProfile>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, WeaponStatProfile> DefaultSnapshots =
            new Dictionary<string, WeaponStatProfile>(StringComparer.OrdinalIgnoreCase);

        private static readonly List<WeaponStatProfile> DefaultProfilesList =
            new List<WeaponStatProfile>();

        static WeaponStatRegistry()
        {
            for (int i = 0; i < AllProfiles.Count; i++)
            {
                WeaponStatProfile p = AllProfiles[i];
                ByPrefabId[p.PrefabId] = p;
                if (!string.IsNullOrEmpty(p.DisplayName))
                {
                    ByDisplayName[p.DisplayName] = p;
                }

                WeaponStatProfile snapshot = CloneProfile(p);
                DefaultSnapshots[p.PrefabId] = snapshot;
                DefaultProfilesList.Add(snapshot);
            }
        }

        public static IReadOnlyList<WeaponStatProfile> GetAll() => AllProfiles;

        internal static IReadOnlyList<WeaponStatProfile> GetDefaultProfilesSnapshot() => DefaultProfilesList;

        public static bool TryGet(string? prefabId, out WeaponStatProfile profile)
        {
            if (string.IsNullOrWhiteSpace(prefabId))
            {
                profile = null!;
                return false;
            }

            return ByPrefabId.TryGetValue(prefabId!.Trim(), out profile!);
        }

        public static bool TryGetByDisplayName(string? name, out WeaponStatProfile profile)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                profile = null!;
                return false;
            }

            return ByDisplayName.TryGetValue(name!.Trim(), out profile!);
        }

        public static void ResetBalanceOverrides()
        {
            lock (OverrideLock)
            {
                ResetBalanceOverridesUnlocked();
            }
        }

        public static void ApplyBalanceOverrides(IReadOnlyDictionary<string, ValheimTTT.Config.WeaponBalanceOverride>? overrides)
        {
            lock (OverrideLock)
            {
                ResetBalanceOverridesUnlocked();

                if (overrides == null || overrides.Count == 0)
                {
                    return;
                }

                foreach (KeyValuePair<string, ValheimTTT.Config.WeaponBalanceOverride> kv in overrides)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null)
                    {
                        continue;
                    }

                    if (!TryResolveProfile(kv.Key, out WeaponStatProfile profile))
                    {
                        continue;
                    }

                    ValheimTTT.Config.WeaponBalanceOverride ov = kv.Value;

                    if (ov.Blunt.HasValue && IsFinite(ov.Blunt.Value))
                    {
                        profile.Blunt = ClampRange(ov.Blunt.Value, 0f, 2000f);
                    }

                    if (ov.Slash.HasValue && IsFinite(ov.Slash.Value))
                    {
                        profile.Slash = ClampRange(ov.Slash.Value, 0f, 2000f);
                    }

                    if (ov.Pierce.HasValue && IsFinite(ov.Pierce.Value))
                    {
                        profile.Pierce = ClampRange(ov.Pierce.Value, 0f, 2000f);
                    }

                    if (ov.Fire.HasValue && IsFinite(ov.Fire.Value))
                    {
                        profile.Fire = ClampRange(ov.Fire.Value, 0f, 2000f);
                    }

                    if (ov.ReloadTimeOverride.HasValue && IsFinite(ov.ReloadTimeOverride.Value))
                    {
                        profile.ReloadTimeOverride = ClampRange(ov.ReloadTimeOverride.Value, 0.05f, 30f);
                    }

                    if (ov.ProjectileVel.HasValue && IsFinite(ov.ProjectileVel.Value))
                    {
                        profile.ProjectileVel = ClampRange(ov.ProjectileVel.Value, 1f, 1000f);
                    }

                    if (ov.ProjectileAccuracy.HasValue && IsFinite(ov.ProjectileAccuracy.Value))
                    {
                        float acc = ClampRange(ov.ProjectileAccuracy.Value, 0f, 90f);
                        profile.ProjectileAccuracy = acc;
                        if (profile.ProjectileAccuracyMin >= 0f)
                        {
                            profile.ProjectileAccuracyMin = acc;
                        }
                    }

                    if (ov.MovementModifier.HasValue && IsFinite(ov.MovementModifier.Value))
                    {
                        profile.MovementModifier = ClampRange(ov.MovementModifier.Value, -0.75f, 1.0f);
                    }

                    if (ov.ServerMaxRangeMeters.HasValue && IsFinite(ov.ServerMaxRangeMeters.Value))
                    {
                        profile.ServerMaxRangeMeters = ClampRange(ov.ServerMaxRangeMeters.Value, 1f, 500f);
                    }

                    if (ov.ProjectilesCount.HasValue)
                    {
                        profile.ProjectilesCount = ClampInt(ov.ProjectilesCount.Value, 1, 32);
                    }

                    if (ov.MaxStack.HasValue)
                    {
                        profile.MaxStack = ClampInt(ov.MaxStack.Value, 1, 99);
                    }

                    if (ov.FloorSpawnStackCount.HasValue)
                    {
                        profile.FloorSpawnStackCount = ClampInt(ov.FloorSpawnStackCount.Value, 1, 99);
                    }
                }
            }
        }

        public static float ComputeMaxAllowedMeleeDamage(float weaponDamageMultiplier, TttGameMode mode, RoundMutator mutators)
        {
            float safeMult = ClampMultiplier(weaponDamageMultiplier, 0.25f, 3.0f, 1.0f);
            if (mode == TttGameMode.Murder)
            {
                // TTT_MurderKnife is an authoritative 999-pierce strike (expands if overridden).
                float murderBase = TryGet(TttWeaponIds.MurderKnife, out WeaponStatProfile mk) && !mk.ZeroAllDamage
                    ? mk.BaseTotalDamage
                    : 999f;
                return Math.Max(1020f, murderBase + 21f);
            }

            bool includeDraugrClaws = mode == TttGameMode.Infection ||
                                      (mutators & RoundMutator.DraugrValkyriePact) != 0;

            float maxLiveMeleeBase = 62f;
            for (int i = 0; i < AllProfiles.Count; i++)
            {
                WeaponStatProfile p = AllProfiles[i];
                if (p.ZeroAllDamage)
                {
                    continue;
                }

                if (p.IsModeOnlyWeapon)
                {
                    if (!(includeDraugrClaws && string.Equals(p.PrefabId, TttWeaponIds.DraugrClaws, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                }

                if (IsRangedOnlyProfile(p))
                {
                    continue;
                }

                float baseDmg = p.BaseTotalDamage;
                if (baseDmg > maxLiveMeleeBase)
                {
                    maxLiveMeleeBase = baseDmg;
                }
            }

            // Highest default standard melee is TTT_Battleaxe (62 slash) + 8f headroom => 70f * safeMult at baseline.
            return (maxLiveMeleeBase + 8f) * safeMult;
        }

        public static float ComputeMaxAllowedRangedDamage(
            float weaponDamageMultiplier,
            float headshotMultiplier,
            TttGameMode mode,
            RoundMutator mutators)
        {
            float safeDmg = ClampMultiplier(weaponDamageMultiplier, 0.25f, 3.0f, 1.0f);
            float safeHs = ClampMultiplier(headshotMultiplier, 1.0f, 3.0f, 2.0f);

            float maxStandardRangedBase = 55f;
            float maxModeCrossbowBase = 250f;

            for (int i = 0; i < AllProfiles.Count; i++)
            {
                WeaponStatProfile p = AllProfiles[i];
                if (p.ZeroAllDamage || !IsRangedCapable(p))
                {
                    continue;
                }

                if (string.Equals(p.PrefabId, TttShopItemIds.Harpoon, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                float hitBase = p.BaseTotalDamage * (p.SecondaryDamageMultiplier > 1f ? p.SecondaryDamageMultiplier : 1f);
                if (p.IsModeOnlyWeapon)
                {
                    if (hitBase > maxModeCrossbowBase)
                    {
                        maxModeCrossbowBase = hitBase;
                    }

                    continue;
                }

                if (hitBase > maxStandardRangedBase)
                {
                    maxStandardRangedBase = hitBase;
                }
            }

            if (mode == TttGameMode.Murder ||
                mode == TttGameMode.Duel ||
                mode == TttGameMode.Hunter ||
                (mutators & RoundMutator.GoldenCrossbowsOnly) != 0)
            {
                float modeBase = Math.Max(255f, Math.Max(maxStandardRangedBase, maxModeCrossbowBase + 5f));
                return Math.Max(265f, modeBase * safeDmg * safeHs);
            }

            // Highest default standard ranged projectile is TTT_Arbalest (55 pierce * safeDmg * safeHs) + 10f => 120f at 1x/2x.
            return (maxStandardRangedBase * safeDmg * safeHs) + 10f;
        }

        public static float ComputeMaxAllowedHarpoonDamage(float weaponDamageMultiplier, float headshotMultiplier)
        {
            float safeDmg = ClampMultiplier(weaponDamageMultiplier, 0.25f, 3.0f, 1.0f);
            float safeHs = ClampMultiplier(headshotMultiplier, 1.0f, 3.0f, 2.0f);

            float throwBase = 250f;
            if (TryGet(TttShopItemIds.Harpoon, out WeaponStatProfile harpoon) && !harpoon.ZeroAllDamage)
            {
                float computed = harpoon.BaseTotalDamage * Math.Max(1f, harpoon.SecondaryDamageMultiplier);
                if (IsFinite(computed) && computed > 0f)
                {
                    throwBase = computed;
                }
            }

            return Math.Max(520f, (throwBase * safeDmg * safeHs) + 25f);
        }

        public static float GetServerMaxRangeForWeapon(string? weaponNameOrId)
        {
            if (TryResolveProfile(weaponNameOrId, out WeaponStatProfile profile))
            {
                return profile.ServerMaxRangeMeters > 0f
                    ? profile.ServerMaxRangeMeters
                    : (IsRangedCapable(profile) ? 115f : 5.5f);
            }

            return IsRangedCapableWeapon(weaponNameOrId) ? 115f : 5.5f;
        }

        public static bool IsRangedCapableWeapon(string? weaponNameOrId)
        {
            if (string.IsNullOrWhiteSpace(weaponNameOrId))
            {
                return false;
            }

            if (TryResolveProfile(weaponNameOrId, out WeaponStatProfile profile))
            {
                return IsRangedCapable(profile);
            }

            string lower = weaponNameOrId!.Trim().ToLowerInvariant();
            return lower.Contains("bow") ||
                   lower.Contains("arbalest") ||
                   lower.Contains("harpoon") ||
                   lower.Contains("spear") ||
                   lower.Contains("throwing") ||
                   lower.Contains("bomb") ||
                   lower.Contains("grenade") ||
                   lower.Contains("flare") ||
                   lower.Contains("blunderbuss") ||
                   lower.Contains("repeater") ||
                   lower.Contains("bolt") ||
                   lower.Contains("arrow");
        }

        public static float ComputeMaxAllowedMeleeDistance(TttGameMode mode, RoundMutator mutators)
        {
            if ((mutators & RoundMutator.SpeedHaste) != 0 ||
                mode == TttGameMode.Infection ||
                mode == TttGameMode.Hunter)
            {
                return 5.75f;
            }

            return 5.0f;
        }

        private static bool TryResolveProfile(string? weaponNameOrId, out WeaponStatProfile profile)
        {
            if (string.IsNullOrWhiteSpace(weaponNameOrId))
            {
                profile = null!;
                return false;
            }

            string cleaned = weaponNameOrId!.Trim();
            if (cleaned.EndsWith("(Clone)", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(0, cleaned.Length - 7).Trim();
            }

            if (TryGet(cleaned, out profile))
            {
                return true;
            }

            if (TryGetByDisplayName(cleaned, out profile))
            {
                return true;
            }

            if (string.Equals(cleaned, "Runic Arbalest", StringComparison.OrdinalIgnoreCase) &&
                TryGet(TttWeaponIds.Arbalest, out profile))
            {
                return true;
            }

            profile = null!;
            return false;
        }

        private static bool IsRangedCapable(WeaponStatProfile profile)
        {
            if (profile.Category == WeaponCategory.FloorGrenade ||
                profile.DirectLmbProjectileThrow ||
                profile.SingleUseThrowable)
            {
                return true;
            }

            if (string.Equals(profile.PrefabId, TttShopItemIds.FlareGun, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (profile.Category == WeaponCategory.ShopGadget)
            {
                return false;
            }

            string basePrefab = profile.BasePrefab ?? string.Empty;
            return basePrefab.StartsWith("Bow", StringComparison.OrdinalIgnoreCase) ||
                   basePrefab.StartsWith("Crossbow", StringComparison.OrdinalIgnoreCase) ||
                   basePrefab.StartsWith("Spear", StringComparison.OrdinalIgnoreCase) ||
                   basePrefab.StartsWith("Bomb", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRangedOnlyProfile(WeaponStatProfile profile)
        {
            if (!IsRangedCapable(profile))
            {
                return false;
            }

            // Spears and Harpoon can also melee strike (LMB), so they are melee-capable as well as ranged-capable.
            string basePrefab = profile.BasePrefab ?? string.Empty;
            if (basePrefab.StartsWith("Spear", StringComparison.OrdinalIgnoreCase) && !profile.DirectLmbProjectileThrow)
            {
                return false;
            }

            return true;
        }

        private static void ResetBalanceOverridesUnlocked()
        {
            for (int i = 0; i < AllProfiles.Count; i++)
            {
                WeaponStatProfile p = AllProfiles[i];
                if (!DefaultSnapshots.TryGetValue(p.PrefabId, out WeaponStatProfile def))
                {
                    continue;
                }

                p.Blunt = def.Blunt;
                p.Slash = def.Slash;
                p.Pierce = def.Pierce;
                p.Fire = def.Fire;
                p.ReloadTimeOverride = def.ReloadTimeOverride;
                p.ProjectileVel = def.ProjectileVel;
                p.ProjectileAccuracy = def.ProjectileAccuracy;
                p.ProjectileAccuracyMin = def.ProjectileAccuracyMin;
                p.ProjectilesCount = def.ProjectilesCount;
                p.MovementModifier = def.MovementModifier;
                p.ServerMaxRangeMeters = def.ServerMaxRangeMeters;
                p.MaxStack = def.MaxStack;
                p.FloorSpawnStackCount = def.FloorSpawnStackCount;
            }
        }

        private static WeaponStatProfile CloneProfile(WeaponStatProfile src)
        {
            return new WeaponStatProfile
            {
                PrefabId = src.PrefabId,
                BasePrefab = src.BasePrefab,
                FallbackPrefab = src.FallbackPrefab,
                DisplayName = src.DisplayName,
                Description = src.Description,
                Category = src.Category,
                Blunt = src.Blunt,
                Slash = src.Slash,
                Pierce = src.Pierce,
                Fire = src.Fire,
                AttackForce = src.AttackForce,
                ReloadTimeOverride = src.ReloadTimeOverride,
                ProjectileVel = src.ProjectileVel,
                ProjectileAccuracy = src.ProjectileAccuracy,
                ProjectileAccuracyMin = src.ProjectileAccuracyMin,
                ProjectilesCount = src.ProjectilesCount,
                MovementModifier = src.MovementModifier,
                AttackStamina = src.AttackStamina,
                SecondaryDamageMultiplier = src.SecondaryDamageMultiplier,
                SecondaryForceMultiplier = src.SecondaryForceMultiplier,
                MaxStack = src.MaxStack,
                FloorSpawnStackCount = src.FloorSpawnStackCount,
                FirstPersonConvergence = src.FirstPersonConvergence,
                SilenceEffects = src.SilenceEffects,
                ZeroAllDamage = src.ZeroAllDamage,
                StripStatusAndGlow = src.StripStatusAndGlow,
                SingleUseThrowable = src.SingleUseThrowable,
                ForceOneHandedGadget = src.ForceOneHandedGadget,
                ClearAmmoAndReload = src.ClearAmmoAndReload,
                HideEquippedMeshes = src.HideEquippedMeshes,
                DirectLmbProjectileThrow = src.DirectLmbProjectileThrow,
                ServerMaxRangeMeters = src.ServerMaxRangeMeters,
                CanHeadshot = src.CanHeadshot,
                IsFloorWeapon = src.IsFloorWeapon,
                IsModeOnlyWeapon = src.IsModeOnlyWeapon
            };
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static float ClampRange(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static float ClampMultiplier(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
            {
                return fallback;
            }

            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
