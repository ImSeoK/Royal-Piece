using UnityEngine;
using System;
using System.Collections.Generic;
using System.Linq;
using Fusion;
using Chess.Core;

namespace Chess.Presentation
{
    [Serializable]
    public class DeckNetworkData
    {
        public string kingName;
        public string pawnName;
        public int    kingEnhanceLevel;
        public int    pawnEnhanceLevel;
        public List<string> customUnitNames        = new List<string>();
        public List<int>    customUnitEnhanceLevels = new List<int>();
        public List<string> activeSkillNames        = new List<string>();
        public string firebaseUID;
        public string nickname;          // 표시용 (상대 정보 패널)
        public int    rankPoints = -1;   // 표시용 — 실제 점수는 서버 관리
    }

    /// <summary>
    /// Photon Fusion NetworkBehaviour — 덱 교환 + 이동 RPC (Phase 4).
    /// SampleScene의 NetworkObject 오브젝트에 부착.
    /// Spawned() → 양쪽 덱 교환 완료 → GameManager.OnDecksReady() 호출.
    /// </summary>
    public class NetworkGameBridge : NetworkBehaviour
    {
        public static NetworkGameBridge Instance { get; private set; }

        /// <summary>먼저 입장한 플레이어=0, 나중=1. Spawned() 이후 확정.</summary>
        public int LocalPlayerID { get; private set; }

        /// <summary>세션 이름 (게임 로그 ID로 사용).</summary>
        public string SessionId => Runner?.SessionInfo.Name;

        /// <summary>플레이어별 Firebase UID. 덱 교환 완료 후 확정.</summary>
        public string GetPlayerUID(int playerID) => playerID == 0 ? _player0UID : _player1UID;

        /// <summary>플레이어별 표시 이름·랭크 점수 (덱과 함께 교환, 표시용)</summary>
        public string GetPlayerName(int playerID) => playerID == 0 ? _player0Name : _player1Name;
        public int GetPlayerRankPoints(int playerID) => playerID == 0 ? _player0Rank : _player1Rank;

        PlayerDeck _deck0;
        PlayerDeck _deck1;
        bool _gameStarted;
        string _myDeckJson;          // 재전송용 내 덱
        bool   _opponentHasMyDeck;   // 상대가 내 덱을 받았다고 알려 왔는지
        string _player0UID;
        string _player1UID;
        string _player0Name, _player1Name;
        int    _player0Rank = -1, _player1Rank = -1;

        const float DECK_RESEND_INTERVAL = 1f;   // 상대 확인이 올 때까지 재전송 주기(초)
        const int   DECK_RESEND_MAX      = 20;   // 최대 재전송 횟수 (약 20초)

        // ─── Fusion 생명주기 ──────────────────────────────────────────

        public override void Spawned()
        {
            Instance = this;
            // Shared 모드에는 서버 역할 기기가 없으므로, 먼저 입장한 플레이어(PlayerId가 작은 쪽)를 Player0으로 정함.
            // 양쪽이 같은 ActivePlayers를 보므로 결과가 항상 일치한다.
            int minId = int.MaxValue;
            var ids = new List<int>();
            foreach (var p in Runner.ActivePlayers) { ids.Add(p.PlayerId); minId = Mathf.Min(minId, p.PlayerId); }
            LocalPlayerID = Runner.LocalPlayer.PlayerId == minId ? 0 : 1;
            Debug.Log($"[Bridge] Spawned LocalPlayerID={LocalPlayerID} (내 PlayerId={Runner.LocalPlayer.PlayerId}, 입장 목록=[{string.Join(",", ids)}])");

            var myDeck = DeckTransfer.Instance?.Player0Deck;
            if (myDeck == null)
            {
                Debug.LogError("[Bridge] DeckTransfer에 덱 없음!");
                return;
            }

            var data = new DeckNetworkData
            {
                kingName          = myDeck.king?.unitName ?? "",
                pawnName          = myDeck.pawn?.unitName ?? "",
                kingEnhanceLevel  = myDeck.kingEnhanceLevel,
                pawnEnhanceLevel  = myDeck.pawnEnhanceLevel,
                customUnitNames        = myDeck.customUnits.Select(u => u.unitName).ToList(),
                customUnitEnhanceLevels = myDeck.customUnitEnhanceLevels.ToList(),
                activeSkillNames       = myDeck.selectedActiveSkills.Select(s => s.skillName).ToList(),
                firebaseUID            = Chess.Core.FirebaseManager.Instance?.UID ?? "",
                nickname               = PlayerPrefs.GetString(Chess.Core.FirebaseManager.AccountKey("player_name"), ""),
                rankPoints             = Chess.Core.RankSystem.GetPoints(),
            };

            _myDeckJson = JsonUtility.ToJson(data);
            // Shared 모드에서는 누가 먼저 씬에 들어올지 정해져 있지 않다.
            // 상대가 아직 씬에 없으면 RPC는 버려지므로, 상대가 "받았다"고 알려 올 때까지 주기적으로 다시 보낸다.
            StartCoroutine(SendDeckUntilAcknowledged());
        }

        System.Collections.IEnumerator SendDeckUntilAcknowledged()
        {
            for (int i = 0; i < DECK_RESEND_MAX && !_opponentHasMyDeck; i++)
            {
                RPC_SendDeck(Runner.LocalPlayer.PlayerId, LocalPlayerID, _myDeckJson, HasOpponentDeck);
                yield return new WaitForSeconds(DECK_RESEND_INTERVAL);
            }
            if (!_opponentHasMyDeck)
                Debug.LogError("[Bridge] 상대가 덱을 받았다는 확인이 오지 않음 (재전송 한도 초과)");
        }

        bool HasOpponentDeck => (LocalPlayerID == 0 ? _deck1 : _deck0) != null;

        // ─── RPC ──────────────────────────────────────────────────────

        /// <summary>
        /// 각 플레이어가 자신의 덱을 전체 브로드캐스트.
        /// senderPhotonId = 보낸 사람의 Photon PlayerId (내가 보낸 것인지 판별용)
        /// senderHasOtherDeck = 보낸 쪽이 이미 상대(=받는 쪽) 덱을 갖고 있음 → 받는 쪽은 재전송을 멈춰도 됨.
        /// </summary>
        [Rpc(RpcSources.All, RpcTargets.All)]
        public void RPC_SendDeck(int senderPhotonId, int playerID, string deckJson, bool senderHasOtherDeck)
        {
            if (senderPhotonId == Runner.LocalPlayer.PlayerId)
            {
                // 내가 보낸 것: 내 덱 등록만 (재전송 때마다 다시 할 필요 없음)
                if ((playerID == 0 ? _deck0 : _deck1) == null) StoreDeck(playerID, deckJson);
                TryStartGame();
                return;
            }

            if (playerID == LocalPlayerID)
            {
                Debug.LogError($"[Bridge] 플레이어 번호 충돌: 상대(PlayerId={senderPhotonId})도 Player{playerID}로 판단함, 내 PlayerId={Runner.LocalPlayer.PlayerId}");
                return;
            }

            bool firstTime = !HasOpponentDeck;
            if (firstTime)
            {
                Debug.Log($"[Bridge] 상대 덱 수신: Player{playerID}");
                StoreDeck(playerID, deckJson);
                // 받았다는 사실을 바로 알려 줌 (상대가 재전송을 멈추도록)
                if (_myDeckJson != null) RPC_SendDeck(Runner.LocalPlayer.PlayerId, LocalPlayerID, _myDeckJson, true);
            }

            if (senderHasOtherDeck && !_opponentHasMyDeck)
            {
                _opponentHasMyDeck = true;
                Debug.Log("[Bridge] 상대가 내 덱 수신 확인");
            }

            TryStartGame();
        }

        void StoreDeck(int playerID, string deckJson)
        {
            var data = JsonUtility.FromJson<DeckNetworkData>(deckJson);
            var deck = BuildDeck(data);
            if (playerID == 0) { _deck0 = deck; _player0UID = data.firebaseUID; _player0Name = data.nickname; _player0Rank = data.rankPoints; }
            else               { _deck1 = deck; _player1UID = data.firebaseUID; _player1Name = data.nickname; _player1Rank = data.rankPoints; }
        }

        /// <summary>이동 실행을 전체 브로드캐스트. 자기 자신이 보낸 것은 이미 로컬 실행되었으므로 수신 시 스킵.</summary>
        [Rpc(RpcSources.All, RpcTargets.All)]
        public void RPC_SendMove(int senderPlayerID, int unitId, int targetX, int targetY)
        {
            if (senderPlayerID == LocalPlayerID) return;

            Debug.Log($"[Bridge] 원격 이동 수신: Player{senderPlayerID} unitId={unitId} → ({targetX},{targetY})");
            FindAnyObjectByType<GameManager>()?.ExecuteRemoteMove(unitId, new Vector2Int(targetX, targetY));
        }

        /// <summary>패시브 스킬 타겟 선택을 전체 브로드캐스트. 자신이 보낸 건 이미 처리했으므로 스킵.</summary>
        [Rpc(RpcSources.All, RpcTargets.All)]
        public void RPC_SendPassiveTarget(int senderPlayerID, int targetUnitId)
        {
            if (senderPlayerID == LocalPlayerID) return;

            Debug.Log($"[Bridge] 패시브 타겟 수신: Player{senderPlayerID} unitId={targetUnitId}");
            FindAnyObjectByType<GameManager>()?.ReceivePassiveTarget(targetUnitId);
        }

        /// <summary>액티브 스킬 사용을 전체 브로드캐스트. 자신이 보낸 건 이미 로컬 실행되었으므로 스킵.</summary>
        /// targetUnitId == -1이면 range 스킬 (타겟 없음).
        [Rpc(RpcSources.All, RpcTargets.All)]
        public void RPC_SendActiveSkill(int senderPlayerID, string skillName, int targetUnitId)
        {
            if (senderPlayerID == LocalPlayerID) return;

            Debug.Log($"[Bridge] 액티브 스킬 수신: Player{senderPlayerID} skill={skillName} target={targetUnitId}");
            FindAnyObjectByType<GameManager>()?.ReceiveActiveSkill(senderPlayerID, skillName, targetUnitId);
        }

        /// <summary>항복을 전체 브로드캐스트. 상대방은 승리 처리.</summary>
        [Rpc(RpcSources.All, RpcTargets.All)]
        public void RPC_Surrender(int surrenderingPlayerID)
        {
            Debug.Log($"[Bridge] 항복 수신: Player{surrenderingPlayerID}");
            FindAnyObjectByType<GameManager>()?.ReceiveSurrender(surrenderingPlayerID);
        }

        // ─── 내부 ─────────────────────────────────────────────────────

        void TryStartGame()
        {
            if (_gameStarted || _deck0 == null || _deck1 == null) return;
            _gameStarted = true;

            Debug.Log("[Bridge] 양쪽 덱 준비 완료 → 게임 시작");
            FindAnyObjectByType<GameManager>()?.OnDecksReady(_deck0, _deck1, LocalPlayerID);
        }

        PlayerDeck BuildDeck(DeckNetworkData data)
        {
            if (PlayerInventory.Instance == null)
            {
                Debug.LogError("[Bridge] PlayerInventory 없음!");
                return null;
            }

            var db   = PlayerInventory.Instance.allUnitsDatabase;
            var deck = ScriptableObject.CreateInstance<PlayerDeck>();

            deck.king            = db.Find(u => u.unitName == data.kingName);
            deck.pawn            = db.Find(u => u.unitName == data.pawnName);
            deck.kingEnhanceLevel = data.kingEnhanceLevel;
            deck.pawnEnhanceLevel = data.pawnEnhanceLevel;
            deck.customUnits              = new List<UnitDefinition>();
            deck.customUnitEnhanceLevels  = new List<int>();
            deck.selectedActiveSkills     = new List<SkillDefinition>();

            for (int i = 0; i < data.customUnitNames.Count; i++)
            {
                var def = db.Find(u => u.unitName == data.customUnitNames[i]);
                if (def != null)
                {
                    deck.customUnits.Add(def);
                    int lv = i < data.customUnitEnhanceLevels.Count ? data.customUnitEnhanceLevels[i] : 0;
                    deck.customUnitEnhanceLevels.Add(lv);
                }
            }

            foreach (var skillName in data.activeSkillNames)
            {
                foreach (var unit in db)
                {
                    if (unit.activeSkill?.skillName == skillName)
                    {
                        deck.selectedActiveSkills.Add(unit.activeSkill);
                        break;
                    }
                }
            }

            return deck;
        }
    }
}
