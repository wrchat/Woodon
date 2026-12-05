using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // A before/after record of every serialized object reference under a root, used to prove a reparent kept them.
    // References are recorded by logical identity (path without the layout's folder names, component type and
    // occurrence), so the record survives both the move and a save-and-reload of the asset.
    public sealed class ReferenceSnapshot
    {
        public readonly Dictionary<string, string> references = new Dictionary<string, string>();
        public readonly Dictionary<string, string> poses = new Dictionary<string, string>();
        // World pose, anchors, size, pivot and anchored position of every RectTransform. Kept apart from the world pose: edit-mode layout
        // scripts recompute these when an object is reparented, so a difference is reported as drift and is not fatal.
        public readonly Dictionary<string, string> rects = new Dictionary<string, string>();
        public int objectCount;

        public static ReferenceSnapshot Capture(Transform root, ICollection<string> ignoredFolderNames)
        {
            var snapshot = new ReferenceSnapshot();
            // Objects that are never saved (for example sub meshes TMP regenerates after a reparent) are not part of the asset.
            var all = root.GetComponentsInChildren<Transform>(true).Where(t => (t.gameObject.hideFlags & (HideFlags.DontSave | HideFlags.HideInHierarchy)) == 0).ToArray();
            snapshot.objectCount = all.Count(t => !ignoredFolderNames.Contains(t.name) || t == root);
            foreach (var transform in all)
            {
                if (ignoredFolderNames.Contains(transform.name) && transform != root) continue;
                // UI rects are driven by edit-mode layout scripts (their world pose follows their size), so they are drift, not a fatal pose.
                if (transform is RectTransform rectTransform) snapshot.rects[Identity(transform, root, ignoredFolderNames)] = Pose(transform) + "|" + RectValues(rectTransform);
                else snapshot.poses[Identity(transform, root, ignoredFolderNames)] = Pose(transform);
                var components = transform.GetComponents<Component>();
                var counters = new Dictionary<Type, int>();
                foreach (var component in components)
                {
                    if (component == null) continue;
                    Type type = component.GetType();
                    counters.TryGetValue(type, out int occurrence);
                    counters[type] = occurrence + 1;
                    string owner = Identity(transform, root, ignoredFolderNames) + "#" + type.Name + "#" + occurrence;
                    var serialized = new SerializedObject(component);
                    var property = serialized.GetIterator();
                    bool enter = true;
                    while (property.Next(enter))
                    {
                        enter = property.propertyType == SerializedPropertyType.Generic || property.isArray;
                        if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                        // Parent and child links are the hierarchy itself and change by design; the pose check covers them.
                        if (component is Transform && (property.propertyPath.StartsWith("m_Children") || property.propertyPath == "m_Father")) continue;
                        snapshot.references[owner + "|" + property.propertyPath] = Describe(property.objectReferenceValue, root, ignoredFolderNames);
                    }
                }
            }
            return snapshot;
        }

        // Empty list means every reference and every world pose matches (rect values are compared by LayoutDrift).
        public static List<string> Compare(ReferenceSnapshot before, ReferenceSnapshot after)
        {
            var problems = new List<string>();
            if (before.objectCount != after.objectCount) problems.Add("object count " + before.objectCount + " -> " + after.objectCount);
            foreach (var pair in before.references)
            {
                if (!after.references.TryGetValue(pair.Key, out string value)) problems.Add("reference lost: " + pair.Key);
                else if (value != pair.Value) problems.Add("reference changed: " + pair.Key + " : " + pair.Value + " -> " + value);
            }
            foreach (var key in after.references.Keys.Where(k => !before.references.ContainsKey(k))) problems.Add("reference appeared: " + key);
            foreach (var key in after.poses.Keys.Where(k => !before.poses.ContainsKey(k))) problems.Add("object appeared: " + key);
            foreach (var pair in before.poses)
            {
                if (!after.poses.TryGetValue(pair.Key, out string value)) problems.Add("object lost: " + pair.Key);
                else if (value != pair.Value) problems.Add("pose changed: " + pair.Key + " : " + pair.Value + " -> " + value);
            }
            return problems;
        }

        // Rect values that differ between two snapshots. Not an error by itself: the world pose and every reference are checked in Compare.
        public static List<string> LayoutDrift(ReferenceSnapshot before, ReferenceSnapshot after)
        {
            var drift = new List<string>();
            foreach (var pair in before.rects)
                if (after.rects.TryGetValue(pair.Key, out string value) && value != pair.Value) drift.Add(pair.Key + " : " + pair.Value + " -> " + value);
            return drift;
        }

        private static string Describe(UnityEngine.Object target, Transform root, ICollection<string> ignored)
        {
            if (target == null) return "null";
            string assetPath = AssetDatabase.GetAssetPath(target);
            if (!string.IsNullOrEmpty(assetPath) && !(target is Component) && !(target is GameObject)) return "asset:" + assetPath + "#" + target.name;
            Transform transform = target is Component c ? c.transform : (target as GameObject)?.transform;
            if (transform == null) return "object:" + target.GetType().Name + "#" + target.name;
            if (!transform.IsChildOf(root)) return "outside:" + assetPath + HierarchyPlanner.PathOf(transform);
            string kind = target is Component component ? component.GetType().Name + "#" + OccurrenceOf(component) : "GameObject";
            return Identity(transform, root, ignored) + "#" + kind;
        }

        private static int OccurrenceOf(Component component)
        {
            int count = 0;
            foreach (var other in component.GetComponents<Component>())
            {
                if (other == component) return count;
                if (other != null && other.GetType() == component.GetType()) count++;
            }
            return count;
        }

        // Path from the root with folder objects removed. Same-named siblings are numbered so paths stay unique.
        private static string Identity(Transform transform, Transform root, ICollection<string> ignored)
        {
            var parts = new List<string>();
            for (Transform t = transform; t != null; t = t.parent)
            {
                if (t != root && ignored.Contains(t.name)) continue;
                int sameName = 0;
                if (t.parent != null)
                    for (int i = 0; i < t.parent.childCount; i++)
                    {
                        Transform sibling = t.parent.GetChild(i);
                        if (sibling == t) break;
                        if (sibling.name == t.name) sameName++;
                    }
                parts.Insert(0, t == root ? "<root>" : t.name + (sameName > 0 ? "[" + sameName + "]" : ""));
                if (t == root) break;
            }
            return string.Join("/", parts);
        }

        private static string Pose(Transform transform)
        {
            Matrix4x4 m = transform.localToWorldMatrix;
            return string.Join(",", Enumerable.Range(0, 16).Select(i => Math.Round(m[i], 4).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)));
        }

        private static string RectValues(RectTransform rect)
        {
            return rect.anchorMin.ToString() + rect.anchorMax + rect.anchoredPosition3D + rect.sizeDelta + rect.pivot;
        }
    }
}
