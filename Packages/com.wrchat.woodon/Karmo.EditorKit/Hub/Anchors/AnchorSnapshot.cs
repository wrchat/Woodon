using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Karmo.EditorKit.Hub;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Karmo.EditorKit.Anchors
{
    [Serializable]
    public sealed class AnchorRecord
    {
        public string id = "";
        public string kind = "";
        public int index;
        public string name = "";
        public string path = "";        // from the scene root
        public string parentPath = "";
        public string scopeKey = "";
        public Vector3 position;        // world
        public Quaternion rotation = Quaternion.identity; // world
        public Vector3 scale = Vector3.one;               // world (lossy)
        public Vector3 localScale = Vector3.one;
    }

    [Serializable]
    public sealed class AnchorSnapshotData
    {
        public int schema = 1;
        public string capturedAt = "";
        public string source = "";
        public List<AnchorRecord> anchors = new List<AnchorRecord>();

        public string ToJson() { return JsonUtility.ToJson(this, true); }

        public static AnchorSnapshotData FromJson(string json)
        {
            try
            {
                var data = JsonUtility.FromJson<AnchorSnapshotData>(json);
                return data != null && data.anchors != null ? data : null;
            }
            catch (Exception) { return null; }
        }
    }

    [Serializable]
    public sealed class AnchorSnapshotSet
    {
        public int schema = 1;
        public string capturedAt = "";
        public List<AnchorSnapshotData> items = new List<AnchorSnapshotData>();

        public string ToJson() { return JsonUtility.ToJson(this, true); }

        public static AnchorSnapshotSet FromJson(string json)
        {
            try
            {
                var set = JsonUtility.FromJson<AnchorSnapshotSet>(json);
                return set != null && set.items != null ? set : null;
            }
            catch (Exception) { return null; }
        }
    }

    public enum RestoreStatus { Unchanged, Restored, Missing, Ambiguous }

    public sealed class RestoreEntry
    {
        public string id = "";
        public RestoreStatus status;
        public string how = "컴포넌트";
        public string message = "";
        public bool Changed => status == RestoreStatus.Restored;
    }

    public sealed class RestoreReport
    {
        public readonly List<RestoreEntry> entries = new List<RestoreEntry>();
        public int Changed => entries.Count(e => e.Changed);
        public int Missing => entries.Count(e => e.status == RestoreStatus.Missing);
        public int Ambiguous => entries.Count(e => e.status == RestoreStatus.Ambiguous);
        public int Fallback => entries.Count(e => e.how != "컴포넌트" && e.status != RestoreStatus.Missing && e.status != RestoreStatus.Ambiguous);

        public HubReport ToHubReport(string label)
        {
            var report = new HubReport();
            var status = Missing + Ambiguous > 0 ? HubStatus.Yellow : HubStatus.Green;
            report.Add(status, label + ": 앵커 " + entries.Count + "개, 위치 복원 " + Changed + "개, 변경 없음 " + entries.Count(e => e.status == RestoreStatus.Unchanged) +
                "개, 못 찾음 " + Missing + "개, 모호함 " + Ambiguous + "개" + (Fallback > 0 ? ", 이름/경로로 찾음 " + Fallback + "개" : ""));
            foreach (var entry in entries)
                if (entry.status != RestoreStatus.Unchanged || entry.how != "컴포넌트" || entry.message.Length > 0)
                    report.Add(entry.status == RestoreStatus.Restored || entry.status == RestoreStatus.Unchanged ? HubStatus.Green : HubStatus.Yellow,
                        entry.id + " (" + entry.how + "): " + entry.message);
            return report;
        }
    }

    // Captures the world pose of every anchor and puts it back by anchor id. Only the pose is restored: never the
    // parent (a hierarchy layout may legitimately move an anchor into a folder) and never the object's existence.
    public static class AnchorSnapshot
    {
        private const float PositionTolerance = 1e-4f;
        private const float AngleTolerance = 0.01f;
        private const float ScaleTolerance = 1e-4f;

        public static AnchorSnapshotData Capture(IEnumerable<GameObject> roots, string source)
        {
            var data = new AnchorSnapshotData { capturedAt = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss"), source = source ?? "" };
            var seen = new HashSet<KarmoAnchor>();
            foreach (var root in roots)
            {
                if (root == null) continue;
                foreach (var anchor in KarmoAnchors.FindAll(root.transform))
                {
                    if (!seen.Add(anchor)) continue;
                    var t = anchor.transform;
                    data.anchors.Add(new AnchorRecord
                    {
                        id = anchor.Id,
                        kind = anchor.kind,
                        index = anchor.index,
                        name = t.name,
                        path = KarmoAnchors.PathOf(t, null),
                        parentPath = KarmoAnchors.PathOf(t.parent, null),
                        scopeKey = KarmoAnchors.ScopeKey(t),
                        position = t.position,
                        rotation = t.rotation,
                        scale = t.lossyScale,
                        localScale = t.localScale
                    });
                }
            }
            return data;
        }

        public static RestoreReport Restore(IEnumerable<GameObject> roots, AnchorSnapshotData data, bool dryRun = false)
        {
            var report = new RestoreReport();
            if (data == null) return report;
            var rootList = roots.Where(r => r != null).Distinct().ToList();
            var all = new List<KarmoAnchor>();
            foreach (var root in rootList) all.AddRange(KarmoAnchors.FindAll(root.transform));
            all = all.Distinct().ToList();

            foreach (var record in data.anchors)
            {
                var entry = new RestoreEntry { id = record.id };
                report.entries.Add(entry);
                Transform target = null;
                var candidates = all.Where(a => a.kind == record.kind && a.index == record.index).ToList();
                if (candidates.Count > 1)
                {
                    var scoped = candidates.Where(a => KarmoAnchors.ScopeKey(a.transform) == record.scopeKey).ToList();
                    var pool = scoped.Count > 0 ? scoped : candidates;
                    if (pool.Count > 1)
                    {
                        var byPath = pool.Where(a => KarmoAnchors.PathOf(a.transform, null) == record.path).ToList();
                        if (byPath.Count > 0) pool = byPath; // when no path matches, keep all and report ambiguity below
                    }
                    candidates = pool;
                }
                if (candidates.Count == 1)
                {
                    target = candidates[0].transform;
                }
                else if (candidates.Count > 1)
                {
                    entry.status = RestoreStatus.Ambiguous;
                    entry.message = "같은 ID 의 앵커가 여러 개라 어느 것인지 알 수 없어 건너뜀. 하나만 남기고 다시 실행하세요.";
                    continue;
                }
                else
                {
                    var found = new List<AnchorLookup>();
                    foreach (var root in rootList)
                    {
                        string hint = record.path.StartsWith(root.name + "/", StringComparison.Ordinal) ? record.path.Substring(root.name.Length + 1) : null;
                        var lookup = KarmoAnchors.Find(root.transform, record.kind, record.index, hint);
                        if (lookup.Found) found.Add(lookup);
                    }
                    if (found.Count > 1)
                    {
                        var scoped = found.Where(f => KarmoAnchors.ScopeKey(f.transform) == record.scopeKey).ToList();
                        if (scoped.Count == 1) found = scoped;
                    }
                    if (found.Count == 1)
                    {
                        target = found[0].transform;
                        entry.how = found[0].match == AnchorMatch.Name ? "이름" : "경로";
                    }
                    else if (found.Count > 1)
                    {
                        entry.status = RestoreStatus.Ambiguous;
                        entry.message = "이름이나 경로로 찾은 후보가 " + found.Count + "개라 건너뜀.";
                        continue;
                    }
                    else
                    {
                        entry.status = RestoreStatus.Missing;
                        entry.message = "찾지 못했습니다 (표식, 이름, 경로 모두 실패). 지워졌을 수 있습니다. 새로 만들지 않았습니다. 되돌리기로 복구하거나 개발자에게 알리세요.";
                        continue;
                    }
                }

                bool changed = ApplyPose(target, record, dryRun);
                entry.status = changed ? RestoreStatus.Restored : RestoreStatus.Unchanged;
                string parentNow = KarmoAnchors.PathOf(target.parent, null);
                string note = parentNow != record.parentPath ? "부모 경로가 바뀜 (" + record.parentPath + " -> " + parentNow + "), 부모는 건드리지 않고 월드 위치만 맞춤. " : "";
                entry.message = note + (changed ? (dryRun ? "복원 필요" : "위치를 기록대로 복원") : "이미 기록과 같음");
                if (entry.how != "컴포넌트") entry.message += " (KarmoAnchor 표식 없음)";
            }
            return report;
        }

        private static bool ApplyPose(Transform t, AnchorRecord record, bool dryRun)
        {
            bool positionDiffers = (t.position - record.position).sqrMagnitude > PositionTolerance * PositionTolerance;
            bool rotationDiffers = Quaternion.Angle(t.rotation, record.rotation) > AngleTolerance;
            Vector3 wantLocalScale = LocalScaleFor(t, record.scale);
            bool scaleDiffers = (t.localScale - wantLocalScale).sqrMagnitude > ScaleTolerance * ScaleTolerance;
            if (!positionDiffers && !rotationDiffers && !scaleDiffers) return false;
            if (dryRun) return true;

            Undo.RecordObject(t, "Karmo anchor restore");
            if (positionDiffers) t.position = record.position;
            if (rotationDiffers) t.rotation = record.rotation;
            if (scaleDiffers) t.localScale = wantLocalScale;
            if (PrefabUtility.IsPartOfPrefabInstance(t.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(t);
            EditorUtility.SetDirty(t);
            var scene = t.gameObject.scene;
            if (scene.IsValid() && scene.isLoaded) EditorSceneManager.MarkSceneDirty(scene);
            return true;
        }

        private static Vector3 LocalScaleFor(Transform t, Vector3 worldScale)
        {
            Vector3 parent = t.parent != null ? t.parent.lossyScale : Vector3.one;
            return new Vector3(
                Mathf.Abs(parent.x) > 1e-6f ? worldScale.x / parent.x : t.localScale.x,
                Mathf.Abs(parent.y) > 1e-6f ? worldScale.y / parent.y : t.localScale.y,
                Mathf.Abs(parent.z) > 1e-6f ? worldScale.z / parent.z : t.localScale.z);
        }
    }
}
