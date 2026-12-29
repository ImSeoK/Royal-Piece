using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using TMPro;
using System.Collections;
using System.Collections.Generic;
using Chess.Core;

namespace Chess.Presentation
{
    public class GachaManager : MonoBehaviour
    {
        [Header("HUD")]
        public TextMeshProUGUI gemText;
        public TextMeshProUGUI pityText;
        public RectTransform pityBarFill;
        public Button backButton;

        [Header("확률 정보 버튼 (코드 생성 — 천장 표시 오른쪽 아래)")]
        [Tooltip("천장 패널 오른쪽 아래 모서리 기준 이동 (x 오른쪽+, y 위+)")]
        public Vector2 oddsButtonOffset = new Vector2(0f, -12f);
        public Vector2 oddsButtonSize   = new Vector2(200f, 64f);

        [Header("대기 화면 (WaitingPanel)")]
        public GameObject waitingPanel;
        public Button singlePullButton;
        public Button tenPullButton;

        [Header("단독 연출 패널 (RevealPanel)")]
        public GameObject revealPanel;
        public Transform revealGrid;           // 피처 카드 1장 스폰 위치

        [Header("결과 확인 (ResultPanel)")]
        public GameObject resultPanel;
        public Transform resultGrid;           // ResultSummaryUI 미연결 시 폴백용
        public Transform singlePullSlot;       // 1연 카드 전용 위치 (10연 featureCardSlot과 별도)
        public Button skipButton;              // 카드 등장 중 표시 → 완료 시 숨김
        public Button pullAgainButton;         // 카드 등장 완료 후 표시
        public Button closeResultButton;

        [Header("프리팹")]
        public GameObject gachaCardPrefab;

[Header("시스템")]
        public GachaSystem gachaSystem;

        [Header("연출")]
        public GachaVFXController vfxController;
        public ResultSummaryUI resultSummaryUI;

        // ─────────────────────────────────────────────
        // 내부 상태
        // ─────────────────────────────────────────────

        private List<UnitDefinition> currentResults  = new List<UnitDefinition>();
        private HashSet<UnitDefinition> preExistingUnits = new HashSet<UnitDefinition>();
        private int  currentFeatureIdx  = 0;
        private bool lastPullWasTen     = false;
        private bool _isPulling         = false;
        private Coroutine revealCoroutine;

        // ─────────────────────────────────────────────
        // Unity 라이프사이클
        // ─────────────────────────────────────────────

        void Start()
        {
            if (gachaSystem == null)
                gachaSystem = FindFirstObjectByType<GachaSystem>();

            if (gachaSystem == null)
            {
                Debug.LogError("[GachaManager] GachaSystem을 찾을 수 없습니다!");
                return;
            }

            RegisterButtons();
            ShowWaitingPanel();
            UpdateHUD();

            // 서버 함수 미리 깨우기 — 첫 뽑기 대기(콜드 스타트) 제거. 결과는 기다리지 않음
            _ = gachaSystem.WarmUpAsync();
        }

        void RegisterButtons()
        {
            if (backButton        != null) backButton.onClick.AddListener(OnBackClicked);
            if (singlePullButton  != null) singlePullButton.onClick.AddListener(OnSinglePullClicked);
            if (tenPullButton     != null) tenPullButton.onClick.AddListener(OnTenPullClicked);
            if (skipButton        != null) skipButton.onClick.AddListener(OnSkipClicked);
            if (pullAgainButton   != null) pullAgainButton.onClick.AddListener(OnPullAgainClicked);
            if (closeResultButton != null) closeResultButton.onClick.AddListener(OnCloseResultClicked);
            CreateOddsButton();
        }

        /// <summary>[확률 정보] 칩 — 씬 수정 없이 코드로 생성. 천장 패널(pityText의 부모) 오른쪽 아래에 붙임.</summary>
        void CreateOddsButton()
        {
            var badge = pityText != null ? pityText.transform.parent as RectTransform : null;
            var hud   = badge != null ? badge.parent as RectTransform : null;
            if (hud == null) { Debug.LogWarning("[GachaManager] 천장 표시를 못 찾아 확률 정보 버튼을 만들지 않음"); return; }

            var font = pityText.font;
            var btn = UIKit.SecondaryButton(hud, "확률 정보", OnOddsClicked, font);
            btn.name = "OddsInfoButton";
            var rt = (RectTransform)btn.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(badge.anchorMax.x, 0f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = oddsButtonOffset;
            rt.sizeDelta = oddsButtonSize;
            var label = btn.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null) label.fontSize = UIKit.T.sizeSmall;
        }

        void OnOddsClicked()
        {
            if (_isPulling) return;
            var canvas = pityText != null ? pityText.canvas : null;
            if (canvas == null) return;
            GachaInfoPopup.Open(canvas.rootCanvas.transform, pityText.font);
        }

        // ─────────────────────────────────────────────
        // 뽑기 진입점
        // ─────────────────────────────────────────────

        async void OnSinglePullClicked()
        {
            if (_isPulling) return;
            if (!CheckGems(gachaSystem.singlePullCost)) return;
            _isPulling = true;
            if (singlePullButton != null) singlePullButton.interactable = false;
            if (tenPullButton    != null) tenPullButton.interactable    = false;
            lastPullWasTen = false;
            currentResults.Clear();
            SnapshotExistingUnits();
            BeginPullFeedback();

            // 서버 뽑기 (젬 차감·확률·천장 모두 서버)
            var results = await gachaSystem.PullAsync(1);
            if (this == null) return;   // 응답 대기 중 씬 이동
            if (results == null || results.Count == 0) { OnPullFailed(); return; }
            currentResults.Add(results[0]);

            if (revealCoroutine != null) StopCoroutine(revealCoroutine);
            revealCoroutine = StartCoroutine(SinglePullSequence());
        }

        async void OnTenPullClicked()
        {
            if (_isPulling) return;
            if (!CheckGems(gachaSystem.tenPullCost)) return;
            _isPulling = true;
            if (singlePullButton != null) singlePullButton.interactable = false;
            if (tenPullButton    != null) tenPullButton.interactable    = false;
            lastPullWasTen = true;
            currentResults.Clear();
            SnapshotExistingUnits();
            BeginPullFeedback();

            var results = await gachaSystem.PullAsync(10);
            if (this == null) return;
            if (results == null || results.Count == 0) { OnPullFailed(); return; }
            currentResults = results;

            if (revealCoroutine != null) StopCoroutine(revealCoroutine);
            revealCoroutine = StartCoroutine(TenPullSequence());
        }

        /// <summary>젬 부족이면 안내 후 false (버튼은 눌리도록 두고 이유를 알려줌)</summary>
        bool CheckGems(int cost)
        {
            int have = PlayerInventory.Instance != null ? PlayerInventory.Instance.gems : 0;
            if (have >= cost) return true;
            Toast.Show($"로열 젬이 부족합니다 (필요 {cost:N0} / 보유 {have:N0})");
            if (pullAgainButton != null) pullAgainButton.interactable = true;
            return false;
        }

        /// <summary>탭 즉시 반응 — 서버 응답을 기다리는 동안 시작음 + 화면 맥동</summary>
        void BeginPullFeedback()
        {
            AudioManager.Instance?.Play("sfx_gacha_start");
            if (vfxController != null) vfxController.StartCharge();
        }

        /// <summary>뽑기 실패 (젬 부족·통신 실패) — 버튼 복구</summary>
        void OnPullFailed()
        {
            if (vfxController != null) vfxController.StopCharge();
            Debug.LogWarning($"[GachaManager] 뽑기 실패: {gachaSystem.LastError}");
            Toast.Show(gachaSystem.LastError ?? "뽑기에 실패했습니다.");
            _isPulling = false;
            UpdateHUD();
        }

        // ─────────────────────────────────────────────
        // 1연 시퀀스
        // ─────────────────────────────────────────────

        IEnumerator SinglePullSequence()
        {
            if (currentResults.Count == 0) yield break;

            currentFeatureIdx = 0;
            UnitDefinition unit = currentResults[0];

            // 이전 결과 클리어 후 VFX (깨끗한 배경에서 재생)
            ClearPreviousResult();
            if (vfxController != null)
                yield return StartCoroutine(vfxController.PlayVFX(unit.rarity));

            AudioManager.Instance?.Play(GetGradeSoundId(unit));

            // VFX 완료 후 패널 열기 + 카드 스폰
            if (resultSummaryUI != null) resultSummaryUI.Clear();
            OpenResultPanel();

            Transform spawnTarget = singlePullSlot != null ? singlePullSlot
                : (resultSummaryUI != null && resultSummaryUI.featureCardSlot != null)
                    ? resultSummaryUI.featureCardSlot : resultGrid;
            GameObject cardObj = SpawnCard(spawnTarget, unit);

            // Epic/Legendary: 카드 탭 → 플립 후 활성화 / Common·Rare: 즉시 활성화
            bool needsFlip = unit.rarity == UnitRarity.Epic || unit.rarity == UnitRarity.Legendary;
            if (needsFlip)
            {
                CardUI card = cardObj?.GetComponent<CardUI>();
                if (card != null)
                {
                    bool flipDone = false;
                    card.EnableTapToFlip(() => flipDone = true);
                    yield return new WaitUntil(() => flipDone);
                }
            }

            // 공개 완료 → 닫기 + 다시뽑기 활성화
            _isPulling = false;
            if (pullAgainButton != null) pullAgainButton.interactable = true;
            if (resultSummaryUI?.confirmButton != null) resultSummaryUI.confirmButton.interactable = true;
        }

        // ─────────────────────────────────────────────
        // 10연 시퀀스
        // ─────────────────────────────────────────────

        IEnumerator TenPullSequence()
        {
            if (currentResults.Count == 0) yield break;

            // 오프닝 VFX (bestUnit 등급 기준, 카드 없이)
            currentFeatureIdx = FindHighestRarityIndex(currentResults);
            UnitDefinition featureUnit = currentResults[currentFeatureIdx];

            bool hasFanfare = currentResults.Exists(u => u != null && u.rarity >= UnitRarity.Epic);
            if (hasFanfare) AudioManager.Instance?.Play("sfx_gacha_fanfare");

            // 이전 결과 클리어 후 VFX (깨끗한 배경에서 재생), 완료 후 패널 전환
            ClearPreviousResult();
            if (vfxController != null)
                yield return StartCoroutine(vfxController.PlayVFX(featureUnit.rarity));

            AudioManager.Instance?.Play(GetGradeSoundId(featureUnit));

            // ResultPanel 직접 전환 (9장 그리드 → bestUnit 순서는 ResultSummaryUI가 처리)
            ShowResultPanel();
        }

        // ─────────────────────────────────────────────
        // 패널 전환
        // ─────────────────────────────────────────────

        void ShowWaitingPanel()
        {
            _isPulling = false;
            SetSkipMode(false);
            SetPanelActive(waitingPanel, true);
            SetPanelActive(revealPanel,  false);
            SetPanelActive(resultPanel,  false);
            UpdateHUD();
        }

        // 패널만 열고 카드 빌드는 하지 않음 (1연용)
        void OpenResultPanel()
        {
            SetPanelActive(waitingPanel, false);
            SetPanelActive(revealPanel,  false);
            SetPanelActive(resultPanel,  true);
            if (pullAgainButton != null) pullAgainButton.interactable = false;
            UpdateHUD();
        }

        void ShowResultPanel()
        {
            SetPanelActive(waitingPanel, false);
            SetPanelActive(revealPanel,  false);
            SetPanelActive(resultPanel,  true);
            BuildResultPanel();
            UpdateHUD();

        }

        void BuildResultPanel()
        {
            if (resultSummaryUI != null)
            {
                if (lastPullWasTen)
                {
                    SetSkipMode(true);
                    resultSummaryUI.RunSetupSequence(currentResults, preExistingUnits, currentFeatureIdx,
                        onComplete: () =>
                        {
                            _isPulling = false;
                            if (skipButton != null) skipButton.gameObject.SetActive(false);
                        },
                        onAllFlipped: () =>
                        {
                            if (pullAgainButton != null) pullAgainButton.interactable = true;
                        });
                }
                else
                {
                    resultSummaryUI.Setup(currentResults, preExistingUnits, currentFeatureIdx);
                    _isPulling = false;
                }
                return;
            }

            // ResultSummaryUI 미연결 시 폴백
            ClearGrid(resultGrid);
            foreach (var unit in currentResults)
                SpawnCard(resultGrid, unit);
        }

        void SetPanelActive(GameObject panel, bool active)
        {
            if (panel != null) panel.SetActive(active);
        }

        // ─────────────────────────────────────────────
        // 버튼 핸들러
        // ─────────────────────────────────────────────

        void OnSkipClicked()
        {
            if (resultSummaryUI != null) resultSummaryUI.SkipSequence();
        }

        void OnPullAgainClicked()
        {
            if (pullAgainButton != null) pullAgainButton.interactable = false;
            if (lastPullWasTen) OnTenPullClicked();
            else                OnSinglePullClicked();
        }

        // 시퀀스 중: 스킵 버튼 표시 + 다시뽑기 잠금 / 완료: 반대
        void SetSkipMode(bool isSkipping)
        {
            if (skipButton      != null) skipButton.gameObject.SetActive(isSkipping);
            if (pullAgainButton != null) pullAgainButton.interactable = !isSkipping;
        }

        void OnCloseResultClicked() => ShowWaitingPanel();

        void OnBackClicked()
        {
            if (revealCoroutine != null) StopCoroutine(revealCoroutine);
            SceneManager.LoadScene("MainMenu");
        }

        // ─────────────────────────────────────────────
        // 헬퍼
        // ─────────────────────────────────────────────

        void SnapshotExistingUnits()
        {
            preExistingUnits.Clear();
            if (PlayerInventory.Instance == null) return;
            foreach (var u in PlayerInventory.Instance.ownedUnits)
                if (u != null) preExistingUnits.Add(u);
        }

        int FindHighestRarityIndex(List<UnitDefinition> results)
        {
            int best = 0;
            for (int i = 1; i < results.Count; i++)
                if (results[i] != null && results[best] != null &&
                    results[i].rarity > results[best].rarity)
                    best = i;
            return best;
        }

        GameObject SpawnCard(Transform grid, UnitDefinition unit)
        {
            if (gachaCardPrefab == null || grid == null) return null;
            bool isNew = !preExistingUnits.Contains(unit);
            GameObject cardObj = Instantiate(gachaCardPrefab, grid);

            RectTransform gridRect = grid as RectTransform;
            if (gridRect != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(gridRect);

            CardUI card = cardObj.GetComponent<CardUI>();
            if (card != null) card.Initialize(unit, isNew);
            return cardObj;
        }

        void ClearPreviousResult()
        {
            SetPanelActive(resultPanel, false);
            ClearGrid(resultGrid);
            if (singlePullSlot != null) ClearGrid(singlePullSlot);
            if (resultSummaryUI != null) resultSummaryUI.Clear();
        }

        void ClearGrid(Transform grid)
        {
            if (grid == null) return;
            foreach (Transform child in grid)
                Destroy(child.gameObject);
        }

        void UpdateHUD()
        {
            if (PlayerInventory.Instance == null) return;

            if (gemText != null)
                gemText.text = PlayerInventory.Instance.gems.ToString("N0");

            if (gachaSystem != null)
            {
                if (pityText != null)
                    pityText.text = gachaSystem.PityCounter.ToString();

                if (pityBarFill != null)
                {
                    float fillAmount = (float)gachaSystem.PityCounter / gachaSystem.pityCap;
                    pityBarFill.anchorMin = new Vector2(0f, 0f);
                    pityBarFill.anchorMax = new Vector2(fillAmount, 1f);
                    pityBarFill.offsetMin = Vector2.zero;
                    pityBarFill.offsetMax = Vector2.zero;
                }

                // 젬이 부족해도 버튼은 눌림 → 탭 시 부족 안내 (CheckGems)
                if (singlePullButton != null) singlePullButton.interactable = !_isPulling;
                if (tenPullButton    != null) tenPullButton.interactable    = !_isPulling;
            }
        }

        string GetGradeSoundId(UnitDefinition unit)
        {
            switch (unit.rarity)
            {
                case UnitRarity.Legendary: return "sfx_gacha_grade_ssr";
                case UnitRarity.Epic:      return "sfx_gacha_grade_sr";
                case UnitRarity.Rare:      return "sfx_gacha_grade_r";
                default:                   return "sfx_gacha_grade_n";
            }
        }
    }
}
