using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hub
{
    // The artist's single entry point. It draws whatever the registry holds: one card per step with a status badge,
    // one line of help, what pressing the button will change, one button, and the last result in plain Korean.
    // Developer cards sit in a folded section. Nothing runs when the window opens except read-only checks.
    public sealed class KarmoHubWindow : EditorWindow
    {
        private const string DeveloperFoldKey = "Karmo.Hub.DeveloperFold";

        private readonly Dictionary<string, HubCheckResult> checks = new Dictionary<string, HubCheckResult>();
        private readonly Dictionary<string, HubRunResult> runs = new Dictionary<string, HubRunResult>();
        private Vector2 scroll;

        public IReadOnlyDictionary<string, HubCheckResult> CheckResults => checks;

        [MenuItem("Karmo/Content Hub")]
        public static void Open()
        {
            var window = GetWindow<KarmoHubWindow>(false, HubRegistry.Profile.title, true);
            window.minSize = new Vector2(420, 360);
            window.RefreshAll();
        }

        private void OnEnable()
        {
            RefreshAll();
        }

        private void OnFocus()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode) RefreshAll();
        }

        public void RefreshAll()
        {
            HubRegistry.Reload();
            checks.Clear();
            foreach (var step in HubRegistry.Steps) checks[step.id] = HubStepRunner.Check(step);
            Repaint();
        }

        public HubRunResult RunStep(string id)
        {
            var step = HubRegistry.Steps.FirstOrDefault(s => s.id == id);
            var result = HubStepRunner.Run(step);
            runs[id] = result;
            RefreshAll();
            return result;
        }

        private void OnGUI()
        {
            var profile = HubRegistry.Profile;
            EditorGUILayout.LabelField(profile.title, EditorStyles.boldLabel);
            if (!string.IsNullOrEmpty(profile.intro)) EditorGUILayout.HelpBox(profile.intro, MessageType.Info);
            foreach (string problem in HubRegistry.Problems) EditorGUILayout.HelpBox(problem, MessageType.Warning);
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorGUILayout.HelpBox("Play 중에는 버튼이 꺼집니다. Play 를 멈추세요.", MessageType.Warning);
            if (GUILayout.Button("새로 점검")) RefreshAll();

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var step in HubRegistry.Steps.Where(s => s.group == HubGroups.Main)) DrawStep(step);

            var developer = HubRegistry.Steps.Where(s => s.group != HubGroups.Main).ToList();
            if (developer.Count > 0)
            {
                EditorGUILayout.Space();
                bool open = SessionState.GetBool(DeveloperFoldKey, false);
                bool now = EditorGUILayout.Foldout(open, "개발자 구역 (아트 작업에는 필요 없습니다)", true);
                if (now != open) SessionState.SetBool(DeveloperFoldKey, now);
                if (now) foreach (var step in developer) DrawStep(step);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawStep(HubStep step)
        {
            checks.TryGetValue(step.id, out var check);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    Badge(check == null ? HubStatus.Yellow : check.status);
                    EditorGUILayout.LabelField(step.title, EditorStyles.boldLabel);
                }
                if (!string.IsNullOrEmpty(step.help)) EditorGUILayout.LabelField(step.help, EditorStyles.wordWrappedMiniLabel);
                if (check != null)
                {
                    if (!string.IsNullOrEmpty(check.message)) EditorGUILayout.LabelField(check.message, EditorStyles.wordWrappedLabel);
                    foreach (var detail in check.details)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            Badge(detail.status);
                            EditorGUILayout.LabelField(detail.text, EditorStyles.wordWrappedMiniLabel);
                            if (detail.action != null && GUILayout.Button(detail.actionLabel ?? "실행", GUILayout.Width(150)))
                            {
                                if (!EditorApplication.isPlayingOrWillChangePlaymode) { detail.action(); RefreshAll(); GUIUtility.ExitGUI(); }
                            }
                        }
                    }
                }
                if (!string.IsNullOrEmpty(step.whatChanges))
                    EditorGUILayout.LabelField("누르면: " + step.whatChanges + " (" + SafetyText(step.safety) + ")", EditorStyles.wordWrappedMiniLabel);
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || step.run == null))
                {
                    if (GUILayout.Button(step.buttonLabel, GUILayout.Height(24)))
                    {
                        if (!step.confirm || step.safety == HubSafety.ReadOnly ||
                            EditorUtility.DisplayDialog(step.title, step.whatChanges + "\n\n" + SafetyText(step.safety), "실행", "취소"))
                        {
                            RunStep(step.id);
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                if (runs.TryGetValue(step.id, out var run))
                {
                    EditorGUILayout.HelpBox(run.message + (string.IsNullOrEmpty(run.nextAction) ? "" : "\n다음: " + run.nextAction), run.ok ? MessageType.Info : MessageType.Error);
                }
            }
        }

        public static string SafetyText(HubSafety safety)
        {
            switch (safety)
            {
                case HubSafety.ReadOnly: return "읽기만 합니다";
                case HubSafety.Backup: return "백업 폴더에 보관합니다";
                case HubSafety.OwnWindow: return "별도 창에서 한 번 더 확인합니다";
                case HubSafety.GitOnly: return "Git 으로만 되돌릴 수 있습니다. 개발자용";
                default: return "Ctrl+Z 로 되돌릴 수 있습니다";
            }
        }

        private static void Badge(HubStatus status)
        {
            var previous = GUI.color;
            GUI.color = status == HubStatus.Green ? new Color(0.3f, 0.8f, 0.4f) : status == HubStatus.Yellow ? new Color(0.95f, 0.75f, 0.2f) : new Color(0.95f, 0.35f, 0.35f);
            GUILayout.Label(status == HubStatus.Green ? "● 정상" : status == HubStatus.Yellow ? "● 확인" : "● 문제", GUILayout.Width(52));
            GUI.color = previous;
        }
    }
}
