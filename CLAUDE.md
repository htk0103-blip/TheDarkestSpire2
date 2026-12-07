# The Darkest Spire 2 (다키스톤) — Slay the Spire 2 모드

슬레이 더 스파이어 2(StS2)를 **4인 협동 멀티플레이 전용**으로 바꾸는 모드.
**모드는 플레이어 4명인 런에서만 켜짐** (`MultiplayerMode.cs`의 `MinPlayers = 4`). 1~3인 런·메인 메뉴·도감은 원래 게임 그대로.
새 패치를 만들면 맨 앞에서 `MultiplayerMode.Active`를 확인할 것.
템플릿: Alchyr ModTemplate-StS2 (BaseLib 의존). 사용자는 Rider 또는 VS Code로 빌드하고, 코드는 Claude가 작성한다.
사용자와의 대화·코드 주석은 **한국어**, 쉬운 말로 (사용자는 코드를 전문적으로 읽는 사람이 아님).

## 경로

| 무엇 | 경로 |
|---|---|
| 솔루션 | `C:\Users\htk03\RiderProjects\TheDarkestSpire2\TheDarkestSpire2.sln` |
| 모드 코드 (.cs) | `TheDarkestSpire2\TheDarkestSpire2Code\` |
| 현지화 (카드 설명) | `TheDarkestSpire2\TheDarkestSpire2\localization\{kor,eng}\cards.json` |
| 모드 메타 | `TheDarkestSpire2\TheDarkestSpire2.json` (id `TheDarkestSpire2`, BaseLib ≥ 3.4.9) |
| 게임 | `C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2` (현재 **v0.113.1**) |
| 게임 코드 dll | `<게임>\data_sts2_windows_x86_64\sts2.dll` |
| 설치된 모드 (빌드 결과) | `<게임>\mods\TheDarkestSpire2\` (dll, pck, **MonsterPatterns.xlsx**) |
| 게임 원본 현지화 (GDRE로 추출, v0.113) | `C:\Users\htk03\sts2-decompiled\localization\{kor,eng}\*.json` |
| 옛 디컴파일 소스 (v0.111, 참고만) | `C:\Users\htk03\sts2-decompiled\` |
| MegaDot (pck 내보내기용) | `Directory.Build.props`의 `GodotPath` |
| 로컬 멀티 테스트용 다른 사람 모드 | `C:\Users\htk03\RiderProjects\STS2_DualRoleAdventure-master` (아래 참고) |
| 게임 로그 | `C:\Users\htk03\AppData\Roaming\SlayTheSpire2\logs\godot.log` (이전 실행 기록은 같은 폴더의 `godot<날짜시간>.log`) |

## 빌드 / 적용

- **코드(.cs)만 바꿨으면 Build** → dll이 `mods\TheDarkestSpire2\`로 복사됨.
- **현지화(cards.json)를 바꿨으면 Publish** 필요 (설명 문구는 .pck에 들어감). Build만 하면 반영 안 됨.
- 명령줄(VS Code·Claude Code에서 직접): 빌드 `dotnet build TheDarkestSpire2\TheDarkestSpire2.csproj`,
  배포(설명 문구 포함) `dotnet publish TheDarkestSpire2\TheDarkestSpire2.csproj -c ExportRelease`. 둘 다 결과를 mods 폴더로 복사함.
  VS Code에서는 `.vscode\tasks.json`에 같은 작업이 있음 (Ctrl+Shift+B = 빌드).
- `MonsterPatterns.xlsx`는 모드가 실행 중에 직접 읽음 → **저장만 하면 다음 몬스터 의도부터 반영** (빌드 불필요).
- 게임 시작 시 로그에 `패치 적용 완료: 성공 N, 실패 M`이 찍힘. 실패가 있으면 `패치 실패: <클래스> — <이유>` 줄 확인.
- 멀티 테스트는 DualRoleAdventure(로컬 멀티) 모드로 한 PC에서 4인 (1~3인은 모드가 꺼져 원본 확인용).

## ⚠️ 주의 (반복해서 생긴 문제)

1. **Rider가 파일을 옛 내용으로 덮어씀**: Claude가 파일을 고친 뒤 Rider 탭에 옛 내용이 남아 있으면 Rider가 다시 저장해서 수정이 사라졌음
   (예: `public` 추가가 빠져 빌드 오류, 패치 일부가 통째로 사라짐).
   → 사용자는 "다른 애플리케이션으로 전환 시 파일 저장"을 껐음. 그래도 **수정 후에는 파일을 다시 읽어 의도대로 들어갔는지 확인**하고,
   이상하면 사용자에게 Rider 탭을 "저장 안 함"으로 닫고 `파일 → 디스크에서 모두 다시 불러오기`(Ctrl+Alt+Y) 하라고 안내.
2. **사용자가 직접 조절한 상수는 건드리지 말 것** (예: `MonsterTargetDisplay.cs`의 화살표 `ArcBase`, `ArcPerDistance`, `ArcPerMonster` 값).
   파일을 고치기 전에 항상 현재 디스크 내용을 기준으로 수정.
3. **아주 작은 메서드(자동 속성 getter/setter 등, IL 16바이트 이하)는 Harmony로 패치하지 말 것** — JIT 인라인 때문에 패치가 무시될 수 있음.
   (예: `MonsterModel.NextMove` setter, `AttackIntent.DamageCalc` getter 대신 더 큰 메서드나 지연 계산을 사용함)
4. 게임 업데이트로 메서드 이름/매개변수가 바뀜. 패치 대상과 Harmony 매개변수 이름(`__instance`, `ref bool shouldRemove` 등)은
   **반드시 현재 sts2.dll로 확인** (아래 "게임 코드 확인").
5. `MainFile.cs`는 패치 클래스를 **하나씩** 적용함 (한 패치가 실패해도 나머지는 적용). `PatchAll`로 바꾸지 말 것.
6. 멀티플레이 동기화: 게임 상태를 바꾸는 행동은 `GameAction` + `INetAction` 구조체로 만들어 `RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue`로 실행.
   무작위는 게임 RNG를 쓰거나, 모든 PC에서 같은 결과가 나오는 시드 기반 난수를 사용 (시간·로컬 상태 금지).
7. 솔루션 폴더가 git 저장소임 (기본 브랜치 `main`). 큰 수정 전에는 현재 상태가 커밋되어 있는지 확인할 것.
   `MonsterPatterns.xlsx` 원본은 게임 폴더에 있고 `backup\MonsterPatterns.xlsx`는 **자동으로 갱신되지 않는 복사본**이므로, 표를 바꾼 뒤 백업하려면 다시 복사해서 커밋할 것.

## 게임 코드 확인 (디컴파일)

- 정식 디컴파일러 권장: `dotnet tool install -g ilspycmd` → `ilspycmd -t <형식 전체이름> "<sts2.dll>"`
- 설치 전에는 `tools\` 의 간이 도구 사용 (Python 3 필요):
  - `python tools\il.py "<sts2.dll>" find "SludgeSpinner::"` — 메서드 찾기
  - `python tools\il.py "<sts2.dll>" dis "NCreature::StartDeathAnim$"` — IL 보기 (async 본문은 `<메서드>d__N::MoveNext`)
  - `python tools\il.py "<sts2.dll>" refs "CreatureCmd::GainBlock"` — 그 메서드를 부르는 곳 찾기
  - `python tools\meta.py "<sts2.dll>" __params__ NCreature::StartDeathAnim` — 매개변수 이름 (Harmony 패치용)
- 카드/몬스터 이름·설명은 게임 원본 현지화 JSON에서 확인 (키: `카드ID대문자_밑줄.title/.description`, 몬스터 `SLUDGE_SPINNER.moves.OIL_SPRAY.title`).

## 코드 구성과 규칙

### 방어도 카드 → "플레이어 1명(나 포함)" 대상
- 공통: `AnyPlayerBlockCards.cs`
  - 다른 플레이어가 살아 있으면 대상 타입 AnyAlly(고를 때는 AnyPlayer로 나도 선택 가능), 혼자면 Self.
  - `CreatureCmd.GainBlock`의 받는 사람만 고른 대상으로 바꿈. **방어도 외 부가 효과는 카드 쓴 사람에게 그대로**.
  - 민첩은 쓴 사람 기준, 손상(Frail)은 받는 사람 기준, 소수점 버림.
- 캐릭터별 목록 + 개별 패치 (파일명 앞에 캐릭터 이름):
  `Ironclad_`, `Silent_`, `Regent_`, `Necrobinder_`, `Defect_`, `Colorless_`, `Fool_AnyPlayerBlockCards.cs`
  → 새 캐릭터를 추가하면 `AnyPlayerBlockCards.Types`에 목록을 합칠 것.
- 개별 변경:
  - 도발(Taunt): 취약을 **모든 적**에게.
  - 다리 걸기(LegSweep): 약화를 **모든 적**에게 1 (강화 2) — v0.113 원본은 2로 올랐지만 우리 값 유지로 확정.
  - 구르기/흐릿함: 부가 방어도 효과도 고른 대상에게. 범접 불가(Untouchable): 모든 플레이어에게 방어도.
  - 글리터스트림: 다음 턴 방어도도 대상에게. 반사(Reflect): 반사 효과도 대상에게.
  - 화염 장벽(FlameBarrier)·초 미늘(ChoBarbs): 반격 버프/가시도 방어도 받는 대상에게.
  - 반항(Defy): 무작위 적 1명에게 약화 2. 뼛조각(BoneShards) 포함.
  - 포석(TheGambit): **비용 1**, 무작위 살아 있는 플레이어에게 방어도, 즉사 효과 삭제.
  - 부양(Lift): 대상은 원본 그대로(다른 플레이어만, 확정), **방어도 +4** (11→15, 강화 20).
  - 가로막기(Intercept): 원래 확률로 등장 (한때 막았다가 되돌림).
  - 풀(Fool): 스킬 10장 적용. **와 초(WahCho)·와 초 키(WahChoKi)는 적 단일 대상 공격이라 제외** (원본 유지로 확정).
  - 싸움 준비(ExpectAFight): v0.113에서 효과가 바뀌어 설명도 새 효과로 수정함.
- 카드 설명: `cards.json`에 `"키.description"` 덮어쓰기. 형식 `플레이어 1명에게 [gold]방어도[/gold]를 {Block:diff()} 줍니다.`
  / `Give a player {Block:diff()} [gold]Block[/gold].` 원본 문장 구조·변수·줄바꿈은 유지, 효과 받는 쪽이 헷갈리면 "내가/그 플레이어에게"만 추가.

### 멀티 화면 배치 / 위치 번호
- `PlayerPositions.cs`: 위치 번호. **가장 오른쪽(화면 중앙 쪽)이 1번**, 왼쪽으로 4번까지. 모든 플레이어 화면에서 같은 번호.
  - 기본 = 로비 슬롯 순서. 전투 밖 교환은 런 끝까지 유지(저장 파일에는 안 남김), 전투 중 교환은 그 전투만.
  - `GetLiving`: 전투 중 **죽은 캐릭터를 빼고 앞에서부터 다시 매긴 번호** → 화면 표시·몬스터 공격 위치에 사용. 화면 배치 순서는 원래 번호.
- `MultiplayerLayoutPatch.cs`: 모든 플레이어를 앞줄 한 줄로, 겹치지 않게, 화면 안에. 골골이(Osty)는 네크로바인더 오른쪽 아래 고정·크기 고정. 모드 꺼짐(1~3인)은 원본.
- `PlayerPositionLabels.cs`: 머리 위 위치 번호(테스트용, `Show`로 끔). 모든 번호는 같은 높이(가장 키 큰 플레이어 판정 영역 윗변 - 70).
- `PlayerListPositionPatch.cs`: 왼쪽 위 목록에 번호 표시·번호 순 정렬, 내 체력바 오른쪽에 왼쪽을 가리키는 노란 삼각형(매 프레임 체력바 위치를 따라감).
- `SoftLine.cs`: 가장자리가 부드러운 선(그라데이션 텍스처). 게임 렌더러에서 `Line2D.Antialiased`가 안 먹으므로 계단 현상이 보이는 선·도형 테두리는 이것을 사용.
- `PositionSwapButton.cs` + `PositionSwapAction.cs`: 전투 중 위치 변경(턴 종료 버튼 오른쪽). 요청 → 상대 수락 → 요청자 에너지 1 소모, 그 전투만. 요청은 요청자의 그 턴 동안만 유효. 버튼에 ZIndex를 주지 말 것(지도·설정 화면 위로 튀어나옴).
- `RunPositionSwap.cs`: 전투 밖 목록 아래에 항상 보이는 `위치 변경` 버튼. 누른 뒤 목록의 다른 플레이어를 클릭하면 교환 요청 → 같은 버튼으로 수락/취소, 무료·무제한, 런 끝까지. 대상 선택 중이 아니면 목록 클릭은 원본 정보 화면.
- 위치 변경 요청은 (전투 중·밖 모두) **동시에 1개만**. 대기 중이면 요청자·요청받은 사람 외 나머지 버튼은 **글자 빨간색 + 누를 수 없음**, 다른 사람의 새 요청은 행동 실행 시 무시(`GetActive`/`BlockedFor`).
- `WuppyPlacement.cs`: 우피(v0.113 신규 펫)는 **캐릭터 → 위치 번호 → (화살표 끝 자리) → 우피** 순서로 위에 쌓음.
  우피는 기준점과 그림 사이 간격이 있어서 **실제 그려진 몸의 아랫변**을 목표 자리에 맞춤. 우피 사망 시 몬스터처럼 가루가 되어 사라짐.
### 몬스터 공격 패턴 (엑셀로 설정)
- 표: `<게임>\mods\TheDarkestSpire2\MonsterPatterns.xlsx` — 시트 `2인`/`3인`/`4인` (전투 플레이어 수로 선택). 사용자가 직접 관리. **지금은 4인에서만 모드가 켜지므로 `4인` 시트만 사용됨** (2인·3인 시트는 남겨 둠).
  - 열은 **머리글 이름**으로 찾음: `몬스터 ID`, `기술 ID`, `피해 배수`, `방식`(고정/무작위), `무작위 대상 수`.
  - 공격 위치: 머리글이 숫자(1~4)인 열에 `v` 표시 (현재 사용 중, 화면 순서대로 4|3|2|1), 또는 `공격 위치` 열에 `1,2`.
  - 위치와 배수가 비어 있으면 원래 게임대로 (방식만 적혀 있어도 무시).
  - ID는 대소문자·밑줄 무관, 기술 ID 끝 `_MOVE` 생략 가능 (예: `SludgeSpinner` / `OIL_SPRAY_MOVE`).
- `MonsterPatternTable.cs`: xlsx 직접 읽기(zip+XML), 파일이 바뀌면 자동으로 다시 읽음.
- `MonsterPatternTargeting.cs`: 규칙 적용.
  - 의도가 정해지면 **공격할 위치 번호**를 고정(무작위는 이때 한 번 뽑음). 실제 공격은 그 위치에 **공격 순간 서 있는 캐릭터**가 맞음 (위치 기준).
  - 빈 위치: 고정 방식은 한 명이라도 맞으면 무시, 아무도 없으면 무작위 캐릭터. 무작위 방식은 빈 위치를 무작위 캐릭터로 채움.
  - 피해 = 원래 피해 × 배수 (의도 숫자와 실제 피해 모두), 그 뒤 힘·약화·취약 적용. 부가 효과(약화 등)도 맞은 대상에게만.
  - 무작위 시드 = 런 시드 + 층 + 몬스터 번호 + 의도 기록 수 + 기술 이름 → 모든 PC에서 같은 결과.
  - 한계: 부하가 대신 공격하는 몬스터는 부하 ID로 줄을 따로 넣어야 함. 효과가 나중에 주는 피해(조이기 등)·반격 피해(가시)는 배수 미적용.
- `MonsterTargetDisplay.cs`: 몬스터 의도 아이콘 → 대상 머리 위 번호로 가는 **아치 화살표**(색칠된 삼각형 화살촉), 두 번 맞으면 `×2`.
  몬스터마다 색이 다름: `#ff0000`, `#ff3d86`, `#ff7400`, `#fad705` 순서, 한 몬스터는 전투 내내 한 색(살아 있는 다른 몬스터가 쓰는 색은 피함).
  계단 현상 줄이기: 게임 렌더러(Forward+, D3D12)에서는 `Line2D.Antialiased`가 안 먹음 → 선에 가장자리가 투명해지는 그라데이션 그림을 입힘(`SoftEdge`), 화살촉은 같은 선으로 테두리.
  0.1초마다 확인하고 바뀐 것만 다시 계산 (성능 고려 — 매 프레임 계산하지 말 것). 우피·위치 번호 배치도 여기서 갱신.
  화살표는 전투 화면(NCombatRoom)의 **맨 마지막 자식 그릇**(`TDS_TargetArrowLayer`, ZIndex 0, **TopLevel 끔**)에 그림 → 지도·덱 보기·설정 화면 뒤로 가려짐. ZIndex를 올리거나 TopLevel을 켜면 그 화면들 위로 튀어나오니 하지 말 것.

### 몬스터 기술 개별 변경 (코드)
- `MyteToxicCount.cs`: 진듸기(Myte) TOXIC_MOVE 유독성 2장 → **3장** (의도 숫자도).
- `ForgottenMiasma.cs`: 잊힌 자(TheForgotten) MIASMA 플레이어 민첩 감소 2 → **3** (잊힌 자가 얻는 민첩은 2 그대로).
- `LostSmog.cs`: 사라진 자(TheLost) DEBILITATING_SMOG 플레이어 힘 감소 2 → **3** (사라진 자가 얻는 힘은 2 그대로).
- `QueenChains.cs`: 여왕(Queen) 속박의 사슬 3 → **5** (꼭두각시 줄·높은 승천 첫 기술), 플레이어 턴이 끝나면 **사라짐**(1턴만). 꼭두각시 줄 사용 시 하수인(여왕 외 같은 편)에게 **힘 2** (의도에 버프 아이콘 추가). 설명은 `localization/{kor,eng}/powers.json`.
- `QueenPattern.cs`: 여왕 1턴 YOU_ARE_MINE → 꼭두각시 줄 반복(높은 승천 첫 기술 안 씀), 하수인(TorchHeadAmalgam) BEAM → TACKLE_2 → TACKLE_3 반복. 하수인이 죽으면 여왕은 원래대로 격노 → 목을 베어라 → 처형 순환(다음 기술이 꼭두각시 줄이면 즉시 격노로).
  - 하수인은 **속박의 사슬 걸린 캐릭터만 공격** (`QueenChainsPriority`, `QueenChains.cs`): 걸린 사람이 있으면 표의 공격 위치 대신 그 사람들, 없으면 표대로. 몬스터 턴에는 '방금 끝난 플레이어 턴에 사슬이 있던 캐릭터' 기준(화살표와 일치). `MonsterPatterns.CurrentTargets`에서 호출.
- `MoveToLastOnHit.cs` 밀치기/당기기 목록(`ShiftSteps`): 유령선 SWIPE +2, 난폭한 습격자 BEAT +1, 흠뻑 젖은 광신자 DARK_STRIKE -2, 열정적인 조각가 SAVAGE +3, 잘라봇 HAMMER_UPPERCUT +3, 개구리 기사 TONGUE_LASH -3, 기계 기사 HEAVY_CLEAVE +2, 영겁의 모래시계 EBB +3, 상?인(FakeMerchantMonster) SWIPE +2 (양수 = 뒤로 밀치기, 음수 = 앞으로 당기기).
- `RocketBomb.cs`: 로켓(카이저 게 오른쪽 집게)에게 전투 시작 시 커스텀 버프 **폭탄**(`RocketBombPower`, BaseLib `CustomPowerModel`, 아이콘은 TheBombPower 것, 이름·설명은 코드 안에 있음 → Build만으로 반영).
  ROCKET_CLAW_MOVE 후 막히지 않은 피해만큼 살아 있는 위치 2·3·4번에게 피해. **원래 맞은 사람은 제외**,
  피해 주는 쪽을 null로 둬서 **포위됨(뒤 공격 50%) 등 증가 효과 미적용**, 방어도로는 막힘. 골골이가 살아 있으면 막히지 않은 폭발 피해를 대신 받음(`RocketBombPower_OstyPatch`).
- 지식의 악마(KnowledgeDemon):
  - `KnowledgeDemonPattern.cs`: CURSE_OF_KNOWLEDGE_MOVE는 **1턴에만**. 이후 때리기 → 압도적인 지식 → 숙고 반복.
  - `KnowledgeDemonRelics.cs`: 지식의 저주 선택지를 **유물 11종 중 플레이어마다 무작위 3장**으로 교체 (원래 분해 등은 안 나옴).
    유물 = `KnowledgeRelic`(BaseLib `CustomRelicModel`, 희귀도 Event → 무작위로 안 나옴), 선택지 카드 = `KnowledgeChoiceCard<유물>`.
    이미 가진 유물·조건 안 맞는 유물은 제외. **새로운 계약은 아이언클래드에게만 2번째 자리 고정**(불타는 피/어두운 피 필요, 무작위 후보에서는 빠짐). 이름·설명은 코드 안 (Build만으로 반영).
    **그림은 임시**: 유물은 `IconSource`(원본 유물 그림), 카드는 분해 카드 그림(`PortraitPath`) → 사용자가 나중에 지정 예정.
    '전투 시작 시' 효과는 얻는 즉시 그 전투에도 발동. 완만한 죽음은 1회용(도마뱀 꼬리처럼 `WasUsed` 저장).
    새로운 계약을 얻으면 이후 막의 고대의 존재가 **바쿠(Vakuu)면 다른 고대의 존재로 교체**(`NoVakuu`, 막별 고대의 존재는 런 시작 때 미리 정해짐 → `RoomSet._ancient` 변경, 저장됨).
- 탐(TheInsatiable) `InsatiableSandpit.cs`: 플레이어별 모래 구덩이(SandpitPower) 대신 탐이 **공유 모래 구덩이 16**(`SharedSandpitPower`)을 얻음.
  탐의 턴 시작마다 3 감소, 감소량 매번 +1. 필사적인 도주는 공유 숫자 +1 (설명은 cards.json, "멀어집니다" 삭제). 0이 되면 모든 플레이어가 먹힘. **캐릭터 이동 없음**.
  대지 뒤틀기(`LiquifyMove`)는 Prefix로 통째로 다시 구현 (게임 업데이트 시 원본과 비교 필요).

## DualRoleAdventure (다른 사람 모드, 로컬 멀티용)
- v0.113.1에 맞게 Claude가 고쳐 둠 (빌드 결과는 `<게임>\mods\DualRoleAdventure\`). 게임이 업데이트되면 이 모드도 다시 깨질 수 있음.
- 풀(Fool)이 있는 로컬 멀티에서 검은 화면이 한 번 있었으나 재현되지 않음.

## 남은 일 / 미정
- 몬스터 패턴 표 3인·4인 시트 채우기 (사용자 작업). 부하 몬스터 줄은 모든 시트에 이미 있음.