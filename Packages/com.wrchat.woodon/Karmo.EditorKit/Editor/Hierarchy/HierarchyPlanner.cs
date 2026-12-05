using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // Reads a hierarchy and a spec and says what the layout would change. Never writes.
    // Only the direct children of the container are classified; whatever already sits inside a folder is left alone,
    // except that the folder's own children are put in sort order.
    public static class HierarchyPlanner
    {
        public static HierarchyPlan Plan(Transform container, HierarchyLayoutSpec spec, string label)
        {
            var plan = new HierarchyPlan { label = label, containerPath = PathOf(container), childCountBefore = container.childCount };
            plan.errors.AddRange(spec.Validate());
            if (plan.errors.Count > 0) return plan;
            foreach (var folder in spec.folders) plan.folderNames.Add(folder.name);
            for (int i = 0; i < spec.rules.Count; i++)
                plan.ruleLines.Add(i + ": " + spec.rules[i].kind + " " + spec.rules[i].match + "  ->  " + spec.FolderPath(spec.rules[i].folderKey));

            var located = LocateFolders(container, spec);
            var topNames = new HashSet<string>(spec.folders.Where(f => string.IsNullOrEmpty(f.parentKey)).Select(f => f.name));
            var currentChildren = Children(container);

            foreach (var folder in spec.folders.Where(f => f.existing))
            {
                string path = spec.FolderPath(folder.key);
                if (located.TryGetValue(folder.key, out Transform found) && found != null) plan.keptFolders.Add(path + " (" + found.childCount + " children)");
                else plan.missingKeptFolders.Add(path);
            }

            var needed = new HashSet<string>();
            foreach (var child in currentChildren)
            {
                if (topNames.Contains(child.name)) continue;
                int ruleIndex = HierarchyRuleMatcher.FirstMatch(child.gameObject, spec.rules);
                if (ruleIndex < 0) { plan.unmatched.Add(child.name); continue; }
                var rule = spec.rules[ruleIndex];
                if (PrefabUtility.IsPartOfPrefabInstance(child.gameObject) && !PrefabUtility.IsOutermostPrefabInstanceRoot(child.gameObject))
                {
                    plan.blocked.Add(child.name + " (inside a prefab instance; apply the layout on the prefab asset)");
                    continue;
                }
                plan.moves.Add(new PlannedMove
                {
                    objectName = child.name, fromPath = PathOf(child), folderKey = rule.folderKey, folderPath = spec.FolderPath(rule.folderKey),
                    ruleIndex = ruleIndex, ruleText = rule.kind + " " + rule.match, source = child,
                });
                for (string key = rule.folderKey; !string.IsNullOrEmpty(key); key = spec.Folder(key).parentKey) needed.Add(key);
            }

            foreach (var folder in spec.folders.Where(f => needed.Contains(f.key) && !f.existing))
                if (!located.ContainsKey(folder.key) || located[folder.key] == null) plan.foldersToCreate.Add(spec.FolderPath(folder.key));

            PlanReorders(container, spec, plan, located, currentChildren, topNames);
            return plan;
        }

        // Folder transforms that already exist, by key. Missing ones are absent or null.
        internal static Dictionary<string, Transform> LocateFolders(Transform container, HierarchyLayoutSpec spec)
        {
            var located = new Dictionary<string, Transform>();
            foreach (var folder in spec.folders.OrderBy(f => spec.FolderPath(f.key).Count(c => c == '/')))
            {
                Transform parent = string.IsNullOrEmpty(folder.parentKey) ? container : (located.TryGetValue(folder.parentKey, out Transform p) ? p : null);
                located[folder.key] = parent == null ? null : parent.Find(folder.name);
            }
            return located;
        }

        // The sort key a child gets inside a folder: rule order first, then natural name order.
        internal static int SortKey(Transform child, HierarchyLayoutSpec spec)
        {
            int index = HierarchyRuleMatcher.FirstMatch(child.gameObject, spec.rules);
            return index < 0 ? int.MaxValue : index;
        }

        private static void PlanReorders(Transform container, HierarchyLayoutSpec spec, HierarchyPlan plan, Dictionary<string, Transform> located, List<Transform> currentChildren, HashSet<string> topNames)
        {
            // Inside every declared, non-kept folder that exists: children sorted by (rule order, natural name).
            foreach (var folder in spec.folders.Where(f => !f.existing))
            {
                if (!located.TryGetValue(folder.key, out Transform transform) || transform == null) continue;
                var now = Children(transform);
                var sorted = SortedChildren(now, spec);
                bool incoming = plan.moves.Any(m => m.folderKey == folder.key);
                if (!incoming && !now.SequenceEqual(sorted)) plan.reorderedFolders.Add(spec.FolderPath(folder.key));
            }

            // Container: declared folders in spec order first, everything else after, in its current relative order.
            var moved = new HashSet<Transform>(plan.moves.Select(m => m.source));
            var folderNamesInOrder = spec.folders.Where(f => string.IsNullOrEmpty(f.parentKey)).OrderBy(f => f.order).ThenBy(f => f.key, System.StringComparer.Ordinal)
                .Where(f => (located.TryGetValue(f.key, out Transform t) && t != null) || plan.foldersToCreate.Contains(spec.FolderPath(f.key))).Select(f => f.name).ToList();
            var others = currentChildren.Where(c => !topNames.Contains(c.name) && !moved.Contains(c)).Select(c => c.name).ToList();
            var desired = folderNamesInOrder.Concat(others).ToList();
            var current = currentChildren.Where(c => !moved.Contains(c)).Select(c => c.name).ToList();
            current.AddRange(plan.foldersToCreate.Where(p => !p.Contains("/")));
            if (!current.SequenceEqual(desired)) plan.reorderedFolders.Add("");
        }

        internal static List<Transform> SortedChildren(List<Transform> children, HierarchyLayoutSpec spec)
        {
            return children.OrderBy(c => SortKey(c, spec)).ThenBy(c => c.name, NaturalOrder.Instance).ToList();
        }

        internal static List<Transform> Children(Transform parent)
        {
            var list = new List<Transform>(parent.childCount);
            for (int i = 0; i < parent.childCount; i++) list.Add(parent.GetChild(i));
            return list;
        }

        internal static string PathOf(Transform transform)
        {
            if (transform == null) return "";
            var names = new List<string>();
            for (Transform t = transform; t != null; t = t.parent) names.Insert(0, t.name);
            return string.Join("/", names);
        }
    }
}
