# EarthSandbox

**EarthSandbox**는 지형을 바꾸고 천체 충돌부터 해일까지 여러 재해를 한꺼번에 일으킬 수 있는 3D 물리 샌드박스입니다.

![천체 충돌로 강변 마을의 지붕과 나무가 날아오르는 모습](docs/screenshots/impact-debris.webp)

[시작하기](#시작하기) · [물리량 보기](#같은-자리에서-물리-현상-비교하기) · [조작법](#조작법)

| 폭발 | 해일 |
|---|---|
| ![산등성이 위로 솟은 화염구](docs/screenshots/explosion.webp) | ![해안 숲을 덮치는 해일](docs/screenshots/tsunami.webp) |
| **회오리** | **화산 분출** |
| ![호수에서 물보라를 끌어올리는 회오리](docs/screenshots/tornado.webp) | ![산비탈을 타고 흐르는 용암](docs/screenshots/eruption.webp) |
| **천체 충돌 전** | **천체 충돌 후** |
| ![호수와 강변 마을](docs/screenshots/valley.webp) | ![강물이 들어찬 충돌구와 불타는 숲](docs/screenshots/crater.webp) |

## 시작하기

Windows에서 ZIP을 모두 풀고 **EarthSandbox.exe**를 실행하세요.

- **M**에서 지형과 날씨를 설정합니다. 강변 마을은 시드 **1729**, 섬과 해안은 **1733**으로 시작할 수 있습니다.
- 화면 아래에서 도구를 선택하거나 **B**로 실험 목록을 엽니다.
- **Space**로 시간을 멈추고 자유롭게 이동하세요. `[`와 `]`로 1/32배속부터 4배속까지 조절할 수 있습니다.

## 같은 자리에서 물리 현상 비교하기

**Space**로 멈춘 뒤 **Tab** 또는 **F2~F9**로 보기를 전환하세요.

| F2 · 기본 화면 | F3 · 표면 온도 | F4 · 공기 압력파 | F5 · 지반 진동 |
|---|---|---|---|
| ![강변의 폭발](docs/screenshots/view-f2.webp) | ![폭발 중심의 고온 영역](docs/screenshots/view-f3.webp) | ![주황색 압축파와 파란색 팽창 영역](docs/screenshots/view-f4.webp) | ![폭발 지점에서 퍼지는 지반 진동](docs/screenshots/view-f5.webp) |
| **F6 · 수심과 물살** | **F7 · 바람** | **F8 · 지형 높이** | **F9 · 침식과 퇴적** |
| ![호수와 강의 수심 분포](docs/screenshots/view-f6.webp) | ![풍속 분포와 풍향 화살표](docs/screenshots/view-f7.webp) | ![유역의 높이와 등고선](docs/screenshots/view-f8.webp) | ![폭발로 파인 지면과 주변 퇴적물](docs/screenshots/view-f9.webp) |

커서를 지면에 올리면 해당 지점의 값이 표시됩니다. **관찰** 도구로 지점을 선택한 뒤 **P**로 계측점을 설치하고 **I**로 시간에 따른 변화를 확인하세요.

## 조작법

| 동작 | 키와 마우스 |
|---|---|
| 이동 | **WASD**로 이동 · **Q / E**로 하강과 상승 · **Shift**로 빠르게, **Ctrl**로 천천히 |
| 둘러보기와 화각 조절 | 오른쪽 버튼 드래그 · **Alt + 휠** |
| 지상 걷기와 시점 고정 | **G**로 걷기 · **F**로 고정 |
| 물체 선택과 추적 | 왼쪽 버튼으로 선택 · **T**로 추적 · **F11**로 천체 추적 |
| 물속 관찰 | **Alt + 클릭**으로 수중 대상 선택 · **C**로 접근하거나 수면 위아래 전환 |
| 도구 사용 | 클릭하거나 드래그 · 휠로 범위 조절 · **Shift + 휠**로 세기 또는 높이 조절 |
| 물체 잡기 | **손**으로 누른 채 드래그 · 휠로 앞뒤 거리 조절 |
| 취소와 중단 | **Esc**로 대기 중인 조작 취소 · **X**로 물이나 용암 등의 추가 공급 중단 |
| 시간 제어 | **Space**로 정지와 재개 · 마침표 키로 1/60초씩 진행 |
| 재생 속도 | `[`로 감속 · `]`로 가속 · `\`로 1배속 복귀 |
| 실험과 날씨 | **B**로 실험 목록 열기 · **V**로 맑음과 폭우 전환 |
| 세계 생성 | **M**으로 설정 열기 · **R**로 현재 세계 초기화 · **N**으로 다음 시드 생성 |
| 화면과 도움말 | **H**로 조작 화면 숨기기 · **F1**로 도움말 열기 |

## 시뮬레이션 범위

금색 경계선 안의 **768 × 768 m** 영역을 편집할 수 있습니다. 대규모 파괴가 겹치면 시뮬레이션이 자동으로 느려질 수 있습니다. 게임 속 수치는 실제 재난 예측에 사용할 수 없습니다.

## Unity에서 실행 및 빌드

Windows에서 **Unity 6.7 LTS (6000.7.0f1)**, Windows 빌드 모듈과 Git LFS가 필요합니다.

1. 저장소를 복제하고 `git lfs pull`로 에셋을 받습니다.
2. Unity에서 `Assets/Scenes/EarthSandbox.unity`를 열고 Play를 누릅니다.
3. 독립 실행본을 만들 때는 이 씬만 빌드 목록에 넣습니다. Windows x86-64, HDRP High Fidelity, DirectX 12, Mono를 선택하고 Development Build를 끕니다.
4. 출력 경로를 `Builds/EarthSandbox-Play/EarthSandbox.exe`로 지정합니다.

PowerShell 7에서 프로젝트 루트를 기준으로 아래 명령을 실행하면 플레이 안내와 이미지를 포함한 ZIP과 SHA-256 체크섬이 생성됩니다. 스크립트는 압축을 새 폴더에 풀어 각 파일을 원본과 비교합니다.

```powershell
.\Tools\PackPlayer.ps1 -Build EarthSandbox-Play
```

안내문과 이미지만 갱신하려면 `-GuideOnly`를 추가하세요. 글꼴과 현장 녹음 자료의 사용 조건은 [고지 폴더](Assets/StreamingAssets/Notices)에 있습니다.

## 기술 문서

- [물리 모델](docs/PHYSICS.md) · [시뮬레이션 구조](docs/TECH.md) · [렌더링과 소리](docs/VISUAL.md)
- [플레이와 조작](docs/PLAY.md) · [성능 측정](docs/PERFORMANCE.md#p57-windows-최종-측정) · [장면별 검증](docs/VALIDATION.md)
- [프로젝트 목표](docs/SPEC.md) · [개발 계획과 현재 상태](docs/PLAN.md) · [참고 자료](docs/REFERENCES.md)
