using System;
using System.Collections.Generic;
using Jotunn.Managers;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ValheimTTT.Combat;
using ValheimTTT.Config;
using ValheimTTT.Core;
using ValheimTTT.Death;
using ValheimTTT.Network;

namespace ValheimTTT.UI
{
    public sealed class BuyMenuModal : MonoBehaviour
    {
        private static BuyMenuModal? _instance;
        private static bool _eventsWired;

        private static TttRole _role = TttRole.None;
        private static int _credits;
        private static bool _isAlive;
        private static RoundPhase _phase = RoundPhase.Wait;

        private static readonly Dictionary<string, int> LocalPurchaseCounts =
            new Dictionary<string, int>(StringComparer.Ordinal);

        // High-Contrast Obsidian-Oak UI Theme (#0D0906 @ 98.5%, #16100B wells, #A67C37 bronze, 2px #FFE082 outer gold)
        private static readonly Color PrimaryDarkOak = TttObsidianOakTheme.PanelBackground;          // #0D0906 @ 98.5%
        private static readonly Color SecondaryDarkOak = TttObsidianOakTheme.CardWellBackground;     // #16100B
        private static readonly Color HoverDarkOak = TttObsidianOakTheme.NeutralButtonHoverBackground;
        private static readonly Color PressedAmberGold = TttObsidianOakTheme.AmberGoldButton;        // #C9831A
        private static readonly Color DisabledDarkOak = TttObsidianOakTheme.DisabledDarkBackground;  // #14110E
        private static readonly Color ScrollRecessOak = TttObsidianOakTheme.CardWellBackground;      // #16100B
        private static readonly Color BronzeBorder = TttObsidianOakTheme.BronzeBorder;               // #A67C37
        private static readonly Color OuterBrightGold = TttObsidianOakTheme.OuterGoldBorder;         // #FFE082
        private static readonly Color PrimaryText = TttObsidianOakTheme.PrimaryText;                 // #FFFDF7

        private static GameObject? _panel;
        private static TMP_Text? _headerText;
        private static Transform? _listContainer;
        private static readonly List<GameObject> _itemRows = new List<GameObject>();

        private static bool IsEnabled => TttSessionGate.IsActiveOrHeadlessTest;

        public static bool IsOpen => _panel != null && _panel.activeSelf;
        public static int LastEscapeConsumedFrame { get; private set; } = -100;
        public static float SelectedC4FuseSeconds { get; private set; } = 45f;

        public static void EnsureCreated()
        {
            if (_instance != null)
            {
                return;
            }

            var go = new GameObject("ValheimTTT_BuyMenuModal");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<BuyMenuModal>();
        }

        public static void WireEvents()
        {
            if (_eventsWired)
            {
                return;
            }

            _eventsWired = true;
            UnicastRpcBus.OnRoleAssigned += OnRoleAssigned;
            UnicastRpcBus.OnRoundStateReceived += OnRoundStateReceived;
            UnicastRpcBus.OnCreditsUpdated += OnCreditsUpdated;
            TttEffectiveConfig.OnEffectiveConfigChanged += OnEffectiveConfigChanged;
        }

        private static void OnEffectiveConfigChanged(TttConfigSnapshotPacket snapshot)
        {
            ClampSelectedC4Fuse();
            if (IsOpen)
            {
                if (!CanUseShop())
                {
                    Close();
                }
                else
                {
                    RebuildRows();
                }
            }
        }

        private static void ClampSelectedC4Fuse()
        {
            TttConfigSnapshotPacket cfg = TttEffectiveConfig.Current;
            float minFuse = Mathf.Clamp(cfg.C4FuseMinSeconds, 15f, 90f);
            float maxFuse = Mathf.Clamp(Mathf.Max(minFuse, cfg.C4FuseMaxSeconds), minFuse, 120f);
            SelectedC4FuseSeconds = Mathf.Clamp(SelectedC4FuseSeconds, minFuse, maxFuse);
        }

        public static void UpdateState(TttRole role, int credits, bool isAlive)
        {
            _role = role;
            _credits = credits;
            _isAlive = isAlive;

            if (!CanUseShop())
            {
                Close();
            }
            else if (IsOpen)
            {
                RebuildRows();
            }
        }

        private static bool IsShopAllowedMode(TttGameMode mode)
        {
            return mode == TttGameMode.ClassicTtt || mode == TttGameMode.JackalHunt;
        }

        public static void Toggle()
        {
            if (IsOpen)
            {
                Close();
            }
            else
            {
                if (!IsShopAllowedMode(TttHudOverlay.CurrentRoundState.ActiveMode))
                {
                    TttHudOverlay.NotifyToast("Shop is only available in Classic TTT and Jackal Hunt.", 2.5f);
                    return;
                }

                Open();
            }
        }

        public static void Open()
        {
            if (!IsEnabled)
            {
                return;
            }

            if (!IsShopAllowedMode(TttHudOverlay.CurrentRoundState.ActiveMode))
            {
                TttHudOverlay.NotifyToast("Shop is only available in Classic TTT and Jackal Hunt.", 2.5f);
                return;
            }

            if (!CanUseShop())
            {
                return;
            }

            if (GUIManager.CustomGUIFront == null)
            {
                return;
            }

            EnsurePanelBuilt();
            if (_panel == null)
            {
                return;
            }

            ClampSelectedC4Fuse();
            RebuildRows();
            _panel.SetActive(true);
            GUIManager.BlockInput(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public static void Reset()
        {
            Close();
            _role = TttRole.None;
            _credits = 0;
            _isAlive = false;
            _phase = RoundPhase.Wait;
            SelectedC4FuseSeconds = 45f;
            ClampSelectedC4Fuse();
            LocalPurchaseCounts.Clear();
        }

        public static void Close()
        {
            if (_panel != null && _panel.activeSelf)
            {
                _panel.SetActive(false);
                GUIManager.BlockInput(false);

                if (ZNet.instance != null && !IsInputBlockedByGameUi())
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }
            }
        }

        private static bool CanUseShop()
        {
            return _isAlive &&
                   _phase == RoundPhase.Active &&
                   IsShopAllowedMode(TttHudOverlay.CurrentRoundState.ActiveMode) &&
                   (_role == TttRole.Traitor || _role == TttRole.Detective || _role == TttRole.Jackal);
        }

        private static void OnRoleAssigned(RoleAssignmentPacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            _role = pkt.Role;
            _credits = pkt.Credits;
            _isAlive = true;
            LocalPurchaseCounts.Clear();
            if (IsOpen)
            {
                RebuildRows();
            }
        }

        private static void OnRoundStateReceived(RoundStatePacket pkt)
        {
            if (pkt == null)
            {
                return;
            }

            _phase = pkt.Phase;
            _isAlive = !pkt.LocalIsDead && pkt.Phase == RoundPhase.Active;
            if (pkt.Phase != RoundPhase.Active || pkt.LocalIsDead || !IsShopAllowedMode(pkt.ActiveMode))
            {
                if (pkt.Phase == RoundPhase.Wait || pkt.Phase == RoundPhase.Prep)
                {
                    _role = TttRole.None;
                    _credits = 0;
                    LocalPurchaseCounts.Clear();
                }

                Close();
            }
        }

        private static void OnCreditsUpdated(int credits, string reasonCode)
        {
            _credits = credits;

            if (!string.IsNullOrEmpty(reasonCode) &&
                reasonCode.StartsWith("PURCHASE:", StringComparison.OrdinalIgnoreCase))
            {
                string itemId = reasonCode.Substring("PURCHASE:".Length);
                if (!string.IsNullOrEmpty(itemId))
                {
                    LocalPurchaseCounts.TryGetValue(itemId, out int count);
                    LocalPurchaseCounts[itemId] = count + 1;
                }
            }

            if (IsOpen)
            {
                if (_credits <= 0)
                {
                    Close();
                }
                else
                {
                    RebuildRows();
                }
            }
        }

        private static void AddBorderFrame(Transform parent, Color borderColor, float thickness)
        {
            CreateEdgeStrip(parent, "BorderTop", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -thickness), Vector2.zero, borderColor);
            CreateEdgeStrip(parent, "BorderBottom", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, thickness), borderColor);
            CreateEdgeStrip(parent, "BorderLeft", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(thickness, 0f), borderColor);
            CreateEdgeStrip(parent, "BorderRight", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-thickness, 0f), Vector2.zero, borderColor);
        }

        private static void CreateEdgeStrip(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax,
            Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        private static void ApplyOakButtonColors(Button btn, bool interactable)
        {
            var cb = btn.colors;
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            cb.normalColor = interactable ? SecondaryDarkOak : DisabledDarkOak;
            cb.highlightedColor = HoverDarkOak;
            cb.pressedColor = PressedAmberGold;
            cb.selectedColor = HoverDarkOak;
            cb.disabledColor = DisabledDarkOak;
            btn.colors = cb;
        }

        private static void ApplyAccentButtonColors(Button btn, Color normalColor, Color hoverColor)
        {
            var cb = btn.colors;
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            cb.normalColor = normalColor;
            cb.highlightedColor = hoverColor;
            cb.pressedColor = PrimaryDarkOak;
            cb.selectedColor = hoverColor;
            cb.disabledColor = DisabledDarkOak;
            btn.colors = cb;
        }

        private static void EnsurePanelBuilt()
        {
            if (_panel != null || GUIManager.CustomGUIFront == null)
            {
                return;
            }

            _panel = GUIManager.Instance.CreateWoodpanel(
                parent: GUIManager.CustomGUIFront.transform,
                anchorMin: new Vector2(0.5f, 0.5f),
                anchorMax: new Vector2(0.5f, 0.5f),
                position: new Vector2(0f, 0f),
                width: 650f,
                height: 576f,
                draggable: false);
            _panel.name = "TTT_BuyMenuPanel";

            var panelImg = _panel.GetComponent<Image>();
            if (panelImg != null)
            {
                panelImg.sprite = null;
                panelImg.color = PrimaryDarkOak;
            }

            AddBorderFrame(_panel.transform, OuterBrightGold, 2f);

            // Header
            var headerGo = new GameObject("Header", typeof(RectTransform));
            headerGo.transform.SetParent(_panel.transform, false);
            var headerRt = headerGo.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.anchoredPosition = new Vector2(0f, -14f);
            headerRt.sizeDelta = new Vector2(-40f, 44f);

            _headerText = headerGo.AddComponent<TextMeshProUGUI>();
            _headerText.alignment = TextAlignmentOptions.Center;
            _headerText.fontSize = 22f;
            _headerText.fontStyle = FontStyles.Bold;
            _headerText.color = PrimaryText;

            // Thin bronze-gold header rule
            CreateEdgeStrip(
                _panel.transform,
                "HeaderRule",
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(22f, -61f),
                new Vector2(-22f, -59.5f),
                BronzeBorder);

            // ScrollView wrapper so all 13 Traitor / 8 Detective items fit cleanly.
            var scrollGo = new GameObject("CatalogScrollView", typeof(RectTransform), typeof(ScrollRect), typeof(RectMask2D), typeof(Image));
            scrollGo.transform.SetParent(_panel.transform, false);
            var scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = new Vector2(0f, 0f);
            scrollRt.anchorMax = new Vector2(1f, 1f);
            scrollRt.offsetMin = new Vector2(20f, 68f);
            scrollRt.offsetMax = new Vector2(-20f, -68f);

            var scrollBg = scrollGo.GetComponent<Image>();
            scrollBg.color = ScrollRecessOak;
            AddBorderFrame(scrollGo.transform, BronzeBorder, 1f);

            var scrollRect = scrollGo.GetComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 28f;
            scrollRect.viewport = scrollRt;

            // Scrollable vertical content container
            var listGo = new GameObject("CatalogList", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            listGo.transform.SetParent(scrollGo.transform, false);
            var listRt = listGo.GetComponent<RectTransform>();
            listRt.anchorMin = new Vector2(0f, 1f);
            listRt.anchorMax = new Vector2(1f, 1f);
            listRt.pivot = new Vector2(0.5f, 1f);
            listRt.anchoredPosition = Vector2.zero;
            listRt.sizeDelta = new Vector2(0f, 0f);

            var layout = listGo.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 6f;
            layout.padding = new RectOffset(6, 6, 6, 6);
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var fitter = listGo.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scrollRect.content = listRt;
            _listContainer = listGo.transform;

            // Close button
            CreateButton(_panel.transform, "Close", new Vector2(0.5f, 0f), new Vector2(0f, 18f), new Vector2(160f, 36f), Close);

            _panel.SetActive(false);
        }

        private static void RebuildRows()
        {
            if (_panel == null || _listContainer == null)
            {
                return;
            }

            for (int i = 0; i < _itemRows.Count; i++)
            {
                if (_itemRows[i] != null)
                {
                    Destroy(_itemRows[i]);
                }
            }
            _itemRows.Clear();

            if (_headerText != null)
            {
                string roleTitle = _role switch
                {
                    TttRole.Traitor => "<color=#E05246>TRAITOR</color>",
                    TttRole.Jackal => "<color=#1CE8B5>JACKAL</color>",
                    _ => "<color=#5AA8FF>DETECTIVE</color>"
                };
                _headerText.text = $"{roleTitle} <color=#FFFDF7>EQUIPMENT SHOP  —  Credits:</color> <color=#FFE082>{_credits}</color>";
            }

            IReadOnlyList<ShopItemDef> catalog = VikingArsenalFactory.GetShopCatalog();
            bool hasFreeSlot = ShopTransactionService.LocalHasFreeInventorySlot();

            if (!hasFreeSlot)
            {
                AddInventoryFullWarningRow();
            }

            bool c4Available = false;
            if (_role == TttRole.Traitor)
            {
                for (int i = 0; i < catalog.Count; i++)
                {
                    if (string.Equals(catalog[i].ItemId, TttShopItemIds.RunicC4, StringComparison.Ordinal) &&
                        ShopTransactionService.IsItemAvailableForRole(catalog[i], _role))
                    {
                        bool hasC4Override = TttEffectiveConfig.TryGetShopOverride(TttShopItemIds.RunicC4, out ShopItemOverrideEntry c4Entry);
                        c4Available = !hasC4Override || c4Entry.Enabled;
                        break;
                    }
                }
            }

            if (c4Available)
            {
                AddC4FuseSliderRow();
            }

            bool sabotageEventsEnabled = TttEffectiveConfig.Current.EnableSabotageEvents;
            bool meadHallFeastEnabled = TttEffectiveConfig.Current.EnableMeadHallFeast;

            if (_role == TttRole.Traitor && sabotageEventsEnabled)
            {
                AddRavenFogSabotageRow();
            }

            for (int i = 0; i < catalog.Count; i++)
            {
                ShopItemDef item = catalog[i];
                if (!ShopTransactionService.IsItemAvailableForRole(item, _role))
                {
                    continue;
                }

                bool hasOverride = TttEffectiveConfig.TryGetShopOverride(item.ItemId, out ShopItemOverrideEntry overrideEntry);
                if (hasOverride && !overrideEntry.Enabled)
                {
                    continue;
                }

                bool disabledBySabotageSetting =
                    string.Equals(item.ItemId, TttShopItemIds.EclipseBlackout, StringComparison.Ordinal) &&
                    !sabotageEventsEnabled;
                bool disabledByMeadHallSetting =
                    string.Equals(item.ItemId, TttShopItemIds.PoisonedMead, StringComparison.Ordinal) &&
                    !meadHallFeastEnabled;
                bool disabledByServerSetting = disabledBySabotageSetting || disabledByMeadHallSetting;

                int effectiveCost = (hasOverride && overrideEntry.CreditCost >= 0) ? overrideEntry.CreditCost : item.CreditCost;
                int effectiveMax = (hasOverride && overrideEntry.MaxPerRound >= 0) ? overrideEntry.MaxPerRound : item.MaxPerRound;

                LocalPurchaseCounts.TryGetValue(item.ItemId, out int bought);
                bool atLimit = effectiveMax > 0 && bought >= effectiveMax;
                bool canAfford = _credits >= effectiveCost;
                bool blockedByInventory = !item.IsPassiveFlag && !hasFreeSlot;
                bool canBuy = !disabledByServerSetting && canAfford && !atLimit && !blockedByInventory;

                GameObject row = new GameObject($"ShopRow_{item.ItemId}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
                row.transform.SetParent(_listContainer, false);

                var le = row.GetComponent<LayoutElement>();
                le.preferredHeight = 64f;

                var bg = row.GetComponent<Image>();
                bg.color = Color.white;

                var btn = row.GetComponent<Button>();
                btn.targetGraphic = bg;
                btn.interactable = canBuy;
                ApplyOakButtonColors(btn, canBuy);
                string capturedId = item.ItemId;
                btn.onClick.AddListener(() => OnPurchaseClicked(capturedId));

                AddBorderFrame(
                    row.transform,
                    canBuy
                        ? BronzeBorder
                        : TttObsidianOakTheme.DisabledBorder,
                    1f);

                // Role-coded left accent bar (Traitor crimson / Detective azure / Shared gold / Jackal teal)
                var accentGo = new GameObject("RoleAccentBar", typeof(RectTransform), typeof(Image));
                accentGo.transform.SetParent(row.transform, false);
                var accentRt = accentGo.GetComponent<RectTransform>();
                accentRt.anchorMin = new Vector2(0f, 0f);
                accentRt.anchorMax = new Vector2(0f, 1f);
                accentRt.pivot = new Vector2(0f, 0.5f);
                accentRt.anchoredPosition = Vector2.zero;
                accentRt.sizeDelta = new Vector2(5f, 0f);
                var accentImg = accentGo.GetComponent<Image>();
                Color roleAccent = ResolveRowAccentColor(item, _role);
                accentImg.color = canBuy
                    ? roleAccent
                    : new Color(roleAccent.r * 0.55f, roleAccent.g * 0.55f, roleAccent.b * 0.55f, 0.55f);
                accentImg.raycastTarget = false;

                // 44x44 procedural SDF item icon
                var iconGo = new GameObject("ItemIcon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(row.transform, false);
                var iconRt = iconGo.GetComponent<RectTransform>();
                iconRt.anchorMin = new Vector2(0f, 0.5f);
                iconRt.anchorMax = new Vector2(0f, 0.5f);
                iconRt.pivot = new Vector2(0f, 0.5f);
                iconRt.anchoredPosition = new Vector2(12f, 0f);
                iconRt.sizeDelta = new Vector2(44f, 44f);
                var iconImg = iconGo.GetComponent<Image>();
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;
                Sprite? itemSprite = !GUIManager.IsHeadless() ? TttIconAtlas.TryGetItemSprite(item.ItemId) : null;
                if (itemSprite != null)
                {
                    iconImg.sprite = itemSprite;
                    iconImg.color = canBuy ? Color.white : new Color(0.55f, 0.55f, 0.55f, 0.72f);
                }
                else
                {
                    iconImg.color = new Color(roleAccent.r * 0.35f, roleAccent.g * 0.35f, roleAccent.b * 0.35f, 0.55f);
                }

                var labelGo = new GameObject("Label", typeof(RectTransform));
                labelGo.transform.SetParent(row.transform, false);
                var labelRt = labelGo.GetComponent<RectTransform>();
                labelRt.anchorMin = Vector2.zero;
                labelRt.anchorMax = Vector2.one;
                labelRt.offsetMin = new Vector2(64f, 4f);
                labelRt.offsetMax = new Vector2(-12f, -4f);

                var tmp = labelGo.AddComponent<TextMeshProUGUI>();
                tmp.fontSize = 14f;
                tmp.richText = true;
                tmp.alignment = TextAlignmentOptions.MidlineLeft;

                string costBadge = disabledByServerSetting
                    ? "<color=#8A7E6E>[DISABLED]</color>"
                    : atLimit
                        ? (effectiveMax == 1 ? "<color=#8A7E6E>[OWNED]</color>" : $"<color=#8A7E6E>[LIMIT {bought}/{effectiveMax}]</color>")
                        : canAfford
                            ? $"<color=#FFE082>[{effectiveCost} CR]</color>"
                            : $"<color=#8A7E6E>[{effectiveCost} CR]</color>";
                string typePill = item.IsPassiveFlag
                    ? (canBuy ? "<color=#66DEC8>[PASSIVE]</color>" : "<color=#6E7E78>[PASSIVE]</color>")
                    : (canBuy ? "<color=#F5B841>[ACTIVE]</color>" : "<color=#8A745A>[ACTIVE]</color>");
                string stockSuffix = (!disabledByServerSetting && !atLimit && effectiveMax > 1)
                    ? $" <color=#EADBC0>({bought}/{effectiveMax})</color>"
                    : string.Empty;
                string invFullBadge = !disabledByServerSetting && blockedByInventory && !atLimit
                    ? " <color=#FF6B5E><b>[INVENTORY FULL — Drop an item first]</b></color>"
                    : string.Empty;
                string titleColor = canBuy ? "#FFFDF7" : "#8A7E6E";
                string descColor = canBuy ? "#EADBC0" : "#6E6354";
                string liveDesc = disabledBySabotageSetting
                    ? "Sabotage Events are disabled in server config."
                    : disabledByMeadHallSetting
                        ? "Mead Hall Feast is disabled in server config."
                        : BuildLiveItemDescription(item);
                tmp.text = $"{costBadge} {typePill} <color={titleColor}><b>{item.DisplayName}</b></color>{stockSuffix}{invFullBadge}\n<size=12><color={descColor}>{liveDesc}</color></size>";

                _itemRows.Add(row);
            }
        }

        private static Color ResolveRowAccentColor(ShopItemDef item, TttRole viewerRole)
        {
            if (viewerRole == TttRole.Jackal)
            {
                return new Color(0.11f, 0.91f, 0.71f, 1f); // #1CE8B5 Jackal
            }

            return item.Restriction switch
            {
                ShopRoleRestriction.TraitorOnly => TttObsidianOakTheme.BloodCrimsonButton,    // #962424 Blood-Crimson
                ShopRoleRestriction.DetectiveOnly => new Color(0.231f, 0.549f, 0.910f, 1f),   // #3B8CE8 Sapphire
                _ => TttObsidianOakTheme.AmberGoldButton                                      // #C9831A Amber-Gold
            };
        }

        private static void AddInventoryFullWarningRow()
        {
            if (_listContainer == null)
            {
                return;
            }

            var row = new GameObject("ShopRow_InventoryFullWarning", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            row.transform.SetParent(_listContainer, false);

            var le = row.GetComponent<LayoutElement>();
            le.preferredHeight = 36f;

            row.GetComponent<Image>().color = TttObsidianOakTheme.BloodCrimsonButton;
            AddBorderFrame(row.transform, OuterBrightGold, 1f);

            var labelGo = new GameObject("WarningLabel", typeof(RectTransform));
            labelGo.transform.SetParent(row.transform, false);
            var labelRt = labelGo.GetComponent<RectTransform>();
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = new Vector2(10f, 2f);
            labelRt.offsetMax = new Vector2(-10f, -2f);

            var tmp = labelGo.AddComponent<TextMeshProUGUI>();
            tmp.fontSize = 13f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.richText = true;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.text = "<color=#FFFFFF>[INVENTORY FULL — Drop an item first]</color> <color=#EADBC0>(Passive upgrades still work)</color>";

            _itemRows.Add(row);
        }

        private static string BuildLiveItemDescription(ShopItemDef item)
        {
            TttConfigSnapshotPacket cfg = TttEffectiveConfig.Current;
            float dmgMult = cfg.WeaponDamageMultiplier > 0f ? cfg.WeaponDamageMultiplier : 1.0f;
            float hsMult = cfg.HeadshotMultiplier > 0f ? cfg.HeadshotMultiplier : TttConstants.HeadshotMultiplier;
            int armorVal = Mathf.RoundToInt(cfg.BodyArmorValue > 0f ? cfg.BodyArmorValue : TttConstants.BodyArmorValue);
            int healPool = Mathf.RoundToInt(cfg.HealingStationPoolHp > 0f ? cfg.HealingStationPoolHp : 200f);
            int healTick = Mathf.RoundToInt(cfg.HealingStationTickHp > 0f ? cfg.HealingStationTickHp : 10f);
            int radarSec = Mathf.RoundToInt(cfg.RadarIntervalSeconds > 0f ? cfg.RadarIntervalSeconds : TttConstants.RadarIntervalSeconds);
            int c4Min = Mathf.RoundToInt(Mathf.Clamp(cfg.C4FuseMinSeconds, 15f, 90f));
            int c4Max = Mathf.RoundToInt(Mathf.Clamp(Mathf.Max(c4Min, cfg.C4FuseMaxSeconds), c4Min, 120f));
            string disgKey = TttConfig.Instance?.DisguiserKeyLabel ?? "B";
            string bagKey = TttConfig.Instance?.CorpseBagKeyLabel ?? "J";

            switch (item.ItemId)
            {
                case TttShopItemIds.BodyArmor:
                    return $"Passive +{armorVal} armor (reduces non-headshot body damage).";

                case TttShopItemIds.SilencedBow:
                    if (WeaponStatRegistry.TryGet(TttShopItemIds.SilencedBow, out WeaponStatProfile bow))
                    {
                        int body = Mathf.RoundToInt(bow.BaseTotalDamage * dmgMult);
                        int hs = Mathf.RoundToInt(bow.BaseTotalDamage * dmgMult * hsMult);
                        return $"Suppressed draw/fire SFX, {body} body / {hs} headshot (+24 arrows).";
                    }
                    return item.Description;

                case TttShopItemIds.AssassinDagger:
                    if (WeaponStatRegistry.TryGet(TttShopItemIds.AssassinDagger, out WeaponStatProfile dagger))
                    {
                        int front = Mathf.RoundToInt(dagger.BaseTotalDamage * dmgMult);
                        return $"Single-use silent backstab ({front} frontal / {Mathf.RoundToInt(TttConstants.BackstabDamage)} lethal backstab).";
                    }
                    return item.Description;

                case TttShopItemIds.Harpoon:
                    if (WeaponStatRegistry.TryGet(TttShopItemIds.Harpoon, out WeaponStatProfile harpoon))
                    {
                        int melee = Mathf.RoundToInt(harpoon.BaseTotalDamage * dmgMult);
                        int throwDmg = Mathf.RoundToInt(250f * dmgMult);
                        return $"Single-use {throwDmg}-damage throwable harpoon (MMB throw; {melee} melee).";
                    }
                    return item.Description;

                case TttShopItemIds.FrostCrossbow:
                    if (WeaponStatRegistry.TryGet(TttShopItemIds.FrostCrossbow, out WeaponStatProfile frost))
                    {
                        int dmg = Mathf.RoundToInt(frost.BaseTotalDamage * dmgMult);
                        return $"2-shot cryo crossbow slowing hit targets by 60% for 4s ({dmg} pierce).";
                    }
                    return item.Description;

                case TttShopItemIds.RunicC4:
                    return $"Timed explosive ({c4Min}-{c4Max}s fuse, armed on placement); defusable by cutting 1 of 4 wires.";

                case TttShopItemIds.Disguiser:
                    return $"Toggleable stealth ([{disgKey}] key): hides nameplate and health bracket.";

                case TttShopItemIds.Radar:
                    return $"Passive pulse every {radarSec}s revealing living player positions on HUD.";

                case TttShopItemIds.HealingStation:
                    return $"Deployable shared {healPool} HP healing pool (+{healTick} HP/s).";

                case TttShopItemIds.CorpseBag:
                    return $"Passive sack ([{bagKey}] key): conceal & carry an unconfirmed corpse.";

                case TttShopItemIds.EclipseBlackout:
                {
                    int dur = Mathf.RoundToInt(cfg.EclipseDurationSeconds > 0f ? cfg.EclipseDurationSeconds : 20f);
                    int cd = Mathf.RoundToInt(cfg.EclipseCooldownSeconds > 0f ? cfg.EclipseCooldownSeconds : 60f);
                    return $"Arena-wide Fenrir Eclipse Blackout for {dur}s ({cd}s global cooldown).";
                }

                default:
                    return item.Description;
            }
        }

        private static void AddC4FuseSliderRow()
        {
            if (_listContainer == null)
            {
                return;
            }

            ClampSelectedC4Fuse();
            TttConfigSnapshotPacket cfg = TttEffectiveConfig.Current;
            float minFuse = Mathf.Clamp(cfg.C4FuseMinSeconds, 15f, 90f);
            float maxFuse = Mathf.Clamp(Mathf.Max(minFuse, cfg.C4FuseMaxSeconds), minFuse, 120f);

            var row = new GameObject("ShopRow_C4FuseSlider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            row.transform.SetParent(_listContainer, false);

            var le = row.GetComponent<LayoutElement>();
            le.preferredHeight = 46f;

            var rowBg = row.GetComponent<Image>();
            rowBg.color = SecondaryDarkOak;
            AddBorderFrame(row.transform, BronzeBorder, 1f);

            var labelGo = new GameObject("FuseLabel", typeof(RectTransform));
            labelGo.transform.SetParent(row.transform, false);
            var labelRt = labelGo.GetComponent<RectTransform>();
            labelRt.anchorMin = new Vector2(0f, 0.5f);
            labelRt.anchorMax = new Vector2(0.48f, 0.5f);
            labelRt.pivot = new Vector2(0f, 0.5f);
            labelRt.offsetMin = new Vector2(12f, -16f);
            labelRt.offsetMax = new Vector2(-4f, 16f);

            var fuseLabel = labelGo.AddComponent<TextMeshProUGUI>();
            fuseLabel.fontSize = 13f;
            fuseLabel.richText = true;
            fuseLabel.alignment = TextAlignmentOptions.MidlineLeft;
            fuseLabel.color = PrimaryText;
            fuseLabel.text = $"<b>C4 Fuse:</b> <color=#FFE082>{Mathf.RoundToInt(SelectedC4FuseSeconds)}s</color> <color=#EADBC0>({Mathf.RoundToInt(minFuse)}-{Mathf.RoundToInt(maxFuse)}s)</color>";

            // Compact Slider
            var sliderGo = new GameObject("FuseSlider", typeof(RectTransform), typeof(Slider));
            sliderGo.transform.SetParent(row.transform, false);
            var sliderRt = sliderGo.GetComponent<RectTransform>();
            sliderRt.anchorMin = new Vector2(0.50f, 0.5f);
            sliderRt.anchorMax = new Vector2(1f, 0.5f);
            sliderRt.pivot = new Vector2(0.5f, 0.5f);
            sliderRt.offsetMin = new Vector2(4f, -10f);
            sliderRt.offsetMax = new Vector2(-16f, 10f);

            var trackGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
            trackGo.transform.SetParent(sliderGo.transform, false);
            var trackRt = trackGo.GetComponent<RectTransform>();
            trackRt.anchorMin = new Vector2(0f, 0.35f);
            trackRt.anchorMax = new Vector2(1f, 0.65f);
            trackRt.offsetMin = Vector2.zero;
            trackRt.offsetMax = Vector2.zero;
            trackGo.GetComponent<Image>().color = PrimaryDarkOak;

            var fillAreaGo = new GameObject("FillArea", typeof(RectTransform));
            fillAreaGo.transform.SetParent(sliderGo.transform, false);
            var fillAreaRt = fillAreaGo.GetComponent<RectTransform>();
            fillAreaRt.anchorMin = new Vector2(0f, 0.35f);
            fillAreaRt.anchorMax = new Vector2(1f, 0.65f);
            fillAreaRt.offsetMin = Vector2.zero;
            fillAreaRt.offsetMax = Vector2.zero;

            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(fillAreaGo.transform, false);
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            fillGo.GetComponent<Image>().color = TttObsidianOakTheme.BloodCrimsonButton;

            var handleAreaGo = new GameObject("HandleSlideArea", typeof(RectTransform));
            handleAreaGo.transform.SetParent(sliderGo.transform, false);
            var handleAreaRt = handleAreaGo.GetComponent<RectTransform>();
            handleAreaRt.anchorMin = Vector2.zero;
            handleAreaRt.anchorMax = Vector2.one;
            handleAreaRt.offsetMin = new Vector2(8f, 0f);
            handleAreaRt.offsetMax = new Vector2(-8f, 0f);

            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleGo.transform.SetParent(handleAreaGo.transform, false);
            var handleRt = handleGo.GetComponent<RectTransform>();
            handleRt.sizeDelta = new Vector2(14f, 20f);
            var handleImg = handleGo.GetComponent<Image>();
            handleImg.color = OuterBrightGold;

            var slider = sliderGo.GetComponent<Slider>();
            slider.fillRect = fillRt;
            slider.handleRect = handleRt;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            slider.wholeNumbers = true;
            slider.minValue = minFuse;
            slider.maxValue = maxFuse;
            slider.value = Mathf.Round(SelectedC4FuseSeconds);
            slider.interactable = maxFuse > minFuse;
            slider.onValueChanged.AddListener(val =>
            {
                SelectedC4FuseSeconds = Mathf.Clamp(val, minFuse, maxFuse);
                fuseLabel.text = $"<b>C4 Fuse:</b> <color=#FFE082>{Mathf.RoundToInt(SelectedC4FuseSeconds)}s</color> <color=#EADBC0>({Mathf.RoundToInt(minFuse)}-{Mathf.RoundToInt(maxFuse)}s)</color>";
            });

            _itemRows.Add(row);
        }

        private static void AddRavenFogSabotageRow()
        {
            if (_listContainer == null)
            {
                return;
            }

            bool fogActive = TttValheimTwistsRuntime.IsLocalRavenFogActive;
            int remSec = Mathf.Max(1, Mathf.CeilToInt(TttValheimTwistsRuntime.LocalRavenFogRemainingSeconds));

            var row = new GameObject("ShopRow_OdinRavenFogSabotage", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            row.transform.SetParent(_listContainer, false);

            var le = row.GetComponent<LayoutElement>();
            le.preferredHeight = 52f;

            var bg = row.GetComponent<Image>();
            bg.color = Color.white;

            var btn = row.GetComponent<Button>();
            btn.targetGraphic = bg;
            btn.interactable = !fogActive;
            ApplyOakButtonColors(btn, !fogActive);
            btn.onClick.AddListener(OnTriggerRavenFogClicked);
            AddBorderFrame(row.transform, BronzeBorder, 1f);

            var accentGo = new GameObject("RoleAccentBar", typeof(RectTransform), typeof(Image));
            accentGo.transform.SetParent(row.transform, false);
            var accentRt = accentGo.GetComponent<RectTransform>();
            accentRt.anchorMin = new Vector2(0f, 0f);
            accentRt.anchorMax = new Vector2(0f, 1f);
            accentRt.pivot = new Vector2(0f, 0.5f);
            accentRt.anchoredPosition = Vector2.zero;
            accentRt.sizeDelta = new Vector2(5f, 0f);
            var accentImg = accentGo.GetComponent<Image>();
            accentImg.color = TttObsidianOakTheme.AmberGoldButton;
            accentImg.raycastTarget = false;

            var labelGo = new GameObject("Label", typeof(RectTransform));
            labelGo.transform.SetParent(row.transform, false);
            var labelRt = labelGo.GetComponent<RectTransform>();
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = new Vector2(14f, 4f);
            labelRt.offsetMax = new Vector2(-12f, -4f);

            var tmp = labelGo.AddComponent<TextMeshProUGUI>();
            tmp.fontSize = 14f;
            tmp.richText = true;
            tmp.alignment = TextAlignmentOptions.MidlineLeft;
            string statusPill = fogActive
                ? $"<color=#EADBC0>[ACTIVE {remSec}s]</color>"
                : "<color=#FFE082>[SABOTAGE — FREE]</color>";
            tmp.text = $"{statusPill} <color=#FFFDF7><b>Odin's Raven Fog Bank</b></color> <color=#EADBC0>(or /ttt_fog)</color>\n<size=12><color=#EADBC0>Unleash a 20s mist bank across the arena (60s round cooldown).</color></size>";

            _itemRows.Add(row);
        }

        private static void OnTriggerRavenFogClicked()
        {
            if (!CanUseShop() || _role != TttRole.Traitor)
            {
                Close();
                return;
            }

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                Vector3 pos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
                UnicastRpcBus.SendSpecialGadget(SpecialGadgetEvent.TriggerRavenFog, 0UL, pos.x, pos.y, pos.z);
            }

            Close();
        }

        private static void OnPurchaseClicked(string itemId)
        {
            if (!CanUseShop())
            {
                Close();
                return;
            }

            if (ZNet.instance != null && ZRoutedRpc.instance != null)
            {
                UnicastRpcBus.SendShopPurchase(itemId);
            }

            // Keep modal open when credits remain; OnCreditsUpdated will refresh or close if 0.
            ShopItemDef? def = VikingArsenalFactory.FindShopItem(itemId);
            int effectiveCost = def != null ? def.CreditCost : 0;
            if (TttEffectiveConfig.TryGetShopOverride(itemId, out ShopItemOverrideEntry entry) && entry.CreditCost >= 0)
            {
                effectiveCost = entry.CreditCost;
            }
            int expectedRemaining = def != null ? _credits - effectiveCost : 0;
            if (expectedRemaining <= 0)
            {
                Close();
            }
        }

        private static void CreateButton(Transform parent, string label, Vector2 anchor, Vector2 anchoredPos, Vector2 size, Action onClick)
        {
            var go = new GameObject($"Btn_{label}", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            var img = go.GetComponent<Image>();
            img.color = Color.white;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            ApplyAccentButtonColors(btn, TttObsidianOakTheme.AmberGoldButton, TttObsidianOakTheme.AmberGoldButtonHover);
            btn.onClick.AddListener(() => onClick());
            AddBorderFrame(go.transform, OuterBrightGold, 1f);

            var txtGo = new GameObject("Text", typeof(RectTransform));
            txtGo.transform.SetParent(go.transform, false);
            var txtRt = txtGo.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = Vector2.zero;
            txtRt.offsetMax = Vector2.zero;

            var tmp = txtGo.AddComponent<TextMeshProUGUI>();
            tmp.text = label;
            tmp.fontSize = 15f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            WireEvents();
        }

        private void Update()
        {
            if (!IsEnabled || ZNet.instance == null || Player.m_localPlayer == null)
            {
                return;
            }

            if (IsOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                LastEscapeConsumedFrame = Time.frameCount;
                AnonymityHudPatches.MarkEscapeConsumed();
                Close();
                return;
            }

            if (IsInputBlockedByGameUi())
            {
                return;
            }

            KeyCode buyKey = TttConfig.Instance?.BuyMenuKeyCode ?? KeyCode.M;
            if (Input.GetKeyDown(buyKey))
            {
                Toggle();
            }

            KeyCode disgKey = TttConfig.Instance?.DisguiserKeyCode ?? KeyCode.B;
            if (Input.GetKeyDown(disgKey) &&
                _isAlive &&
                (_role == TttRole.Traitor || _role == TttRole.Hunter || _role == TttRole.Jackal) &&
                ShopTransactionService.LocalOwnsDisguiser)
            {
                bool active = ShopTransactionService.ToggleLocalDisguiser();
                string statusMsg = _role == TttRole.Hunter
                    ? (active ? "Shadow Cloak: ACTIVE" : "Shadow Cloak: OFF")
                    : (active ? "Disguiser: ACTIVE" : "Disguiser: OFF");
                Player.m_localPlayer.Message(MessageHud.MessageType.TopLeft, statusMsg);
            }
        }

        private static bool IsInputBlockedByGameUi()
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
                   CorpseInspectModal.IsOpen ||
                   ShopTransactionService.TttArsenalRuntime.IsDefuseModalOpen ||
                   ScoreboardModal.IsPostSummaryInteractive ||
                   TttHostMenuModal.IsOpen ||
                   TttQuickCalloutWheel.IsOpen;
        }
    }
}
