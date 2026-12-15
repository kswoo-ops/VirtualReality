# 평면도 → 3D 변환 모듈 (FloorPlan) 팀 연동 안내

평면도 이미지(PNG/JPG)에서 벽, 문, 창문, 기둥을 읽어 편집 가능한 3D 벽으로 만들고, 가구를 배치하는 모듈입니다.
코드는 `Assets/FloorPlan/{Runtime,Demo,Editor}`에 있고 네임스페이스는 `FloorPlanVR`입니다.

## 한눈에 보기

| 하는 일 | 위치 |
|---|---|
| 이미지에서 벽/문/창문/기둥 찾기 | `Runtime/RasterWallDetector.cs`, `Runtime/DetectedWallLayout.cs` |
| 문이 없는 방에 문 자동 추가 | `Runtime/RoomReachability.cs` |
| 벽 오브젝트 만들기와 수정 | `Runtime/FloorPlanGenerator.cs`, `Runtime/EditableWall.cs` |
| 바닥, 천장, 조명, 가구, 걷기 | `Demo/FloorPlanDemo.cs` (+ `FloorPlanDemo.PlaySave.cs`) |
| 도면 보정 도구 | Inspector 버튼, `Editor/*` |

## VR 담당: 벽과 가구 수정, 저장

### 벽 수정 API (`EditableWall`)

생성된 벽은 `EditableWall` 컴포넌트가 붙은 오브젝트입니다. 좌표는 평면도 기준 미터 단위(x, y)이고, 월드에서는 y가 z축입니다. 값은 `FloorPlanGenerator` 오브젝트 기준 로컬 좌표입니다.

```csharp
wall.Start, wall.End          // Vector2, 벽 중심선 양 끝
wall.Height, wall.Thickness   // 높이, 두께
wall.Length, wall.WallId
wall.Openings                 // 문/창문 목록 (WallOpening: Center, Width, Sill, Top, IsWindow)

wall.SetEndpoints(newStart, newEnd);   // 양 끝 이동
wall.Translate(new Vector2(0.2f, 0f)); // 통째로 이동
wall.SetDimensions(newHeight, newThickness);
wall.SetSegment(segment, newHeight);   // 벽 전체를 새 값으로 (문/창문 포함)
```

천장 높이는 씬의 `Ceiling` 오브젝트를 위아래로 옮기면 `FloorPlanDemo`가 감지해서 벽 높이와 조명을 함께 바꿉니다.

### Play 중 수정한 내용 저장 (`FloorPlanDemo`)

벽 이동, 천장 높이, 문 위치, 가구 위치를 JSON으로 저장하고 다음 Play 때 자동 복원합니다.

```csharp
var demo = FindFirstObjectByType<FloorPlanDemo>();
demo.SaveEdits();          // 지금 상태 저장 (성공하면 true)
demo.DeleteSavedEdits();   // 저장본 삭제
demo.Regenerate();         // 저장본(있으면)을 불러와 다시 생성
bool has = demo.HasSavedEdits;
string where = demo.SavedEditsPath;   // Application.persistentDataPath/FloorPlanSaves/ 아래
```

- Inspector의 `Load Saved Edits`(기본 켜짐)는 시작할 때 저장본을 불러옵니다. `Save Edits On Exit`를 켜면 종료할 때 자동 저장합니다.
- 키보드: **F5** 저장, **F9** 저장본 삭제, **Tab** 전체 보기, **H** 도움말, **R** 시점 초기화.
- 평면도 이름, 크기, 축척이 달라지면 저장본은 무시하고 새로 만듭니다.
- 저장본에는 가구 종류와 위치/회전/크기도 들어갑니다. 가구 개수나 종류가 달라지면 가구 부분만 건너뜁니다.

### 가구 잡기와 바닥 붙이기

`FloorPlanDemo`가 만든 모든 가구에 `FurnitureFloorSnapper`가 자동으로 붙습니다(`Make Furniture Grabbable`). 의자는 방향 없는 둥근 스툴입니다.
가구는 벽을 통과하지 못하고, 벽 15cm 안으로 가면 벽에 붙습니다(25cm 넘게 떼면 떨어짐). 소파와 카운터는 등이 벽 쪽으로 돌아갑니다. 계산은 `Scripts/FurnitureWallGuard.cs`, 거리는 `Snap Distance From Wall`로 조절합니다.

## UI 담당: 이미지에서 자동 변환

`FloorPlanGenerator`의 함수 둘 중 하나를 부르면 됩니다. 둘 다 문, 창문, 기둥, 문 없는 방의 자동 문까지 처리한 벽을 돌려줍니다.

```csharp
var generator = GetComponent<FloorPlanGenerator>();
byte[] png = File.ReadAllBytes(path);

// (1) 축척을 모를 때: 벽 두께로 크기를 추정합니다. 추정값은 metersPerPixel로 돌려줍니다.
IReadOnlyList<EditableWall> walls = generator.GenerateAutomatically(png, out float metersPerPixel, wallHeight: 2.8f);

// (2) 실제 길이를 알 때: 도면의 치수선 양 끝 픽셀과 실제 길이(m)를 줍니다.
//     픽셀 좌표는 이미지 왼쪽 아래가 (0, 0)입니다.
walls = generator.Generate(png, new Vector2(862, 3381), new Vector2(2213, 3381), 7.122f, 2.8f);
```

- 이미지를 읽을 수 없거나 벽을 못 찾으면 예외(`ArgumentException`, `InvalidOperationException`)가 납니다. 메시지를 그대로 보여 주면 됩니다.
- 바닥, 천장, 조명, 가구, 걷기까지 한 번에 만드는 것은 `FloorPlanDemo`입니다. 지금은 Inspector에서 평면도 `Texture2D`를 지정하는 방식이라, 런타임에 받은 이미지를 `FloorPlanDemo`에 바로 넣는 함수는 아직 없습니다. 필요하면 알려 주세요.

## 플레이 화면 UI

화면은 모두 코드로 만듭니다. 색, 글꼴, 패널, 버튼 모양은 `Demo/UiKit.cs` 한 곳에서, 아이콘은 `Demo/UiIcons.cs`에서 정합니다.
`Scripts/FurnitureMenuUI.cs`의 `Catalog`에 줄을 추가하면 가구 카드가 늘어납니다(사진은 자동으로 만들어집니다).
글꼴은 Pretendard(SIL OFL, `Fonts/Pretendard-OFL.txt`)입니다. **M**은 메뉴, **/**는 도움말입니다.

## 플레이 중 가구 편집 (도면 위에서)

3D 생성 뒤 가구 메뉴 위쪽의 도면 아이콘이나 **F** 키로 엽니다. 코드에서는 `RuntimeFurnitureEditor.Open()`입니다.

1. 종류를 고르고 도면에서 가구 하나를 그림보다 조금 크게 드래그합니다.
2. `같은 모양 찾기`로 같은 모양을 모두 찾고, 잘못된 것은 골라 `삭제`로 지웁니다.
3. `방에 적용`을 누르면 3D 가구에 반영됩니다. `취소`는 바꾼 내용을 버립니다.

## 플레이 중 시점 전환

가구 메뉴 위쪽의 눈 아이콘이나 **Tab** 키로 위에서 내려다봅니다. 코드에서는 `FloorPlanDemo.Current.ToggleOverview()`입니다.
드래그는 회전, 오른쪽 드래그는 이동, 휠은 확대, **T**는 바로 위, **R**은 처음 시점, **Tab**은 돌아가기입니다.
XR 시뮬레이터의 Tab(장치 순환)은 꺼집니다. `[`, `]`, **H**로 왼손, 오른손, 머리를 고를 수 있습니다.

## 플레이 중 벽과 천장 움직이기

가구 메뉴 위쪽의 벽 아이콘이나 **G** 키로 켜고 끕니다. 코드에서는 `FloorPlanDemo.Current.RoomEditor.SetActive(true)`입니다.

- 벽: 잡아서 옆으로 밉니다(5cm 단위). 이어진 벽, 바닥, 천장, 조명이 따라옵니다. 잡은 채 휠을 돌리면 5cm씩 움직입니다.
- 천장: 잡아서 위아래로 옮기거나 위쪽 바의 화살표, **Page Up**/**Page Down**을 씁니다. 벽 높이도 함께 바뀝니다(최저 2.1m, 최고 6m).
- 위쪽 바의 `되돌리기`는 한 단계, `처음 상태로`는 처음 만든 상태로 되돌립니다. 켜져 있는 동안 가구는 잡히지 않습니다.

## 도면 보정 도구 (Inspector)

- **도면에서 가구 배치**: 가구 하나를 영역으로 표시한 뒤 "같은 모양 모두 찾기"로 같은 기호를 전부 찾습니다. "확인·수정" 탭에서 도면 위 번호 상자로 선택, 삭제, 이동합니다.
- **벽 검출 결과 확인·보정**: 찾은 벽을 눈으로 확인하고 고칩니다.
- 메뉴 `Tools > Floor Plan VR`: `Run Submission Checks`, `Check Saved Edits (Cafe Plan)`, `Check Doors Pass (Cafe Plan)`

## 인식 범위와 한계

- 가로/세로 벽, 3도 이상 기울어진 대각선 벽(문/창문은 없음), 둥근 모서리 벽
- 문(여닫이, 양여닫이, 접이/미닫이는 통과 가능한 출입구), 창문(바깥 벽의 선이 있는 틈, 아래 0.9m와 위 2.1m 위는 벽), 해치 기둥
- 문을 못 찾아 갇힌 방은 자동으로 출입구를 냅니다(Console에 노란 경고).
- 얇은 선만으로 그린 벽(예: 대각선), 계단, 기울어진 사진은 인식하지 못합니다.
- 방 이름 상자가 벽에 걸치면 오인식될 수 있으니 벽에서 떼어 두세요.

## UI 연동용 런타임 API (추가)

- `FloorPlanDemo.BuildFromImage(generator, imageBytes, 2.8f)`: 이미지 바이트만으로 벽·문·창·바닥·천장·조명까지 한 번에 생성합니다. `FloorPlanUI.Generate3D()`가 이 함수를 사용합니다.
- `FloorPlanDemo.Current`: 가장 최근에 만든 데모 인스턴스. `WallCount`로 벽 개수를 확인할 수 있습니다.
- `FloorPlanDemo.Current.SpawnFurniture(DemoFurniture.Kind.Chair/Table/Counter/Sofa)`: 방문자 앞 1.2 m(도면 밖이면 가장 큰 공간 중앙)에 가구 생성. `FurnitureSnapper`로 잡기·바닥 붙이기가 가능합니다.
- `FurnitureMenuUI`가 `furniturePanel` 아래 `ChairButton/TableButton/SofaButton/CounterButton` 이름의 버튼을 자동으로 연결하므로 씬 수정이 필요 없습니다.
- 주의: `FloorPlanUI`의 이미지 선택은 에디터 전용(`UNITY_EDITOR`)입니다. 빌드에서는 별도 파일 선택 UI가 필요합니다. 의자는 방향 없는 스툴, 소파는 단순 모델입니다.
