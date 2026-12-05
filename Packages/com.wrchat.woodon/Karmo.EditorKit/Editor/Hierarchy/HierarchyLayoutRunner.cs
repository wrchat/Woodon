using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // Plan and apply across the targets of every spec asset in the project.
    public static class HierarchyLayoutRunner
    {
        public static List<HierarchyLayoutSpec> FindSpecs()
        {
            return AssetDatabase.FindAssets("t:" + nameof(HierarchyLayoutSpec))
                .Select(guid => AssetDatabase.LoadAssetAtPath<HierarchyLayoutSpec>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(spec => spec != null).ToList();
        }

        // Plans every target of the given specs and returns the report text. Nothing is written to any asset.
        public static string PlanAll(IEnumerable<HierarchyLayoutSpec> specs)
        {
            var text = new StringBuilder();
            foreach (var spec in specs)
            {
                text.AppendLine("##### spec: " + AssetDatabase.GetAssetPath(spec));
                foreach (var target in spec.targets)
                {
                    try
                    {
                        using (var session = LayoutTargetSession.Open(target))
                            text.AppendLine(HierarchyPlanner.Plan(session.container, spec, session.Label).Render());
                    }
                    catch (Exception e) { text.AppendLine("== " + target.assetPath + "\n  ! could not plan: " + e.Message + "\n"); }
                }
            }
            return text.ToString();
        }

        // Applies the spec to one target asset and saves it. The caller has already confirmed.
        public static ApplyResult ApplyAndSave(HierarchyLayoutSpec spec, LayoutTarget target)
        {
            using (var session = LayoutTargetSession.Open(target))
            {
                var result = HierarchyApplier.Apply(session.root, session.container, spec, session.Label);
                if (result.Changed) session.Save();
                return result;
            }
        }

        public static string WriteReport(string fileName, string text)
        {
            string directory = Path.Combine(Path.GetDirectoryName(Application.dataPath), ".validation");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, fileName);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return path;
        }
    }
}
