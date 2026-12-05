using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Karmo.EditorKit.Hub
{
    public enum HubStatus { Green, Yellow, Red }

    // One line under a card. It can carry a small action (for example "고치기" or "선택").
    public sealed class HubDetail
    {
        public HubStatus status;
        public string text = "";
        public string actionLabel;
        public Action action;
    }

    public sealed class HubCheckResult
    {
        public HubStatus status;
        public string message = "";
        public bool skipped;
        public readonly List<HubDetail> details = new List<HubDetail>();

        public static HubCheckResult Green(string message) { return new HubCheckResult { status = HubStatus.Green, message = message }; }
        public static HubCheckResult Yellow(string message) { return new HubCheckResult { status = HubStatus.Yellow, message = message }; }
        public static HubCheckResult Red(string message) { return new HubCheckResult { status = HubStatus.Red, message = message }; }

        // A check that could not run. Yellow with a reason: the step is skipped, nothing else is blocked.
        public static HubCheckResult Skipped(string reason) { return new HubCheckResult { status = HubStatus.Yellow, message = reason, skipped = true }; }

        public HubCheckResult Detail(HubStatus status, string text, string actionLabel = null, Action action = null)
        {
            details.Add(new HubDetail { status = status, text = text, actionLabel = actionLabel, action = action });
            return this;
        }
    }

    public sealed class HubFixResult
    {
        public bool ok;
        public string message = "";
        public static HubFixResult Ok(string message) { return new HubFixResult { ok = true, message = message }; }
        public static HubFixResult Fail(string message) { return new HubFixResult { ok = false, message = message }; }
    }

    // A data-driven environment check: a title, a check function and an optional one-click fix.
    public sealed class HubCheck
    {
        public string id = "";
        public string title = "";
        public bool optional;
        public string fixLabel = "고치기";
        public string fixWhatChanges = "";
        public Func<HubCheckResult> check;
        public Func<HubFixResult> fix;
    }

    // Runs checks so that no check can throw into the window. An exception becomes a Korean "skipped" line.
    public static class HubCheckRunner
    {
        public static HubCheckResult Run(HubCheck check)
        {
            if (check == null || check.check == null) return HubCheckResult.Skipped("점검 항목이 비어 있어 건너뜁니다.");
            try
            {
                return check.check() ?? HubCheckResult.Skipped(check.title + ": 점검 결과가 비어 있어 건너뜁니다.");
            }
            catch (Exception error)
            {
                return HubCheckResult.Skipped(check.title + ": 점검 중 오류가 나서 건너뜁니다 (" + error.GetType().Name + ": " + First(error.Message) + ")");
            }
        }

        public static HubFixResult Fix(HubCheck check)
        {
            if (check == null || check.fix == null) return HubFixResult.Fail("자동으로 고칠 수 없는 항목입니다. 안내 문구를 따라 직접 해결하세요.");
            try
            {
                return check.fix() ?? HubFixResult.Fail("고치기 결과가 비어 있습니다. 다시 점검해 보세요.");
            }
            catch (Exception error)
            {
                return HubFixResult.Fail("고치는 중 오류: " + First(error.Message) + " (아무것도 바꾸지 못했을 수 있습니다. 다시 점검해 보세요.)");
            }
        }

        // Folds several checks into one card result: worst status wins, one detail line per check.
        public static HubCheckResult Aggregate(IList<HubCheck> checks, Action afterFix = null)
        {
            var aggregate = new HubCheckResult();
            int green = 0, yellow = 0, red = 0;
            foreach (var check in checks)
            {
                var result = Run(check);
                if (result.status == HubStatus.Green) green++;
                else if (result.status == HubStatus.Yellow) yellow++;
                else red++;
                var captured = check;
                string label = null;
                Action action = null;
                if (result.status != HubStatus.Green && check.fix != null)
                {
                    label = check.fixLabel;
                    action = () => { HubCheckRunner.Fix(captured); afterFix?.Invoke(); };
                }
                aggregate.Detail(result.status, check.title + ": " + result.message, label, action);
                if (result.status > aggregate.status) aggregate.status = result.status;
            }
            aggregate.message = checks.Count + "개 점검: 초록 " + green + ", 노랑 " + yellow + ", 빨강 " + red;
            return aggregate;
        }

        public static string First(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int cut = text.IndexOf('\n');
            return cut >= 0 ? text.Substring(0, cut).Trim() : text.Trim();
        }
    }

    // A multi-line report used by preflight, post-import check, rollback and re-link.
    public sealed class HubReport
    {
        public readonly List<KeyValuePair<HubStatus, string>> lines = new List<KeyValuePair<HubStatus, string>>();

        public HubStatus Worst => lines.Count == 0 ? HubStatus.Green : lines.Max(l => l.Key);
        public bool Ok => Worst != HubStatus.Red;

        public HubReport Add(HubStatus status, string text)
        {
            lines.Add(new KeyValuePair<HubStatus, string>(status, text));
            return this;
        }

        public HubReport Merge(HubReport other)
        {
            if (other != null) lines.AddRange(other.lines);
            return this;
        }

        public string ToText()
        {
            var text = new StringBuilder();
            foreach (var line in lines)
                text.AppendLine((line.Key == HubStatus.Green ? "[초록] " : line.Key == HubStatus.Yellow ? "[노랑] " : "[빨강] ") + line.Value);
            return text.ToString();
        }

        public HubCheckResult ToCheckResult(string summary)
        {
            var result = new HubCheckResult { status = Worst, message = summary };
            foreach (var line in lines) result.Detail(line.Key, line.Value);
            return result;
        }
    }
}
