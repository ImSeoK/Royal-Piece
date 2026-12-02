/**
 * 유닛 목록 내보내기 — Unity 에셋(.asset YAML)을 직접 읽어 서버용 data/units.json 생성.
 * Unity 실행 불필요. 유닛을 추가/수정한 뒤 실행하고 함수를 재배포할 것.
 *
 *   cd functions && node scripts/export-units.js
 *
 * 기준: Login 씬 PlayerInventory.allUnitsDatabase (게임이 실제로 쓰는 유닛 목록)
 */
const fs   = require("fs");
const path = require("path");

const ROOT   = path.resolve(__dirname, "../..");
const ASSETS = path.join(ROOT, "Assets");
const SCENE  = path.join(ASSETS, "Scenes", "Login.unity");
const OUT    = path.resolve(__dirname, "../data/units.json");

const RARITY = ["Common", "Rare", "Epic", "Legendary"];

function walk(dir, out = []) {
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
        const p = path.join(dir, e.name);
        if (e.isDirectory()) walk(p, out);
        else if (e.name.endsWith(".asset.meta")) out.push(p);
    }
    return out;
}

// guid → .asset 경로
const guidToAsset = {};
for (const meta of walk(path.join(ASSETS, "Project"))) {
    const m = fs.readFileSync(meta, "utf8").match(/^guid:\s*([0-9a-f]{32})/m);
    if (m) guidToAsset[m[1]] = meta.slice(0, -".meta".length);
}

// Login 씬의 allUnitsDatabase 목록
const scene = fs.readFileSync(SCENE, "utf8").split(/\r?\n/);
const start = scene.findIndex(l => /^\s*allUnitsDatabase:\s*$/.test(l));
if (start < 0) throw new Error("Login.unity에서 allUnitsDatabase를 찾지 못함");
const guids = [];
for (let i = start + 1; i < scene.length; i++) {
    const m = scene[i].match(/^\s*-\s*\{fileID:\s*11400000,\s*guid:\s*([0-9a-f]{32})/);
    if (!m) break;
    guids.push(m[1]);
}

function field(text, name) {
    const m = text.match(new RegExp(`^  ${name}:\\s*(.*)$`, "m"));
    return m ? m[1].trim() : undefined;
}

function decodeYamlString(raw) {
    if (raw === undefined) return "";
    if (raw.startsWith("\"")) return JSON.parse(raw);   // "아..." 형식
    return raw;
}

const units = [];
for (const g of guids) {
    const file = guidToAsset[g];
    if (!file) { console.warn(`guid ${g}: 에셋 없음 — 건너뜀`); continue; }
    const t = fs.readFileSync(file, "utf8");
    units.push({
        unitName:    decodeYamlString(field(t, "unitName")),
        asset:       path.relative(ROOT, file).replace(/\\/g, "/"),
        rarity:      RARITY[Number(field(t, "rarity") || 0)],
        isKing:      field(t, "isKing") === "1",
        isPawn:      field(t, "isPawn") === "1",
        isQueen:     field(t, "isQueen") === "1",
        gachaWeight: Number(field(t, "gachaWeight") ?? 1),
    });
}

fs.mkdirSync(path.dirname(OUT), { recursive: true });
fs.writeFileSync(OUT, JSON.stringify(units, null, 2) + "\n", "utf8");

const pool = units.filter(u => !u.isKing && !u.isPawn);
const count = r => pool.filter(u => u.rarity === r).length;
console.log(`units.json: 전체 ${units.length} / 가챠 풀 ${pool.length} (C${count("Common")} R${count("Rare")} E${count("Epic")} L${count("Legendary")})`);
console.log("퀸:", pool.filter(u => u.isQueen).map(u => `${u.unitName}(${u.rarity}, w${u.gachaWeight})`).join(", "));
