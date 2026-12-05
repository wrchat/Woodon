using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Karmo.EditorKit.Hub;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Karmo.EditorKit.Tests
{
    // A test is a static method taking a KarmoTestContext. The runner finds them across all editor assemblies, so a
    // project can add tests of its own adapter without touching the kit.
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class KarmoTestAttribute : Attribute { }

    public sealed class KarmoTestContext
    {
        public string name = "";
        public int checks;
        public readonly List<string> failures = new List<string>();
        public readonly List<string> notes = new List<string>();
        public string notSetUp;

        public void True(bool condition, string message)
        {
            checks++;
            if (!condition) failures.Add(message);
        }

        public void Equal<TValue>(TValue expected, TValue actual, string message)
        {
            checks++;
            if (!EqualityComparer<TValue>.Default.Equals(expected, actual)) failures.Add(message + " (기대 " + expected + ", 실제 " + actual + ")");
        }

        public void Near(Vector3 expected, Vector3 actual, string message, float tolerance = 1e-3f)
        {
            checks++;
            if ((expected - actual).magnitude > tolerance) failures.Add(message + " (기대 " + expected + ", 실제 " + actual + ")");
        }

        public void Note(string text) { notes.Add(text); }

        // This variant could not be built here. It is reported as "not set up", never as a pass.
        public void NotSetUp(string reason) { notSetUp = reason; }

        public bool Failed => failures.Count > 0;
    }

    // Scratch assets for tests. Everything lives under one folder that is deleted after every test.
    public static class Scratch
    {
        public const string Folder = "Assets/_KarmoScratch";
        public const string BackupFolder = "KarmoBackups/_test";

        public static void Reset()
        {
            Clean();
            AssetDatabase.CreateFolder("Assets", "_KarmoScratch");
        }

        public static void Clean()
        {
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.path.StartsWith(Folder, StringComparison.Ordinal)) continue;
                if (SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
                else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); // never leave the last scene pointing at a scratch file
            }
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
            string backup = KarmoPaths.Full(BackupFolder);
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
            AssetDatabase.Refresh();
        }

        public static Scene NewScene(string name)
        {
            // An untitled scene cannot stay open next to a new one; the runner guarantees it is clean, so replace it.
            bool onlyUntitled = SceneManager.sceneCount == 1 && string.IsNullOrEmpty(SceneManager.GetSceneAt(0).path);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, onlyUntitled ? NewSceneMode.Single : NewSceneMode.Additive);
            EditorSceneManager.SaveScene(scene, Folder + "/" + name + ".unity");
            return scene;
        }

        public static Scene Reopen(Scene scene)
        {
            string path = scene.path;
            EditorSceneManager.SaveScene(scene);
            EditorSceneManager.CloseScene(scene, true);
            return EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        }

        public static GameObject Child(Transform parent, string name, Vector3 localPosition)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            return go;
        }

        // A small stand-in for a delivered setup: a core with a light, a layout folder with N anchors, each with a panel.
        public static string MakeKitPrefab(string name, int slots)
        {
            string path = Folder + "/" + name + ".prefab";
            var root = new GameObject("Kit");
            var core = Child(root.transform, "Core", Vector3.zero);
            var lamp = Child(core.transform, "Lamp", Vector3.zero);
            var light = lamp.AddComponent<Light>();
            light.color = Color.white;
            light.intensity = 1f;
            var layout = Child(root.transform, "Layout", Vector3.zero);
            for (int i = 1; i <= slots; i++) AddSlot(layout.transform, i);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            return path;
        }

        public static GameObject AddSlot(Transform layout, int slot)
        {
            var anchor = Child(layout, "Slot " + slot, new Vector3(2 * (slot - 1), 0, 0));
            var marker = anchor.AddComponent<KarmoAnchor>();
            marker.kind = "Slot";
            marker.index = slot;
            Child(anchor.transform, "Panel", Vector3.zero);
            return anchor;
        }

        // What a package import does to a prefab file: new bytes under the SAME guid. The new content is made by
        // editing a copy in place, so existing objects keep their file ids (the delivery builder edits in place too).
        public static void ReplaceWithNewerVersion(string prefabPath, Action<GameObject> edit)
        {
            string temp = Folder + "/_next.prefab";
            AssetDatabase.CopyAsset(prefabPath, temp);
            var contents = PrefabUtility.LoadPrefabContents(temp);
            try
            {
                edit(contents);
                PrefabUtility.SaveAsPrefabAsset(contents, temp);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
            File.Copy(KarmoPaths.Full(temp), KarmoPaths.Full(prefabPath), true);
            AssetDatabase.DeleteAsset(temp);
            AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate);
        }

        public static void Move(Transform anchor, Vector3 worldPosition)
        {
            anchor.position = worldPosition;
            if (PrefabUtility.IsPartOfPrefabInstance(anchor.gameObject)) PrefabUtility.RecordPrefabInstancePropertyModifications(anchor);
            EditorUtility.SetDirty(anchor);
        }
    }

    public static class HubTestRunner
    {
        public const string ResultFolder = ".validation";
        public const string ResultFile = "hub-tests-latest.txt";

        public sealed class Outcome
        {
            public string name = "";
            public bool pass;
            public int checks;
            public string notSetUp;
            public List<string> failures = new List<string>();
            public List<string> notes = new List<string>();
        }

        [MenuItem("Karmo/Dev/Run Hub Tests")]
        public static void RunFromMenu()
        {
            var dirty = HubEditorState.DirtyScenes();
            if (dirty.Count > 0 || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Karmo 시험", "저장하지 않은 씬이 있거나 Play 중이라 시험을 하지 않습니다. 저장하고 Play 를 멈춘 뒤 다시 실행하세요.", "확인");
                return;
            }
            Run(null);
        }

        // -executeMethod Karmo.EditorKit.Tests.HubTestRunner.RunAll   (optional: -karmoFilter <text>)
        public static void RunAll()
        {
            string filter = null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-karmoFilter") filter = args[i + 1];
            bool pass = Run(filter);
            if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 1);
        }

        // Compile-only probe: proves the assemblies loaded and lists the tests it would run.
        public static void CompileProbe()
        {
            Debug.Log("[HubTests] COMPILE-OK tests=" + FindTests().Count);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        public static List<MethodInfo> FindTests()
        {
            return TypeCache.GetMethodsWithAttribute<KarmoTestAttribute>()
                .Where(m => m.IsStatic && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(KarmoTestContext))
                .OrderBy(m => m.DeclaringType.FullName + "." + m.Name, StringComparer.Ordinal).ToList();
        }

        public static bool Run(string filter)
        {
            string resultFolder = KarmoPaths.Full(ResultFolder);
            KarmoWriteGuard.Allow(resultFolder);
            KarmoWriteGuard.Allow(KarmoPaths.Full("KarmoBackups"));
            var outcomes = new List<Outcome>();
            foreach (var method in FindTests())
            {
                string name = method.DeclaringType.Name + "." + method.Name;
                if (!string.IsNullOrEmpty(filter) && name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var context = new KarmoTestContext { name = name };
                try
                {
                    Scratch.Reset();
                    method.Invoke(null, new object[] { context });
                }
                catch (Exception error)
                {
                    var inner = error is TargetInvocationException && error.InnerException != null ? error.InnerException : error;
                    context.failures.Add("예외: " + inner.GetType().Name + ": " + inner.Message + "\n" + inner.StackTrace);
                }
                finally
                {
                    try { Scratch.Clean(); }
                    catch (Exception error) { context.failures.Add("정리 중 예외: " + error.Message); }
                }
                outcomes.Add(new Outcome { name = name, pass = !context.Failed && context.notSetUp == null, checks = context.checks, notSetUp = context.notSetUp, failures = context.failures, notes = context.notes });
            }
            return Report(outcomes, resultFolder);
        }

        private static bool Report(List<Outcome> outcomes, string resultFolder)
        {
            var text = new StringBuilder();
            text.AppendLine("[HubTests] BEGIN " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " unity=" + Application.unityVersion);
            foreach (var o in outcomes)
            {
                string head = o.notSetUp != null ? "NOTSETUP " : o.pass ? "PASS     " : "FAIL     ";
                text.AppendLine(head + o.name + " (" + o.checks + " checks)" + (o.notSetUp != null ? " : " + o.notSetUp : ""));
                foreach (string failure in o.failures) text.AppendLine("    - " + failure);
                foreach (string note in o.notes) text.AppendLine("    * " + note);
            }
            int pass = outcomes.Count(o => o.pass), fail = outcomes.Count(o => o.failures.Count > 0), notSetUp = outcomes.Count(o => o.notSetUp != null && o.failures.Count == 0);
            text.AppendLine("[HubTests] SUMMARY tests=" + outcomes.Count + " pass=" + pass + " fail=" + fail + " notSetUp=" + notSetUp + " checks=" + outcomes.Sum(o => o.checks));
            bool ok = fail == 0;
            text.AppendLine("[HubTests] DONE " + (ok ? "PASS" : "FAIL"));
            Directory.CreateDirectory(resultFolder);
            KarmoWriteGuard.WriteAllText(Path.Combine(resultFolder, ResultFile), text.ToString());
            KarmoWriteGuard.WriteAllText(Path.Combine(resultFolder, "hub-tests-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt"), text.ToString());
            Debug.Log(text.ToString());
            return ok;
        }
    }
}
