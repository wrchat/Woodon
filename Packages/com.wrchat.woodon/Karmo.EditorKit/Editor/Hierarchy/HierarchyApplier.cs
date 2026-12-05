using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    public sealed class ApplyResult
    {
        public HierarchyPlan plan;
        public int movedCount;
        public int createdFolderCount;
        public List<string> referenceProblems = new List<string>();
        // Rect values (anchors, size, pivot) that layout-driven scripts recomputed during the move. Reported, not fatal.
        public List<string> layoutDrift = new List<string>();
        public bool Changed => movedCount > 0 || createdFolderCount > 0 || plan.reorderedFolders.Count > 0;
    }

    // Performs a plan. Every step is Undo-recorded, prefab instance modifications are recorded, and the serialized
    // references and world poses are compared before and after. It does not save: the caller owns the asset.
    public static class HierarchyApplier
    {
        public static ApplyResult Apply(Transform root, Transform container, HierarchyLayoutSpec spec, string label)
        {
            var plan = HierarchyPlanner.Plan(container, spec, label);
            if (!plan.CanApply) throw new InvalidOperationException("Layout cannot be applied: " + string.Join("; ", plan.errors.Concat(plan.blocked)));
            var result = new ApplyResult { plan = plan };
            if (!plan.HasChanges) return result;

            var ignored = plan.folderNames;
            var before = ReferenceSnapshot.Capture(root, ignored);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Hierarchy Layout");

            var folders = HierarchyPlanner.LocateFolders(container, spec);
            foreach (var folder in spec.folders.OrderBy(f => spec.FolderPath(f.key).Count(c => c == '/')))
            {
                if (folders[folder.key] != null || folder.existing) continue;
                if (!plan.foldersToCreate.Contains(spec.FolderPath(folder.key))) continue;
                Transform parent = string.IsNullOrEmpty(folder.parentKey) ? container : folders[folder.parentKey];
                folders[folder.key] = CreateFolder(folder.name, parent);
                result.createdFolderCount++;
            }

            // A reparent (and any rect value written afterwards) makes layout-driven edit-mode scripts recompute the rect values
            // of the whole subtree. A layout must not rewrite authored values, so each moved subtree is switched off while it
            // moves (inactive objects receive no such callbacks), every local pose below it is put back, and then it is switched
            // on again as it was.
            var poses = new Dictionary<Transform, LocalPose>();
            var wasActive = new Dictionary<Transform, bool>();
            foreach (var move in plan.moves)
            {
                if (move.source == null) throw new InvalidOperationException("Planned object vanished before the move: " + move.objectName);
                foreach (var transform in move.source.GetComponentsInChildren<Transform>(true)) poses[transform] = LocalPose.Capture(transform);
                wasActive[move.source] = move.source.gameObject.activeSelf;
            }
            foreach (var move in plan.moves) move.source.gameObject.SetActive(false);
            foreach (var move in plan.moves)
            {
                Undo.SetTransformParent(move.source, folders[move.folderKey], "Hierarchy Layout");
                result.movedCount++;
            }

            foreach (var folder in spec.folders.Where(f => !f.existing && folders[f.key] != null))
                SortInside(folders[folder.key], spec);
            SortContainer(container, spec, folders);
            foreach (var pair in poses) pair.Value.Restore(pair.Key);
            foreach (var pair in wasActive) pair.Key.gameObject.SetActive(pair.Value);
            // Recorded only now, so the temporary inactive state never becomes an instance modification.
            foreach (var move in plan.moves) RecordInstance(move.source);

            foreach (var move in plan.moves)
                if (move.source.parent != folders[move.folderKey])
                    throw new InvalidOperationException("'" + move.objectName + "' did not end up in '" + move.folderPath + "'.");

            Undo.CollapseUndoOperations(group);
            var after = ReferenceSnapshot.Capture(root, ignored);
            result.referenceProblems = ReferenceSnapshot.Compare(before, after);
            result.layoutDrift = ReferenceSnapshot.LayoutDrift(before, after);
            if (result.referenceProblems.Count > 0)
                throw new InvalidOperationException("Hierarchy layout changed serialized references (" + result.referenceProblems.Count + "). First: " + string.Join(" | ", result.referenceProblems.Take(8)) + ". Undo it with Edit > Undo.");
            return result;
        }

        private static Transform CreateFolder(string name, Transform parent)
        {
            var folder = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(folder, "Hierarchy Layout");
            folder.transform.SetParent(parent, false);
            folder.transform.SetAsLastSibling();
            return folder.transform;
        }

        private static void SortInside(Transform folder, HierarchyLayoutSpec spec)
        {
            var sorted = HierarchyPlanner.SortedChildren(HierarchyPlanner.Children(folder), spec);
            if (HierarchyPlanner.Children(folder).SequenceEqual(sorted)) return;
            Undo.RegisterFullObjectHierarchyUndo(folder.gameObject, "Hierarchy Layout");
            for (int i = 0; i < sorted.Count; i++) sorted[i].SetSiblingIndex(i);
        }

        private static void SortContainer(Transform container, HierarchyLayoutSpec spec, Dictionary<string, Transform> folders)
        {
            var ordered = spec.folders.Where(f => string.IsNullOrEmpty(f.parentKey) && folders[f.key] != null)
                .OrderBy(f => f.order).ThenBy(f => f.key, StringComparer.Ordinal).Select(f => folders[f.key]).ToList();
            var rest = HierarchyPlanner.Children(container).Where(c => !ordered.Contains(c)).ToList();
            var desired = ordered.Concat(rest).ToList();
            if (HierarchyPlanner.Children(container).SequenceEqual(desired)) return;
            Undo.RegisterFullObjectHierarchyUndo(container.gameObject, "Hierarchy Layout");
            for (int i = 0; i < desired.Count; i++) desired[i].SetSiblingIndex(i);
        }

        // Nested prefab instance roots keep their parent change only if it is recorded as an instance modification.
        private static void RecordInstance(Transform moved)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(moved.gameObject)) return;
            PrefabUtility.RecordPrefabInstancePropertyModifications(moved);
            PrefabUtility.RecordPrefabInstancePropertyModifications(moved.gameObject);
        }
    }
}
