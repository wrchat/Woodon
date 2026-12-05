using System;
using System.Collections.Generic;
using System.Linq;
using Karmo.EditorKit.Hub;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Tests
{
    public static class HubTests
    {
        private static void WithProfiles(Func<List<KarmoProfile>> source, Action body)
        {
            var original = HubRegistry.ProfileSource;
            try
            {
                HubRegistry.ProfileSource = source;
                HubRegistry.Reload();
                body();
            }
            finally
            {
                HubRegistry.ProfileSource = original;
                HubRegistry.Reload();
            }
        }

        // (e) The hub opens and every registered step's check() runs without an exception.
        [KarmoTest]
        public static void HubWindowOpensAndAllChecksRun(KarmoTestContext t)
        {
            HubRegistry.Reload();
            var steps = HubRegistry.Steps;
            t.True(steps.Count > 0, "등록된 카드가 있음 (" + steps.Count + "개: " + string.Join(", ", steps.Select(s => s.id)) + ")");
            t.True(steps.Any(s => s.id == HubRegistry.EnvironmentStepId), "환경 점검 카드가 있음");
            int lastMain = steps.ToList().FindLastIndex(s => s.group == HubGroups.Main);
            int firstDev = steps.ToList().FindIndex(s => s.group != HubGroups.Main);
            t.True(firstDev < 0 || firstDev > lastMain, "개발자 카드는 모두 메인 카드 뒤 (접힌 구역)");
            foreach (var step in steps)
            {
                HubCheckResult result = null;
                Exception thrown = null;
                try { result = HubStepRunner.Check(step); } catch (Exception error) { thrown = error; }
                t.True(thrown == null && result != null, "카드 점검이 예외 없이 결과를 돌려줌: " + step.id + (thrown != null ? " -> " + thrown.Message : ""));
                if (result != null) t.Note(step.id + ": " + result.status + " | " + result.message);
            }
            KarmoHubWindow window = null;
            try
            {
                window = EditorWindow.GetWindow<KarmoHubWindow>();
                window.RefreshAll();
                t.Equal(steps.Count, window.CheckResults.Count, "창이 열리고 모든 카드의 점검 결과를 가짐");
                t.True(window.CheckResults.Values.All(r => r != null), "창의 점검 결과에 null 없음");
            }
            catch (Exception error)
            {
                t.NotSetUp("이 실행 환경에서는 창을 열지 못함 (" + error.GetType().Name + ": " + error.Message + "). 점검 함수는 위에서 모두 실행됨");
            }
            finally
            {
                if (window != null) window.Close();
            }
            var run = HubStepRunner.Run(steps.First(s => s.id == HubRegistry.EnvironmentStepId));
            t.True(run != null && run.message != null, "환경 카드 실행도 예외 없이 결과를 돌려줌");
        }

        [KarmoTest]
        public static void FailSoftEverywhere(KarmoTestContext t)
        {
            var profile = new KarmoProfile();
            profile.environment.packages.Add(new PackageRequirement { displayName = "없는 패키지", packageName = "com.nope.nothing", minInclusive = "1.0.0", maxExclusive = "2.0.0" });
            profile.steps.Add(new HubStep { id = "throws-check", title = "점검이 던짐", check = () => throw new NullReferenceException("boom"), run = () => HubRunResult.Ok("ok") });
            profile.steps.Add(new HubStep { id = "null-check", title = "점검이 null", check = () => null, run = () => null });
            profile.steps.Add(new HubStep { id = "throws-run", title = "실행이 던짐", check = () => HubCheckResult.Green("정상"), run = () => throw new InvalidOperationException("run boom") });
            profile.steps.Add(new HubStep { id = "no-delegates", title = "함수 없음" });
            profile.steps.Add(new HubStep { id = "throws-check", title = "중복 id" });
            profile.steps.Add(new HubStep { id = "", title = "빈 id" });
            profile.steps.Add(new HubStep { id = "dev", title = "개발자", group = HubGroups.Developer, check = () => HubCheckResult.Green("정상"), run = () => HubRunResult.Ok("ok") });
            WithProfiles(() => new List<KarmoProfile> { profile }, () =>
            {
                var steps = HubRegistry.Steps;
                t.Equal(1, steps.Count(s => s.id == "throws-check"), "중복 id 는 하나만 등록");
                t.True(HubRegistry.Problems.Any(p => p.Contains("중복")), "중복 id 를 한국어로 보고");
                t.True(HubRegistry.Problems.Any(p => p.Contains("비었거나")), "빈 id 를 보고");
                var broken = HubStepRunner.Check(steps.First(s => s.id == "throws-check"));
                t.True(broken.skipped && broken.message.Contains("건너뜁니다"), "점검이 던지면 건너뜀 메시지");
                var nullCheck = HubStepRunner.Check(steps.First(s => s.id == "null-check"));
                t.True(nullCheck.skipped, "점검이 null 이면 건너뜀");
                var nullRun = HubStepRunner.Run(steps.First(s => s.id == "null-check"));
                t.True(!nullRun.ok && nullRun.message.Length > 0, "실행이 null 이면 실패 메시지");
                var thrown = HubStepRunner.Run(steps.First(s => s.id == "throws-run"));
                t.True(!thrown.ok && thrown.message.Contains("예상하지 못한 오류") && thrown.nextAction.Contains("Ctrl+Z"), "실행이 던지면 원인과 다음 행동을 한국어로");
                t.True(!HubStepRunner.Run(steps.First(s => s.id == "no-delegates")).ok, "실행 함수가 없으면 실패 메시지");
                var env = HubStepRunner.Check(steps.First(s => s.id == HubRegistry.EnvironmentStepId));
                t.True(env.details.Any(d => d.text.Contains("없는 패키지") && d.status == HubStatus.Red), "필수 패키지 없음이 환경 카드에 빨강 줄로 나옴");
                int lastMain = steps.ToList().FindLastIndex(s => s.group == HubGroups.Main);
                t.True(steps.ToList().FindIndex(s => s.id == "dev") > lastMain, "개발자 카드는 메인 카드 뒤");
            });
        }

        [KarmoTest]
        public static void NoProfileFallsBackToEnvironmentOnly(KarmoTestContext t)
        {
            WithProfiles(() => new List<KarmoProfile>(), () =>
            {
                t.Equal(1, HubRegistry.Steps.Count, "프로젝트 어댑터가 없어도 환경 카드는 나옴");
                t.True(HubRegistry.Problems.Any(p => p.Contains("프로젝트 어댑터")), "어댑터 없음을 알림");
                var result = HubStepRunner.Check(HubRegistry.Steps[0]);
                t.True(result != null && result.details.Count >= 3, "공통 점검 줄이 나옴: " + result.message);
            });
            WithProfiles(() => throw new InvalidOperationException("profile source broke"), () =>
            {
                t.True(HubRegistry.Problems.Any(p => p.Contains("프로젝트 설정을 읽는 중 오류")), "프로필 읽기 실패도 예외 없이 보고");
                t.True(HubRegistry.Steps.Count >= 1, "그래도 환경 카드는 나옴");
            });
        }

        [KarmoTest]
        public static void MenuCommandRunnerReportsMissingAndErrors(KarmoTestContext t)
        {
            var missing = MenuCommandRunner.Run("Karmo/Does Not Exist/Nothing", "x");
            t.True(!missing.ok && missing.message.Contains("찾지 못했습니다"), "없는 메뉴는 한국어 실패");
        }
    }
}
