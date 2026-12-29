/** 공통 유틸 — 유닛 목록, 시간(KST), 랭크 계산, 유저 문서 기본형 */
const crypto = require("crypto");
const { HttpsError } = require("firebase-functions/v2/https");
const UNITS = require("../data/units.json");

const IS_EMULATOR = process.env.FUNCTIONS_EMULATOR === "true";
const RARITIES = ["Common", "Rare", "Epic", "Legendary"];

// ─── 유닛 ──────────────────────────────────────────────────────
const UNIT_BY_NAME = Object.fromEntries(UNITS.map(u => [u.unitName, u]));
const GACHA_POOL   = UNITS.filter(u => !u.isKing && !u.isPawn);

// 기물 이름 변경 기록 (옛 이름 → 새 이름). 저장된 보유 목록·옛 클라 요청을 새 이름으로 읽음
// 클라 Assets/Project/Core/UnitNames.cs 와 같은 내용으로 유지할 것
const UNIT_RENAMES = { "JS": "J" };   // 2026-12-30

function canonicalName(name) { return UNIT_RENAMES[name] || name; }

function getUnit(name) { return UNIT_BY_NAME[canonicalName(name)] || null; }

/** 보유 목록의 옛 이름을 새 이름으로 고침 (제자리). 바뀐 게 있으면 true */
function renameLegacyUnits(list) {
    let changed = false;
    if (Array.isArray(list))
        for (const u of list)
            if (u && UNIT_RENAMES[u.unitName]) { u.unitName = UNIT_RENAMES[u.unitName]; changed = true; }
    return changed;
}

function newInstance(unitName) {
    return { instanceId: crypto.randomUUID(), unitName, enhanceLevel: 0 };
}

/** 0 이상 1 미만 난수 (서버 전용, 예측 불가) */
function rand01() { return crypto.randomInt(0, 2 ** 32) / 2 ** 32; }

// ─── 시간 (KST, 일일/주간 리셋 시각 기준) ──────────────────────
const KST_MS = 9 * 3600 * 1000;

/** 리셋 시각(기본 05:00 KST) 기준 "게임 날짜" yyyy-MM-dd */
function dayKey(resetHour, now = Date.now()) {
    const d = new Date(now + KST_MS - resetHour * 3600 * 1000);
    return d.toISOString().slice(0, 10);
}

/** 리셋 시각 기준 그 주 월요일의 dayKey (주간 키) */
function weekKey(resetHour, now = Date.now()) {
    const d = new Date(now + KST_MS - resetHour * 3600 * 1000);
    const dow = (d.getUTCDay() + 6) % 7;   // 월=0 … 일=6
    d.setUTCDate(d.getUTCDate() - dow);
    return d.toISOString().slice(0, 10);
}

// ─── 랭크 ──────────────────────────────────────────────────────
/** 디비전 번호: D3=0, D2=1, D1=2, C3=3 … A1=11, S=12 */
function divisionIndex(points, rank) {
    if (points >= rank.sThreshold) return 12;
    return Math.max(0, Math.min(11, Math.floor(points / rank.divisionSize)));
}

const DIVISION_NAMES = ["D3", "D2", "D1", "C3", "C2", "C1", "B3", "B2", "B1", "A3", "A2", "A1", "S"];
function divisionName(idx) { return DIVISION_NAMES[idx]; }
function letterOf(idx) { return DIVISION_NAMES[idx][0]; }

/** 시즌 종료 강등: N디비전 하락 (S → A3 등). 디비전 시작 점수로 맞춤 */
function seasonDrop(points, rank) {
    const idx  = divisionIndex(points, rank);
    const next = Math.max(0, idx - rank.seasonDropDivisions);
    return next * rank.divisionSize;
}

function streakBonus(streak, rank) {
    const t = rank.streakBonus;
    return t[Math.min(Math.max(streak, 1), t.length) - 1] || 0;
}

// ─── 유저 문서 ─────────────────────────────────────────────────
/** 서버 관리 필드 기본형. 기존 문서에 없는 필드만 채울 때 사용 */
function defaultServerFields(cfg) {
    return {
        currency: 0,
        gems: 0,
        ownedUnits: [],
        rankPoints: 0,
        rankStreak: 0,
        rankBestDivision: 0,
        rankSeason: weekKey(cfg.daily.resetHourKST),
        pity: 0,
        stats: { games: 0, wins: 0, onlineWins: 0, rankedWins: 0, aiGames: 0, aiWins: 0, disputes: 0,
                 rankedGames: 0, rankedGamesWon: 0 },   // 랭크 승률용 한 쌍 (2026-12-30부터 함께 집계 — rankedWins는 판 수 없이 쌓여 승률 계산에 못 씀)
        daily:  { key: "", games: 0, wins: 0, claimed: [], attended: false, completed: false, aiReports: 0, rewardedGames: 0 },
        weekly: { key: "", games: 0, wins: 0, completeDays: 0, rankedGames: 0, claimed: [] },
        attendance: { totalDays: 0, lastKey: "" },
        achievementsClaimed: [],
        mailPending: 0,     // 안 받은 우편 수 (클라가 0이 아니면 claimMail 호출)
    };
}

/** daily / weekly 블록을 현재 키로 갱신 (날짜가 바뀌었으면 초기화) */
function rollPeriods(user, cfg, now = Date.now()) {
    const h  = cfg.daily.resetHourKST;
    const dk = dayKey(h, now);
    const wk = weekKey(h, now);
    const d0 = defaultServerFields(cfg);
    if (!user.daily || user.daily.key !== dk)   user.daily  = { ...d0.daily,  key: dk };
    if (!user.weekly || user.weekly.key !== wk) user.weekly = { ...d0.weekly, key: wk };
    user.stats = { ...d0.stats, ...(user.stats || {}) };
    user.attendance = { ...d0.attendance, ...(user.attendance || {}) };
    if (!Array.isArray(user.achievementsClaimed)) user.achievementsClaimed = [];
    return user;
}

// ─── 호출 검증 ─────────────────────────────────────────────────
function requireAuth(req) {
    if (!req.auth || !req.auth.uid) throw new HttpsError("unauthenticated", "로그인이 필요합니다.");
    return req.auth.uid;
}

function fail(code, msg) { throw new HttpsError(code, msg); }

module.exports = {
    IS_EMULATOR, RARITIES, UNITS, GACHA_POOL, getUnit, canonicalName, renameLegacyUnits, newInstance, rand01,
    dayKey, weekKey, divisionIndex, divisionName, letterOf, seasonDrop, streakBonus,
    defaultServerFields, rollPeriods, requireAuth, fail,
};
