/**
 * 에뮬레이터 스모크 테스트 — 서버 함수 전체 흐름 확인용.
 *   1) firebase emulators:start --only functions,firestore
 *   2) cd functions && node scripts/smoke-test.js
 * 실제 서버에는 접속하지 않음 (127.0.0.1 에뮬레이터 전용).
 */
process.env.FIRESTORE_EMULATOR_HOST = "127.0.0.1:8080";
const admin = require("firebase-admin");
const { FieldValue, Timestamp } = require("firebase-admin/firestore");
admin.initializeApp({ projectId: "royalpiece-1e5b7" });
const db = admin.firestore();

const BASE = "http://127.0.0.1:5001/royalpiece-1e5b7/asia-northeast3";
const FS   = "http://127.0.0.1:8080/v1/projects/royalpiece-1e5b7/databases/(default)/documents";

// 에뮬레이터는 서명 검증을 하지 않으므로 서명 없는 토큰으로 uid 지정
function token(uid) {
    const b = o => Buffer.from(JSON.stringify(o)).toString("base64url");
    const now = Math.floor(Date.now() / 1000);
    return `${b({ alg: "none", typ: "JWT" })}.${b({
        iss: "https://securetoken.google.com/royalpiece-1e5b7", aud: "royalpiece-1e5b7",
        sub: uid, user_id: uid, iat: now, exp: now + 3600, auth_time: now, firebase: { sign_in_provider: "anonymous" },
    })}.`;
}

async function call(uid, name, data = {}) {
    const res = await fetch(`${BASE}/${name}`, {
        method: "POST",
        headers: { "Content-Type": "application/json", Authorization: `Bearer ${token(uid)}` },
        body: JSON.stringify({ data }),
    });
    const j = await res.json();
    if (j.error) { const e = new Error(`${name}: ${j.error.status} ${j.error.message}`); e.status = j.error.status; throw e; }
    return j.result;
}

let pass = 0, failN = 0;
function ok(cond, msg) { if (cond) { pass++; console.log("  ✔", msg); } else { failN++; console.log("  ✘", msg); } }
async function expectFail(p, status, msg) {
    try { await p; ok(false, `${msg} (실패해야 함)`); }
    catch (e) { ok(!status || e.status === status, `${msg} → ${e.status}`); }
}
const user = async uid => (await db.doc(`users/${uid}`).get()).data();
const sleep = ms => new Promise(r => setTimeout(r, ms));

// 유저의 실제 보유 유닛으로 덱 구성 (클라 MainmenuManager 와 같은 형태). _seen = 상대 화면에 보이는 덱
const SPECIAL = new Set(require("../data/units.json").filter(x => x.isKing || x.isPawn).map(x => x.unitName));
async function deckOf(uid, n = 7) {
    const units = (await user(uid)).ownedUnits.filter(o => !SPECIAL.has(o.unitName)).slice(0, n);
    return { units: units.map(o => o.instanceId), king: "King", pawn: "Pawn", kingEnhance: 0, pawnEnhance: 0,
             _seen: units.map(o => ({ unitName: o.unitName, enhanceLevel: o.enhanceLevel || 0 })) };
}
const seen = d => ({ units: d._seen, king: d.king, pawn: d.pawn, kingEnhance: d.kingEnhance, pawnEnhance: d.pawnEnhance });

(async () => {
    const A = "smoke-a-" + Date.now(), B = "smoke-b-" + Date.now();

    console.log("[초기화]");
    const ia = await call(A, "initPlayer");
    ok(ia.created && ia.currency === 5000 && ia.gems === 3000, `신규 유저 5000골드/3000젬 (${ia.currency}/${ia.gems})`);
    ok((await user(A)).ownedUnits.length === 7, "시작 유닛 7개");
    const ia2 = await call(A, "initPlayer");
    ok(!ia2.created && ia2.gems === 3000, "재호출해도 중복 지급 없음");
    await call(B, "initPlayer");

    console.log("[설정]");
    const cfg = await call(A, "getEconomyConfig");
    ok(cfg.rank.win === 45 && cfg.match.goldWin === 80 && !cfg.iap, "설정 조회 (iap 비공개)");

    console.log("[뽑기]");
    const g10 = await call(A, "gachaPull", { count: 10 });
    ok(g10.results.length === 10 && g10.gems === 2100, `10연차 → 젬 ${g10.gems}`);
    ok(["Rare", "Epic", "Legendary"].includes(g10.results[9].rarity), `10번째 Rare 이상 (${g10.results[9].rarity})`);
    ok((await user(A)).ownedUnits.length === 17, "유닛 17개");
    await call(A, "devGrant", { gems: -2100 + 50 });
    await expectFail(call(A, "gachaPull", { count: 1 }), "FAILED_PRECONDITION", "젬 부족 시 거부");

    console.log("[확률 정보]");
    const info = await call(A, "gachaInfo");
    const bn = info.banners && info.banners[0];
    ok(bn && bn.bannerId === "standard" && bn.poolVersion && bn.updatedAt, `배너 standard · ${bn && bn.poolVersion} · ${bn && bn.updatedAt}`);
    const pool = require("../data/units.json").filter(x => !x.isKing && !x.isPawn);
    ok(bn.units.length === pool.length, `대상 기물 ${bn.units.length}종 = 뽑기 풀 ${pool.length}종`);
    const sumAll = bn.units.reduce((s, x) => s + x.percent, 0);
    ok(Math.abs(sumAll - 100) < 1e-6, `전체 합 100% (${sumAll.toFixed(6)})`);
    const byR = r => bn.units.filter(x => x.rarity === r).reduce((s, x) => s + x.percent, 0);
    ok(["Common", "Rare", "Epic", "Legendary"].every(r => Math.abs(byR(r) - bn.rates[r]) < 1e-6), "등급별 합 = 등급 확률");
    const t = bn.tenthSlotRates;
    ok(t && t.Legendary + t.Epic + t.Rare === 100 && !("Common" in t), `10번째 칸 전설${t.Legendary}/에픽${t.Epic}/레어${t.Rare}`);
    const q = bn.units.filter(x => x.isQueen);
    ok(q.length > 0 && q.every(x => bn.units.some(y => y.rarity === x.rarity && !y.isQueen && y.percent > x.percent)), `퀸 ${q.length}종 확률이 같은 등급 일반 기물보다 낮음`);
    await expectFail(fetch(`${BASE}/gachaInfo`, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ data: {} }) })
        .then(r => r.json()).then(j => { if (j.error) { const e = new Error(j.error.message); e.status = j.error.status; throw e; } }), "UNAUTHENTICATED", "로그인 없이 호출 거부");

    console.log("[천장]");
    await call(A, "devGrant", { gems: 100 * 100 });
    let legendAt = null;
    for (let i = 1; i <= 100; i++) {
        const r = await call(A, "gachaPull", { count: 1 });
        if (r.results[0].rarity === "Legendary") { legendAt = i; break; }
    }
    ok(legendAt !== null && legendAt <= 100, `100회 안에 Legendary (${legendAt}회째)`);

    console.log("[강화]");
    await call(A, "devGrant", { units: ["첸", "첸", "첸"] });
    let u = await user(A);
    const chens = u.ownedUnits.filter(x => x.unitName === "첸");
    const target = chens[0];
    const mats = chens.slice(1, 4).map(x => x.instanceId);
    const goldBefore = u.currency;
    await expectFail(call(A, "enhanceUnit", { targetId: target.instanceId, materialIds: mats.slice(0, 2) }), "INVALID_ARGUMENT", "재료 개수 부족 거부");
    await expectFail(call(A, "enhanceUnit", { targetId: target.instanceId, materialIds: [mats[0], mats[1], target.instanceId] }), "INVALID_ARGUMENT", "대상을 재료로 거부");
    const other = u.ownedUnits.find(x => x.unitName !== "첸");
    await expectFail(call(A, "enhanceUnit", { targetId: target.instanceId, materialIds: [mats[0], mats[1], other.instanceId] }), "INVALID_ARGUMENT", "다른 유닛 재료 거부");
    const en = await call(A, "enhanceUnit", { targetId: target.instanceId, materialIds: mats });
    ok(en.target.enhanceLevel === 1 && en.cost === 30 && en.currency === goldBefore - 30, `+1 강화, 비용 30 (골드 ${en.currency})`);
    await expectFail(call(A, "enhanceUnit", { targetId: target.instanceId, materialIds: mats }), "NOT_FOUND", "쓴 재료 재사용 거부");

    console.log("[교환]");
    await call(A, "devGrant", { units: ["팔란", "록", "슈텐", "라프", "라크"] });
    u = await user(A);
    const commons = ["팔란", "록", "슈텐", "라프", "라크"].map(n => u.ownedUnits.filter(x => x.unitName === n).pop().instanceId);
    const ex = await call(A, "exchangeUnit", { targetUnitName: "카브", materialIds: commons });
    ok(ex.added.unitName === "카브" && ex.cost === 100, "Common 5개 + 100골드 → 카브");
    await call(A, "devGrant", { units: ["레나", "모노"] });
    u = await user(A);
    const mixed = [u.ownedUnits.find(x => x.unitName === "레나").instanceId, u.ownedUnits.find(x => x.unitName === "모노").instanceId];
    await expectFail(call(A, "exchangeUnit", { targetUnitName: "첸", materialIds: [...mixed, ...mixed.slice(0, 1)] }), "INVALID_ARGUMENT", "중복 재료 거부");

    console.log("[판매]");
    const sellGold = (await user(A)).currency;
    const sell = await call(A, "sellUnits", { instanceIds: [ex.added.instanceId] });
    ok(sell.gold === 50 && sell.currency === sellGold + 50, "Common 판매 +50");

    console.log("[출석]");
    const at = await call(A, "claimAttendance");
    ok(at.granted.gems === 40 && at.granted.currency === 100 && at.totalDays === 1, "출석 40젬 + 100골드");
    await expectFail(call(A, "claimAttendance"), "ALREADY_EXISTS", "하루 두 번 거부");

    console.log("[대전 결과 / 랭크 / 미션]");
    const startA = await user(A), startB = await user(B);
    const events = Array.from({ length: 6 }, (_, i) => ({ eventType: "move", turn: i }));
    const mdoc = id => db.doc(`matches/${id}`).get().then(s => s.data());
    // 정상 경기: 양쪽 등록 → 양쪽 보고(일치)
    async function playMatch(id, winner, opts = {}) {
        const dA = await deckOf(A), dB = await deckOf(B);
        await call(A, "registerMatch", { matchId: id, opponentUid: B, ranked: true, deck: dA });
        await call(B, "registerMatch", { matchId: id, opponentUid: A, ranked: true, deck: dB });
        await call(A, "reportMatch", { matchId: id, winnerUid: winner, endReason: "king", events, opponentDeck: opts.aSees || seen(dB) });
        return call(B, "reportMatch", { matchId: id, winnerUid: opts.bSays || winner, endReason: "king", events, opponentDeck: seen(dA) });
    }
    for (let i = 0; i < 3; i++) {
        const r = await playMatch(`smoke-match-${Date.now()}-${i}`, A);
        ok(r.status === "resolved", `경기 ${i + 1} 양쪽 보고 일치 → 정산 (${JSON.stringify(r.result)})`);
    }
    const a3 = await user(A), b3 = await user(B);
    ok(a3.rankPoints === startA.rankPoints + 45 + 50 + 55, `A 3연승 → +45/+50/+55 = ${a3.rankPoints}`);
    ok(a3.rankStreak === 3, "A 연승 3");
    ok(b3.rankPoints === 0, `B 0점 바닥 유지 (${b3.rankPoints})`);
    ok(a3.currency === startA.currency + 240 && b3.currency === startB.currency + 90, "골드 승 80×3 / 패 30×3");
    ok(a3.daily.games === 3 && a3.daily.wins === 3 && a3.daily.completed && a3.weekly.completeDays === 1, "일일 미션 진행 + 일일 완료일");
    ok(a3.stats.rankedGames === 3 && a3.stats.rankedGamesWon === 3 && b3.stats.rankedGames === 3 && b3.stats.rankedGamesWon === 0, `랭크 승률 집계 A 3/3 · B 0/3 (${a3.stats.rankedGamesWon}/${a3.stats.rankedGames} · ${b3.stats.rankedGamesWon}/${b3.stats.rankedGames})`);

    console.log("[대전 검증 — 조작 차단]");
    const V = "smoke-v-" + Date.now();
    await call(V, "initPlayer");
    const v0 = await user(V);
    // 1) 피해자가 등록하지 않은 가짜 경기: 등록은 pending 에 머묾 → 보고해도 정산 없음
    const fake = `smoke-fake-${Date.now()}`;
    const fr = await call(A, "registerMatch", { matchId: fake, opponentUid: V, ranked: true, deck: await deckOf(A) });
    ok(fr.status === "pending", "상대 미등록 경기는 pending");
    const frr = await call(A, "reportMatch", { matchId: fake, winnerUid: A, endReason: "king", events });
    ok(frr.status === "pending" && !frr.result, "pending 경기 보고는 정산 안 됨");
    await call(A, "devGrant", { runMatchResolver: true, advanceMinutes: 60 });
    ok((await mdoc(fake)).status === "pending" && (await user(V)).rankPoints === v0.rankPoints, "시간이 지나도 가짜 경기로 피해자 점수 변화 없음");
    // 2) 등록 안 된 경기 보고 / 참가자 아닌 사람의 보고·등록
    await expectFail(call(A, "reportMatch", { matchId: `nope-${Date.now()}`, winnerUid: A, events }), "NOT_FOUND", "등록 안 된 경기 보고 거부");
    await expectFail(call(V, "reportMatch", { matchId: fake, winnerUid: V, events }), "PERMISSION_DENIED", "참가자 아닌 사람의 보고 거부");
    await expectFail(call(B, "registerMatch", { matchId: fake, opponentUid: A, ranked: true, deck: await deckOf(B) }), "PERMISSION_DENIED", "엉뚱한 사람이 남의 경기에 등록 거부");
    await expectFail(call(A, "registerMatch", { matchId: "x", opponentUid: A, deck: await deckOf(A) }), "INVALID_ARGUMENT", "자기 자신과 경기 등록 거부");
    // 3) 랭크 여부 불일치
    const rk = `smoke-rk-${Date.now()}`;
    await call(A, "registerMatch", { matchId: rk, opponentUid: B, ranked: true, deck: await deckOf(A) });
    await expectFail(call(B, "registerMatch", { matchId: rk, opponentUid: A, ranked: false, deck: await deckOf(B) }), "PERMISSION_DENIED", "랭크 여부 불일치 거부");
    // 4) 양쪽 보고 불일치 → 무효 + 분쟁 기록
    const beforeD = await user(A);
    const dr = await playMatch(`smoke-dispute-${Date.now()}`, A, { bSays: B });
    const afterD = await user(A);
    ok(dr.status === "disputed" && afterD.rankPoints === beforeD.rankPoints && afterD.currency === beforeD.currency, "보고 불일치 → 무효 (점수·골드 변화 없음)");
    ok((afterD.stats.disputes || 0) === (beforeD.stats.disputes || 0) + 1, "분쟁 기록 +1");
    // 5) 같은 보고 두 번 → 중복 무시
    const dupId = `smoke-dup-${Date.now()}`;
    await playMatch(dupId, A);
    const dup = await call(A, "reportMatch", { matchId: dupId, winnerUid: A, endReason: "king", events });
    ok(dup.duplicate === true, "같은 경기 재보고 무시");
    // 6) 킹 처치인데 이동이 거의 없음 → 무효
    const shortId = `smoke-short-${Date.now()}`;
    await call(A, "registerMatch", { matchId: shortId, opponentUid: B, ranked: true, deck: await deckOf(A) });
    await call(B, "registerMatch", { matchId: shortId, opponentUid: A, ranked: true, deck: await deckOf(B) });
    await call(A, "reportMatch", { matchId: shortId, winnerUid: A, endReason: "king", events: [] });
    const sr = await call(B, "reportMatch", { matchId: shortId, winnerUid: A, endReason: "king", events: [] });
    ok(sr.status === "void", "이동 없는 킹 처치 보고 → 무효");

    console.log("[덱 검증]");
    const dk = () => `smoke-deck-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`;
    const good = await deckOf(A);
    const vInst = (await user(V)).ownedUnits[0].instanceId;
    await expectFail(call(A, "registerMatch", { matchId: dk(), opponentUid: B, ranked: true }), "PERMISSION_DENIED", "덱 없이 등록 거부");
    await expectFail(call(A, "registerMatch", { matchId: dk(), opponentUid: B, ranked: true, deck: { ...good, units: [...good.units.slice(1), "no-such-instance"] } }), "PERMISSION_DENIED", "없는 유닛 거부");
    await expectFail(call(A, "registerMatch", { matchId: dk(), opponentUid: B, ranked: true, deck: { ...good, units: [...good.units.slice(1), vInst] } }), "PERMISSION_DENIED", "남의 유닛 거부");
    await expectFail(call(A, "registerMatch", { matchId: dk(), opponentUid: B, ranked: true, deck: { ...good, units: [good.units[0], good.units[0]] } }), "PERMISSION_DENIED", "같은 유닛 두 번 거부");
    await expectFail(call(A, "registerMatch", { matchId: dk(), opponentUid: B, ranked: true, deck: await deckOf(A, 8) }), "PERMISSION_DENIED", "8개 덱 거부");
    await expectFail(call(A, "registerMatch", { matchId: dk(), opponentUid: B, ranked: true, deck: await deckOf(A, 6) }), "PERMISSION_DENIED", "미완성(6개) 덱 거부");
    await expectFail(call(A, "registerMatch", { matchId: dk(), opponentUid: B, ranked: true, deck: { ...good, kingEnhance: 5 } }), "PERMISSION_DENIED", "킹 강화 레벨 조작 거부");
    await expectFail(call(A, "registerMatch", { matchId: dk(), opponentUid: B, ranked: true, deck: { ...good, pawn: "King" } }), "PERMISSION_DENIED", "폰 자리에 킹 거부");
    ok((await call(A, "registerMatch", { matchId: dk(), opponentUid: B, ranked: true, deck: good })).status === "pending", "보유 유닛 덱은 등록 통과");
    // A가 대전에서 본 B의 덱이 B가 등록한 덱과 다름 → 무효
    const beforeM = await user(A);
    const fakeSeen = { ...seen(await deckOf(B)) };
    fakeSeen.units = fakeSeen.units.map((u, i) => i === 0 ? { ...u, enhanceLevel: 9 } : u);
    const mm = await playMatch(`smoke-deckmis-${Date.now()}`, B, { aSees: fakeSeen });
    const afterM = await user(A);
    ok(mm.status === "void" && afterM.rankPoints === beforeM.rankPoints, "대전에서 본 상대 덱이 등록된 덱과 다름 → 무효");
    ok((afterM.stats.disputes || 0) === (beforeM.stats.disputes || 0) + 1, "덱 불일치 분쟁 기록 +1");

    console.log("[대전 — 한쪽만 보고 (상대 강제 종료)]");
    const sA = await user(A), sB = await user(B);
    const single = `smoke-single-${Date.now()}`;
    await call(A, "registerMatch", { matchId: single, opponentUid: B, ranked: true, deck: await deckOf(A) });
    await call(B, "registerMatch", { matchId: single, opponentUid: A, ranked: true, deck: await deckOf(B) });
    const s1 = await call(A, "reportMatch", { matchId: single, winnerUid: A, endReason: "disconnect", events: [] });
    ok(s1.status === "active", "한쪽 보고 직후엔 대기");
    await call(A, "devGrant", { runMatchResolver: true });
    ok((await mdoc(single)).status === "active", "대기 시간 전에는 정산 안 함");
    await call(A, "devGrant", { runMatchResolver: true, advanceMinutes: 11 });
    const sd = await mdoc(single);
    ok(sd.status === "resolved" && sd.singleReport === true, "10분 뒤 한쪽 보고로 정산");
    ok((await user(A)).currency === sA.currency + 80, "보고한 쪽 승리 +80골드");
    // 늦게 온 반대 보고 → 되돌림 + 분쟁
    const late = await call(B, "reportMatch", { matchId: single, winnerUid: B, endReason: "king", events });
    const lA = await user(A), lB = await user(B);
    ok(late.status === "disputed", "늦게 온 반대 보고 → 분쟁");
    ok(lA.currency === sA.currency && lA.rankPoints === sA.rankPoints, `정산 되돌림: A 골드·점수 원래대로 (${lA.rankPoints})`);
    ok(lB.currency === sB.currency && lB.rankPoints === sB.rankPoints, "정산 되돌림: B 골드·점수 원래대로");

    console.log("[대전 — ParrelSync 클론 상대 (에뮬레이터 전용)]");
    const cl = `smoke-clone-${Date.now()}`;
    const cr = await call(A, "registerMatch", { matchId: cl, opponentUid: "clone-test-uid-player1", ranked: false, deck: await deckOf(A) });
    ok(cr.status === "active", "클론 상대는 등록 즉시 성립");
    const crr = await call(A, "reportMatch", { matchId: cl, winnerUid: A, endReason: "forfeit", events: [] });
    ok(crr.status === "resolved" && crr.result && crr.result.gold === 80, "클론 상대 보고 즉시 정산");

    const m1 = await call(A, "claimMission", { period: "daily", id: "win3" });
    ok(m1.granted.currency === 150, "3승 미션 150골드");
    await expectFail(call(A, "claimMission", { period: "daily", id: "win3" }), "ALREADY_EXISTS", "미션 중복 수령 거부");
    await expectFail(call(B, "claimMission", { period: "daily", id: "win1" }), "FAILED_PRECONDITION", "미달성 미션 거부");

    console.log("[승급 우편 / 우편함]");
    await call(A, "devGrant", { rankPoints: 290 });
    await playMatch(`smoke-promo-${Date.now()}`, A);
    const mails = await db.collection(`users/${A}/mail`).get();
    ok(mails.docs.some(d => d.data().source === "promotion:C"), "첫 C 달성 우편 (200젬)");
    ok((await user(A)).mailPending === 1, "안 받은 우편 수 표시 (mailPending 1)");
    const gemsBefore = (await user(A)).gems;
    const cm = await call(A, "claimMail");
    ok(cm.granted.gems === 200 && cm.gems === gemsBefore + 200, "우편 전체 수령 +200젬");
    ok((await user(A)).mailPending === 0, "수령 후 mailPending 0");

    console.log("[AI 보고 / 업적]");
    for (let i = 0; i < 10; i++) await call(A, "reportAiGame", { won: true });
    const ach = await call(A, "claimAchievement", { id: "ai_win_10" });
    ok(ach.granted.gems === 100, "AI 10승 업적 100젬");

    console.log("[결제 — 에뮬레이터는 검증 없이 지급]");
    const pg = await call(A, "purchaseGrant", { productId: "gem_small" });
    ok(pg.granted.gems === 1000, "gem_small 1000젬");

    console.log("[시즌 종료]");
    await call(A, "devGrant", { rankPoints: 1250 });   // S
    const beforeSeason = await user(A);
    await call(A, "devGrant", { runSeasonReset: true });
    const afterSeason = await user(A);
    ok(afterSeason.rankPoints === 900 && afterSeason.rankStreak === 0, `S → A3 (900), 연승 초기화 (${afterSeason.rankPoints})`);
    const seasonMail = (await db.collection(`users/${A}/mail`).where("claimed", "==", false).get()).docs.map(d => d.data());
    ok(seasonMail.some(m => m.gems === 3000), "S 주간 보상 3000젬 우편");
    ok(afterSeason.mailPending === 1, "시즌 보상 우편도 mailPending 반영");
    ok(afterSeason.rankSeason > beforeSeason.rankSeason, "시즌 키 갱신");

    console.log("[계정 삭제]");
    const D = "smoke-del-" + Date.now();
    await call(D, "initPlayer");
    await db.collection(`users/${D}/mail`).add({ title: "t", gems: 1, claimed: false });
    await expectFail(call(D, "deleteAccount"), "INVALID_ARGUMENT", "확인 값 없이 삭제 거부");
    ok(!!(await user(D)), "거부 후 문서 그대로");
    const del = await call(D, "deleteAccount", { confirm: true });
    ok(del.deleted && !(await db.doc(`users/${D}`).get()).exists, "삭제 → 유저 문서 없음");
    ok((await db.collection(`users/${D}/mail`).get()).empty, "우편(하위 문서)도 삭제");
    ok(!!(await user(A)), "다른 유저 문서는 그대로");
    const again = await call(D, "initPlayer");
    ok(again.created && again.gems === 3000, "같은 uid로 다시 들어오면 새 계정으로 시작");

    console.log("[보안 규칙 — 클라이언트 직접 쓰기]");
    const rest = async (uid, method, path, body) => (await fetch(`${FS}/${path}`, {
        method, headers: { "Content-Type": "application/json", Authorization: `Bearer ${token(uid)}` },
        body: body ? JSON.stringify(body) : undefined })).status;
    ok(await rest(A, "PATCH", `users/${A}?updateMask.fieldPaths=gems`, { fields: { gems: { integerValue: "999999" } } }) === 403, "젬 직접 수정 차단");
    ok(await rest(A, "PATCH", `users/${A}?updateMask.fieldPaths=ownedUnits`, { fields: { ownedUnits: { arrayValue: {} } } }) === 403, "유닛 직접 수정 차단");
    ok(await rest(A, "PATCH", `users/${A}?updateMask.fieldPaths=email`, { fields: { email: { stringValue: "x@y.z" } } }) === 200, "email은 허용");
    ok(await rest(A, "GET", `users/${B}`) === 403, "남의 문서 읽기 차단");
    ok(await rest(A, "POST", `gameLogs?documentId=fake-${Date.now()}`, { fields: {
        player0uid: { stringValue: A }, player1uid: { stringValue: B }, submittedBy: { stringValue: A } } }) === 403, "대전 로그 직접 제출 차단");
    ok(await rest(A, "POST", `matches?documentId=fake-${Date.now()}`, { fields: { status: { stringValue: "resolved" } } }) === 403, "경기 문서 직접 쓰기 차단");
    ok(await rest(A, "GET", `matches/${single}`) === 403, "경기 문서 직접 읽기 차단");

    console.log(`\n결과: ${pass} 통과 / ${failN} 실패`);
    process.exit(failN ? 1 : 0);
})().catch(e => { console.error(e); process.exit(1); });
