using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Karmo.EditorKit.Hierarchy
{
    // Opens one spec target for planning or applying and cleans up what it opened. A prefab is loaded as isolated
    // contents; a scene is opened additively unless it is already loaded, in which case it is left open as it was.
    public sealed class LayoutTargetSession : IDisposable
    {
        public readonly LayoutTarget target;
        public readonly Transform root;
        public readonly Transform container;
        public string Label => target.assetPath + (target.IsScene ? " (root '" + root.name + "')" : "");

        private readonly Scene scene;
        private readonly bool openedScene;
        private readonly bool unloadNow;

        private LayoutTargetSession(LayoutTarget target, Transform root, Scene scene, bool openedScene, bool unloadNow)
        {
            this.unloadNow = unloadNow;
            this.target = target;
            this.root = root;
            this.scene = scene;
            this.openedScene = openedScene;
            container = string.IsNullOrEmpty(target.containerPath) ? root : root.Find(target.containerPath);
            if (container == null) throw new InvalidOperationException("Container '" + target.containerPath + "' not found under '" + root.name + "' in " + target.assetPath);
        }

        // unloadNow frees a prefab right at Dispose (needed before its file is deleted); the default waits one editor tick.
        public static LayoutTargetSession Open(LayoutTarget target, bool unloadNow = false)
        {
            if (!target.IsScene)
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(target.assetPath);
                return new LayoutTargetSession(target, contents.transform, default, false, unloadNow);
            }
            Scene scene = SceneManager.GetSceneByPath(target.assetPath);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(target.assetPath, OpenSceneMode.Additive);
            foreach (GameObject candidate in scene.GetRootGameObjects())
                if (candidate.name == target.rootName) return new LayoutTargetSession(target, candidate.transform, scene, opened, unloadNow);
            if (opened) EditorSceneManager.CloseScene(scene, true);
            throw new InvalidOperationException("Scene root '" + target.rootName + "' not found in " + target.assetPath);
        }

        public void Save()
        {
            if (target.IsScene) EditorSceneManager.SaveScene(scene);
            else PrefabUtility.SaveAsPrefabAsset(root.gameObject, target.assetPath);
        }

        public void Dispose()
        {
            if (target.IsScene)
            {
                if (openedScene && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
                return;
            }
            // Components that were just touched may still be queued for set-up; unload on the next editor tick.
            GameObject contents = root.gameObject;
            if (unloadNow) { PrefabUtility.UnloadPrefabContents(contents); return; }
            EditorApplication.delayCall += () => PrefabUtility.UnloadPrefabContents(contents);
        }
    }
}
