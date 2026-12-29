/**
 * 온라인 대전 결과 처리 — "경기 등록 → 양쪽 보고 대조" (matches/{matchId}, matchId = Photon 세션 이름)
 *
 *   ① registerMatch : 대전 시작 시 양쪽이 각자 "이 방에서 이 상대와 경기" 등록. 서로 상대로 지목해야 경기 성립(active)
 *   ② reportMatch   : 대전 종료 시 양쪽이 각자 승자 보고
 *        - 두 보고 일치 → 정산 (골드·랭크·미션)
 *        - 두 보고 불일치 → 무효 + 양쪽 stats.disputes +1 (분쟁 기록)
 *        - 한쪽만 보고(상대 강제 종료 등) → 일정 시간 뒤 예약 함수가 그 보고로 정산 (singleReport)
 *          그 뒤 늦게 온 상대 보고가 다르면 정산을 되돌리고 분쟁 처리
 *   ③ resolveMatches: 10분마다 한쪽 보고만 남은 경기 정산, 오래 방치된 경기 정리
 *
 * 막는 것: 경기 없이 가짜 결과 제출, 남의 uid를 상대로 적어 점수 깎기, 먼저 보낸 쪽이 이기는 구조,
 *          보유하지 않은 유닛으로 덱 등록(등록 거부), 등록과 다른 덱으로 대전(상대가 본 덱과 대조 → 무효)
 * 못 막는 것: 메모리 조작으로 실제 전투를 이기는 것 → 서버 재시뮬레이션(Phase 4)
 * 클라이언트는 matches 를 직접 읽고 쓸 수 없음 (rules). 경기 기록은 서버만 남긴다.
 */
const admin = require("firebase-admin");
const { FieldValue, Timestamp } = require("firebase-admin/firestore");
const { onCall } = require("firebase-functions/v2/https");
const { onSchedule } = require("firebase-functions/v2/scheduler");
const { getConfig } = require("./config");
const { applySeason, addMail } = require("./season");
const { pickServerFields } = require("./userTx");
const C = require("./common");

const END_REASONS = ["king", "forfeit", "disconnect"];
const MAX_EVENTS  = 3000;

// ParrelSync 클론은 서버를 쓰지 않음 → 에뮬레이터에서만 클론 상대를 "등록·보고 일치"로 간주 (실서버에서는 절대 통과 안 함)
const CLONE_PREFIX = "clone-test-";
const isCloneTest = uid => C.IS_EMULATOR && typeof uid === "string" && uid.startsWith(CLONE_PREFIX);

function matchRef(id) { return admin.firestore().collection("matches").doc(id); }
function validId(s) { return typeof s === "string" && s.length > 0 && s.length <= 128 && !s.includes("/"); }

/** 미션/업적 공통 진행 — 판 수·승리 누적 */
function recordGame(user, cfg, { won, online, ranked }) {
    user.stats.games += 1;
    if (ranked) {   // 메인 화면 승률 = 랭크전만
        user.stats.rankedGames += 1;
        if (won) user.stats.rankedGamesWon += 1;
    }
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
        delta = before > 0 ? -Math.min(rank.loss, before) : 0;   // 0점 바닥 (0점이면 -0 대신 0)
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
            addMail(sink, uid, cfg, { title: `첫 ${letter} 랭크 달성`, gems, source: `promotion:${letter}` }, user);
        }
    }
    return delta;
}


// ─── 정산 공통 ─────────────────────────────────────────────────

/** 트랜잭션 안에서 참가자 유저 문서 읽기 (쓰기 전에 호출). 문서가 없으면(클론 등) user=null */
async function readUsers(tx, uids) {
    const refs  = uids.map(u => admin.firestore().collection("users").doc(u));
    const snaps = await Promise.all(refs.map(r => tx.get(r)));
    return uids.map((uid, i) => {
        const s = snaps[i];
        const ok = s.exists && s.data().currency !== undefined;
        return { uid, ref: refs[i], user: ok ? s.data() : null };
    });
}

/** 유저 문서를 고치기 전 공통 처리 (밀린 시즌 정산, 일/주 키 갱신) */
function prep(players, cfg, sink) {
    for (const p of players) {
        if (!p.user) continue;
        applySeason(sink, p.uid, p.user, cfg);
        C.rollPeriods(p.user, cfg);
    }
}

/** "킹 처치로 끝났다"는 보고인데 이동이 너무 적으면 문제 사유 반환 */
function reportProblem(report, m) {
    if (!report || report.clone || report.endReason !== "king") return null;
    const ev = report.events || [];
    if (ev.length < m.minEvents) return "too_few_events";
    if (ev.filter(e => e && e.eventType === "move").length < m.minMoves) return "too_few_moves";
    return null;
}

/** 승패 정산: 골드 · 랭크 · 미션. 하루 보상 판수 상한을 넘으면 기록만 */
function settle(players, winnerUid, ranked, cfg, sink) {
    const m = cfg.match;
    const result = {};
    for (const p of players) {
        if (!p.user) { result[p.uid] = { skipped: "no_player" }; continue; }
        const user = p.user;
        const won = p.uid === winnerUid;
        const res = { won, gold: 0, rankDelta: 0 };
        if ((user.daily.rewardedGames || 0) < m.dailyRewardCap) {
            user.daily.rewardedGames = (user.daily.rewardedGames || 0) + 1;
            res.gold = won ? m.goldWin : m.goldLoss;
            user.currency += res.gold;
            if (ranked) res.rankDelta = applyRank(user, cfg, won, sink, p.uid);
            recordGame(user, cfg, { won, online: true, ranked: !!ranked });
        } else {
            res.capped = true;
        }
        res.rankPoints = user.rankPoints;
        res.rankStreak = user.rankStreak;
        result[p.uid] = res;
    }
    return result;
}

function addDispute(players) {
    for (const p of players) if (p.user) p.user.stats.disputes = (p.user.stats.disputes || 0) + 1;
}

/** 한쪽 보고로 정산한 뒤 반대 보고가 늦게 왔을 때: 골드·랭크 점수 되돌리기 (판수 통계는 그대로) */
function revert(players, prevResult) {
    for (const p of players) {
        const r = prevResult[p.uid];
        if (!p.user || !r || r.skipped) continue;
        p.user.currency   = Math.max(0, p.user.currency - (r.gold || 0));
        p.user.rankPoints = Math.max(0, (p.user.rankPoints || 0) - (r.rankDelta || 0));
        if (r.won) p.user.rankStreak = 0;
    }
    addDispute(players);
}

/** 양쪽 보고가 모두 모였을 때 판정 → match 문서에 쓸 필드 */
function decide(players, reports, match, cfg, sink) {
    prep(players, cfg, sink);
    const now = Timestamp.now();
    const all = match.uids.map(u => reports[u]);
    const winners = new Set(all.map(r => r.winner));
    if (winners.size > 1) {
        addDispute(players);
        return { status: "disputed", reason: "winner_conflict", resolvedAt: now };
    }
    const real = all.filter(r => !r.clone);
    // 실제로 본 상대 덱이 상대가 서버에 등록한 덱과 다름 → 등록하지 않은 덱으로 싸운 경기
    if (real.some(r => r.opponentDeck === "mismatch")) {
        addDispute(players);
        return { status: "void", reason: "deck_mismatch", resolvedAt: now };
    }
    const problems = real.map(r => reportProblem(r, cfg.match));
    if (problems.every(Boolean)) return { status: "void", reason: problems[0], resolvedAt: now };

    const winner = [...winners][0];
    const result = settle(players, winner, match.ranked, cfg, sink);
    return { status: "resolved", winner, result, resolvedAt: now };
}

function flush(tx, players, writes) {
    for (const [r, d, o] of writes) o ? tx.set(r, d, o) : tx.set(r, d);
    for (const p of players) if (p.user) tx.set(p.ref, pickServerFields(p.user), { merge: true });
}

// ─── 덱 검증 ───────────────────────────────────────────────────

/** 덱을 비교용 문자열로: 순서와 무관하게 "이름:강화" 목록 + 킹·폰 */
function deckSig(units, king, kingLv, pawn, pawnLv) {
    const list = units.map(u => `${u.unitName}:${u.enhanceLevel | 0}`).sort();
    return `${list.join(",")}|K=${king}:${kingLv | 0}|P=${pawn}:${pawnLv | 0}`;
}

/** 킹·폰의 강화 레벨: 그 유닛을 보유하고 있으면 가장 높은 강화, 아니면 0 (클라 DeckStorage.PickInstances 와 같은 규칙) */
function bestLevel(owned, name) {
    let lv = 0;
    for (const o of owned) if (o && o.unitName === name) lv = Math.max(lv, o.enhanceLevel | 0);
    return lv;
}

/**
 * 등록하려는 덱이 실제 보유 유닛으로 구성됐는지 검사 → 서버가 확정한 덱 서명 반환.
 * deck: { units: [instanceId…], king, pawn, kingEnhance, pawnEnhance }
 */
function verifyDeck(user, deck, cfg) {
    const bad = msg => C.fail("permission-denied", `덱 검증 실패: ${msg}`);
    if (!deck || typeof deck !== "object" || !Array.isArray(deck.units)) bad("덱 정보가 없습니다.");
    const ids = deck.units;
    // 완성된 덱만 (클라 PlayerDeck.IsValid 와 같은 기준: 자유 슬롯을 전부 채워야 함)
    if (ids.length !== cfg.match.deckMaxUnits) bad(`유닛 수가 올바르지 않습니다 (${ids.length}/${cfg.match.deckMaxUnits}).`);
    if (new Set(ids).size !== ids.length) bad("같은 유닛을 두 번 넣었습니다.");

    const owned = user.ownedUnits || [];
    const byId = new Map(owned.map(o => [o.instanceId, o]));
    const units = ids.map(id => {
        const inst = typeof id === "string" && byId.get(id);
        if (!inst) bad("보유하지 않은 유닛이 있습니다.");
        const def = C.getUnit(inst.unitName);
        if (!def || def.isKing || def.isPawn) bad(`덱에 넣을 수 없는 유닛입니다 (${inst.unitName}).`);
        return { unitName: def.unitName, enhanceLevel: inst.enhanceLevel | 0 };   // def = 새 이름 (옛 이름 저장분도 같은 서명)
    });

    const king = C.getUnit(deck.king), pawn = C.getUnit(deck.pawn);
    if (!king || !king.isKing) bad("킹이 올바르지 않습니다.");
    if (!pawn || !pawn.isPawn) bad("폰이 올바르지 않습니다.");
    const kingLv = bestLevel(owned, deck.king), pawnLv = bestLevel(owned, deck.pawn);
    if ((deck.kingEnhance | 0) !== kingLv || (deck.pawnEnhance | 0) !== pawnLv) bad("킹·폰 강화 레벨이 올바르지 않습니다.");

    return deckSig(units, deck.king, kingLv, deck.pawn, pawnLv);
}

/** 상대가 대전에서 실제로 쓴 덱(Photon으로 받은 것) → 서명. opponentDeck: { units:[{unitName,enhanceLevel}], king, pawn, kingEnhance, pawnEnhance } */
function seenDeckSig(d) {
    if (!d || typeof d !== "object" || !Array.isArray(d.units)) return null;
    const units = d.units.slice(0, 20).map(u => ({ unitName: C.canonicalName(String(u && u.unitName)), enhanceLevel: u && u.enhanceLevel }));
    return deckSig(units, String(d.king), d.kingEnhance, String(d.pawn), d.pawnEnhance);
}

// ─── ① 경기 등록 ───────────────────────────────────────────────
/** data: { matchId, opponentUid, ranked, deck } — deck 은 verifyDeck 참고 */
const registerMatch = onCall(async req => {
    const uid = C.requireAuth(req);
    const d = req.data || {};
    const { matchId, opponentUid } = d;
    const ranked = !!d.ranked;
    if (!validId(matchId) || !validId(opponentUid)) C.fail("invalid-argument", "경기 정보가 올바르지 않습니다.");
    if (opponentUid === uid) C.fail("invalid-argument", "자기 자신과는 경기할 수 없습니다.");
    const cfg = await getConfig();

    return admin.firestore().runTransaction(async tx => {
        const ref  = matchRef(matchId);
        const snap = await tx.get(ref);
        const uSnap = await tx.get(admin.firestore().collection("users").doc(uid));
        if (!uSnap.exists) C.fail("failed-precondition", "플레이어 데이터가 초기화되지 않았습니다.");
        const now  = Timestamp.now();
        // 재호출이면 덱 검사 없이 기존 상태 반환
        if (snap.exists && snap.data().players && snap.data().players[uid]) return { status: snap.data().status };
        const me   = { opponent: opponentUid, ranked, at: now, deckSig: verifyDeck(uSnap.data(), d.deck, cfg) };

        if (!snap.exists) {
            const doc = { status: "pending", ranked, uids: [uid], players: { [uid]: me }, reports: {}, createdAt: now };
            if (isCloneTest(opponentUid)) {
                doc.players[opponentUid] = { opponent: uid, ranked, at: now, clone: true };
                doc.uids.push(opponentUid);
                doc.status = "active";
                doc.startedAt = now;
            }
            tx.set(ref, doc);
            return { status: doc.status };
        }

        const m = snap.data();
        if (m.status !== "pending" || m.uids.length !== 1) C.fail("failed-precondition", "이미 시작했거나 끝난 경기입니다.");

        const otherUid = m.uids[0];
        const other = m.players[otherUid];
        if (other.opponent !== uid || opponentUid !== otherUid || !!other.ranked !== ranked)
            C.fail("permission-denied", "상대 정보가 일치하지 않습니다.");

        tx.update(ref, {
            players: { ...m.players, [uid]: me },
            uids: [otherUid, uid],
            status: "active",
            startedAt: now,
        });
        return { status: "active" };
    });
});

// ─── ② 결과 보고 ───────────────────────────────────────────────
/** data: { matchId, winnerUid, endReason: king|forfeit|disconnect, events: [...], opponentDeck: 대전에서 받은 상대 덱 } */
const reportMatch = onCall(async req => {
    const uid = C.requireAuth(req);
    const d = req.data || {};
    const { matchId, winnerUid } = d;
    if (!validId(matchId) || !validId(winnerUid)) C.fail("invalid-argument", "경기 결과 정보가 올바르지 않습니다.");
    const endReason = END_REASONS.includes(d.endReason) ? d.endReason : "king";
    const events = Array.isArray(d.events) ? d.events.slice(0, MAX_EVENTS) : [];
    const cfg = await getConfig();

    return admin.firestore().runTransaction(async tx => {
        const ref  = matchRef(matchId);
        const snap = await tx.get(ref);
        if (!snap.exists) C.fail("not-found", "등록되지 않은 경기입니다.");
        const match = snap.data();
        if (!match.players || !match.players[uid]) C.fail("permission-denied", "이 경기의 참가자가 아닙니다.");
        if (!match.uids.includes(winnerUid)) C.fail("invalid-argument", "승자 정보가 올바르지 않습니다.");

        const reports = { ...(match.reports || {}) };
        if (reports[uid] && !reports[uid].clone) return { status: match.status, duplicate: true };

        const now = Timestamp.now();
        const otherUid = match.uids.find(u => u !== uid);
        // 내가 본 상대 덱 vs 상대가 등록한 덱 (클론 상대·덱 미전송은 판정 안 함)
        const otherSig = otherUid && match.players[otherUid] && match.players[otherUid].deckSig;
        const seenSig  = seenDeckSig(d.opponentDeck);
        const opponentDeck = !otherSig || !seenSig ? "unknown" : (otherSig === seenSig ? "ok" : "mismatch");
        reports[uid] = { winner: winnerUid, endReason, events, opponentDeck, at: now };
        if (otherUid && isCloneTest(otherUid))
            reports[otherUid] = { winner: winnerUid, endReason, events: [], at: now, clone: true };

        const update = { reports };
        if (!match.firstReportAt) update.firstReportAt = now;

        const bothIn = match.status === "active" && match.uids.every(u => reports[u]);
        const lateConflict = match.status === "resolved" && match.singleReport && winnerUid !== match.winner;

        if (bothIn || lateConflict) {
            const players = await readUsers(tx, match.uids);
            const writes = [];
            const sink = { set: (r, data, o) => writes.push([r, data, o]) };
            if (bothIn) {
                Object.assign(update, decide(players, reports, match, cfg, sink));
            } else {
                prep(players, cfg, sink);
                revert(players, match.result || {});
                Object.assign(update, { status: "disputed", reason: "late_report_conflict", revertedAt: now });
            }
            flush(tx, players, writes);
        }

        tx.update(ref, update);
        const status = update.status || match.status;
        if (update.status) console.log(`[${matchId}] ${status}${update.reason ? " (" + update.reason + ")" : ""}`, JSON.stringify(update.result || {}));
        return { status, result: update.result ? update.result[uid] : null };
    });
});

// ─── ③ 예약 정리 ───────────────────────────────────────────────

/** 한쪽 보고만 남은 경기 하나를 그 보고로 정산 */
async function resolveSingle(id, cfg, now) {
    return admin.firestore().runTransaction(async tx => {
        const ref  = matchRef(id);
        const snap = await tx.get(ref);
        if (!snap.exists) return null;
        const match = snap.data();
        const reps = match.reports || {};
        const reporters = match.uids.filter(u => reps[u]);
        if (match.status !== "active" || reporters.length !== 1) return null;
        if (now - match.firstReportAt.toMillis() < cfg.match.singleReportWaitMinutes * 60000) return null;

        const rep = reps[reporters[0]];
        const problem = reportProblem(rep, cfg.match);
        if (problem) {
            tx.update(ref, { status: "void", reason: problem, resolvedAt: Timestamp.now() });
            return "void";
        }
        const players = await readUsers(tx, match.uids);
        const writes = [];
        const sink = { set: (r, data, o) => writes.push([r, data, o]) };
        prep(players, cfg, sink);
        const result = settle(players, rep.winner, match.ranked, cfg, sink);
        flush(tx, players, writes);
        tx.update(ref, { status: "resolved", singleReport: true, winner: rep.winner, result, resolvedAt: Timestamp.now() });
        return "resolved";
    });
}

/** now: 테스트용으로 시간을 넘길 수 있음 */
async function runMatchResolver(now = Date.now()) {
    const cfg = await getConfig();
    const m = cfg.match;
    const col = admin.firestore().collection("matches");
    const out = { resolved: 0, void: 0, abandoned: 0 };
    const abandonMs = m.abandonHours * 3600000;

    const active = await col.where("status", "==", "active").limit(300).get();
    for (const doc of active.docs) {
        const mm = doc.data();
        const n = mm.uids.filter(u => (mm.reports || {})[u]).length;
        if (n === 1) {
            const r = await resolveSingle(doc.id, cfg, now);
            if (r) out[r]++;
        } else if (n === 0 && mm.startedAt && now - mm.startedAt.toMillis() >= abandonMs) {
            await doc.ref.update({ status: "abandoned", resolvedAt: Timestamp.now() });
            out.abandoned++;
        }
    }
    const pending = await col.where("status", "==", "pending").limit(300).get();
    for (const doc of pending.docs) {
        const mm = doc.data();
        if (mm.createdAt && now - mm.createdAt.toMillis() >= abandonMs) {
            await doc.ref.update({ status: "abandoned", resolvedAt: Timestamp.now() });
            out.abandoned++;
        }
    }
    return out;
}

const resolveMatches = onSchedule(
    { schedule: "every 10 minutes", timeZone: "Asia/Seoul", timeoutSeconds: 300 },
    async () => { console.log("[resolveMatches]", JSON.stringify(await runMatchResolver())); });

module.exports = { registerMatch, reportMatch, resolveMatches, runMatchResolver, recordGame, applyRank };
