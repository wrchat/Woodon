using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // The single place that turns "unit kind + number" into an object, so code never hard-codes a name or a folder.
    // Paths come from the spec. During a migration the unit may still sit flat in the container; Find accepts both
    // places, so callers keep working before and after a layout is applied.
    public sealed class LayoutPath
    {
        private readonly HierarchyLayoutSpec spec;

        public LayoutPath(HierarchyLayoutSpec spec)
        {
            this.spec = spec;
        }

        // The object name of one unit, e.g. kind "A" number 3 with template "Item {n}" gives "Item 3".
        public string NameOf(string kind, int number)
        {
            var entry = spec.Kind(kind);
            if (entry == null) throw new KeyNotFoundException("Layout kind '" + kind + "' is not declared.");
            return entry.nameTemplate.Replace("{n}", number.ToString()).Replace("{i}", (number - 1).ToString());
        }

        // Path of one unit relative to its anchor (the target container, or the root for atRoot kinds).
        public string Of(string kind, int number)
        {
            var entry = spec.Kind(kind);
            string name = NameOf(kind, number);
            return string.IsNullOrEmpty(entry.folderKey) ? name : spec.FolderPath(entry.folderKey) + "/" + name;
        }

        // Null when the unit exists in neither the laid-out place nor the flat legacy place.
        public Transform Find(Transform root, string kind, int number = 1)
        {
            var entry = spec.Kind(kind);
            string name = NameOf(kind, number), laidOut = Of(kind, number);
            foreach (Transform anchor in Anchors(root, entry))
            {
                Transform found = anchor.Find(laidOut) ?? anchor.Find(name);
                if (found != null) return found;
            }
            // The artist may have renamed or moved the folders. Look for the unit by its own name anywhere below the root,
            // so a setup step finds the existing object instead of building a second one.
            return FindByName(root, name);
        }

        // A declared folder object itself, or null when it does not exist (yet).
        public Transform FindFolder(Transform root, string folderKey)
        {
            string path = spec.FolderPath(folderKey);
            foreach (Transform anchor in Anchors(root, null))
            {
                Transform found = anchor.Find(path);
                if (found != null) return found;
            }
            return FindByName(root, spec.Folder(folderKey)?.name);
        }

        // Shallowest descendant with exactly this name (the root itself is not a match), or null.
        public static Transform FindByName(Transform root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name)) return null;
            var queue = new Queue<Transform>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                Transform current = queue.Dequeue();
                foreach (Transform child in current)
                {
                    if (child.name == name) return child;
                    queue.Enqueue(child);
                }
            }
            return null;
        }

        private IEnumerable<Transform> Anchors(Transform root, LayoutKind kind)
        {
            yield return root;
            if (kind != null && kind.atRoot) yield break;
            foreach (string containerPath in spec.targets.Select(t => t.containerPath).Where(p => !string.IsNullOrEmpty(p)).Distinct())
            {
                Transform container = root.Find(containerPath);
                if (container != null) yield return container;
            }
        }
    }
}
