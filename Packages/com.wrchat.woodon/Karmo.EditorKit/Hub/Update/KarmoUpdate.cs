using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Karmo.EditorKit.Anchors;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Karmo.EditorKit.Hub
{
    // The update flow for a recipient who gets the same package again and again. Every step is an explicit call:
    //   Preflight       -> refuse when unsafe, show the installed version
    //   Backup          -> copy scenes and prefabs, record anchor poses and the old version
    //   (the user imports the package)
    //   PostImportCheck -> migrations in order, restore anchor poses, report what changed
    //   Rollback        -> put the backup back (after backing up the current state)
    // Nothing here runs on import or on open. Files are written only under Assets/ and the declared backup folder.
    public static class KarmoUpdate
    {
        private const string FilesFolder = "files";
        private const string ManifestName = "manifest.json";
        private const string AnchorsName = "anchors.json";

        // ----- Preflight -----

        public static HubReport Preflight(KarmoUpdateProfile profile, bool requireSavedScenes = true)
        {
            var report = HubEditorState.CheckCanChangeAssets(requireSavedScenes);
            string rootProblem = profile.ValidateBackupRoot();
            if (rootProblem != null) report.Add(HubStatus.Red, rootProblem);

            var version = KarmoPackageVersion.Load(profile.versionAssetPath);
            if (version == null)
                report.Add(HubStatus.Yellow, "설치된 버전 파일이 없습니다 (" + profile.versionAssetPath + "). 처음 설치이거나 버전 정보 없이 받은 사본입니다. 백업은 가능합니다.");
            else
            {
                report.Add(HubStatus.Green, "설치된 버전: " + version.Version + (string.IsNullOrEmpty(version.label) ? "" : " (" + version.label + ")") +
                    ". 새 패키지의 버전은 가져온 뒤에 '업데이트 후 확인'에서 비교합니다.");
                var latest = version.changelog.OrderBy(e => e.major).ThenBy(e => e.minor).LastOrDefault();
                if (latest != null && latest.lines.Count > 0)
                    report.Add(HubStatus.Green, "현재 버전의 변경 기록: " + string.Join(" / ", latest.lines));
            }
            var duplicates = HubCheckRunner.Run(EnvironmentChecks.DuplicateKit());
            if (duplicates.status != HubStatus.Green) report.Add(duplicates.status, duplicates.message);
            return report;
        }

        // ----- Backup -----

        public static HubReport Backup(KarmoUpdateProfile profile, out string backupDir)
        {
            backupDir = null;
            var report = Preflight(profile, true);
            if (!report.Ok) return report.Add(HubStatus.Red, "백업을 시작하지 않았습니다. 위 빨간 항목을 해결한 뒤 다시 누르세요. 아무것도 바뀌지 않았습니다.");
            KarmoWriteGuard.Allow(profile.BackupRootFull);

            var scenes = TargetScenes(profile);
            var prefabs = AssetsOf("t:Prefab", profile.prefabFolders, profile.excludeFolders);
            var assetPaths = scenes.Concat(prefabs).Distinct().Where(p => File.Exists(KarmoPaths.Full(p))).ToList();

            long total = 0;
            foreach (string path in assetPaths) total += new FileInfo(KarmoPaths.Full(path)).Length;
            if (total > profile.maxBackupBytes)
                return report.Add(HubStatus.Red, "백업할 파일이 " + total / (1024 * 1024) + "MB 로 상한 " + profile.maxBackupBytes / (1024 * 1024) + "MB 를 넘습니다. 백업 대상 폴더를 줄여야 합니다. 아무것도 바뀌지 않았습니다.");
            try
            {
                string root = Path.GetPathRoot(profile.BackupRootFull);
                long free = new DriveInfo(root).AvailableFreeSpace;
                if (free < total * 2) return report.Add(HubStatus.Red, "디스크 여유 공간이 부족합니다 (필요 약 " + total * 2 / (1024 * 1024) + "MB, 여유 " + free / (1024 * 1024) + "MB). 공간을 확보한 뒤 다시 누르세요.");
            }
            catch (Exception) { report.Add(HubStatus.Yellow, "디스크 여유 공간을 확인하지 못했습니다. 계속합니다."); }

            var version = KarmoPackageVersion.Load(profile.versionAssetPath);
            string dirName = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-v" + (version != null ? version.Version.ToString() : "unknown");
            string dir = Path.Combine(profile.BackupRootFull, dirName);
            for (int n = 2; Directory.Exists(dir); n++) dir = Path.Combine(profile.BackupRootFull, dirName + "-" + n);
            string selfIgnore = Path.Combine(profile.BackupRootFull, ".gitignore");
            if (!File.Exists(selfIgnore)) KarmoWriteGuard.WriteAllText(selfIgnore, "*\n");

            var manifest = new BackupManifest
            {
                createdAt = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss"),
                hasVersion = version != null,
                versionMajor = version != null ? version.schemaMajor : 0,
                versionMinor = version != null ? version.schemaMinor : 0,
                openScenes = HubEditorState.OpenScenePaths()
            };
            int copied = CopyAssets(assetPaths, Path.Combine(dir, FilesFolder), manifest);

            var set = new AnchorSnapshotSet { capturedAt = manifest.createdAt };
            int anchorCount = 0;
            foreach (string scenePath in scenes)
            {
                var data = CaptureScene(scenePath, out string problem);
                if (problem != null) report.Add(HubStatus.Yellow, problem);
                if (data != null && data.anchors.Count > 0) { set.items.Add(data); anchorCount += data.anchors.Count; }
            }
            KarmoWriteGuard.WriteAllText(Path.Combine(dir, AnchorsName), set.ToJson());
            KarmoWriteGuard.WriteAllText(Path.Combine(dir, ManifestName), JsonUtility.ToJson(manifest, true));

            var state = UpdateState.Load(profile);
            state.hasFrom = version != null;
            state.fromMajor = manifest.versionMajor;
            state.fromMinor = manifest.versionMinor;
            state.lastBackup = Path.GetFileName(dir);
            state.settings = ProjectSettingsGuard.Capture();
            state.Save(profile);

            backupDir = dir;
            report.Add(HubStatus.Green, "백업 완료: 파일 " + copied + "개 (" + total / 1024 + "KB) -> " + KarmoPaths.RelativeToProject(dir));
            report.Add(HubStatus.Green, "배치 지점(앵커) " + anchorCount + "개의 위치를 기록했습니다 (씬 " + set.items.Count + "개).");
            report.Add(HubStatus.Green, "다음: 메뉴 Assets > Import Package > Custom Package 로 새 패키지를 가져오세요. 가져온 뒤 '업데이트 후 확인'을 누르세요. 문제가 생기면 '되돌리기'를 누르세요.");
            return report;
        }

        // ----- Post import -----

        public static HubReport PostImportCheck(KarmoUpdateProfile profile)
        {
            var report = HubEditorState.CheckCanChangeAssets(false);
            if (!report.Ok) return report;
            KarmoWriteGuard.Allow(profile.BackupRootFull);
            var state = UpdateState.Load(profile);
            var version = KarmoPackageVersion.Load(profile.versionAssetPath);

            VersionInfo? previous = state.hasFrom ? new VersionInfo(state.fromMajor, state.fromMinor) : (VersionInfo?)null;
            if (version == null)
                report.Add(HubStatus.Yellow, "새 버전 파일을 찾지 못했습니다 (" + profile.versionAssetPath + "). 패키지에서 일부 파일을 빼고 가져왔을 수 있습니다. 다시 가져오며 모든 항목을 선택하세요.");
            else
            {
                report.Add(HubStatus.Green, previous.HasValue
                    ? "버전: " + previous.Value + " -> " + version.Version + (previous.Value == version.Version ? " (같은 버전을 다시 가져옴: 변경 없음)" : "")
                    : "버전: " + version.Version + " (이전 버전 기록이 없습니다. 업데이트 전에 '점검과 백업'을 누르지 않은 것 같습니다)");
                if (previous.HasValue && version.Version < previous.Value)
                    report.Add(HubStatus.Yellow, "가져온 패키지(" + version.Version + ")가 설치돼 있던 버전(" + previous.Value + ")보다 낮습니다. 옛 패키지를 가져왔다면 '되돌리기'를 고려하세요.");
                if (previous.HasValue)
                    foreach (var entry in version.EntriesBetween(previous.Value, version.Version))
                        report.Add(HubStatus.Green, "변경 " + entry.major + "." + entry.minor + (string.IsNullOrEmpty(entry.date) ? "" : " (" + entry.date + ")") + ": " + string.Join(" / ", entry.lines));
            }

            if (version != null && previous.HasValue)
            {
                foreach (var migration in profile.migrations.Where(m => m.Version > previous.Value && m.Version <= version.Version).OrderBy(m => m.major).ThenBy(m => m.minor))
                {
                    MigrationOutcome outcome;
                    try { outcome = migration.run == null ? MigrationOutcome.Fail("실행 함수가 없습니다.") : migration.run(profile) ?? MigrationOutcome.Fail("결과가 비었습니다."); }
                    catch (Exception error) { outcome = MigrationOutcome.Fail(HubCheckRunner.First(error.Message)); }
                    report.Add(outcome.ok ? HubStatus.Green : HubStatus.Red, "마이그레이션 " + migration.Version + " " + migration.title + ": " + outcome.message);
                    if (!outcome.ok)
                    {
                        report.Add(HubStatus.Red, "이후 마이그레이션은 건너뛰었습니다. '되돌리기'로 백업 상태로 돌아간 뒤 개발자에게 알리세요.");
                        return report;
                    }
                }
            }
            else if (version != null)
                report.Add(HubStatus.Yellow, "이전 버전을 몰라서 마이그레이션을 건너뛰었습니다.");

            report.Merge(RestoreAnchors(profile, state));

            var changed = ProjectSettingsGuard.Changed(state.settings);
            if (state.settings.Count == 0) report.Add(HubStatus.Yellow, "프로젝트 전역 설정의 기준 기록이 없어 비교하지 못했습니다.");
            else if (changed.Count > 0) report.Add(HubStatus.Yellow, "프로젝트 전역 설정 파일이 백업 이후 바뀌었습니다: " + string.Join(", ", changed) + ". 패키지가 바꾼 것이 아닐 수도 있지만 확인하세요. (이 도구는 전역 설정을 쓰지 않습니다.)");
            else report.Add(HubStatus.Green, "프로젝트 전역 설정(입력축, 레이어, 충돌 행렬 등)은 백업 때와 같습니다.");

            var duplicates = HubCheckRunner.Run(EnvironmentChecks.DuplicateKit());
            report.Add(duplicates.status, duplicates.message);

            if (report.Ok && version != null)
            {
                state.hasFrom = false;
                state.hasApplied = true;
                state.appliedMajor = version.schemaMajor;
                state.appliedMinor = version.schemaMinor;
                state.Save(profile);
            }
            return report;
        }

        private static HubReport RestoreAnchors(KarmoUpdateProfile profile, UpdateState state)
        {
            var report = new HubReport();
            string anchorsFile = string.IsNullOrEmpty(state.lastBackup) ? null : Path.Combine(profile.BackupRootFull, state.lastBackup, AnchorsName);
            if (anchorsFile == null || !File.Exists(anchorsFile))
                return report.Add(HubStatus.Yellow, "복원할 위치 기록이 없습니다 (업데이트 전에 '점검과 백업'을 누르지 않았습니다). 위치 복원은 건너뛰었습니다.");
            var set = AnchorSnapshotSet.FromJson(File.ReadAllText(anchorsFile));
            if (set == null) return report.Add(HubStatus.Yellow, "위치 기록 파일을 읽지 못했습니다 (" + state.lastBackup + "). 위치 복원은 건너뛰었습니다.");
            if (set.items.Count == 0) return report.Add(HubStatus.Green, "백업 때 기록된 배치 지점이 없어 복원할 것이 없습니다.");

            foreach (var item in set.items)
            {
                try
                {
                    var scene = SceneManager.GetSceneByPath(item.source);
                    bool openedByTool = false;
                    if (!scene.isLoaded)
                    {
                        if (!File.Exists(KarmoPaths.Full(item.source))) { report.Add(HubStatus.Yellow, "씬이 없어졌습니다: " + item.source + " (위치 복원 건너뜀)"); continue; }
                        scene = EditorSceneManager.OpenScene(item.source, OpenSceneMode.Additive);
                        openedByTool = true;
                    }
                    var result = AnchorSnapshot.Restore(scene.GetRootGameObjects(), item);
                    report.Merge(result.ToHubReport(item.source));
                    if (openedByTool)
                    {
                        if (result.Changed > 0)
                        {
                            EditorSceneManager.SaveScene(scene);
                            report.Add(HubStatus.Green, item.source + ": 복원한 위치를 저장했습니다 (백업 폴더에 원본이 있습니다).");
                        }
                        EditorSceneManager.CloseScene(scene, true);
                    }
                    else if (result.Changed > 0)
                        report.Add(HubStatus.Yellow, item.source + ": 열려 있는 씬이라 자동 저장하지 않았습니다. 확인한 뒤 File > Save (Ctrl+S) 로 저장하세요.");
                }
                catch (Exception error)
                {
                    report.Add(HubStatus.Yellow, item.source + ": 위치 복원 중 오류로 건너뜀 (" + HubCheckRunner.First(error.Message) + ")");
                }
            }
            return report;
        }

        // ----- Rollback -----

        public static List<string> ListBackups(KarmoUpdateProfile profile)
        {
            string root = profile.BackupRootFull;
            if (!Directory.Exists(root)) return new List<string>();
            return Directory.GetDirectories(root).Where(d => File.Exists(Path.Combine(d, ManifestName)) && !Path.GetFileName(d).StartsWith("pre-rollback"))
                .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal).ToList();
        }

        public static HubReport Rollback(KarmoUpdateProfile profile, string backupDir = null)
        {
            var report = HubEditorState.CheckCanChangeAssets(true);
            if (!report.Ok) return report.Add(HubStatus.Red, "되돌리기를 시작하지 않았습니다. 아무것도 바뀌지 않았습니다.");
            KarmoWriteGuard.Allow(profile.BackupRootFull);
            string dir = backupDir ?? ListBackups(profile).FirstOrDefault();
            if (dir == null) return report.Add(HubStatus.Red, "되돌릴 백업이 없습니다 (" + profile.backupRoot + "). 업데이트 전에 '점검과 백업'을 누르지 않았다면 되돌릴 수 없습니다. 프로젝트의 Git 기록을 확인하세요.");

            BackupManifest manifest;
            try { manifest = JsonUtility.FromJson<BackupManifest>(File.ReadAllText(Path.Combine(dir, ManifestName))); }
            catch (Exception) { manifest = null; }
            if (manifest == null || manifest.files.Count == 0) return report.Add(HubStatus.Red, "백업 목록 파일이 비었거나 읽을 수 없습니다 (" + Path.GetFileName(dir) + "). 아무것도 바꾸지 않았습니다.");

            foreach (var file in manifest.files)
            {
                string copy = Path.Combine(dir, FilesFolder, file.assetPath);
                string sha = ProjectSettingsGuard.Sha256Of(copy);
                if (sha != file.sha256)
                    return report.Add(HubStatus.Red, "백업 파일이 없거나 손상됐습니다: " + file.assetPath + ". 되돌리기를 중단했습니다. 아무것도 바꾸지 않았습니다.");
            }

            string safety = Path.Combine(profile.BackupRootFull, "pre-rollback-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var safetyManifest = new BackupManifest { createdAt = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss") };
            CopyAssets(manifest.files.Select(f => f.assetPath).Where(p => File.Exists(KarmoPaths.Full(p))).ToList(), Path.Combine(safety, FilesFolder), safetyManifest);
            KarmoWriteGuard.WriteAllText(Path.Combine(safety, ManifestName), JsonUtility.ToJson(safetyManifest, true));

            var open = HubEditorState.OpenScenePaths();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            int restored = 0;
            foreach (var file in manifest.files)
            {
                string target = KarmoPaths.Full(file.assetPath);
                KarmoWriteGuard.Copy(Path.Combine(dir, FilesFolder, file.assetPath), target, true);
                string meta = Path.Combine(dir, FilesFolder, file.assetPath + ".meta");
                if (File.Exists(meta)) KarmoWriteGuard.Copy(meta, target + ".meta", true);
                restored++;
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            bool first = true;
            foreach (string scenePath in open.Concat(manifest.openScenes).Distinct())
            {
                if (!File.Exists(KarmoPaths.Full(scenePath))) continue;
                EditorSceneManager.OpenScene(scenePath, first ? OpenSceneMode.Single : OpenSceneMode.Additive);
                first = false;
            }
            report.Add(HubStatus.Green, "되돌리기 완료: 파일 " + restored + "개를 " + Path.GetFileName(dir) + " 시점으로 복원했습니다.");
            report.Add(HubStatus.Green, "되돌리기 직전 상태도 " + KarmoPaths.RelativeToProject(safety) + " 에 따로 보관했습니다.");
            report.Add(HubStatus.Yellow, "패키지를 가져오며 새로 생긴 파일은 지우지 않았습니다. 필요하면 Project 창에서 직접 삭제하세요.");

            var state = UpdateState.Load(profile);
            state.hasFrom = false;
            state.hasApplied = manifest.hasVersion;
            state.appliedMajor = manifest.versionMajor;
            state.appliedMinor = manifest.versionMinor;
            state.Save(profile);
            return report;
        }

        // ----- helpers -----

        public static List<string> TargetScenes(KarmoUpdateProfile profile)
        {
            var scenes = AssetsOf("t:Scene", profile.sceneFolders, profile.excludeFolders);
            foreach (string open in HubEditorState.OpenScenePaths())
                if (open.StartsWith("Assets/", StringComparison.Ordinal) && !IsExcluded(open, profile.excludeFolders)) scenes.Add(open);
            scenes = scenes.Distinct().ToList();
            return scenes.Count > profile.maxSceneFiles ? scenes.Take(profile.maxSceneFiles).ToList() : scenes;
        }

        public static List<string> AssetsOf(string filter, string[] folders, string[] exclude)
        {
            var result = new List<string>();
            var existing = (folders ?? new string[0]).Where(AssetDatabase.IsValidFolder).ToArray();
            if (existing.Length == 0) return result;
            foreach (string guid in AssetDatabase.FindAssets(filter, existing))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.StartsWith("Assets/", StringComparison.Ordinal) && !IsExcluded(path, exclude)) result.Add(path);
            }
            return result.Distinct().ToList();
        }

        private static bool IsExcluded(string path, string[] exclude)
        {
            if (exclude == null) return false;
            foreach (string folder in exclude)
                if (path.Equals(folder, StringComparison.Ordinal) || path.StartsWith(folder + "/", StringComparison.Ordinal)) return true;
            return false;
        }

        private static int CopyAssets(List<string> assetPaths, string destinationFiles, BackupManifest manifest)
        {
            int count = 0;
            foreach (string path in assetPaths)
            {
                string source = KarmoPaths.Full(path);
                if (!File.Exists(source)) continue;
                string target = Path.Combine(destinationFiles, path);
                KarmoWriteGuard.Copy(source, target, false);
                if (File.Exists(source + ".meta")) KarmoWriteGuard.Copy(source + ".meta", target + ".meta", false);
                manifest.files.Add(new BackupFile { assetPath = path, size = new FileInfo(source).Length, sha256 = ProjectSettingsGuard.Sha256Of(target) });
                count++;
            }
            return count;
        }

        private static AnchorSnapshotData CaptureScene(string scenePath, out string problem)
        {
            problem = null;
            try
            {
                var scene = SceneManager.GetSceneByPath(scenePath);
                bool opened = false;
                if (!scene.isLoaded)
                {
                    if (!MayHoldAnchors(scenePath)) return null;
                    scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                    opened = true;
                }
                var data = AnchorSnapshot.Capture(scene.GetRootGameObjects(), scenePath);
                if (opened) EditorSceneManager.CloseScene(scene, true);
                return data;
            }
            catch (Exception error)
            {
                problem = scenePath + ": 앵커 위치를 기록하지 못했습니다 (" + HubCheckRunner.First(error.Message) + "). 파일 백업은 됐습니다.";
                return null;
            }
        }

        // A scene can hold an anchor only if it has the component itself or a prefab instance (whose anchors are
        // stored as overrides). Anything else is skipped without being opened.
        private static string anchorGuid;
        private static bool MayHoldAnchors(string scenePath)
        {
            try
            {
                if (anchorGuid == null)
                {
                    anchorGuid = "";
                    foreach (string guid in AssetDatabase.FindAssets("KarmoAnchor t:MonoScript"))
                        if (Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(guid)) == "KarmoAnchor") anchorGuid = guid;
                }
                string text = File.ReadAllText(KarmoPaths.Full(scenePath));
                return text.Contains("m_SourcePrefab") || (anchorGuid.Length > 0 && text.Contains(anchorGuid));
            }
            catch (Exception) { return true; }
        }
    }
}
