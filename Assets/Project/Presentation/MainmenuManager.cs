using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using Chess.Core;

namespace Chess.Presentation
{
    public class MainMenuManager : MonoBehaviour
    {
        [Header("UI - 공통")]
        public TextMeshProUGUI currencyText;
        public TextMeshProUGUI gemText;

        [Header("UI - 버튼")]
        public Button deckBuilderButton;
        public Button gachaButton;
        public Button inventoryButton;
        public Button startGameButton;
        public Button settingsButton;
        public MainMenuSettingsPanel settingsPanel;

        [Header("Player Card")]
        public TextMeshProUGUI playerNameText;
        public string defaultPlayerName = "플레이어";
        public TextMeshProUGUI totalBattleText;

        [Header("Win Rate Bars")]
        public Image winBarImage;
        public Image loseBarImage;
        public Image drawBarImage;
        public TextMeshProUGUI winPercentText;
        public TextMeshProUGUI losePercentText;
        public TextMeshProUGUI drawPercentText;
        public TextMeshProUGUI winRateText;

        [Header("Rank")]
        public Image rankBadgeOutline;
        public Image rankBadgeBg;
        public TextMeshProUGUI rankText;
        public TextMeshProUGUI rankPointsText;

        [Header("랭크 뱃지 스프라이트 (D/C/B/A/S)")]
        public Sprite rankBadgeSpriteD;
        public Sprite rankBadgeSpriteC;
        public Sprite rankBadgeSpriteB;
        public Sprite rankBadgeSpriteA;
        public Sprite rankBadgeSpriteS;

        // 티어별 내부 BG 색상
        static readonly Color BADGE_BG_S = new Color(0.24f, 0.17f, 0.05f, 1f);
        static readonly Color BADGE_BG_A = new Color(0.16f, 0.10f, 0.30f, 1f);
        static readonly Color BADGE_BG_B = new Color(0.05f, 0.16f, 0.25f, 1f);
        static readonly Color BADGE_BG_C = new Color(0.10f, 0.10f, 0.10f, 1f);
        static readonly Color BADGE_BG_D = new Color(0.08f, 0.08f, 0.08f, 1f);

        [Header("Daily Bonus")]
        public Button dailyBonusButton;

        [Header("Daily Mission (임무판 — 이 카드를 MainMissionBoard가 채움)")]
        public Image missionProgressFill;
        public TextMeshProUGUI missionProgressText;

        [Header("Deck Preview")]
        public Transform deckPreviewRoot;

        [Header("모드 선택 패널")]
        public ModeSelectPanel modeSelectPanel;

        [Header("매칭 대기 UI 참조")]
        public GameObject categoryButtonsParent;

        [Header("샵")]
        public Button shopButton;
        public ShopPanel shopPanel;


        [Header("희귀도별 슬롯 프레임 스프라이트")]
        public Sprite frameCommon;
        public Sprite frameRare;
        public Sprite frameEpic;
        public Sprite frameLegendary;

        void Start()
        {
            // MatchmakingOverlay에 씬 참조 등록
            MatchmakingOverlay.Instance?.RegisterMainMenuRefs(startGameButton, categoryButtonsParent);

            // Firebase 로그인 연동
            if (Chess.Core.FirebaseManager.Instance != null)
            {
                if (Chess.Core.FirebaseManager.Instance.IsLoggedIn)
                    OnFirebaseLogin(Chess.Core.FirebaseManager.Instance.UID);
                else
                    Chess.Core.FirebaseManager.Instance.OnLoginSuccess += OnFirebaseLogin;

                // 서버 데이터가 바뀔 때마다 랭크·재화·데일리 UI 갱신 (실시간)
                Chess.Core.FirebaseManager.Instance.SubscribeDataChanged(OnFirestoreDataReady);
            }

            if (deckBuilderButton != null)
                deckBuilderButton.onClick.AddListener(OnDeckBuilderClicked);

            if (gachaButton != null)
                gachaButton.onClick.AddListener(OnGachaClicked);

            if (inventoryButton != null)
                inventoryButton.onClick.AddListener(OnInventoryClicked);

            if (startGameButton != null)
                startGameButton.onClick.AddListener(OnStartGameClicked);

            if (settingsButton != null)
                settingsButton.onClick.AddListener(() => settingsPanel?.Open());

            if (shopButton != null)
                shopButton.onClick.AddListener(() => shopPanel?.Open());

            if (dailyBonusButton != null)
                dailyBonusButton.onClick.AddListener(OnDailyBonusClicked);


            UpdateCurrency();
            UpdatePlayerCard();
            UpdateWinRate();
            UpdateRank();
            SetupBonusCard();
            UpdateDailyBonus();
            SetupMissionBoard();
            UpdateDeckPreview();
        }

        void Update()
        {
            UpdateCurrency();

        }

        void UpdateCurrency()
        {
            if (PlayerInventory.Instance == null) return;
            if (currencyText != null)
                currencyText.text = PlayerInventory.Instance.currency.ToString("N0");
            if (gemText != null)
                gemText.text = PlayerInventory.Instance.gems.ToString("N0");
        }

        // 전적은 서버 기록(stats) 기준: 온라인(정산된 경기) + AI 대전. 기기에 따로 세지 않음
        static int StatTotal()
        {
            var d = Chess.Core.FirebaseManager.Instance?.CachedData;
            return d == null ? 0 : d.Stat("rankedGames");      // 전투 수·승률 = 랭크전만 (AI는 앱 보고라 제외, 일반전 승률표는 추후)
        }

        static int StatWins()
        {
            var d = Chess.Core.FirebaseManager.Instance?.CachedData;
            return d == null ? 0 : Mathf.Min(d.Stat("rankedGamesWon"), StatTotal());
        }

        void UpdatePlayerCard()
        {
            if (playerNameText != null)
                playerNameText.text = PlayerPrefs.GetString(Chess.Core.FirebaseManager.AccountKey("player_name"), defaultPlayerName);

            int total = StatTotal();
            if (totalBattleText != null)
                totalBattleText.text = $"전투 : {total}";
        }

        void UpdateWinRate()
        {
            int total  = StatTotal();
            int wins   = StatWins();
            int losses = Mathf.Max(0, total - wins);
            int draws  = 0;   // 무승부 없음

            float winRate  = total > 0 ? (float)wins   / total : 0f;
            float loseRate = total > 0 ? (float)losses  / total : 0f;
            float drawRate = total > 0 ? (float)draws   / total : 0f;

            if (winBarImage  != null) winBarImage.fillAmount  = winRate;
            if (loseBarImage != null) loseBarImage.fillAmount = loseRate;
            if (drawBarImage != null) drawBarImage.fillAmount = drawRate;

            if (winPercentText  != null) winPercentText.text  = $"{winRate  * 100:F0}%";
            if (losePercentText != null) losePercentText.text = $"{loseRate * 100:F0}%";
            if (drawPercentText != null) drawPercentText.text = $"{drawRate * 100:F0}%";
            if (winRateText     != null) winRateText.text     = $"승률 : {winRate * 100:F0}";
        }

        void UpdateDeckPreview()
        {
            if (deckPreviewRoot == null) return;
            if (PlayerInventory.Instance == null) return;

            try
            {
                SavedDeckData data = DeckStorage.Load();
                if (data == null || data.customUnitNames == null) return;
                DeckStorage.RemoveUnowned(data, PlayerInventory.Instance.ownedUnitInstances);

                var slots = new List<Image>();
                foreach (Transform child in deckPreviewRoot)
                {
                    var img = child.GetComponent<Image>();
                    if (img != null) slots.Add(img);
                }

                for (int i = 0; i < slots.Count; i++)
                {
                    if (i >= data.customUnitNames.Count) break;

                    var unit = PlayerInventory.Instance.allUnitsDatabase
                        .Find(u => u.unitName == data.customUnitNames[i]);

                    if (unit == null) continue;

                    // 슬롯 Image → 희귀도 프레임
                    slots[i].sprite = GetFrameSprite(unit.rarity);
                    slots[i].color  = Color.white;

                    // 카드 프레임 이미지는 크게 그릴 때용이라 100px 슬롯에선 테두리가 사라짐 → 희귀도 색 테두리를 따로 두름
                    var edge = slots[i].GetComponent<Outline>();
                    if (edge == null) edge = slots[i].gameObject.AddComponent<Outline>();
                    edge.effectColor    = GetRarityEdgeColor(unit.rarity);
                    edge.effectDistance = new Vector2(3f, 3f);
                    edge.useGraphicAlpha = false;

                    // 기존 아이콘 자식 제거 후 새로 생성
                    var existingIcon = slots[i].transform.Find("UnitIcon");
                    if (existingIcon != null) Destroy(existingIcon.gameObject);

                    if (unit.icon != null)
                    {
                        var iconGO   = new GameObject("UnitIcon");
                        iconGO.transform.SetParent(slots[i].transform, false);

                        var iconRect        = iconGO.AddComponent<RectTransform>();
                        iconRect.anchorMin  = new Vector2(0.1f, 0.1f);
                        iconRect.anchorMax  = new Vector2(0.9f, 0.9f);
                        iconRect.offsetMin  = Vector2.zero;
                        iconRect.offsetMax  = Vector2.zero;

                        var iconImg   = iconGO.AddComponent<Image>();
                        iconImg.sprite = unit.icon;
                        iconImg.color  = Color.white;
                    }
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[MainMenu] DeckPreview 로드 실패: {e.Message}");
            }
        }

        Sprite GetFrameSprite(UnitRarity rarity)
        {
            return rarity switch
            {
                UnitRarity.Rare      => frameRare,
                UnitRarity.Epic      => frameEpic,
                UnitRarity.Legendary => frameLegendary,
                _                    => frameCommon,
            };
        }

        static Color GetRarityEdgeColor(UnitRarity rarity) => rarity switch
        {
            UnitRarity.Rare      => new Color32(0x5a, 0xad, 0xff, 0xff),
            UnitRarity.Epic      => new Color32(0xb5, 0x7b, 0xff, 0xff),
            UnitRarity.Legendary => new Color32(0xff, 0xc6, 0x42, 0xff),
            _                    => new Color32(0xaa, 0xaa, 0xaa, 0xff),
        };

        void UpdateRank()
        {
            string rankName  = Chess.Core.RankSystem.GetRankName();
            string tier      = Chess.Core.RankSystem.GetTierLetter();
            Color  tierColor = Chess.Core.RankSystem.GetTierColor();
            Sprite sprite    = GetRankBadgeSprite(tier);
            Color  bgColor   = GetRankBadgeBgColor(tier);

            if (rankBadgeOutline != null)
            {
                rankBadgeOutline.sprite = sprite;
                rankBadgeOutline.color  = tierColor;
            }
            if (rankBadgeBg != null)
            {
                rankBadgeBg.sprite = sprite;
                rankBadgeBg.color  = bgColor;
            }
            if (rankText       != null) rankText.text       = rankName;
            if (rankPointsText != null) rankPointsText.text = Chess.Core.RankSystem.GetPoints().ToString();
        }

        Sprite GetRankBadgeSprite(string tier)
        {
            return tier switch
            {
                "S" => rankBadgeSpriteS,
                "A" => rankBadgeSpriteA,
                "B" => rankBadgeSpriteB,
                "C" => rankBadgeSpriteC,
                _   => rankBadgeSpriteD,
            };
        }

        Color GetRankBadgeBgColor(string tier)
        {
            return tier switch
            {
                "S" => BADGE_BG_S,
                "A" => BADGE_BG_A,
                "B" => BADGE_BG_B,
                "C" => BADGE_BG_C,
                _   => BADGE_BG_D,
            };
        }

        void UpdateDailyBonus()
        {
            if (DailySystem.Instance == null) return;
            if (dailyBonusButton == null) return;

            bool claimed = DailySystem.Instance.IsDailyBonusClaimed();
            dailyBonusButton.interactable = !claimed;

            // 수령 완료 시 버튼을 명확히 회색으로 표시
            var cb = dailyBonusButton.colors;
            cb.disabledColor = new Color(0.35f, 0.35f, 0.35f, 0.75f);
            dailyBonusButton.colors = cb;
        }

        // ─── 출석 카드 (높이 200 → 140, 문구는 실제 보상) ───────────
        const float BonusCardHeight = 140f;

        void SetupBonusCard()
        {
            if (dailyBonusButton == null) return;
            var card = dailyBonusButton.transform.parent as RectTransform;
            if (card == null) return;
            card.sizeDelta = new Vector2(card.sizeDelta.x, BonusCardHeight);

            void Y(string child, float y)
            {
                var t = card.Find(child) as RectTransform;
                if (t != null) t.anchoredPosition = new Vector2(t.anchoredPosition.x, y);
            }
            Y("BonusIcon", -50f);
            Y("BonusTitle", -26f);
            Y("BonusDesc", -74f);
            Y("ClaimButton", -40f);

            var title = card.Find("BonusTitle")?.GetComponent<TextMeshProUGUI>();
            if (title != null) title.text = "출석 보상";
            UpdateBonusDesc();
        }

        void UpdateBonusDesc()
        {
            var card = dailyBonusButton != null ? dailyBonusButton.transform.parent : null;
            var desc = card != null ? card.Find("BonusDesc")?.GetComponent<TextMeshProUGUI>() : null;
            if (desc != null) desc.text = DailySystem.RewardText(EconomyConfig.AttendanceGems, EconomyConfig.AttendanceCurrency);
        }

        // ─── 임무판 (일일·주간·업적·우편) ────────────────────────────
        void SetupMissionBoard()
        {
            var card = missionProgressFill != null ? missionProgressFill.transform.parent : null;
            if (card == null || card.GetComponent<MainMissionBoard>() != null) return;

            var title = card.Find("MissionTitle")?.GetComponent<TextMeshProUGUI>();
            var icon  = card.Find("MissionIcon") as RectTransform;
            TMP_FontAsset font = title != null ? title.font : missionProgressText != null ? missionProgressText.font : null;

            card.gameObject.AddComponent<MainMissionBoard>().Init(
                font, missionProgressFill.sprite, title, icon,
                card.Find("MissionDesc")?.gameObject,
                card.Find("MissionProgress")?.gameObject,
                missionProgressFill.gameObject,
                missionProgressText != null ? missionProgressText.gameObject : null);
        }

        async void OnDailyBonusClicked()
        {
            if (DailySystem.Instance == null) return;
            if (dailyBonusButton != null) dailyBonusButton.interactable = false;
            await DailySystem.Instance.ClaimDailyBonusAsync();
            if (this == null) return;
            UpdateDailyBonus();
            UpdateBonusDesc();
        }

        void OnFirebaseLogin(string uid)
        {
            Chess.Core.FirebaseManager.Instance.OnLoginSuccess -= OnFirebaseLogin;
            Debug.Log($"[MainMenu] Firebase 로그인 완료: {uid}");
            // player_name이 없으면 UID 앞 8자리를 기본 이름으로 사용
            string nameKey = Chess.Core.FirebaseManager.AccountKey("player_name");
            if (!PlayerPrefs.HasKey(nameKey))
            {
                string shortId = uid.Length >= 8 ? uid[..8] : uid;
                PlayerPrefs.SetString(nameKey, shortId);
                PlayerPrefs.Save();
                UpdatePlayerCard();
            }
        }

        void OnDestroy()
        {
            Chess.Core.FirebaseManager.Instance?.UnsubscribeDataChanged(OnFirestoreDataReady);
        }

        void OnFirestoreDataReady(Chess.Core.FirestorePlayerData data)
        {
            if (data == null || this == null) return;
            // 랭크 포인트 서버 값 반영
            Chess.Core.RankSystem.SetFromServer(data.rankPoints);
            UpdateRank();
            UpdateCurrency();
            UpdateDailyBonus();
            UpdateBonusDesc();   // 경제 설정이 늦게 와도 반영
            UpdatePlayerCard();
            UpdateWinRate();
        }

        void OnDeckBuilderClicked() => SceneManager.LoadScene("DeckBuilder");
        void OnGachaClicked()       => SceneManager.LoadScene("Gacha");
        void OnInventoryClicked()   => SceneManager.LoadScene("Inventory");

        void OnStartGameClicked()
        {
            if (PlayerInventory.Instance == null)
            {
                Debug.LogError("[MainMenu] PlayerInventory가 없습니다!");
                return;
            }

            // 완성된 덱(킹·폰·기물 7개)이 아니면 모드 선택(AI·일반·랭크) 자체를 열지 않음 — 인게임·매칭 진입 전에 차단
            string deckError = null;
            if (!DeckStorage.HasDeck() || !LoadAndTransferDeck(out deckError))
            {
                Debug.LogWarning($"[MainMenu] 덱 미완성 → 덱 빌더로 이동 ({deckError ?? "저장된 덱 없음"})");
                Toast.Show("덱이 완성되지 않았습니다. 덱을 구성해 주세요.");
                SceneManager.LoadScene("DeckBuilder");
                return;
            }

            // 덱 전달 완료 후 모드 선택
            if (modeSelectPanel != null)
                modeSelectPanel.Open(OnModeSelected);
            else
                OnModeSelected(Chess.Core.GameMode.AI);
        }

        bool LoadAndTransferDeck(out string error)
        {
            error = null;
            try
            {
                var owned = PlayerInventory.Instance.ownedUnitInstances;
                SavedDeckData data = DeckStorage.Load();

                // 보유하지 않은 기물은 덱에서 제거 (판 기물·다른 계정 덱으로 대전하는 것 방지)
                if (data != null && DeckStorage.RemoveUnowned(data, owned))
                {
                    DeckStorage.Save(data);
                    Debug.LogWarning("[MainMenu] 보유하지 않은 기물을 덱에서 제거했습니다.");
                }

                if (data == null || data.customUnitNames == null || data.customUnitNames.Count == 0)
                {
                    error = "덱 데이터가 비어 있습니다.";
                    Debug.LogWarning("[MainMenu] 덱 데이터가 비어있습니다!");
                    return false;
                }

                PlayerDeck playerDeck = ScriptableObject.CreateInstance<PlayerDeck>();
                playerDeck.customUnits = new List<UnitDefinition>();
                playerDeck.customUnitEnhanceLevels = new List<int>();

                // 이름 → 실제 보유 인스턴스 (강화 레벨을 대전에 반영하기 위함)
                var instances = DeckStorage.PickInstances(data.customUnitNames, owned);
                var deckUnits = new List<UnitDefinition>();
                for (int i = 0; i < data.customUnitNames.Count; i++)
                {
                    string unitName = data.customUnitNames[i];
                    UnitDefinition unit = PlayerInventory.Instance.GetDefinition(unitName);
                    if (unit != null && instances[i] != null)
                    {
                        playerDeck.customUnits.Add(unit);
                        playerDeck.customUnitEnhanceLevels.Add(instances[i].enhanceLevel);
                        playerDeck.customUnitInstanceIds.Add(instances[i].instanceId);
                        deckUnits.Add(unit);
                    }
                    else
                        Debug.LogWarning($"[MainMenu] 유닛을 찾을 수 없음: {unitName}");
                }

                if (!string.IsNullOrEmpty(data.kingName))
                {
                    playerDeck.king = PlayerInventory.Instance.GetDefinition(data.kingName);
                    playerDeck.kingEnhanceLevel = DeckStorage.PickInstances(new List<string> { data.kingName }, owned)[0]?.enhanceLevel ?? 0;
                }

                if (!string.IsNullOrEmpty(data.pawnName))
                {
                    playerDeck.pawn = PlayerInventory.Instance.GetDefinition(data.pawnName);
                    playerDeck.pawnEnhanceLevel = DeckStorage.PickInstances(new List<string> { data.pawnName }, owned)[0]?.enhanceLevel ?? 0;
                }

                if (data.selectedSkillNames != null && data.selectedSkillNames.Count > 0)
                {
                    foreach (string skillName in data.selectedSkillNames)
                    {
                        SkillDefinition found = FindSkillInUnits(skillName, deckUnits);
                        if (found != null)
                        {
                            playerDeck.selectedActiveSkills.Add(found);
                            Debug.Log($"[MainMenu] 스킬 로드: {skillName}");
                        }
                        else
                            Debug.LogWarning($"[MainMenu] 스킬을 찾을 수 없음: {skillName}");
                    }
                }

                // 인게임(GameManager)과 같은 기준으로 검사 — 통과 못 하면 대전에 들어가지 않음
                if (!playerDeck.IsValid(out error))
                {
                    Debug.LogWarning($"[MainMenu] 덱 검증 실패: {error}");
                    return false;
                }

                if (DeckTransfer.Instance != null)
                {
                    DeckTransfer.Instance.Player0Deck = playerDeck;
                    Debug.Log($"[MainMenu] 덱 로드 완료 — 유닛 {playerDeck.customUnits.Count}개, 스킬 {playerDeck.selectedActiveSkills.Count}개");
                    return true;
                }
                else
                {
                    error = "DeckTransfer 없음";
                    Debug.LogError("[MainMenu] DeckTransfer가 없습니다!");
                    return false;
                }
            }
            catch (System.Exception e)
            {
                error = e.Message;
                Debug.LogError($"[MainMenu] 덱 로드 중 에러: {e.Message}");
                return false;
            }
        }

        SkillDefinition FindSkillInUnits(string skillName, List<UnitDefinition> units)
        {
            foreach (var unit in units)
            {
                if (unit == null) continue;

                if (unit.activeSkill != null && unit.activeSkill.skillName == skillName)
                    return unit.activeSkill;

                foreach (var passive in unit.passiveSkills)
                    if (passive != null && passive.skillName == skillName)
                        return passive;
            }
            return null;
        }

        // ─── 모드 선택 → 씬 전환 / 온라인 매칭 ───────────────────────

        void OnModeSelected(Chess.Core.GameMode mode)
        {
            if (mode == Chess.Core.GameMode.AI)
            {
                SceneManager.LoadScene("SampleScene");
                return;
            }

            // Normal / Ranked → 온라인 매칭
            StartOnlineMatchmaking(mode);
        }

        void StartOnlineMatchmaking(Chess.Core.GameMode mode)
        {
            if (Chess.Core.PhotonManager.Instance == null)
            {
                Debug.LogError("[MainMenu] PhotonManager 없음 — AI 모드로 대체");
                SceneManager.LoadScene("SampleScene");
                return;
            }

            if (MatchmakingOverlay.Instance == null)
            {
                Debug.LogError("[MainMenu] MatchmakingOverlay 없음!");
                return;
            }

            MatchmakingOverlay.Instance.StartMatchmaking(mode);
        }

    }
}
