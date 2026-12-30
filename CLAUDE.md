# Royal Piece (전투체스) — Claude 지시 파일

## 절대 규칙
- 코드 수정은 반드시 유저 오더 후에만 진행. 분석/설명 후 허락 없이 절대 작업 진행 금지.
- 대화 종료 전 반드시 진행 지점을 memory에 저장.

---

## 프로젝트 기본 정보
- 이름: 전투체스 (Royal Piece)
- 로컬 경로: `C:\Users\user\RoyalPiece` (2026-12-16 한글 `전투체스`에서 변경 — Android 빌드가 비ASCII 경로 거부)
- GitHub: `ImSeoK/Royal-Piece`
- 엔진: Unity 2022+ / 언어: C# / 브랜치: main
- 네트워크: Photon **Fusion** (PUN2 아님) — `using Fusion; using Fusion.Sockets;`
- 백엔드: Firebase Auth + Firestore + Cloud Functions

---

## 테스트 환경
- Firebase 에뮬레이터: **작업 시작 시 항상 백그라운드로 켜 둔다** (에디터가 에뮬레이터 모드 고정)
  `firebase emulators:start --only functions,firestore --project royalpiece-1e5b7`
  포트 functions 5001 / firestore 8080 / UI 4000 — 이미 사용 중이면 중복 실행 금지
- 서버 흐름 점검: `cd functions && node scripts/smoke-test.js` (에뮬레이터 전용)

---

## 기술스택 주의사항
- **Unity IAP v5**: `IDetailedStoreListener` / `UnityPurchasing` / `PurchaseProcessingResult` 전부 obsolete
  올바른 패턴: `UnityIAPServices.DefaultStore().Connect()` → `FetchProducts()` → `OnPurchasePending` + `ConfirmPurchase()`
- **Photon Fusion**: PUN2와 API 완전히 다름. `using Fusion; using Fusion.Sockets;`

---

## 용어 / 상수
- 일반 재화: **로얄** (코드 변수명: `currency`)
- 프리미엄 재화: **로열 젬** (코드 변수명: `gems`)
- enhance 공식: `stat × 0.08 반올림` (모든 기물 공통)
- 등급 색상: Common `#aaaaaa` / Rare `#5aadff` / Epic `#b57bff` / Legendary `#ffc642`
- 에셋 라이선스: game-icons.net — CC BY 3.0 출처 표기 필수 / kenney.nl — CC0

---

## 씬 흐름
```
Login → MainMenu → DeckBuilder → SampleScene(인게임)
                 → Gacha
                 → Inventory
```

---

## 기물 추가 / 이름 변경 절차 (2026-12-30)
> `unitName`은 서버 보유 목록·저장된 덱·대전 통신의 **키**다. 아래 단계를 하나라도 빠뜨리면 뽑기 표시, 덱, 매칭이 어긋난다.

### 기물 추가
1. **에셋**: `UnitDefinition`(.asset)과 스킬 에셋(`_A`·`_P`), 아이콘, 스킬 VFX 프리팹을 만든다. 같은 이동 타입의 `Assets/Project/Data/<타입>/` 폴더를 따른다
   - `rarity`·`gachaWeight`(기본 1, 낮을수록 잘 안 나옴)·`isQueen` 확인
2. **등록**: Login 씬 `PlayerInventory.allUnitsDatabase`에 추가한다. 게임과 서버 내보내기가 모두 이 목록을 기준으로 한다
3. **서버 목록**: `cd functions && node scripts/export-units.js` → `data/units.json` 갱신을 git diff로 확인
4. **확률 표시**: `functions/src/config.js` gacha `poolVersion`(v1→v2) + `oddsUpdatedAt`(시행일)을 올린다
   - 운영 중 가중치만 바꿀 땐 Firestore `config/economy`의 `gacha.weightOverrides`를 쓴다 (배포 불필요). 이때도 poolVersion·날짜는 올린다
5. **밸런스표** `RoyalPiece_Balance.xlsx`에 행을 추가한다 (2·3·5 시트)
6. **점검**: 에뮬레이터 → `node scripts/smoke-test.js` → 가챠 씬 [확률 정보]에 새 기물과 %가 보이는지 Play로 확인
7. **배포·버전** (유저 승인):
   - 앱 빌드 번호(Bundle Version Code) +1
   - `MATCH_RULE_VERSION`(`PhotonManager.cs`) 올리기 — 새 기물이 대전에 나오면 옛 앱이 모르는 기물이라 디싱크
   - functions 배포 → 새 빌드 배포 뒤 Firestore `config/app.minVersionCode`를 새 빌드 번호로 (옛 앱이 새 기물을 뽑으면 표시가 안 됨)
   - ⚠️ 순서: **앱 배포 → 서버 배포 → minVersionCode**. 서버를 먼저 올리면 옛 앱 사용자가 새 기물을 뽑는다

### 기물 이름 변경 (예: 2026-12-30 JS→J)
1. **별칭 등록 (양쪽 같은 내용)**: 클라 `Assets/Project/Core/UnitNames.cs` Renames + 서버 `functions/src/common.js` UNIT_RENAMES에 `{ "옛", "새" }`를 추가한다. **별칭은 지우지 않는다** (오래 접속 안 한 유저 데이터가 남아 있음)
2. **에셋 이름**: `Assets/Project/Editor/UnitRenameMenu.cs`의 OldName·NewName·Files를 고쳐 메뉴 `Tools/Data/기물 이름 변경`을 실행한다. RenameAsset이라 GUID가 유지돼 씬 연결은 안 끊긴다
3. `node scripts/export-units.js` → units.json 확인 / 밸런스표 이름 변경 (백업 먼저)
4. smoke-test → Play로 옛 이름 덱·보유 기물이 새 이름으로 보이는지 확인
5. **배포·버전**: `MATCH_RULE_VERSION` 올리기(덱 이름을 통신하므로) → 앱 빌드 → functions 배포. 확률 기준이 바뀌었다면 poolVersion·oddsUpdatedAt도 올린다

---

## Firestore 데이터 구조
```
users/{uid}/
  currency            int
  gems                int
  ownedUnits          array[{instanceId, unitName, enhanceLevel}]
  rankPoints          int  ← Cloud Function만 쓰기 가능
  lastDailyBonus      string (yyyy-MM-dd)
  dailyMissionDate    string
  dailyMissionWins    int
  dailyMissionClaimed bool
```

---

## 주요 파일 경로

| 역할 | 경로 |
|---|---|
| 유닛 정의 | `Assets/Project/Core/UnitDefinition.cs` |
| 스킬 실행 | `Assets/Project/Simulation/SkillExecutor.cs` |
| 인게임 흐름 | `Assets/Project/Presentation/GameManager.cs` |
| 턴 관리 + AI | `Assets/Project/Presentation/TurnManager.cs` |
| 메인메뉴 | `Assets/Project/Presentation/MainmenuManager.cs` |
| 덱 씬 전달 | `Assets/Project/Core/DeckTransfer.cs` |
| 인벤토리 | `Assets/Project/Core/PlayerInventory.cs` |
| Firebase 관리 | `Assets/Project/Core/FirebaseManager.cs` |
| IAP | `Assets/Project/Core/IAPManager.cs` |
| 샵 패널 | `Assets/Project/Presentation/ShopPanel.cs` |
| 가챠 시스템 | `Assets/Project/Core/GachaSystem.cs` |
| 데일리 시스템 | `Assets/Project/Presentation/DailySystem.cs` |
| 로그인 | `Assets/Project/Presentation/LoginManager.cs` |
| 네트워크 브릿지 | `Assets/Project/Presentation/NetworkGameBridge.cs` |
| Cloud Function | `functions/index.js` |
| 덱빌더 | `Assets/Project/Presentation/DeckBuilderManager.cs` |
| 덱 필터 | `Assets/Project/Presentation/DeckFilterPanel.cs` |

---

## memory/ 파일 인덱스

**운영**
| 파일 | 내용 요약 |
|---|---|
| `MEMORY.md` | 인덱스 + 최근 진행 지점(▶) |
| `next_session_briefing.md` | **현재 로드맵** — 세션 첫 응답에 출력 |
| `feedback_*.md` (5개) | 작업 방식 피드백 — 선 브리핑·결정 페이스·로드맵 느슨하게·콘텐츠 집중·에뮬레이터 상시 |
| `worklog.md` / `history_archive.md` | 10-15~11-06 작업 일지 / 11-07~12-12 세션 상세 |

**기획·설계**
| 파일 | 내용 요약 |
|---|---|
| `economy_plan.md` | 재화 순환 구조, 합성 시스템 기획 |
| `iap_plan.md` | IAP 상품 구조, 개발자 계정 절차, 심사 주의사항 |
| `online_roadmap.md` | Photon Fusion + Firebase Phase별 온라인 전환 계획 |
| `phase2_server.md` | 서버 권한 구조 원칙, Cloud Functions 모듈 |
| `ui_prefab_refactor_plan.md` | UI 방침 — 기존 씬 UI 유지, 새 UI는 UITheme+UIKit |
| `mobile_ui_scaling.md` | 모바일 UI 규격 원인·해결 기록 |
| `roadmap.md` | ⚠️ 구버전 (브리핑이 대체) |

**시스템·콘텐츠 상세**
| 파일 | 내용 요약 |
|---|---|
| `skill_vfx.md` | VFX 프리팹 구조, CombatAnimator, 타이밍 상수 |
| `gacha_implementation.md` | 가챠 VFX/플로우/Inspector 연결 목록 |
| `mainmenu.md` | MainMenu 씬 UI 계층, PlayerCard 구조 |
| `balance_results.md` | 밸런스 시뮬레이션 1~5차 결과 |
| `skill_audit_2026_12_23.md` | 밸런스표 vs Inspector 스킬·스탯 대조 |

**테스트·빌드·배포**
| 파일 | 내용 요약 |
|---|---|
| `phase2_test_checklist.md` | 플레이 테스트 체크리스트, 서버 허점 목록 |
| `audit_2026-12-02.md` | 전체 점검 결과, 출시 체크리스트 |
| `deploy_2026_12_13.md` | 실서버 첫 배포·환경 스위치·SDK 업그레이드 |
| `phone_build_plan.md` | 폰 빌드 준비·순서 |
| `android_build_notes.md` | Android 빌드·폰 테스트 유의점 (계속 추가) |

**문서·출시 준비**
| 파일 | 내용 요약 |
|---|---|
| `bug_cases_doc.md` | 저장소 `BUG_CASES.md` 갱신 규칙 |
| `glossary_doc.md` | 서버 연동 용어집 문서 링크 |
| `hometax_registration_guide.md` | 사업자등록 진행 지점·가이드 |
