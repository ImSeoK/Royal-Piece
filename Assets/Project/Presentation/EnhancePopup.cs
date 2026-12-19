using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using Chess.Core;

namespace Chess.Presentation
{
    public class EnhancePopup : MonoBehaviour
    {
        [Header("팝업 루트")]
        public GameObject popupRoot;
        public Button closeButton;

        [Header("타깃 유닛 패널")]
        public Image targetPanelImage;          // 희귀도별 스프라이트 교체
        public Image targetUnitIconBG;          // 희귀도별 스프라이트 교체
        public Image targetUnitIcon;
        public TextMeshProUGUI targetNameText;
        public Image targetRarityChipImage;     // 희귀도별 스프라이트 교체
        public TextMeshProUGUI targetRarityText;
        public TextMeshProUGUI targetAttrText;
        public Image targetLevelBadgeImage;     // 희귀도별 스프라이트 교체
        public TextMeshProUGUI targetLevelText;

        [Header("희귀도별 스프라이트")]
        public Sprite panelCommon;
        public Sprite panelRare;
        public Sprite panelEpic;
        public Sprite panelLegendary;

        public Sprite iconBGCommon;
        public Sprite iconBGRare;
        public Sprite iconBGEpic;
        public Sprite iconBGLegendary;

        public Sprite chipCommon;
        public Sprite chipRare;
        public Sprite chipEpic;
        public Sprite chipLegendary;
        public Sprite badgeCommon;
        public Sprite badgeRare;
        public Sprite badgeEpic;
        public Sprite badgeLegendary;

        [Header("강화 미리보기")]
        public TextMeshProUGUI hpCurrentText;
        public TextMeshProUGUI hpAfterText;
        public RectTransform hpBarFill;
        public TextMeshProUGUI atkCurrentText;
        public TextMeshProUGUI atkAfterText;
        public RectTransform atkBarFill;
        public TextMeshProUGUI spdCurrentText;
        public TextMeshProUGUI spdAfterText;
        public RectTransform spdBarFill;
        public TextMeshProUGUI defCurrentText;
        public TextMeshProUGUI defAfterText;
        public RectTransform defBarFill;

        [Header("재료 패널")]
        public Transform slotRow;
        public GameObject materialSlotPrefab;
        public TextMeshProUGUI materialCountText;
        public TextMeshProUGUI goldCostText;
        public TextMeshProUGUI goldCurrentText;

        [Header("재료 피커")]
        public GameObject pickerPanel;
        public Transform pickerGrid;
        public GameObject pickerCardPrefab;

        [Header("강화 버튼")]
        public Button enhanceButton;

        [Header("연결")]
        public UnitDetailPopup unitDetailPopup;

        // 내부 상태
        private OwnedUnitInstance targetInstance;
        private UnitDefinition targetDef;
        private List<OwnedUnitInstance> selectedMaterials = new List<OwnedUnitInstance>();
        private List<Button> slotButtons = new List<Button>();
        private List<Image> slotIconImages = new List<Image>();
        private int activeSlotIndex = -1;

        void Awake()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (enhanceButton != null) enhanceButton.onClick.AddListener(OnEnhanceClicked);
        }

        // 팝업 열기 / 닫기 ────────────────────────────────────────────────────

        private System.Action onRefreshCallback;

        public void Open(OwnedUnitInstance inst, System.Action onRefresh = null)
        {
            targetInstance = inst;
            targetDef = PlayerInventory.Instance.GetDefinition(inst.unitName);
            if (targetDef == null) return;

            onRefreshCallback = onRefresh;
            selectedMaterials.Clear();
            activeSlotIndex = -1;

            if (popupRoot != null) popupRoot.SetActive(true);
            if (pickerPanel != null) pickerPanel.SetActive(false);
            AudioManager.Instance?.Play("sfx_enhance_start");

            SetupTargetPanel();
            SetupSlots();
            UpdateStats();
            UpdateGold();
            UpdateEnhanceButton();
        }

        public void Close()
        {
            if (popupRoot != null) popupRoot.SetActive(false);
            // DetailPopup에서 갱신
            if (unitDetailPopup != null && targetInstance != null)
                unitDetailPopup.Open(targetInstance, unitDetailPopup.LastEnhanceCallback);
        }

        // 타깃 유닛 패널 ──────────────────────────────────────────────────────

        void SetupTargetPanel()
        {
            int lv = targetInstance.enhanceLevel;
            UnitRarity rarity = targetDef.rarity;

            // 스프라이트 교체
            if (targetPanelImage != null) targetPanelImage.sprite = GetPanelSprite(rarity);
            if (targetUnitIconBG != null) targetUnitIconBG.sprite = GetIconBGSprite(rarity);
            if (targetLevelBadgeImage != null) targetLevelBadgeImage.sprite = GetBadgeSpriteByLevel(lv);
            if (targetRarityChipImage != null) targetRarityChipImage.sprite = GetChipSprite(rarity);
            if (targetRarityText != null) targetRarityText.color = GetRarityColor(rarity);

            // 아이콘
            if (targetUnitIcon != null)
            {
                targetUnitIcon.sprite = targetDef.GetIcon(lv);
                targetUnitIcon.color = Color.white;
            }

            if (targetNameText != null) targetNameText.text = targetDef.unitName;
            if (targetRarityText != null) targetRarityText.text = GetRarityText(rarity);
            if (targetAttrText != null) targetAttrText.text = GetAttrText(targetDef);

            // 레벨 표시
            if (targetLevelText != null)
            {
                targetLevelText.text = $"+{lv}";
                targetLevelText.color = GetLevelColor(lv);
            }
        }

        // 타깃 유닛 재료 슬롯 ────────────────────────────────────────────────

        void SetupSlots()
        {
            foreach (Transform child in slotRow) Destroy(child.gameObject);
            slotButtons.Clear();
            slotIconImages.Clear();

            int need = EconomyConfig.EnhanceMaterialCount(targetDef.rarity);
            selectedMaterials = new List<OwnedUnitInstance>(new OwnedUnitInstance[need]);

            for (int i = 0; i < need; i++)
            {
                int idx = i;
                GameObject slotObj = Instantiate(materialSlotPrefab, slotRow);
                Button btn = slotObj.GetComponent<Button>();
                Image icon = slotObj.transform.Find("SlotIcon")?.GetComponent<Image>();

                if (btn != null) btn.onClick.AddListener(() => OnSlotClicked(idx));

                slotButtons.Add(btn);
                slotIconImages.Add(icon);

                if (icon != null) icon.enabled = false;
            }

            UpdateMaterialCount();
        }

        void OnSlotClicked(int idx)
        {
            activeSlotIndex = idx;
            OpenPicker();
        }

        void UpdateMaterialCount()
        {
            int filled = 0;
            foreach (var m in selectedMaterials) if (m != null) filled++;
            if (materialCountText != null)
                materialCountText.text = $"{filled}/{EconomyConfig.EnhanceMaterialCount(targetDef.rarity)}";
        }

        // 재료 피커 ───────────────────────────────────────────────────────────

        void OpenPicker()
        {
            if (pickerPanel == null) return;
            pickerPanel.SetActive(true);

            foreach (Transform child in pickerGrid) Destroy(child.gameObject);

            var candidates = new List<OwnedUnitInstance>();
            foreach (var inst in PlayerInventory.Instance.ownedUnitInstances)
            {
                // 객체 비교(==) 대신 instanceId 비교 — 목록이 갱신돼도 같은 기물을 정확히 걸러냄
                if (inst.instanceId == targetInstance.instanceId) continue;
                if (inst.unitName != targetDef.unitName) continue;
                if (selectedMaterials.Exists(m => m != null && m.instanceId == inst.instanceId)) continue;
                candidates.Add(inst);
            }

            foreach (var cand in candidates)
            {
                OwnedUnitInstance captured = cand;
                GameObject cardObj = Instantiate(pickerCardPrefab, pickerGrid);
                PickerCard card = cardObj.GetComponent<PickerCard>();
                if (card != null)
                    card.Initialize(targetDef, cand, (_) => OnPickerCardSelected(captured));
            }

            if (candidates.Count == 0)
            {
                GameObject cardObj = Instantiate(pickerCardPrefab, pickerGrid);
                Button btn = cardObj.GetComponent<Button>();
                if (btn != null) btn.interactable = false;
            }
        }

        void OnPickerCardSelected(OwnedUnitInstance inst)
        {
            if (activeSlotIndex < 0 || activeSlotIndex >= selectedMaterials.Count) return;

            selectedMaterials[activeSlotIndex] = inst;

            // 슬롯 아이콘 업데이트
            Image slotIcon = slotIconImages[activeSlotIndex];
            if (slotIcon != null)
            {
                slotIcon.sprite = targetDef.GetIcon(inst.enhanceLevel);
                slotIcon.color = Color.white;
                slotIcon.enabled = true;
            }

            if (pickerPanel != null) pickerPanel.SetActive(false);
            activeSlotIndex = -1;

            UpdateMaterialCount();
            UpdateStats();
            UpdateEnhanceButton();
        }

        // 강화 스텟 미리보기 ──────────────────────────────────────────────────

        void UpdateStats()
        {
            int lv = targetInstance.enhanceLevel;
            bool allFilled = IsAllSlotsFilled();

            if (hpCurrentText != null) hpCurrentText.text = $"{targetDef.GetEnhancedHP(lv)}";
            if (atkCurrentText != null) atkCurrentText.text = $"{targetDef.GetEnhancedAttack(lv)}";
            if (spdCurrentText != null) spdCurrentText.text = $"{targetDef.GetEnhancedSpeed(lv)}";
            if (defCurrentText != null) defCurrentText.text = $"{targetDef.GetEnhancedDefense(lv):0.##}";

            if (allFilled && lv < 10)
            {
                if (hpAfterText != null) hpAfterText.text = $"→ {targetDef.GetEnhancedHP(lv + 1)}";
                if (atkAfterText != null) atkAfterText.text = $"→ {targetDef.GetEnhancedAttack(lv + 1)}";
                if (spdAfterText != null) spdAfterText.text = $"→ {targetDef.GetEnhancedSpeed(lv + 1)}";
                if (defAfterText != null) defAfterText.text = $"→ {targetDef.GetEnhancedDefense(lv + 1):0.##}";
            }
            else
            {
                if (hpAfterText != null) hpAfterText.text = "→ ?";
                if (atkAfterText != null) atkAfterText.text = "→ ?";
                if (spdAfterText != null) spdAfterText.text = "→ ?";
                if (defAfterText != null) defAfterText.text = "→ ?";
            }

            SetBar(hpBarFill, (float)targetDef.GetEnhancedHP(lv) / targetDef.GetEnhancedHP(10));
            SetBar(atkBarFill, (float)targetDef.GetEnhancedAttack(lv) / targetDef.GetEnhancedAttack(10));
            SetBar(spdBarFill, (float)targetDef.GetEnhancedSpeed(lv) / targetDef.GetEnhancedSpeed(10));
            if (targetDef.GetEnhancedDefense(10) > 0)
                SetBar(defBarFill, (float)targetDef.GetEnhancedDefense(lv) / targetDef.GetEnhancedDefense(10));
            else
                SetBar(defBarFill, 0f);
        }

        void SetBar(RectTransform fill, float ratio)
        {
            if (fill == null) return;
            fill.anchorMin = new Vector2(0, 0);
            fill.anchorMax = new Vector2(Mathf.Clamp01(ratio), 1);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
        }

        // 골드 비용 / 버튼 ────────────────────────────────────────────────────

        int CurrentCost => EconomyConfig.EnhanceCost(targetDef.rarity, targetInstance.enhanceLevel);

        void UpdateGold()
        {
            if (goldCostText != null) goldCostText.text = $"{CurrentCost:N0}";
            if (goldCurrentText != null) goldCurrentText.text = $"{PlayerInventory.Instance.currency:N0}";
        }

        bool _enhancing;

        void UpdateEnhanceButton()
        {
            if (enhanceButton == null) return;
            bool can = !_enhancing
                && IsAllSlotsFilled()
                && targetInstance.enhanceLevel < EconomyConfig.EnhanceMaxLevel
                && PlayerInventory.Instance.currency >= CurrentCost;
            enhanceButton.interactable = can;
        }

        async void OnEnhanceClicked()
        {
            if (_enhancing) return;
            _enhancing = true;
            var restoreLabel = ButtonBusy.Begin(enhanceButton, "강화 중...");

            // 서버 강화 (재료 검증·골드 차감·레벨 상승 모두 서버)
            var r = await PlayerInventory.Instance.EnhanceAsync(targetInstance, selectedMaterials);
            _enhancing = false;
            if (this == null) return;
            restoreLabel();

            if (!r.ok)
            {
                Debug.LogWarning($"[Enhance] 실패: {r.error}");
                Toast.Show(r.error ?? "강화에 실패했습니다.");
                UpdateGold();
                UpdateEnhanceButton();
                return;
            }

            selectedMaterials.Clear();
            SetupTargetPanel();
            SetupSlots();
            UpdateStats();
            UpdateGold();
            UpdateEnhanceButton();
            AudioManager.Instance?.Play("sfx_enhance_complete");
            Toast.Show($"강화 성공 — +{targetInstance.enhanceLevel}");
            onRefreshCallback?.Invoke();
        }

        bool IsAllSlotsFilled()
        {
            foreach (var m in selectedMaterials) if (m == null) return false;
            return selectedMaterials.Count > 0;
        }

        // 강화 유틸 ───────────────────────────────────────────────────────────

        Color GetLevelColor(int level)
        {
            if (level <= 3) return new Color(0.54f, 0.61f, 0.71f);
            if (level <= 6) return new Color(0.29f, 0.62f, 1.00f);
            if (level <= 8) return new Color(0.61f, 0.36f, 0.90f);
            return new Color(0.96f, 0.77f, 0.19f);
        }
        Color GetRarityColor(UnitRarity r)
        {
            switch (r)
            {
                case UnitRarity.Common: return new Color(0.54f, 0.61f, 0.71f);
                case UnitRarity.Rare: return new Color(0.29f, 0.62f, 1.00f);
                case UnitRarity.Epic: return new Color(0.61f, 0.36f, 0.90f);
                case UnitRarity.Legendary: return new Color(0.96f, 0.77f, 0.19f);
                default: return Color.white;
            }
        }
        Sprite GetChipSprite(UnitRarity r) { switch (r) { case UnitRarity.Rare: return chipRare; case UnitRarity.Epic: return chipEpic; case UnitRarity.Legendary: return chipLegendary; default: return chipCommon; } }
        Sprite GetPanelSprite(UnitRarity r) { switch (r) { case UnitRarity.Rare: return panelRare; case UnitRarity.Epic: return panelEpic; case UnitRarity.Legendary: return panelLegendary; default: return panelCommon; } }
        Sprite GetIconBGSprite(UnitRarity r) { switch (r) { case UnitRarity.Rare: return iconBGRare; case UnitRarity.Epic: return iconBGEpic; case UnitRarity.Legendary: return iconBGLegendary; default: return iconBGCommon; } }
        Sprite GetBadgeSpriteByLevel(int level)
        {
            if (level <= 3) return badgeCommon;
            if (level <= 6) return badgeRare;
            if (level <= 8) return badgeEpic;
            return badgeLegendary;
        }

        string GetRarityText(UnitRarity r)
        {
            switch (r) { case UnitRarity.Common: return "커먼"; case UnitRarity.Rare: return "레어"; case UnitRarity.Epic: return "에픽"; case UnitRarity.Legendary: return "레전더리"; default: return ""; }
        }

        string GetAttrText(UnitDefinition unit)
        {
            if (unit.isKing) return "킹";
            if (unit.isPawn) return "폰";
            bool hasRook = (unit.moveAttributes & MovementAttribute.Rook) != 0;
            bool hasBishop = (unit.moveAttributes & MovementAttribute.Bishop) != 0;
            bool hasKnight = (unit.moveAttributes & MovementAttribute.Knight) != 0;
            if (hasRook && hasBishop) return "퀸";
            if (hasRook) return "룩";
            if (hasBishop) return "비숍";
            if (hasKnight) return "나이트";
            return "";
        }
    }
}
