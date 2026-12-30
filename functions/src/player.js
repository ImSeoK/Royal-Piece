/**
 * 플레이어 관련 서버 함수 — 초기화, 설정 조회, 출석, 미션, 업적, 우편함, AI 대전 보고, 결제 지급, 개발용 치트
 */
const admin = require("firebase-admin");
const { FieldValue, Timestamp } = require("firebase-admin/firestore");
const { onCall } = require("firebase-functions/v2/https");
const { getConfig, clearConfigCache } = require("./config");
const { withUser, userRef, summary } = require("./userTx");
const { runSeasonReset } = require("./season");
const C = require("./common");

function grant(user, r) {
    const gems = r.gems || 0, currency = r.currency || 0;
    user.gems += gems;
    user.currency += currency;
    return { gems, currency };
}

// ─── 초기화 ────────────────────────────────────────────────────
/** 로그인 직후 호출. 신규 유저는 시작 재화·유닛 지급, 기존 문서는 빠진 서버 필드만 채움. 여러 번 불러도 안전 */
const initPlayer = onCall(async req => {
    const uid = C.requireAuth(req);
    const cfg = await getConfig();

    return admin.firestore().runTransaction(async tx => {
        const ref = userRef(uid);
        const snap = await tx.get(ref);
        const base = C.defaultServerFields(cfg);

        if (!snap.exists) {
            const user = {
                ...base,
                currency: cfg.starter.currency,
                gems: cfg.starter.gems,
                ownedUnits: cfg.starter.units.filter(n => C.getUnit(n)).map(C.newInstance),
                createdAt: FieldValue.serverTimestamp(),
            };
            C.rollPeriods(user, cfg);
            tx.set(ref, user);
            return { created: true, ...summary(user) };
        }

        const cur = snap.data();
        const fill = {};
        for (const [k, v] of Object.entries(base)) if (cur[k] === undefined) fill[k] = v;
        // 이름 바뀐 기물(JS→J 등)을 로그인 때 새 이름으로 고쳐 저장
        if (C.renameLegacyUnits(cur.ownedUnits)) fill.ownedUnits = cur.ownedUnits;
        if (Object.keys(fill).length > 0) tx.set(ref, fill, { merge: true });
        return { created: false, migrated: Object.keys(fill), ...summary({ ...cur, ...fill }) };
    });
});

/** 클라이언트가 화면 표시용으로 쓰는 경제 수치 (기본값 + config/economy) */
const getEconomyConfig = onCall(async req => {
    C.requireAuth(req);
    const cfg = await getConfig();
    const { iap, ...rest } = cfg;
    return rest;
});

// ─── 출석 ──────────────────────────────────────────────────────
const claimAttendance = onCall(async req => {
    const uid = C.requireAuth(req);
    return withUser(uid, (user, { cfg }) => {
        if (user.daily.attended) C.fail("already-exists", "오늘 출석 보상을 이미 받았습니다.");
        user.daily.attended = true;
        const got = grant(user, cfg.daily.attendance);

        let bonus = null;
        if (user.attendance.lastKey !== user.daily.key) {
            user.attendance.lastKey = user.daily.key;
            user.attendance.totalDays += 1;
            const ca = cfg.daily.cumulativeAttendance;
            if (ca.everyDays > 0 && user.attendance.totalDays % ca.everyDays === 0)
                bonus = grant(user, { gems: ca.gems });
        }
        return { granted: got, cumulativeBonus: bonus, totalDays: user.attendance.totalDays, ...summary(user) };
    });
});

// ─── 미션 ──────────────────────────────────────────────────────
const claimMission = onCall(async req => {
    const uid = C.requireAuth(req);
    const { period, id } = req.data || {};
    if (period !== "daily" && period !== "weekly") C.fail("invalid-argument", "period는 daily 또는 weekly");

    return withUser(uid, (user, { cfg }) => {
        const def = cfg[period].missions.find(m => m.id === id);
        if (!def) C.fail("not-found", "없는 미션입니다.");
        const block = user[period];
        if ((block[def.stat] || 0) < def.target) C.fail("failed-precondition", "미션을 아직 달성하지 못했습니다.");
        if (block.claimed.includes(id)) C.fail("already-exists", "이미 받은 보상입니다.");
        block.claimed.push(id);
        return { granted: grant(user, def), ...summary(user) };
    });
});

// ─── 업적 ──────────────────────────────────────────────────────
const claimAchievement = onCall(async req => {
    const uid = C.requireAuth(req);
    const { id } = req.data || {};
    return withUser(uid, (user, { cfg }) => {
        const def = cfg.achievements.find(a => a.id === id);
        if (!def) C.fail("not-found", "없는 업적입니다.");
        if ((user.stats[def.stat] || 0) < def.target) C.fail("failed-precondition", "업적을 아직 달성하지 못했습니다.");
        if (user.achievementsClaimed.includes(id)) C.fail("already-exists", "이미 받은 보상입니다.");
        user.achievementsClaimed.push(id);
        return { granted: grant(user, def), ...summary(user) };
    });
});

// ─── AI 대전 보고 (업적 진행 전용, 재화 지급 없음) ─────────────
const reportAiGame = onCall(async req => {
    const uid = C.requireAuth(req);
    const won = !!(req.data && req.data.won);
    return withUser(uid, (user, { cfg }) => {
        if ((user.daily.aiReports || 0) >= cfg.aiDailyReportCap) return { counted: false, ...summary(user) };
        user.daily.aiReports = (user.daily.aiReports || 0) + 1;
        user.stats.aiGames += 1;
        if (won) user.stats.aiWins += 1;
        return { counted: true, aiWins: user.stats.aiWins, ...summary(user) };
    });
});

// ─── 우편함 ────────────────────────────────────────────────────
/** mailId 지정 시 한 통, 없으면 받을 수 있는 우편 전부 수령 */
const claimMail = onCall(async req => {
    const uid = C.requireAuth(req);
    const mailId = req.data && req.data.mailId;

    return withUser(uid, async (user, { tx, sink }) => {
        const col = userRef(uid).collection("mail");
        let docs;
        if (mailId) {
            const s = await tx.get(col.doc(mailId));
            if (!s.exists) C.fail("not-found", "없는 우편입니다.");
            docs = [s];
        } else {
            docs = (await tx.get(col.where("claimed", "==", false).limit(100))).docs;
        }

        const now = Date.now();
        let gems = 0, currency = 0;
        const claimed = [];
        for (const d of docs) {
            const m = d.data();
            if (m.claimed) continue;
            if (m.expiresAt && m.expiresAt.toMillis() < now) continue;
            gems += m.gems || 0;
            currency += m.currency || 0;
            claimed.push(d.id);
            sink.set(d.ref, { claimed: true, claimedAt: FieldValue.serverTimestamp() }, { merge: true });
        }
        if (mailId && claimed.length === 0) C.fail("failed-precondition", "받을 수 없는 우편입니다.");
        // 전체 수령이면 남은 우편 없음(100통 넘게 쌓였으면 1로 남겨 다음에 한 번 더). 한 통 수령이면 그만큼 감소
        user.mailPending = mailId ? Math.max(0, (user.mailPending || 0) - claimed.length) : (docs.length >= 100 ? 1 : 0);
        grant(user, { gems, currency });
        return { claimed, granted: { gems, currency }, ...summary(user) };
    });
});

// ─── 결제 지급 ─────────────────────────────────────────────────
/** TODO: 스토어 영수증 검증 구현 (개발자 계정 생성 후). 그 전까지 프로덕션은 config.iap.allowUnverified=false 로 거부 */
const purchaseGrant = onCall(async req => {
    const uid = C.requireAuth(req);
    const { productId } = req.data || {};
    const cfg = await getConfig();
    if (!C.IS_EMULATOR && !cfg.iap.allowUnverified)
        C.fail("unimplemented", "결제 검증이 아직 준비되지 않았습니다.");
    const product = cfg.iap.products[productId];
    if (!product) C.fail("not-found", "없는 상품입니다.");
    return withUser(uid, user => ({ productId, granted: grant(user, product), ...summary(user) }));
});

// ─── 계정 삭제 ─────────────────────────────────────────────────
/**
 * 본인 계정 삭제 (구글 플레이 정책: 앱 안에서 삭제 가능해야 함). data: { confirm: true } 필수 (실수 호출 방지)
 * 지움: users/{uid} + 하위(mail) → 로그인 계정(Auth). 서버 권한이라 '최근 로그인 필요' 제한 없음.
 * 남김: matches(상대방 전적 근거)·seasons(집계) — 이름·이메일 없이 uid만 있음.
 */
const deleteAccount = onCall(async req => {
    const uid = C.requireAuth(req);
    if (!req.data || req.data.confirm !== true) C.fail("invalid-argument", "삭제 확인이 필요합니다.");

    await admin.firestore().recursiveDelete(userRef(uid));

    // 에뮬레이터에 Auth 에뮬레이터가 없으면 Admin SDK가 실서버 Auth로 나가므로 건너뜀
    if (!C.IS_EMULATOR || process.env.FIREBASE_AUTH_EMULATOR_HOST) {
        try { await admin.auth().deleteUser(uid); }
        catch (e) { if (e.code !== "auth/user-not-found") throw e; }
    }
    console.log(`[deleteAccount] ${uid} 삭제`);
    return { deleted: true };
});

// ─── 개발용 ────────────────────────────────────────────────────
/** 에뮬레이터이거나 config/admins.uids 배열에 등록된 계정만 사용 가능 */
async function requireDev(uid) {
    if (C.IS_EMULATOR) return;
    const s = await admin.firestore().doc("config/admins").get();
    const uids = s.exists ? (s.data().uids || []) : [];
    if (!uids.includes(uid)) C.fail("permission-denied", "개발 계정 전용입니다.");
}

/**
 * 테스트 지급/초기화. data 예:
 *  { gems: 9999, currency: 99999 }              재화 추가 (음수 가능)
 *  { units: ["레나", "모노"] } / { allUnits: true } 유닛 추가 (allUnits: 가챠 풀 전부 1개씩)
 *  { rankPoints: 900, rankStreak: 0 }           랭크 직접 설정
 *  { resetDaily: true }                         오늘 출석/미션 초기화
 *  { runSeasonReset: true }                     주간 시즌 종료 즉시 실행 (에뮬레이터 전용)
 */
const devGrant = onCall(async req => {
    const uid = C.requireAuth(req);
    await requireDev(uid);
    const d = req.data || {};

    if (d.runMatchResolver) {
        if (!C.IS_EMULATOR) C.fail("permission-denied", "에뮬레이터 전용입니다.");
        // 시간을 넘겨 "한쪽 보고 대기 시간 경과"를 시뮬레이션
        return require("./match").runMatchResolver(Date.now() + (d.advanceMinutes || 0) * 60000);
    }

    if (d.runSeasonReset) {
        if (!C.IS_EMULATOR) C.fail("permission-denied", "에뮬레이터 전용입니다.");
        clearConfigCache();
        // 다음 주로 시간을 넘겨 시즌 종료를 시뮬레이션
        return runSeasonReset(Date.now() + 7 * 86400 * 1000);
    }

    return withUser(uid, user => {
        user.gems = Math.max(0, user.gems + (d.gems || 0));
        user.currency = Math.max(0, user.currency + (d.currency || 0));
        const names = d.allUnits ? C.GACHA_POOL.map(u => u.unitName) : (d.units || []);
        for (const n of names) if (C.getUnit(n)) user.ownedUnits.push(C.newInstance(n));
        if (typeof d.rankPoints === "number") user.rankPoints = Math.max(0, d.rankPoints);
        if (typeof d.rankStreak === "number") user.rankStreak = Math.max(0, d.rankStreak);
        if (d.resetDaily) user.daily = { ...C.defaultServerFields({ daily: { resetHourKST: 5 } }).daily, key: user.daily.key };
        return summary(user);
    });
});

module.exports = {
    initPlayer, getEconomyConfig, claimAttendance, claimMission, claimAchievement,
    reportAiGame, claimMail, purchaseGrant, devGrant, deleteAccount,
};
