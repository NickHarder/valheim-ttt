using System;
using System.Collections;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Arena;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.UI;

namespace ValheimTTT.Death
{
    /// <summary>
    /// Interactive TTT corpse component implementing all 3 Valheim 1.0 Hoverable methods
    /// plus Interactable for public (E) vs covert (LeftAlt+E) corpse inspection,
    /// Traitor booby-trap warnings, and tactical drag ([H]) / Hel's Shroud bag ([J]).
    /// </summary>
    public sealed class TttCorpseComponent : MonoBehaviour, Hoverable, Interactable
    {
        private const float RagdollSleepDelaySeconds = 2.5f;
        private const float CorpseDragMaxRangeMeters = 2.8f;
        private const float CorpseDragTetherRangeMeters = 4.5f;
        private const float CorpseDragForwardOffsetMeters = 1.6f;
        private const float CorpseDragSendIntervalSeconds = 0.125f; // 8 Hz
        private const float CorpseBagMaxRangeMeters = 4.5f;
        private const float LedgeFloorCheckOriginOffsetY = 0.4f;
        private const float LedgeFloorCheckDepthMeters = 1.8f;
        private const float FallingSyncIntervalSeconds = 0.10f;
        private const float MaxFallingSyncSeconds = 6.0f;
        public const float UnconfirmedProximityHighlightRadiusMeters = 3.8f;

        private static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color UnconfirmedWarmAmberHighlight = new Color(0.62f, 0.36f, 0.08f, 1.0f);
        private static readonly RaycastHit[] LedgeFloorHits = new RaycastHit[8];

        /// <summary>
        /// Populated ONLY for Traitors from server-unicast OnTraitorHazardHintsReceived.
        /// Never written to ZDOs and never populated for Innocents or Detectives.
        /// </summary>
        public static readonly HashSet<int> TraitorKnownTrappedCorpses = new HashSet<int>();

        internal static readonly List<TttCorpseComponent> ActiveCorpses = new List<TttCorpseComponent>();
        private static TttCorpseTacticalManager? _tacticalManager;
        private static bool _eventsWired;

        private ZNetView? _nview;
        private Rigidbody[]? _cachedRigidbodies;
        private Renderer[]? _cachedRenderers;
        private MaterialPropertyBlock? _proximityMpb;
        private BoxCollider? _hoverProxyCollider;
        private bool _proximityHighlightApplied;
        private int _cachedCorpseUid;
        private float _spawnTime;
        private bool _bodiesPutToSleep;
        private bool _isFallingToVoid;
        private bool _crimeSceneDressed;
        private Coroutine? _fallingSyncCoroutine;

        public static bool LocalCarryingBaggedCorpse { get; private set; }

        public int CorpseUid => ResolveCorpseUid();
        public bool IsFallingToVoid => _isFallingToVoid;

        public bool IsConfirmed
        {
            get
            {
                ZDO? zdo = GetValidZdo();
                return zdo != null && zdo.GetBool(TttZdoKeys.CorpseConfirmed, false);
            }
        }

        public static void WireClientEvents()
        {
            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnTraitorHazardHintsReceived += HandleTraitorHazardHints;
            UnicastRpcBus.OnRoundStateReceived += HandleRoundStateReceived;
            TttCorpsePrefab.WireClientEvents();
            SilentDeathPatches.WireClientEvents();
        }

        public static void ClearTraitorHazardHints()
        {
            TraitorKnownTrappedCorpses.Clear();
        }

        public static void ResetLocalTacticalState()
        {
            TraitorKnownTrappedCorpses.Clear();
            LocalCarryingBaggedCorpse = false;
            _tacticalManager?.ResetState();
            TttValheimTwistsRuntime.ClearCorpseCrimeSceneDressing();
        }

        public static void WakeCorpsesNear(Vector3 pos, float radius)
        {
            if (radius <= 0f || ActiveCorpses.Count == 0)
            {
                return;
            }

            float radiusSq = radius * radius;
            for (int i = ActiveCorpses.Count - 1; i >= 0; i--)
            {
                TttCorpseComponent? corpse = ActiveCorpses[i];
                if (corpse == null)
                {
                    ActiveCorpses.RemoveAt(i);
                    continue;
                }

                if ((corpse.transform.position - pos).sqrMagnitude <= radiusSq)
                {
                    corpse.WakeRagdollForFall();
                }
            }
        }

        private void WakeRagdollForFall()
        {
            _bodiesPutToSleep = false;
            _spawnTime = Time.time;

            if (_cachedRigidbodies != null)
            {
                for (int i = 0; i < _cachedRigidbodies.Length; i++)
                {
                    Rigidbody rb = _cachedRigidbodies[i];
                    if (rb != null)
                    {
                        rb.isKinematic = false;
                        rb.useGravity = true;
                        rb.WakeUp();
                    }
                }
            }
        }

        private Rigidbody? FindPelvisRigidbody()
        {
            if (_cachedRigidbodies == null || _cachedRigidbodies.Length == 0)
            {
                return null;
            }

            Rigidbody? first = null;
            for (int i = 0; i < _cachedRigidbodies.Length; i++)
            {
                Rigidbody rb = _cachedRigidbodies[i];
                if (rb == null)
                {
                    continue;
                }

                if (first == null)
                {
                    first = rb;
                }

                string boneName = rb.name;
                if (!string.IsNullOrEmpty(boneName) &&
                    (boneName.IndexOf("Hip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     boneName.IndexOf("Pelvis", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return rb;
                }
            }

            return first;
        }

        private void SettleRagdollBodies()
        {
            _bodiesPutToSleep = true;
            if (_cachedRigidbodies == null || _cachedRigidbodies.Length == 0)
            {
                return;
            }

            Rigidbody? pelvisRb = FindPelvisRigidbody();
            Vector3 pelvisPosBeforeLock = pelvisRb != null ? pelvisRb.position : transform.position;

            for (int i = 0; i < _cachedRigidbodies.Length; i++)
            {
                Rigidbody rb = _cachedRigidbodies[i];
                if (rb != null)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.isKinematic = true;
                    rb.Sleep();
                }
            }

            if (pelvisRb != null)
            {
                Vector3 offset = pelvisPosBeforeLock - transform.position;
                if (offset.sqrMagnitude > 1.2f * 1.2f)
                {
                    Vector3 targetPos = transform.position + Vector3.up * 0.15f;
                    Vector3 correction = targetPos - pelvisPosBeforeLock;
                    int childCount = transform.childCount;
                    if (childCount > 0)
                    {
                        for (int i = 0; i < childCount; i++)
                        {
                            Transform child = transform.GetChild(i);
                            if (child != null)
                            {
                                child.position += correction;
                            }
                        }
                    }
                    else
                    {
                        pelvisRb.position = targetPos;
                    }
                }
            }
        }

        public static TttCorpseComponent? FindByCorpseUid(int corpseUid)
        {
            if (corpseUid <= 0)
            {
                return null;
            }

            for (int i = ActiveCorpses.Count - 1; i >= 0; i--)
            {
                TttCorpseComponent? c = ActiveCorpses[i];
                if (c == null)
                {
                    ActiveCorpses.RemoveAt(i);
                    continue;
                }

                if (c.ResolveCorpseUid() == corpseUid)
                {
                    return c;
                }
            }

            return null;
        }

        private static void HandleTraitorHazardHints(int[]? trappedCorpseUids, int[]? riggedWeaponUids)
        {
            TraitorKnownTrappedCorpses.Clear();
            if (CorpseInspectModal.LocalPlayerRole != TttRole.Traitor || trappedCorpseUids == null)
            {
                return;
            }

            for (int i = 0; i < trappedCorpseUids.Length; i++)
            {
                if (trappedCorpseUids[i] > 0)
                {
                    TraitorKnownTrappedCorpses.Add(trappedCorpseUids[i]);
                }
            }
        }

        private static void HandleRoundStateReceived(RoundStatePacket pkt)
        {
            if (pkt != null && (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep))
            {
                ResetLocalTacticalState();
            }
        }

        private static void EnsureTacticalManager()
        {
            if (_tacticalManager != null || GUIManager.IsHeadless())
            {
                return;
            }

            var go = new GameObject("ValheimTTT_CorpseTacticalManager");
            DontDestroyOnLoad(go);
            _tacticalManager = go.AddComponent<TttCorpseTacticalManager>();
        }

        public void Initialize(int corpseUid)
        {
            _cachedCorpseUid = corpseUid;
        }

        public void SnapRootPosition(Vector3 targetPos)
        {
            transform.position = targetPos;
            if (_bodiesPutToSleep || _cachedRigidbodies == null)
            {
                return;
            }

            for (int i = 0; i < _cachedRigidbodies.Length; i++)
            {
                Rigidbody rb = _cachedRigidbodies[i];
                if (rb != null && !rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
            }
        }

        private void Awake()
        {
            _nview = GetComponent<ZNetView>();
            _cachedRigidbodies = GetComponentsInChildren<Rigidbody>(includeInactive: true);
            _spawnTime = Time.time;

            WireClientEvents();
            EnsureTacticalManager();

            // Safety net in case a Ragdoll component survived prefab cloning.
            Ragdoll? strayRagdoll = GetComponent<Ragdoll>();
            if (strayRagdoll != null)
            {
                DestroyImmediate(strayRagdoll);
            }

            EnsureUnconfirmedHoverProxy();
        }

        private void EnsureUnconfirmedHoverProxy()
        {
            if (_hoverProxyCollider != null)
            {
                return;
            }

            var proxyGo = new GameObject("TTT_CorpseHoverProxy");
            proxyGo.hideFlags = HideFlags.HideAndDontSave;
            int pieceLayer = LayerMask.NameToLayer("piece");
            proxyGo.layer = pieceLayer >= 0 ? pieceLayer : 0;
            proxyGo.transform.SetParent(transform, worldPositionStays: false);
            proxyGo.transform.localPosition = Vector3.zero;
            proxyGo.transform.localRotation = Quaternion.identity;
            proxyGo.transform.localScale = Vector3.one;

            BoxCollider col = proxyGo.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.35f, 0f);
            col.size = new Vector3(1.1f, 0.8f, 1.1f);
            _hoverProxyCollider = col;
        }

        private void OnEnable()
        {
            if (!ActiveCorpses.Contains(this))
            {
                ActiveCorpses.Add(this);
            }

            if (!_crimeSceneDressed && !GUIManager.IsHeadless())
            {
                _crimeSceneDressed = true;
                TttValheimTwistsRuntime.SpawnCorpseCrimeSceneDressing(transform.position);
            }
        }

        public void StartLedgeFallSync(Vector3 startPos)
        {
            if (_isFallingToVoid)
            {
                return;
            }

            _isFallingToVoid = true;
            _bodiesPutToSleep = false;
            transform.position = startPos;

            if (_cachedRigidbodies != null)
            {
                for (int i = 0; i < _cachedRigidbodies.Length; i++)
                {
                    Rigidbody rb = _cachedRigidbodies[i];
                    if (rb != null)
                    {
                        rb.isKinematic = false;
                        rb.useGravity = true;
                        rb.WakeUp();
                    }
                }
            }

            if (_fallingSyncCoroutine != null)
            {
                StopCoroutine(_fallingSyncCoroutine);
            }

            _fallingSyncCoroutine = StartCoroutine(FallingSyncCoroutine(startPos));
        }

        private IEnumerator FallingSyncCoroutine(Vector3 startPos)
        {
            int corpseUid = ResolveCorpseUid();
            if (corpseUid <= 0)
            {
                _isFallingToVoid = false;
                _fallingSyncCoroutine = null;
                yield break;
            }

            float arenaY = SkyArenaManager.Instance.IsArenaLoaded
                ? SkyArenaManager.Instance.GetArenaCenter().y
                : (TttConfig.Instance?.ArenaElevationY.Value ?? TttConstants.ArenaElevationY);
            float voidKillY = arenaY - TttConstants.VoidKillPlaneOffset;

            Rigidbody? primaryRb = null;
            if (_cachedRigidbodies != null)
            {
                for (int i = 0; i < _cachedRigidbodies.Length; i++)
                {
                    if (_cachedRigidbodies[i] != null)
                    {
                        primaryRb = _cachedRigidbodies[i];
                        break;
                    }
                }
            }

            Vector3 lastSentPos = startPos;
            Vector3 fallbackPos = startPos;
            float fallbackVelY = 0f;
            float elapsed = 0f;
            float settledSeconds = 0f;
            bool rbMoved = false;
            var wait = new WaitForSeconds(FallingSyncIntervalSeconds);

            while (elapsed < MaxFallingSyncSeconds && this != null && gameObject != null)
            {
                yield return wait;
                elapsed += FallingSyncIntervalSeconds;

                if (SilentDeathPatches.LocalRoundPhase != RoundPhase.Active ||
                    ZNet.instance == null ||
                    ZRoutedRpc.instance == null)
                {
                    break;
                }

                Vector3 currentPos;
                if (primaryRb != null)
                {
                    Vector3 rbPos = primaryRb.position;
                    if (!rbMoved && (startPos.y - rbPos.y) > 0.08f)
                    {
                        rbMoved = true;
                    }

                    if (rbMoved || elapsed <= 0.25f)
                    {
                        currentPos = rbPos;
                    }
                    else
                    {
                        // Fallback vertical gravity integration if ragdoll bones stayed frozen/blocked on client.
                        fallbackVelY += Physics.gravity.y * FallingSyncIntervalSeconds;
                        fallbackPos.y += fallbackVelY * FallingSyncIntervalSeconds;
                        transform.position = fallbackPos;
                        currentPos = fallbackPos;
                    }
                }
                else
                {
                    fallbackVelY += Physics.gravity.y * FallingSyncIntervalSeconds;
                    fallbackPos.y += fallbackVelY * FallingSyncIntervalSeconds;
                    transform.position = fallbackPos;
                    currentPos = fallbackPos;
                }

                if (currentPos.y < voidKillY)
                {
                    float disposalY = Mathf.Min(currentPos.y, voidKillY - 1.0f);
                    UnicastRpcBus.SendCorpseTactical(
                        CorpseTacticalAction.DragMove,
                        corpseUid,
                        currentPos.x,
                        disposalY,
                        currentPos.z);
                    break;
                }

                UnicastRpcBus.SendCorpseTactical(
                    CorpseTacticalAction.DragMove,
                    corpseUid,
                    currentPos.x,
                    currentPos.y,
                    currentPos.z);

                if ((currentPos - lastSentPos).sqrMagnitude < 0.0025f && elapsed >= 0.35f)
                {
                    settledSeconds += FallingSyncIntervalSeconds;
                    if (settledSeconds >= 0.45f)
                    {
                        break;
                    }
                }
                else
                {
                    settledSeconds = 0f;
                }

                lastSentPos = currentPos;
            }

            _isFallingToVoid = false;
            _fallingSyncCoroutine = null;
            _spawnTime = Time.time;
        }

        private void OnDisable()
        {
            if (_fallingSyncCoroutine != null)
            {
                StopCoroutine(_fallingSyncCoroutine);
                _fallingSyncCoroutine = null;
            }
            _isFallingToVoid = false;
            ActiveCorpses.Remove(this);
        }

        private void OnDestroy()
        {
            _isFallingToVoid = false;
            _fallingSyncCoroutine = null;
            ActiveCorpses.Remove(this);
        }

        private void Update()
        {
            if (_isFallingToVoid)
            {
                return;
            }
            if (!_bodiesPutToSleep && Time.time - _spawnTime >= RagdollSleepDelaySeconds)
            {
                SettleRagdollBodies();
            }

            // Sync authoritative server-side [H] drag position updates onto remote clients.
            ZDO? zdo = GetValidZdo();
            if (zdo != null)
            {
                Vector3 zdoPos = zdo.GetPosition();
                float sqrDist = (transform.position - zdoPos).sqrMagnitude;
                if (sqrDist > 0.0025f)
                {
                    if (sqrDist > 2.25f)
                    {
                        SnapRootPosition(zdoPos);
                    }
                    else
                    {
                        transform.position = Vector3.Lerp(transform.position, zdoPos, Mathf.Clamp01(Time.deltaTime * 16f));
                    }
                }
            }

            UpdateUnconfirmedHoverProxyAndHighlight();
        }

        private void UpdateUnconfirmedHoverProxyAndHighlight()
        {
            bool confirmed = IsConfirmed;
            if (_hoverProxyCollider != null && _hoverProxyCollider.enabled == confirmed)
            {
                _hoverProxyCollider.enabled = !confirmed;
            }

            if (GUIManager.IsHeadless())
            {
                return;
            }

            bool shouldHighlight = false;
            if (!confirmed &&
                !SilentDeathPatches.IsLocalPlayerSpectating &&
                !SilentDeathPatches.IsLocalDeathPending)
            {
                Player? local = Player.m_localPlayer;
                if (local != null && !local.IsDead())
                {
                    float maxSq = UnconfirmedProximityHighlightRadiusMeters * UnconfirmedProximityHighlightRadiusMeters;
                    shouldHighlight = (local.transform.position - transform.position).sqrMagnitude <= maxSq;
                }
            }

            if (!shouldHighlight)
            {
                if (_proximityHighlightApplied)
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

            _proximityMpb ??= new MaterialPropertyBlock();
            float pulse = 0.60f + 0.40f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.8f));
            Color glow = UnconfirmedWarmAmberHighlight * pulse;

            for (int i = 0; i < _cachedRenderers.Length; i++)
            {
                Renderer? r = _cachedRenderers[i];
                if (r == null || r is ParticleSystemRenderer)
                {
                    continue;
                }

                r.GetPropertyBlock(_proximityMpb);
                _proximityMpb.SetColor(EmissionColorPropId, glow);
                r.SetPropertyBlock(_proximityMpb);
            }

            _proximityHighlightApplied = true;
        }

        private void ClearProximityHighlight()
        {
            _proximityHighlightApplied = false;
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

        public string GetHoverText()
        {
            ZDO? zdo = GetValidZdo();
            bool confirmed = zdo != null && zdo.GetBool(TttZdoKeys.CorpseConfirmed, false);
            int corpseUid = ResolveCorpseUid();

            bool isLiving = !SilentDeathPatches.IsLocalPlayerSpectating && !SilentDeathPatches.IsLocalDeathPending;
            string dragKey = GetDragKeyLabel();
            string bagKey = GetBagKeyLabel();
            string dragLine = isLiving
                ? $"\n[<color=yellow><b>{dragKey}</b></color>] Hold to Drag"
                : string.Empty;
            string bagLine = isLiving
                && CorpseInspectModal.LocalPlayerRole == TttRole.Traitor
                && ShopTransactionService.LocalOwnsCorpseBag
                && !confirmed
                ? $"\n[<color=yellow><b>{bagKey}</b></color>] Bag/Hide Corpse"
                : string.Empty;

            bool showTraitorTrapWarning = CorpseInspectModal.LocalPlayerRole == TttRole.Traitor
                && corpseUid > 0
                && TraitorKnownTrappedCorpses.Contains(corpseUid);

            string trapLine = showTraitorTrapWarning ? "\n<color=#FF4D4D>[BOOBY-TRAPPED]</color>" : string.Empty;

            if (!confirmed)
            {
                bool showCovertHint = CorpseInspectModal.LocalPlayerRole == TttRole.Traitor
                    || SilentDeathPatches.IsLocalPlayerSpectating;
                string covertLine = showCovertHint
                    ? "\n[<color=yellow><b>LeftAlt+E</b></color>] Covert Search"
                    : string.Empty;
                return $"[<color=yellow><b>E</b></color>] Search Body{covertLine}{dragLine}{bagLine}{trapLine}";
            }

            string rawName = zdo!.GetString(TttZdoKeys.ConfirmedName, "Unknown");
            string victimName = TttTextSanitizer.SanitizeRichText(rawName, 64);
            if (string.IsNullOrEmpty(victimName))
            {
                victimName = "Unknown";
            }

            TttRole role = (TttRole)zdo.GetInt(TttZdoKeys.ConfirmedRole, 0);
            string rawCause = zdo.GetString(TttZdoKeys.ConfirmedCause, "Unknown");
            string cause = TttTextSanitizer.SanitizeRichText(rawCause, 80);
            if (string.IsNullOrEmpty(cause))
            {
                cause = "Unknown";
            }

            string roleText = FormatRoleBadge(role);
            return $"{victimName} ({roleText})\nCause: {cause}\n[<color=yellow><b>E</b></color>] Inspect Body{dragLine}{trapLine}";
        }

        public string GetHoverName()
        {
            ZDO? zdo = GetValidZdo();
            bool confirmed = zdo != null && zdo.GetBool(TttZdoKeys.CorpseConfirmed, false);

            if (!confirmed)
            {
                return "Unidentified Body";
            }

            string rawName = zdo!.GetString(TttZdoKeys.ConfirmedName, "Unknown");
            string victimName = TttTextSanitizer.SanitizeRichText(rawName, 64);
            if (string.IsNullOrEmpty(victimName))
            {
                victimName = "Unknown";
            }

            TttRole role = (TttRole)zdo.GetInt(TttZdoKeys.ConfirmedRole, 0);
            return $"{victimName}'s Body ({role})";
        }

        public float GetHoverOffset()
        {
            return 0.5f;
        }

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || user == null || user != Player.m_localPlayer)
            {
                return false;
            }

            if (SilentDeathPatches.IsLocalPlayerSpectating || SilentDeathPatches.IsLocalDeathPending)
            {
                return false;
            }

            int corpseUid = ResolveCorpseUid();
            if (corpseUid <= 0)
            {
                return false;
            }

            bool covert = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.LeftControl);
            UnicastRpcBus.SendSearchCorpse(corpseUid, covert);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item)
        {
            return false;
        }

        private ZDO? GetValidZdo()
        {
            if (_nview == null)
            {
                _nview = GetComponent<ZNetView>();
            }

            return _nview != null && _nview.IsValid() ? _nview.GetZDO() : null;
        }

        private int ResolveCorpseUid()
        {
            ZDO? zdo = GetValidZdo();
            if (zdo != null)
            {
                int zdoUid = zdo.GetInt(TttZdoKeys.CorpseUid, 0);
                if (zdoUid > 0)
                {
                    _cachedCorpseUid = zdoUid;
                }
            }

            return _cachedCorpseUid;
        }

        private static string GetDragKeyLabel()
        {
            string? raw = TttConfig.Instance?.CorpseDragKey.Value;
            string sanitized = TttTextSanitizer.SanitizeRichText(raw, 20);
            return string.IsNullOrWhiteSpace(sanitized) ? "H" : sanitized.ToUpperInvariant();
        }

        private static string GetBagKeyLabel()
        {
            string? raw = TttConfig.Instance?.CorpseBagKey.Value;
            string sanitized = TttTextSanitizer.SanitizeRichText(raw, 20);
            return string.IsNullOrWhiteSpace(sanitized) ? "J" : sanitized.ToUpperInvariant();
        }

        private static string FormatRoleBadge(TttRole role)
        {
            return role switch
            {
                TttRole.Innocent => "<color=#4CFF4C>Innocent</color>",
                TttRole.Detective => "<color=#4DA6FF>Detective</color>",
                TttRole.Traitor => "<color=#FF4D4D>Traitor</color>",
                TttRole.Jester => "<color=#FF66CC>Jester</color>",
                TttRole.Glitch => "<color=#FFA64D>Glitch</color>",
                TttRole.Phantom => "<color=#9B7BFF>Phantom</color>",
                TttRole.Infected => "<color=#55FF66>INFECTED</color>",
                TttRole.Hunter => "<color=#CC66FF>HUNTER</color>",
                TttRole.Swapper => "<color=#E066FF>Swapper</color>",
                TttRole.Deputy => "<color=#55B8FF>Deputy</color>",
                TttRole.Jackal => "<color=#1CE8B5>Jackal</color>",
                TttRole.Medium => "<color=#8A7CFF>Medium</color>",
                _ => "<color=#CCCCCC>Unknown</color>"
            };
        }

        /// <summary>
        /// Single client-side manager handling corpse drag ([H]) and Hel's Shroud bag ([J])
        /// so N corpses on the arena never run N redundant per-frame input checks.
        /// </summary>
        private sealed class TttCorpseTacticalManager : MonoBehaviour
        {
            private int _draggingCorpseUid;
            private float _nextDragSendTime;
            private bool _hasBaggedCorpse;
            private int _baggedCorpseUid;
            private float _bagRequestTime;
            private GUIStyle? _corpsePromptStyle;

            public void ResetState()
            {
                _draggingCorpseUid = 0;
                _nextDragSendTime = 0f;
                _hasBaggedCorpse = false;
                _baggedCorpseUid = 0;
                _bagRequestTime = 0f;
            }

            private void OnGUI()
            {
                if (GUIManager.IsHeadless()
                    || !SilentDeathPatches.IsTttSessionActive
                    || SilentDeathPatches.IsLocalPlayerSpectating
                    || SilentDeathPatches.IsLocalDeathPending
                    || SilentDeathPatches.LocalRoundPhase != RoundPhase.Active
                    || TttHudOverlay.IsRoleRevealBannerActive)
                {
                    return;
                }

                if (Event.current == null || Event.current.type != EventType.Repaint)
                {
                    return;
                }

                if (ActiveCorpses.Count == 0 || IsUiBlockingInput())
                {
                    return;
                }

                Player? local = Player.m_localPlayer;
                Camera? cam = Utils.GetMainCamera();
                if (local == null || local.IsDead() || cam == null)
                {
                    return;
                }

                if (_corpsePromptStyle == null)
                {
                    _corpsePromptStyle = new GUIStyle(GUI.skin.label)
                    {
                        alignment = TextAnchor.MiddleCenter,
                        fontSize = 14,
                        fontStyle = FontStyle.Bold,
                        richText = true
                    };
                }

                float maxDistSq = UnconfirmedProximityHighlightRadiusMeters * UnconfirmedProximityHighlightRadiusMeters;
                Vector3 playerPos = local.transform.position;
                TttCorpseComponent? nearest = null;
                float nearestDistSq = maxDistSq;

                for (int i = ActiveCorpses.Count - 1; i >= 0; i--)
                {
                    TttCorpseComponent? corpse = ActiveCorpses[i];
                    if (corpse == null)
                    {
                        ActiveCorpses.RemoveAt(i);
                        continue;
                    }

                    if (corpse.IsConfirmed)
                    {
                        continue;
                    }

                    float dSq = (corpse.transform.position - playerPos).sqrMagnitude;
                    if (dSq <= nearestDistSq)
                    {
                        nearestDistSq = dSq;
                        nearest = corpse;
                    }
                }

                if (nearest == null)
                {
                    return;
                }

                Vector3 worldPromptPos = nearest.transform.position + Vector3.up * 0.75f;
                Vector3 screenPos = cam.WorldToScreenPoint(worldPromptPos);
                if (screenPos.z <= 0.1f)
                {
                    return;
                }

                Matrix4x4 prevMatrix = TttUiScale.BeginGuiScale(out _, out _, out float scale);
                try
                {
                    float guiX = screenPos.x / scale;
                    float guiY = (Screen.height - screenPos.y) / scale;
                    Rect rect = new Rect(guiX - 110f, guiY - 14f, 220f, 28f);
                    Color prev = GUI.color;
                    GUI.color = new Color(0f, 0f, 0f, 0.80f);
                    GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), "[E] Search Body", _corpsePromptStyle);
                    GUI.color = new Color(1.0f, 0.86f, 0.42f, 1.0f);
                    GUI.Label(rect, "[E] Search Body", _corpsePromptStyle);
                    GUI.color = prev;
                }
                finally
                {
                    TttUiScale.EndGuiScale(prevMatrix);
                }
            }

            private void Update()
            {
                if (!SilentDeathPatches.IsTttSessionActive
                    || SilentDeathPatches.IsLocalPlayerSpectating
                    || SilentDeathPatches.IsLocalDeathPending
                    || SilentDeathPatches.LocalRoundPhase != RoundPhase.Active)
                {
                    _draggingCorpseUid = 0;
                    return;
                }

                Player? local = Player.m_localPlayer;
                GameCamera? cam = GameCamera.instance;
                if (local == null || cam == null || IsUiBlockingInput())
                {
                    _draggingCorpseUid = 0;
                    return;
                }

                // Reconcile optimistic bag state if server rejected BagHide (corpse stayed alive).
                if (_hasBaggedCorpse
                    && _baggedCorpseUid > 0
                    && Time.unscaledTime - _bagRequestTime >= 0.65f
                    && FindByCorpseUid(_baggedCorpseUid) != null)
                {
                    _hasBaggedCorpse = false;
                    _baggedCorpseUid = 0;
                    LocalCarryingBaggedCorpse = false;
                }

                HandleCorpseDrag(local, cam);
                HandleCorpseBag(local, cam);
            }

            private void HandleCorpseDrag(Player local, GameCamera cam)
            {
                KeyCode dragKey = TttConfig.Instance?.CorpseDragKeyCode ?? KeyCode.H;
                if (!Input.GetKey(dragKey))
                {
                    _draggingCorpseUid = 0;
                    return;
                }

                if (_draggingCorpseUid <= 0)
                {
                    TttCorpseComponent? target = FindAimedCorpse(local, cam, CorpseDragMaxRangeMeters, unconfirmedOnly: false);
                    if (target == null)
                    {
                        return;
                    }

                    _draggingCorpseUid = target.CorpseUid;
                }

                if (_draggingCorpseUid <= 0)
                {
                    return;
                }

                TttCorpseComponent? active = FindByCorpseUid(_draggingCorpseUid);
                if (active == null
                    || (active.transform.position - local.transform.position).sqrMagnitude
                       > CorpseDragTetherRangeMeters * CorpseDragTetherRangeMeters)
                {
                    _draggingCorpseUid = 0;
                    return;
                }

                if (Time.unscaledTime < _nextDragSendTime)
                {
                    return;
                }

                _nextDragSendTime = Time.unscaledTime + CorpseDragSendIntervalSeconds;

                Vector3 forward = cam.transform.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 0.0001f)
                {
                    forward = local.transform.forward;
                    forward.y = 0f;
                }

                forward.Normalize();
                Vector3 targetPos = local.transform.position + forward * CorpseDragForwardOffsetMeters + Vector3.up * 0.25f;
                SendDragMove(local, active, targetPos);
            }

            private void SendDragMove(Player local, TttCorpseComponent active, Vector3 targetPos)
            {
                int corpseUid = active.CorpseUid;
                if (corpseUid <= 0)
                {
                    return;
                }

                bool hasSolidFloor = TryFindSolidArenaFloorBelow(
                    targetPos + Vector3.up * LedgeFloorCheckOriginOffsetY,
                    LedgeFloorCheckDepthMeters,
                    local.transform,
                    active.transform,
                    out RaycastHit groundHit);

                if (hasSolidFloor)
                {
                    targetPos.y = groundHit.point.y + 0.15f;
                    UnicastRpcBus.SendCorpseTactical(
                        CorpseTacticalAction.DragMove,
                        corpseUid,
                        targetPos.x,
                        targetPos.y,
                        targetPos.z);
                    return;
                }

                // No solid arena floor beneath the dragged corpse: push it over the ledge,
                // release tether, unfreeze ragdoll rigidbodies, and stream falling coords to server.
                UnicastRpcBus.SendCorpseTactical(
                    CorpseTacticalAction.DragMove,
                    corpseUid,
                    targetPos.x,
                    targetPos.y,
                    targetPos.z);
                _draggingCorpseUid = 0;
                active.StartLedgeFallSync(targetPos);
            }

            private static bool TryFindSolidArenaFloorBelow(
                Vector3 origin,
                float maxDepth,
                Transform localRoot,
                Transform corpseRoot,
                out RaycastHit bestHit)
            {
                bestHit = default;
                int hitCount = Physics.RaycastNonAlloc(
                    origin,
                    Vector3.down,
                    LedgeFloorHits,
                    maxDepth,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);

                float closestDist = float.MaxValue;
                bool found = false;
                for (int i = 0; i < hitCount; i++)
                {
                    RaycastHit hit = LedgeFloorHits[i];
                    Collider? col = hit.collider;
                    if (col == null)
                    {
                        continue;
                    }

                    Transform tf = col.transform;
                    if ((localRoot != null && (tf == localRoot || tf.IsChildOf(localRoot))) ||
                        (corpseRoot != null && (tf == corpseRoot || tf.IsChildOf(corpseRoot))))
                    {
                        continue;
                    }

                    if (hit.distance < closestDist)
                    {
                        closestDist = hit.distance;
                        bestHit = hit;
                        found = true;
                    }
                }

                return found;
            }

            private void HandleCorpseBag(Player local, GameCamera cam)
            {
                if (CorpseInspectModal.LocalPlayerRole != TttRole.Traitor)
                {
                    return;
                }

                KeyCode bagKey = TttConfig.Instance?.CorpseBagKeyCode ?? KeyCode.J;
                if (!Input.GetKeyDown(bagKey))
                {
                    return;
                }

                if (!_hasBaggedCorpse)
                {
                    if (!ShopTransactionService.LocalOwnsCorpseBag)
                    {
                        return;
                    }

                    TttCorpseComponent? aimedUnconfirmed = FindAimedCorpse(local, cam, CorpseBagMaxRangeMeters, unconfirmedOnly: true);
                    if (aimedUnconfirmed != null)
                    {
                        int uid = aimedUnconfirmed.CorpseUid;
                        if (uid > 0)
                        {
                            Vector3 pos = aimedUnconfirmed.transform.position;
                            UnicastRpcBus.SendCorpseTactical(CorpseTacticalAction.BagHide, uid, pos.x, pos.y, pos.z);
                            _hasBaggedCorpse = true;
                            _baggedCorpseUid = uid;
                            _bagRequestTime = Time.unscaledTime;
                            _draggingCorpseUid = 0;
                            LocalCarryingBaggedCorpse = true;
                            TttHudOverlay.NotifyToast($"Corpse bagged in Hel's Shroud — Press [{GetBagKeyLabel()}] to dump", 3.5f);
                        }
                    }

                    return;
                }

                Vector3 dumpPos = local.transform.position;
                UnicastRpcBus.SendCorpseTactical(CorpseTacticalAction.BagDump, 0, dumpPos.x, dumpPos.y, dumpPos.z);
                _hasBaggedCorpse = false;
                _baggedCorpseUid = 0;
                LocalCarryingBaggedCorpse = false;
                TttHudOverlay.NotifyToast("Corpse dumped from Shroud", 3.0f);
            }

            private static TttCorpseComponent? FindAimedCorpse(Player local, GameCamera cam, float maxRange, bool unconfirmedOnly)
            {
                Transform camTf = cam.transform;
                float maxRangeSq = maxRange * maxRange;

                if (Physics.Raycast(camTf.position, camTf.forward, out RaycastHit hit, maxRange + 1.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
                {
                    TttCorpseComponent? hitCorpse = hit.collider != null
                        ? hit.collider.GetComponentInParent<TttCorpseComponent>()
                        : null;
                    if (hitCorpse != null
                        && hitCorpse.CorpseUid > 0
                        && (!unconfirmedOnly || !hitCorpse.IsConfirmed)
                        && (hitCorpse.transform.position - local.transform.position).sqrMagnitude <= maxRangeSq)
                    {
                        return hitCorpse;
                    }
                }

                // Fallback aim-cone check for flat ragdoll limbs that miss thin capsule raycasts.
                TttCorpseComponent? best = null;
                float bestDot = 0.72f;
                Vector3 camPos = camTf.position;
                Vector3 camFwd = camTf.forward;
                Vector3 playerPos = local.transform.position;

                for (int i = ActiveCorpses.Count - 1; i >= 0; i--)
                {
                    TttCorpseComponent? c = ActiveCorpses[i];
                    if (c == null)
                    {
                        ActiveCorpses.RemoveAt(i);
                        continue;
                    }

                    if (c.CorpseUid <= 0 || (unconfirmedOnly && c.IsConfirmed))
                    {
                        continue;
                    }

                    Vector3 cPos = c.transform.position;
                    if ((cPos - playerPos).sqrMagnitude > maxRangeSq)
                    {
                        continue;
                    }

                    Vector3 toCorpse = cPos + Vector3.up * 0.25f - camPos;
                    if (toCorpse.sqrMagnitude < 0.0001f)
                    {
                        continue;
                    }

                    float dot = Vector3.Dot(camFwd, toCorpse.normalized);
                    if (dot > bestDot)
                    {
                        bestDot = dot;
                        best = c;
                    }
                }

                return best;
            }

            private static bool IsUiBlockingInput()
            {
                if (CorpseInspectModal.IsOpen
                    || BuyMenuModal.IsOpen
                    || ShopTransactionService.TttArsenalRuntime.IsDefuseModalOpen)
                {
                    return true;
                }

                if (Menu.IsVisible() || Console.IsVisible() || TextInput.IsVisible() || InventoryGui.IsVisible())
                {
                    return true;
                }

                if (Chat.instance != null && Chat.instance.HasFocus())
                {
                    return true;
                }

                return false;
            }
        }
    }
}
