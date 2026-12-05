using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // Editor menu for the hierarchy layout. Plan writes nothing; Apply asks first and acts on one chosen target.
    public static class HierarchyLayoutMenu
    {
        public const string PlanReportFile = "hierarchy-plan.txt";

        [MenuItem("Karmo/Hierarchy Layout/Plan")]
        public static void Plan()
        {
            var specs = HierarchyLayoutRunner.FindSpecs();
            if (specs.Count == 0)
            {
                EditorUtility.DisplayDialog("Hierarchy Layout", "프로젝트에 HierarchyLayoutSpec 에셋이 없습니다.", "확인");
                return;
            }
            string text = HierarchyLayoutRunner.PlanAll(specs);
            string path = HierarchyLayoutRunner.WriteReport(PlanReportFile, text);
            Debug.Log("[HierarchyLayout] 계획만 만들었고 아무것도 바꾸지 않았습니다. 보고서: " + path + "\n" + text);
        }

        [MenuItem("Karmo/Hierarchy Layout/Apply")]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Hierarchy Layout", "Play 를 멈춘 뒤 실행하세요.", "확인");
                return;
            }
            var specs = HierarchyLayoutRunner.FindSpecs();
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            string selectedPath = stage != null ? stage.assetPath : AssetDatabase.GetAssetPath(Selection.activeObject);
            HierarchyLayoutSpec spec = null;
            LayoutTarget target = null;
            foreach (var candidate in specs)
            {
                var hit = candidate.targets.FirstOrDefault(t => t.assetPath == selectedPath && !t.IsScene);
                if (hit != null) { spec = candidate; target = hit; break; }
            }
            if (target == null)
            {
                EditorUtility.DisplayDialog("Hierarchy Layout", "Project 창에서 대상 프리팹을 선택하거나 그 프리팹 편집 화면을 연 상태에서 실행하세요. 씬 대상은 Plan 으로만 확인합니다.", "확인");
                return;
            }

            if (stage != null)
            {
                var plan = HierarchyPlanner.Plan(Container(stage.prefabContentsRoot.transform, target), spec, target.assetPath);
                if (!Confirm(plan)) return;
                var result = HierarchyApplier.Apply(stage.prefabContentsRoot.transform, Container(stage.prefabContentsRoot.transform, target), spec, target.assetPath);
                if (result.Changed) EditorSceneManager.MarkSceneDirty(stage.scene);
                Debug.Log("[HierarchyLayout] 적용 " + result.movedCount + "개 이동, 폴더 " + result.createdFolderCount + "개 생성. 프리팹 화면에서 저장하세요 (Ctrl+Z 로 되돌릴 수 있음).");
                return;
            }

            using (var session = LayoutTargetSession.Open(target))
            {
                var plan = HierarchyPlanner.Plan(session.container, spec, session.Label);
                if (!Confirm(plan)) return;
            }
            var applied = HierarchyLayoutRunner.ApplyAndSave(spec, target);
            Debug.Log("[HierarchyLayout] 적용 후 저장: " + target.assetPath + " 이동 " + applied.movedCount + ", 폴더 생성 " + applied.createdFolderCount);
        }

        [MenuItem("Karmo/Hierarchy Layout/Verify On Scratch Copy")]
        public static void VerifyOnScratchCopy()
        {
            HierarchyLayoutBatch.Verify();
        }

        private static Transform Container(Transform root, LayoutTarget target)
        {
            return string.IsNullOrEmpty(target.containerPath) ? root : root.Find(target.containerPath);
        }

        private static bool Confirm(HierarchyPlan plan)
        {
            if (!plan.CanApply)
            {
                EditorUtility.DisplayDialog("Hierarchy Layout", "적용할 수 없습니다.\n" + string.Join("\n", plan.errors.Concat(plan.blocked)), "확인");
                return false;
            }
            if (!plan.HasChanges)
            {
                EditorUtility.DisplayDialog("Hierarchy Layout", "이미 배치가 맞습니다. 바꿀 것이 없습니다.", "확인");
                return false;
            }
            return EditorUtility.DisplayDialog("Hierarchy Layout", plan.label + "\n이동 " + plan.moves.Count + "개, 새 폴더 " + plan.foldersToCreate.Count + "개.\n먼저 Plan 으로 목록을 확인했나요?", "적용", "취소");
        }
    }
}
