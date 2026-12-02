/**
 * 온라인 대전 결과 처리 — gameLogs/{gameId} 생성 시 트리거.
 * 검증 통과 시 양쪽 유저에게: 골드(승/패), 랭크 점수(+승점·연승 보너스 / −패점), 미션·업적 진행.
 *
 * 한계(알고 있는 것): 결과는 제출한 한쪽 클라이언트의 보고를 기준으로 함.
 *   전투 재시뮬레이션(simulateGame)은 미구현 → 하루 보상 판수 상한으로 피해를 제한.
 */
const admin = require("firebase-admin");
const { onDocumentCreated } = require("firebase-functions/v2/firestore");
const { getConfig } = require("./config");
const { applySeason, addMail } = require("./season");
const { pickServerFields } = require("./userTx");
const C = require("./common");

/** 미션/업적 공통 진행 — 판 수·승리 누적 */
function recordGame(user, cfg, { won, online, ranked }) {
    user.stats.games += 1;
    if (won) {
        user.stats.wins += 1;
        if (online) user.stats.onlineWins += 1;
        if (ranked) user.stats.rankedWins += 1;
    }
    if (!online) return;   // 일일/주간 미션은 온라인 대전만 집계
    user.daily.games  += 1;
    user.weekly.games += 1;
    if (won) { user.daily.wins += 1; user.weekly.wins += 1; }
    if (ranked) user.weekly.rankedGames += 1;

    // "일일 완료일" — 지정 미션을 모두 달성한 첫 순간에 주간 카운트 +1
    if (!user.daily.completed) {
        const done = cfg.daily.completeDayMissions.every(id => {
            const m = cfg.daily.missions.find(x => x.id === id);
            return m && (user.daily[m.stat] || 0) >= m.target;
        });
        if (done) { user.daily.completed = true; user.weekly.completeDays += 1; }
    }
}

function applyRank(user, cfg, won, sink, uid) {
    const rank = cfg.rank;
    const before = user.rankPoints || 0;
    let delta;
    if (won) {
        user.rankStreak = (user.rankStreak || 0) + 1;
        delta = rank.win + C.streakBonus(user.rankStreak, rank);
    } else {
        user.rankStreak = 0;
        delta = -Math.min(rank.loss, before);   // 0점 바닥
    }
    user.rankPoints = before + delta;

    // 알파벳 첫 도달 보상 (1회)
    const div = C.divisionIndex(user.rankPoints, rank);
    if (div > (user.rankBestDivision || 0)) {
        const prevLetter = C.letterOf(user.rankBestDivision || 0);
        const letter = C.letterOf(div);
        user.rankBestDivision = div;
        const gems = rank.firstPromotionGems[letter];
        if (letter !== prevLetter && gems) {
            addMail(sink, uid, cfg, { title: `첫 ${letter} 랭크 달성`, gems, source: `promotion:${letter}` });
        }
    }
    return delta;
}

const verifyGameResult = onDocumentCreated("gameLogs/{gameId}", async event => {
    const snap = event.data;
    const gameId = event.params.gameId;
    const data = snap.data();
    const cfg = await getConfig();
    const m = cfg.match;

    const reject = async reason => {
        console.error(`[${gameId}] 거부: ${reason}`);
        await snap.ref.update({ verified: false, reason });
    };

    if (data.verified !== undefined) return;

    const { player0uid, player1uid, winnerPlayerID, isRanked, events, submittedBy, timestamp } = data;
    if (!player0uid || !player1uid || (winnerPlayerID !== 0 && winnerPlayerID !== 1)) return reject("missing_fields");
    if (player0uid === player1uid) return reject("same_player");
    if (submittedBy !== player0uid && submittedBy !== player1uid) return reject("invalid_submitter");

    if (timestamp && timestamp.toMillis && Date.now() - timestamp.toMillis() > m.maxAgeMinutes * 60000)
        return reject("submission_too_old");

    const all = Array.isArray(events) ? events : [];
    const forfeit = data.endReason === "forfeit" || data.endReason === "disconnect";
    // 항복/이탈로 끝난 판은 이벤트가 적을 수 있음 → 최소 이벤트 검사는 정상 종료 판에만
    if (!forfeit) {
        if (all.length < m.minEvents) return reject("too_few_events");
        if (all.filter(e => e.eventType === "move").length < m.minMoves) return reject("too_few_moves");
    }

    const uids = [player0uid, player1uid];
    const winnerUid = uids[winnerPlayerID];
    const db = admin.firestore();
    const result = {};

    await db.runTransaction(async tx => {
        const refs  = uids.map(u => db.collection("users").doc(u));
        const snaps = await Promise.all(refs.map(r => tx.get(r)));
        const writes = [];
        const sink = { set: (r, d, o) => writes.push([r, d, o]) };

        snaps.forEach((s, i) => {
            const uid = uids[i];
            if (!s.exists || s.data().currency === undefined) { result[uid] = { skipped: "no_player" }; return; }
            const user = s.data();
            applySeason(sink, uid, user, cfg);
            C.rollPeriods(user, cfg);

            const won = uid === winnerUid;
            const res = { won, gold: 0, rankDelta: 0 };

            if ((user.daily.rewardedGames || 0) < m.dailyRewardCap) {
                user.daily.rewardedGames = (user.daily.rewardedGames || 0) + 1;
                res.gold = won ? m.goldWin : m.goldLoss;
                user.currency += res.gold;
                if (isRanked) res.rankDelta = applyRank(user, cfg, won, sink, uid);
                recordGame(user, cfg, { won, online: true, ranked: !!isRanked });
            } else {
                res.capped = true;
            }
            res.rankPoints = user.rankPoints;
            res.rankStreak = user.rankStreak;
            result[uid] = res;
            writes.push([refs[i], pickServerFields(user), { merge: true }]);
        });

        for (const [r, d, o] of writes) o ? tx.set(r, d, o) : tx.set(r, d);
        tx.update(snap.ref, { verified: true, verifiedWinner: winnerPlayerID, result });
    });

    console.log(`[${gameId}] 처리 완료`, JSON.stringify(result));
});

module.exports = { verifyGameResult, recordGame, applyRank };
