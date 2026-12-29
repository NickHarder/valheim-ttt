using System;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimTTT.Combat;
using ValheimTTT.Core;
using ValheimTTT.Network;
using ValheimTTT.UI;

namespace ValheimTTT.Death
{
    /// <summary>
    /// Jötunn GUIManager modal presenting victim identity, role badge, weapon/cause,
    /// time since death, last words, and Detective DNA sampling action.
    /// </summary>
    public static class CorpseInspectModal
    {
        private static GameObject? _rootPanel;
        private static Text? _titleText;
        private static Text? _bodyText;
        private static Button? _sampleDnaButton;
        private static Text? _sampleDnaButtonText;
        private static int _activeCorpseUid;
        private static string _cachedBodyPrefix = string.Empty;
        private static bool _hasDna;
        private static float _dnaRemainingSec;
        private static bool _dnaSampled;
        private static bool _usingFreeDetectiveScanner;
        private static bool _inputBlocked;
        private static int _lastDisplayedDnaWholeSec = -1;

        public static TttRole LocalPlayerRole { get; set; } = TttRole.None;
        public static int LastEscapeConsumedFrame { get; private set; } = -1;

        public static bool IsOpen => _rootPanel != null && _rootPanel.activeSelf;

        public static void Show(CorpseMetadata meta, bool isPublicConfirm, bool hasDna, float dnaRemainingSec)
        {
            if (meta == null || GUIManager.IsHeadless() || GUIManager.CustomGUIFront == null)
            {
                return;
            }

            EnsureBuilt();
            if (_rootPanel == null || _titleText == null || _bodyText == null)
            {
                return;
            }

            _activeCorpseUid = meta.CorpseUid;
            _dnaSampled = false;
            _dnaRemainingSec = hasDna ? Mathf.Max(0f, dnaRemainingSec) : 0f;
            _hasDna = hasDna && _dnaRemainingSec > 0f;
            _lastDisplayedDnaWholeSec = -1;

            _titleText.text = isPublicConfirm ? "BODY IDENTIFIED" : "COVERT CORPSE INSPECTION";

            string safeVictimName = TttTextSanitizer.SanitizeRichText(meta.VictimName, 64);
            if (string.IsNullOrEmpty(safeVictimName))
            {
                safeVictimName = "Unknown";
            }

            string roleBadge = FormatRoleBadge(meta.VictimRole);

            string safeCause = TttTextSanitizer.SanitizeRichText(meta.WeaponName, 80);
            if (string.IsNullOrEmpty(safeCause))
            {
                safeCause = "Unknown";
            }

            int elapsed = Mathf.Max(0, Mathf.RoundToInt(meta.TimeSinceDeathSeconds));

            string safeLastWordsRaw = TttTextSanitizer.SanitizeRichText(meta.LastWords, 180);
            string lastWords = string.IsNullOrEmpty(safeLastWordsRaw) ? "(None)" : $"\"{safeLastWordsRaw}\"";

            bool canSeeSpiritSense =
                (TttHudOverlay.LocalRole == TttRole.Medium ||
                 LocalPlayerRole == TttRole.Medium ||
                 SilentDeathPatches.IsLocalPlayerSpectating) &&
                meta.NearbyLivingWitnessCountAtDeath >= 0;

            string spiritSenseLine = canSeeSpiritSense
                ? $"<color=#66F0FF><b>Spirit Sense:</b> {meta.NearbyLivingWitnessCountAtDeath} living witness(es) nearby at time of death</color>\n"
                : string.Empty;

            _cachedBodyPrefix =
                $"<b>Victim:</b> {safeVictimName}\n" +
                $"<b>Role:</b> {roleBadge}\n" +
                $"<b>Weapon / Cause:</b> {safeCause}\n" +
                $"<b>Time Since Death:</b> {elapsed}s ago\n" +
                $"<b>Last Words:</b> {lastWords}\n" +
                spiritSenseLine +
                "\n";

            bool canSample = _hasDna
                && !SilentDeathPatches.IsLocalPlayerSpectating
                && LocalPlayerRole == TttRole.Detective;
            _usingFreeDetectiveScanner = canSample && !LocalPlayerCarriesDnaScanner();

            if (_sampleDnaButton != null && _sampleDnaButtonText != null)
            {
                _sampleDnaButton.gameObject.SetActive(canSample);
                _sampleDnaButton.interactable = canSample;
            }

            RefreshDnaDisplay(force: true);

            _rootPanel.SetActive(true);
            if (!_inputBlocked)
            {
                GUIManager.BlockInput(true);
                _inputBlocked = true;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public static void Hide()
        {
            bool wasOpen = _rootPanel != null && _rootPanel.activeSelf;
            if (wasOpen)
            {
                _rootPanel!.SetActive(false);
            }

            if (_inputBlocked)
            {
                GUIManager.BlockInput(false);
                _inputBlocked = false;
            }

            if (wasOpen && !IsAnyOtherBlockingUiOpen())
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private static bool IsAnyOtherBlockingUiOpen()
        {
            return Menu.IsVisible()
                || InventoryGui.IsVisible()
                || Console.IsVisible()
                || (Chat.instance != null && Chat.instance.HasFocus())
                || TextInput.IsVisible()
                || BuyMenuModal.IsOpen
                || ShopTransactionService.TttArsenalRuntime.IsDefuseModalOpen
                || ScoreboardModal.IsPostSummaryInteractive
                || ZNet.instance == null;
        }

        private static void TickOpenModal()
        {
            if (_rootPanel == null || !_rootPanel.activeSelf)
            {
                return;
            }

            if (SilentDeathPatches.IsLocalDeathPending)
            {
                Hide();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                LastEscapeConsumedFrame = Time.frameCount;
                Hide();
                return;
            }

            if (_hasDna)
            {
                _dnaRemainingSec = Mathf.Max(0f, _dnaRemainingSec - Time.unscaledDeltaTime);
                if (_dnaRemainingSec <= 0f)
                {
                    _hasDna = false;
                    if (_sampleDnaButton != null && !_dnaSampled)
                    {
                        _sampleDnaButton.interactable = false;
                    }

                    RefreshDnaDisplay(force: true);
                }
                else
                {
                    RefreshDnaDisplay(force: false);
                }
            }
        }

        private static void RefreshDnaDisplay(bool force)
        {
            int wholeSec = _hasDna ? Mathf.CeilToInt(_dnaRemainingSec) : 0;
            if (!force && wholeSec == _lastDisplayedDnaWholeSec)
            {
                return;
            }

            _lastDisplayedDnaWholeSec = wholeSec;

            if (_bodyText != null)
            {
                string dnaLine;
                if (_hasDna && wholeSec > 0)
                {
                    dnaLine = _usingFreeDetectiveScanner
                        ? $"<color=#66D9FF>DNA Available (Free Detective Scanner — {wholeSec}s remaining)</color>"
                        : $"<color=#66D9FF>DNA Trace Active ({wholeSec}s remaining)</color>";
                }
                else
                {
                    dnaLine = "<color=#888888>No usable DNA trace remaining</color>";
                }

                _bodyText.text = _cachedBodyPrefix + dnaLine;
            }

            if (_sampleDnaButton != null && _sampleDnaButtonText != null && !_dnaSampled)
            {
                if (_hasDna && wholeSec > 0)
                {
                    _sampleDnaButtonText.text = $"Sample DNA ({wholeSec}s)";
                }
                else
                {
                    _sampleDnaButton.interactable = false;
                    _sampleDnaButtonText.text = "DNA Expired";
                }
            }
        }

        private static void EnsureBuilt()
        {
            if (_rootPanel != null)
            {
                return;
            }

            Font font = GUIManager.Instance != null && GUIManager.Instance.AveriaSerifBold != null
                ? GUIManager.Instance.AveriaSerifBold
                : Resources.GetBuiltinResource<Font>("Arial.ttf");

            _rootPanel = new GameObject("TTT_CorpseInspectModal", typeof(RectTransform), typeof(Image));
            _rootPanel.transform.SetParent(GUIManager.CustomGUIFront.transform, false);
            _rootPanel.AddComponent<CorpseInspectModalDriver>();

            RectTransform rootRect = _rootPanel.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.pivot = new Vector2(0.5f, 0.5f);
            rootRect.sizeDelta = new Vector2(460f, 368f);
            rootRect.anchoredPosition = Vector2.zero;

            Image bg = _rootPanel.GetComponent<Image>();
            bg.color = new Color(0.08f, 0.09f, 0.12f, 0.94f);

            // Title
            _titleText = CreateText("Title", _rootPanel.transform, font, 22, TextAnchor.MiddleCenter,
                new Vector2(0f, 144f), new Vector2(420f, 40f));
            _titleText.color = new Color(0.95f, 0.78f, 0.32f, 1f);

            // Body
            _bodyText = CreateText("Body", _rootPanel.transform, font, 16, TextAnchor.UpperLeft,
                new Vector2(0f, 8f), new Vector2(410f, 220f));
            _bodyText.color = Color.white;
            _bodyText.supportRichText = true;

            // Sample DNA Button
            (_sampleDnaButton, _sampleDnaButtonText) = CreateButton(
                "SampleDnaButton",
                _rootPanel.transform,
                font,
                "Sample DNA",
                new Vector2(-95f, -138f),
                new Vector2(180f, 38f),
                new Color(0.14f, 0.42f, 0.72f, 1f),
                OnSampleDnaClicked);

            // Close Button
            CreateButton(
                "CloseButton",
                _rootPanel.transform,
                font,
                "Close",
                new Vector2(115f, -138f),
                new Vector2(140f, 38f),
                new Color(0.32f, 0.32f, 0.36f, 1f),
                Hide);

            _rootPanel.SetActive(false);
        }

        private static void OnSampleDnaClicked()
        {
            if (_activeCorpseUid <= 0 || !_hasDna || _dnaRemainingSec <= 0f)
            {
                return;
            }

            _dnaSampled = true;
            UnicastRpcBus.SendSampleDna(_activeCorpseUid);

            if (_sampleDnaButton != null && _sampleDnaButtonText != null)
            {
                _sampleDnaButton.interactable = false;
                _sampleDnaButtonText.text = "DNA Sampled";
            }
        }

        private static bool LocalPlayerCarriesDnaScanner()
        {
            Player? local = Player.m_localPlayer;
            Inventory? inv = local?.GetInventory();
            if (inv == null)
            {
                return false;
            }

            List<ItemDrop.ItemData> items = inv.GetAllItems();
            for (int i = 0; i < items.Count; i++)
            {
                ItemDrop.ItemData? item = items[i];
                if (item == null)
                {
                    continue;
                }

                string? prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
                string? sharedName = item.m_shared != null ? item.m_shared.m_name : null;

                if (string.Equals(prefabName, "TTT_DnaScanner", StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(sharedName) && sharedName!.IndexOf("DNA", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }
            }

            return false;
        }

        private static Text CreateText(
            string name,
            Transform parent,
            Font font,
            int fontSize,
            TextAnchor alignment,
            Vector2 anchoredPos,
            Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);

            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            Text txt = go.GetComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.alignment = alignment;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.supportRichText = true;
            return txt;
        }

        private static (Button button, Text label) CreateButton(
            string name,
            Transform parent,
            Font font,
            string labelText,
            Vector2 anchoredPos,
            Vector2 size,
            Color backgroundColor,
            Action onClick)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = size;

            Image img = go.GetComponent<Image>();
            img.color = backgroundColor;

            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick());

            Text txt = CreateText("Label", go.transform, font, 16, TextAnchor.MiddleCenter, Vector2.zero, size);
            txt.text = labelText;
            txt.color = Color.white;

            return (btn, txt);
        }

        private static string FormatRoleBadge(TttRole role)
        {
            return role switch
            {
                TttRole.Innocent => "<color=#4CFF4C>INNOCENT</color>",
                TttRole.Detective => "<color=#4DA6FF>DETECTIVE</color>",
                TttRole.Traitor => "<color=#FF4D4D>TRAITOR</color>",
                TttRole.Jester => "<color=#FF66CC>JESTER</color>",
                TttRole.Glitch => "<color=#FFA64D>GLITCH</color>",
                TttRole.Phantom => "<color=#9B7BFF>PHANTOM</color>",
                TttRole.Infected => "<color=#55FF66>INFECTED</color>",
                TttRole.Hunter => "<color=#CC66FF>HUNTER</color>",
                TttRole.Swapper => "<color=#E066FF>SWAPPER</color>",
                TttRole.Deputy => "<color=#55B8FF>DEPUTY</color>",
                TttRole.Jackal => "<color=#1CE8B5>JACKAL</color>",
                TttRole.Medium => "<color=#8A7CFF>MEDIUM</color>",
                _ => "<color=#CCCCCC>UNKNOWN</color>"
            };
        }

        private sealed class CorpseInspectModalDriver : MonoBehaviour
        {
            private void Update()
            {
                TickOpenModal();
            }

            private void OnDestroy()
            {
                if (_inputBlocked)
                {
                    GUIManager.BlockInput(false);
                    _inputBlocked = false;
                }
            }
        }
    }
}
