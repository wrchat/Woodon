using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Karmo.EditorKit.Hub;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Karmo.EditorKit.Tests
{
    // Environment variants of a recipient project. Each test says in its name whether the variant is built for real
    // in this project or simulated through a replaceable probe. Variants that cannot be built are reported NOTSETUP.
    public static class EnvironmentTests
    {
        private const string TmpSettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";

        // REAL: remove (or find already missing) TMP Settings in this project, check, fix with the real importer.
        [KarmoTest]
        public static void TmpEssentialsMissingReal(KarmoTestContext t)
        {
            var initial = TmpEssentials.RealProbe();
            if (!initial.packagePresent) { t.NotSetUp("TextMeshPro 패키지가 이 프로젝트에 없음"); return; }
            KarmoWriteGuard.Allow(KarmoPaths.Full("KarmoBackups"));
            string aside = KarmoPaths.Full(Scratch.BackupFolder + "/tmp-aside/TMP Settings.asset");
            bool hadSettings = File.Exists(KarmoPaths.Full(TmpSettingsPath));
            try
            {
                if (hadSettings)
                {
                    KarmoWriteGuard.Move(KarmoPaths.Full(TmpSettingsPath), aside);
                    KarmoWriteGuard.Move(KarmoPaths.Full(TmpSettingsPath + ".meta"), aside + ".meta");
                    AssetDatabase.Refresh();
                }
                t.Note("시작 상태: TMP Settings " + (hadSettings ? "있었음 (옆으로 치워 없는 상태를 만듦)" : "원래 없음"));
                var missing = TmpEssentials.RealProbe();
                t.True(!missing.settingsPresent, "준비: TMP Settings 없는 상태");
                var check = TmpEssentials.Check();
                t.Equal(HubStatus.Red, HubCheckRunner.Run(check).status, "TMP 기본 자료 없음은 빨강");
                t.True(!string.IsNullOrEmpty(missing.essentialsPackagePath), "TMP 패키지의 Essentials unitypackage 경로를 찾음");

                var fix = HubCheckRunner.Fix(check);
                t.True(fix.ok, "고치기 성공: " + fix.message);
                AssetDatabase.Refresh();
                var after = TmpEssentials.RealProbe();
                t.True(after.settingsPresent, "가져오기 뒤 TMP Settings 가 생김 (동기 완료)");
                t.True(HubCheckRunner.Run(check).status != HubStatus.Red, "가져온 뒤 점검은 빨강이 아님");
                var again = HubCheckRunner.Fix(check);
                t.True(again.ok && again.message.Contains("이미"), "고치기를 다시 눌러도 변경 없음 (멱등): " + again.message);
            }
            finally
            {
                string current = TmpSettingsPath;
                if (File.Exists(KarmoPaths.Full(current))) AssetDatabase.DeleteAsset(current);
                if (hadSettings && File.Exists(aside))
                {
                    KarmoWriteGuard.Move(aside, KarmoPaths.Full(TmpSettingsPath));
                    if (File.Exists(aside + ".meta")) KarmoWriteGuard.Move(aside + ".meta", KarmoPaths.Full(TmpSettingsPath + ".meta"));
                }
                AssetDatabase.Refresh();
            }
        }

        // SIMULATED: TMP states injected through the probe.
        [KarmoTest]
        public static void TmpEssentialsInjected(KarmoTestContext t)
        {
            var originalProbe = TmpEssentials.Probe;
            var originalImport = TmpEssentials.Import;
            try
            {
                TmpEssentials.Probe = () => new TmpState { packagePresent = false };
                var check = TmpEssentials.Check();
                t.Equal(HubStatus.Red, HubCheckRunner.Run(check).status, "TMP 패키지 없음은 빨강");
                var noPackageFix = HubCheckRunner.Fix(check);
                t.True(!noPackageFix.ok && noPackageFix.message.Contains("Package Manager"), "패키지가 없으면 고치기는 안내와 함께 실패 (예외 없음)");

                int imports = 0;
                bool imported = false;
                TmpEssentials.Probe = () => new TmpState { packagePresent = true, settingsPresent = imported, defaultFontPresent = imported, essentialsPackagePath = "x" };
                TmpEssentials.Import = state => { imports++; imported = true; return true; };
                t.Equal(HubStatus.Red, HubCheckRunner.Run(check).status, "TMP Settings 없음은 빨강");
                var fix = HubCheckRunner.Fix(check);
                t.True(fix.ok && imports == 1, "고치기는 가져오기를 정확히 한 번 호출");
                t.Equal(HubStatus.Green, HubCheckRunner.Run(check).status, "가져온 뒤 초록");
                HubCheckRunner.Fix(check);
                t.Equal(1, imports, "이미 있으면 다시 가져오지 않음 (받는 쪽 자료를 정본으로 유지)");

                TmpEssentials.Probe = () => new TmpState { packagePresent = true, settingsPresent = true, defaultFontPresent = false };
                t.Equal(HubStatus.Yellow, HubCheckRunner.Run(check).status, "기본 글꼴 없음은 노랑");

                TmpEssentials.Probe = () => new TmpState { packagePresent = true };
                TmpEssentials.Import = state => false;
                t.True(!HubCheckRunner.Fix(check).ok, "가져오기를 시작 못 하면 실패로 보고");

                TmpEssentials.Probe = () => throw new NullReferenceException("probe");
                var broken = HubCheckRunner.Run(check);
                t.True(broken.skipped && broken.message.Contains("건너뜁니다"), "probe 가 예외를 던져도 건너뜀 메시지로 변환");
            }
            finally
            {
                TmpEssentials.Probe = originalProbe;
                TmpEssentials.Import = originalImport;
            }
        }

        [KarmoTest]
        public static void PackageVersionRanges(KarmoTestContext t)
        {
            string sdk = KarmoReflect.PackageVersion("com.vrchat.worlds");
            t.Note("읽은 VRChat Worlds SDK 버전: " + (sdk ?? "읽지 못함") + ", Woodon: " + (KarmoReflect.PackageVersion("com.wrchat.woodon") ?? "읽지 못함"));
            if (sdk == null) { t.NotSetUp("이 프로젝트에서 SDK 버전을 읽지 못함"); return; }
            t.Equal(HubStatus.Green, HubCheckRunner.Run(EnvironmentChecks.Package("SDK", "com.vrchat.worlds", "3.0.0", "99.0.0", true)).status, "범위 안은 초록");
            t.Equal(HubStatus.Yellow, HubCheckRunner.Run(EnvironmentChecks.Package("SDK", "com.vrchat.worlds", "99.0.0", "", true)).status, "범위 밖(최소보다 낮음)은 노랑 경고");
            t.Equal(HubStatus.Yellow, HubCheckRunner.Run(EnvironmentChecks.Package("SDK", "com.vrchat.worlds", "", "1.0.0", true)).status, "범위 밖(최대 이상)은 노랑 경고");
            t.Equal(HubStatus.Red, HubCheckRunner.Run(EnvironmentChecks.Package("없는 것", "com.nope.nothing", "1.0.0", "2.0.0", true)).status, "필수 패키지가 없으면 빨강");
            t.Equal(HubStatus.Yellow, HubCheckRunner.Run(EnvironmentChecks.Package("없는 것", "com.nope.nothing", "1.0.0", "2.0.0", false)).status, "선택 패키지가 없으면 노랑");
            t.True(KarmoSemVer.TryParse("1.2.3-beta.1", out int[] a) && a[0] == 1 && a[1] == 2 && a[2] == 3, "프리릴리스 접미사 무시");
            t.True(!KarmoSemVer.TryParse("abc", out int[] b), "해석 불가 버전은 false");
            t.True(!KarmoSemVer.TryParse("", out int[] c), "빈 버전은 false");
            t.True(KarmoSemVer.InRange("0.1.15", "0.1.15", "0.2.0", out bool parsed) && parsed, "하한 포함");
            t.True(!KarmoSemVer.InRange("0.2.0", "0.1.15", "0.2.0", out parsed), "상한 제외");
        }

        // SIMULATED absent type; the REAL recipient-without-USharpVideo run is a separate batch run of this whole suite.
        [KarmoTest]
        public static void OptionalFeatureAbsentSimulated(KarmoTestContext t)
        {
            var absent = HubCheckRunner.Run(EnvironmentChecks.OptionalType("x", "영상 플레이어", "No.Such.Namespace.Player", "안내 문구"));
            t.True(absent.status == HubStatus.Yellow && absent.message.Contains("그 기능만") && absent.message.Contains("안내 문구"), "없는 선택 기능은 노랑이며 나머지는 동작한다고 안내");
            t.Equal(HubStatus.Green, HubCheckRunner.Run(EnvironmentChecks.OptionalType("y", "게임오브젝트", "UnityEngine.GameObject", "")).status, "있는 형식은 초록");
            bool present = KarmoReflect.FindType("UdonSharp.Video.USharpVideoPlayer") != null;
            t.Note("이 실행에서 실제 USharpVideo 형식: " + (present ? "있음" : "없음 (실제 부재 변형)"));
        }

        [KarmoTest]
        public static void KoreanFontCheckReal(KarmoTestContext t)
        {
            var result = HubCheckRunner.Run(EnvironmentChecks.KoreanFont());
            t.Note("한글 글꼴 점검: " + result.status + " / " + result.message);
            t.True(result.status != HubStatus.Red && !result.skipped, "한글 글꼴 점검이 건너뜀 없이 실행됨");
            t.Equal(HubStatus.Green, result.status, "이 프로젝트에는 한글 TMP 글꼴이 있음");
        }

        // SIMULATED duplicates through the replaceable scan.
        [KarmoTest]
        public static void DuplicateKitSimulated(KarmoTestContext t)
        {
            var originalScan = EnvironmentChecks.KitAsmdefScan;
            var originalCount = EnvironmentChecks.KitTypeCount;
            try
            {
                var real = HubCheckRunner.Run(EnvironmentChecks.DuplicateKit());
                t.Equal(HubStatus.Green, real.status, "실제 프로젝트는 사본 1벌 (초록): " + real.message);
                EnvironmentChecks.KitAsmdefScan = () => new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("Karmo.EditorKit", "Assets/A/Karmo.EditorKit.asmdef"),
                    new KeyValuePair<string, string>("Karmo.EditorKit", "Packages/com.x/Karmo.EditorKit.asmdef")
                };
                var dup = HubCheckRunner.Run(EnvironmentChecks.DuplicateKit());
                t.True(dup.status == HubStatus.Red && dup.message.Contains("Assets/A") && dup.message.Contains("Packages/com.x"), "두 곳에 있으면 빨강이며 두 위치를 모두 알림");
                EnvironmentChecks.KitAsmdefScan = () => new List<KeyValuePair<string, string>>();
                EnvironmentChecks.KitTypeCount = () => 2;
                t.Equal(HubStatus.Red, HubCheckRunner.Run(EnvironmentChecks.DuplicateKit()).status, "같은 형식이 두 어셈블리에 있으면 빨강");
                EnvironmentChecks.KitAsmdefScan = () => throw new IOException("scan");
                t.True(HubCheckRunner.Run(EnvironmentChecks.DuplicateKit()).skipped, "스캔이 실패하면 건너뜀");
            }
            finally
            {
                EnvironmentChecks.KitAsmdefScan = originalScan;
                EnvironmentChecks.KitTypeCount = originalCount;
            }
        }

        [KarmoTest]
        public static void SceneDescriptorVariants(KarmoTestContext t)
        {
            var type = KarmoReflect.FindType("VRC.SDK3.Components.VRCSceneDescriptor");
            if (type == null) { t.NotSetUp("VRChat SDK 형식을 찾지 못함"); return; }
            var scene = Scratch.NewScene("descriptor");
            SceneManager.SetActiveScene(scene);
            var check = EnvironmentChecks.SceneDescriptor();
            t.Equal(HubStatus.Yellow, HubCheckRunner.Run(check).status, "Descriptor 없음은 노랑 (월드 씬이 아닐 수 있음)");
            var first = new GameObject("Descriptor A");
            first.AddComponent(type);
            t.Equal(HubStatus.Green, HubCheckRunner.Run(check).status, "하나 있으면 초록");
            var second = new GameObject("Descriptor B");
            second.AddComponent(type);
            t.Equal(HubStatus.Red, HubCheckRunner.Run(check).status, "둘이면 빨강");
            t.Equal(2, UnityEngine.Object.FindObjectsOfType(type, true).Length, "점검은 Descriptor 를 추가하거나 지우지 않음");
        }

        [KarmoTest]
        public static void WriteGuardAndSettingsUntouched(KarmoTestContext t)
        {
            string assets = KarmoWriteGuard.AssetsRoot;
            t.True(KarmoWriteGuard.IsAllowed(Path.Combine(assets, "X/y.txt")), "Assets 안은 허용");
            t.True(!KarmoWriteGuard.IsAllowed(Path.Combine(Path.GetTempPath(), "z.txt")), "임시 폴더는 거부");
            t.True(!KarmoWriteGuard.IsAllowed(Path.Combine(assets, "../Library/z.txt")), "Assets 밖으로 빠지는 .. 경로는 거부");
            t.True(!KarmoWriteGuard.IsAllowed(Path.Combine(KarmoPaths.Full("ProjectSettings"), "InputManager.asset")), "ProjectSettings 에는 쓰지 않음");
            bool refused = false;
            try { KarmoWriteGuard.WriteAllText(Path.Combine(KarmoPaths.Full("ProjectSettings"), "guard-probe.txt"), "x"); }
            catch (UnauthorizedAccessException) { refused = true; }
            t.True(refused && !File.Exists(KarmoPaths.Full("ProjectSettings/guard-probe.txt")), "허용되지 않은 위치에 쓰려 하면 예외를 던지고 파일을 만들지 않음");
            t.True(new KarmoUpdateProfile { backupRoot = "Assets/Backups" }.ValidateBackupRoot() != null, "Assets 안 백업 폴더는 거부");
            t.True(new KarmoUpdateProfile { backupRoot = "../outside" }.ValidateBackupRoot() != null, ".. 백업 폴더는 거부");
            t.True(new KarmoUpdateProfile { backupRoot = "C:/abs" }.ValidateBackupRoot() != null, "절대 경로 백업 폴더는 거부");
            t.True(new KarmoUpdateProfile { backupRoot = "KarmoBackups" }.ValidateBackupRoot() == null, "기본 백업 폴더는 허용");

            var before = ProjectSettingsGuard.Capture();
            t.True(before.Count > 0, "전역 설정 기준 기록 (" + before.Count + "개 파일)");
            var originalProbe = TmpEssentials.Probe;
            var originalImport = TmpEssentials.Import;
            try
            {
                TmpEssentials.Probe = () => new TmpState { packagePresent = true, settingsPresent = true, defaultFontPresent = true };
                var profile = new KarmoProfile();
                var step = HubRegistryEnvironmentStep(profile);
                HubStepRunner.Check(step);
                HubStepRunner.Run(step);
            }
            finally
            {
                TmpEssentials.Probe = originalProbe;
                TmpEssentials.Import = originalImport;
            }
            t.Equal(0, ProjectSettingsGuard.Changed(before).Count, "허브의 점검과 고치기를 돌려도 프로젝트 전역 설정 파일은 그대로");
            var tampered = new List<FileFingerprint>(before) { new FileFingerprint { path = "ProjectSettings/TagManager.asset", sha256 = "00" } };
            t.True(ProjectSettingsGuard.Changed(tampered).Contains("ProjectSettings/TagManager.asset"), "바뀐 파일은 감지");
        }

        private static HubStep HubRegistryEnvironmentStep(KarmoProfile profile)
        {
            var original = HubRegistry.ProfileSource;
            try
            {
                HubRegistry.ProfileSource = () => new List<KarmoProfile> { profile };
                HubRegistry.Reload();
                return HubRegistry.Steps.First(s => s.id == HubRegistry.EnvironmentStepId);
            }
            finally
            {
                HubRegistry.ProfileSource = original;
                HubRegistry.Reload();
            }
        }

        [KarmoTest]
        public static void DuplicateKitRealImportTwiceNotSetUp(KarmoTestContext t)
        {
            t.NotSetUp("같은 asmdef 를 두 번 가져오면 Unity 가 컴파일 자체를 거부해 허브가 뜨지 않음. 시뮬레이션만 가능 (별도 컴파일 관찰은 보고서 참고)");
        }

        [KarmoTest]
        public static void PlayModeRefusalNotSetUp(KarmoTestContext t)
        {
            // The guard is one line (EditorApplication.isPlayingOrWillChangePlaymode). Entering Play inside a batch test run
            // would change the editor state under the runner, so only the unsaved-scene half is exercised (UpdateTests).
            t.NotSetUp("Play 모드 진입 거절은 배치 시험 안에서 Play 에 들어가지 않으므로 실행 확인 못 함");
        }
    }
}
