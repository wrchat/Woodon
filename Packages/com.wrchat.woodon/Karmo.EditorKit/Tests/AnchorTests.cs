using System;
using System.Linq;
using Karmo.EditorKit.Anchors;
using Karmo.EditorKit.Hub;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Karmo.EditorKit.Tests
{
    public static class AnchorTests
    {
        private static readonly Vector3[] Moved =
        {
            new Vector3(10, 1, 0), new Vector3(12, 1, 3), new Vector3(14, 2, 0)
        };

        private static GameObject FindInstance(Scene scene, string assetPath)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(root);
                if (source != null && AssetDatabase.GetAssetPath(source) == assetPath) return root;
            }
            return null;
        }

        private static Transform Slot(GameObject root, int slot)
        {
            return KarmoAnchors.Find(root.transform, "Slot", slot).transform;
        }

        // (a) Lookup tolerance: rename, move to another parent, delete, name fallback, path fallback, duplicates, retired.
        [KarmoTest]
        public static void LookupTolerance(KarmoTestContext t)
        {
            var scene = Scratch.NewScene("lookup");
            SceneManager.SetActiveScene(scene);
            var root = new GameObject("Root").transform;
            var folderA = Scratch.Child(root, "A", Vector3.zero).transform;
            var folderB = Scratch.Child(root, "B", Vector3.zero).transform;
            var s1 = Scratch.AddSlot(folderA, 1);
            var s2 = Scratch.AddSlot(folderA, 2);
            var s3 = Scratch.AddSlot(folderA, 3);

            var r = KarmoAnchors.Find(root, "Slot", 1);
            t.True(r.Found && r.match == AnchorMatch.Component && r.transform == s1.transform, "컴포넌트로 찾기");

            s1.name = "내가 바꾼 이름";
            r = KarmoAnchors.Find(root, "Slot", 1);
            t.True(r.Found && r.match == AnchorMatch.Component && r.transform == s1.transform, "이름을 바꿔도 컴포넌트로 찾기");

            s2.transform.SetParent(folderB, true);
            r = KarmoAnchors.Find(root, "Slot", 2);
            t.True(r.Found && r.transform == s2.transform, "다른 부모로 옮겨도 찾기");

            UnityEngine.Object.DestroyImmediate(s3);
            int objectsBefore = root.GetComponentsInChildren<Transform>(true).Length;
            int anchorsBefore = KarmoAnchors.FindAll(root).Count;
            r = KarmoAnchors.Find(root, "Slot", 3);
            t.True(!r.Found && r.match == AnchorMatch.None, "삭제된 앵커는 못 찾음으로 보고");
            t.True(r.note.Contains("만들지 않았습니다"), "삭제 보고에 '새로 만들지 않음' 문구");
            t.Equal(objectsBefore, root.GetComponentsInChildren<Transform>(true).Length, "찾기는 오브젝트를 만들지 않음");
            t.Equal(anchorsBefore, KarmoAnchors.FindAll(root).Count, "찾기는 앵커를 만들지 않음");

            UnityEngine.Object.DestroyImmediate(s2.GetComponent<KarmoAnchor>());
            s2.name = "Slot 2";
            r = KarmoAnchors.Find(root, "Slot", 2);
            t.True(r.Found && r.match == AnchorMatch.Name && r.transform == s2.transform, "표식이 없으면 이름 규칙으로 찾기");
            s2.name = "칸 2 (설명)";
            r = KarmoAnchors.Find(root, "Slot", 2);
            t.True(!r.Found, "선언하지 않은 이름 형식은 추측하지 않음");
            r = KarmoAnchors.Find(root, "Slot", 2, null, new[] { "칸 {n}" });
            t.True(r.Found && r.match == AnchorMatch.Name, "선언한 이름 형식(괄호 설명 허용)으로 찾기");
            s2.name = "Whatever";
            r = KarmoAnchors.Find(root, "Slot", 2, "B/Whatever");
            t.True(r.Found && r.match == AnchorMatch.Path, "기록된 경로로 찾기");

            var duplicate = Scratch.AddSlot(folderB, 1);
            r = KarmoAnchors.Find(root, "Slot", 1);
            t.Equal(1, r.duplicates.Count, "같은 ID 중복 보고");
            t.True(r.note.Contains("같은 ID"), "중복 안내 문구");
            t.True(r.transform == s1.transform, "중복이면 계층 앞쪽(얕고 형제 순서가 빠른) 것을 일관되게 선택");

            s1.GetComponent<KarmoAnchor>().retired = true;
            r = KarmoAnchors.Find(root, "Slot", 1);
            t.True(r.Found && r.transform == duplicate.transform && r.duplicates.Count == 0, "폐기 표시한 앵커는 조회에서 제외");

            var plain = Scratch.Child(root, "Plain", Vector3.zero).transform;
            var other = Scratch.Child(root, "Other", Vector3.zero).transform;
            var first = KarmoAnchors.Ensure(plain, "Cam", 1, root);
            var again = KarmoAnchors.Ensure(plain, "Cam", 1, root);
            t.True(first == again && plain.GetComponents<KarmoAnchor>().Length == 1, "Ensure 는 멱등");
            bool refused = false;
            try { KarmoAnchors.Ensure(other, "Cam", 1, root); }
            catch (InvalidOperationException) { refused = true; }
            t.True(refused, "Ensure 는 같은 ID 의 두 번째 앵커를 만들지 않음");
            t.True(KarmoAnchors.Find(null, "Slot", 1).note.Length > 0, "시작 오브젝트가 null 이어도 예외 없이 보고");
        }

        // (b) Snapshot/restore round trip, idempotence, dry run, missing, ambiguous, parent untouched.
        [KarmoTest]
        public static void SnapshotRoundTrip(KarmoTestContext t)
        {
            var scene = Scratch.NewScene("snapshot");
            SceneManager.SetActiveScene(scene);
            var root = new GameObject("Root");
            root.transform.position = new Vector3(5, 0, 0);
            var folder = Scratch.Child(root.transform, "F", Vector3.zero).transform;
            var other = Scratch.Child(root.transform, "Other", Vector3.zero).transform;
            var slots = Enumerable.Range(1, 4).Select(i => Scratch.AddSlot(folder, i)).ToArray();
            slots[1].transform.rotation = Quaternion.Euler(0, 45, 0);
            slots[2].transform.localScale = new Vector3(2, 2, 2);

            var snapshot = AnchorSnapshot.Capture(new[] { root }, "unit");
            t.Equal(4, snapshot.anchors.Count, "앵커 4개 기록");
            var loaded = AnchorSnapshotData.FromJson(snapshot.ToJson());
            t.True(loaded != null && loaded.anchors.Count == 4, "JSON 왕복");
            t.Near(snapshot.anchors[0].position, loaded.anchors[0].position, "JSON 왕복 위치");
            t.True(AnchorSnapshotData.FromJson("{not json") == null, "깨진 JSON 은 null");

            slots[0].transform.position += new Vector3(3, 0, 1);
            slots[0].name = "renamed";
            slots[1].transform.rotation = Quaternion.identity;
            slots[2].transform.localScale = Vector3.one;
            slots[3].transform.SetParent(other, true);
            slots[3].transform.position = new Vector3(-4, 2, 2);

            var report = AnchorSnapshot.Restore(new[] { root }, loaded);
            t.Equal(4, report.Changed, "4개 모두 복원");
            for (int i = 0; i < 4; i++)
            {
                var record = loaded.anchors[i];
                t.Near(record.position, slots[i].transform.position, "위치 복원 " + record.id);
                t.True(Quaternion.Angle(record.rotation, slots[i].transform.rotation) < 0.05f, "회전 복원 " + record.id);
                t.Near(record.scale, slots[i].transform.lossyScale, "크기 복원 " + record.id);
            }
            t.True(slots[3].transform.parent == other, "부모는 되돌리지 않음 (하이어라키 정리와 충돌 방지)");
            t.True(report.entries.Any(e => e.message.Contains("부모 경로가 바뀜")), "부모 경로 변경을 보고");

            t.Equal(0, AnchorSnapshot.Restore(new[] { root }, loaded).Changed, "두 번째 복원은 변경 0 (멱등)");

            Scratch.Move(slots[0].transform, slots[0].transform.position + Vector3.up * 2);
            var dry = AnchorSnapshot.Restore(new[] { root }, loaded, true);
            t.Equal(1, dry.Changed, "dry run 은 복원 필요 1개를 보고");
            t.True(Mathf.Abs(slots[0].transform.position.y - loaded.anchors[0].position.y - 2) < 1e-3f, "dry run 은 바꾸지 않음");
            AnchorSnapshot.Restore(new[] { root }, loaded);

            UnityEngine.Object.DestroyImmediate(slots[1]);
            int objects = root.GetComponentsInChildren<Transform>(true).Length;
            var missing = AnchorSnapshot.Restore(new[] { root }, loaded);
            t.Equal(1, missing.Missing, "지워진 앵커는 못 찾음으로 보고");
            t.Equal(objects, root.GetComponentsInChildren<Transform>(true).Length, "복원은 앵커를 새로 만들지 않음");
            t.True(missing.ToHubReport("x").lines.Any(l => l.Value.Contains("못 찾음 1")), "한국어 요약에 못 찾음 개수");

            var second = new GameObject("Root2");
            var strayAnchor = Scratch.AddSlot(second.transform, 1);
            var scoped = AnchorSnapshot.Restore(new[] { root, second }, loaded);
            t.Equal(0, scoped.Ambiguous, "다른 뿌리의 같은 ID 는 범위(scope)로 구분");
            t.True(strayAnchor.transform.position == second.transform.position + strayAnchor.transform.localPosition, "다른 뿌리의 앵커는 건드리지 않음");

            var twin = Scratch.AddSlot(folder, 1);
            twin.name = slots[0].name;
            var ambiguous = AnchorSnapshot.Restore(new[] { root }, loaded);
            t.True(ambiguous.Ambiguous == 1, "경로까지 같은 중복은 추측하지 않고 모호함으로 보고");
        }

        // (c) Artist simulation on a prefab instance and a prefab variant, then the package is replaced by a newer version.
        [KarmoTest]
        public static void ArtistSimulationPrefabInstance(KarmoTestContext t)
        {
            string aPath = Scratch.MakeKitPrefab("Kit", 3);
            string vPath = Scratch.Folder + "/Kit_Art.prefab";
            var temp = Scratch.NewScene("temp");
            SceneManager.SetActiveScene(temp);
            var tempInstance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(aPath));
            tempInstance.transform.Find("Core/Lamp").GetComponent<Light>().color = Color.red;
            PrefabUtility.SaveAsPrefabAsset(tempInstance, vPath);
            UnityEngine.Object.DestroyImmediate(tempInstance);
            t.True(PrefabUtility.GetPrefabAssetType(AssetDatabase.LoadAssetAtPath<GameObject>(vPath)) == PrefabAssetType.Variant, "프리팹 베리언트 생성");
            EditorSceneManager.CloseScene(temp, true);

            var scene = Scratch.NewScene("art");
            SceneManager.SetActiveScene(scene);
            var instA = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(aPath), scene);
            var instV = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(vPath), scene);
            instV.transform.position = new Vector3(0, 0, 20);
            for (int i = 1; i <= 3; i++)
            {
                Scratch.Move(Slot(instA, i), Moved[i - 1]);
                Scratch.Move(Slot(instV, i), Moved[i - 1] + new Vector3(0, 0, 20));
            }
            var extraModel = new GameObject("ArtistModel");
            extraModel.transform.position = new Vector3(3, 3, 3);
            var extraChild = Scratch.Child(Slot(instA, 1), "ArtistExtra", new Vector3(0, 1, 0));
            EditorSceneManager.SaveScene(scene);
            var snapshot = AnchorSnapshot.Capture(scene.GetRootGameObjects(), scene.path);
            t.Equal(6, snapshot.anchors.Count, "기록된 앵커 6개 (인스턴스 2개 x 3)");

            Scratch.ReplaceWithNewerVersion(aPath, contents =>
            {
                Scratch.AddSlot(contents.transform.Find("Layout"), 4);
                contents.transform.Find("Core/Lamp").GetComponent<Light>().intensity = 2f;
            });
            scene = Scratch.Reopen(scene);
            instA = FindInstance(scene, aPath);
            instV = FindInstance(scene, vPath);
            t.True(instA != null && instV != null, "다시 열면 두 인스턴스가 연결돼 있음");
            if (instA == null || instV == null) return;

            var roots = scene.GetRootGameObjects();
            var dry = AnchorSnapshot.Restore(roots, snapshot, true);
            t.Note("새 패키지를 가져온 직후 prefab override 만으로 유지된 위치: " + (6 - dry.Changed) + "/6 (복원 필요 " + dry.Changed + ")");
            t.Equal(0, dry.Changed, "ID 유지 가설: 같은 파일 ID 의 새 버전이면 위치 override 가 복원 없이 살아남음");

            var report = AnchorSnapshot.Restore(roots, snapshot);
            t.Equal(0, report.Missing + report.Ambiguous, "복원에서 못 찾음/모호함 없음");
            for (int i = 1; i <= 3; i++)
            {
                t.Near(Moved[i - 1], Slot(instA, i).position, "A 앵커 " + i + " 위치 유지");
                t.Near(Moved[i - 1] + new Vector3(0, 0, 20), Slot(instV, i).position, "베리언트 앵커 " + i + " 위치 유지");
            }
            t.Near(new Vector3(6, 0, 0), Slot(instA, 4).position, "새 앵커 4 는 기본 위치");
            t.Near(new Vector3(6, 0, 20), Slot(instV, 4).position, "베리언트의 새 앵커 4 도 기본 위치");
            t.True(GameObject.Find("ArtistModel") != null, "아트가 만든 별도 오브젝트 유지");
            var keptExtra = Slot(instA, 1).Find("ArtistExtra");
            t.True(keptExtra != null, "인스턴스 안에 아트가 넣은 오브젝트 유지");
            t.Equal(Color.red, instV.transform.Find("Core/Lamp").GetComponent<Light>().color, "베리언트의 색 override 유지");
            t.Equal(2f, instA.transform.Find("Core/Lamp").GetComponent<Light>().intensity, "새 버전의 바뀐 값이 반영됨");
            t.Equal(4, KarmoAnchors.FindAll(instA.transform).Count, "A 앵커 4개, 중복 없음");
            t.Equal(4, KarmoAnchors.FindAll(instV.transform).Count, "베리언트 앵커 4개, 중복 없음");
            t.Equal(8, UnityEngine.Object.FindObjectsOfType<KarmoAnchor>(true).Length, "씬 전체 앵커 8개");
            t.Equal(0, AnchorSnapshot.Restore(roots, snapshot).Changed, "복원을 다시 해도 변경 0 (멱등)");
        }

        // (c, negative control) A newer prefab whose objects got NEW file ids. Unity may drop the overrides; the
        // restore must still put every anchor back by anchor id.
        [KarmoTest]
        public static void ArtistSimulationRegeneratedPrefab(KarmoTestContext t)
        {
            string aPath = Scratch.MakeKitPrefab("Kit", 3);
            var scene = Scratch.NewScene("regen");
            SceneManager.SetActiveScene(scene);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(aPath), scene);
            for (int i = 1; i <= 3; i++) Scratch.Move(Slot(inst, i), Moved[i - 1]);
            EditorSceneManager.SaveScene(scene);
            var snapshot = AnchorSnapshot.Capture(scene.GetRootGameObjects(), scene.path);

            string rebuilt = Scratch.MakeKitPrefab("KitRebuilt", 4);
            System.IO.File.Copy(KarmoPaths.Full(rebuilt), KarmoPaths.Full(aPath), true);
            AssetDatabase.ImportAsset(aPath, ImportAssetOptions.ForceUpdate);
            scene = Scratch.Reopen(scene);
            inst = FindInstance(scene, aPath);
            t.True(inst != null, "다시 열면 인스턴스가 연결돼 있음");
            if (inst == null) return;

            var dry = AnchorSnapshot.Restore(scene.GetRootGameObjects(), snapshot, true);
            t.Note("파일 ID 가 새로 만들어진 프리팹에서 override 로 살아남은 위치: " + (3 - dry.Changed) + "/3 (복원 필요 " + dry.Changed + ")");
            var report = AnchorSnapshot.Restore(scene.GetRootGameObjects(), snapshot);
            t.Equal(0, report.Missing + report.Ambiguous, "ID 가 바뀌어도 앵커 ID 로 모두 찾음");
            for (int i = 1; i <= 3; i++) t.Near(Moved[i - 1], Slot(inst, i).position, "앵커 " + i + " 위치 유지");
            t.Near(new Vector3(6, 0, 0), Slot(inst, 4).position, "새 앵커 4 는 기본 위치");
            t.Equal(4, KarmoAnchors.FindAll(inst.transform).Count, "앵커 4개, 중복 없음");
            t.Equal(0, AnchorSnapshot.Restore(scene.GetRootGameObjects(), snapshot).Changed, "멱등");
        }

        // (c, unpacked) The artist unpacked the prefab. Re-link maps the work onto a fresh instance by anchor id.
        [KarmoTest]
        public static void ArtistSimulationUnpackedRelink(KarmoTestContext t)
        {
            string aPath = Scratch.MakeKitPrefab("Kit", 3);
            var scene = Scratch.NewScene("unpacked");
            SceneManager.SetActiveScene(scene);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(aPath), scene);
            for (int i = 1; i <= 3; i++) Scratch.Move(Slot(inst, i), Moved[i - 1]);
            var extra = Scratch.Child(Slot(inst, 2), "ArtistExtra", new Vector3(0, 1, 0));
            var renamedCore = inst.transform.Find("Core");
            renamedCore.name = "MyCore";
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            t.True(!PrefabUtility.IsPartOfPrefabInstance(inst), "언팩됨");
            scene = Scratch.Reopen(scene);
            inst = scene.GetRootGameObjects().First(g => g.name == "Kit");
            t.Equal(1, AnchorRelink.FindUnpacked(scene.GetRootGameObjects()).Count, "언팩된 배치 감지");
            var extraWorld = inst.transform.Find("Layout/Slot 2/ArtistExtra").position;

            Scratch.ReplaceWithNewerVersion(aPath, contents =>
            {
                Scratch.AddSlot(contents.transform.Find("Layout"), 4);
                contents.transform.Find("Core/Lamp").GetComponent<Light>().intensity = 2f;
            });
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(aPath);
            var report = AnchorRelink.Relink(inst, prefab);
            t.True(report.Ok, "다시 연결 성공: " + report.ToText());

            var fresh = scene.GetRootGameObjects().FirstOrDefault(g => PrefabUtility.IsAnyPrefabInstanceRoot(g));
            t.True(fresh != null, "새 프리팹 인스턴스 생성");
            if (fresh == null) return;
            for (int i = 1; i <= 3; i++) t.Near(Moved[i - 1], Slot(fresh, i).position, "새 인스턴스 앵커 " + i + " 위치 이어받음");
            t.Near(new Vector3(6, 0, 0), Slot(fresh, 4).position, "새 앵커 4 는 기본 위치");
            var movedExtra = Slot(fresh, 2).Find("ArtistExtra");
            t.True(movedExtra != null, "아트가 넣은 오브젝트가 새 인스턴스의 같은 앵커 아래로 이동");
            if (movedExtra != null) t.Near(extraWorld, movedExtra.position, "이동한 오브젝트의 월드 위치 유지");
            t.True(inst.transform.Find("MyCore") != null && inst.transform.Find("MyCore").parent == inst.transform, "이름이 바뀐 기능 오브젝트(스크립트/조명 있음)는 옮기지 않고 남김");
            t.True(report.lines.Any(l => l.Value.Contains("MyCore")), "옮기지 않은 이유를 보고");
            t.True(!inst.activeSelf && inst.name.EndsWith(AnchorRelink.RetiredSuffix, StringComparison.Ordinal), "이전 오브젝트는 지우지 않고 끄고 이름 표시");
            t.Equal(0, KarmoAnchors.FindAll(inst.transform).Count, "이전 앵커는 폐기 표시되어 조회에서 빠짐");
            t.Equal(4, KarmoAnchors.FindAll(fresh.transform).Count, "새 인스턴스 앵커 4개");
            t.Equal(0, AnchorRelink.FindUnpacked(scene.GetRootGameObjects()).Count, "다시 연결 뒤 언팩 후보 없음");
            int rootsBefore = scene.GetRootGameObjects().Length;
            AnchorRelink.Relink(inst, prefab);
            t.Equal(rootsBefore, scene.GetRootGameObjects().Length, "이미 끝낸 연결을 다시 해도 새 인스턴스를 더 만들지 않음 (멱등)");
        }
    }
}
