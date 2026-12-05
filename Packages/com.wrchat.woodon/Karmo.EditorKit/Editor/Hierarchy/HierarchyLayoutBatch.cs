using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // Entry points for -executeMethod. Plan never writes to an asset. Verify touches only a deleted scratch copy.
    public static class HierarchyLayoutBatch
    {
        public const string VerifyReportFile = "hierarchy-verify.txt";
        public const string ApplyReportFile = "hierarchy-apply.txt";

        // Applies every spec target and saves the changed ones (prefabs and scenes). For a deliberate batch run on a
        // clone; the menu's Apply asks first. Marker line: "[HierarchyLayout] Apply DONE".
        public static void ApplyAll()
        {
            try
            {
                var text = new System.Text.StringBuilder();
                bool ok = true;
                foreach (var spec in HierarchyLayoutRunner.FindSpecs())
                    foreach (var target in spec.targets)
                    {
                        int before, after;
                        ApplyResult result;
                        using (var session = LayoutTargetSession.Open(target))
                        {
                            before = session.container.childCount;
                            result = HierarchyApplier.Apply(session.root, session.container, spec, session.Label);
                            after = session.container.childCount;
                            if (result.Changed) session.Save();
                        }
                        ok &= result.referenceProblems.Count == 0;
                        text.AppendLine("== " + target.assetPath + (target.IsScene ? " (root '" + target.rootName + "')" : ""));
                        text.AppendLine("  direct children " + before + " -> " + after + ", moved " + result.movedCount + ", folders created " + result.createdFolderCount + ", saved " + result.Changed);
                        foreach (string problem in result.referenceProblems) text.AppendLine("  ! reference: " + problem);
                        foreach (string drift in result.layoutDrift) text.AppendLine("  ~ drift: " + drift);
                    }
                string path = HierarchyLayoutRunner.WriteReport(ApplyReportFile, text.ToString());
                Debug.Log("[HierarchyLayout] Apply " + (ok ? "DONE" : "DONE WITH REFERENCE PROBLEMS") + " report: " + path + "\n" + text);
            }
            catch (Exception e) { Debug.LogError("[HierarchyLayout] Apply FAIL " + e); }
        }

        public static void PlanAll()
        {
            try
            {
                var specs = HierarchyLayoutRunner.FindSpecs();
                if (specs.Count == 0) throw new InvalidOperationException("No HierarchyLayoutSpec asset in the project.");
                string path = HierarchyLayoutRunner.WriteReport(HierarchyLayoutMenu.PlanReportFile, HierarchyLayoutRunner.PlanAll(specs));
                Debug.Log("[HierarchyLayout] Plan written: " + path);
            }
            catch (Exception e) { Debug.LogError("[HierarchyLayout] Plan FAIL " + e); }
        }

        public static void Verify()
        {
            try
            {
                var text = new System.Text.StringBuilder();
                bool pass = true;
                foreach (var spec in HierarchyLayoutRunner.FindSpecs())
                    foreach (var target in spec.targets.Where(t => !t.IsScene))
                    {
                        var outcome = HierarchyLayoutVerifier.Run(spec, target);
                        pass &= outcome.pass;
                        text.AppendLine(outcome.report);
                    }
                string path = HierarchyLayoutRunner.WriteReport(VerifyReportFile, text.ToString());
                Debug.Log("[HierarchyLayout] Verify " + (pass ? "PASS" : "FAIL") + " report: " + path + "\n" + text);
            }
            catch (Exception e) { Debug.LogError("[HierarchyLayout] Verify FAIL " + e); }
        }
    }
}
