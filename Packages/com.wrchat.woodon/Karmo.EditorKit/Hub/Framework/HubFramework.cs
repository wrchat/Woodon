using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hub
{
    // How a step protects the user, shown on its card before the button is pressed.
    public enum HubSafety { ReadOnly, Undo, Backup, OwnWindow, GitOnly }

    public static class HubGroups
    {
        public const string Main = "main";
        public const string Developer = "developer";
    }

    public sealed class HubRunResult
    {
        public bool ok;
        public string message = "";
        public string nextAction = "";

        public static HubRunResult Ok(string message) { return new HubRunResult { ok = true, message = message }; }
        public static HubRunResult Fail(string message, string nextAction = "") { return new HubRunResult { ok = false, message = message, nextAction = nextAction }; }

        public static HubRunResult FromReport(HubReport report, string okSummary, string failSummary)
        {
            return new HubRunResult { ok = report.Ok, message = (report.Ok ? okSummary : failSummary) + "\n" + report.ToText() };
        }
    }

    // A card of the hub: a name, a check, one action and a help line. The kit knows no concrete step; projects
    // declare theirs (see KarmoHubProfileAttribute).
    public sealed class HubStep
    {
        public string id = "";
        public string title = "";
        public string help = "";
        public string group = HubGroups.Main;
        public string buttonLabel = "실행";
        public string whatChanges = "";
        public HubSafety safety = HubSafety.Undo;
        public bool confirm = true;
        public bool needsSafeEditor = true;
        public Func<HubCheckResult> check;
        public Func<HubRunResult> run;
    }

    public sealed class PackageRequirement
    {
        public string displayName = "";
        public string packageName = "";
        public string minInclusive = "";
        public string maxExclusive = "";
        public bool required = true;
    }

    public sealed class OptionalFeature
    {
        public string id = "";
        public string displayName = "";
        public string typeFullName = "";
        public string hint = "";
    }

    public sealed class EnvironmentSpec
    {
        public string unityVersionPrefix = "";
        public readonly List<PackageRequirement> packages = new List<PackageRequirement>();
        public readonly List<OptionalFeature> optionalFeatures = new List<OptionalFeature>();
        public bool checkTmp = true;
        public bool checkKoreanFont = true;
        public bool checkSceneDescriptor = true;
        public bool checkKitDuplicates = true;
        public bool checkProjectSettings = true;
    }

    // Everything a project declares: which cards exist, what the environment must look like, what an update touches.
    public sealed class KarmoProfile
    {
        public string title = "Karmo Content Hub";
        public string intro = "";
        public KarmoUpdateProfile update;
        public readonly EnvironmentSpec environment = new EnvironmentSpec();
        public readonly List<HubStep> steps = new List<HubStep>();
    }

    // Marks a static method that returns a KarmoProfile. The hub finds it by reflection, so the kit never names a
    // project and a project never edits the kit.
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class KarmoHubProfileAttribute : Attribute { }

    public static class HubRegistry
    {
        public const string EnvironmentStepId = "environment";

        private static List<HubStep> steps;
        private static KarmoProfile profile;
        private static readonly List<string> problems = new List<string>();

        // Replaceable for tests: where profiles come from.
        public static Func<List<KarmoProfile>> ProfileSource = DiscoverProfiles;

        public static KarmoProfile Profile { get { Ensure(); return profile; } }
        public static IReadOnlyList<HubStep> Steps { get { Ensure(); return steps; } }
        public static IReadOnlyList<string> Problems { get { Ensure(); return problems; } }

        public static void Reload()
        {
            steps = null;
            profile = null;
        }

        private static void Ensure()
        {
            if (steps != null) return;
            problems.Clear();
            var profiles = new List<KarmoProfile>();
            try { profiles = ProfileSource() ?? profiles; }
            catch (Exception error) { problems.Add("프로젝트 설정을 읽는 중 오류: " + HubCheckRunner.First(error.Message)); }
            if (profiles.Count == 0)
            {
                profiles.Add(new KarmoProfile());
                problems.Add("이 프로젝트에는 허브 설정(프로젝트 어댑터)이 없어 공통 점검만 보입니다.");
            }
            if (profiles.Count > 1) problems.Add("허브 설정이 " + profiles.Count + "개 발견됐습니다. 첫 번째의 환경과 업데이트 설정을 쓰고 카드는 모두 합칩니다.");

            profile = profiles[0];
            var composed = new List<HubStep> { BuildEnvironmentStep(profile) };
            foreach (var p in profiles) composed.AddRange(p.steps.Where(s => s.group == HubGroups.Main));
            if (profile.update != null) composed.AddRange(HubUpdateSteps.Build(profile.update));
            foreach (var p in profiles) composed.AddRange(p.steps.Where(s => s.group != HubGroups.Main));

            var seen = new HashSet<string>();
            steps = new List<HubStep>();
            foreach (var step in composed)
            {
                if (string.IsNullOrEmpty(step.id) || !seen.Add(step.id))
                {
                    problems.Add("카드 id 가 비었거나 중복이라 건너뜀: '" + step.id + "' (" + step.title + ")");
                    continue;
                }
                steps.Add(step);
            }
        }

        private static List<KarmoProfile> DiscoverProfiles()
        {
            var list = new List<KarmoProfile>();
            foreach (MethodInfo method in TypeCache.GetMethodsWithAttribute<KarmoHubProfileAttribute>())
            {
                if (!method.IsStatic || method.GetParameters().Length != 0 || method.ReturnType != typeof(KarmoProfile))
                {
                    problems.Add("허브 설정 메서드 형식이 틀립니다 (static KarmoProfile 이름() 이어야 함): " + method.DeclaringType + "." + method.Name);
                    continue;
                }
                try { var created = method.Invoke(null, null) as KarmoProfile; if (created != null) list.Add(created); }
                catch (Exception error) { problems.Add("허브 설정 " + method.DeclaringType + "." + method.Name + " 실행 오류: " + HubCheckRunner.First((error.InnerException ?? error).Message)); }
            }
            return list;
        }

        public static List<HubCheck> BuildEnvironmentChecks(KarmoProfile source)
        {
            var spec = source.environment;
            var checks = new List<HubCheck>();
            if (!string.IsNullOrEmpty(spec.unityVersionPrefix)) checks.Add(EnvironmentChecks.UnityVersion(spec.unityVersionPrefix));
            foreach (var package in spec.packages)
                checks.Add(EnvironmentChecks.Package(package.displayName, package.packageName, package.minInclusive, package.maxExclusive, package.required));
            if (spec.checkTmp) checks.Add(TmpEssentials.Check());
            if (spec.checkKoreanFont) checks.Add(EnvironmentChecks.KoreanFont());
            foreach (var feature in spec.optionalFeatures) checks.Add(EnvironmentChecks.OptionalType(feature.id, feature.displayName, feature.typeFullName, feature.hint));
            if (spec.checkSceneDescriptor) checks.Add(EnvironmentChecks.SceneDescriptor());
            if (spec.checkKitDuplicates) checks.Add(EnvironmentChecks.DuplicateKit());
            if (spec.checkProjectSettings && source.update != null) checks.Add(EnvironmentChecks.ProjectSettings(source.update));
            return checks;
        }

        private static HubStep BuildEnvironmentStep(KarmoProfile source)
        {
            var checks = BuildEnvironmentChecks(source);
            return new HubStep
            {
                id = EnvironmentStepId,
                title = "환경 점검",
                help = "필요한 패키지와 버전, TextMeshPro, 한글 글꼴을 한 번에 봅니다. 빨강이나 노랑 줄 오른쪽 버튼으로 바로 고칠 수 있는 것은 고칩니다.",
                buttonLabel = "고칠 수 있는 것 모두 고치기",
                whatChanges = "TMP 기본 자료가 없으면 Assets/TextMesh Pro 에 추가합니다. 그 밖의 항목은 읽기만 하고, 프로젝트 전역 설정은 바꾸지 않습니다.",
                safety = HubSafety.Undo,
                check = () => HubCheckRunner.Aggregate(checks),
                run = () =>
                {
                    var lines = new List<string>();
                    bool allOk = true;
                    foreach (var check in checks)
                    {
                        var before = HubCheckRunner.Run(check);
                        if (before.status == HubStatus.Green || check.fix == null) continue;
                        var fix = HubCheckRunner.Fix(check);
                        allOk &= fix.ok;
                        lines.Add(check.title + ": " + fix.message);
                    }
                    if (lines.Count == 0) return HubRunResult.Ok("고칠 수 있는 항목이 없습니다. 노란 항목은 줄의 안내를 따르세요.");
                    return allOk ? HubRunResult.Ok(string.Join("\n", lines)) : HubRunResult.Fail(string.Join("\n", lines), "안내된 방법으로 직접 해결한 뒤 '새로 점검'을 누르세요.");
                }
            };
        }
    }

    // Runs steps so that nothing escapes into the window: a check never throws, a run turns every error into a
    // Korean result that says what to do next.
    public static class HubStepRunner
    {
        public static HubCheckResult Check(HubStep step)
        {
            if (step == null || step.check == null) return HubCheckResult.Green("점검 항목이 없는 카드입니다.");
            try { return step.check() ?? HubCheckResult.Skipped("점검 결과가 비어 건너뜁니다."); }
            catch (Exception error)
            {
                return HubCheckResult.Skipped("점검 중 오류가 나서 건너뜁니다 (" + error.GetType().Name + ": " + HubCheckRunner.First(error.Message) + "). 다른 카드는 영향이 없습니다.");
            }
        }

        public static HubRunResult Run(HubStep step)
        {
            if (step == null || step.run == null) return HubRunResult.Fail("이 카드에는 실행할 동작이 없습니다.");
            if (step.needsSafeEditor)
            {
                var guard = HubEditorState.CheckCanChangeAssets(false);
                if (!guard.Ok) return HubRunResult.Fail(guard.ToText(), "상태를 바로잡은 뒤 다시 누르세요.");
            }
            try { return step.run() ?? HubRunResult.Fail("결과가 비어 있습니다.", "Console 을 확인하세요."); }
            catch (Exception error)
            {
                Debug.LogException(error);
                return HubRunResult.Fail("예상하지 못한 오류: " + HubCheckRunner.First(error.Message),
                    "Ctrl+Z 로 되돌린 뒤, Console 의 빨간 줄을 개발자에게 전달하세요. 업데이트 중이었다면 '되돌리기'를 누르세요.");
            }
        }
    }

    // Calls an existing menu command and turns "it logged an error" into a failed result. A menu command that
    // throws does not throw to the caller, so the log is the only signal.
    public static class MenuCommandRunner
    {
        public static HubRunResult Run(string menuPath, string okMessage)
        {
            var errors = new List<string>();
            Application.LogCallback capture = (message, stack, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors.Add(message);
            };
            Application.logMessageReceived += capture;
            try
            {
                if (!EditorApplication.ExecuteMenuItem(menuPath))
                    return HubRunResult.Fail("메뉴 '" + menuPath + "' 를 찾지 못했습니다. 패키지를 모두 가져왔는지 확인하고, 컴파일 오류가 없는지 Console 을 보세요.", "패키지를 다시 가져오세요.");
            }
            finally { Application.logMessageReceived -= capture; }
            return errors.Count == 0
                ? HubRunResult.Ok(okMessage)
                : HubRunResult.Fail("실행 중 오류가 기록됐습니다: " + HubCheckRunner.First(errors[0]), "Console 의 빨간 줄을 확인하고 필요하면 Ctrl+Z 로 되돌리세요.");
        }

        public static bool Exists(string menuPath)
        {
            // Menu.GetEnabled needs the menu to exist; ExecuteMenuItem would run it, so probe without running.
            return Menu_Exists(menuPath);
        }

        private static bool Menu_Exists(string menuPath)
        {
            var type = typeof(EditorApplication).Assembly.GetType("UnityEditor.Menu");
            var method = type?.GetMethod("MenuItemExists", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (method == null) return true; // cannot tell: assume it exists and let Run report a miss
            try { return (bool)method.Invoke(null, new object[] { menuPath }); }
            catch (Exception) { return true; }
        }
    }
}
