<div align="center">

# PROJECT L


**용병단 운영과 32칸 그리드 전투를 연결한 PC 턴제 로그라이크 RPG**

![Unity](https://img.shields.io/badge/Unity-6000.3.21f1-222222?logo=unity&logoColor=white)
![CSharp](https://img.shields.io/badge/C%23-Gameplay_Programming-7654A3)
![Platform](https://img.shields.io/badge/Platform-PC-315E82)
![Status](https://img.shields.io/badge/Status-Playable_Demo-B08A48)

게임플레이 프로그래밍 포트폴리오 · 개발자 **류진영**

![Project L 전투 화면](docs/images/battle.png)

[프로젝트 소개](#프로젝트-소개) · [핵심 플레이](#핵심-플레이) · [구현 포인트](#구현-포인트) · [코드 탐색](#코드-탐색) · [개발 현황](#개발-현황)

</div>

---

## 프로젝트 소개

Project L은 용병단을 운영하며 의뢰와 탐욕 던전에 도전하는 턴제 로그라이크 RPG입니다. 서로 다른 특성·장비·스킬을 가진 용병을 편성하고, 32칸 전장에서 이동 경로와 공격 순서, 아군을 보호할 위치를 선택합니다.

**전투에 들어가기 전의 구성과 전투 중의 판단이 함께 결과를 만드는 경험**을 목표로 개발하고 있습니다. 혼자 진행하는 원정과 각자 육성한 용병을 함께 편성하는 협동 플레이를 지원하는 방향으로 제작 중입니다.

| 항목 | 내용 |
| :--- | :--- |
| 장르 | 턴제 로그라이크 RPG |
| 플랫폼 | PC / Steam 출시 목표 |
| 개발 환경 | Unity 6000.3.21f1 · C# · Universal Render Pipeline |
| 현재 단계 | 핵심 플레이를 체험할 수 있는 개발 데모 |
| 담당 작업 | 게임 규칙 설계, 게임플레이 기능 구현, UI 연동, 저장 데이터 처리, 멀티플레이 구현 및 테스트·개선 |

> **저장소 범위** — 이 저장소는 Unity 프로젝트의 `Assets/Scripts`에 해당하는 코드 중심 포트폴리오입니다. 씬·프리팹·리소스·프로젝트 설정을 포함한 전체 실행 프로젝트가 아니므로, 저장소 복제만으로 데모를 실행할 수는 없습니다. 아래 화면은 개발 중인 전체 프로젝트에서 촬영했습니다.

> **소개 갱신: 2026-11-22** — 설명은 로컬 개발 버전을 기준으로 작성했습니다. 기존 스크린샷은 이전 개발 단계에서 촬영되어 현재 전장 배치·UI와 다를 수 있으며, 공개 저장소의 코드 반영 시점도 다를 수 있습니다.

## 핵심 플레이

```text
용병 구성 · 장비 준비
        ↓
원정 파티 편성 → 경로 선택 → 전투 / 사건
                                ↓
                       전리품 획득 · 성장
                                ↓
                       다음 원정을 위한 재구성
```

### 01. 용병의 개성을 전술로 연결

용병은 출신지와 개인 고정 특성, 개인 전용·전체 랜덤 특성 풀을 바탕으로 구성됩니다. 능력치뿐 아니라 특성, 장비 사용 조건, 보유 스킬을 고려해 역할을 정합니다. 마을에서는 고용·장비 관리·제작·파견을 통해 다음 원정을 준비합니다.

| 캐릭터와 특성 | 장비 비교와 구성 |
| :---: | :---: |
| ![캐릭터 관리](docs/images/character.png) | ![장비 관리](docs/images/equipment.png) |

### 02. 이동 경로와 대응 위치를 선택하는 그리드 전투

공격과 대응을 각각 스킬 큐로 예약하고 순서대로 해결합니다. 전열·후열 중심의 배치를 8×4 전장으로 확장해, 이동에 드는 지구력과 공격 후 위치까지 함께 판단하도록 개편했습니다.

- **경로 차단:** 공격 경로의 타일을 선택해 아군을 보호합니다. 접근 비용과 먼저 도착하는 데 따른 대응 보너스를 고려합니다.
- **방향을 반영하는 광역기:** 시전자와 목표의 방향에 따라 범위를 회전하고, 투사체형과 지점 발생형의 피격·보호 규칙을 구분합니다.
- **위치 변경:** 넉백으로 적을 위험 칸에 밀거나 유닛·오브젝트 충돌을 유도합니다. 충돌 시 흐트러짐을 부여합니다.
- **전장 오브젝트:** 엄폐물, 화약통, 제단, 마력 수정, 덫, 증원 오브젝트를 통해 이동·공격 목표에 변화를 줍니다.

적 AI도 공격 효율과 보호 가치, 이동 비용을 비교합니다. 최근에는 폭발 위험 회피와 오브젝트 활용 판단을 추가해 플레이 검증을 진행할 단계입니다.

![다른 적이 동료를 대신 보호하는 전투 장면](docs/images/protection.jpg)

*개발 데모의 실제 장면 — 공격 대상 앞으로 다른 적이 나서서 공격을 대신 막습니다.*

### 03. 경로 선택과 원정 이후의 성장

분기된 경로에서 일반·엘리트 전투와 인카운터, 휴식 등을 선택합니다. 의뢰의 환경 효과와 보급품, 전리품 수용량을 고려해 원정을 이어갑니다. 탐욕 던전에서는 층을 진행하며 보상 강화와 불이익을 선택하고 귀환 시점을 판단합니다.

획득한 재료는 성질을 반영한 장비 제작과 자유 연금에 사용합니다. 제작자의 능력치·전문 특성에 따른 품질 보정, 시설 관리와 반복 파견을 원정 준비 과정에 연결했습니다.

| 원정 파티 편성 | 원정 경로 선택 |
| :---: | :---: |
| ![원정 편성](docs/images/formation.png) | ![원정 경로](docs/images/route.png) |

## 구현 포인트

### 전투 행동과 대응 큐

`CombatHandler`에서 공격·대응 큐와 자원 예약을 관리하고, `TurnManager`에서 턴·대응 단계·실행 순서를 진행합니다. 보호자가 개입하면 원래 목표와 실제 피격 대상을 구분하고, 광역 투사체의 갈래별 대응과 후속 처리를 연결합니다.

- **살펴볼 부분:** 행동 예약, 대응 처리, 보호에 따른 실제 공격 대상 결정
- **관련 코드:** [CombatHandler.cs](https://github.com/RyuJinYeong/Portfolio_Project/blob/main/Character/CharacterManager/Handler/CombatHandler.cs) · [TurnManager.cs](https://github.com/RyuJinYeong/Portfolio_Project/blob/main/UIManager/TurnManager.cs)

### 그리드 경로와 전장 상호작용

이동·근접 접근·투사체 경로와 타일 점유를 전투 판단 및 미리보기에 연결했습니다. 오브젝트는 ScriptableObject에 내구도, 파괴 여부, 효과, 생성 조건, 지역별 모델, 점유 크기를 정의하고 런타임 상태와 분리합니다. 2칸을 차지하는 석관과 주기적인 증원도 같은 전장에 배치합니다.

- **살펴볼 부분:** 접근 비용 계산, 공격 가능한 빈 칸 탐색, 넉백 충돌, 오브젝트 생성·라운드 처리
- **관련 코드:** [SpawnPointManager.cs](GameManager/SpawnPointManager.cs) · [FormationUtility.cs](ScriptableObject/Script/Skill/FormationUtility.cs) · [SkillQueueData.cs](Character/CharacterManager/Handler/SkillQueueData.cs)

### 전투 연출 구성

`BattlePresentationDirector`와 `BattlePresentationHandler`를 통해 캐릭터 이동·시선·공격·대응 모션을 전투 진행에 연결합니다. 스킬별 타격 시점과 거리 보정, 시전 → 투사체 이동 → 적중 효과의 흐름, 다중 투사체와 다단 피해 표시를 조정했습니다. 테스트 씬에서는 모션·이펙트·UI를 따로 점검할 수 있습니다.

- **살펴볼 부분:** 전투 진행과 연출의 연결, 카메라 제어, 캐릭터 단위 표현
- **관련 코드:** [BattlePresentationDirector.cs](https://github.com/RyuJinYeong/Portfolio_Project/blob/main/GameManager/BattlePresentationDirector.cs) · [BattlePresentationHandler.cs](https://github.com/RyuJinYeong/Portfolio_Project/blob/main/Character/CharacterManager/Handler/BattlePresentationHandler.cs)

### 데이터 정의와 저장 데이터 변환

스킬과 특성의 정의를 ScriptableObject로 관리하고, 플레이어·캐릭터·원정 상태를 저장용 DTO로 변환합니다. 콘텐츠 정의와 진행 상태를 구분해 관리하며, 추가 콘텐츠를 기존 시스템에 연결할 수 있도록 개발하고 있습니다.

- **살펴볼 부분:** 콘텐츠 정의, 런타임 상태, 저장·복원을 위한 데이터 변환
- **관련 코드:** [ScriptableObject 정의](https://github.com/RyuJinYeong/Portfolio_Project/tree/main/ScriptableObject/Script) · [SaveDTO.cs](https://github.com/RyuJinYeong/Portfolio_Project/blob/main/Player/SaveDTO.cs) · [SaveMapper.cs](https://github.com/RyuJinYeong/Portfolio_Project/blob/main/Player/SaveMapper.cs)

### 협동 플레이 동기화 — 개발 데모

FishNet과 Steamworks.NET을 사용해 파티 편성과 공동 원정을 구현했습니다. 클라이언트의 행동 요청을 호스트에서 검증하고 전투 상태를 전달하며, 경로·인카운터 선택과 보상 분배를 원정 흐름에 연결합니다. 저장용 DTO와 체크포인트를 통해 원정 상태를 관리합니다.

> 협동 플레이는 개발·개선 중입니다. 최근 추가한 전장 오브젝트와 AI 변경 사항까지 모든 상황의 다중 클라이언트 검증을 완료한 상태는 아닙니다.

## 코드 탐색

처음 살펴볼 때는 **전투 → 콘텐츠 정의 → 저장 → 원정과 UI** 순서를 권장합니다.

| 경로 | 주요 내용 |
| :--- | :--- |
| [Character/](https://github.com/RyuJinYeong/Portfolio_Project/tree/main/Character) | 캐릭터, 전투 처리, 장비, 스킬, 특성 |
| [ScriptableObject/Script/](https://github.com/RyuJinYeong/Portfolio_Project/tree/main/ScriptableObject/Script) | 콘텐츠 정의 및 관련 데이터 타입 |
| [Player/](https://github.com/RyuJinYeong/Portfolio_Project/tree/main/Player) | 플레이어 데이터와 저장용 DTO·매핑 |
| [Quest/](https://github.com/RyuJinYeong/Portfolio_Project/tree/main/Quest) | 의뢰와 원정 진행 |
| [GameManager/](https://github.com/RyuJinYeong/Portfolio_Project/tree/main/GameManager) | 게임·스테이지 관리 및 전투 연출 |
| [UIManager/](https://github.com/RyuJinYeong/Portfolio_Project/tree/main/UIManager) | 전투·편성·원정 UI와 게임 상태 연결 |

*코드 탐색 링크는 `main` 브랜치를 기준으로 작성했습니다. 최신 개발 데모와 공개 코드의 구현 범위는 다를 수 있습니다.*

## 개발 현황

**데모에서 구현한 핵심 흐름**

- 용병 관리, 특성·스킬 확인 및 장비 구성
- 원정 파티 편성과 32칸 전장 이동
- 원정 경로와 사건 선택
- 공격·대응 큐, 경로 차단, 방향 기반 광역기와 상태이상 연계
- 전장 오브젝트, 덫 설치, 넉백 및 충돌 처리
- 전리품 획득과 캐릭터 성장
- 탐욕 던전의 층 진행·보상 선택·귀환
- 재료 성질을 활용한 장비 제작·자유 연금, 시설 관리와 반복 파견
- 멀티플레이를 통한 공동 원정

**기획 확정 · 구현 예정**

- 돌격·수비·포격·교란·지원의 전술 패턴 5종과 캐릭터 성향을 결합한 AI
- 출발 전 수동 / 지휘형 전투 선택과 단원별 전술 설정
- 지휘형 전투에서 라운드당 2회의 개입권으로 공격·대응 계획 수정

전술 패턴과 지휘형 자동 전투는 현재 구현 완료 기능에 포함하지 않습니다.

**검증 및 개선 목표**

- 추가 지역·적·장비·스킬·사건 콘텐츠 확장
- 외부 플레이 테스트를 통한 규칙 이해도와 난이도 검증
- UI, 초반 안내, 전투 모션과 연출 개선
- 협동 플레이의 다양한 상황에 대한 안정성 점검
- 공개 체험판과 Steam 출시 준비

---

<div align="center">

**류진영 · Game Client / Gameplay Programmer**  
[GitHub](https://github.com/RyuJinYeong)

*개발 중인 프로젝트로, 화면과 세부 기능은 변경될 수 있습니다.*

</div>
