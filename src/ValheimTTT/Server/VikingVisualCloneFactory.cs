using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;

namespace ValheimTTT.Server
{
    /// <summary>
    /// Zero-ZDO Valheim 1.0 skinned Viking visual clone builder for TTT bots using
    /// <see cref="VisEquipment"/> int-hash APIs and <see cref="Animator"/> with strict
    /// dependency-ordered component stripping and <c>ZNetView.m_forceDisableInit</c> protection.
    /// Uses the exact same deterministic bot outfit palette as <c>TttCorpsePrefab</c> so living
    /// bots seamlessly match their spawned <c>TTT_Corpse</c> ragdolls.
    /// </summary>
    public static class VikingVisualCloneFactory
    {
        public sealed class ClonedVikingVisual
        {
            public GameObject? Root { get; set; }
            public Animator? Animator { get; set; }
            public VisEquipment? VisEquipment { get; set; }
            public Transform? HeadBone { get; set; }
            public bool IsRealPlayerMesh { get; set; }
            public string CurrentRightWeapon { get; set; } = string.Empty;
            public float StrideCadenceScale { get; set; } = 1.0f;
            public float PhaseSeed01 { get; set; }
            public bool WasMoving { get; set; }

            internal HashSet<int>? ValidAnimatorParams;
            internal string ActiveLoopEmote = string.Empty;
            internal int CurrentWeaponStance;
            internal float CurrentStateF;
            internal int MeleeComboIndex;
        }

        public readonly struct BotAppearanceProfile
        {
            public readonly int ModelIndex;
            public readonly string ChestPrefab;
            public readonly string LegPrefab;
            public readonly string HelmetPrefab;
            public readonly string ShoulderPrefab;
            public readonly string BeardPrefab;
            public readonly string HairPrefab;
            public readonly float HairR;
            public readonly float HairG;
            public readonly float HairB;
            public readonly float SkinR;
            public readonly float SkinG;
            public readonly float SkinB;

            public BotAppearanceProfile(
                int modelIndex,
                string chestPrefab,
                string legPrefab,
                string helmetPrefab,
                string shoulderPrefab,
                string beardPrefab,
                string hairPrefab,
                float hairR,
                float hairG,
                float hairB,
                float skinR,
                float skinG,
                float skinB)
            {
                ModelIndex = modelIndex;
                ChestPrefab = chestPrefab;
                LegPrefab = legPrefab;
                HelmetPrefab = helmetPrefab;
                ShoulderPrefab = shoulderPrefab;
                BeardPrefab = beardPrefab;
                HairPrefab = hairPrefab;
                HairR = hairR;
                HairG = hairG;
                HairB = hairB;
                SkinR = skinR;
                SkinG = skinG;
                SkinB = skinB;
            }
        }

        private static class PureBotAppearanceCatalog
        {
            internal static readonly HashSet<string> FemaleNorseBotNames =
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "Freya",
                    "Astrid",
                    "Sigrid",
                    "Ingrid",
                    "Helga",
                    "Brynja",
                    "Yrsa",
                    "Signe"
                };

            // Exact palette shared with TttCorpsePrefab.SeedDeterministicBotCorpseAppearance for 1-to-1 corpse continuity.
            internal static readonly string[] BotChestPrefabs =
            {
                "ArmorLeatherChest",
                "ArmorTrollLeatherChest",
                "ArmorBronzeChest",
                "ArmorIronChest",
                "ArmorWolfChest"
            };

            internal static readonly string[] BotLegPrefabs =
            {
                "ArmorLeatherLegs",
                "ArmorTrollLeatherLegs",
                "ArmorBronzeLegs",
                "ArmorIronLegs",
                "ArmorWolfLegs"
            };

            internal static readonly string[] BotHelmetPrefabs =
            {
                "HelmetLeather",
                "HelmetBronze",
                "HelmetIron",
                "HelmetDrake",
                "HelmetPadded"
            };

            internal static readonly string[] BotCapePrefabs =
            {
                string.Empty,
                "CapeDeerHide",
                "CapeWolf",
                "CapeLinen"
            };

            internal static readonly string[] BotBeardPrefabs =
            {
                "Beard1",
                "Beard2",
                "Beard3",
                "Beard4",
                "Beard5",
                "Beard6"
            };

            internal static readonly string[] BotHairPrefabs =
            {
                "Hair1",
                "Hair2",
                "Hair3",
                "Hair4",
                "Hair5",
                "Hair6",
                "Hair7"
            };

            internal static readonly (float R, float G, float B)[] BotHairPalette =
            {
                (0.84f, 0.70f, 0.38f),
                (0.64f, 0.25f, 0.14f),
                (0.32f, 0.22f, 0.15f),
                (0.66f, 0.66f, 0.68f),
                (0.18f, 0.15f, 0.14f),
                (0.52f, 0.38f, 0.24f)
            };

            internal static readonly (float R, float G, float B)[] BotSkinPalette =
            {
                (0.94f, 0.80f, 0.70f),
                (0.89f, 0.74f, 0.63f),
                (0.84f, 0.68f, 0.56f),
                (0.96f, 0.84f, 0.76f)
            };
        }

        public static float ComputeDeterministicStrideCadenceScale(ulong botSteamId)
        {
            uint h = unchecked((uint)(botSteamId ^ (botSteamId >> 32)));
            h ^= h >> 16;
            h = unchecked(h * 0x7FEB352Du);
            h ^= h >> 15;
            float frac = (h & 0xFFFFu) / 65535.0f;
            return 0.94f + frac * 0.12f;
        }

        public static float ComputeDeterministicPhaseSeed01(ulong botSteamId)
        {
            ulong seed = botSteamId & 0xFFFF_FFFFUL;
            if (seed == 0UL)
            {
                seed = 1UL;
            }

            float raw = (float)((seed * 0.6180339) % 1.0);
            if (raw < 0f)
            {
                raw += 1f;
            }

            return raw;
        }

        public static bool IsFemaleNorseBotName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            string trimmed = name!.Trim();
            if (trimmed.StartsWith("Bot ", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(4).Trim();
            }

            return PureBotAppearanceCatalog.FemaleNorseBotNames.Contains(trimmed);
        }

        public static BotAppearanceProfile ResolveDeterministicBotAppearance(
            ulong botSteamId,
            string? botName = null,
            bool isDraugrThrall = false)
        {
            string resolvedName = !string.IsNullOrWhiteSpace(botName)
                ? botName!
                : TttBotManager.ResolveBotNameForSteamId(botSteamId);
            bool isFemale = !isDraugrThrall && IsFemaleNorseBotName(resolvedName);

            uint h = unchecked((uint)(botSteamId ^ (botSteamId >> 32)));
            string chest = PureBotAppearanceCatalog.BotChestPrefabs[(int)(h % (uint)PureBotAppearanceCatalog.BotChestPrefabs.Length)];
            string legs = PureBotAppearanceCatalog.BotLegPrefabs[(int)((h >> 3) % (uint)PureBotAppearanceCatalog.BotLegPrefabs.Length)];
            string helmet = PureBotAppearanceCatalog.BotHelmetPrefabs[(int)((h >> 6) % (uint)PureBotAppearanceCatalog.BotHelmetPrefabs.Length)];
            string beard = isFemale
                ? string.Empty
                : PureBotAppearanceCatalog.BotBeardPrefabs[(int)((h >> 9) % (uint)PureBotAppearanceCatalog.BotBeardPrefabs.Length)];
            string hair = PureBotAppearanceCatalog.BotHairPrefabs[(int)((h >> 12) % (uint)PureBotAppearanceCatalog.BotHairPrefabs.Length)];
            (float hairR, float hairG, float hairB) = PureBotAppearanceCatalog.BotHairPalette[(int)((h >> 15) % (uint)PureBotAppearanceCatalog.BotHairPalette.Length)];
            string shoulder = PureBotAppearanceCatalog.BotCapePrefabs[(int)((h >> 18) % (uint)PureBotAppearanceCatalog.BotCapePrefabs.Length)];
            (float skinR, float skinG, float skinB) = isDraugrThrall
                ? (0.32f, 0.56f, 0.34f)
                : PureBotAppearanceCatalog.BotSkinPalette[(int)((h >> 20) % (uint)PureBotAppearanceCatalog.BotSkinPalette.Length)];

            return new BotAppearanceProfile(
                modelIndex: isFemale ? 1 : 0,
                chestPrefab: chest,
                legPrefab: legs,
                helmetPrefab: helmet,
                shoulderPrefab: shoulder,
                beardPrefab: beard,
                hairPrefab: hair,
                hairR: hairR,
                hairG: hairG,
                hairB: hairB,
                skinR: skinR,
                skinG: skinG,
                skinB: skinB);
        }

        private static readonly int HashForwardSpeed = Animator.StringToHash("forward_speed");
        private static readonly int HashSidewaySpeed = Animator.StringToHash("sideway_speed");
        private static readonly int HashTurnSpeed = Animator.StringToHash("turn_speed");
        private static readonly int HashOnGround = Animator.StringToHash("onGround");
        private static readonly int HashStateI = Animator.StringToHash("statei");
        private static readonly int HashStateF = Animator.StringToHash("statef");
        private static readonly int HashSwingLongsword0 = Animator.StringToHash("swing_longsword0");
        private static readonly int HashSwingLongsword1 = Animator.StringToHash("swing_longsword1");
        private static readonly int HashSwingLongsword2 = Animator.StringToHash("swing_longsword2");
        private static readonly int HashKnifeStab0 = Animator.StringToHash("knife_stab0");
        private static readonly int HashDualKnives0 = Animator.StringToHash("dual_knives0");
        private static readonly int HashBattleaxeAttack0 = Animator.StringToHash("battleaxe_attack0");
        private static readonly int HashAtgeirAttack0 = Animator.StringToHash("atgeir_attack0");
        private static readonly int HashSwingSledge = Animator.StringToHash("swing_sledge");
        private static readonly int HashSpearPoke = Animator.StringToHash("spear_poke");
        private static readonly int HashStaffFireball = Animator.StringToHash("staff_fireball");
        private static readonly int HashThrowBomb = Animator.StringToHash("throw_bomb");
        private static readonly int HashCrossbowFire = Animator.StringToHash("crossbow_fire");
        private static readonly int HashBowFire = Animator.StringToHash("bow_fire");
        private static readonly int HashSwingHammer = Animator.StringToHash("swing_hammer");
        private static readonly int HashStagger = Animator.StringToHash("stagger");
        private static readonly int HashEmoteStop = Animator.StringToHash("emote_stop");
        private static readonly int HashEmoteWave = Animator.StringToHash("emote_wave");
        private static readonly int HashEmoteSit = Animator.StringToHash("emote_sit");
        private static readonly int HashEmoteChallenge = Animator.StringToHash("emote_challenge");
        private static readonly int HashEmoteCheer = Animator.StringToHash("emote_cheer");
        private static readonly int HashEmoteNonono = Animator.StringToHash("emote_nonono");
        private static readonly int HashEmoteThumbsup = Animator.StringToHash("emote_thumbsup");
        private static readonly int HashEmotePoint = Animator.StringToHash("emote_point");
        private static readonly int HashEmoteBlowkiss = Animator.StringToHash("emote_blowkiss");
        private static readonly int HashEmoteBow = Animator.StringToHash("emote_bow");
        private static readonly int HashEmoteCower = Animator.StringToHash("emote_cower");
        private static readonly int HashEmoteCry = Animator.StringToHash("emote_cry");
        private static readonly int HashEmoteDespair = Animator.StringToHash("emote_despair");
        private static readonly int HashEmoteFlex = Animator.StringToHash("emote_flex");
        private static readonly int HashEmoteComehere = Animator.StringToHash("emote_comehere");
        private static readonly int HashEmoteHeadbang = Animator.StringToHash("emote_headbang");
        private static readonly int HashEmoteKneel = Animator.StringToHash("emote_kneel");
        private static readonly int HashEmoteLaugh = Animator.StringToHash("emote_laugh");
        private static readonly int HashEmoteRoar = Animator.StringToHash("emote_roar");
        private static readonly int HashEmoteShrug = Animator.StringToHash("emote_shrug");
        private static readonly int HashEmoteDance = Animator.StringToHash("emote_dance");
        private static readonly int HashEmoteRelax = Animator.StringToHash("emote_relax");
        private static readonly int HashEmoteToast = Animator.StringToHash("emote_toast");
        private static readonly int HashEmoteRest = Animator.StringToHash("emote_rest");
        private static readonly int HashEmoteVibe = Animator.StringToHash("emote_vibe");
        private static readonly int HashEmoteLoveyou = Animator.StringToHash("emote_loveyou");

        private static readonly Dictionary<string, int> EmoteHashCache =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["emote_wave"] = HashEmoteWave,
                ["wave"] = HashEmoteWave,
                ["emote_sit"] = HashEmoteSit,
                ["sit"] = HashEmoteSit,
                ["emote_challenge"] = HashEmoteChallenge,
                ["challenge"] = HashEmoteChallenge,
                ["emote_cheer"] = HashEmoteCheer,
                ["cheer"] = HashEmoteCheer,
                ["emote_nonono"] = HashEmoteNonono,
                ["nonono"] = HashEmoteNonono,
                ["emote_thumbsup"] = HashEmoteThumbsup,
                ["thumbsup"] = HashEmoteThumbsup,
                ["emote_point"] = HashEmotePoint,
                ["point"] = HashEmotePoint,
                ["emote_blowkiss"] = HashEmoteBlowkiss,
                ["blowkiss"] = HashEmoteBlowkiss,
                ["emote_bow"] = HashEmoteBow,
                ["bow"] = HashEmoteBow,
                ["emote_cower"] = HashEmoteCower,
                ["cower"] = HashEmoteCower,
                ["emote_cry"] = HashEmoteCry,
                ["cry"] = HashEmoteCry,
                ["emote_despair"] = HashEmoteDespair,
                ["despair"] = HashEmoteDespair,
                ["emote_flex"] = HashEmoteFlex,
                ["flex"] = HashEmoteFlex,
                ["emote_comehere"] = HashEmoteComehere,
                ["comehere"] = HashEmoteComehere,
                ["emote_headbang"] = HashEmoteHeadbang,
                ["headbang"] = HashEmoteHeadbang,
                ["emote_kneel"] = HashEmoteKneel,
                ["kneel"] = HashEmoteKneel,
                ["emote_laugh"] = HashEmoteLaugh,
                ["laugh"] = HashEmoteLaugh,
                ["emote_roar"] = HashEmoteRoar,
                ["roar"] = HashEmoteRoar,
                ["emote_shrug"] = HashEmoteShrug,
                ["shrug"] = HashEmoteShrug,
                ["emote_dance"] = HashEmoteDance,
                ["dance"] = HashEmoteDance,
                ["emote_relax"] = HashEmoteRelax,
                ["relax"] = HashEmoteRelax,
                ["emote_toast"] = HashEmoteToast,
                ["toast"] = HashEmoteToast,
                ["emote_rest"] = HashEmoteRest,
                ["rest"] = HashEmoteRest,
                ["emote_vibe"] = HashEmoteVibe,
                ["vibe"] = HashEmoteVibe,
                ["emote_loveyou"] = HashEmoteLoveyou,
                ["loveyou"] = HashEmoteLoveyou
            };

        private static readonly List<Component> SharedComponents = new List<Component>(128);
        private static readonly List<Component> Stage1Gameplay = new List<Component>(24);
        private static readonly List<Component> Stage2Bridges = new List<Component>(24);
        private static readonly List<Component> Stage3NetView = new List<Component>(8);
        private static readonly List<Component> Stage4Physics = new List<Component>(32);

        private static GameObject? _stagingHolder;
        private static GameObject? _dummyNetViewHolder;
        private static ZNetView? _dummyZeroZdoNetView;

        /// <summary>
        /// Creates a zero-ZDO skinned Valheim 1.0 Viking visual clone for a TTT bot.
        /// Returns null in headless mode or when the Player prefab is unavailable so callers
        /// can gracefully fall back to the lightweight procedural Viking mesh.
        /// </summary>
        public static ClonedVikingVisual? CreateBotVisual(
            ulong botSteamId,
            string? rightWeaponPrefab,
            Transform? parent = null,
            bool isDraugrThrall = false,
            string? botName = null)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (ZNetScene.instance == null)
            {
                return null;
            }

            string basePrefabName = isDraugrThrall ? "Draugr" : "Player";
            GameObject? prefab = ZNetScene.instance.GetPrefab(basePrefabName);
            if (prefab == null && isDraugrThrall)
            {
                basePrefabName = "Player";
                prefab = ZNetScene.instance.GetPrefab("Player");
            }

            if (prefab == null)
            {
                return null;
            }

            GameObject? staging = EnsureStagingHolder();
            if (staging == null)
            {
                return null;
            }

            GameObject? clone = null;
            bool prevForceDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, staging.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevForceDisable;
            }

            if (clone == null)
            {
                return null;
            }

            try
            {
                bool isRealPlayerMesh = string.Equals(basePrefabName, "Player", StringComparison.Ordinal);
                clone.name = isDraugrThrall
                    ? $"TTT_VikingVisual_Draugr_{botSteamId:X}"
                    : $"TTT_VikingVisual_{botSteamId:X}";

                StripCloneInDependencyOrder(clone);
                Character.s_characters?.RemoveAll(c => c == null);

                string resolvedRightWeapon = ResolveVisualWeaponPrefab(rightWeaponPrefab);
                VisEquipment? visEq = clone.GetComponent<VisEquipment>() ?? clone.GetComponentInChildren<VisEquipment>(true);
                if (visEq != null)
                {
                    ZNetView? dummy = EnsureDummyZeroZdoNetView();
                    visEq.m_nViewOverride = dummy;
                    visEq.m_nview = dummy;
                    visEq.m_isPlayer = isRealPlayerMesh;

                    if (isRealPlayerMesh)
                    {
                        ApplyDeterministicBotOutfit(visEq, botSteamId, resolvedRightWeapon, isDraugrThrall, botName);
                    }
                    else
                    {
                        string safeDraugrRight = ResolveSafeVisItemName(resolvedRightWeapon, "MaceIron");
                        visEq.SetRightItem(HashOrZero(safeDraugrRight), 1);
                    }
                }

                Animator[] allAnimators = clone.GetComponentsInChildren<Animator>(true);
                Animator? animator = null;
                for (int i = 0; i < allAnimators.Length; i++)
                {
                    Animator? a = allAnimators[i];
                    if (a == null)
                    {
                        continue;
                    }

                    // CRITICAL: CharacterAnimEvent was stripped, so fireEvents MUST be false to prevent
                    // AnimationEvent 'OnFootStep' / 'Hit' log spam every stride.
                    a.fireEvents = false;
                    a.applyRootMotion = false;
                    a.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                    if (animator == null)
                    {
                        animator = a;
                    }
                }

                clone.transform.SetParent(null, false);
                clone.SetActive(true);

                if (visEq != null)
                {
                    visEq.UpdateVisuals();
                }

                if (parent != null)
                {
                    clone.transform.SetParent(parent, false);
                    clone.transform.localPosition = Vector3.zero;
                    clone.transform.localRotation = Quaternion.identity;
                    clone.transform.localScale = Vector3.one;
                }

                Transform? headBone = ResolveHeadBone(clone, animator);
                int initialStance = ResolveWeaponStance(resolvedRightWeapon);
                float strideScale = ComputeDeterministicStrideCadenceScale(botSteamId);
                float phaseSeed = ComputeDeterministicPhaseSeed01(botSteamId);

                var visual = new ClonedVikingVisual
                {
                    Root = clone,
                    Animator = animator,
                    VisEquipment = visEq,
                    HeadBone = headBone,
                    IsRealPlayerMesh = isRealPlayerMesh,
                    CurrentRightWeapon = resolvedRightWeapon,
                    StrideCadenceScale = strideScale,
                    PhaseSeed01 = phaseSeed,
                    WasMoving = false,
                    CurrentWeaponStance = initialStance,
                    CurrentStateF = initialStance
                };

                if (animator != null)
                {
                    HashSet<int> validParams = EnsureAnimatorParams(visual);
                    ApplyWeaponStanceImmediate(visual, validParams);
                    animator.speed = visual.StrideCadenceScale;
                    AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(0);
                    animator.Play(st.fullPathHash, 0, visual.PhaseSeed01);
                    animator.Update(0f);
                }

                return visual;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ValheimTTT] VikingVisualCloneFactory.CreateBotVisual failed for bot {botSteamId:X}; falling back to procedural avatar: {ex.Message}");
                if (clone != null)
                {
                    UnityEngine.Object.Destroy(clone);
                }

                Character.s_characters?.RemoveAll(c => c == null);
                return null;
            }
        }

        /// <summary>
        /// Resolves Valheim 1.0 upper-body Animator <c>statei</c>/<c>statef</c> weapon stance
        /// from a weapon prefab name (<c>0</c>=Unarmed, <c>1</c>=1H, <c>2</c>=2HClub, <c>3</c>=Bow,
        /// <c>7</c>=Atgeir, <c>10</c>=Crossbow, <c>11</c>=Knives, <c>12</c>=Staves).
        /// </summary>
        internal static int ResolveWeaponStance(string? prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName))
            {
                return 0;
            }

            string name = prefabName!;
            if (name.IndexOf("Crossbow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Arbalest", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Repeater", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 10;
            }

            if (name.IndexOf("Bow", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 3;
            }

            if (name.IndexOf("Knife", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Dagger", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 11;
            }

            if (name.IndexOf("Atgeir", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 7;
            }

            if (name.IndexOf("Battleaxe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Sledge", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 2;
            }

            if (name.IndexOf("Staff", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 12;
            }

            return 1;
        }

        public static void SetRightWeapon(ClonedVikingVisual? visual, string? rightWeaponPrefab)
        {
            if (visual == null || visual.Root == null || visual.VisEquipment == null || GUIManager.IsHeadless())
            {
                return;
            }

            string resolved = ResolveVisualWeaponPrefab(rightWeaponPrefab);
            if (string.Equals(visual.CurrentRightWeapon, resolved, StringComparison.Ordinal))
            {
                return;
            }

            string safeRight = ResolveSafeVisItemName(resolved);
            visual.CurrentRightWeapon = safeRight;
            visual.CurrentWeaponStance = ResolveWeaponStance(safeRight);
            visual.CurrentStateF = visual.CurrentWeaponStance;
            ZNetView? dummy = EnsureDummyZeroZdoNetView();
            visual.VisEquipment.m_nViewOverride = dummy;
            visual.VisEquipment.m_nview = dummy;
            visual.VisEquipment.SetRightItem(HashOrZero(safeRight), 1);
            visual.VisEquipment.UpdateVisuals();

            if (visual.Animator != null && visual.Animator.isActiveAndEnabled)
            {
                HashSet<int> validParams = EnsureAnimatorParams(visual);
                ApplyWeaponStanceImmediate(visual, validParams);
            }
        }

        public static void UpdateLocomotion(
            ClonedVikingVisual? visual,
            float forwardSpeed,
            float turnSpeed,
            bool isGrounded,
            bool isAttacking,
            bool isRangedAttack = false,
            bool isFlinching = false,
            string? emoteTrigger = null,
            float sidewaySpeed = 0f)
        {
            if (visual == null || visual.Root == null || visual.Animator == null || GUIManager.IsHeadless())
            {
                return;
            }

            Animator animator = visual.Animator;
            if (!animator.isActiveAndEnabled)
            {
                return;
            }

            if (animator.fireEvents)
            {
                animator.fireEvents = false;
            }

            float safeForward = float.IsNaN(forwardSpeed) || float.IsInfinity(forwardSpeed)
                ? 0f
                : Mathf.Clamp(forwardSpeed, -10f, 10f);
            float safeSideway = float.IsNaN(sidewaySpeed) || float.IsInfinity(sidewaySpeed)
                ? 0f
                : Mathf.Clamp(sidewaySpeed, -10f, 10f);
            float safeTurn = float.IsNaN(turnSpeed) || float.IsInfinity(turnSpeed)
                ? 0f
                : Mathf.Clamp(turnSpeed, -6f, 6f);

            HashSet<int> validParams = EnsureAnimatorParams(visual);

            if (validParams.Contains(HashForwardSpeed))
            {
                animator.SetFloat(HashForwardSpeed, safeForward);
            }

            if (validParams.Contains(HashSidewaySpeed))
            {
                animator.SetFloat(HashSidewaySpeed, safeSideway);
            }

            if (validParams.Contains(HashTurnSpeed))
            {
                animator.SetFloat(HashTurnSpeed, safeTurn);
            }

            if (validParams.Contains(HashOnGround))
            {
                animator.SetBool(HashOnGround, isGrounded);
            }

            if (validParams.Contains(HashStateI))
            {
                animator.SetInteger(HashStateI, visual.CurrentWeaponStance);
            }

            if (validParams.Contains(HashStateF))
            {
                float targetStateF = visual.CurrentWeaponStance;
                visual.CurrentStateF = Mathf.Lerp(visual.CurrentStateF, targetStateF, Mathf.Clamp01(Time.deltaTime * 10f));
                animator.SetFloat(HashStateF, visual.CurrentStateF);
            }

            bool isMoving = Mathf.Abs(safeForward) > 0.35f || Mathf.Abs(safeSideway) > 0.35f;
            float cadenceSpeed = visual.StrideCadenceScale > 0.1f ? visual.StrideCadenceScale : 1.0f;
            if (Mathf.Abs(animator.speed - cadenceSpeed) > 0.001f)
            {
                animator.speed = cadenceSpeed;
            }

            if (isMoving != visual.WasMoving)
            {
                visual.WasMoving = isMoving;
                float cycleOffset = (visual.PhaseSeed01 + Time.unscaledTime * 0.37f) % 1f;
                if (cycleOffset < 0f)
                {
                    cycleOffset += 1f;
                }

                AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(0);
                if (st.fullPathHash != 0)
                {
                    animator.Play(st.fullPathHash, 0, cycleOffset);
                }
            }

            if ((isMoving || isAttacking || isFlinching) && !string.IsNullOrEmpty(visual.ActiveLoopEmote))
            {
                ClearActiveLoopEmote(visual, validParams);
            }

            if (isAttacking)
            {
                int attackHash = ResolveAttackTriggerHash(visual, validParams, isRangedAttack);
                if (attackHash != 0 && validParams.Contains(attackHash))
                {
                    animator.SetTrigger(attackHash);
                }
            }

            if (isFlinching && validParams.Contains(HashStagger))
            {
                animator.SetTrigger(HashStagger);
            }

            if (!string.IsNullOrEmpty(emoteTrigger))
            {
                TriggerEmote(visual, validParams, emoteTrigger!);
            }
            else if (!string.IsNullOrEmpty(visual.ActiveLoopEmote))
            {
                ClearActiveLoopEmote(visual, validParams);
            }
        }

        private static void ApplyWeaponStanceImmediate(ClonedVikingVisual visual, HashSet<int> validParams)
        {
            if (visual.Animator == null)
            {
                return;
            }

            if (validParams.Contains(HashStateI))
            {
                visual.Animator.SetInteger(HashStateI, visual.CurrentWeaponStance);
            }

            if (validParams.Contains(HashStateF))
            {
                visual.Animator.SetFloat(HashStateF, visual.CurrentWeaponStance);
            }
        }

        private static int ResolveAttackTriggerHash(
            ClonedVikingVisual visual,
            HashSet<int> validParams,
            bool isRangedAttack)
        {
            string weapon = visual.CurrentRightWeapon ?? string.Empty;
            int stance = visual.CurrentWeaponStance;

            if (weapon.IndexOf("Bomb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                weapon.IndexOf("Flask", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (validParams.Contains(HashThrowBomb))
                {
                    return HashThrowBomb;
                }
            }

            if (weapon.IndexOf("Hammer", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (validParams.Contains(HashSwingHammer))
                {
                    return HashSwingHammer;
                }
            }

            if (stance == 10 || (isRangedAttack && weapon.IndexOf("Crossbow", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                if (validParams.Contains(HashCrossbowFire))
                {
                    return HashCrossbowFire;
                }

                if (validParams.Contains(HashBowFire))
                {
                    return HashBowFire;
                }
            }

            if (stance == 3 || isRangedAttack)
            {
                if (validParams.Contains(HashBowFire))
                {
                    return HashBowFire;
                }

                if (validParams.Contains(HashCrossbowFire))
                {
                    return HashCrossbowFire;
                }
            }

            if (stance == 11)
            {
                if (weapon.IndexOf("Skoll", StringComparison.OrdinalIgnoreCase) >= 0 && validParams.Contains(HashDualKnives0))
                {
                    return HashDualKnives0;
                }

                if (validParams.Contains(HashKnifeStab0))
                {
                    return HashKnifeStab0;
                }
            }

            if (stance == 7 && validParams.Contains(HashAtgeirAttack0))
            {
                return HashAtgeirAttack0;
            }

            if (stance == 2)
            {
                if (weapon.IndexOf("Sledge", StringComparison.OrdinalIgnoreCase) >= 0 && validParams.Contains(HashSwingSledge))
                {
                    return HashSwingSledge;
                }

                if (validParams.Contains(HashBattleaxeAttack0))
                {
                    return HashBattleaxeAttack0;
                }
            }

            if (stance == 12 && validParams.Contains(HashStaffFireball))
            {
                return HashStaffFireball;
            }

            if (weapon.IndexOf("Spear", StringComparison.OrdinalIgnoreCase) >= 0 && validParams.Contains(HashSpearPoke))
            {
                return HashSpearPoke;
            }

            int comboHash = visual.MeleeComboIndex switch
            {
                1 when validParams.Contains(HashSwingLongsword1) => HashSwingLongsword1,
                2 when validParams.Contains(HashSwingLongsword2) => HashSwingLongsword2,
                _ => HashSwingLongsword0
            };
            visual.MeleeComboIndex = (visual.MeleeComboIndex + 1) % 3;
            return comboHash;
        }

        /// <summary>
        /// Validates that a <see cref="VisEquipment"/> item prefab exists in <see cref="ObjectDB.instance"/>
        /// before hashing/attaching it, preventing Valheim 1.0 <c>"Missing attach item"</c> log spam on
        /// TTT bot avatars. Falls back to <paramref name="fallbackItemName"/> when valid in
        /// <see cref="ObjectDB"/>, or <see cref="string.Empty"/> otherwise.
        /// </summary>
        public static string ResolveSafeVisItemName(string? itemName, string fallbackItemName = "")
        {
            ObjectDB? odb = ObjectDB.instance;
            if (odb == null)
            {
                return string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(itemName))
            {
                string candidate = itemName!.Trim();
                if (odb.GetItemPrefab(candidate) != null)
                {
                    return candidate;
                }
            }

            if (!string.IsNullOrWhiteSpace(fallbackItemName))
            {
                string fallback = fallbackItemName!.Trim();
                if (odb.GetItemPrefab(fallback) != null)
                {
                    return fallback;
                }
            }

            return string.Empty;
        }

        internal static string ResolveSafeVisItemNameCore(
            string? itemName,
            string? fallbackItemName,
            Func<string, bool>? itemExistsInObjectDb)
        {
            if (itemExistsInObjectDb == null)
            {
                return string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(itemName))
            {
                string candidate = itemName!.Trim();
                if (itemExistsInObjectDb(candidate))
                {
                    return candidate;
                }
            }

            if (!string.IsNullOrWhiteSpace(fallbackItemName))
            {
                string fallback = fallbackItemName!.Trim();
                if (itemExistsInObjectDb(fallback))
                {
                    return fallback;
                }
            }

            return string.Empty;
        }

        private static void ApplyDeterministicBotOutfit(
            VisEquipment visEq,
            ulong botSteamId,
            string rightWeaponPrefab,
            bool isDraugrThrall,
            string? botName = null)
        {
            BotAppearanceProfile profile = ResolveDeterministicBotAppearance(botSteamId, botName, isDraugrThrall);
            string chest = ResolveSafeVisItemName(profile.ChestPrefab, "ArmorLeatherChest");
            string legs = ResolveSafeVisItemName(profile.LegPrefab, "ArmorLeatherLegs");
            string helmet = ResolveSafeVisItemName(profile.HelmetPrefab, "HelmetLeather");
            string shoulder = string.IsNullOrEmpty(profile.ShoulderPrefab)
                ? ResolveSafeVisItemName(string.Empty)
                : ResolveSafeVisItemName(profile.ShoulderPrefab);
            string beard = string.IsNullOrEmpty(profile.BeardPrefab)
                ? ResolveSafeVisItemName(string.Empty)
                : ResolveSafeVisItemName(profile.BeardPrefab, "Beard1");
            string hair = ResolveSafeVisItemName(profile.HairPrefab, "Hair1");
            string safeRight = ResolveSafeVisItemName(rightWeaponPrefab, "MaceIron");
            string safeLeft = ResolveSafeVisItemName(string.Empty);
            string safeUtility = ResolveSafeVisItemName(string.Empty);
            Vector3 hairColor = new Vector3(profile.HairR, profile.HairG, profile.HairB);
            Vector3 skinColor = new Vector3(profile.SkinR, profile.SkinG, profile.SkinB);

            ZNetView? dummy = EnsureDummyZeroZdoNetView();
            visEq.m_nViewOverride = dummy;
            visEq.m_nview = dummy;
            visEq.m_isPlayer = true;
            visEq.SetModel(profile.ModelIndex);
            visEq.SetSkinColor(skinColor);
            visEq.SetHairColor(hairColor);
            visEq.SetChestItem(HashOrZero(chest));
            visEq.SetLegItem(HashOrZero(legs));
            visEq.SetHelmetItem(HashOrZero(helmet));
            visEq.SetShoulderItem(HashOrZero(shoulder), 0, 1);
            visEq.SetBeardItem(HashOrZero(beard));
            visEq.SetHairItem(HashOrZero(hair));
            visEq.SetRightItem(HashOrZero(safeRight), 1);
            visEq.SetLeftItem(HashOrZero(safeLeft), 0, 1);
            visEq.SetUtilityItem(HashOrZero(safeUtility));
        }

        private static string ResolveVisualWeaponPrefab(string? weaponPrefab)
        {
            if (string.IsNullOrWhiteSpace(weaponPrefab))
            {
                return string.Empty;
            }

            string candidate = weaponPrefab!.Trim();
            string fallback = SelectVanillaWeaponFallback(candidate);
            return ResolveSafeVisItemName(candidate, fallback);
        }

        internal static string SelectVanillaWeaponFallback(string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return string.Empty;
            }

            if (candidate.IndexOf("Bow", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "BowHuntsman";
            }

            if (candidate.IndexOf("Arbalest", StringComparison.OrdinalIgnoreCase) >= 0 ||
                candidate.IndexOf("Crossbow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                candidate.IndexOf("Repeater", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "CrossbowArbalest";
            }

            if (candidate.IndexOf("Spear", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "SpearBronze";
            }

            if (candidate.IndexOf("Dagger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                candidate.IndexOf("Knife", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "KnifeCopper";
            }

            if (candidate.IndexOf("Battleaxe", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Battleaxe";
            }

            if (candidate.IndexOf("Axe", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "AxeBronze";
            }

            if (candidate.IndexOf("Sword", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "SwordIron";
            }

            if (candidate.IndexOf("Atgeir", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "AtgeirBronze";
            }

            if (candidate.IndexOf("Staff", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "StaffFireball";
            }

            if (candidate.IndexOf("Hammer", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Hammer";
            }

            return "MaceIron";
        }

        private static int HashOrZero(string? prefabName)
        {
            return string.IsNullOrEmpty(prefabName) ? 0 : prefabName!.GetStableHashCode();
        }

        private static void StripCloneInDependencyOrder(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            try
            {
                SharedComponents.Clear();
                Stage1Gameplay.Clear();
                Stage2Bridges.Clear();
                Stage3NetView.Clear();
                Stage4Physics.Clear();

                root.GetComponentsInChildren(true, SharedComponents);
                for (int i = 0; i < SharedComponents.Count; i++)
                {
                    Component comp = SharedComponents[i];
                    if (comp == null)
                    {
                        continue;
                    }

                    if (comp is Player ||
                        comp is PlayerController ||
                        comp is Humanoid ||
                        comp is MonsterAI ||
                        comp is BaseAI ||
                        comp is Character ||
                        comp is Skills ||
                        comp is Ragdoll)
                    {
                        Stage1Gameplay.Add(comp);
                    }
                    else if (comp is CharacterAnimEvent ||
                             comp is FootStep ||
                             comp is Talker ||
                             comp is ZSyncTransform ||
                             comp is ZSyncAnimation ||
                             comp is ImpactEffect ||
                             comp is Floating ||
                             comp is EffectArea ||
                             comp is RandomMaterialValues ||
                             comp is ZSFX ||
                             comp is AudioSource)
                    {
                        Stage2Bridges.Add(comp);
                    }
                    else if (comp is ZNetView)
                    {
                        Stage3NetView.Add(comp);
                    }
                    else if (comp is Joint || comp is Collider || comp is Rigidbody)
                    {
                        Stage4Physics.Add(comp);
                    }
                }

                DestroyComponentsImmediate(Stage1Gameplay);
                DestroyComponentsImmediate(Stage2Bridges);
                DestroyComponentsImmediate(Stage3NetView);

                for (int i = 0; i < Stage4Physics.Count; i++)
                {
                    if (Stage4Physics[i] is Joint && Stage4Physics[i] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(Stage4Physics[i], false);
                    }
                }

                for (int i = 0; i < Stage4Physics.Count; i++)
                {
                    if (Stage4Physics[i] is Collider && Stage4Physics[i] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(Stage4Physics[i], false);
                    }
                }

                for (int i = 0; i < Stage4Physics.Count; i++)
                {
                    if (Stage4Physics[i] is Rigidbody && Stage4Physics[i] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(Stage4Physics[i], false);
                    }
                }
            }
            finally
            {
                SharedComponents.Clear();
                Stage1Gameplay.Clear();
                Stage2Bridges.Clear();
                Stage3NetView.Clear();
                Stage4Physics.Clear();
            }
        }

        private static void DestroyComponentsImmediate(List<Component> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                Component comp = list[i];
                if (comp != null)
                {
                    UnityEngine.Object.DestroyImmediate(comp, false);
                }
            }
        }

        private static Transform? ResolveHeadBone(GameObject clone, Animator? animator)
        {
            if (animator != null)
            {
                try
                {
                    Transform bone = animator.GetBoneTransform(HumanBodyBones.Head);
                    if (bone != null)
                    {
                        return bone;
                    }
                }
                catch
                {
                    // Fall through to hierarchy lookup.
                }
            }

            Transform? found = clone.transform.Find("Visual/Armature/Hips/Spine/Spine1/Spine2/Neck/Head");
            return found != null ? found : clone.transform;
        }

        private static HashSet<int> EnsureAnimatorParams(ClonedVikingVisual rig)
        {
            if (rig.ValidAnimatorParams != null)
            {
                return rig.ValidAnimatorParams;
            }

            var set = new HashSet<int>();
            if (rig.Animator != null)
            {
                AnimatorControllerParameter[] parameters = rig.Animator.parameters;
                if (parameters != null)
                {
                    for (int i = 0; i < parameters.Length; i++)
                    {
                        set.Add(parameters[i].nameHash);
                    }
                }
            }

            rig.ValidAnimatorParams = set;
            return set;
        }

        private static void TriggerEmote(ClonedVikingVisual rig, HashSet<int> validParams, string emoteTrigger)
        {
            if (rig.Animator == null || string.IsNullOrWhiteSpace(emoteTrigger))
            {
                return;
            }

            string normalized = emoteTrigger.Trim();
            if (!EmoteHashCache.TryGetValue(normalized, out int hash))
            {
                string prefixed = normalized.StartsWith("emote_", StringComparison.OrdinalIgnoreCase)
                    ? normalized.ToLowerInvariant()
                    : "emote_" + normalized.ToLowerInvariant();
                hash = Animator.StringToHash(prefixed);
                EmoteHashCache[normalized] = hash;
                EmoteHashCache[prefixed] = hash;
            }

            if (!validParams.Contains(hash))
            {
                return;
            }

            if (hash == HashEmoteSit)
            {
                if (!string.Equals(rig.ActiveLoopEmote, "emote_sit", StringComparison.Ordinal))
                {
                    rig.Animator.SetBool(HashEmoteSit, true);
                    rig.ActiveLoopEmote = "emote_sit";
                }

                return;
            }

            if (!string.IsNullOrEmpty(rig.ActiveLoopEmote))
            {
                ClearActiveLoopEmote(rig, validParams);
            }

            rig.Animator.SetTrigger(hash);
        }

        private static void ClearActiveLoopEmote(ClonedVikingVisual rig, HashSet<int> validParams)
        {
            if (rig.Animator == null || string.IsNullOrEmpty(rig.ActiveLoopEmote))
            {
                return;
            }

            if (EmoteHashCache.TryGetValue(rig.ActiveLoopEmote, out int loopHash) && validParams.Contains(loopHash))
            {
                rig.Animator.SetBool(loopHash, false);
            }

            if (validParams.Contains(HashEmoteStop))
            {
                rig.Animator.SetTrigger(HashEmoteStop);
            }

            rig.ActiveLoopEmote = string.Empty;
        }

        private static GameObject? EnsureStagingHolder()
        {
            if (_stagingHolder == null)
            {
                _stagingHolder = new GameObject("TTT_VikingCloneStaging");
                _stagingHolder.SetActive(false);
                _stagingHolder.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_stagingHolder);
            }

            return _stagingHolder;
        }

        private static ZNetView? EnsureDummyZeroZdoNetView()
        {
            if (_dummyNetViewHolder == null)
            {
                _dummyNetViewHolder = new GameObject("TTT_ZeroZdoNetViewHolder");
                _dummyNetViewHolder.SetActive(false);
                _dummyNetViewHolder.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_dummyNetViewHolder);
                _dummyZeroZdoNetView = null;
            }

            if (_dummyZeroZdoNetView == null)
            {
                bool prevForceDisable = ZNetView.m_forceDisableInit;
                ZNetView.m_forceDisableInit = true;
                try
                {
                    _dummyZeroZdoNetView = _dummyNetViewHolder.GetComponent<ZNetView>() ?? _dummyNetViewHolder.AddComponent<ZNetView>();
                }
                finally
                {
                    ZNetView.m_forceDisableInit = prevForceDisable;
                }
            }

            return _dummyZeroZdoNetView;
        }
    }
}
