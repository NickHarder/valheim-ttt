using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;
using ValheimTTT.UI;

namespace ValheimTTT.Combat
{
    public enum SabotageFixtureKind
    {
        BrazierWinch = 0,
        MeadCauldron = 1
    }

    /// <summary>
    /// Pure-C# orientation and passable-clearance constants/math for <see cref="TttSabotageFixture"/>
    /// (zero Unity/Valheim runtime dependencies so unit tests can exercise it directly).
    /// </summary>
    public static class TttSabotageFixtureMath
    {
        public const float PassableColliderWidthMeters = 0.84f;
        public const float BrazierWinchColliderHeightMeters = 2.10f;
        public const float MeadCauldronColliderHeightMeters = 1.08f;

        /// <summary>
        /// Computes the Y-axis yaw (degrees in [0, 360)) so local +Z faces straight from
        /// (fixtureX, fixtureZ) toward (roomCenterX, roomCenterZ). Returns 0f when coincident or non-finite.
        /// </summary>
        public static float ComputeFixtureInwardYawDegrees(
            float fixtureX,
            float fixtureZ,
            float roomCenterX,
            float roomCenterZ)
        {
            if (float.IsNaN(fixtureX) || float.IsInfinity(fixtureX) ||
                float.IsNaN(fixtureZ) || float.IsInfinity(fixtureZ) ||
                float.IsNaN(roomCenterX) || float.IsInfinity(roomCenterX) ||
                float.IsNaN(roomCenterZ) || float.IsInfinity(roomCenterZ))
            {
                return 0f;
            }

            float dx = roomCenterX - fixtureX;
            float dz = roomCenterZ - fixtureZ;
            if ((dx * dx + dz * dz) < 1e-6f)
            {
                return 0f;
            }

            // Unity left-handed Y-yaw: forward (+Z) rotates to (sin(yaw), 0, cos(yaw)).
            float yaw = (float)(Math.Atan2(dx, dz) * (180.0 / Math.PI));
            if (yaw < 0f)
            {
                yaw += 360f;
            }
            if (yaw >= 360f || Math.Abs(yaw) < 1e-4f)
            {
                yaw = 0f;
            }

            return yaw;
        }
    }

    /// <summary>
    /// Interactive client-side zero-ZDO sabotage fixtures for grounded ValheimTTT arenas:
    /// - BrazierWinch: Traitors can crash the hanging brazier for an 18s local arena blackout (45s cooldown).
    /// - MeadCauldron: Players can sip hearty mead (+10 HP, once per round); Traitors can Shift+E to poison it with Loki's venom.
    /// Implements all 3 Valheim 1.0 Hoverable methods plus Interactable with zero ZDO writes and zero CreatePrimitive calls.
    /// </summary>
    public sealed class TttSabotageFixture : MonoBehaviour, Hoverable, Interactable
    {
        public const float BrazierBlackoutDurationSeconds = 18f;
        public const float BrazierCooldownSeconds = 45f;
        public const float BrazierBlackoutRadiusMeters = 38f;
        public const float BrazierDimIntensityMultiplier = 0.06f;
        public const float MeadHealAmount = 10f;
        public const float PoisonedMeadDamage = 28f;
        public const float TraitorProximityHighlightRadiusMeters = 4.2f;

        private static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color TraitorCrimsonHighlight = new Color(0.95f, 0.16f, 0.12f, 1.0f);

        private readonly struct SavedLightState
        {
            public readonly Light Light;
            public readonly float OriginalIntensity;
            public readonly bool OriginalEnabled;

            public SavedLightState(Light light, float originalIntensity, bool originalEnabled)
            {
                Light = light;
                OriginalIntensity = originalIntensity;
                OriginalEnabled = originalEnabled;
            }
        }

        private static readonly List<TttSabotageFixture> ActiveFixtures = new List<TttSabotageFixture>();
        private static bool _eventsWired;
        private static bool _localHasSippedThisRound;
        private static GameObject? _sharedVfxStagingHolder;
        private static Material? _sharedParticleMaterial;

        private SabotageFixtureKind _kind = SabotageFixtureKind.BrazierWinch;
        private float _winchCooldownEndsAt;
        private float _blackoutEndsAt;
        private bool _blackoutActive;
        private bool _isPoisoned;
        private GameObject? _poisonMistRoot;
        private Renderer[]? _cachedRenderers;
        private MaterialPropertyBlock? _highlightMpb;
        private bool _highlightApplied;
        private readonly List<SavedLightState> _dimmedLights = new List<SavedLightState>();

        public SabotageFixtureKind Kind => _kind;
        public bool IsPoisoned => _isPoisoned;
        public bool IsBlackoutActive => _blackoutActive && Time.time < _blackoutEndsAt;
        public bool IsOnWinchCooldown => Time.time < _winchCooldownEndsAt;
        public float WinchCooldownRemainingSeconds => Mathf.Max(0f, _winchCooldownEndsAt - Time.time);
        public float BlackoutRemainingSeconds => _blackoutActive ? Mathf.Max(0f, _blackoutEndsAt - Time.time) : 0f;

        internal static IReadOnlyList<TttSabotageFixture> GetActiveFixtures() => ActiveFixtures;

        public static float ComputeFixtureInwardYawDegrees(
            float fixtureX,
            float fixtureZ,
            float roomCenterX,
            float roomCenterZ)
        {
            return TttSabotageFixtureMath.ComputeFixtureInwardYawDegrees(
                fixtureX,
                fixtureZ,
                roomCenterX,
                roomCenterZ);
        }

        public void Initialize(SabotageFixtureKind kind)
        {
            _kind = kind;
            ConfigureInteractionCollider();
        }

        public static void EnsureEventsWired()
        {
            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnRoundStateReceived += HandleRoundStateReceived;
        }

        private static void HandleRoundStateReceived(RoundStatePacket pkt)
        {
            if (pkt != null && (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep))
            {
                ResetRoundState();
            }
        }

        public static void ResetRoundState()
        {
            _localHasSippedThisRound = false;

            for (int i = ActiveFixtures.Count - 1; i >= 0; i--)
            {
                TttSabotageFixture? fixture = ActiveFixtures[i];
                if (fixture == null)
                {
                    ActiveFixtures.RemoveAt(i);
                    continue;
                }

                fixture.ResetInstanceState();
            }
        }

        private void Awake()
        {
            EnsureEventsWired();
            ConfigureInteractionCollider();
        }

        private void OnEnable()
        {
            if (!ActiveFixtures.Contains(this))
            {
                ActiveFixtures.Add(this);
            }
        }

        private void OnDisable()
        {
            RestoreDimmedLights();
            ActiveFixtures.Remove(this);
        }

        private void OnDestroy()
        {
            RestoreDimmedLights();
            ClearPoisonMistVisuals();
            ActiveFixtures.Remove(this);
        }

        private void Update()
        {
            if (_blackoutActive && Time.time >= _blackoutEndsAt)
            {
                RestoreDimmedLights();
            }

            UpdateTraitorProximityHighlight();
        }

        private void UpdateTraitorProximityHighlight()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            bool shouldHighlight = false;
            Player? local = Player.m_localPlayer;
            if (local != null && !local.IsDead() && IsLocalTraitor() && IsLocalLivingPlayer())
            {
                float maxSq = TraitorProximityHighlightRadiusMeters * TraitorProximityHighlightRadiusMeters;
                shouldHighlight = (local.transform.position - transform.position).sqrMagnitude <= maxSq;
            }

            if (!shouldHighlight)
            {
                if (_highlightApplied)
                {
                    ClearProximityHighlight();
                }
                return;
            }

            if (_cachedRenderers == null || _cachedRenderers.Length == 0)
            {
                _cachedRenderers = GetComponentsInChildren<Renderer>(includeInactive: false);
            }

            if (_cachedRenderers == null || _cachedRenderers.Length == 0)
            {
                return;
            }

            _highlightMpb ??= new MaterialPropertyBlock();
            float pulse = 0.55f + 0.35f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3.4f));
            Color glow = TraitorCrimsonHighlight * pulse;

            for (int i = 0; i < _cachedRenderers.Length; i++)
            {
                Renderer? r = _cachedRenderers[i];
                if (r == null || r is ParticleSystemRenderer)
                {
                    continue;
                }

                r.GetPropertyBlock(_highlightMpb);
                _highlightMpb.SetColor(EmissionColorPropId, glow);
                r.SetPropertyBlock(_highlightMpb);
            }

            _highlightApplied = true;
        }

        private void ClearProximityHighlight()
        {
            _highlightApplied = false;
            if (_cachedRenderers == null)
            {
                return;
            }

            for (int i = 0; i < _cachedRenderers.Length; i++)
            {
                Renderer? r = _cachedRenderers[i];
                if (r != null && !(r is ParticleSystemRenderer))
                {
                    r.SetPropertyBlock(null);
                }
            }
        }

        private void ResetInstanceState()
        {
            RestoreDimmedLights();
            _winchCooldownEndsAt = 0f;
            _blackoutEndsAt = 0f;
            _blackoutActive = false;
            _isPoisoned = false;
            ClearPoisonMistVisuals();
        }

        private void ConfigureInteractionCollider()
        {
            int pieceLayer = LayerMask.NameToLayer("piece");
            gameObject.layer = pieceLayer >= 0 ? pieceLayer : 0;

            BoxCollider col = GetComponent<BoxCollider>();
            if (col == null)
            {
                col = gameObject.AddComponent<BoxCollider>();
            }

            col.isTrigger = false;
            if (_kind == SabotageFixtureKind.BrazierWinch)
            {
                col.center = new Vector3(0f, TttSabotageFixtureMath.BrazierWinchColliderHeightMeters * 0.5f, 0f);
                col.size = new Vector3(
                    TttSabotageFixtureMath.PassableColliderWidthMeters,
                    TttSabotageFixtureMath.BrazierWinchColliderHeightMeters,
                    TttSabotageFixtureMath.PassableColliderWidthMeters);
            }
            else
            {
                col.center = new Vector3(0f, TttSabotageFixtureMath.MeadCauldronColliderHeightMeters * 0.5f, 0f);
                col.size = new Vector3(
                    TttSabotageFixtureMath.PassableColliderWidthMeters,
                    TttSabotageFixtureMath.MeadCauldronColliderHeightMeters,
                    TttSabotageFixtureMath.PassableColliderWidthMeters);
            }
        }

        private static bool IsLocalTraitor()
        {
            return TttHudOverlay.LocalRole == TttRole.Traitor ||
                   CorpseInspectModal.LocalPlayerRole == TttRole.Traitor;
        }

        private static bool IsLocalLivingPlayer()
        {
            return !SilentDeathPatches.IsLocalPlayerSpectating &&
                   !SilentDeathPatches.IsLocalDeathPending;
        }

        public string GetHoverText()
        {
            bool isTraitor = IsLocalTraitor() && IsLocalLivingPlayer();

            if (_kind == SabotageFixtureKind.BrazierWinch)
            {
                if (!isTraitor)
                {
                    return "Hanging Brazier Winch\n<color=#C8BFA8>Heavy iron chains suspend burning embers above the hall.</color>";
                }

                float now = Time.time;
                if (_blackoutActive && now < _blackoutEndsAt)
                {
                    int remain = Mathf.Max(1, Mathf.CeilToInt(_blackoutEndsAt - now));
                    return $"Hanging Brazier Winch\n<color=#FF6644>Blackout Active ({remain}s)</color>";
                }

                if (now < _winchCooldownEndsAt)
                {
                    int cd = Mathf.Max(1, Mathf.CeilToInt(_winchCooldownEndsAt - now));
                    return $"Hanging Brazier Winch\n<color=#CCCCCC>Winch Cooldown ({cd}s)</color>";
                }

                return "[<color=yellow><b>E</b></color>] Sabotage Brazier Winch (Blackout + Fire Crash)";
            }

            // MeadCauldron
            if (isTraitor)
            {
                string sipLine = _localHasSippedThisRound
                    ? "<color=#CCCCCC>Already sipped this round</color>"
                    : "[<color=yellow><b>E</b></color>] Sip Mead";

                if (_isPoisoned)
                {
                    return $"Mead Cauldron <color=#44FF66>[POISONED]</color>\n{sipLine}";
                }

                return $"{sipLine}  |  [<color=yellow><b>Shift+E</b></color>] Poison Mead Cauldron";
            }

            if (_localHasSippedThisRound)
            {
                return "Mead Cauldron\n<color=#CCCCCC>Already sipped this round</color>";
            }

            return "[<color=yellow><b>E</b></color>] Sip Hearty Mead (+10 HP)";
        }

        public string GetHoverName()
        {
            return _kind == SabotageFixtureKind.BrazierWinch
                ? "Hanging Brazier Winch"
                : "Mead Cauldron";
        }

        public float GetHoverOffset()
        {
            return _kind == SabotageFixtureKind.BrazierWinch ? 0.60f : 0.50f;
        }

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !(user is Player player) || player != Player.m_localPlayer || player.IsDead())
            {
                return false;
            }

            if (!IsLocalLivingPlayer())
            {
                return false;
            }

            if (_kind == SabotageFixtureKind.BrazierWinch)
            {
                return HandleBrazierWinchInteract(player);
            }

            return HandleMeadCauldronInteract(player, alt);
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

        private bool HandleBrazierWinchInteract(Player player)
        {
            if (!IsLocalTraitor())
            {
                return false;
            }

            float now = Time.time;
            if ((_blackoutActive && now < _blackoutEndsAt) || now < _winchCooldownEndsAt)
            {
                return false;
            }

            _winchCooldownEndsAt = now + BrazierCooldownSeconds;
            _blackoutEndsAt = now + BrazierBlackoutDurationSeconds;
            _blackoutActive = true;

            player.m_zanim?.SetTrigger("interact");

            Vector3 burstPos = transform.position + Vector3.up * 0.85f;
            SpawnZeroZdoVfxBurst("vfx_firearrow_hit", burstPos, 4.5f);
            SpawnZeroZdoVfxBurst("vfx_smoke", burstPos + Vector3.up * 0.35f, 4.5f);
            SpawnProceduralBurstParticles(
                burstPos,
                new Color(1.0f, 0.45f, 0.12f, 0.95f),
                new Color(1.0f, 0.18f, 0.04f, 0.85f),
                2.8f);

            DimNearbyArenaLights();

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                UnicastRpcBus.SendClientChat(
                    ChatChannel.Traitor,
                    "[Sabotage] Brazier Winch crashed — arena torches snuffed for 18s!");
            }

            TttHudOverlay.NotifyToast("Brazier Winch sabotaged — darkness falls for 18s!", 3.5f);
            return true;
        }

        private bool HandleMeadCauldronInteract(Player player, bool alt)
        {
            bool isTraitor = IsLocalTraitor();
            bool shiftHeld = alt || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            if (isTraitor && shiftHeld)
            {
                if (_isPoisoned)
                {
                    TttHudOverlay.NotifyToast("Mead Cauldron is already poisoned!", 2.5f);
                    return true;
                }

                _isPoisoned = true;
                player.m_zanim?.SetTrigger("interact");
                ActivatePoisonMistVisuals();

                if (ZNet.instance != null && ZRoutedRpc.instance != null)
                {
                    UnicastRpcBus.SendClientChat(
                        ChatChannel.Traitor,
                        "[Sabotage] Mead Cauldron poisoned with Loki's venom!");
                }

                TttHudOverlay.NotifyToast("Mead Cauldron poisoned with Loki's venom!", 3.5f);
                return true;
            }

            if (_isPoisoned)
            {
                if (isTraitor)
                {
                    TttHudOverlay.NotifyToast("That cauldron reeks of Loki's venom!", 2.8f);
                    return true;
                }

                if (_localHasSippedThisRound)
                {
                    TttHudOverlay.NotifyToast("Already sipped this round", 2.0f);
                    return true;
                }

                _localHasSippedThisRound = true;
                _isPoisoned = false;
                ClearPoisonMistVisuals();
                player.m_zanim?.SetTrigger("eat");

                Vector3 venomPos = transform.position + Vector3.up * 0.70f;
                SpawnZeroZdoVfxBurst("vfx_poison_aoe", venomPos, 3.8f);
                SpawnProceduralBurstParticles(
                    venomPos,
                    new Color(0.24f, 0.95f, 0.30f, 0.92f),
                    new Color(0.10f, 0.58f, 0.16f, 0.80f),
                    2.6f);

                var hit = new HitData();
                hit.m_damage.m_poison = PoisonedMeadDamage;
                hit.m_point = player.transform.position + Vector3.up;
                hit.m_dir = Vector3.up;
                player.Damage(hit);

                TttHudOverlay.NotifyToast("Poisoned Mead! Loki's venom burns your veins!", 4.0f);
                return true;
            }

            if (_localHasSippedThisRound)
            {
                TttHudOverlay.NotifyToast("Already sipped this round", 2.0f);
                return true;
            }

            _localHasSippedThisRound = true;
            player.m_zanim?.SetTrigger("eat");
            player.Heal(MeadHealAmount, true);
            TttHudOverlay.NotifyToast("Sip Hearty Mead (+10 HP)", 3.0f);
            return true;
        }

        private void DimNearbyArenaLights()
        {
            RestoreDimmedLights();

            Vector3 origin = transform.position;
            float maxDistSq = BrazierBlackoutRadiusMeters * BrazierBlackoutRadiusMeters;
            Light[] allLights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None);

            for (int i = 0; i < allLights.Length; i++)
            {
                Light light = allLights[i];
                if (light == null || light.type == LightType.Directional)
                {
                    continue;
                }

                if (light.GetComponentInParent<Player>() != null ||
                    light.GetComponentInParent<Camera>() != null)
                {
                    continue;
                }

                if ((light.transform.position - origin).sqrMagnitude > maxDistSq)
                {
                    continue;
                }

                _dimmedLights.Add(new SavedLightState(light, light.intensity, light.enabled));
                light.intensity = light.intensity * BrazierDimIntensityMultiplier;
            }
        }

        private void RestoreDimmedLights()
        {
            for (int i = 0; i < _dimmedLights.Count; i++)
            {
                SavedLightState saved = _dimmedLights[i];
                if (saved.Light != null)
                {
                    saved.Light.intensity = saved.OriginalIntensity;
                    saved.Light.enabled = saved.OriginalEnabled;
                }
            }

            _dimmedLights.Clear();
            _blackoutActive = false;
        }

        private void ActivatePoisonMistVisuals()
        {
            ClearPoisonMistVisuals();
            if (GUIManager.IsHeadless() || (ZNet.instance != null && ZNet.instance.IsDedicated()))
            {
                return;
            }

            _poisonMistRoot = new GameObject("ValheimTTT_CauldronPoisonMist");
            _poisonMistRoot.hideFlags = HideFlags.HideAndDontSave;
            _poisonMistRoot.transform.SetParent(transform, worldPositionStays: false);
            _poisonMistRoot.transform.localPosition = new Vector3(0f, 0.58f, 0f);

            GameObject? vfxChild = InstantiateZeroZdoPrefab("vfx_poison_aoe", _poisonMistRoot.transform.position, Quaternion.identity);
            if (vfxChild != null)
            {
                vfxChild.transform.SetParent(_poisonMistRoot.transform, worldPositionStays: true);
                vfxChild.SetActive(true);
            }

            var mistParticles = _poisonMistRoot.AddComponent<ParticleSystem>();
            var main = mistParticles.main;
            main.duration = 2.0f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 1.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.65f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.58f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.20f, 0.96f, 0.28f, 0.72f),
                new Color(0.08f, 0.62f, 0.16f, 0.52f));
            main.gravityModifier = -0.14f;
            main.maxParticles = 48;

            var emission = mistParticles.emission;
            emission.enabled = true;
            emission.rateOverTime = 18f;

            var shape = mistParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.42f;

            ApplyParticleMaterial(_poisonMistRoot);
            mistParticles.Play();

            Light venomGlow = _poisonMistRoot.AddComponent<Light>();
            venomGlow.type = LightType.Point;
            venomGlow.color = new Color(0.22f, 0.96f, 0.30f);
            venomGlow.range = 4.8f;
            venomGlow.intensity = 1.9f;
        }

        private void ClearPoisonMistVisuals()
        {
            if (_poisonMistRoot != null)
            {
                UnityEngine.Object.Destroy(_poisonMistRoot);
                _poisonMistRoot = null;
            }
        }

        private static GameObject EnsureVfxStagingHolder()
        {
            if (_sharedVfxStagingHolder == null)
            {
                _sharedVfxStagingHolder = new GameObject("ValheimTTT_SabotageVfxStaging");
                _sharedVfxStagingHolder.SetActive(false);
                _sharedVfxStagingHolder.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_sharedVfxStagingHolder);
            }

            return _sharedVfxStagingHolder;
        }

        private static GameObject? InstantiateZeroZdoPrefab(string prefabName, Vector3 pos, Quaternion rot)
        {
            if (ZNetScene.instance == null || string.IsNullOrWhiteSpace(prefabName))
            {
                return null;
            }

            GameObject? prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                return null;
            }

            GameObject holder = EnsureVfxStagingHolder();
            GameObject? clone;
            bool prevDisable = ZNetView.m_forceDisableInit;
            ZNetView.m_forceDisableInit = true;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, pos, rot, holder.transform);
            }
            finally
            {
                ZNetView.m_forceDisableInit = prevDisable;
            }

            if (clone == null)
            {
                return null;
            }

            clone.hideFlags = HideFlags.HideAndDontSave;
            StripAllNonVisualComponents(clone);
            return clone;
        }

        private static void SpawnZeroZdoVfxBurst(string prefabName, Vector3 pos, float lifetimeSeconds)
        {
            if (GUIManager.IsHeadless() || (ZNet.instance != null && ZNet.instance.IsDedicated()))
            {
                return;
            }

            GameObject? vfx = InstantiateZeroZdoPrefab(prefabName, pos, Quaternion.identity);
            if (vfx == null)
            {
                return;
            }

            vfx.transform.SetParent(null, worldPositionStays: true);
            vfx.SetActive(true);
            UnityEngine.Object.Destroy(vfx, Math.Max(0.5f, lifetimeSeconds));
        }

        private static void SpawnProceduralBurstParticles(Vector3 pos, Color colorA, Color colorB, float lifetimeSeconds)
        {
            if (GUIManager.IsHeadless() || (ZNet.instance != null && ZNet.instance.IsDedicated()))
            {
                return;
            }

            var burstGo = new GameObject("ValheimTTT_SabotageBurst");
            burstGo.hideFlags = HideFlags.HideAndDontSave;
            burstGo.transform.position = pos;

            var ps = burstGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 1.4f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.9f, 2.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.44f);
            main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);
            main.gravityModifier = -0.15f;
            main.maxParticles = 64;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 40f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.55f;

            ApplyParticleMaterial(burstGo);
            ps.Play();
            UnityEngine.Object.Destroy(burstGo, Math.Max(0.5f, lifetimeSeconds));
        }

        private static void ApplyParticleMaterial(GameObject go)
        {
            if (_sharedParticleMaterial == null)
            {
                Shader? shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (shader != null)
                {
                    _sharedParticleMaterial = new Material(shader);
                    _sharedParticleMaterial.hideFlags = HideFlags.HideAndDontSave;
                }
            }

            if (_sharedParticleMaterial != null)
            {
                ParticleSystemRenderer? renderer = go.GetComponent<ParticleSystemRenderer>();
                if (renderer != null)
                {
                    renderer.sharedMaterial = _sharedParticleMaterial;
                }
            }
        }

        private static void StripAllNonVisualComponents(GameObject root)
        {
            StripImmediate<PrivateArea>(root);
            StripImmediate<CraftingStation>(root);
            StripImmediate<Container>(root);
            StripImmediate<Fermenter>(root);
            StripImmediate<RandomMaterialValues>(root);
            StripImmediate<MaterialVariation>(root);
            StripImmediate<StaticPhysics>(root);
            StripImmediate<TimedDestruction>(root);
            StripImmediate<EffectArea>(root);
            StripImmediate<CinderSpawner>(root);
            StripImmediate<Fireplace>(root);
            StripImmediate<SmokeSpawner>(root);
            StripImmediate<Piece>(root);
            StripImmediate<WearNTear>(root);
            StripImmediate<ItemDrop>(root);
            StripImmediate<Character>(root);
            StripImmediate<BaseAI>(root);
            StripImmediate<ZSyncTransform>(root);
            StripImmediate<ZSyncAnimation>(root);
            StripImmediate<ZNetView>(root);
            StripImmediate<Collider>(root);
            StripImmediate<Rigidbody>(root);
        }

        private static void StripImmediate<T>(GameObject root) where T : Component
        {
            T[] comps = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                if (comps[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(comps[i]);
                }
            }
        }
    }
}
