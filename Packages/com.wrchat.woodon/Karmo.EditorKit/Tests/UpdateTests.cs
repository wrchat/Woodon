using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Karmo.EditorKit.Anchors;
using Karmo.EditorKit.Hub;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Karmo.EditorKit.Tests
{
    public static class UpdateTests
    {
        private static readonly Vector3[] Moved = { new Vector3(10, 1, 0), new Vector3(12, 1, 3), new Vector3(14, 2, 0) };

        private static KarmoUpdateProfile Profile()
        {
            var profile = new KarmoUpdateProfile
            {
                sceneFolders = new[] { Scratch.Folder },
                prefabFolders = new[] { Scratch.Folder },
                excludeFolders = new string[0],
                versionAssetPath = Scratch.Folder + "/PackageVersion.asset",
                backupRoot = Scratch.BackupFolder
            };
            KarmoWriteGuard.Allow(profile.BackupRootFull);
            return profile;
        }

        private static KarmoPackageVersion MakeVersion(string path, int major, int minor, params int[] changelogMinors)
        {
            var version = ScriptableObject.CreateInstance<KarmoPackageVersion>();
            version.schemaMajor = major;
            version.schemaMinor = minor;
            version.label = "시험";
            foreach (int m in changelogMinors)
                version.changelog.Add(new ChangelogEntry { major = 1, minor = m, date = "2026-12-0" + m, lines = new List<string> { "변경 1." + m + " 설명" } });
            AssetDatabase.CreateAsset(version, path);
            return version;
        }

        private static void SetFrom(KarmoUpdateProfile profile, int major, int minor)
        {
            var state = new UpdateState { hasFrom = true, fromMajor = major, fromMinor = minor };
            state.Save(profile);
        }

        [KarmoTest]
        public static void VersionSkippingAppliesMigrationsInOrder(KarmoTestContext t)
        {
            var profile = Profile();
            MakeVersion(profile.versionAssetPath, 1, 3, 1, 2, 3);
            var ran = new List<string>();
            Func<int, string, KarmoMigration> migration = (minor, title) => new KarmoMigration
            {
                major = 1, minor = minor, title = title, run = p => { ran.Add("1." + minor); return MigrationOutcome.Ok("끝"); }
            };
            // declared out of order on purpose: the runner orders by version
            profile.migrations.Add(migration(3, "셋"));
            profile.migrations.Add(migration(1, "하나"));
            profile.migrations.Add(migration(2, "둘"));

            SetFrom(profile, 1, 0);
            var report = KarmoUpdate.PostImportCheck(profile);
            t.True(report.Ok, "1.0 -> 1.3 확인 성공: " + report.ToText());
            t.Equal("1.1,1.2,1.3", string.Join(",", ran), "건너뛴 버전의 마이그레이션을 순서대로 적용");
            t.True(report.lines.Any(l => l.Value.Contains("변경 1.1")) && report.lines.Any(l => l.Value.Contains("변경 1.3")), "변경 기록을 한국어로 보임");
            t.True(UpdateState.Load(profile).hasApplied && UpdateState.Load(profile).appliedMinor == 3 && !UpdateState.Load(profile).hasFrom, "적용 버전 기록, 이전 버전 기록은 비움");

            ran.Clear();
            KarmoUpdate.PostImportCheck(profile);
            t.Equal(0, ran.Count, "같은 패키지를 두 번 가져와도 마이그레이션을 다시 돌리지 않음 (멱등)");

            SetFrom(profile, 1, 2);
            ran.Clear();
            KarmoUpdate.PostImportCheck(profile);
            t.Equal("1.3", string.Join(",", ran), "1.2 에서는 1.3 만 적용");

            SetFrom(profile, 1, 0);
            ran.Clear();
            profile.migrations.RemoveAll(m => m.minor == 2);
            profile.migrations.Add(new KarmoMigration { major = 1, minor = 2, title = "실패", run = p => MigrationOutcome.Fail("일부러 실패") });
            var failed = KarmoUpdate.PostImportCheck(profile);
            t.True(!failed.Ok, "마이그레이션 실패는 빨강");
            t.Equal("1.1", string.Join(",", ran), "실패한 단계 뒤의 마이그레이션은 건너뜀");
            t.True(failed.lines.Any(l => l.Value.Contains("되돌리기")), "실패 때 되돌리기를 안내");
            t.True(!UpdateState.Load(profile).hasApplied || UpdateState.Load(profile).hasFrom, "실패하면 적용 완료로 기록하지 않음");

            profile.migrations.Clear();
            profile.migrations.Add(new KarmoMigration { major = 1, minor = 3, title = "예외", run = p => throw new InvalidOperationException("터짐") });
            SetFrom(profile, 1, 2);
            var thrown = KarmoUpdate.PostImportCheck(profile);
            t.True(!thrown.Ok && thrown.ToText().Contains("터짐"), "마이그레이션이 예외를 던져도 보고로 변환");
        }

        [KarmoTest]
        public static void PostImportWithoutBackupAndMissingVersion(KarmoTestContext t)
        {
            var profile = Profile();
            var report = KarmoUpdate.PostImportCheck(profile);
            t.True(report.Ok && report.lines.Any(l => l.Value.Contains("새 버전 파일을 찾지 못했습니다")), "버전 파일이 없으면 노랑 안내, 예외 없음");
            t.True(report.lines.Any(l => l.Value.Contains("위치 기록이 없습니다")), "위치 기록이 없으면 복원 건너뜀을 알림");
            MakeVersion(profile.versionAssetPath, 1, 1, 1);
            var second = KarmoUpdate.PostImportCheck(profile);
            t.True(second.lines.Any(l => l.Value.Contains("이전 버전을 몰라서")), "이전 버전을 모르면 마이그레이션을 건너뜀");
        }

        [KarmoTest]
        public static void PreflightRefusesUnsavedScenes(KarmoTestContext t)
        {
            var profile = Profile();
            MakeVersion(profile.versionAssetPath, 1, 0, 0);
            var scene = Scratch.NewScene("dirty");
            SceneManager.SetActiveScene(scene);
            new GameObject("changed");
            EditorSceneManager.MarkSceneDirty(scene);
            var report = KarmoUpdate.Preflight(profile);
            t.True(!report.Ok, "저장 안 된 씬이 있으면 거절");
            t.True(report.ToText().Contains("File > Save") && report.ToText().Contains(scene.path), "저장 방법과 씬 이름을 안내");
            var backup = KarmoUpdate.Backup(profile, out string dir);
            t.True(!backup.Ok && dir == null, "저장 안 된 씬이 있으면 백업을 시작하지 않음");
            t.True(!Directory.Exists(profile.BackupRootFull), "거절하면 백업 폴더도 만들지 않음");
            EditorSceneManager.SaveScene(scene);
            var ok = KarmoUpdate.Preflight(profile);
            t.True(ok.Ok, "저장한 뒤에는 통과: " + ok.ToText());
            t.True(ok.lines.Any(l => l.Value.Contains("설치된 버전: 1.0")), "설치된 버전을 보임");
            t.True(!KarmoUpdate.Preflight(new KarmoUpdateProfile { backupRoot = "Assets/B" }).Ok, "잘못된 백업 폴더는 점검에서 빨강");
        }

        [KarmoTest]
        public static void BackupRollbackRoundTrip(KarmoTestContext t)
        {
            var profile = Profile();
            MakeVersion(profile.versionAssetPath, 1, 0, 0);
            string prefab = Scratch.MakeKitPrefab("Kit", 3);
            var scene = Scratch.NewScene("artwork");
            SceneManager.SetActiveScene(scene);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefab), scene);
            for (int i = 1; i <= 3; i++) Scratch.Move(KarmoAnchors.Find(instance.transform, "Slot", i).transform, Moved[i - 1]);
            EditorSceneManager.SaveScene(scene);
            string scenePath = scene.path;
            string shaScene = ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(scenePath));
            string shaPrefab = ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(prefab));

            var backup = KarmoUpdate.Backup(profile, out string dir);
            t.True(backup.Ok && dir != null, "백업 성공: " + backup.ToText());
            if (dir == null) return;
            t.True(File.Exists(Path.Combine(profile.BackupRootFull, ".gitignore")), "백업 폴더가 스스로 git 무시 파일을 가짐");
            t.True(File.Exists(Path.Combine(dir, "manifest.json")) && File.Exists(Path.Combine(dir, "anchors.json")), "목록과 앵커 기록 파일 생성");
            var manifest = JsonUtility.FromJson<BackupManifest>(File.ReadAllText(Path.Combine(dir, "manifest.json")));
            t.True(manifest.files.Any(f => f.assetPath == scenePath) && manifest.files.Any(f => f.assetPath == prefab), "씬과 프리팹이 목록에 있음");
            t.True(File.Exists(Path.Combine(dir, "files", scenePath + ".meta")), "meta 도 백업 (GUID 보존)");
            var anchors = AnchorSnapshotSet.FromJson(File.ReadAllText(Path.Combine(dir, "anchors.json")));
            t.True(anchors != null && anchors.items.Count == 1 && anchors.items[0].anchors.Count == 3, "앵커 3개 위치 기록");
            t.Equal(shaScene, ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(scenePath)), "백업은 프로젝트의 씬을 바꾸지 않음");
            t.Equal(shaPrefab, ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(prefab)), "백업은 프로젝트의 프리팹을 바꾸지 않음");
            t.Equal(1, KarmoUpdate.ListBackups(profile).Count, "백업 목록 1개");

            // The recipient imports a newer package and keeps working.
            Scratch.ReplaceWithNewerVersion(prefab, contents => Scratch.AddSlot(contents.transform.Find("Layout"), 4));
            Scratch.Move(KarmoAnchors.Find(instance.transform, "Slot", 1).transform, new Vector3(99, 9, 9));
            EditorSceneManager.SaveScene(scene);
            t.True(ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(scenePath)) != shaScene && ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(prefab)) != shaPrefab, "준비: 파일이 실제로 바뀜");

            var rollback = KarmoUpdate.Rollback(profile);
            t.True(rollback.Ok, "되돌리기 성공: " + rollback.ToText());
            t.Equal(shaScene, ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(scenePath)), "씬 파일이 백업 시점과 바이트 단위로 같음");
            t.Equal(shaPrefab, ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(prefab)), "프리팹 파일이 백업 시점과 바이트 단위로 같음");
            t.True(Directory.GetDirectories(profile.BackupRootFull, "pre-rollback-*").Length == 1, "되돌리기 직전 상태도 따로 보관");
            t.True(SceneManager.GetSceneByPath(scenePath).isLoaded, "되돌린 뒤 열려 있던 씬을 다시 열어 줌");

            // A damaged backup is refused before anything is touched.
            string damaged = Path.Combine(dir, "files", prefab);
            File.WriteAllText(damaged, "broken");
            string shaBefore = ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(prefab));
            var refused = KarmoUpdate.Rollback(profile, dir);
            t.True(!refused.Ok && refused.ToText().Contains("손상"), "손상된 백업은 거절");
            t.Equal(shaBefore, ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(prefab)), "거절하면 프로젝트 파일을 건드리지 않음");
            t.True(!KarmoUpdate.Rollback(Profile(), Path.Combine(profile.BackupRootFull, "nothing")).Ok, "없는 백업 경로는 예외 없이 빨강으로 보고");
        }

        // The recipient moved anchors, imported a package whose object ids changed, and the scene is closed.
        [KarmoTest]
        public static void PostImportRestoresClosedScene(KarmoTestContext t)
        {
            var profile = Profile();
            MakeVersion(profile.versionAssetPath, 1, 0, 0);
            string prefab = Scratch.MakeKitPrefab("Kit", 3);
            var scene = Scratch.NewScene("closed");
            SceneManager.SetActiveScene(scene);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefab), scene);
            for (int i = 1; i <= 3; i++) Scratch.Move(KarmoAnchors.Find(instance.transform, "Slot", i).transform, Moved[i - 1]);
            EditorSceneManager.SaveScene(scene);
            string scenePath = scene.path;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); // unloads the scratch scene, like closing it in the editor

            var backup = KarmoUpdate.Backup(profile, out string dir);
            t.True(backup.Ok, "닫힌 씬이 있어도 백업 성공: " + backup.ToText());
            t.True(!SceneManager.GetSceneByPath(scenePath).isLoaded, "백업이 열었던 씬을 도로 닫음");

            string rebuilt = Scratch.MakeKitPrefab("KitRebuilt", 4);
            File.Copy(KarmoPaths.Full(rebuilt), KarmoPaths.Full(prefab), true);
            AssetDatabase.ImportAsset(prefab, ImportAssetOptions.ForceUpdate);
            MakeVersion(Scratch.Folder + "/Next.asset", 1, 1, 1);
            File.Copy(KarmoPaths.Full(Scratch.Folder + "/Next.asset"), KarmoPaths.Full(profile.versionAssetPath), true);
            AssetDatabase.ImportAsset(profile.versionAssetPath, ImportAssetOptions.ForceUpdate);

            var report = KarmoUpdate.PostImportCheck(profile);
            t.True(report.Ok, "업데이트 후 확인 성공: " + report.ToText());
            t.True(!SceneManager.GetSceneByPath(scenePath).isLoaded, "확인이 열었던 씬을 도로 닫음");
            var reopened = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            var root = reopened.GetRootGameObjects().First(g => g.name == "Kit");
            for (int i = 1; i <= 3; i++) t.Near(Moved[i - 1], KarmoAnchors.Find(root.transform, "Slot", i).transform.position, "디스크의 씬에서 앵커 " + i + " 위치 유지");
            t.Equal(4, KarmoAnchors.FindAll(root.transform).Count, "새 앵커 포함 4개, 중복 없음");
            t.True(report.lines.Any(l => l.Value.Contains("버전: 1.0 -> 1.1")), "버전 변화를 보임");
            t.Equal(0, KarmoUpdate.PostImportCheck(profile).lines.Count(l => l.Value.Contains("복원한 위치를 저장")), "두 번째 확인은 저장할 변경이 없음 (멱등)");
        }

        // The user's own open scene is restored in memory but never saved by the tool.
        [KarmoTest]
        public static void PostImportDoesNotSaveOpenScene(KarmoTestContext t)
        {
            var profile = Profile();
            MakeVersion(profile.versionAssetPath, 1, 0, 0);
            string prefab = Scratch.MakeKitPrefab("Kit", 3);
            var scene = Scratch.NewScene("open");
            SceneManager.SetActiveScene(scene);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefab), scene);
            for (int i = 1; i <= 3; i++) Scratch.Move(KarmoAnchors.Find(instance.transform, "Slot", i).transform, Moved[i - 1]);
            EditorSceneManager.SaveScene(scene);
            KarmoUpdate.Backup(profile, out string dir);

            // Simulate a lost override directly: reset one anchor to its prefab default in the open scene and save.
            var slot = KarmoAnchors.Find(instance.transform, "Slot", 2).transform;
            PrefabUtility.RevertObjectOverride(slot, InteractionMode.AutomatedAction);
            EditorSceneManager.SaveScene(scene);
            string shaSaved = ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(scene.path));

            var report = KarmoUpdate.PostImportCheck(profile);
            t.Near(Moved[1], KarmoAnchors.Find(instance.transform, "Slot", 2).transform.position, "열린 씬에서 잃은 위치를 복원");
            t.True(scene.isDirty, "복원한 열린 씬은 저장하지 않고 변경됨 표시로 남김");
            t.Equal(shaSaved, ProjectSettingsGuard.Sha256Of(KarmoPaths.Full(scene.path)), "열린 씬의 파일은 자동으로 덮어쓰지 않음");
            t.True(report.lines.Any(l => l.Value.Contains("File > Save")), "저장 방법을 안내");
        }
    }
}
