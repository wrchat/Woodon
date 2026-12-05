using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Anchors
{
    public enum AnchorMatch { None, Component, Name, Path }

    public sealed class AnchorLookup
    {
        public string id = "";
        public AnchorMatch match;
        public Transform transform;
        public KarmoAnchor component;
        public readonly List<Transform> duplicates = new List<Transform>();
        public string note = "";
        public bool Found => transform != null;
    }

    // Anchor lookup. Order: the KarmoAnchor component, then the name convention, then a recorded path. It never
    // creates an object. A miss or a duplicate comes back as a Korean note for the caller to report.
    public static class KarmoAnchors
    {
        public static readonly string[] DefaultNameTemplates = { "{kind} {n}", "{kind}_{n}", "{kind}-{n}", "{kind}{n}" };

        public static List<KarmoAnchor> FindAll(Transform root, bool includeRetired = false)
        {
            var list = new List<KarmoAnchor>();
            if (root == null) return list;
            foreach (var anchor in root.GetComponentsInChildren<KarmoAnchor>(true))
                if (anchor != null && (includeRetired || !anchor.retired)) list.Add(anchor);
            list.Sort((a, b) => string.CompareOrdinal(OrderKey(a.transform, root), OrderKey(b.transform, root)));
            return list;
        }

        public static AnchorLookup Find(Transform root, string kind, int index, string pathHint = null, IList<string> nameTemplates = null)
        {
            var result = new AnchorLookup { id = KarmoAnchor.MakeId(kind, index) };
            if (root == null)
            {
                result.note = "검색을 시작할 오브젝트가 없습니다.";
                return result;
            }

            var components = FindAll(root).Where(a => a.kind == kind && a.index == index).ToList();
            if (components.Count > 0)
            {
                result.match = AnchorMatch.Component;
                result.component = components[0];
                result.transform = components[0].transform;
                foreach (var extra in components.Skip(1)) result.duplicates.Add(extra.transform);
                if (components.Count > 1)
                    result.note = "같은 ID " + result.id + " 앵커가 " + components.Count + "개 있습니다. 첫 번째만 사용했습니다: " + string.Join(", ", components.Select(c => PathOf(c.transform, root))) + ". 하나만 남기세요.";
                return result;
            }

            var templates = nameTemplates ?? DefaultNameTemplates;
            var byName = new List<Transform>();
            foreach (var candidate in root.GetComponentsInChildren<Transform>(true))
            {
                var own = candidate.GetComponent<KarmoAnchor>();
                if (own != null) continue; // a marked object is somebody else's anchor (or retired), never a name guess
                if (NameMatches(candidate.name, kind, index, templates)) byName.Add(candidate);
            }
            if (byName.Count > 0)
            {
                byName.Sort((a, b) => string.CompareOrdinal(OrderKey(a, root), OrderKey(b, root)));
                result.match = AnchorMatch.Name;
                result.transform = byName[0];
                foreach (var extra in byName.Skip(1)) result.duplicates.Add(extra);
                result.note = "KarmoAnchor 표식이 없어 이름으로 찾았습니다: " + PathOf(byName[0], root) + (byName.Count > 1 ? " (같은 이름 후보 " + byName.Count + "개, 첫 번째 사용)" : "");
                return result;
            }

            if (!string.IsNullOrEmpty(pathHint))
            {
                Transform byPath = root.Find(pathHint);
                if (byPath == null && pathHint.StartsWith(root.name + "/", StringComparison.Ordinal)) byPath = root.Find(pathHint.Substring(root.name.Length + 1));
                if (byPath != null && byPath.GetComponent<KarmoAnchor>() == null)
                {
                    result.match = AnchorMatch.Path;
                    result.transform = byPath;
                    result.note = "표식과 이름으로는 못 찾아 기록된 경로로 찾았습니다: " + pathHint;
                    return result;
                }
            }

            result.note = "앵커 " + result.id + " 를 찾지 못했습니다 (표식, 이름, 경로 모두 실패). 새로 만들지 않았습니다.";
            return result;
        }

        // Adds the marker to an existing object. Idempotent; refuses to create a second anchor with an id already
        // present under the search root.
        public static KarmoAnchor Ensure(Transform target, string kind, int index, Transform searchRoot = null)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            var existing = target.GetComponent<KarmoAnchor>();
            if (existing != null)
            {
                if (existing.kind == kind && existing.index == index) return existing;
                Undo.RecordObject(existing, "Karmo anchor id");
                existing.kind = kind;
                existing.index = index;
                EditorUtility.SetDirty(existing);
                return existing;
            }
            var root = searchRoot != null ? searchRoot : target.root;
            if (FindAll(root).Any(a => a.kind == kind && a.index == index))
                throw new InvalidOperationException("같은 ID 의 앵커가 이미 있습니다: " + KarmoAnchor.MakeId(kind, index));
            var added = Undo.AddComponent<KarmoAnchor>(target.gameObject);
            added.kind = kind;
            added.index = index;
            EditorUtility.SetDirty(added);
            return added;
        }

        public static bool NameMatches(string name, string kind, int index, IList<string> templates)
        {
            foreach (string template in templates)
            {
                string expected = template.Replace("{kind}", kind).Replace("{n}", index.ToString());
                if (string.Equals(name, expected, StringComparison.OrdinalIgnoreCase)) return true;
                if (name.StartsWith(expected + " (", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // Path from the scene root (root == null) or from a given root, without the root itself.
        public static string PathOf(Transform transform, Transform root)
        {
            if (transform == null) return "";
            var names = new List<string>();
            for (var current = transform; current != null && current != root; current = current.parent) names.Add(current.name);
            names.Reverse();
            return string.Join("/", names);
        }

        // Which instance an anchor belongs to: the outermost prefab instance (source asset + instance name), or the
        // top-level object for unpacked content. Used only to tell apart two instances that share anchor ids.
        public static string ScopeKey(Transform transform)
        {
            if (transform == null) return "";
            var instance = PrefabUtility.GetOutermostPrefabInstanceRoot(transform.gameObject);
            if (instance != null)
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(instance);
                return "prefab:" + (source != null ? AssetDatabase.GetAssetPath(source) : "") + "@" + instance.name;
            }
            return "object:" + transform.root.name;
        }

        private static string OrderKey(Transform transform, Transform root)
        {
            var indices = new List<int>();
            for (var current = transform; current != null && current != root; current = current.parent) indices.Add(current.GetSiblingIndex());
            indices.Reverse();
            var key = new StringBuilder(indices.Count.ToString("D3"));
            foreach (int i in indices) key.Append('/').Append(i.ToString("D5"));
            return key.ToString();
        }
    }
}
