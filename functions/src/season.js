/**
 * 주간 랭크 시즌 — 매주 월요일 05:00 KST 종료.
 *  - 종료 시: 그 주 랭크전을 했으면 디비전별 젬 보상을 우편함으로, 점수는 N디비전 강등, 연승 초기화
 *  - 예약 함수(weeklySeasonReset)가 전체 유저를 처리하고, 놓친 유저는 다음 서버 접근 때 지연 처리(applySeason)
 *  - 종료된 시즌의 티어 분포/판수 분포를 seasons/{주간키} 에 기록 → 출시 후 점수 조정 근거
 */
const admin = require("firebase-admin");
const { FieldValue, Timestamp } = require("firebase-admin/firestore");
const { onSchedule } = require("firebase-functions/v2/scheduler");
const { getConfig } = require("./config");
const C = require("./common");

function db() { return admin.firestore(); }

/** 우편 생성 (트랜잭션 안에서 사용 가능) */
/** 우편 생성. user(메모리 객체)를 주면 mailPending(안 받은 우편 수)도 올림 → 클라는 이 값이 있을 때만 수령 요청 */
function addMail(tx, uid, cfg, { title, body = "", gems = 0, currency = 0, source = "" }, user = null) {
    if (user) user.mailPending = (user.mailPending || 0) + 1;
    const ref = db().collection("users").doc(uid).collection("mail").doc();
    const expires = Date.now() + cfg.mail.expireDays * 86400 * 1000;
    tx.set(ref, {
        title, body, gems, currency, source,
        claimed: false,
        createdAt: FieldValue.serverTimestamp(),
        expiresAt: Timestamp.fromMillis(expires),
    });
    return ref.id;
}

function weeksBetween(fromKey, toKey) {
    const ms = Date.parse(toKey) - Date.parse(fromKey);
    return Math.max(0, Math.round(ms / (7 * 86400 * 1000)));
}

/**
 * 유저 객체에 시즌 종료를 반영 (지난 시즌이면). 반환: 처리 요약 또는 null.
 * user 는 메모리 상 객체 — 호출자가 저장. 우편은 tx로 기록.
 */
function applySeason(tx, uid, user, cfg, now = Date.now()) {
    const current = C.weekKey(cfg.daily.resetHourKST, now);
    const last = user.rankSeason || current;
    if (last >= current) { user.rankSeason = current; return null; }

    const rank = cfg.rank;
    const points = user.rankPoints || 0;
    const div = C.divisionIndex(points, rank);
    const played = (user.weekly && user.weekly.key === last) ? (user.weekly.rankedGames || 0) : 0;

    let rewardGems = 0;
    if (played >= rank.weeklyRewardMinGames) {
        rewardGems = rank.weeklyRewardGems[div] || 0;
        if (rewardGems > 0) {
            addMail(tx, uid, cfg, {
                title: `주간 랭크 보상 (${C.divisionName(div)})`,
                body: `${last} 시즌 최종 ${C.divisionName(div)} 달성 보상`,
                gems: rewardGems,
                source: `season:${last}`,
            }, user);
        }
    }

    // 지난 주 수만큼 강등 반복 (오래 미접속 시 여러 번)
    let p = points;
    const weeks = Math.min(13, weeksBetween(last, current));
    for (let i = 0; i < weeks; i++) p = C.seasonDrop(p, rank);

    user.rankPoints = p;
    user.rankStreak = 0;
    user.rankSeason = current;
    return { season: last, division: div, rankedGames: played, rewardGems, newPoints: p };
}

/** 매주 월요일 05:00 KST — 지난 시즌 유저 일괄 처리 + 통계 기록 */
const weeklySeasonReset = onSchedule(
    { schedule: "0 5 * * 1", timeZone: "Asia/Seoul", timeoutSeconds: 540 },
    async () => { await runSeasonReset(); });

async function runSeasonReset(now = Date.now()) {
    const cfg = await getConfig();
    const current = C.weekKey(cfg.daily.resetHourKST, now);
    const statsBySeason = {};
    let processed = 0;

    for (;;) {
        const page = await db().collection("users")
            .where("rankSeason", "<", current).limit(200).get();
        if (page.empty) break;

        for (const doc of page.docs) {
            const res = await db().runTransaction(async tx => {
                const snap = await tx.get(doc.ref);
                if (!snap.exists) return null;
                const user = snap.data();
                const r = applySeason(tx, doc.id, user, cfg, now);
                tx.update(doc.ref, {
                    rankPoints: user.rankPoints, rankStreak: user.rankStreak, rankSeason: user.rankSeason,
                    mailPending: user.mailPending || 0,
                });
                return r;
            });
            processed++;
            if (res && res.rankedGames > 0) {
                const s = statsBySeason[res.season] ||= { players: 0, divisions: Array(13).fill(0), games: {} };
                s.players++;
                s.divisions[res.division]++;
                const bucket = String(Math.min(100, Math.floor(res.rankedGames / 5) * 5)); // 5판 단위
                s.games[bucket] = (s.games[bucket] || 0) + 1;
            }
        }
    }

    for (const [season, s] of Object.entries(statsBySeason)) {
        await db().collection("seasons").doc(season).set({
            ...s, closedAt: FieldValue.serverTimestamp(),
        }, { merge: true });
    }
    console.log(`[season] ${current} 시작 — 처리 ${processed}명`, JSON.stringify(statsBySeason));
    return { processed, statsBySeason };
}

module.exports = { weeklySeasonReset, runSeasonReset, applySeason, addMail };
