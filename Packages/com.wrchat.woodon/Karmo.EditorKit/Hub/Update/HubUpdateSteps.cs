using System.Collections.Generic;
using System.Linq;
using Karmo.EditorKit.Anchors;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Karmo.EditorKit.Hub
{
    // The four update cards. They are generic: everything project-specific comes from the KarmoUpdateProfile.
    public static class HubUpdateSteps
    {
        public static List<HubStep> Build(KarmoUpdateProfile profile)
        {
            var steps = new List<HubStep>
            {
                new HubStep
                {
                    id = "update-prepare",
                    title = "업데이트 전: 점검과 백업",
                    help = "새 패키지를 가져오기 전에 한 번 누르세요. 씬과 프리팹을 백업하고 배치 지점의 위치를 기록합니다.",
                    buttonLabel = "점검하고 백업하기",
                    whatChanges = "백업 폴더(" + profile.backupRoot + ")에 사본이 생깁니다. 프로젝트의 씬과 프리팹은 바뀌지 않습니다.",
                    safety = HubSafety.Backup,
                    confirm = true,
                    needsSafeEditor = false,
                    check = () => KarmoUpdate.Preflight(profile).ToCheckResult("업데이트 준비 상태"),
                    run = () =>
                    {
                        var report = KarmoUpdate.Backup(profile, out string dir);
                        return HubRunResult.FromReport(report, "백업을 마쳤습니다.", "백업하지 못했습니다. 아래 빨간 줄을 먼저 해결하세요.");
                    }
                },
                new HubStep
                {
                    id = "update-verify",
                    title = "업데이트 후: 확인과 위치 복원",
                    help = "패키지를 가져온 뒤 누르세요. 바뀐 점을 보여 주고, 배치 지점이 옮겨졌으면 기록대로 되돌립니다.",
                    buttonLabel = "확인하고 위치 복원하기",
                    whatChanges = "기록과 다른 배치 지점의 위치만 되돌립니다. 열린 씬은 저장하지 않으니 확인한 뒤 직접 저장하세요.",
                    safety = HubSafety.Undo,
                    confirm = true,
                    check = () =>
                    {
                        var state = UpdateState.Load(profile);
                        var version = KarmoPackageVersion.Load(profile.versionAssetPath);
                        string installed = version != null ? version.Version.ToString() : "알 수 없음";
                        string backup = string.IsNullOrEmpty(state.lastBackup) ? "백업 기록 없음" : "마지막 백업 " + state.lastBackup;
                        return state.hasFrom
                            ? HubCheckResult.Yellow("백업 후 아직 확인하지 않았습니다 (설치된 버전 " + installed + ", " + backup + "). 패키지를 가져왔다면 버튼을 누르세요.")
                            : HubCheckResult.Green("현재 버전 " + installed + ", " + backup + ".");
                    },
                    run = () => HubRunResult.FromReport(KarmoUpdate.PostImportCheck(profile), "업데이트 확인을 마쳤습니다.", "확인 중 문제가 있습니다. 빨간 줄을 읽고 필요하면 '되돌리기'를 누르세요.")
                },
                new HubStep
                {
                    id = "update-rollback",
                    title = "업데이트 되돌리기",
                    help = "업데이트 뒤 문제가 생겼을 때 가장 최근 백업으로 씬과 프리팹 파일을 되돌립니다.",
                    buttonLabel = "가장 최근 백업으로 되돌리기",
                    whatChanges = "백업한 씬과 프리팹 파일이 그 시점으로 덮어써집니다. 덮어쓰기 직전 상태도 백업 폴더에 따로 보관합니다.",
                    safety = HubSafety.Backup,
                    confirm = true,
                    needsSafeEditor = false,
                    check = () =>
                    {
                        var backups = KarmoUpdate.ListBackups(profile);
                        return backups.Count == 0
                            ? HubCheckResult.Yellow("되돌릴 백업이 없습니다. 업데이트 전에 '점검과 백업'을 누르세요.")
                            : HubCheckResult.Green("백업 " + backups.Count + "개. 가장 최근: " + System.IO.Path.GetFileName(backups[0]));
                    },
                    run = () => HubRunResult.FromReport(KarmoUpdate.Rollback(profile), "되돌렸습니다.", "되돌리지 못했습니다.")
                }
            };
            if (!string.IsNullOrEmpty(profile.setupPrefabPath))
                steps.Add(new HubStep
                {
                    id = "update-relink",
                    title = "언팩한 배치 다시 연결",
                    help = "배치한 오브젝트를 Unpack Prefab 했다면 업데이트가 닿지 않습니다. 선택한 오브젝트를 새 프리팹에 다시 연결하고 위치와 직접 만든 오브젝트를 옮깁니다.",
                    buttonLabel = "선택한 배치를 새 버전에 연결하기",
                    whatChanges = "새 인스턴스를 하나 만들고 위치를 입힙니다. 기존 오브젝트는 지우지 않고 꺼서 이름만 바꿉니다 (Ctrl+Z 가능).",
                    safety = HubSafety.Undo,
                    confirm = true,
                    check = () =>
                    {
                        var found = new List<GameObject>();
                        for (int i = 0; i < SceneManager.sceneCount; i++)
                            if (SceneManager.GetSceneAt(i).isLoaded) found.AddRange(AnchorRelink.FindUnpacked(SceneManager.GetSceneAt(i).GetRootGameObjects()));
                        return found.Count == 0
                            ? HubCheckResult.Green("언팩된 배치가 없습니다. 보통은 그대로 두면 됩니다.")
                            : HubCheckResult.Yellow("언팩된 배치 " + found.Count + "개: " + string.Join(", ", found.Select(g => g.name)) + ". 하이어라키에서 하나를 선택하고 버튼을 누르세요.");
                    },
                    run = () =>
                    {
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(profile.setupPrefabPath);
                        var target = Selection.activeGameObject;
                        if (target != null && !target.scene.IsValid()) target = null;
                        if (target == null) return HubRunResult.Fail("하이어라키에서 언팩한 배치 오브젝트를 먼저 선택하세요.", "선택한 뒤 다시 누르세요.");
                        return HubRunResult.FromReport(AnchorRelink.Relink(target, prefab), "다시 연결했습니다.", "연결하지 못했습니다.");
                    }
                });
            return steps;
        }
    }

    // Menu entries for the update flow. Explicit only; each states what it will do before it does it.
    public static class KarmoUpdateMenu
    {
        private static KarmoUpdateProfile Profile()
        {
            var profile = HubRegistry.Profile.update;
            if (profile == null) EditorUtility.DisplayDialog("Karmo Update", "이 프로젝트에는 업데이트 설정이 없습니다.", "확인");
            return profile;
        }

        private static void Show(string title, HubReport report)
        {
            Debug.Log("[KarmoUpdate] " + title + "\n" + report.ToText());
            string text = report.ToText();
            EditorUtility.DisplayDialog(title, text.Length > 1200 ? text.Substring(0, 1200) + "\n... (전체는 Console)" : text, "확인");
        }

        [MenuItem("Karmo/Update/1 Preflight")]
        public static void Preflight()
        {
            var profile = Profile();
            if (profile != null) Show("업데이트 점검", KarmoUpdate.Preflight(profile));
        }

        [MenuItem("Karmo/Update/2 Backup")]
        public static void Backup()
        {
            var profile = Profile();
            if (profile == null) return;
            if (!EditorUtility.DisplayDialog("업데이트 전 백업", "씬과 프리팹을 '" + profile.backupRoot + "' 폴더에 복사하고 배치 지점 위치를 기록합니다. 프로젝트 파일은 바뀌지 않습니다.", "백업", "취소")) return;
            Show("업데이트 전 백업", KarmoUpdate.Backup(profile, out string dir));
        }

        [MenuItem("Karmo/Update/3 Post Import Check")]
        public static void PostImportCheck()
        {
            var profile = Profile();
            if (profile == null) return;
            if (!EditorUtility.DisplayDialog("업데이트 후 확인", "배치 지점 위치가 백업 때와 다르면 기록대로 되돌립니다. 열린 씬은 저장하지 않습니다.", "확인", "취소")) return;
            Show("업데이트 후 확인", KarmoUpdate.PostImportCheck(profile));
        }

        [MenuItem("Karmo/Update/4 Rollback")]
        public static void Rollback()
        {
            var profile = Profile();
            if (profile == null) return;
            if (!EditorUtility.DisplayDialog("업데이트 되돌리기", "가장 최근 백업의 씬과 프리팹으로 파일을 되돌립니다. 되돌리기 직전 상태도 따로 보관합니다.", "되돌리기", "취소")) return;
            Show("업데이트 되돌리기", KarmoUpdate.Rollback(profile));
        }
    }
}
