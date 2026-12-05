using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // Proves a spec on a throwaway copy of a prefab target, never on the real asset:
    // apply, apply again (nothing may change, file hash equal), and compare every serialized reference and world pose
    // of the copy, reloaded from disk, with the original. The scratch folder is deleted at the end.
    public static class HierarchyLayoutVerifier
    {
        private const string ScratchFolder = "Assets/_KarmoEditorKitScratch";

        public sealed class Outcome
        {
            public bool pass;
            public string report;
        }

        public static Outcome Run(HierarchyLayoutSpec spec, LayoutTarget original)
        {
            var report = new StringBuilder();
            bool pass = true;
            void Check(string name, bool ok, string detail = "")
            {
                pass &= ok;
                report.AppendLine((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " : " + detail : ""));
            }

            if (original.IsScene) throw new InvalidOperationException("Verification copies prefabs only.");
            if (!AssetDatabase.IsValidFolder(ScratchFolder)) AssetDatabase.CreateFolder("Assets", ScratchFolder.Substring("Assets/".Length));
            string copyPath = ScratchFolder + "/" + Path.GetFileName(original.assetPath);
            var copy = new LayoutTarget { assetPath = copyPath, rootName = original.rootName, containerPath = original.containerPath };
            try
            {
                report.AppendLine("original: " + original.assetPath + "  scratch copy: " + copyPath);
                if (!AssetDatabase.CopyAsset(original.assetPath, copyPath)) throw new InvalidOperationException("Could not copy " + original.assetPath);
                AssetDatabase.Refresh();
                string hashCopy = Hash(copyPath), hashOriginal = Hash(original.assetPath);
                Check("scratch copy is byte-identical to the original before Apply", hashCopy == hashOriginal, hashCopy);

                ReferenceSnapshot baseline;
                int missingBefore;
                var unitsBefore = new List<string>();
                using (var session = LayoutTargetSession.Open(original, true))
                {
                    baseline = ReferenceSnapshot.Capture(session.root, spec.folders.Select(f => f.name).ToList());
                    missingBefore = MissingScripts(session.root);
                    report.AppendLine("original has " + baseline.references.Count + " object references over " + baseline.objectCount + " objects");
                    unitsBefore = FoundUnits(spec, session.root);
                }
                // Control: the same untouched file opened a second time. Any UI drift here exists without the layout.
                using (var session = LayoutTargetSession.Open(original, true))
                {
                    var again = ReferenceSnapshot.Capture(session.root, spec.folders.Select(f => f.name).ToList());
                    var controlProblems = ReferenceSnapshot.Compare(baseline, again);
                    report.AppendLine("INFO control reload of the untouched original: fatal differences " + controlProblems.Count + ", UI rect drift " + ReferenceSnapshot.LayoutDrift(baseline, again).Count);
                }

                ApplyResult first;
                using (var session = LayoutTargetSession.Open(copy, true))
                {
                    first = HierarchyApplier.Apply(session.root, session.container, spec, session.Label);
                    Check("first Apply changes the copy", first.Changed, "moved=" + first.movedCount + " foldersCreated=" + first.createdFolderCount);
                    Check("in-session reference check passed", first.referenceProblems.Count == 0);
                    report.AppendLine("INFO layout-driven rect drift during Apply: " + first.layoutDrift.Count + (first.layoutDrift.Count > 0 ? " e.g. " + string.Join(" | ", first.layoutDrift.Take(3)) : ""));
                    session.Save();
                }
                string hashAfterFirst = Hash(copyPath);
                Check("saved copy differs from the original", hashAfterFirst != hashOriginal, hashAfterFirst);

                using (var session = LayoutTargetSession.Open(copy, true))
                {
                    var plan = HierarchyPlanner.Plan(session.container, spec, session.Label);
                    Check("plan after first Apply is empty", !plan.HasChanges, plan.HasChanges ? plan.Render() : "");
                    var second = HierarchyApplier.Apply(session.root, session.container, spec, session.Label);
                    Check("second Apply changes nothing", !second.Changed, "moved=" + second.movedCount + " foldersCreated=" + second.createdFolderCount);
                    session.Save();
                }
                string hashAfterSecond = Hash(copyPath);
                Check("SHA256 after second Apply equals after first Apply", hashAfterFirst == hashAfterSecond, hashAfterFirst + " vs " + hashAfterSecond);

                using (var session = LayoutTargetSession.Open(copy, true))
                {
                    var after = ReferenceSnapshot.Capture(session.root, spec.folders.Select(f => f.name).ToList());
                    var problems = ReferenceSnapshot.Compare(baseline, after);
                    var driftAfterReload = ReferenceSnapshot.LayoutDrift(baseline, after);
                    report.AppendLine("INFO rect values different from the original after reload: " + driftAfterReload.Count);
                    Check("references and world poses survive save and reload", problems.Count == 0, problems.Count == 0 ? after.references.Count + " references compared" : string.Join(" | ", problems.Take(5)));
                    Check("no missing scripts introduced", MissingScripts(session.root) == missingBefore, missingBefore.ToString());
                    var unitsAfter = FoundUnits(spec, session.root);
                    Check("named units resolve through LayoutPath exactly as before", unitsBefore.Count > 0 && unitsBefore.SequenceEqual(unitsAfter), unitsBefore.Count + " units");
                }
            }
            catch (Exception e)
            {
                Check("verification run", false, e.Message);
            }
            finally
            {
                // Unloading is queued on the next tick; the folder is deleted only after the files are free.
                AssetDatabase.DeleteAsset(ScratchFolder);
                AssetDatabase.Refresh();
            }
            Check("scratch folder removed", !AssetDatabase.IsValidFolder(ScratchFolder) && !File.Exists(ScratchFolder + ".meta"));
            return new Outcome { pass = pass, report = report.ToString() };
        }

        // "kind#number=path-from-the-found-object-without-folders" for every unit of every kind that exists, numbers 1..32.
        private static List<string> FoundUnits(HierarchyLayoutSpec spec, Transform root)
        {
            var path = new LayoutPath(spec);
            var units = new List<string>();
            var folderNames = new HashSet<string>(spec.folders.Select(f => f.name));
            foreach (var kind in spec.kinds)
                for (int number = 1; number <= 32; number++)
                {
                    Transform found = path.Find(root, kind.key, number);
                    if (found == null) continue;
                    var names = new List<string>();
                    for (Transform t = found; t != null && t != root; t = t.parent) if (!folderNames.Contains(t.name)) names.Insert(0, t.name);
                    units.Add(kind.key + "#" + number + "=" + string.Join("/", names));
                }
            return units;
        }

        private static int MissingScripts(Transform root)
        {
            return root.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
        }

        private static string Hash(string assetPath)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(assetPath))).Replace("-", "").ToLowerInvariant();
        }
    }
}
