/**
 * Royal Piece — Cloud Functions (Phase 2: 재화·유닛·랭크 서버 권한)
 *
 * 구조
 *   src/config.js   경제 수치 기본값 + Firestore config/economy 덮어쓰기
 *   src/common.js   유닛 목록(data/units.json), 시간(KST), 랭크 계산
 *   src/userTx.js   유저 문서 트랜잭션 헬퍼
 *   src/economy.js  뽑기 / 강화 / 지정 교환 / 판매
 *   src/match.js    온라인 대전: 경기 등록 → 양쪽 결과 보고 대조 → 골드·랭크·미션
 *   src/season.js   주간 랭크 시즌 (월 05:00 KST)
 *   src/player.js   초기화 / 출석 / 미션 / 업적 / 우편함 / AI 보고 / 결제 / 개발용
 *
 * 유닛 목록 갱신: node scripts/export-units.js  (Unity 유닛 추가·수정 후)
 */
const admin = require("firebase-admin");
const { setGlobalOptions } = require("firebase-functions/v2");

admin.initializeApp();
setGlobalOptions({ region: "asia-northeast3", maxInstances: 10 });

const economy = require("./src/economy");
const player  = require("./src/player");

// 재화 행동
exports.gachaPull    = economy.gachaPull;
exports.gachaInfo    = economy.gachaInfo;
exports.enhanceUnit  = economy.enhanceUnit;
exports.exchangeUnit = economy.exchangeUnit;
exports.sellUnits    = economy.sellUnits;

// 플레이어
exports.initPlayer       = player.initPlayer;
exports.getEconomyConfig = player.getEconomyConfig;
exports.claimAttendance  = player.claimAttendance;
exports.claimMission     = player.claimMission;
exports.claimAchievement = player.claimAchievement;
exports.reportAiGame     = player.reportAiGame;
exports.claimMail        = player.claimMail;
exports.purchaseGrant    = player.purchaseGrant;
exports.devGrant         = player.devGrant;
exports.deleteAccount    = player.deleteAccount;

// 온라인 대전
const match = require("./src/match");
exports.registerMatch  = match.registerMatch;
exports.reportMatch    = match.reportMatch;

// 예약
exports.resolveMatches    = match.resolveMatches;
exports.weeklySeasonReset = require("./src/season").weeklySeasonReset;
