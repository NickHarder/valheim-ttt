using System;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.Server;
using ValheimTTT.UI;

namespace ValheimTTT.Combat
{
    public static class HeadshotBackstabPatches
    {
        private const float FirstPersonAimMaxDistanceMeters = 80f;
        private const float FirstPersonSpawnForwardOffsetMeters = 0.38f;

        [ThreadStatic]
        private static bool _activeProjectileHitIsHeadshot;

        private static readonly RaycastHit[] AimRaycastHits = new RaycastHit[16];
        private static int _aimRaycastMask;
        private static AudioClip? _headshotClip;
        private static AudioSource? _localAudio2D;

        private static bool IsEnabled => TttSessionGate.IsActiveOrHeadlessTest;

        public static void PlayLocalHeadshotCue(Vector3 worldPos)
        {
            try
            {
                if (_headshotClip == null)
                {
                    const int sampleRate = 44100;
                    const int lengthSamples = 3528; // ~80ms crisp crunch + ping
                    float[] samples = new float[lengthSamples];
                    for (int i = 0; i < lengthSamples; i++)
                    {
                        float t = i / (float)sampleRate;
                        float env = Mathf.Exp(-t * 42f);
                        float ping = Mathf.Sin(2f * Mathf.PI * 1480f * t) * 0.45f;
                        float crunch = Mathf.Sin(2f * Mathf.PI * 320f * t + Mathf.Sin(t * 2400f)) * 0.55f;
                        samples[i] = (ping + crunch) * env * 0.55f;
                    }

                    _headshotClip = AudioClip.Create("TTT_HeadshotCue", lengthSamples, 1, sampleRate, stream: false);
                    _headshotClip.SetData(samples, 0);
                }

                AudioSource? src = EnsureLocal2DAudioSource();
                if (src != null)
                {
                    src.PlayOneShot(_headshotClip, 0.85f);
                }
            }
            catch
            {
                // Ignore audio cue failures in headless/dedicated environments.
            }
        }

        private static AudioSource? EnsureLocal2DAudioSource()
        {
            if (_localAudio2D != null)
            {
                return _localAudio2D;
            }

            var go = new GameObject("ValheimTTT_LocalAudio2D");
            UnityEngine.Object.DontDestroyOnLoad(go);
            AudioSource src = go.AddComponent<AudioSource>();
            src.spatialBlend = 0f;
            src.playOnAwake = false;
            src.loop = false;
            src.bypassEffects = true;
            src.bypassListenerEffects = true;
            src.bypassReverbZones = true;
            _localAudio2D = src;
            return _localAudio2D;
        }

        private static bool IsTttWeapon(ItemDrop.ItemData? item)
        {
            if (item == null)
            {
                return false;
            }

            if (VikingArsenalFactory.TryResolveWeaponProfile(item, out _))
            {
                return true;
            }

            return item.m_dropPrefab != null &&
                   item.m_dropPrefab.name.StartsWith("TTT_", StringComparison.Ordinal);
        }

        private static bool IsAssassinDagger(ItemDrop.ItemData? item)
        {
            if (item == null)
            {
                return false;
            }

            if (item.m_dropPrefab != null &&
                string.Equals(item.m_dropPrefab.name, TttShopItemIds.AssassinDagger, StringComparison.Ordinal))
            {
                return true;
            }

            if (item.m_shared != null)
            {
                string name = item.m_shared.m_name ?? string.Empty;
                return string.Equals(name, "Runic Assassin Dagger", StringComparison.Ordinal) ||
                       string.Equals(name, "$item_ttt_assassin_dagger", StringComparison.Ordinal);
            }

            return false;
        }

        private static bool IsFrostCrossbowProjectile(Projectile proj)
        {
            if (proj == null)
            {
                return false;
            }

            if (proj.GetComponent<VikingArsenalFactory.TttFrostProjectileTag>() != null)
            {
                return true;
            }

            return VikingArsenalFactory.IsItemMatch(proj.m_weapon, TttShopItemIds.FrostCrossbow, "Frost Cryo-Taser");
        }

        private static bool IsNonHeadshotBombOrAoe(Projectile proj)
        {
            if (proj.m_aoe > 0f)
            {
                return true;
            }

            if (proj.GetComponent<VikingArsenalFactory.TttSmokeProjectileTag>() != null ||
                proj.GetComponent<VikingArsenalFactory.TttFireBombProjectileTag>() != null ||
                proj.GetComponent<VikingArsenalFactory.TttDiscombobulatorProjectileTag>() != null)
            {
                return true;
            }

            if (VikingArsenalFactory.TryResolveWeaponProfile(proj.m_weapon, out WeaponStatProfile profile) &&
                !profile.CanHeadshot)
            {
                return true;
            }

            return VikingArsenalFactory.IsItemMatch(proj.m_weapon, TttWeaponIds.SmokeBomb, "Smoke Bomb") ||
                   VikingArsenalFactory.IsItemMatch(proj.m_weapon, TttWeaponIds.FireBomb, "Fire Bomb") ||
                   VikingArsenalFactory.IsItemMatch(proj.m_weapon, TttWeaponIds.Discombobulator, "Discombobulator");
        }

        private static float GetEffectiveHeadshotMultiplier()
        {
            float mult = TttEffectiveConfig.Current.HeadshotMultiplier;
            if (float.IsNaN(mult) || float.IsInfinity(mult) || mult < 1.0f)
            {
                return TttConstants.HeadshotMultiplier;
            }

            return Mathf.Clamp(mult, 1.0f, 3.0f);
        }

        private static bool IsAttackerZeroDamageRole(Character? attacker)
        {
            if (!(attacker is Player attackerPlayer))
            {
                return false;
            }

            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                long ownerPeerId = (!ZNet.instance.IsDedicated() &&
                                    !GUIManager.IsHeadless() &&
                                    attackerPlayer == Player.m_localPlayer &&
                                    ZRoutedRpc.instance != null)
                    ? ZRoutedRpc.instance.GetServerPeerID()
                    : attackerPlayer.GetOwner();

                if (RoundStateMachine.Instance.TryGetSessionByPeer(ownerPeerId, out PlayerSessionState session))
                {
                    return session.Role.IsZeroDamageRole();
                }
            }

            if (attackerPlayer == Player.m_localPlayer)
            {
                return TttHudOverlay.LocalRole.IsZeroDamageRole();
            }

            return false;
        }

        private static void RecordServerAttackerEquippedWeapon(Character? owner, ItemDrop.ItemData? weapon)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || !(owner is Player attackerPlayer))
            {
                return;
            }

            if (!VikingArsenalFactory.TryResolveWeaponProfile(weapon, out WeaponStatProfile profile) ||
                string.IsNullOrEmpty(profile.DisplayName))
            {
                return;
            }

            long ownerPeerId = (!ZNet.instance.IsDedicated() &&
                                !GUIManager.IsHeadless() &&
                                attackerPlayer == Player.m_localPlayer &&
                                ZRoutedRpc.instance != null)
                ? ZRoutedRpc.instance.GetServerPeerID()
                : attackerPlayer.GetOwner();

            if (RoundStateMachine.Instance.TryGetSessionByPeer(ownerPeerId, out PlayerSessionState session))
            {
                session.LastEquippedWeaponName = profile.DisplayName;
            }
        }

        private static void ConsumeSingleUseWeapon(Player attacker, ItemDrop.ItemData weapon)
        {
            if (attacker == null || weapon == null)
            {
                return;
            }

            Inventory? inv = attacker.GetInventory();
            if (inv == null)
            {
                return;
            }

            attacker.UnequipItem(weapon, triggerEquipEffects: false);
            inv.RemoveOneItem(weapon);
        }

        private static float StripAmmoComponent(float currentDmg, float weaponBase, float ammoBase)
        {
            if (currentDmg <= 0f || weaponBase <= 0f)
            {
                return 0f;
            }

            if (ammoBase <= 0f)
            {
                return Mathf.Min(currentDmg, weaponBase);
            }

            float ratio = weaponBase / (weaponBase + ammoBase);
            return Mathf.Min(currentDmg * ratio, weaponBase);
        }

        private static int GetAimRaycastMask()
        {
            if (_aimRaycastMask == 0)
            {
                int mask = LayerMask.GetMask(
                    "Default",
                    "static_solid",
                    "Default_small",
                    "piece",
                    "piece_nonsolid",
                    "terrain",
                    "character",
                    "character_net",
                    "character_ghost",
                    "hitbox");
                _aimRaycastMask = mask != 0 ? mask : Physics.DefaultRaycastLayers;
            }

            return _aimRaycastMask;
        }

        private static float RaycastFirstPersonAimDistance(Vector3 camPos, Vector3 camFwd, Character owner)
        {
            int count = Physics.RaycastNonAlloc(
                camPos,
                camFwd,
                AimRaycastHits,
                FirstPersonAimMaxDistanceMeters,
                GetAimRaycastMask(),
                QueryTriggerInteraction.Ignore);

            float closestDist = FirstPersonAimMaxDistanceMeters;
            Transform ownerRoot = owner.transform;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = AimRaycastHits[i];
                Collider? col = hit.collider;
                if (col == null || hit.distance <= 0.15f)
                {
                    continue;
                }

                if (col.transform.IsChildOf(ownerRoot))
                {
                    continue;
                }

                if (hit.distance < closestDist)
                {
                    closestDist = hit.distance;
                }
            }

            return closestDist;
        }

        private static void ApplyFirstPersonCrosshairConvergence(Projectile proj, Character owner)
        {
            GameCamera? cam = GameCamera.instance;
            if (cam == null)
            {
                return;
            }

            float speed = proj.m_vel.magnitude;
            if (speed <= 0.01f || float.IsNaN(speed) || float.IsInfinity(speed))
            {
                return;
            }

            Transform camTf = cam.transform;
            Vector3 camPos = camTf.position;
            Vector3 camFwd = camTf.forward;
            if (camFwd.sqrMagnitude <= 1e-6f)
            {
                return;
            }

            camFwd.Normalize();
            float targetDist = RaycastFirstPersonAimDistance(camPos, camFwd, owner);
            float forwardNudge = Mathf.Min(FirstPersonSpawnForwardOffsetMeters, Mathf.Max(0.05f, targetDist * 0.5f));
            Vector3 spawnPos = camPos + camFwd * forwardNudge;

            var (vx, vy, vz) = CombatMath.ComputeFirstPersonAimVelocity(
                camPos.x, camPos.y, camPos.z,
                camFwd.x, camFwd.y, camFwd.z,
                spawnPos.x, spawnPos.y, spawnPos.z,
                targetDist,
                speed);

            Vector3 convergedVel = new Vector3(vx, vy, vz);
            if (convergedVel.sqrMagnitude <= 1e-6f)
            {
                return;
            }

            proj.transform.position = spawnPos;
            proj.m_startPoint = spawnPos;
            proj.m_vel = convergedVel;
            proj.transform.rotation = Quaternion.LookRotation(convergedVel.normalized);
        }

        [HarmonyPatch(
            typeof(Projectile),
            nameof(Projectile.Setup),
            new[] { typeof(Character), typeof(Vector3), typeof(float), typeof(HitData), typeof(ItemDrop.ItemData), typeof(ItemDrop.ItemData) })]
        public static class ProjectileSetupTttPatch
        {
            private static void Postfix(
                Projectile __instance,
                Character owner,
                ItemDrop.ItemData item,
                ItemDrop.ItemData ammo)
            {
                if (!IsEnabled || __instance == null || item == null || item.m_shared == null)
                {
                    return;
                }

                RecordServerAttackerEquippedWeapon(owner, item);

                // Zero-bonus TTT ammo: prevent ArrowWood / BoltBone stats from inflating TTT weapon damage.
                if (IsTttWeapon(item) && ammo != null && ammo.m_shared != null)
                {
                    HitData.DamageTypes w = item.m_shared.m_damages;
                    HitData.DamageTypes a = ammo.m_shared.m_damages;
                    HitData.DamageTypes d = __instance.m_damage;

                    d.m_damage = StripAmmoComponent(d.m_damage, w.m_damage, a.m_damage);
                    d.m_blunt = StripAmmoComponent(d.m_blunt, w.m_blunt, a.m_blunt);
                    d.m_slash = StripAmmoComponent(d.m_slash, w.m_slash, a.m_slash);
                    d.m_pierce = StripAmmoComponent(d.m_pierce, w.m_pierce, a.m_pierce);
                    d.m_fire = StripAmmoComponent(d.m_fire, w.m_fire, a.m_fire);
                    d.m_frost = StripAmmoComponent(d.m_frost, w.m_frost, a.m_frost);
                    d.m_lightning = StripAmmoComponent(d.m_lightning, w.m_lightning, a.m_lightning);
                    d.m_poison = StripAmmoComponent(d.m_poison, w.m_poison, a.m_poison);
                    d.m_spirit = StripAmmoComponent(d.m_spirit, w.m_spirit, a.m_spirit);
                    __instance.m_damage = d;
                }

                // First-person crosshair parallax convergence for all WeaponStatRegistry items flagged with FirstPersonConvergence.
                if (owner != null &&
                    owner == Player.m_localPlayer &&
                    FirstPersonEnforcerPatches.IsFirstPersonLocked &&
                    VikingArsenalFactory.TryResolveWeaponProfile(item, out WeaponStatProfile profile) &&
                    profile.FirstPersonConvergence)
                {
                    // Preserve intentional pellet spread on Blunderbuss and CQC spread on Dvergr Repeater.
                    if (profile.ProjectilesCount <= 1 && profile.ProjectileAccuracy <= 0.01f)
                    {
                        ApplyFirstPersonCrosshairConvergence(__instance, owner);
                    }
                    else
                    {
                        // Still shift spawn origin to eye-ray center while keeping spread deviation angle intact.
                        ApplySpreadPreservingFirstPersonOrigin(__instance, owner);
                    }
                }

                // Tag Frost Cryo-Taser bolts explicitly on spawn and track 2-shot charge consumption.
                if (VikingArsenalFactory.IsItemMatch(item, TttShopItemIds.FrostCrossbow, "Frost Cryo-Taser"))
                {
                    if (__instance.GetComponent<VikingArsenalFactory.TttFrostProjectileTag>() == null)
                    {
                        __instance.gameObject.AddComponent<VikingArsenalFactory.TttFrostProjectileTag>();
                    }

                    if (owner is Player localFrostShooter &&
                        localFrostShooter == Player.m_localPlayer &&
                        VitalsNormalizationPatches.IsRoundCombatAllowed())
                    {
                        ShopTransactionService.ConsumeLocalFrostCrossbowShot(localFrostShooter, item);
                    }
                }

                // Cursed Loki Misfire Arbalest hook: notify server when local player fires TTT_Arbalest.
                if (owner != null &&
                    owner == Player.m_localPlayer &&
                    (VikingArsenalFactory.IsItemMatch(item, TttWeaponIds.Arbalest, "Marksman Arbalest") ||
                     VikingArsenalFactory.IsItemMatch(item, TttWeaponIds.Arbalest, "Runic Arbalest")))
                {
                    Vector3 p = owner.transform.position;
                    UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.MisfireTriggerCheck, 0UL, p.x, p.y, p.z);
                }

                // Single-use Odin's Golden Judgment: remove immediately on shot so misses cannot be retried with scavenged bolts.
                if (owner is Player localShooter &&
                    localShooter == Player.m_localPlayer &&
                    VitalsNormalizationPatches.IsRoundCombatAllowed() &&
                    VikingArsenalFactory.IsItemMatch(item, TttShopItemIds.GoldenCrossbow, "Odin's Golden Judgment"))
                {
                    ConsumeSingleUseWeapon(localShooter, item);
                }
            }
        }

        private static void ApplySpreadPreservingFirstPersonOrigin(Projectile proj, Character owner)
        {
            GameCamera? cam = GameCamera.instance;
            if (cam == null)
            {
                return;
            }

            float speed = proj.m_vel.magnitude;
            if (speed <= 0.01f || float.IsNaN(speed) || float.IsInfinity(speed))
            {
                return;
            }

            Transform camTf = cam.transform;
            Vector3 camPos = camTf.position;
            Vector3 camFwd = camTf.forward;
            if (camFwd.sqrMagnitude <= 1e-6f)
            {
                return;
            }

            camFwd.Normalize();
            float targetDist = RaycastFirstPersonAimDistance(camPos, camFwd, owner);
            float forwardNudge = Mathf.Min(FirstPersonSpawnForwardOffsetMeters, Mathf.Max(0.05f, targetDist * 0.5f));
            Vector3 spawnPos = camPos + camFwd * forwardNudge;

            // Preserve the projectile's randomized spread offset relative to owner look direction while centering spawn on camera ray.
            Vector3 ownerLook = owner.GetLookDir();
            Vector3 projDir = proj.m_vel / speed;
            Quaternion spreadDelta = ownerLook.sqrMagnitude > 1e-6f
                ? Quaternion.FromToRotation(ownerLook.normalized, projDir)
                : Quaternion.identity;

            var (vx, vy, vz) = CombatMath.ComputeFirstPersonAimVelocity(
                camPos.x, camPos.y, camPos.z,
                camFwd.x, camFwd.y, camFwd.z,
                spawnPos.x, spawnPos.y, spawnPos.z,
                targetDist,
                speed);

            Vector3 baseVel = new Vector3(vx, vy, vz);
            if (baseVel.sqrMagnitude <= 1e-6f)
            {
                return;
            }

            Vector3 finalVel = spreadDelta * baseVel;
            proj.transform.position = spawnPos;
            proj.m_startPoint = spawnPos;
            proj.m_vel = finalVel;
            proj.transform.rotation = Quaternion.LookRotation(finalVel.normalized);
        }

        [HarmonyPatch(typeof(Projectile), nameof(Projectile.OnHit), new[] { typeof(Collider), typeof(Vector3), typeof(bool), typeof(Vector3) })]
        public static class ProjectileOnHitHeadshotPatch
        {
            private sealed class HitState
            {
                public bool Modified;
                public bool Headshot;
                public HitData.DamageTypes OriginalDamage;
            }

            private static void Prefix(Projectile __instance, Collider collider, Vector3 hitPoint, bool water, out HitState? __state)
            {
                __state = null;
                _activeProjectileHitIsHeadshot = false;

                if (!IsEnabled ||
                    !VitalsNormalizationPatches.IsRoundCombatAllowed() ||
                    __instance == null ||
                    water ||
                    collider == null ||
                    __instance.m_didHit)
                {
                    return;
                }

                if (IsNonHeadshotBombOrAoe(__instance))
                {
                    return;
                }

                // Zero-damage roles (Jester, Swapper) cannot deal outgoing PvP/bot damage or trigger hitmarkers/gadgets.
                if (IsAttackerZeroDamageRole(__instance.m_owner))
                {
                    Character? hitChar = collider.GetComponentInParent<Character>();
                    TttBotAvatar? hitBot = collider.GetComponentInParent<TttBotAvatar>();
                    if ((hitChar is Player p && p != __instance.m_owner) || (hitBot != null && hitBot.BotSteamId != 0UL))
                    {
                        __state = new HitState
                        {
                            Modified = true,
                            Headshot = false,
                            OriginalDamage = __instance.m_damage
                        };
                        __instance.m_damage = default;
                        return;
                    }
                }

                bool isGoldenShot = VikingArsenalFactory.IsItemMatch(
                    __instance.m_weapon,
                    TttShopItemIds.GoldenCrossbow,
                    "Odin's Golden Judgment");
                bool isFrostShot = IsFrostCrossbowProjectile(__instance);

                Character? target = collider.GetComponentInParent<Character>();
                if (!(target is Player targetPlayer))
                {
                    // Also detect IDestructible TttBotAvatar stand-ins for Golden Judgment, Frost Cryo-Taser, and hitmarkers!
                    TttBotAvatar? botAvatar = collider.GetComponentInParent<TttBotAvatar>();
                    if (botAvatar == null || botAvatar.BotSteamId == 0UL)
                    {
                        return;
                    }

                    Vector3 botHitPoint = hitPoint;

                    if (isGoldenShot)
                    {
                        __state = new HitState
                        {
                            Modified = true,
                            Headshot = false,
                            OriginalDamage = __instance.m_damage
                        };
                        __instance.m_damage = default;

                        if (__instance.m_owner != null && __instance.m_owner == Player.m_localPlayer)
                        {
                            UnicastRpcBus.SendSpecialGadget(
                                SpecialGadgetEvent.GoldenJudgmentShot,
                                botAvatar.BotSteamId,
                                botHitPoint.x,
                                botHitPoint.y,
                                botHitPoint.z);
                            TttHudOverlay.NotifyHitmarker(isHeadshot: false);
                        }

                        return;
                    }

                    if (isFrostShot && __instance.m_owner != null && __instance.m_owner == Player.m_localPlayer)
                    {
                        ShopTransactionService.NotifyLocalFrostCrossbowHit(botAvatar.BotSteamId, botHitPoint);
                    }

                    if (__instance.m_owner != null && __instance.m_owner == Player.m_localPlayer)
                    {
                        Vector3 botHead = botAvatar.transform.position + Vector3.up * 1.62f;
                        Vector3 botDir = __instance.m_vel.sqrMagnitude > 1e-8f
                            ? __instance.m_vel.normalized
                            : __instance.transform.forward;
                        bool botHeadshot = CombatMath.IsHeadshotAlongRay(
                            botHitPoint.x, botHitPoint.y, botHitPoint.z,
                            botDir.x, botDir.y, botDir.z,
                            botHead.x, botHead.y, botHead.z,
                            halfSegmentLength: 0.85f,
                            radius: TttConstants.HeadshotRadiusMeters);
                        TttHudOverlay.NotifyHitmarker(botHeadshot);
                        if (botHeadshot)
                        {
                            PlayLocalHeadshotCue(botHitPoint);
                        }
                    }

                    return;
                }

                if (targetPlayer == __instance.m_owner)
                {
                    return;
                }

                // Odin's Golden Judgment: zero out vanilla projectile damage; server resolves Traitor smite vs Innocent backfire.
                if (isGoldenShot)
                {
                    __state = new HitState
                    {
                        Modified = true,
                        Headshot = false,
                        OriginalDamage = __instance.m_damage
                    };
                    __instance.m_damage = default;

                    Vector3 goldenHitPoint = hitPoint;
                    if (__instance.m_owner != null && __instance.m_owner == Player.m_localPlayer)
                    {
                        ReticleHealthBracketPatches.TryResolveSteamId(targetPlayer, out ulong targetSteamId);
                        UnicastRpcBus.SendSpecialGadget(
                            SpecialGadgetEvent.GoldenJudgmentShot,
                            targetSteamId,
                            goldenHitPoint.x,
                            goldenHitPoint.y,
                            goldenHitPoint.z);
                        TttHudOverlay.NotifyHitmarker(isHeadshot: false);
                    }

                    return;
                }

                // Frost Cryo-Taser: notify server to apply 4.0s 60% slow to victim (or apply directly if local/offline).
                if (isFrostShot)
                {
                    if (__instance.m_owner != null && __instance.m_owner == Player.m_localPlayer)
                    {
                        if (ZNet.instance != null && ZRoutedRpc.instance != null)
                        {
                            if (ReticleHealthBracketPatches.TryResolveSteamId(targetPlayer, out ulong frostTargetSteamId) &&
                                frostTargetSteamId != 0UL)
                            {
                                ShopTransactionService.NotifyLocalFrostCrossbowHit(frostTargetSteamId, hitPoint);
                            }
                        }
                        else if (targetPlayer == Player.m_localPlayer)
                        {
                            VitalsNormalizationPatches.ApplyLocalCryoSlow(4.0f);
                        }
                    }
                    else if (targetPlayer == Player.m_localPlayer && ZNet.instance == null)
                    {
                        VitalsNormalizationPatches.ApplyLocalCryoSlow(4.0f);
                    }
                }

                Vector3 impactPoint = hitPoint;
                Vector3 dir = __instance.m_vel.sqrMagnitude > 1e-8f
                    ? __instance.m_vel.normalized
                    : __instance.transform.forward;
                Vector3 head = targetPlayer.GetHeadPoint();

                bool isHeadshot = CombatMath.IsHeadshotAlongRay(
                    impactPoint.x, impactPoint.y, impactPoint.z,
                    dir.x, dir.y, dir.z,
                    head.x, head.y, head.z,
                    halfSegmentLength: 0.85f,
                    radius: TttConstants.HeadshotRadiusMeters);

                if (__instance.m_owner != null && __instance.m_owner == Player.m_localPlayer)
                {
                    TttHudOverlay.NotifyHitmarker(isHeadshot);
                    if (isHeadshot)
                    {
                        PlayLocalHeadshotCue(hitPoint);
                    }
                }

                if (!isHeadshot)
                {
                    return;
                }

                __state = new HitState
                {
                    Modified = true,
                    Headshot = true,
                    OriginalDamage = __instance.m_damage
                };
                __instance.m_damage.Modify(GetEffectiveHeadshotMultiplier());
                _activeProjectileHitIsHeadshot = true;
                VitalsNormalizationPatches.CurrentHitIsHeadshot = true;
            }

            private static void Postfix(Projectile __instance, HitState? __state)
            {
                _activeProjectileHitIsHeadshot = false;
                VitalsNormalizationPatches.CurrentHitIsHeadshot = false;

                if (__state != null && __state.Modified && __instance != null)
                {
                    __instance.m_damage = __state.OriginalDamage;
                }
            }
        }

        [HarmonyPatch(typeof(Character), nameof(Character.Damage), new[] { typeof(HitData) })]
        public static class CharacterDamageHeadshotAndBackstabPatch
        {
            private static bool Prefix(Character __instance, HitData hit)
            {
                if (!IsEnabled ||
                    !VitalsNormalizationPatches.IsRoundCombatAllowed() ||
                    __instance == null ||
                    hit == null ||
                    !(__instance is Player victimPlayer))
                {
                    return true;
                }

                Character? attacker = hit.GetAttacker();
                if (attacker is Player zeroDmgAttacker &&
                    zeroDmgAttacker != victimPlayer &&
                    IsAttackerZeroDamageRole(zeroDmgAttacker))
                {
                    hit.m_damage = default;
                    return false;
                }

                // Propagate ranged headshot flag across RPC_Damage so victim's HitData.ApplyArmor skips BodyArmor reduction.
                if (_activeProjectileHitIsHeadshot)
                {
                    hit.m_weakSpot = 1;
                    hit.m_ranged = true;
                }

                if (!(attacker is Player attackerPlayer) || attackerPlayer == victimPlayer)
                {
                    return true;
                }

                bool victimDodged = victimPlayer.InDodge() || victimPlayer.IsDodgeInvincible();
                ItemDrop.ItemData? weapon = attackerPlayer.GetCurrentWeapon();
                RecordServerAttackerEquippedWeapon(attackerPlayer, weapon);

                // PvP Runic Assassin Dagger: require Knives melee skill and consume ONLY on non-dodged hits.
                if (!hit.m_ranged && hit.m_skill == Skills.SkillType.Knives && IsAssassinDagger(weapon))
                {
                    if (victimDodged)
                    {
                        return true;
                    }

                    Vector3 victimFwd = victimPlayer.transform.forward;
                    Vector3 victimPos = victimPlayer.transform.position;
                    Vector3 attackerPos = attackerPlayer.transform.position;

                    bool isBackstab = CombatMath.IsBackstab(
                        victimFwd.x, victimFwd.y, victimFwd.z,
                        victimPos.x, victimPos.y, victimPos.z,
                        attackerPos.x, attackerPos.y, attackerPos.z,
                        TttConstants.BackstabDotThreshold);

                    if (isBackstab)
                    {
                        hit.m_damage.m_pierce = TttConstants.BackstabDamage;
                        hit.m_backstabBonus = 1f;
                    }

                    if (attackerPlayer == Player.m_localPlayer)
                    {
                        TttHudOverlay.NotifyHitmarker(isHeadshot: isBackstab);
                    }

                    if (weapon != null && (attackerPlayer == Player.m_localPlayer || attackerPlayer.IsOwner()))
                    {
                        ConsumeSingleUseWeapon(attackerPlayer, weapon);
                    }

                    return true;
                }

                if (!hit.m_ranged && !victimDodged && attackerPlayer == Player.m_localPlayer)
                {
                    TttHudOverlay.NotifyHitmarker(isHeadshot: false);
                }

                return true;
            }
        }
    }
}
