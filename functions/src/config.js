/**
 * 경제 수치 — 기본값은 여기, 운영 중 조정은 Firestore config/economy 문서로.
 * config/economy 에 적은 값만 기본값을 덮어씀(부분 덮어쓰기 가능). 문서가 없으면 기본값 그대로 동작.
 * 근거: memory/economy_plan.md §5 ~ §5-4 (2026-12-02 확정 출발값)
 */
const admin = require("firebase-admin");

const DEFAULTS = {
    starter: {
        currency: 5000,
        gems: 3000,
        // 덱 자유 슬롯 7칸을 바로 채울 수 있도록 Common 7개 (룩2/나이트2/비숍2/인챈터1)
        units: ["첸", "팔란", "다윈", "폴", "마르탈", "엘리", "단즈"],
    },

    gacha: {
        singleCost: 100,
        tenCost: 900,
        rates: { Common: 60, Rare: 30, Epic: 8, Legendary: 2 },   // 합계 100
        pityCap: 100,               // N번째 뽑기에 Legendary 보장
        tenPullGuaranteeRare: true, // 10연차 10번째 Rare 이상
        weightOverrides: {},        // { "유닛이름": 가중치 } — units.json 값 덮어쓰기
        // 확률 정보 팝업 표시용 — 기물 추가·확률/가중치 변경 시 직접 올릴 것 (CLAUDE.md '기물 추가 절차')
        poolVersion: "v1",
        oddsUpdatedAt: "2026-12-29",
    },

    enhance: {
        maxLevel: 10,
        materials: { Common: 3, Rare: 2, Epic: 2, Legendary: 1 },
        goldPerLevel: { Common: 30, Rare: 60, Epic: 120, Legendary: 200 }, // × 목표 레벨
    },

    exchange: {
        materials: { Common: 5, Rare: 4, Epic: 3, Legendary: 2 },
        gold: { Common: 100, Rare: 300, Epic: 800, Legendary: 2000 },
    },

    sell: { Common: 50, Rare: 150, Epic: 400, Legendary: 1000 },

    match: {
        goldWin: 80,
        goldLoss: 30,
        minMoves: 3,
        minEvents: 5,
        dailyRewardCap: 60,     // 하루 보상 지급 판수 상한 (어뷰징 완화)
        singleReportWaitMinutes: 10,  // 한쪽만 보고한 경기를 그 보고로 정산하기까지 대기
        abandonHours: 6,              // 보고 없이 방치된 경기 정리
        deckMaxUnits: 7,              // 덱 자유 슬롯 수 (킹·폰 제외)
    },

    rank: {
        win: 45,
        loss: 30,
        streakBonus: [0, 5, 10, 15, 20, 25], // 1승, 2연승, … 6연승 이상
        divisionSize: 100,
        sThreshold: 1200,
        seasonDropDivisions: 3,
        // 주간 보상(젬) — 인덱스 = 디비전 번호 (D3=0, D2=1 … A1=11, S=12)
        weeklyRewardGems: [200, 300, 400, 500, 600, 700, 750, 900, 1050, 1500, 1800, 2100, 3000],
        weeklyRewardMinGames: 1, // 그 주 랭크전 최소 판수
        // 알파벳 첫 도달 1회 보상 (젬)
        firstPromotionGems: { C: 200, B: 400, A: 700, S: 1000 },
    },

    daily: {
        resetHourKST: 5,
        attendance: { gems: 40, currency: 100 },
        cumulativeAttendance: { everyDays: 7, gems: 300 },
        missions: [
            { id: "play1", stat: "games", target: 1, gems: 40 },
            { id: "play3", stat: "games", target: 3, gems: 60 },
            { id: "win1",  stat: "wins",  target: 1, gems: 60 },
            { id: "win3",  stat: "wins",  target: 3, currency: 150 },
        ],
        // 이 미션들을 모두 달성한 날 = "일일 완료일" (주간 미션 조건)
        completeDayMissions: ["play1", "play3", "win1"],
    },

    weekly: {
        missions: [
            { id: "play10",     stat: "games",        target: 10, gems: 200 },
            { id: "win5",       stat: "wins",         target: 5,  gems: 200 },
            { id: "dailyDays4", stat: "completeDays", target: 4,  gems: 200 },
        ],
    },

    // 업적 — stat 누적치가 target 이상이면 1회 수령. (임시 목록, 운영하며 추가)
    achievements: [
        { id: "ai_win_10",      stat: "aiWins",     target: 10,  gems: 100 },
        { id: "ai_win_50",      stat: "aiWins",     target: 50,  gems: 200 },
        { id: "ai_win_100",     stat: "aiWins",     target: 100, gems: 300 },
        { id: "online_win_10",  stat: "onlineWins", target: 10,  gems: 100 },
        { id: "online_win_50",  stat: "onlineWins", target: 50,  gems: 300 },
        { id: "online_win_200", stat: "onlineWins", target: 200, gems: 500 },
        { id: "games_100",      stat: "games",      target: 100, gems: 300 },
    ],
    aiDailyReportCap: 50,   // AI 대전 결과 보고 하루 상한 (업적 진행용)

    mail: { expireDays: 30 },

    iap: {
        // 영수증 서버 검증 구현 전까지 프로덕션에서는 지급 거부. (에뮬레이터는 항상 허용)
        allowUnverified: false,
        products: {
            gem_small:        { gems: 1000 },
            gem_medium:       { gems: 6000 },
            gem_large:        { gems: 15000 },
            starter_pack:     { gems: 3000 },
            currency_small:   { currency: 5000 },
            currency_medium:  { currency: 30000 },
            currency_large:   { currency: 80000 },
            currency_starter: { currency: 15000 },
        },
    },
};

function isObj(v) { return v && typeof v === "object" && !Array.isArray(v); }

function deepMerge(base, over) {
    if (!isObj(over)) return base;
    const out = { ...base };
    for (const [k, v] of Object.entries(over)) {
        out[k] = isObj(v) && isObj(base[k]) ? deepMerge(base[k], v) : v;
    }
    return out;
}

let _cache = null;
let _cacheAt = 0;
const CACHE_MS = 30 * 1000;

/** 기본값 + config/economy 덮어쓰기. 30초 캐시. */
async function getConfig() {
    const now = Date.now();
    if (_cache && now - _cacheAt < CACHE_MS) return _cache;
    let override = {};
    try {
        const snap = await admin.firestore().doc("config/economy").get();
        if (snap.exists) override = snap.data();
    } catch (e) {
        console.error("config/economy 읽기 실패 — 기본값 사용", e);
    }
    _cache = deepMerge(DEFAULTS, override);
    _cacheAt = now;
    return _cache;
}

function clearConfigCache() { _cache = null; }

module.exports = { DEFAULTS, getConfig, clearConfigCache, deepMerge };
