/** 재화 행동 — 뽑기 / 강화 / 지정 교환 / 판매. 전부 서버 트랜잭션에서 검증 후 처리 */
const { onCall } = require("firebase-functions/v2/https");
const { withUser, summary } = require("./userTx");
const C = require("./common");
const { getConfig } = require("./config");

// ─── 뽑기 ──────────────────────────────────────────────────────
function rollRarity(rates, guaranteeRare) {
    const r = C.rand01() * 100;
    let acc = rates.Legendary;
    if (r < acc) return "Legendary";
    if (guaranteeRare) {
        // 10번째: Common 확률은 Epic으로 흡수 (기존 클라이언트 규칙 유지)
        acc += rates.Epic + rates.Common;
        return r < acc ? "Epic" : "Rare";
    }
    acc += rates.Epic;   if (r < acc) return "Epic";
    acc += rates.Rare;   if (r < acc) return "Rare";
    return "Common";
}

// 뽑기(pickUnit)와 확률 정보(gachaInfo)가 함께 쓰는 풀·가중치 — 둘이 어긋나지 않도록 여기 한 곳에서만 계산
function rarityPool(rarity) {
    const pool = C.GACHA_POOL.filter(u => u.rarity === rarity);
    return pool.length > 0 ? pool : C.GACHA_POOL.filter(u => u.rarity === "Common");
}

function unitWeight(u, gacha) {
    return Math.max(0, (gacha.weightOverrides || {})[u.unitName] ?? u.gachaWeight);
}

function pickUnit(rarity, gacha) {
    const pool = rarityPool(rarity);
    const w = u => unitWeight(u, gacha);
    const total = pool.reduce((s, u) => s + w(u), 0);
    let r = C.rand01() * total;
    for (const u of pool) { r -= w(u); if (r < 0) return u; }
    return pool[pool.length - 1];
}

const gachaPull = onCall(async req => {
    const uid = C.requireAuth(req);
    // 미리 깨우기: 가챠 씬 진입 시 클라가 보냄 → 인스턴스만 띄우고 DB·젬은 건드리지 않음 (콜드 스타트 체감 제거)
    if (req.data && req.data.warmup === true) return { warm: true };
    const count = req.data && req.data.count === 10 ? 10 : 1;

    return withUser(uid, (user, { cfg }) => {
        const g = cfg.gacha;
        const cost = count === 10 ? g.tenCost : g.singleCost;
        if (user.gems < cost) C.fail("failed-precondition", "로열 젬이 부족합니다.");
        user.gems -= cost;

        const results = [];
        for (let i = 0; i < count; i++) {
            user.pity = (user.pity || 0) + 1;
            let rarity;
            if (user.pity >= g.pityCap) rarity = "Legendary";
            else rarity = rollRarity(g.rates, count === 10 && i === 9 && g.tenPullGuaranteeRare);
            if (rarity === "Legendary") user.pity = 0;

            const unit = pickUnit(rarity, g);
            const inst = C.newInstance(unit.unitName);
            user.ownedUnits.push(inst);
            results.push({ ...inst, rarity: unit.rarity });
        }
        return { results, ...summary(user) };
    });
});

// ─── 확률 정보 (확률형 아이템 표시) ─────────────────────────────
/** 배너 하나의 등급·기물별 확률. percent는 반올림 전 값 — 표시 자릿수는 클라가 정함 */
function computeOdds(g) {
    const units = [];
    for (const rarity of ["Legendary", "Epic", "Rare", "Common"]) {
        const rate = g.rates[rarity] || 0;
        if (rate <= 0) continue;
        const pool = rarityPool(rarity);   // pickUnit과 같은 풀 (등급이 비면 Common으로 대체되는 규칙 포함)
        const total = pool.reduce((s, u) => s + unitWeight(u, g), 0);
        if (total <= 0) continue;
        for (const u of pool) {
            const p = rate * unitWeight(u, g) / total;
            const same = units.find(x => x.unitName === u.unitName);
            if (same) { same.percent += p; continue; }
            units.push({ unitName: u.unitName, rarity: u.rarity, percent: p, isQueen: !!u.isQueen });
        }
    }
    // 10번째 칸: rollRarity의 guaranteeRare 규칙과 같게 (Common 몫이 Epic으로)
    const tenthSlotRates = g.tenPullGuaranteeRare
        ? { Legendary: g.rates.Legendary, Epic: g.rates.Epic + g.rates.Common, Rare: g.rates.Rare }
        : null;
    return {
        bannerId: "standard",
        name: "일반 소환",
        poolVersion: g.poolVersion,
        updatedAt: g.oddsUpdatedAt,
        rates: g.rates,
        pityCap: g.pityCap,
        tenPullGuaranteeRare: !!g.tenPullGuaranteeRare,
        tenthSlotRates,
        units,
    };
}

const gachaInfo = onCall(async req => {
    C.requireAuth(req);
    const cfg = await getConfig();
    return { banners: [computeOdds(cfg.gacha)] };
});

// ─── 보유 유닛 헬퍼 ────────────────────────────────────────────
function takeInstances(user, ids, label) {
    if (!Array.isArray(ids) || ids.length === 0) C.fail("invalid-argument", `${label}가 없습니다.`);
    if (new Set(ids).size !== ids.length) C.fail("invalid-argument", `${label}가 중복되었습니다.`);
    const list = ids.map(id => user.ownedUnits.find(u => u.instanceId === id));
    if (list.some(u => !u)) C.fail("not-found", `보유하지 않은 ${label}가 있습니다.`);
    return list;
}

function removeInstances(user, ids) {
    const set = new Set(ids);
    user.ownedUnits = user.ownedUnits.filter(u => !set.has(u.instanceId));
}

// ─── 강화 ──────────────────────────────────────────────────────
/** 레벨 L → L+1 비용 = goldPerLevel[등급] × (L+1) */
function enhanceCost(rarity, currentLevel, cfg) {
    return cfg.enhance.goldPerLevel[rarity] * (currentLevel + 1);
}

const enhanceUnit = onCall(async req => {
    const uid = C.requireAuth(req);
    const { targetId, materialIds } = req.data || {};

    return withUser(uid, (user, { cfg }) => {
        const [target] = takeInstances(user, [targetId], "강화 대상");
        const def = C.getUnit(target.unitName);
        if (!def) C.fail("failed-precondition", "알 수 없는 유닛입니다.");
        if (target.enhanceLevel >= cfg.enhance.maxLevel) C.fail("failed-precondition", "최대 레벨입니다.");

        const need = cfg.enhance.materials[def.rarity];
        if (!Array.isArray(materialIds) || materialIds.length !== need)
            C.fail("invalid-argument", `재료는 ${need}개가 필요합니다.`);
        if (materialIds.includes(targetId)) C.fail("invalid-argument", "강화 대상은 재료로 쓸 수 없습니다.");
        const mats = takeInstances(user, materialIds, "재료");
        if (mats.some(m => m.unitName !== target.unitName))
            C.fail("invalid-argument", "같은 유닛만 재료로 쓸 수 있습니다.");

        const cost = enhanceCost(def.rarity, target.enhanceLevel, cfg);
        if (user.currency < cost) C.fail("failed-precondition", "골드가 부족합니다.");

        user.currency -= cost;
        removeInstances(user, materialIds);
        target.enhanceLevel += 1;
        return { target, removed: materialIds, cost, ...summary(user) };
    });
});

// ─── 지정 교환 ─────────────────────────────────────────────────
const exchangeUnit = onCall(async req => {
    const uid = C.requireAuth(req);
    const { targetUnitName, materialIds } = req.data || {};

    return withUser(uid, (user, { cfg }) => {
        const def = C.getUnit(targetUnitName);
        if (!def || def.isKing || def.isPawn) C.fail("invalid-argument", "교환할 수 없는 유닛입니다.");

        const need = cfg.exchange.materials[def.rarity];
        if (!Array.isArray(materialIds) || materialIds.length !== need)
            C.fail("invalid-argument", `재료는 ${need}개가 필요합니다.`);
        const mats = takeInstances(user, materialIds, "재료");
        if (mats.some(m => (C.getUnit(m.unitName) || {}).rarity !== def.rarity))
            C.fail("invalid-argument", "같은 등급 유닛만 재료로 쓸 수 있습니다.");

        const cost = cfg.exchange.gold[def.rarity];
        if (user.currency < cost) C.fail("failed-precondition", "골드가 부족합니다.");

        user.currency -= cost;
        removeInstances(user, materialIds);
        const inst = C.newInstance(def.unitName);
        user.ownedUnits.push(inst);
        return { added: inst, removed: materialIds, cost, ...summary(user) };
    });
});

// ─── 판매 ──────────────────────────────────────────────────────
const sellUnits = onCall(async req => {
    const uid = C.requireAuth(req);
    const { instanceIds } = req.data || {};

    return withUser(uid, (user, { cfg }) => {
        const list = takeInstances(user, instanceIds, "판매 유닛");
        let gold = 0;
        for (const u of list) {
            const def = C.getUnit(u.unitName);
            gold += cfg.sell[def ? def.rarity : "Common"] || 0;
        }
        removeInstances(user, instanceIds);
        user.currency += gold;
        return { removed: instanceIds, gold, ...summary(user) };
    });
});

module.exports = { gachaPull, gachaInfo, enhanceUnit, exchangeUnit, sellUnits, enhanceCost, computeOdds };
