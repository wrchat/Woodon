# Karmo.EditorKit

Woodon 0.1.16 부터 들어 있는, 월드와 콘텐츠 프로젝트가 같이 쓰는 에디터 전용 도구 묶음입니다. 런타임 동작은 바꾸지 않습니다 (`KarmoAnchor` 하나만 씬에 남는 컴포넌트이고 로직이 없습니다).

프로젝트 이름이나 콘텐츠를 아는 코드는 이 폴더에 두지 않습니다. 프로젝트마다 다른 것은 "어댑터"(프로필 한 개와 스펙 에셋)로 선언하고, 이 킷은 그 선언을 읽어 실행합니다.

## 구성

| 폴더 | 어셈블리 | 하는 일 |
| --- | --- | --- |
| `Attributes` | `Karmo.EditorKit.Attributes` | `[InspectorGroup]`, `[InspectorReadOnly]`. `Conditional("UNITY_EDITOR")` 라 빌드에서 사라지고 직렬화에 영향이 없습니다 |
| `Runtime` | `Karmo.EditorKit.Runtime` | `KarmoAnchor` (아트가 옮길 위치 표식) |
| `Editor` | `Karmo.EditorKit` | 하이어라키 정리 (`Hierarchy/`), 묶음 인스펙터 (`Inspector/`) |
| `Hub` | `Karmo.EditorKit.Hub` | `Karmo > Content Hub` 창, 환경 점검, 앵커 조회와 복원, 업데이트 4단계 (사전 점검, 백업, 사후 검사, 복원) |
| `Tests` | `Karmo.EditorKit.Hub.Tests` | 킷 자체의 시험. `Karmo > Dev > Run Hub Tests` |

## 앵커

아트가 옮길 수 있는 위치에 `KarmoAnchor` (메뉴 `Karmo/Anchor`) 를 붙이고 `kind` 와 `index` 를 정합니다. 코드와 도구는 오브젝트 이름이 아니라 이 컴포넌트로 찾으므로, 아트가 이름을 바꾸거나 계층을 옮겨도 조회가 깨지지 않습니다.

- ID 는 `kind#index`. 같은 메이저 버전 안에서는 바꾸지 않고 추가만 합니다
- 쓰지 않게 되면 지우지 않고 `retired` 를 켭니다. 조회와 복원에서 빠집니다
- 업데이트가 앵커를 지우거나 다시 만들면 안 됩니다. 프리팹 인스턴스의 위치 오버라이드는 오브젝트가 프리팹 안에서 정체성을 유지할 때만 남습니다
- 조회는 `KarmoAnchors.Find(root, kind, index)`. 컴포넌트, 이름 템플릿, 경로 순으로 찾고 중복은 `duplicates` 에 담습니다

## 인스펙터 묶음

```csharp
using Karmo.EditorKit;

[InspectorGroup("화면")] public Image[] bars;
[InspectorGroup("진행", openByDefault: false)] public int round;
[InspectorReadOnly(playModeOnly: true)] public int score;
```

`Karmo.EditorKit.Inspector.GroupedInspector` 를 상속한 인스펙터에서만 읽힙니다. 다른 인스펙터에서는 속성이 무시됩니다.

## 하이어라키 정리

`HierarchyLayoutSpec` 에셋 (`Create > Karmo > Hierarchy Layout Spec`) 하나가 폴더, 규칙, 단위(kinds), 대상 에셋을 모두 선언합니다.

- `Karmo/Hierarchy Layout/Plan`: 아무것도 바꾸지 않고 계획 보고서만 씁니다
- `Karmo/Hierarchy Layout/Apply`: 확인 뒤 선택한 대상 하나에 적용합니다
- 배치 실행: `HierarchyLayoutBatch.PlanAll`, `ApplyAll`, `Verify`
- 적용 전후로 fileID 집합과 참조를 비교하고, 두 번 돌려도 결과가 같아야 합니다. 이름 변경은 동작 변경과 다릅니다 (자식 순서와 인덱스를 확인하세요)
- 스펙 오류는 `spec.Validate()` 가 문자열 목록으로 돌려줍니다 (빈 목록이면 사용 가능)

## 허브와 어댑터

프로젝트는 `[KarmoHubProfile]` 을 붙인 정적 메서드 하나로 `KarmoProfile` 을 돌려줍니다. 허브가 리플렉션으로 찾으므로 킷이 프로젝트 이름을 알 필요도, 프로젝트가 킷을 고칠 필요도 없습니다.

```csharp
using Karmo.EditorKit.Hub;

public static class MyHubProfile
{
    [KarmoHubProfile]
    public static KarmoProfile Build()
    {
        var p = new KarmoProfile { title = "My Content Hub" };
        p.environment.unityVersionPrefix = "2022.3";
        p.environment.packages.Add(new PackageRequirement {
            displayName = "Woodon", packageName = "com.wrchat.woodon",
            minInclusive = "0.1.16", maxExclusive = "0.2.0" });
        p.update = new KarmoUpdateProfile {
            versionAssetPath = "Assets/MyContent/PackageVersion.asset",
            setupPrefabPath = "Assets/MyContent/Setup.prefab" };
        p.steps.Add(new HubStep {
            id = "apply", title = "데이터 적용", buttonLabel = "적용",
            safety = HubSafety.Undo,
            check = () => HubCheckResult.Green("준비됨"),
            run = () => HubRunResult.Ok("적용했습니다") });
        return p;
    }
}
```

- 카드 하나는 점검 함수 하나(`check`), 실행 함수 하나(`run`), 도움말 한 줄입니다. 점검은 읽기 전용이어야 합니다
- `safety` 는 카드에 먼저 보입니다: `ReadOnly`, `Undo`, `Backup`, `OwnWindow`, `GitOnly`
- 프로필이 여러 개면 첫 번째의 환경과 업데이트 설정을 쓰고 카드는 합칩니다 (허브 상단에 안내가 뜹니다)
- 점검 결과는 `Green`, `Yellow`, `Red`. 못 돌린 점검은 `Skipped` (노랑, 다른 단계는 막지 않음)

### 기본 환경 점검

`EnvironmentSpec` 이 켜는 항목: Unity 버전, 패키지 버전 범위, 선택 기능 존재, TextMeshPro 기본 자료, 한글 글꼴, Scene Descriptor 존재, `Karmo.EditorKit` 어셈블리 중복, 프로젝트 설정. 각 항목은 `checkTmp` 같은 불리언으로 끌 수 있습니다. 이 도구는 Scene Descriptor 를 추가하지 않습니다.

### 업데이트 4단계

`KarmoUpdate.Preflight`, `Backup`, `PostImportCheck`, `Rollback`. 자동으로 돌지 않고 메뉴 (`Karmo/Update/1~4`) 나 허브 카드로만 실행합니다. 백업은 프로젝트 폴더 안 `Assets` 밖 (`backupRoot`, 기본 `KarmoBackups`) 에 만들며, 상한(`maxBackupBytes`, `maxSceneFiles`)을 넘으면 만들지 않고 알립니다.

## 시험

시험은 `KarmoTestContext` 를 받는 정적 메서드에 `[KarmoTest]` 를 붙여 만듭니다. 러너가 모든 에디터 어셈블리에서 찾으므로 어댑터 자체의 시험을 킷을 건드리지 않고 추가할 수 있습니다.

- 메뉴: `Karmo/Dev/Run Hub Tests`
- 배치: `Karmo.EditorKit.Tests.HubTestRunner.RunAll` 을 `-executeMethod` 로 호출 (컴파일 확인용으로 `CompileProbe` 도 있습니다)

## 이관 이력

0.1.16 에서 비공개 전달 패키지의 `Assets/Karmo.EditorKit` 을 이 폴더로 옮겼습니다. 스크립트 GUID 를 유지해 이미 아트 씬에 걸린 `KarmoAnchor` 참조가 살아 있습니다. 옛 사본이 `Assets/` 에 남아 있으면 같은 어셈블리가 둘이 되어 컴파일되지 않으므로 먼저 치워야 합니다 (허브의 "중복" 점검이 알려 줍니다).
