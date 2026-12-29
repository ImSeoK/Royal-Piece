/** 유저 문서 트랜잭션 헬퍼 — 읽기 → 시즌/날짜 갱신 → 수정 → 서버 필드만 저장 */
const admin = require("firebase-admin");
const { getConfig } = require("./config");
const { applySeason } = require("./season");
const C = require("./common");

const SERVER_FIELDS = Object.keys(C.defaultServerFields({ daily: { resetHourKST: 5 } }));

function userRef(uid) { return admin.firestore().collection("users").doc(uid); }

/**
 * uid 유저를 트랜잭션으로 수정. fn(user, ctx) 안에서 user 객체를 고치고 반환값을 돌려줌.
 * ctx = { tx, cfg, uid, sink }. 유저 문서가 없으면 failed-precondition (initPlayer 먼저 호출해야 함).
 * Firestore 트랜잭션은 "읽기 → 쓰기" 순서여야 하므로, 시즌 우편 등 부가 쓰기는 sink에 모았다가 마지막에 기록.
 * fn 안에서 추가 문서를 읽어도 됨 (아직 쓰기 전). fn 안의 쓰기도 sink.set 사용 권장.
 */
async function withUser(uid, fn) {
    const cfg = await getConfig();
    return admin.firestore().runTransaction(async tx => {
        const ref  = userRef(uid);
        const snap = await tx.get(ref);
        if (!snap.exists || snap.data().currency === undefined)
            C.fail("failed-precondition", "플레이어 데이터가 초기화되지 않았습니다.");
        const user = snap.data();
        const writes = [];
        const sink = { set: (r, data, opt) => writes.push([r, data, opt]) };
        applySeason(sink, uid, user, cfg);
        C.rollPeriods(user, cfg);
        C.renameLegacyUnits(user.ownedUnits);   // 이름 바뀐 기물 → 새 이름 (ownedUnits는 서버 필드라 아래에서 같이 저장)
        const result = await fn(user, { tx, cfg, uid, sink });
        for (const [r, data, opt] of writes) opt ? tx.set(r, data, opt) : tx.set(r, data);
        tx.set(ref, pickServerFields(user), { merge: true });
        return result;
    });
}

function pickServerFields(user) {
    const out = {};
    for (const k of SERVER_FIELDS) if (user[k] !== undefined) out[k] = user[k];
    return out;
}

/** 클라이언트 응답용 요약 (화면 갱신은 실시간 리스너로도 오지만, 즉시 반영용) */
function summary(user) {
    return {
        currency: user.currency, gems: user.gems, rankPoints: user.rankPoints,
        rankStreak: user.rankStreak, pity: user.pity,
    };
}

module.exports = { withUser, userRef, pickServerFields, summary, SERVER_FIELDS };
