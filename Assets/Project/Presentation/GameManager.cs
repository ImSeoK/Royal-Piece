using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine.UI;
using Chess.Core;
using Chess.Simulation;

namespace Chess.Presentation
{
    public class GameManager : MonoBehaviour
    {
        [Header("Prefabs")]
        public GameObject unitViewPrefab;
        public BuffIconConfig buffIconConfig;

        [Header("UI")]
        public VictoryUI victoryUI;
        public UnitInfoPanel unitInfoPanel;
        public EnemyUnitInfoPanel enemyUnitInfoPanel;
        public PlayerInfoUI myPlayerInfoUI;
        public PlayerInfoUI enemyPlayerInfoUI;

        [Header("Skill Slots")]
        public SkillSlotUI skillSlot1;
        public SkillSlotUI skillSlot2;

        [Header("Settings")]
        public Button menuButton;
        public InGameSettingsPanel inGameSettingsPanel;

        [Header("Deck")]
        public PlayerDeck player0Deck;
        public PlayerDeck player1Deck;

        [Header("관전 모드")]
        public int spectatorMatchCount = 5;
        public TMPro.TextMeshProUGUI matchInfoText;

        // 온라인 모드
        private bool _isOnlineMode;
        private int  _localPlayerID;          // Host=0, Client=1
        private bool _waitingForOnlineSetup;
        private bool _gameEnded;   // 온라인: 결과 처리 완료 여부 (이탈/항복/킹 사망 중복 처리 방지)

        // 게임 이벤트 로그 (Phase 5 Cloud Function 검증용)
        [System.Serializable]
        struct MoveLog
        {
            public int    turn;
            public int    playerID;
            public string eventType;    // "move" | "skill_range" | "skill_single" | "passive_target"
            public string unitName;
            public int    fromX, fromY;
            public int    toX,   toY;
            public string skillName;    // skill_* / passive_target 이벤트용
            public int    targetUnitId; // skill_single / passive_target용 (-1 = 없음)
        }
        private List<MoveLog> _moveLogs = new List<MoveLog>();
        private int _turnCount;

        private BoardState board;
        private Dictionary<int, UnitView> unitViews = new Dictionary<int, UnitView>();
        private int nextUnitID = 0;

        private UnitState selectedUnit;
        private List<Vector2Int> validMoves = new List<Vector2Int>();

        private SkillDefinition pendingActiveSkill;
        private int pendingActiveSkillSlot = -1;
        private bool isSelectingActiveSkillTarget = false;

        private SkillDefinition pendingPassiveSkill;
        private UnitState pendingPassiveCaster;
        private List<Vector2Int> pendingPassiveValidMoves;
        private bool isSelectingPassiveSkillTarget = false;
        private UnitState passiveSkillSelectedTarget = null;
        private bool passiveTargetConfirmed = false;

        private TurnManager turnManager;
        private BoardVisualizer boardVisualizer;
        private CombatAnimator combatAnimator;

        private bool hasMovedThisTurn = false;
        private int[] skillSlotRemainingUses = new int[2];

        // 턴당 패시브 1회 제한 추적 (unitId, skillName)
        private HashSet<(int, string)> _passivesFiredThisTurn = new HashSet<(int, string)>();

        [Header("랭크 패널")]

        private int completedMatches = 0;
        private List<int> matchWinners = new List<int>();
        private bool isRankedMode = false;

        void Start()
        {
            menuButton?.onClick.AddListener(() => inGameSettingsPanel?.Open());

            turnManager = GetComponent<TurnManager>();
            boardVisualizer = GetComponent<BoardVisualizer>();
            if (turnManager.turnUI != null) turnManager.turnUI.OnTimeUp += HandleTurnTimeUp;
            combatAnimator = GetComponent<CombatAnimator>();

            if (DeckTransfer.Instance?.Player0Deck != null)
                player0Deck = DeckTransfer.Instance.Player0Deck;

            isRankedMode  = DeckTransfer.Instance?.CurrentMode == GameMode.Ranked;
            _isOnlineMode = DeckTransfer.Instance?.CurrentMode != GameMode.AI;
            inGameSettingsPanel?.Initialize(this, isRankedMode);

            if (_isOnlineMode)
            {
                _waitingForOnlineSetup = true;
                turnManager.useAI = false;
                if (PhotonManager.Instance != null)
                {
                    PhotonManager.Instance.OnOpponentLeft   += HandleOpponentLeft;
                    PhotonManager.Instance.OnConnectionLost += HandleConnectionLost;
                }
                // NetworkGameBridge.Spawned() 이후 OnDecksReady() 호출까지 대기
            }
            else
            {
                BoardVisualizer.IsFlipped = false;  // 오프라인: P0가 항상 아래
                player1Deck = GenerateAIDeck();
                InitializeGame();
            }
        }

        /// <summary>온라인 모드: NetworkGameBridge에서 양쪽 덱 준비 완료 시 호출.</summary>
        public void OnDecksReady(PlayerDeck p0Deck, PlayerDeck p1Deck, int localPlayerID)
        {
            _localPlayerID         = localPlayerID;
            _waitingForOnlineSetup = false;
            player0Deck            = p0Deck;
            player1Deck            = p1Deck;
            BoardVisualizer.IsFlipped = (localPlayerID == 1);  // Player 2는 보드 반전
            // 양쪽이 같은 세션 이름으로 시드 → 무작위 대상 스킬 결과 동기화
            Chess.Simulation.SkillExecutor.SetRandomSeed(NetworkGameBridge.Instance?.SessionId ?? "");
            Debug.Log($"[GameManager] 온라인 덱 준비 완료 LocalPlayer={localPlayerID} IsFlipped={BoardVisualizer.IsFlipped}");
            // 상대 덱은 게임 시작 전에 받은 그대로 기록 (결과 보고 때 서버가 상대가 등록한 덱과 대조)
            _opponentDeckSeen = DeckToServer(localPlayerID == 0 ? p1Deck : p0Deck, null);
            if (turnManager.turnUI != null) turnManager.turnUI.localPlayerID = localPlayerID;
            InitializeGame();
            _registerTask = RegisterMatch();
        }

        // ─── 온라인 경기 등록 / 결과 보고 (서버가 양쪽 등록·보고를 대조) ─────────────
        Task<ServerApi.Result> _registerTask;
        Dictionary<string, object> _opponentDeckSeen;

        /// <summary>
        /// 덱 → 서버 전송 형태. instanceIds 를 주면 내 덱(등록용: 보유 인스턴스 id), 없으면 상대 덱(보고용: 이름·강화 레벨).
        /// 서버 match.js verifyDeck / seenDeckSig 와 같은 형태.
        /// </summary>
        static Dictionary<string, object> DeckToServer(PlayerDeck deck, List<string> instanceIds)
        {
            if (deck == null) return null;
            var units = new List<object>();
            if (instanceIds != null)
                foreach (var id in instanceIds) units.Add(id);
            else
                for (int i = 0; i < deck.customUnits.Count; i++)
                    units.Add(new Dictionary<string, object>
                    {
                        { "unitName",     deck.customUnits[i] != null ? deck.customUnits[i].unitName : "" },
                        { "enhanceLevel", i < deck.customUnitEnhanceLevels.Count ? deck.customUnitEnhanceLevels[i] : 0 },
                    });
            return new Dictionary<string, object>
            {
                { "units",       units },
                { "king",        deck.king != null ? deck.king.unitName : "" },
                { "pawn",        deck.pawn != null ? deck.pawn.unitName : "" },
                { "kingEnhance", deck.kingEnhanceLevel },
                { "pawnEnhance", deck.pawnEnhanceLevel },
            };
        }

        /// <summary>대전 시작: "이 방(세션)에서 이 상대와 경기한다"를 서버에 등록. 양쪽이 서로를 지목해야 경기로 인정된다.</summary>
        async Task<ServerApi.Result> RegisterMatch()
        {
            try
            {
                if (FirebaseManager.Instance == null || !FirebaseManager.Instance.IsServerAvailable)
                {
                    Debug.Log("[Match] 경기 등록 생략: 서버 미사용 (ParrelSync 클론 등)");
                    return null;
                }
                string matchId     = NetworkGameBridge.Instance?.SessionId;
                string opponentUid = NetworkGameBridge.Instance?.GetPlayerUID(1 - _localPlayerID);
                if (string.IsNullOrEmpty(matchId) || string.IsNullOrEmpty(opponentUid))
                {
                    Debug.LogWarning($"[Match] 경기 등록 불가: session='{matchId}', opponent='{opponentUid}'");
                    return null;
                }
                // 내 덱: 메인메뉴가 보유 인스턴스로 구성한 원본 (서버가 실제 보유 여부 확인)
                var myDeck = DeckTransfer.Instance?.Player0Deck;
                var r = await ServerApi.Call("registerMatch", new Dictionary<string, object>
                {
                    { "matchId",     matchId },
                    { "opponentUid", opponentUid },
                    { "ranked",      isRankedMode },
                    { "deck",        DeckToServer(myDeck, myDeck?.customUnitInstanceIds) },
                });
                if (r.ok) Debug.Log($"[Match] 경기 등록: {matchId} → {r.Str("status")}");
                else      Debug.LogWarning($"[Match] 경기 등록 실패 ({r.code}): {r.error}");
                return r;
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[Match] 경기 등록 중 예외: {e}");
                return null;
            }
        }

        void OnDestroy()
        {
            if (turnManager != null && turnManager.turnUI != null) turnManager.turnUI.OnTimeUp -= HandleTurnTimeUp;
            if (PhotonManager.Instance != null)
            {
                PhotonManager.Instance.OnOpponentLeft   -= HandleOpponentLeft;
                PhotonManager.Instance.OnConnectionLost -= HandleConnectionLost;
            }
        }

        /// <summary>온라인: 상대가 대전 중 나감 → 기권승 처리. 게임 시작 전이면 매치 취소.</summary>
        void HandleOpponentLeft()
        {
            if (!_isOnlineMode || _gameEnded) return;
            if (_waitingForOnlineSetup) { AbortOnlineMatch("상대가 게임 시작 전에 나감"); return; }
            Debug.Log("[GameManager] 상대 이탈 → 기권승 처리");
            ReceiveSurrender(1 - _localPlayerID, "disconnect");
        }

        /// <summary>온라인: 내 연결이 끊김 → 기권패 처리 (끊긴 쪽이 패배). 게임 시작 전이면 매치 취소.</summary>
        void HandleConnectionLost(string reason)
        {
            if (!_isOnlineMode || _gameEnded) return;
            if (_waitingForOnlineSetup) { AbortOnlineMatch($"연결 끊김: {reason}"); return; }
            Debug.LogWarning($"[GameManager] 연결 끊김({reason}) → 기권패 처리");
            ShowForfeitDefeat(isRankedMode);
        }

        void AbortOnlineMatch(string reason)
        {
            _gameEnded = true;
            Debug.LogWarning($"[GameManager] 매치 취소 — {reason}");
            PhotonManager.Instance?.Disconnect();
            UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
        }

        /// <summary>온라인 모드: 항복 버튼 클릭 시 RPC 전송.</summary>
        public void NotifyForfeit()
        {
            if (_isOnlineMode)
                NetworkGameBridge.Instance?.RPC_Surrender(_localPlayerID);
        }

        /// <summary>항복한 플레이어에게 DEFEAT 패널 표시 + 전적/랭크 처리.</summary>
        public void ShowForfeitDefeat(bool rankedMode)
        {
            if (_gameEnded) return;
            _gameEnded = true;
            enabled = false;

            int opponentID = 1 - _localPlayerID;  // 항복자 기준 상대 = 승자
            // 전적은 서버가 기록 (온라인: 경기 정산, AI: reportAiGame) — 메인메뉴는 서버 stats 를 표시

            // 보상은 서버가 대전 로그를 검증한 뒤 지급 — 여기는 예상값 표시만
            if (!_isOnlineMode) DailySystem.Instance?.ReportAiGame(false);
            _ = SubmitGameLog(opponentID, "forfeit");
            ShowResult(opponentID, rankedMode);
        }

        /// <summary>온라인 모드: 상대가 항복 RPC를 보냈을 때 호출 → 본인은 승리.</summary>
        public void ReceiveSurrender(int surrenderingPlayerID, string endReason = "forfeit")
        {
            if (surrenderingPlayerID == _localPlayerID) return;  // 자기 자신이 보낸 항복은 무시
            if (_gameEnded) { Debug.Log("[GameManager] 항복 수신했지만 이미 게임 종료 상태 → 무시"); return; }
            _gameEnded = true;
            Debug.Log($"[GameManager] 상대 항복 수신 → 승리");
            enabled = false;
            _ = SubmitGameLog(_localPlayerID, endReason);
            ShowResult(_localPlayerID, isRankedMode);
        }

        /// <summary>
        /// 결과 패널 표시. 골드·랭크 점수는 서버가 대전 로그 검증 후 지급하므로 여기 숫자는 예상값.
        /// AI 대전은 재화 보상 없음 (업적 진행만).
        /// </summary>
        void ShowResult(int winnerID, bool rankedMode)
        {
            bool localWin = winnerID == _localPlayerID;
            int gold = _isOnlineMode ? (localWin ? EconomyConfig.MatchGoldWin : EconomyConfig.MatchGoldLoss) : 0;
            int rankDelta = rankedMode && _isOnlineMode ? Chess.Core.RankSystem.PredictDelta(localWin) : 0;
            int ownedAfter = (PlayerInventory.Instance?.currency ?? 0) + gold;
            int pointsAfter = Mathf.Max(0, Chess.Core.RankSystem.GetPoints() + rankDelta);
            victoryUI?.Show(winnerID, gold, 0, rankDelta, rankedMode, _localPlayerID, !_isOnlineMode, ownedAfter, pointsAfter,
                            noReward: !_isOnlineMode);
        }

        /// <summary>온라인 모드: 상대방 이동 RPC 수신 시 호출.</summary>
        public void ExecuteRemoteMove(int unitId, Vector2Int targetPos)
        {
            UnitState unit = null;
            foreach (var u in board.GetAllUnits())
                if (u.id == unitId) { unit = u; break; }

            if (unit == null)
            {
                Debug.LogWarning($"[GameManager] ExecuteRemoteMove: unitId={unitId} 없음");
                return;
            }
            ExecuteMove(unit, targetPos);
        }

        void InitializeGame()
        {
            board = new BoardState();
            boardVisualizer.Initialize(board);
            boardVisualizer.CreateBoard();
            combatAnimator.Initialize(unitViews);
            turnManager.Initialize(board, ExecuteMove);

            if (player0Deck != null && player1Deck != null)
            {
                SetupUnitsFromDeck(player0Deck, 0);
                SetupUnitsFromDeck(player1Deck, 1);
            }
            else
            {
                Debug.LogError("[Deck] PlayerDeck not assigned!");
            }

            RefreshPlayerInfoUI();

            SetupSkillSlots();
            AudioManager.Instance?.Play("sfx_battle_start");
            UpdateMatchCountText();
        }

        /// <summary>
        /// 플레이어 정보 패널 갱신. 내 칸 = 이 기기 플레이어(_localPlayerID), 상대 칸 = 반대쪽.
        /// 이름·랭크: 나는 기기 값, 온라인 상대는 덱 교환 때 받은 값(표시용), AI는 "AI".
        /// </summary>
        void RefreshPlayerInfoUI()
        {
            var me    = turnManager.GetPlayerData(_localPlayerID);
            var enemy = turnManager.GetPlayerData(1 - _localPlayerID);
            if (me == null || enemy == null) return;

            if (!turnManager.IsSpectatorMode)
            {
                string myName = PlayerPrefs.GetString(FirebaseManager.AccountKey("player_name"), "");
                if (!string.IsNullOrEmpty(myName)) me.playerName = myName;
                me.rankPoints = RankSystem.GetPoints();
            }

            if (_isOnlineMode && NetworkGameBridge.Instance != null)
            {
                int oppID = 1 - _localPlayerID;
                string oppName = NetworkGameBridge.Instance.GetPlayerName(oppID);
                enemy.playerName = string.IsNullOrEmpty(oppName) ? "상대" : oppName;
                enemy.rankPoints = NetworkGameBridge.Instance.GetPlayerRankPoints(oppID);
                enemy.isAI       = false;
            }

            myPlayerInfoUI?.UpdateInfo(me);
            enemyPlayerInfoUI?.UpdateInfo(enemy);
        }

        PlayerDeck GenerateAIDeck()
        {
            if (PlayerInventory.Instance == null)
            {
                Debug.LogError("[AI Deck] PlayerInventory가 없습니다.");
                return player1Deck;
            }

            var db = PlayerInventory.Instance.allUnitsDatabase;
            var king = db.Find(u => u.isKing);
            var pawn = db.Find(u => u.isPawn);
            var pool = db.Where(u => !u.isKing && !u.isPawn && u.rarity <= UnitRarity.Epic).ToList();

            if (king == null || pawn == null)
            {
                Debug.LogError("[AI Deck] King 또는 Pawn 유닛을 찾을 수 없습니다.");
                return player1Deck;
            }

            if (pool.Count == 0)
            {
                Debug.LogError("[AI Deck] Rare 이하 유닛이 없습니다.");
                return player1Deck;
            }

            var deck = ScriptableObject.CreateInstance<PlayerDeck>();
            deck.king = king;
            deck.pawn = pawn;
            deck.customUnits = new List<UnitDefinition>();
            for (int i = 0; i < deck.maxCustomUnits; i++)
                deck.customUnits.Add(pool[Random.Range(0, pool.Count)]);

            return deck;
        }

        void SetupSkillSlots()
        {
            if (player0Deck == null) return;

            var skills = player0Deck.selectedActiveSkills;

            var skill1 = skills != null && skills.Count > 0 ? skills[0] : null;
            var skill2 = skills != null && skills.Count > 1 ? skills[1] : null;

            skillSlotRemainingUses[0] = skill1?.maxUseCount ?? 0;
            skillSlotRemainingUses[1] = skill2?.maxUseCount ?? 0;

            skillSlot1?.SetSkill(skill1, _ => OnSkillUsed(0));
            skillSlot2?.SetSkill(skill2, _ => OnSkillUsed(1));
        }

        void OnSkillUsed(int slotIndex)
        {
            if (turnManager.CurrentPlayer != _localPlayerID) return;
            if (hasMovedThisTurn) return;
            if (skillSlotRemainingUses[slotIndex] <= 0) return;

            // 대상 선택 중 같은 스킬 버튼을 다시 탭 → 취소 (모바일엔 우클릭이 없음)
            if (isSelectingActiveSkillTarget && pendingActiveSkillSlot == slotIndex)
            {
                CancelActiveSkillTargeting();
                return;
            }

            SkillDefinition skill = slotIndex == 0 ? skillSlot1?.Skill : skillSlot2?.Skill;
            if (skill == null) return;

            if (skill.targetType == SkillTargetType.SingleEnemy ||
                skill.targetType == SkillTargetType.SingleAlly)
            {
                // 타게팅 확정 후 차감 — 취소 시 횟수 낭비 방지
                pendingActiveSkill = skill;
                pendingActiveSkillSlot = slotIndex;
                isSelectingActiveSkillTarget = true;
                ShowActiveSkillTargetHighlights(skill);
            }
            else
            {
                skillSlotRemainingUses[slotIndex]--;
                UpdateSkillSlotUI(slotIndex);

                // 시전 사운드
                string castSfx = !string.IsNullOrEmpty(skill.castSoundId) ? skill.castSoundId : "sfx_skill_activate";
                AudioManager.Instance?.Play(castSfx);

                // 시전자 위치 이펙트
                UnitState rangeCaster = board.GetAllUnits().FirstOrDefault(u => u.IsAlive && u.ownerID == _localPlayerID && u.definition.activeSkill == skill);
                GlowCaster(rangeCaster);
                if (skill.castEffectPrefab != null && rangeCaster != null && unitViews.ContainsKey(rangeCaster.id))
                    StartCoroutine(combatAnimator.PlaySkillEffect(skill.castEffectPrefab, unitViews[rangeCaster.id].transform.position));

                // 영향받는 타겟 계산 (hitEffect / hitSound 재생용)
                bool targetEnemy = skill.targetType == SkillTargetType.RangeEnemy;
                var rangeTargets = board.GetAllUnits()
                    .Where(u => u.IsAlive && (targetEnemy ? u.ownerID != _localPlayerID : u.ownerID == _localPlayerID))
                    .ToList();

                SkillExecutor.ExecuteActive(skill, board, _localPlayerID);

                _moveLogs.Add(new MoveLog { turn = _turnCount++, playerID = _localPlayerID, eventType = "skill_range", skillName = skill.skillName, targetUnitId = -1 });

                if (_isOnlineMode)
                    NetworkGameBridge.Instance?.RPC_SendActiveSkill(_localPlayerID, skill.skillName, -1);

                foreach (var t in rangeTargets)
                {
                    if (!unitViews.ContainsKey(t.id)) continue;
                    if (!string.IsNullOrEmpty(skill.hitSoundId))
                        AudioManager.Instance?.Play(skill.hitSoundId);
                    if (skill.hitEffectPrefab != null)
                        StartCoroutine(combatAnimator.PlaySkillEffect(skill.hitEffectPrefab, unitViews[t.id].transform.position));
                }

                foreach (var view in unitViews.Values)
                {
                    view.UpdatePosition();
                    view.UpdateVisuals();
                }
            }
        }

        void ShowActiveSkillTargetHighlights(SkillDefinition skill)
        {
            bool targetAlly = skill.targetType == SkillTargetType.SingleAlly;
            var validPositions = board.GetAllUnits()
                .Where(u => u.IsAlive && (targetAlly ? u.ownerID == 0 : u.ownerID != 0))
                .Select(u => u.position)
                .ToList();
            boardVisualizer.ShowSkillTargetHighlights(validPositions, targetAlly, 0);
        }

        void UpdateSkillSlotUI(int slotIndex)
        {
            int remaining = skillSlotRemainingUses[slotIndex];
            if (slotIndex == 0) skillSlot1?.UpdateUses(remaining);
            else skillSlot2?.UpdateUses(remaining);
        }

        void Update()
        {
            if (_waitingForOnlineSetup) return;

            // 유닛 정보 표시는 턴/AI 상태 무관하게 항상 처리
            HandleInfoClick();

            if (turnManager.IsAIThinking) return;

            if (turnManager.IsSpectatorMode)
                turnManager.StartAITurn();
            else if (turnManager.CurrentPlayer == _localPlayerID)
                HandleInput();
            else if (turnManager.UseAI)
                turnManager.StartAITurn();
            // else: 온라인 상대 턴 → RPC 수신 대기
        }

        void HandleInfoClick()
        {
            if (!PointerInput.PressedThisFrame(out Vector3 screenPos)) return;

            Vector3 worldPos = Camera.main.ScreenToWorldPoint(screenPos);
            Vector2Int gridPos = BoardVisualizer.WorldToGrid(worldPos);

            if (!board.IsInBounds(gridPos)) return;

            if (board.TryGetUnit(gridPos, out UnitState unit))
            {
                if (unit.ownerID == _localPlayerID)
                    unitInfoPanel?.Show(unit);
                else
                    enemyUnitInfoPanel?.Show(unit);
            }
            else
            {
                unitInfoPanel?.Hide();
                enemyUnitInfoPanel?.Hide();
            }
        }

        void HandleInput()
        {
            // 우클릭으로 액티브 스킬 타게팅 취소 (횟수 차감 없음)
            if (PointerInput.RightClickedThisFrame() && isSelectingActiveSkillTarget)
            {
                CancelActiveSkillTargeting();
                return;
            }

            if (!PointerInput.PressedThisFrame(out Vector3 screenPos)) return;

            Vector3 worldPos = Camera.main.ScreenToWorldPoint(screenPos);
            Vector2Int gridPos = BoardVisualizer.WorldToGrid(worldPos);

            if (!board.IsInBounds(gridPos)) return;

            if (isSelectingActiveSkillTarget)
            {
                HandleActiveSkillTargetSelection(gridPos);
                return;
            }

            if (isSelectingPassiveSkillTarget)
            {
                HandlePassiveSkillTargetSelection(gridPos);
                return;
            }

            if (hasMovedThisTurn) return;

            HandleClick(gridPos);
        }

        /// <summary>
        /// 턴 시간 초과 — 내 턴일 때만 내 기기가 무작위 수를 골라 평소 이동과 똑같이 실행
        /// (온라인은 ExecuteMove가 RPC로 상대에게 전달 → 별도 동기화 불필요. 상대 턴 시간 초과는 상대 기기가 처리)
        /// </summary>
        void HandleTurnTimeUp()
        {
            if (!enabled || _gameEnded || _waitingForOnlineSetup) return;
            if (turnManager.IsSpectatorMode || turnManager.IsAIThinking) return;
            if (turnManager.CurrentPlayer != _localPlayerID) return;

            // 이동 후 패시브 대상 선택 중 → 유효 대상 중 무작위
            if (isSelectingPassiveSkillTarget && pendingPassiveSkill != null && pendingPassiveCaster != null)
            {
                bool wantEnemy = pendingPassiveSkill.targetType == SkillTargetType.SingleEnemy;
                var targets = pendingPassiveValidMoves
                    .Where(p => board.TryGetUnit(p, out var u) && u.IsAlive
                                && (u.ownerID != pendingPassiveCaster.ownerID) == wantEnemy)
                    .ToList();
                if (targets.Count > 0)
                {
                    Toast.Show("시간 초과 — 대상을 무작위로 선택합니다");
                    HandlePassiveSkillTargetSelection(targets[Random.Range(0, targets.Count)]);
                }
                return;
            }

            if (hasMovedThisTurn) return;   // 이미 이동함 (전투 연출 진행 중)

            if (isSelectingActiveSkillTarget) CancelActiveSkillTargeting();

            var movable = new List<(UnitState unit, List<Vector2Int> moves)>();
            foreach (var u in board.GetAllUnits())
            {
                if (!u.IsAlive || u.ownerID != _localPlayerID) continue;
                var moves = MovementResolver.GetValidMoves(u, board);
                if (moves.Count > 0) movable.Add((u, moves));
            }
            if (movable.Count == 0) return;   // 움직일 수 있는 기물 없음

            var pick = movable[Random.Range(0, movable.Count)];
            var dest = pick.moves[Random.Range(0, pick.moves.Count)];

            selectedUnit = null;
            validMoves.Clear();
            boardVisualizer.ClearHighlights();
            Toast.Show("시간 초과 — 무작위로 이동합니다");
            ExecuteMove(pick.unit, dest);
        }

        /// <summary>액티브 스킬 대상 선택 취소 (횟수 차감 없음) — 우클릭 / 같은 스킬 버튼 재탭</summary>
        void CancelActiveSkillTargeting()
        {
            pendingActiveSkill = null;
            isSelectingActiveSkillTarget = false;
            boardVisualizer.ClearHighlights();
        }

        // 보드 안 탭: 유효 대상이면 시전, 빈 칸·잘못된 대상이면 취소 (아래 마지막 3줄)
        void HandleActiveSkillTargetSelection(Vector2Int gridPos)
        {
            if (board.TryGetUnit(gridPos, out UnitState target))
            {
                bool isEnemy = pendingActiveSkill.targetType == SkillTargetType.SingleEnemy;
                bool validTarget = isEnemy ? target.ownerID != _localPlayerID : target.ownerID == _localPlayerID;

                if (validTarget)
                {
                    skillSlotRemainingUses[pendingActiveSkillSlot]--;
                    UpdateSkillSlotUI(pendingActiveSkillSlot);
                    string singleCastSfx = !string.IsNullOrEmpty(pendingActiveSkill.castSoundId) ? pendingActiveSkill.castSoundId : "sfx_skill_activate";
                    AudioManager.Instance?.Play(singleCastSfx);
                    if (!string.IsNullOrEmpty(pendingActiveSkill.hitSoundId))
                        AudioManager.Instance?.Play(pendingActiveSkill.hitSoundId);

                    // Pull 등 방향 계산이 필요한 스킬을 위해 보드에서 시전자 유닛을 탐색
                    UnitState activeCaster = null;
                    foreach (var u in board.GetAllUnits())
                        if (u.IsAlive && u.ownerID == _localPlayerID && u.definition.activeSkill == pendingActiveSkill)
                        { activeCaster = u; break; }
                    GlowCaster(activeCaster);

                    if (pendingActiveSkill.castEffectPrefab != null && activeCaster != null && unitViews.ContainsKey(activeCaster.id))
                        StartCoroutine(combatAnimator.PlaySkillEffect(pendingActiveSkill.castEffectPrefab, unitViews[activeCaster.id].transform.position));
                    if (pendingActiveSkill.hitEffectPrefab != null && unitViews.ContainsKey(target.id))
                        StartCoroutine(combatAnimator.PlaySkillEffect(pendingActiveSkill.hitEffectPrefab, unitViews[target.id].transform.position));

                    SkillExecutor.ExecuteActiveSingle(pendingActiveSkill, target, board, activeCaster);

                    _moveLogs.Add(new MoveLog { turn = _turnCount++, playerID = _localPlayerID, eventType = "skill_single", skillName = pendingActiveSkill.skillName, targetUnitId = target.id });

                    if (_isOnlineMode)
                        NetworkGameBridge.Instance?.RPC_SendActiveSkill(_localPlayerID, pendingActiveSkill.skillName, target.id);

                    foreach (var view in unitViews.Values)
                    {
                        view.UpdatePosition();
                        view.UpdateVisuals();
                    }
                }
            }

            pendingActiveSkill = null;
            isSelectingActiveSkillTarget = false;
            boardVisualizer.ClearHighlights();
        }

        void HandlePassiveSkillTargetSelection(Vector2Int gridPos)
        {
            if (!board.TryGetUnit(gridPos, out UnitState target)) return;
            if (!target.IsAlive) return;
            if (!pendingPassiveValidMoves.Contains(gridPos)) return;

            bool isEnemy = pendingPassiveSkill.targetType == SkillTargetType.SingleEnemy;
            bool validTarget = isEnemy
                ? target.ownerID != pendingPassiveCaster.ownerID
                : target.ownerID == pendingPassiveCaster.ownerID;

            if (!validTarget) return;

            passiveSkillSelectedTarget = target;
            passiveTargetConfirmed = true;
            isSelectingPassiveSkillTarget = false;
            boardVisualizer.ClearHighlights();
        }

        void HandleClick(Vector2Int position)
        {
            if (selectedUnit != null)
            {
                if (validMoves.Contains(position))
                {
                    ExecuteMove(selectedUnit, position);
                    selectedUnit = null;
                    validMoves.Clear();
                    boardVisualizer.ClearHighlights();
                    return;
                }

                // 이동 아닌 클릭 → 선택 해제 후 클릭 위치 유닛 정보 표시로 fall-through
                selectedUnit = null;
                validMoves.Clear();
                boardVisualizer.ClearHighlights();
            }

            if (board.TryGetUnit(position, out UnitState unit))
            {
                if (unit.ownerID == turnManager.CurrentPlayer)
                {
                    selectedUnit = unit;
                    validMoves = MovementResolver.GetValidMoves(unit, board);
                    boardVisualizer.ShowHighlights(unit, validMoves);
                    AudioManager.Instance?.Play("sfx_piece_select");
                }
            }
        }

        void ExecuteMove(UnitState unit, Vector2Int targetPos)
        {
            // 이동 로그 기록 (Phase 5 Cloud Function 검증용)
            _moveLogs.Add(new MoveLog
            {
                turn         = _turnCount++,
                playerID     = turnManager.CurrentPlayer,
                eventType    = "move",
                unitName     = unit.definition.unitName,
                fromX        = unit.position.x,
                fromY        = unit.position.y,
                toX          = targetPos.x,
                toY          = targetPos.y,
                targetUnitId = -1,
            });

            // 온라인 모드 + 내 턴이면 상대에게 RPC 전송
            if (_isOnlineMode && turnManager.CurrentPlayer == _localPlayerID)
                NetworkGameBridge.Instance?.RPC_SendMove(_localPlayerID, unit.id, targetPos.x, targetPos.y);

            AudioManager.Instance?.Play("sfx_piece_move");
            board.MoveUnit(unit, targetPos);
            unitViews[unit.id].UpdatePosition();
            if (turnManager.CurrentPlayer == _localPlayerID)
            {
                hasMovedThisTurn = true;
                skillSlot1?.SetInteractable(false);
                skillSlot2?.SetInteractable(false);
            }
            StartCoroutine(PlayMoveAndCombat(unit));
        }

        IEnumerator PlayMoveAndCombat(UnitState unit)
        {
            yield return StartCoroutine(TriggerPassiveSkills(SkillTrigger.OnMove, subject: unit));
            yield return StartCoroutine(TriggerPassiveSkills(SkillTrigger.OnAdjacent, subject: unit));
            yield return new WaitForSeconds(0.3f);
            yield return StartCoroutine(PlayCombatSequence(unit));
        }

        IEnumerator PlayCombatSequence(UnitState movedUnit)
        {
            var combatants = new List<UnitState> { movedUnit };

            foreach (var enemy in board.GetAllUnits().Where(u => u.ownerID != movedUnit.ownerID && u.IsAlive))
            {
                if (AttackResolver.GetAttackTargets(enemy, board).Contains(movedUnit))
                    combatants.Add(enemy);
            }

            foreach (var target in AttackResolver.GetAttackTargets(movedUnit, board))
            {
                if (!combatants.Contains(target))
                    combatants.Add(target);
            }

            // 전투 전 패시브 체크
            yield return StartCoroutine(TriggerPassiveSkills(SkillTrigger.OnAttack, subject: movedUnit));
            yield return new WaitForSeconds(0.2f);

            // 패시브로 죽은 유닛 처리
            var passiveDeadUnits = board.GetAllUnits()
                .Where(u => !u.IsAlive)
                .ToList();

            foreach (var deadUnit in passiveDeadUnits)
            {
                yield return StartCoroutine(TriggerPassiveSkills(SkillTrigger.OnDeath, subject: deadUnit));
                if (deadUnit.IsAlive) continue; // OnDeath 패시브(부활)로 살아남 — 파괴·킹 사망 처리 생략

                if (unitViews.ContainsKey(deadUnit.id))
                    yield return StartCoroutine(combatAnimator.PlayDeathEffect(unitViews[deadUnit.id]));

                DestroyUnit(deadUnit);

                if (deadUnit.definition.isKing)
                {
                    yield return StartCoroutine(HandleKingDeath(deadUnit));
                    yield break;
                }
            }

            // 패시브로 죽은 유닛이 전투 참여자에 있으면 제거
            combatants.RemoveAll(u => !u.IsAlive);

            var sortedCombatants = combatants
                .OrderByDescending(u => u.GetSpeed())
                .ThenBy(u => Random.value)
                .ToList();

            var deadUnits = new List<UnitState>();
            var damageShareEffectShown = new System.Collections.Generic.HashSet<int>();

            foreach (var attacker in sortedCombatants)
            {
                if (!attacker.IsAlive) continue;

                foreach (var target in AttackResolver.GetAttackTargets(attacker, board))
                {
                    if (!target.IsAlive) continue;

                    int rawDamage = attacker.GetAttack();
                    ApplyOneTimePassive(attacker, ref rawDamage);

                    // OnDamaged 패시브를 데미지 적용 전에 발동 (버프가 이번 피해에 반영됨)
                    yield return StartCoroutine(TriggerPassiveSkills(SkillTrigger.OnDamaged, subject: target, contextUnit: attacker));

                    // 패시브 버프 반영 후 finalDamage 계산
                    int finalDamage = target.CalculateFinalDamage(rawDamage);
                    ApplySpeedPassiveReduction(attacker, target, ref finalDamage);

                    UnitState shareProvider; float shareRate; SkillDefinition shareSkill;
                    bool hasShare = SkillExecutor.TryGetDamageShareProvider(target, board, out shareProvider, out shareRate, out shareSkill);
                    int sharedDamage = hasShare ? Mathf.RoundToInt(finalDamage * shareRate) : 0;
                    int targetDamage = finalDamage - sharedDamage;

                    yield return StartCoroutine(combatAnimator.PlayAttackEffect(attacker, target, targetDamage));
                    AudioManager.Instance?.Play(GetAttackSoundId(attacker));

                    if (hasShare)
                    {
                        target.TakeDamage(targetDamage);
                        shareProvider.TakeDamage(sharedDamage);
                        if (unitViews.ContainsKey(shareProvider.id))
                            combatAnimator.SpawnDamagePopup(sharedDamage, unitViews[shareProvider.id].transform.position);
                        if (!damageShareEffectShown.Contains(target.id))
                        {
                            if (shareSkill.hitEffectPrefab != null)
                            {
                                if (unitViews.ContainsKey(target.id))
                                    StartCoroutine(combatAnimator.PlaySkillEffect(shareSkill.hitEffectPrefab, unitViews[target.id].transform.position));
                                if (unitViews.ContainsKey(shareProvider.id))
                                    StartCoroutine(combatAnimator.PlaySkillEffect(shareSkill.hitEffectPrefab, unitViews[shareProvider.id].transform.position));
                            }
                            if (!string.IsNullOrEmpty(shareSkill.hitSoundId))
                                AudioManager.Instance?.Play(shareSkill.hitSoundId);
                            damageShareEffectShown.Add(target.id);
                        }
                        if (unitViews.ContainsKey(shareProvider.id))
                            unitViews[shareProvider.id].UpdateVisuals();
                    }
                    else
                    {
                        target.TakeDamage(finalDamage);
                    }
                    AudioManager.Instance?.Play(target.IsAlive ? "sfx_hit_light" : "sfx_hit_heavy");

                    if (unitViews.ContainsKey(target.id))
                        unitViews[target.id].UpdateVisuals();

                    if (!target.IsAlive)
                        deadUnits.Add(target);

                    yield return new WaitForSeconds(0.4f);
                }
            }

            foreach (var deadUnit in deadUnits)
            {
                yield return StartCoroutine(TriggerPassiveSkills(SkillTrigger.OnDeath, subject: deadUnit));
                if (deadUnit.IsAlive) continue; // OnDeath 패시브(부활)로 살아남 — 파괴·킹 사망 처리 생략

                if (unitViews.ContainsKey(deadUnit.id))
                    yield return StartCoroutine(combatAnimator.PlayDeathEffect(unitViews[deadUnit.id]));

                DestroyUnit(deadUnit);

                if (deadUnit.definition.isKing)
                {
                    yield return StartCoroutine(HandleKingDeath(deadUnit));
                    yield break;
                }
            }

            if (movedUnit.ownerID == turnManager.CurrentPlayer)
                yield return StartCoroutine(TriggerPassiveSkills(SkillTrigger.OnTurnEnd, playerID: movedUnit.ownerID));

            foreach (var unit in board.GetAllUnits())
                unit.TickBuffs();

            foreach (var view in unitViews.Values)
                view.UpdateVisuals();

            // DoT 틱 — 살아있는 유닛에게 지속 데미지 적용
            var dotDeadUnits = new List<UnitState>();
            bool anyDotDamage = false;
            foreach (var unit in board.GetAllUnits().Where(u => u.IsAlive).ToList())
            {
                int dotDmg = unit.TickDamageOverTime();
                if (dotDmg > 0)
                {
                    anyDotDamage = true;
                    yield return StartCoroutine(combatAnimator.PlayDotEffect(unit, dotDmg));
                    if (!unit.IsAlive)
                        dotDeadUnits.Add(unit);
                }
            }

            if (anyDotDamage)
                foreach (var view in unitViews.Values)
                    view.UpdateVisuals();

            foreach (var deadUnit in dotDeadUnits)
            {
                yield return StartCoroutine(TriggerPassiveSkills(SkillTrigger.OnDeath, subject: deadUnit));
                if (deadUnit.IsAlive) continue; // OnDeath 패시브(부활)로 살아남 — 파괴·킹 사망 처리 생략

                if (unitViews.ContainsKey(deadUnit.id))
                    yield return StartCoroutine(combatAnimator.PlayDeathEffect(unitViews[deadUnit.id]));

                DestroyUnit(deadUnit);

                if (deadUnit.definition.isKing)
                {
                    yield return StartCoroutine(HandleKingDeath(deadUnit));
                    yield break;
                }
            }

            if (dotDeadUnits.Count > 0)
                foreach (var view in unitViews.Values)
                    view.UpdateVisuals();

            if (movedUnit.ownerID == turnManager.CurrentPlayer)
            {
                // 추가 행동 체크 — 현재 플레이어 유닛 중 extra action 보유자가 있으면 턴 전환 스킵
                UnitState extraActionUnit = null;
                foreach (var u in board.GetAllUnits())
                {
                    if (u.IsAlive && u.ownerID == movedUnit.ownerID && u.HasExtraAction)
                    {
                        extraActionUnit = u;
                        break;
                    }
                }

                if (extraActionUnit != null)
                {
                    extraActionUnit.ConsumeExtraAction();
                    hasMovedThisTurn = false;
                    turnManager.turnUI?.RestartTimer();   // 추가 행동도 시간 제한 적용

                    if (turnManager.CurrentPlayer == _localPlayerID)
                    {
                        if (skillSlot1 != null && skillSlotRemainingUses[0] > 0) skillSlot1.SetInteractable(true);
                        if (skillSlot2 != null && skillSlotRemainingUses[1] > 0) skillSlot2.SetInteractable(true);
                    }

                    yield break;
                }

                turnManager.SetAIThinking(true);
                int prevPlayer = turnManager.CurrentPlayer;
                turnManager.SwitchTurn();

                _passivesFiredThisTurn.Clear();
                yield return StartCoroutine(TriggerPassiveSkills(SkillTrigger.OnTurnStart, playerID: turnManager.CurrentPlayer));

                hasMovedThisTurn = false;

                // 플레이어 턴이 돌아왔을 때만 슬롯 재활성화
                if (turnManager.CurrentPlayer == _localPlayerID)
                {
                    if (skillSlot1 != null && skillSlotRemainingUses[0] > 0) skillSlot1.SetInteractable(true);
                    if (skillSlot2 != null && skillSlotRemainingUses[1] > 0) skillSlot2.SetInteractable(true);
                }

                turnManager.SetAIThinking(false);

                if (turnManager.CurrentPlayer == 1 && turnManager.UseAI)
                    yield return new WaitForSeconds(0.5f);
            }
        }

        // subject 또는 playerID 기반으로 패시브 스킬을 트리거하는 단일 진입점
        // subject != null → 해당 유닛만 / playerID >= 0 → 해당 플레이어 전 유닛
        IEnumerator TriggerPassiveSkills(SkillTrigger trigger, UnitState subject = null, int playerID = -1, UnitState contextUnit = null)
        {
            List<UnitState> units;
            if (subject != null)
                units = new List<UnitState> { subject };
            else if (playerID >= 0)
                units = board.GetAllUnits().Where(u => u.IsAlive && u.ownerID == playerID).ToList();
            else
                yield break;

            bool anyFired = false;
            bool anyHitEffect = false;
            foreach (var unit in units)
            {
                if (unit == null || unit.definition?.passiveSkills == null) continue;
                if (trigger == SkillTrigger.OnAdjacent && !HasAdjacentUnit(unit)) continue;

                foreach (var skill in unit.definition.passiveSkills)
                {
                    if (skill == null || skill.skillType != SkillType.Passive) continue;

                    // 상시(Always) 스킬: 턴 시작마다 '지금 적용 중'임을 보여주는 연출 (효과 자체는 스탯 계산에서 상시 적용)
                    // 시전자 빛남 → 효과를 받는 기물마다 이펙트 + 수치 팝업. 받는 기물이 없으면(오라 범위 비어 있음) 연출 생략
                    if (trigger == SkillTrigger.OnTurnStart && skill.trigger == SkillTrigger.Always
                        && (skill.effectType == SkillEffectType.Buff || skill.effectType == SkillEffectType.Debuff
                            || skill.effectType == SkillEffectType.FixedBuff))
                    {
                        var receivers = skill.effectType == SkillEffectType.FixedBuff
                            ? new List<UnitState> { unit }
                            : board.GetAllUnits().Where(u => u.IsReceivingAlways(unit, skill)).ToList();
                        if (receivers.Count == 0) continue;

                        GlowCaster(unit);
                        if (skill.castEffectPrefab != null && unitViews.ContainsKey(unit.id))
                            yield return StartCoroutine(combatAnimator.PlaySkillEffect(skill.castEffectPrefab, unitViews[unit.id].transform.position));
                        foreach (var r in receivers)
                        {
                            if (!unitViews.TryGetValue(r.id, out UnitView rv)) continue;
                            if (skill.hitEffectPrefab != null)
                            {
                                StartCoroutine(combatAnimator.PlaySkillEffect(skill.hitEffectPrefab, rv.transform.position));
                                anyHitEffect = true;
                            }
                            combatAnimator.SpawnBuffPopup(skill, rv.transform.position);
                        }
                        anyFired = true;
                        continue;
                    }

                    if (skill.trigger != trigger) continue;

                    // 턴당 1회 제한 (OnTurnStart/OnTurnEnd는 이미 구조상 1회이므로 제외)
                    if (trigger != SkillTrigger.OnTurnStart && trigger != SkillTrigger.OnTurnEnd)
                    {
                        var key = (unit.id, skill.skillName);
                        if (_passivesFiredThisTurn.Contains(key)) continue;
                        _passivesFiredThisTurn.Add(key);
                    }

                    // isOneTimeUse 스킬은 ApplyOneTimePassive에서 처리 — 여기서 중복 실행 방지
                    if (skill.isOneTimeUse)
                    {
                        if (unit.firstAttackUsed) continue; // 이미 발동됨 — VFX 스킵
                        GlowCaster(unit);
                        if (skill.castEffectPrefab != null && unitViews.ContainsKey(unit.id))
                            yield return StartCoroutine(combatAnimator.PlaySkillEffect(skill.castEffectPrefab, unitViews[unit.id].transform.position));
                        if (skill.hitEffectPrefab != null)
                        {
                            var firstTarget = AttackResolver.GetAttackTargets(unit, board).FirstOrDefault();
                            if (firstTarget != null && unitViews.ContainsKey(firstTarget.id))
                            {
                                StartCoroutine(combatAnimator.PlaySkillEffect(skill.hitEffectPrefab, unitViews[firstTarget.id].transform.position));
                                anyHitEffect = true;
                            }
                        }
                        continue;
                    }

                    if ((trigger == SkillTrigger.OnAttack || trigger == SkillTrigger.OnTurnStart) &&
                        (skill.targetType == SkillTargetType.SingleEnemy || skill.targetType == SkillTargetType.SingleAlly))
                    {
                        yield return StartCoroutine(WaitForPassiveSkillTarget(skill, unit));
                    }
                    else
                    {
                        bool allowDead = trigger == SkillTrigger.OnDeath;
                        if (!string.IsNullOrEmpty(skill.castSoundId))
                            AudioManager.Instance?.Play(skill.castSoundId);
                        if (skill.castEffectPrefab != null && unitViews.ContainsKey(unit.id))
                            yield return StartCoroutine(combatAnimator.PlaySkillEffect(skill.castEffectPrefab, unitViews[unit.id].transform.position));

                        // 실행 전 HP 스냅샷
                        var hpBefore = new Dictionary<int, int>();
                        foreach (var u in board.GetAllUnits())
                            hpBefore[u.id] = u.currentHP;

                        var hitTargets = SkillExecutor.ExecutePassive(skill, unit, board, contextUnit, allowDead);
                        if (hitTargets.Count > 0) GlowCaster(unit);

                        // 타겟별 HP 변화 → 데미지 팝업 / 버프 팝업
                        foreach (var t in hitTargets)
                        {
                            if (!hpBefore.ContainsKey(t.id) || !unitViews.ContainsKey(t.id)) continue;
                            if (skill.effectType == SkillEffectType.Revive)
                            {
                                // 0 → 1 HP 변화를 피해 숫자로 띄우지 않고 '부활' 표시 (이미 사용한 경우 표시 없음)
                                if (hpBefore[t.id] <= 0 && t.IsAlive)
                                    combatAnimator.SpawnBuffPopup(skill, unitViews[t.id].transform.position);
                                continue;
                            }
                            int delta = hpBefore[t.id] - t.currentHP;
                            if (delta != 0)
                                combatAnimator.SpawnDamagePopup(Mathf.Abs(delta), unitViews[t.id].transform.position);
                            else
                                combatAnimator.SpawnBuffPopup(skill, unitViews[t.id].transform.position);
                        }

                        if (skill.hitEffectPrefab != null || !string.IsNullOrEmpty(skill.hitSoundId))
                            foreach (var t in hitTargets)
                            {
                                if (!string.IsNullOrEmpty(skill.hitSoundId))
                                    AudioManager.Instance?.Play(skill.hitSoundId);
                                if (skill.hitEffectPrefab != null && unitViews.ContainsKey(t.id))
                                {
                                    StartCoroutine(combatAnimator.PlaySkillEffect(skill.hitEffectPrefab, unitViews[t.id].transform.position));
                                    anyHitEffect = true;
                                }
                            }
                    }
                    anyFired = true;
                }
            }

            // hitEffect VFX가 재생됐으면 애니메이션이 끝날 때까지 대기 (1초)
            if (anyHitEffect)
                yield return new WaitForSeconds(1.0f);

            if (anyFired)
                foreach (var view in unitViews.Values)
                    view.UpdateVisuals();
        }

        IEnumerator WaitForPassiveSkillTarget(SkillDefinition skill, UnitState caster)
        {
            pendingPassiveSkill = skill;
            pendingPassiveCaster = caster;

            var attackTargets = AttackResolver.GetAttackTargets(caster, board);
            pendingPassiveValidMoves = attackTargets.Select(u => u.position).ToList();

            // 클렌즈 스킬: 디버프가 걸린 아군만 유효 타겟 (없으면 자동 스킵)
            if (skill.effectType == SkillEffectType.ClearTargetBuffs)
            {
                pendingPassiveValidMoves = pendingPassiveValidMoves
                    .Where(pos => board.TryGetUnit(pos, out var u) && u.IsAlive
                               && u.ownerID == caster.ownerID
                               && u.activeBuffs.Any(b => b.amount < 0 || b.statType == StatType.MovementLock))
                    .ToList();
            }

            passiveSkillSelectedTarget = null;
            passiveTargetConfirmed = false;

            bool targetAlly = skill.targetType == SkillTargetType.SingleAlly;

            bool hasValidTarget = pendingPassiveValidMoves.Any(pos =>
            {
                if (!board.TryGetUnit(pos, out var unit)) return false;
                if (!unit.IsAlive) return false;
                bool isAlly = unit.ownerID == caster.ownerID;
                return targetAlly == isAlly;
            });

            if (!hasValidTarget)
            {
                ClearPassiveSkillState();
                yield break;
            }

            bool isLocalPlayerCaster = caster.ownerID == _localPlayerID;

            // AI 자동 선정: 로컬 플레이어가 아닌 유닛 + 오프라인 모드
            if (!isLocalPlayerCaster && !_isOnlineMode)
            {
                var validTargets = pendingPassiveValidMoves
                    .Where(pos => board.TryGetUnit(pos, out var u) && u.IsAlive && (u.ownerID == caster.ownerID) == targetAlly)
                    .Select(pos => { board.TryGetUnit(pos, out var u); return u; })
                    .ToList();

                if (validTargets.Count > 0)
                {
                    var target = validTargets[UnityEngine.Random.Range(0, validTargets.Count)];
                    var hpBeforeAI = new Dictionary<int, int>();
                    foreach (var u in board.GetAllUnits()) hpBeforeAI[u.id] = u.currentHP;
                    SkillExecutor.ExecuteActiveSingle(skill, target, board);
                    _moveLogs.Add(new MoveLog { turn = _turnCount++, playerID = caster.ownerID, eventType = "passive_target", skillName = skill.skillName, targetUnitId = target.id });
                    if (unitViews.ContainsKey(target.id))
                    {
                        int delta = hpBeforeAI.ContainsKey(target.id) ? hpBeforeAI[target.id] - target.currentHP : 0;
                        if (delta != 0) combatAnimator.SpawnDamagePopup(Mathf.Abs(delta), unitViews[target.id].transform.position);
                        else combatAnimator.SpawnBuffPopup(skill, unitViews[target.id].transform.position);
                    }
                    GlowCaster(caster);
                    if (skill.castEffectPrefab != null && unitViews.ContainsKey(caster.id))
                        StartCoroutine(combatAnimator.PlaySkillEffect(skill.castEffectPrefab, unitViews[caster.id].transform.position));
                    if (skill.hitEffectPrefab != null && unitViews.ContainsKey(target.id))
                        StartCoroutine(combatAnimator.PlaySkillEffect(skill.hitEffectPrefab, unitViews[target.id].transform.position));
                    foreach (var view in unitViews.Values)
                        view.UpdateVisuals();
                }
                ClearPassiveSkillState();
                yield break;
            }

            // 온라인 - 상대 유닛의 패시브: RPC로 타겟 수신 대기 (하이라이트 없음)
            if (!isLocalPlayerCaster && _isOnlineMode)
            {
                passiveSkillSelectedTarget = null;
                passiveTargetConfirmed = false;
                while (!passiveTargetConfirmed)
                    yield return null;

                if (passiveSkillSelectedTarget != null)
                {
                    var hpBeforeOnline = new Dictionary<int, int>();
                    foreach (var u in board.GetAllUnits()) hpBeforeOnline[u.id] = u.currentHP;
                    SkillExecutor.ExecuteActiveSingle(skill, passiveSkillSelectedTarget, board);
                    _moveLogs.Add(new MoveLog { turn = _turnCount++, playerID = caster.ownerID, eventType = "passive_target", skillName = skill.skillName, targetUnitId = passiveSkillSelectedTarget.id });
                    if (unitViews.ContainsKey(passiveSkillSelectedTarget.id))
                    {
                        int delta = hpBeforeOnline.ContainsKey(passiveSkillSelectedTarget.id) ? hpBeforeOnline[passiveSkillSelectedTarget.id] - passiveSkillSelectedTarget.currentHP : 0;
                        if (delta != 0) combatAnimator.SpawnDamagePopup(Mathf.Abs(delta), unitViews[passiveSkillSelectedTarget.id].transform.position);
                        else combatAnimator.SpawnBuffPopup(skill, unitViews[passiveSkillSelectedTarget.id].transform.position);
                    }
                    GlowCaster(caster);
                    if (skill.castEffectPrefab != null && unitViews.ContainsKey(caster.id))
                        StartCoroutine(combatAnimator.PlaySkillEffect(skill.castEffectPrefab, unitViews[caster.id].transform.position));
                    if (skill.hitEffectPrefab != null && unitViews.ContainsKey(passiveSkillSelectedTarget.id))
                        StartCoroutine(combatAnimator.PlaySkillEffect(skill.hitEffectPrefab, unitViews[passiveSkillSelectedTarget.id].transform.position));
                    foreach (var view in unitViews.Values)
                        view.UpdateVisuals();
                }
                ClearPassiveSkillState();
                yield break;
            }

            // 로컬 플레이어가 직접 타겟 선택
            isSelectingPassiveSkillTarget = true;
            boardVisualizer.ShowSkillTargetHighlights(pendingPassiveValidMoves, targetAlly, caster.ownerID);

            while (!passiveTargetConfirmed)
                yield return null;

            if (passiveSkillSelectedTarget != null)
            {
                // 온라인 모드면 선택한 타겟을 상대에게 전송
                if (_isOnlineMode)
                    NetworkGameBridge.Instance?.RPC_SendPassiveTarget(_localPlayerID, passiveSkillSelectedTarget.id);

                var hpBeforeLocal = new Dictionary<int, int>();
                foreach (var u in board.GetAllUnits()) hpBeforeLocal[u.id] = u.currentHP;
                SkillExecutor.ExecuteActiveSingle(skill, passiveSkillSelectedTarget, board);
                _moveLogs.Add(new MoveLog { turn = _turnCount++, playerID = caster.ownerID, eventType = "passive_target", skillName = skill.skillName, targetUnitId = passiveSkillSelectedTarget.id });
                if (unitViews.ContainsKey(passiveSkillSelectedTarget.id))
                {
                    int delta = hpBeforeLocal.ContainsKey(passiveSkillSelectedTarget.id) ? hpBeforeLocal[passiveSkillSelectedTarget.id] - passiveSkillSelectedTarget.currentHP : 0;
                    if (delta != 0) combatAnimator.SpawnDamagePopup(Mathf.Abs(delta), unitViews[passiveSkillSelectedTarget.id].transform.position);
                    else combatAnimator.SpawnBuffPopup(skill, unitViews[passiveSkillSelectedTarget.id].transform.position);
                }
                GlowCaster(caster);
                if (skill.castEffectPrefab != null && unitViews.ContainsKey(caster.id))
                    StartCoroutine(combatAnimator.PlaySkillEffect(skill.castEffectPrefab, unitViews[caster.id].transform.position));
                if (skill.hitEffectPrefab != null && unitViews.ContainsKey(passiveSkillSelectedTarget.id))
                    StartCoroutine(combatAnimator.PlaySkillEffect(skill.hitEffectPrefab, unitViews[passiveSkillSelectedTarget.id].transform.position));

                foreach (var view in unitViews.Values)
                    view.UpdateVisuals();
            }

            ClearPassiveSkillState();
        }

        /// <summary>온라인 모드: 상대방의 액티브 스킬 사용 RPC 수신 시 호출.</summary>
        public void ReceiveActiveSkill(int senderPlayerID, string skillName, int targetUnitId)
        {
            // 스킬 찾기: 상대 덱의 activeSkills에서 skillName 매칭
            var opponentDeck = senderPlayerID == 0 ? player0Deck : player1Deck;
            SkillDefinition skill = opponentDeck?.selectedActiveSkills?.FirstOrDefault(s => s.skillName == skillName);
            if (skill == null)
            {
                Debug.LogWarning($"[GameManager] ReceiveActiveSkill: skillName={skillName} 없음");
                return;
            }

            if (targetUnitId == -1)
            {
                // Range 스킬: 시전자 ownerID 기준으로 타겟 결정
                GlowCaster(board.GetAllUnits().FirstOrDefault(u => u.IsAlive && u.ownerID == senderPlayerID && u.definition.activeSkill == skill));
                SkillExecutor.ExecuteActive(skill, board, senderPlayerID);
                _moveLogs.Add(new MoveLog { turn = _turnCount++, playerID = senderPlayerID, eventType = "skill_range", skillName = skillName, targetUnitId = -1 });
            }
            else
            {
                // Single 타겟 스킬
                UnitState target = null;
                UnitState caster = null;
                foreach (var u in board.GetAllUnits())
                {
                    if (u.id == targetUnitId) target = u;
                    if (u.IsAlive && u.ownerID == senderPlayerID && u.definition.activeSkill == skill) caster = u;
                }
                if (target == null)
                {
                    Debug.LogWarning($"[GameManager] ReceiveActiveSkill: targetUnitId={targetUnitId} 없음");
                    return;
                }
                GlowCaster(caster);
                SkillExecutor.ExecuteActiveSingle(skill, target, board, caster);
                _moveLogs.Add(new MoveLog { turn = _turnCount++, playerID = senderPlayerID, eventType = "skill_single", skillName = skillName, targetUnitId = targetUnitId });
            }

            foreach (var view in unitViews.Values)
            {
                view.UpdatePosition();
                view.UpdateVisuals();
            }
        }

        /// <summary>온라인 모드: 상대방의 패시브 스킬 타겟 선택 RPC 수신 시 호출.</summary>
        public void ReceivePassiveTarget(int targetUnitId)
        {
            foreach (var u in board.GetAllUnits())
            {
                if (u.id == targetUnitId)
                {
                    passiveSkillSelectedTarget = u;
                    passiveTargetConfirmed = true;
                    return;
                }
            }
            Debug.LogWarning($"[GameManager] ReceivePassiveTarget: unitId={targetUnitId} 없음");
        }

        /// <summary>온라인 게임 종료: 내가 본 결과를 서버에 보고 (reportMatch). 상대도 각자 보고하고 서버가 대조한다.</summary>
        async Task SubmitGameLog(int winnerPlayerID, string endReason = "king")
        {
            // `_ = SubmitGameLog(...)`로 호출되므로 여기서 난 예외는 아무 데도 안 찍힘 → 직접 잡아서 출력
            try { await SubmitGameLogInner(winnerPlayerID, endReason); }
            catch (System.Exception e) { Debug.LogError($"[Match] 결과 보고 중 예외: {e}"); }
        }

        async Task SubmitGameLogInner(int winnerPlayerID, string endReason)
        {
            if (!_isOnlineMode) return;
            if (FirebaseManager.Instance == null || !FirebaseManager.Instance.IsServerAvailable)
            {
                Debug.Log("[Match] 결과 보고 생략: 서버 미사용 (로그인 안 됨 또는 ParrelSync 클론)");
                return;
            }

            string matchId   = NetworkGameBridge.Instance?.SessionId;
            string winnerUid = NetworkGameBridge.Instance?.GetPlayerUID(winnerPlayerID);
            if (string.IsNullOrEmpty(matchId) || string.IsNullOrEmpty(winnerUid))
            {
                Debug.LogWarning($"[Match] 결과 보고 불가: session='{matchId}', winner(Player{winnerPlayerID})='{winnerUid}'");
                return;
            }

            // 씬이 바뀌기 전에 기록을 먼저 복사
            var events = new List<object>();
            foreach (var log in _moveLogs)
            {
                events.Add(new Dictionary<string, object>
                {
                    { "turn",         log.turn },
                    { "playerID",     log.playerID },
                    { "eventType",    log.eventType ?? "" },
                    { "unitName",     log.unitName ?? "" },
                    { "fromX",        log.fromX },
                    { "fromY",        log.fromY },
                    { "toX",          log.toX },
                    { "toY",          log.toY },
                    { "skillName",    log.skillName ?? "" },
                    { "targetUnitId", log.targetUnitId },
                });
            }

            // 등록이 서버에 닿기 전에 보고하면 "등록되지 않은 경기"로 거절됨 → 등록 완료를 먼저 기다림
            if (_registerTask != null) await _registerTask;

            Debug.Log($"[Match] 결과 보고 시작 — winner=Player{winnerPlayerID}, reason={endReason}, session={matchId}, events={events.Count}");
            var r = await ServerApi.Call("reportMatch", new Dictionary<string, object>
            {
                { "matchId",   matchId },
                { "winnerUid", winnerUid },
                { "endReason",    endReason },
                { "events",       events },
                { "opponentDeck", _opponentDeckSeen },
            });
            if (r.ok) Debug.Log($"[Match] 결과 보고 완료: {matchId} → {r.Str("status")}");
            else      Debug.LogWarning($"[Match] 결과 보고 실패 ({r.code}): {r.error}");
        }

        void ClearPassiveSkillState()
        {
            pendingPassiveSkill = null;
            pendingPassiveCaster = null;
            pendingPassiveValidMoves = null;
            passiveSkillSelectedTarget = null;
            passiveTargetConfirmed = false;
            isSelectingPassiveSkillTarget = false;
        }

        bool HasAdjacentUnit(UnitState unit)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    if (board.TryGetUnit(unit.position + new Vector2Int(dx, dy), out _))
                        return true;
                }
            return false;
        }

        void SetupUnitsFromDeck(PlayerDeck deck, int owner)
        {
            if (!deck.IsValid(out string error))
            {
                Debug.LogError($"[Deck] Player {owner} deck invalid: {error}");
                return;
            }

            int mainRow = owner == 0 ? 0 : 7;
            int pawnRow = owner == 0 ? 1 : 6;

            int kingLevel = owner == 0 ? deck.kingEnhanceLevel : 0;
            CreateUnit(deck.king, new Vector2Int(3, mainRow), owner, kingLevel);

            var positions = new List<int> { 0, 1, 2, 4, 5, 6, 7 };
            for (int i = 0; i < deck.customUnits.Count && i < positions.Count; i++)
            {
                int lvl = owner == 0 && i < deck.customUnitEnhanceLevels.Count
                    ? deck.customUnitEnhanceLevels[i] : 0;
                CreateUnit(deck.customUnits[i], new Vector2Int(positions[i], mainRow), owner, lvl);
            }

            int pawnLevel = owner == 0 ? deck.pawnEnhanceLevel : 0;
            for (int x = 0; x < 8; x++)
                CreateUnit(deck.pawn, new Vector2Int(x, pawnRow), owner, pawnLevel);
        }

        void CreateUnit(UnitDefinition def, Vector2Int position, int owner, int enhanceLevel = 0)
        {
            UnitState unit = new UnitState(nextUnitID++, def, position, owner, enhanceLevel);
            board.PlaceUnit(unit, position);
            unit.SetBoardReference(board);

            GameObject viewObj = Instantiate(unitViewPrefab, new Vector3(position.x, position.y, 0), Quaternion.identity);
            viewObj.name = $"{def.unitName}_{unit.id}";
            viewObj.transform.parent = transform;

            UnitView view = viewObj.GetComponent<UnitView>();
            view.buffIconConfig = buffIconConfig;
            view.isAlly = owner == _localPlayerID;
            view.Initialize(unit);
            // 적군(owner=1)은 스프라이트를 좌우 반전해 팀 구분
            // IsFlipped(Player 2 화면)이면 전체 반전 — 위에 있는 상대 유닛이 반대쪽을 보도록
            view.spriteRenderer.flipX = (owner == 1) ^ BoardVisualizer.IsFlipped;

            unitViews[unit.id] = view;
        }

        /// <summary>스킬 시전자 표시 — 기물이 잠깐 금색으로 빛남</summary>
        void GlowCaster(UnitState caster)
        {
            if (caster != null && unitViews.TryGetValue(caster.id, out UnitView view) && view != null)
                view.PlayCastGlow();
        }

        void DestroyUnit(UnitState unit)
        {
            if (unitViews.TryGetValue(unit.id, out UnitView view))
            {
                Destroy(view.gameObject);
                unitViews.Remove(unit.id);
            }
            board.RemoveUnit(unit.position);
        }

        // 3-2: 게임당 1회 한정 데미지 배율 적용
        void ApplyOneTimePassive(UnitState attacker, ref int damage)
        {
            if (attacker.firstAttackUsed) return;
            if (attacker.definition.passiveSkills == null) return;

            foreach (var skill in attacker.definition.passiveSkills)
            {
                if (skill == null) continue;
                if (!skill.isOneTimeUse) continue;
                if (skill.trigger != SkillTrigger.OnAttack) continue;

                damage = Mathf.RoundToInt(damage * skill.damageMultiplier);
                attacker.firstAttackUsed = true;
                break;
            }
        }

        // requiresHighestSpeed 패시브: 방어자 SPD > 공격자 SPD이면 데미지 감소 + VFX
        void ApplySpeedPassiveReduction(UnitState attacker, UnitState defender, ref int damage)
        {
            if (defender.definition.passiveSkills == null) return;
            foreach (var skill in defender.definition.passiveSkills)
            {
                if (skill == null || !skill.requiresHighestSpeed) continue;
                if (defender.GetSpeed() <= attacker.GetSpeed()) continue;
                if (skill.effectType == SkillEffectType.Debuff && skill.buffStatType == StatType.DamageReceived)
                {
                    damage = Mathf.Max(0, damage - skill.power);
                    if (skill.hitEffectPrefab != null && unitViews.ContainsKey(defender.id))
                        StartCoroutine(combatAnimator.PlaySkillEffect(skill.hitEffectPrefab, unitViews[defender.id].transform.position));
                }
            }
        }

        string GetAttackSoundId(UnitState unit)
        {
            var attrs = unit.definition.moveAttributes;
            if ((attrs & MovementAttribute.Bishop) != 0 || (attrs & MovementAttribute.Enchanter) != 0)
                return "sfx_attack_magic";
            if ((attrs & MovementAttribute.Rook) != 0)
                return "sfx_attack_ranged";
            return "sfx_attack_melee";
        }

        IEnumerator HandleKingDeath(UnitState deadKing)
        {
            if (_isOnlineMode)
            {
                if (_gameEnded) yield break;
                _gameEnded = true;
            }
            int winnerID = 1 - deadKing.ownerID;
            var winner = turnManager.GetPlayerData(winnerID);
            var loser = turnManager.GetPlayerData(deadKing.ownerID);
            winner.wins++;
            loser.losses++;
            RefreshPlayerInfoUI();

            matchWinners.Add(winnerID);
            completedMatches++;

            // 보상(골드·랭크·미션)은 서버가 지급 — 온라인은 대전 로그 제출, AI는 업적 진행 보고만
            bool localWin    = winnerID == _localPlayerID;

            // 전적은 서버가 기록 (관전 모드 제외). 온라인은 경기 정산, AI는 여기서 보고
            if (!turnManager.IsSpectatorMode && !_isOnlineMode)
                DailySystem.Instance?.ReportAiGame(localWin);

            if (turnManager.IsSpectatorMode && completedMatches < spectatorMatchCount)
            {
                Debug.Log($"[관전] 매치 {completedMatches}/{spectatorMatchCount} 종료 — 승자: Player {winnerID}");
                enabled = false;
                yield return new WaitForSeconds(1.5f);
                RestartMatch();
            }
            else
            {
                if (turnManager.IsSpectatorMode)
                {
                    int p0wins = matchWinners.Count(w => w == 0);
                    int p1wins = matchWinners.Count(w => w == 1);
                    Debug.Log($"[관전] 전체 종료 ({spectatorMatchCount}판) — Player0: {p0wins}승 / Player1: {p1wins}승");
                }
                if (_isOnlineMode) _ = SubmitGameLog(winnerID);
                ShowResult(winnerID, isRankedMode);
                enabled = false;
            }
        }

        void RestartMatch()
        {
            foreach (var kvp in new Dictionary<int, UnitView>(unitViews))
                Destroy(kvp.Value.gameObject);
            unitViews.Clear();

            board = new BoardState();
            nextUnitID = 0;
            hasMovedThisTurn = false;
            _passivesFiredThisTurn.Clear();
            selectedUnit = null;
            validMoves.Clear();
            ClearPassiveSkillState();

            boardVisualizer.Initialize(board);
            combatAnimator.Initialize(unitViews);

            player1Deck = GenerateAIDeck();
            SetupUnitsFromDeck(player0Deck, 0);
            SetupUnitsFromDeck(player1Deck, 1);

            turnManager.ReinitializeForMatch(board);

            RefreshPlayerInfoUI();

            UpdateMatchCountText();
            enabled = true;
        }

        void UpdateMatchCountText()
        {
            if (matchInfoText == null) return;
            if (turnManager != null && turnManager.IsSpectatorMode)
                matchInfoText.text = $"매치 {completedMatches + 1} / {spectatorMatchCount}";
            else
                matchInfoText.text = string.Empty;
        }
    }
}