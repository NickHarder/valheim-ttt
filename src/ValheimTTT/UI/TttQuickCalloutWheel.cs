using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;

namespace ValheimTTT.UI
{
    /// <summary>
    /// Hold-to-open 8-option Tactical Quick-Callout Wheel (default Z, Shift+Z for Traitor/Infected Team Radio)
    /// plus incoming 4-second directional banner & world-projected ping marker overlay.
    /// </summary>
    public sealed class TttQuickCalloutWheel : MonoBehaviour
    {
        private const float CalloutBannerDurationSeconds = 4.0f;
        private const float LocalSendCooldownSeconds = 1.0f;
        private const int MaxActiveIncoming = 4;

        private sealed class ActiveCalloutEntry
        {
            public string SenderName = string.Empty;
            public string Message = string.Empty;
            public string ShortLabel = string.Empty;
            public Vector3 WorldPos;
            public bool IsTeamRadio;
            public float ExpireTime;
        }

        private static readonly KeyCode[] NumberHotkeys =
        {
            KeyCode.Alpha1,
            KeyCode.Alpha2,
            KeyCode.Alpha3,
            KeyCode.Alpha4,
            KeyCode.Alpha5,
            KeyCode.Alpha6,
            KeyCode.Alpha7,
            KeyCode.Alpha8
        };

        private static readonly KeyCode[] KeypadHotkeys =
        {
            KeyCode.Keypad1,
            KeyCode.Keypad2,
            KeyCode.Keypad3,
            KeyCode.Keypad4,
            KeyCode.Keypad5,
            KeyCode.Keypad6,
            KeyCode.Keypad7,
            KeyCode.Keypad8
        };

        private static TttQuickCalloutWheel? _instance;
        private static bool _eventsWired;
        private static bool _isOpen;
        private static bool _inputBlocked;
        private static bool _suppressUntilKeyUp;
        private static bool _isTeamRadioMode;
        private static string _lockedTargetName = "someone";
        private static float _nextAllowedSendTime;

        private static readonly List<ActiveCalloutEntry> ActiveCallouts = new List<ActiveCalloutEntry>(MaxActiveIncoming + 1);
        private static readonly GUIContent[] CachedOptionContents = CreateOptionContentCache();
        private static string _cachedOptionTargetName = string.Empty;
        private static bool _optionContentsPopulated;
        private static AudioSource? _pingAudio2D;
        private static AudioClip? _pingClip;

        private GUIStyle? _hubStyle;
        private GUIStyle? _optionStyle;
        private GUIStyle? _optionRadioStyle;
        private GUIStyle? _bannerStyle;
        private GUIStyle? _bannerRadioStyle;
        private GUIStyle? _pingStyle;
        private Texture2D? _hubTex;
        private Texture2D? _goldBorderTex;
        private Texture2D? _optTex;
        private Texture2D? _optHoverTex;
        private Texture2D? _radioTex;
        private Texture2D? _bannerTex;
        private Texture2D? _bannerRadioTex;

        public static bool IsOpen => _isOpen;

        public static void EnsureCreated()
        {
            if (_instance != null)
            {
                return;
            }

            var go = new GameObject("ValheimTTT_QuickCalloutWheel");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<TttQuickCalloutWheel>();
        }

        public static void WireEvents()
        {
            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnQuickCalloutReceived -= DisplayIncomingCallout;
            UnicastRpcBus.OnQuickCalloutReceived += DisplayIncomingCallout;
            UnicastRpcBus.OnRoundStateReceived -= OnRoundStateReceived;
            UnicastRpcBus.OnRoundStateReceived += OnRoundStateReceived;
        }

        public static void Reset()
        {
            CloseWheel();
            _suppressUntilKeyUp = false;
            _lockedTargetName = "someone";
            _isTeamRadioMode = false;
            _nextAllowedSendTime = 0f;
            ActiveCallouts.Clear();
        }

        public static string FormatCalloutText(int calloutId, string? targetName)
        {
            int validId = TttCalloutCatalog.IsValidId(calloutId)
                ? calloutId
                : TttCalloutCatalog.MinId;
            return TttCalloutCatalog.FormatWheelLabel(validId, targetName);
        }

        public static void DisplayIncomingCallout(QuickCalloutPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            // Defense-in-depth: never display team radio callouts to living non-adversaries.
            if (pkt.IsTeamRadio &&
                !TttHudOverlay.CurrentRoundState.LocalIsDead &&
                !TttHudOverlay.LocalRole.IsAdversaryRadioRole())
            {
                return;
            }

            string sender = string.IsNullOrWhiteSpace(pkt.SenderName)
                ? "Viking"
                : TttTextSanitizer.SanitizeRichText(pkt.SenderName, 36);
            string fallbackBody = TttCalloutCatalog.IsValidId(pkt.CalloutId)
                ? TttCalloutCatalog.FormatCalloutBody(pkt.CalloutId, pkt.TargetName)
                : FormatCalloutText(pkt.CalloutId, pkt.TargetName);
            string msg = !string.IsNullOrWhiteSpace(pkt.FormattedMessage)
                ? TttTextSanitizer.SanitizeRichText(pkt.FormattedMessage, 140)
                : fallbackBody;

            var entry = new ActiveCalloutEntry
            {
                SenderName = sender,
                Message = msg,
                ShortLabel = TttCalloutCatalog.GetShortLabel(pkt.CalloutId),
                WorldPos = new Vector3(pkt.PosX, pkt.PosY, pkt.PosZ),
                IsTeamRadio = pkt.IsTeamRadio,
                ExpireTime = Time.unscaledTime + CalloutBannerDurationSeconds
            };

            if (ActiveCallouts.Count >= MaxActiveIncoming)
            {
                ActiveCallouts.RemoveAt(0);
            }

            ActiveCallouts.Add(entry);
            PlayCalloutPingChime(pkt.IsTeamRadio);
        }

        private static void OnRoundStateReceived(RoundStatePacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            if (pkt.LocalIsDead || pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Post)
            {
                CloseWheel();
            }

            if (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep)
            {
                ActiveCallouts.Clear();
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            WireEvents();
        }

        private void OnDestroy()
        {
            CloseWheel();
            DestroyTex(ref _hubTex);
            DestroyTex(ref _goldBorderTex);
            DestroyTex(ref _optTex);
            DestroyTex(ref _optHoverTex);
            DestroyTex(ref _radioTex);
            DestroyTex(ref _bannerTex);
            DestroyTex(ref _bannerRadioTex);
        }

        private static void DestroyTex(ref Texture2D? tex)
        {
            if (tex != null)
            {
                Destroy(tex);
                tex = null;
            }
        }

        private void Update()
        {
            if (!TttSessionGate.IsActiveSession || ZNet.instance == null || Player.m_localPlayer == null)
            {
                if (_isOpen)
                {
                    CloseWheel();
                }

                return;
            }

            KeyCode wheelKey = TttConfig.Instance?.CalloutWheelKeyCode ?? KeyCode.Z;
            bool keyHeld = Input.GetKey(wheelKey);
            if (!keyHeld)
            {
                _suppressUntilKeyUp = false;
            }

            bool alive = !TttHudOverlay.CurrentRoundState.LocalIsDead &&
                         !SilentDeathPatches.IsLocalPlayerSpectating &&
                         !Player.m_localPlayer.IsDead();
            bool blocked = IsBlockedByMenu();

            if (!alive || blocked)
            {
                if (_isOpen)
                {
                    CloseWheel();
                }

                return;
            }

            if (_isOpen)
            {
                if (!keyHeld || Input.GetKeyDown(KeyCode.Escape))
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                    {
                        AnonymityHudPatches.MarkEscapeConsumed();
                        _suppressUntilKeyUp = true;
                    }

                    CloseWheel();
                    return;
                }

                _isTeamRadioMode = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                                   TttHudOverlay.LocalRole.IsAdversaryRadioRole();

                if (Cursor.lockState != CursorLockMode.None || !Cursor.visible)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }

                IReadOnlyList<TttCalloutEntry> entries = TttCalloutCatalog.GetEntries();
                int hotkeyCount = Math.Min(entries.Count, Math.Min(NumberHotkeys.Length, KeypadHotkeys.Length));
                for (int i = 0; i < hotkeyCount; i++)
                {
                    if (Input.GetKeyDown(NumberHotkeys[i]) || Input.GetKeyDown(KeypadHotkeys[i]))
                    {
                        TriggerCallout(entries[i].Id);
                        return;
                    }
                }
            }
            else if (keyHeld && !_suppressUntilKeyUp)
            {
                OpenWheel();
            }
        }

        private static void OpenWheel()
        {
            string reticleTarget = ReticleHealthBracketPatches.CurrentReticleTargetName;
            _lockedTargetName = string.IsNullOrWhiteSpace(reticleTarget)
                ? "someone"
                : TttTextSanitizer.SanitizeRichText(reticleTarget, 36);
            if (string.IsNullOrEmpty(_lockedTargetName))
            {
                _lockedTargetName = "someone";
            }

            _isTeamRadioMode = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                               TttHudOverlay.LocalRole.IsAdversaryRadioRole();
            _isOpen = true;

            if (!_inputBlocked)
            {
                _inputBlocked = true;
                GUIManager.BlockInput(true);
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private static void CloseWheel()
        {
            if (!_isOpen && !_inputBlocked)
            {
                return;
            }

            _isOpen = false;
            if (_inputBlocked)
            {
                _inputBlocked = false;
                GUIManager.BlockInput(false);
            }

            if (ZNet.instance != null && !IsBlockedByMenu())
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private static void TriggerCallout(int calloutId)
        {
            _suppressUntilKeyUp = true;
            CloseWheel();

            float now = Time.unscaledTime;
            if (now < _nextAllowedSendTime)
            {
                return;
            }

            _nextAllowedSendTime = now + LocalSendCooldownSeconds;
            bool radio = _isTeamRadioMode && TttHudOverlay.LocalRole.IsAdversaryRadioRole();
            UnicastRpcBus.SendQuickCalloutToServer(calloutId, _lockedTargetName, radio);
        }

        private static bool IsBlockedByMenu()
        {
            if (Chat.instance != null && Chat.instance.HasFocus())
            {
                return true;
            }

            return Console.IsVisible() ||
                   Menu.IsVisible() ||
                   InventoryGui.IsVisible() ||
                   TextInput.IsVisible() ||
                   Minimap.IsOpen() ||
                   BuyMenuModal.IsOpen ||
                   CorpseInspectModal.IsOpen ||
                   ShopTransactionService.TttArsenalRuntime.IsDefuseModalOpen ||
                   ScoreboardModal.IsPostSummaryInteractive ||
                   TttHostMenuModal.IsOpen;
        }

        private static GUIContent[] CreateOptionContentCache()
        {
            var arr = new GUIContent[TttCalloutCatalog.MaxId];
            for (int i = 0; i < arr.Length; i++)
            {
                arr[i] = new GUIContent();
            }

            return arr;
        }

        private static void EnsureCachedOptionContents(IReadOnlyList<TttCalloutEntry> entries)
        {
            if (_optionContentsPopulated &&
                string.Equals(_cachedOptionTargetName, _lockedTargetName, StringComparison.Ordinal))
            {
                return;
            }

            _cachedOptionTargetName = _lockedTargetName;
            _optionContentsPopulated = true;

            int count = Math.Min(entries.Count, CachedOptionContents.Length);
            for (int i = 0; i < count; i++)
            {
                int calloutId = entries[i].Id;
                CachedOptionContents[i].text =
                    $"<color=#FFE082>[{calloutId}]</color> {TttCalloutCatalog.FormatWheelLabel(calloutId, _lockedTargetName)}";
                CachedOptionContents[i].image = null;
            }
        }

        private void EnsureStyles()
        {
            if (_hubStyle != null)
            {
                return;
            }

            // High-Contrast Obsidian-Oak UI Theme
            _hubTex = TttObsidianOakTheme.CreateSolidTexture(TttObsidianOakTheme.PanelBackground);
            _goldBorderTex = TttObsidianOakTheme.CreateSolidTexture(TttObsidianOakTheme.OuterGoldBorder);
            _optTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.CardWellBackground,
                TttObsidianOakTheme.BronzeBorder);
            _optHoverTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.AmberGoldButton,
                TttObsidianOakTheme.OuterGoldBorder);
            _radioTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.BloodCrimsonButton,
                TttObsidianOakTheme.OuterGoldBorder);
            _bannerTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.PanelBackground,
                TttObsidianOakTheme.BronzeBorder);
            _bannerRadioTex = TttObsidianOakTheme.CreateBorderedTexture(
                TttObsidianOakTheme.BloodCrimsonButton,
                TttObsidianOakTheme.OuterGoldBorder);

            _hubStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                normal = { background = _hubTex, textColor = TttObsidianOakTheme.PrimaryText },
                padding = new RectOffset(8, 8, 8, 8)
            };

            _optionStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                wordWrap = true,
                alignment = TextAnchor.MiddleLeft,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _optTex, textColor = TttObsidianOakTheme.PrimaryText },
                hover = { background = _optHoverTex, textColor = TttObsidianOakTheme.PureWhiteText },
                padding = new RectOffset(34, 8, 6, 6)
            };

            _optionRadioStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                wordWrap = true,
                alignment = TextAnchor.MiddleLeft,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _radioTex, textColor = TttObsidianOakTheme.PureWhiteText },
                hover = { background = _optHoverTex, textColor = TttObsidianOakTheme.PureWhiteText },
                padding = new RectOffset(34, 8, 6, 6)
            };

            _bannerStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _bannerTex, textColor = TttObsidianOakTheme.PrimaryText },
                padding = new RectOffset(14, 14, 6, 6)
            };

            _bannerRadioStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                border = new RectOffset(1, 1, 1, 1),
                normal = { background = _bannerRadioTex, textColor = TttObsidianOakTheme.PureWhiteText },
                padding = new RectOffset(14, 14, 6, 6)
            };

            _pingStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                richText = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = TttObsidianOakTheme.PrimaryText }
            };
        }

        private void OnGUI()
        {
            if (GUIManager.IsHeadless() ||
                !TttSessionGate.IsActiveSession ||
                ZNet.instance == null ||
                Player.m_localPlayer == null ||
                Menu.IsVisible())
            {
                return;
            }

            EnsureStyles();

            Matrix4x4 prevMatrix = TttUiScale.BeginGuiScale(out float virtualWidth, out float virtualHeight, out float scale);
            try
            {
                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    DrawIncomingCallouts(virtualWidth, virtualHeight, scale);
                }

                if (_isOpen)
                {
                    DrawCalloutWheel(virtualWidth, virtualHeight);
                }
            }
            finally
            {
                TttUiScale.EndGuiScale(prevMatrix);
            }
        }

        private void DrawCalloutWheel(float virtualWidth, float virtualHeight)
        {
            float cx = virtualWidth * 0.5f;
            float cy = virtualHeight * 0.5f;
            float radiusX = Mathf.Min(235f, virtualWidth * 0.28f);
            float radiusY = Mathf.Min(185f, virtualHeight * 0.28f);
            const float btnW = 228f;
            const float btnH = 48f;

            // Center hub showing target & channel mode
            const float hubW = 190f;
            const float hubH = 74f;
            string channelLine = _isTeamRadioMode
                ? (TttHudOverlay.LocalRole == TttRole.Infected
                    ? "<color=#55FF66>HIVE RADIO</color>"
                    : "<color=#FF5555>TRAITOR RADIO</color>")
                : (TttHudOverlay.LocalRole.IsAdversaryRadioRole()
                    ? "<color=#A8D4FF>PUBLIC</color> <color=#99AABB>(Hold Shift: Radio)</color>"
                    : "<color=#A8D4FF>QUICK CALLOUT</color>");

            string hubText = $"{channelLine}\nTarget: <color=#FFE082>{_lockedTargetName}</color>\n<size=10><color=#EADBC0>Click or press [1-8]</color></size>";
            Rect hubRect = new Rect(cx - hubW * 0.5f, cy - hubH * 0.5f, hubW, hubH);
            GUI.Box(hubRect, hubText, _hubStyle);
            TttObsidianOakTheme.DrawBorderFrame(hubRect, 2f, _goldBorderTex);

            GUIStyle style = _isTeamRadioMode ? _optionRadioStyle! : _optionStyle!;
            IReadOnlyList<TttCalloutEntry> entries = TttCalloutCatalog.GetEntries();
            EnsureCachedOptionContents(entries);
            int entryCount = Math.Min(entries.Count, CachedOptionContents.Length);
            float angleStepDeg = entryCount > 0 ? 360f / entryCount : 45f;
            for (int i = 0; i < entryCount; i++)
            {
                TttCalloutEntry entry = entries[i];
                float angleDeg = -90f + (i * angleStepDeg);
                float angleRad = angleDeg * Mathf.Deg2Rad;
                float bx = cx + Mathf.Cos(angleRad) * radiusX - (btnW * 0.5f);
                float by = cy + Mathf.Sin(angleRad) * radiusY - (btnH * 0.5f);

                int calloutId = entry.Id;
                Rect btnRect = new Rect(bx, by, btnW, btnH);
                if (GUI.Button(btnRect, CachedOptionContents[i], style))
                {
                    TriggerCallout(calloutId);
                    return;
                }

                Texture2D? glyph = TttIconAtlas.TryGetCalloutTexture(calloutId);
                if (glyph != null)
                {
                    GUI.DrawTexture(
                        new Rect(bx + 8f, by + (btnH - 20f) * 0.5f, 20f, 20f),
                        glyph,
                        ScaleMode.ScaleToFit,
                        alphaBlend: true);
                }
            }
        }

        private void DrawIncomingCallouts(float virtualWidth, float virtualHeight, float scale)
        {
            if (ActiveCallouts.Count == 0)
            {
                return;
            }

            float now = Time.unscaledTime;
            for (int i = ActiveCallouts.Count - 1; i >= 0; i--)
            {
                if (now > ActiveCallouts[i].ExpireTime)
                {
                    ActiveCallouts.RemoveAt(i);
                }
            }

            if (ActiveCallouts.Count == 0)
            {
                return;
            }

            Camera? cam = GameCamera.instance != null && GameCamera.instance.m_camera != null
                ? GameCamera.instance.m_camera
                : Camera.main;
            Player? local = Player.m_localPlayer;
            Vector3 listenerPos = local != null ? local.transform.position : (cam != null ? cam.transform.position : Vector3.zero);

            Color prevColor = GUI.color;
            float bannerWidth = Mathf.Min(640f, virtualWidth - 48f);
            float baseBannerY = virtualHeight * 0.08f + (SilentDeathPatches.IsLocalPlayerSpectating ? 42f : 0f);

            for (int i = 0; i < ActiveCallouts.Count; i++)
            {
                ActiveCalloutEntry entry = ActiveCallouts[i];
                float remaining = entry.ExpireTime - now;
                float alpha = remaining < 0.7f ? Mathf.Clamp01(remaining / 0.7f) : 1f;
                GUI.color = new Color(1f, 1f, 1f, alpha);

                float dist = Vector3.Distance(listenerPos, entry.WorldPos);
                string dirArrow = ComputeDirectionArrow(cam, listenerPos, entry.WorldPos);
                string tag = entry.IsTeamRadio
                    ? (TttHudOverlay.LocalRole == TttRole.Infected
                        ? "<color=#55FF66>[HIVE]</color>"
                        : "<color=#FF5555>[RADIO]</color>")
                    : "<color=#66D2FF>[CALLOUT]</color>";

                string bannerText = $"{tag} <color=#FFD24C>{entry.SenderName}</color>: {entry.Message}   <color=#A8B8CC>({dist:0}m {dirArrow})</color>";
                Rect bannerRect = new Rect((virtualWidth - bannerWidth) * 0.5f, baseBannerY + (i * 40f), bannerWidth, 34f);
                GUI.Box(bannerRect, bannerText, entry.IsTeamRadio ? _bannerRadioStyle : _bannerStyle);

                if (cam != null && entry.WorldPos.sqrMagnitude > 0.01f)
                {
                    Vector2 sp = ProjectOrClampEdge(cam, entry.WorldPos + Vector3.up * 2.15f, virtualWidth, virtualHeight, scale);
                    string accent = entry.IsTeamRadio ? "#FF5555" : "#66D2FF";
                    string pingText = $"<color={accent}>◆ {entry.SenderName}</color>\n<color=#FFD24C>{entry.ShortLabel} ({dist:0}m)</color>";
                    GUI.Label(new Rect(sp.x - 105f, sp.y - 18f, 210f, 36f), pingText, _pingStyle);
                }
            }

            GUI.color = prevColor;
        }

        private static string ComputeDirectionArrow(Camera? cam, Vector3 fromPos, Vector3 toPos)
        {
            if (cam == null)
            {
                return "•";
            }

            Vector3 delta = toPos - fromPos;
            delta.y = 0f;
            if (delta.sqrMagnitude < 1.0f)
            {
                return "•";
            }

            Vector3 fwd = cam.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f)
            {
                return "•";
            }

            fwd.Normalize();
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            Vector3 dir = delta.normalized;

            float f = Vector3.Dot(fwd, dir);
            float r = Vector3.Dot(right, dir);
            float angle = Mathf.Atan2(r, f) * Mathf.Rad2Deg;

            if (angle >= -22.5f && angle < 22.5f) return "↑";
            if (angle >= 22.5f && angle < 67.5f) return "↗";
            if (angle >= 67.5f && angle < 112.5f) return "→";
            if (angle >= 112.5f && angle < 157.5f) return "↘";
            if (angle >= 157.5f || angle < -157.5f) return "↓";
            if (angle >= -157.5f && angle < -112.5f) return "↙";
            if (angle >= -112.5f && angle < -67.5f) return "←";
            return "↖";
        }

        private static Vector2 ProjectOrClampEdge(Camera cam, Vector3 worldPos, float virtualWidth, float virtualHeight, float scale)
        {
            Vector3 vp = cam.WorldToScreenPoint(worldPos);
            float sx = vp.x / scale;
            float sy = (Screen.height - vp.y) / scale;
            if (vp.z < 0f)
            {
                sx = virtualWidth - sx;
                sy = virtualHeight - 46f;
            }

            return new Vector2(
                Mathf.Clamp(sx, 110f, Mathf.Max(110f, virtualWidth - 110f)),
                Mathf.Clamp(sy, 46f, Mathf.Max(46f, virtualHeight - 46f)));
        }

        private static void PlayCalloutPingChime(bool isRadio)
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            try
            {
                if (_pingClip == null)
                {
                    const int sampleRate = 22050;
                    int len = Mathf.RoundToInt(sampleRate * 0.14f);
                    float[] samples = new float[len];
                    for (int i = 0; i < len; i++)
                    {
                        float t = i / (float)sampleRate;
                        float env = Mathf.Clamp01(t / 0.01f) * Mathf.Exp(-t * 22f);
                        float s = Mathf.Sin(2f * Mathf.PI * 880f * t) * 0.6f +
                                  Mathf.Sin(2f * Mathf.PI * 1320f * t) * 0.4f;
                        samples[i] = Mathf.Clamp(s * env * 0.45f, -1f, 1f);
                    }

                    _pingClip = AudioClip.Create("TTT_CalloutPing", len, 1, sampleRate, stream: false);
                    _pingClip.SetData(samples, 0);
                }

                if (_pingAudio2D == null)
                {
                    var go = new GameObject("ValheimTTT_CalloutAudio2D");
                    DontDestroyOnLoad(go);
                    AudioSource src = go.AddComponent<AudioSource>();
                    src.spatialBlend = 0f;
                    src.playOnAwake = false;
                    src.loop = false;
                    src.bypassEffects = true;
                    src.bypassListenerEffects = true;
                    src.bypassReverbZones = true;
                    _pingAudio2D = src;
                }

                _pingAudio2D.pitch = isRadio ? 0.85f : 1.08f;
                _pingAudio2D.PlayOneShot(_pingClip, 0.55f);
            }
            catch
            {
                // Ignore audio failures in headless/restricted environments.
            }
        }
    }
}
