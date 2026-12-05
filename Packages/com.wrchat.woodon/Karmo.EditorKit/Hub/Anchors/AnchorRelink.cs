using System;
using System.Collections.Generic;
using System.Linq;
using Karmo.EditorKit.Hub;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Anchors
{
    // The path for an artist who unpacked the delivered prefab. An unpacked copy no longer follows prefab updates,
    // so the update cannot reach it. Re-link makes a fresh instance of the new prefab and maps the artist's work onto
    // it by anchor id: anchor poses, the root pose, and objects the artist added under the content. The old copy is
    // never deleted; it is switched off, renamed, and its anchors are retired so lookups cannot find two sets.
    public static class AnchorRelink
    {
        public const string RetiredSuffix = " (이전 버전, 확인 뒤 삭제)";

        // Roots whose subtree holds anchors but which are not part of any prefab instance.
        public static List<GameObject> FindUnpacked(IEnumerable<GameObject> sceneRoots)
        {
            var found = new List<GameObject>();
            foreach (var root in sceneRoots)
            {
                if (root == null || !root.activeSelf && root.name.EndsWith(RetiredSuffix, StringComparison.Ordinal)) continue;
                var live = KarmoAnchors.FindAll(root.transform).Where(a => !PrefabUtility.IsPartOfPrefabInstance(a.gameObject)).ToList();
                if (live.Count > 0 && live.Count == KarmoAnchors.FindAll(root.transform).Count) found.Add(root);
            }
            return found;
        }

        public static HubReport Relink(GameObject unpackedRoot, GameObject prefabAsset)
        {
            var report = new HubReport();
            if (unpackedRoot == null) return report.Add(HubStatus.Red, "다시 연결할 오브젝트가 없습니다. 언팩한 배치 오브젝트를 선택하세요.");
            if (prefabAsset == null || !PrefabUtility.IsPartOfPrefabAsset(prefabAsset)) return report.Add(HubStatus.Red, "새 프리팹을 찾지 못했습니다. 패키지를 먼저 가져오세요.");
            if (EditorApplication.isPlayingOrWillChangePlaymode) return report.Add(HubStatus.Red, "Play 를 멈춘 뒤 실행하세요.");
            if (PrefabUtility.IsPartOfPrefabInstance(unpackedRoot)) return report.Add(HubStatus.Yellow, "이 오브젝트는 이미 프리팹 인스턴스라 업데이트가 직접 적용됩니다. 다시 연결이 필요 없습니다.");
            var anchors = KarmoAnchors.FindAll(unpackedRoot.transform);
            if (anchors.Count == 0) return report.Add(HubStatus.Yellow, "앵커가 없는 오브젝트라 연결할 기준이 없습니다.");

            var snapshot = AnchorSnapshot.Capture(new[] { unpackedRoot }, "relink");
            var scene = unpackedRoot.scene;
            var fresh = (GameObject)PrefabUtility.InstantiatePrefab(prefabAsset, scene);
            Undo.RegisterCreatedObjectUndo(fresh, "Karmo relink");
            fresh.transform.SetParent(unpackedRoot.transform.parent, false);
            fresh.transform.SetSiblingIndex(unpackedRoot.transform.GetSiblingIndex() + 1);
            fresh.transform.position = unpackedRoot.transform.position;
            fresh.transform.rotation = unpackedRoot.transform.rotation;
            fresh.transform.localScale = unpackedRoot.transform.localScale;

            var restored = AnchorSnapshot.Restore(new[] { fresh }, snapshot);
            report.Merge(restored.ToHubReport("새 인스턴스에 위치 입히기"));

            // Objects the artist added: not a path that exists in the new instance and not an anchor.
            var oldTransforms = unpackedRoot.GetComponentsInChildren<Transform>(true).Where(t => t != unpackedRoot.transform).ToList();
            var ours = new HashSet<Transform>();
            foreach (var t in oldTransforms)
                if (t.GetComponent<KarmoAnchor>() != null || fresh.transform.Find(KarmoAnchors.PathOf(t, unpackedRoot.transform)) != null) ours.Add(t);
            int moved = 0, kept = 0;
            foreach (var t in oldTransforms)
            {
                if (ours.Contains(t) || t.parent == null || !ours.Contains(t.parent) && t.parent != unpackedRoot.transform) continue;
                if (HasLogic(t))
                {
                    kept++;
                    report.Add(HubStatus.Yellow, "'" + KarmoAnchors.PathOf(t, unpackedRoot.transform) + "' 에 스크립트가 있어 옮기지 않았습니다 (이름이 바뀐 기능 오브젝트일 수 있음). 직접 확인하세요.");
                    continue;
                }
                Transform parent = CounterpartOf(t.parent, unpackedRoot.transform, fresh.transform);
                if (parent == null)
                {
                    kept++;
                    report.Add(HubStatus.Yellow, "'" + KarmoAnchors.PathOf(t, unpackedRoot.transform) + "' 의 부모를 새 인스턴스에서 찾지 못해 옮기지 않았습니다.");
                    continue;
                }
                Undo.SetTransformParent(t, parent, "Karmo relink move");
                moved++;
            }
            report.Add(HubStatus.Green, "아트 작업물 " + moved + "개를 새 인스턴스의 같은 자리로 옮겼습니다" + (kept > 0 ? " (" + kept + "개는 그대로 둠)" : "") + ".");

            foreach (var anchor in KarmoAnchors.FindAll(unpackedRoot.transform))
            {
                Undo.RecordObject(anchor, "Karmo relink retire");
                anchor.retired = true;
                EditorUtility.SetDirty(anchor);
            }
            Undo.RecordObject(unpackedRoot, "Karmo relink old root");
            if (!unpackedRoot.name.EndsWith(RetiredSuffix, StringComparison.Ordinal)) unpackedRoot.name += RetiredSuffix;
            unpackedRoot.SetActive(false);
            if (scene.IsValid()) UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            report.Add(HubStatus.Green, "이전 오브젝트는 지우지 않고 꺼 두었습니다. 새 배치를 확인한 뒤 직접 삭제하세요. 씬을 저장해야 반영됩니다.");
            Selection.activeGameObject = fresh;
            return report;
        }

        private static bool HasLogic(Transform t)
        {
            foreach (var component in t.GetComponentsInChildren<Component>(true))
            {
                if (component == null) return true; // a missing script is not safe to move around
                if (component is Transform || component is Renderer || component is MeshFilter || component is Collider) continue;
                return true;
            }
            return false;
        }

        // The object in the new instance that stands for an object of the old copy: by anchor id, else by path.
        private static Transform CounterpartOf(Transform oldTransform, Transform oldRoot, Transform freshRoot)
        {
            if (oldTransform == oldRoot) return freshRoot;
            var anchor = oldTransform.GetComponent<KarmoAnchor>();
            if (anchor != null)
            {
                var lookup = KarmoAnchors.Find(freshRoot, anchor.kind, anchor.index);
                if (lookup.Found) return lookup.transform;
            }
            return freshRoot.Find(KarmoAnchors.PathOf(oldTransform, oldRoot));
        }
    }
}
