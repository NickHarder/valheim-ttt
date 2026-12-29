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

            internal HashSet<int>? ValidAnimatorParams;
            internal string ActiveLoopEmote = string.Empty;
        }

        // Exact palette shared with TttCorpsePrefab.SeedDeterministicBotCorpseAppearance for 1-to-1 corpse continuity.
        private static readonly string[] BotChestPrefabs =
        {
            "ArmorLeatherChest",
            "ArmorTrollLeatherChest",
            "ArmorBronzeChest",
            "ArmorIronChest",
            "ArmorWolfChest"
        };

        private static readonly string[] BotLegPrefabs =
        {
            "ArmorLeatherLegs",
            "ArmorTrollLeatherLegs",
            "ArmorBronzeLegs",
            "ArmorIronLegs",
            "ArmorWolfLegs"
        };

        private static readonly string[] BotHelmetPrefabs =
        {
            "HelmetLeather",
            "HelmetBronze",
            "HelmetIron",
            "HelmetDrake",
            "HelmetPadded"
        };

        private static readonly string[] BotBeardPrefabs =
        {
            "Beard1",
            "Beard2",
            "Beard3",
            "Beard4",
            "Beard5",
            "Beard6"
        };

        private static readonly string[] BotHairPrefabs =
        {
            "Hair1",
            "Hair2",
            "Hair3",
            "Hair4",
            "Hair5"
        };

        private static readonly Vector3[] BotHairColors =
        {
            new Vector3(0.82f, 0.68f, 0.38f),
            new Vector3(0.62f, 0.25f, 0.14f),
            new Vector3(0.32f, 0.22f, 0.15f),
            new Vector3(0.66f, 0.66f, 0.68f)
        };

        private static readonly int HashForwardSpeed = Animator.StringToHash("forward_speed");
        private static readonly int HashSidewaySpeed = Animator.StringToHash("sideway_speed");
        private static readonly int HashTurnSpeed = Animator.StringToHash("turn_speed");
        private static readonly int HashOnGround = Animator.StringToHash("onground");
        private static readonly int HashSwingLongsword = Animator.StringToHash("swing_longsword");
        private static readonly int HashBowFire = Animator.StringToHash("bow_fire");
        private static readonly int HashStagger = Animator.StringToHash("stagger");
        private static readonly int HashEmoteStop = Animator.StringToHash("emote_stop");
        private static readonly int HashEmoteWave = Animator.StringToHash("emote_wave");
        private static readonly int HashEmotePoint = Animator.StringToHash("emote_point");
        private static readonly int HashEmoteCheer = Animator.StringToHash("emote_cheer");
        private static readonly int HashEmoteSit = Animator.StringToHash("emote_sit");

        private static readonly Dictionary<string, int> EmoteHashCache =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["emote_wave"] = HashEmoteWave,
                ["wave"] = HashEmoteWave,
                ["emote_point"] = HashEmotePoint,
                ["point"] = HashEmotePoint,
                ["emote_cheer"] = HashEmoteCheer,
                ["cheer"] = HashEmoteCheer,
                ["emote_sit"] = HashEmoteSit,
                ["sit"] = HashEmoteSit
            };

        private static readonly List<Component> SharedComponents = new List<Component>(128);
        private static readonly List<Component> Stage1Gameplay = new List<Component>(24);
        private static readonly List<Component> Stage2Bridges = new List<Component>(24);
        private static readonly List<Component> Stage3NetView = new List<Component>(8);
        private static readonly List<Component> Stage4Physics = new List<Component>(32);

        private static GameObject? _stagingHolder;

        /// <summary>
        /// Creates a zero-ZDO skinned Valheim 1.0 Viking visual clone for a TTT bot.
        /// Returns null in headless mode or when the Player prefab is unavailable so callers
        /// can gracefully fall back to the lightweight procedural Viking mesh.
        /// </summary>
        public static ClonedVikingVisual? CreateBotVisual(
            ulong botSteamId,
            string? rightWeaponPrefab,
            Transform? parent = null,
            bool isDraugrThrall = false)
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

            bool isRealPlayerMesh = string.Equals(basePrefabName, "Player", StringComparison.Ordinal);
            clone.name = isDraugrThrall
                ? $"TTT_VikingVisual_Draugr_{botSteamId:X}"
                : $"TTT_VikingVisual_{botSteamId:X}";

            StripCloneInDependencyOrder(clone);

            string resolvedRightWeapon = ResolveVisualWeaponPrefab(rightWeaponPrefab);
            VisEquipment? visEq = clone.GetComponent<VisEquipment>() ?? clone.GetComponentInChildren<VisEquipment>(true);
            if (visEq != null)
            {
                visEq.m_nview = null;
                visEq.m_isPlayer = isRealPlayerMesh;

                if (isRealPlayerMesh)
                {
                    ApplyDeterministicBotOutfit(visEq, botSteamId, resolvedRightWeapon, isDraugrThrall);
                }
                else
                {
                    visEq.SetRightItem(HashOrZero(resolvedRightWeapon), 1);
                }
            }

            Animator? animator = clone.GetComponentInChildren<Animator>(true);
            if (animator != null)
            {
                // CRITICAL: CharacterAnimEvent was stripped, so fireEvents MUST be false to prevent
                // AnimationEvent 'OnFootStep' / 'Hit' log spam every stride.
                animator.fireEvents = false;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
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

            var visual = new ClonedVikingVisual
            {
                Root = clone,
                Animator = animator,
                VisEquipment = visEq,
                HeadBone = headBone,
                IsRealPlayerMesh = isRealPlayerMesh,
                CurrentRightWeapon = resolvedRightWeapon
            };

            if (animator != null)
            {
                EnsureAnimatorParams(visual);
            }

            return visual;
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

            visual.CurrentRightWeapon = resolved;
            visual.VisEquipment.m_nview = null;
            visual.VisEquipment.SetRightItem(HashOrZero(resolved), 1);
            visual.VisEquipment.UpdateVisuals();
        }

        public static void UpdateLocomotion(
            ClonedVikingVisual? visual,
            float forwardSpeed,
            float turnSpeed,
            bool isGrounded,
            bool isAttacking,
            bool isRangedAttack = false,
            bool isFlinching = false,
            string? emoteTrigger = null)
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
                animator.SetFloat(HashSidewaySpeed, 0f);
            }

            if (validParams.Contains(HashTurnSpeed))
            {
                animator.SetFloat(HashTurnSpeed, safeTurn);
            }

            if (validParams.Contains(HashOnGround))
            {
                animator.SetBool(HashOnGround, isGrounded);
            }

            bool isMoving = Mathf.Abs(safeForward) > 0.35f;
            if ((isMoving || isAttacking || isFlinching) && !string.IsNullOrEmpty(visual.ActiveLoopEmote))
            {
                ClearActiveLoopEmote(visual, validParams);
            }

            if (isAttacking)
            {
                int attackHash = isRangedAttack && validParams.Contains(HashBowFire)
                    ? HashBowFire
                    : HashSwingLongsword;
                if (validParams.Contains(attackHash))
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
        }

        private static void ApplyDeterministicBotOutfit(
            VisEquipment visEq,
            ulong botSteamId,
            string rightWeaponPrefab,
            bool isDraugrThrall)
        {
            uint h = unchecked((uint)(botSteamId ^ (botSteamId >> 32)));
            string chest = BotChestPrefabs[(int)(h % (uint)BotChestPrefabs.Length)];
            string legs = BotLegPrefabs[(int)((h >> 3) % (uint)BotLegPrefabs.Length)];
            string helmet = BotHelmetPrefabs[(int)((h >> 6) % (uint)BotHelmetPrefabs.Length)];
            string beard = BotBeardPrefabs[(int)((h >> 9) % (uint)BotBeardPrefabs.Length)];
            string hair = BotHairPrefabs[(int)((h >> 12) % (uint)BotHairPrefabs.Length)];
            Vector3 hairColor = BotHairColors[(int)((h >> 15) % (uint)BotHairColors.Length)];
            Vector3 skinColor = isDraugrThrall
                ? new Vector3(0.32f, 0.56f, 0.34f)
                : new Vector3(0.92f, 0.78f, 0.68f);

            visEq.m_nview = null;
            visEq.m_isPlayer = true;
            visEq.SetModel(0);
            visEq.SetSkinColor(skinColor);
            visEq.SetHairColor(hairColor);
            visEq.SetChestItem(HashOrZero(chest));
            visEq.SetLegItem(HashOrZero(legs));
            visEq.SetHelmetItem(HashOrZero(helmet));
            visEq.SetShoulderItem(0, 0, 1);
            visEq.SetBeardItem(HashOrZero(beard));
            visEq.SetHairItem(HashOrZero(hair));
            visEq.SetRightItem(HashOrZero(rightWeaponPrefab), 1);
            visEq.SetLeftItem(0, 0, 1);
        }

        private static string ResolveVisualWeaponPrefab(string? weaponPrefab)
        {
            if (string.IsNullOrWhiteSpace(weaponPrefab))
            {
                return string.Empty;
            }

            string candidate = weaponPrefab!.Trim();
            if (ObjectDB.instance != null && ObjectDB.instance.GetItemPrefab(candidate) != null)
            {
                return candidate;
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
    }
}
