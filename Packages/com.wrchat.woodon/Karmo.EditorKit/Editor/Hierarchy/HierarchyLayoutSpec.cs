using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // The whole declaration of one project's hierarchy layout: folders and their order, rules that map objects to
    // folders, named units for code lookups, and the assets it applies to. Holds no project knowledge itself.
    [CreateAssetMenu(menuName = "Karmo/Hierarchy Layout Spec")]
    public sealed class HierarchyLayoutSpec : ScriptableObject
    {
        public List<LayoutTarget> targets = new List<LayoutTarget>();
        public List<LayoutFolder> folders = new List<LayoutFolder>();
        public List<LayoutRule> rules = new List<LayoutRule>();
        public List<LayoutKind> kinds = new List<LayoutKind>();

        public LayoutFolder Folder(string key) => folders.FirstOrDefault(f => f.key == key);
        public LayoutKind Kind(string key) => kinds.FirstOrDefault(k => k.key == key);

        // Folder names from the container down, e.g. "A/B".
        public string FolderPath(string key)
        {
            var names = new List<string>();
            var seen = new HashSet<string>();
            for (LayoutFolder folder = Folder(key); folder != null; folder = string.IsNullOrEmpty(folder.parentKey) ? null : Folder(folder.parentKey))
            {
                if (!seen.Add(folder.key)) throw new InvalidOperationException("Folder parent cycle at '" + folder.key + "'.");
                names.Insert(0, folder.name);
            }
            if (names.Count == 0) throw new InvalidOperationException("Unknown folder key '" + key + "'.");
            return string.Join("/", names);
        }

        // Empty list means the declaration is usable.
        public List<string> Validate()
        {
            var errors = new List<string>();
            foreach (var group in folders.GroupBy(f => f.key).Where(g => g.Count() > 1)) errors.Add("Duplicate folder key: " + group.Key);
            foreach (var group in folders.GroupBy(f => (f.parentKey ?? "") + "/" + f.name).Where(g => g.Count() > 1)) errors.Add("Duplicate folder name under one parent: " + group.Key);
            foreach (var folder in folders)
            {
                if (string.IsNullOrWhiteSpace(folder.key) || string.IsNullOrWhiteSpace(folder.name)) errors.Add("Folder needs key and name.");
                if (!string.IsNullOrEmpty(folder.parentKey) && Folder(folder.parentKey) == null) errors.Add("Folder '" + folder.key + "' has unknown parent '" + folder.parentKey + "'.");
            }
            foreach (var rule in rules)
            {
                var folder = Folder(rule.folderKey);
                if (folder == null) errors.Add("Rule points at unknown folder '" + rule.folderKey + "'.");
                else if (folder.existing) errors.Add("Rule '" + rule.match + "' points at kept folder '" + folder.key + "'. Kept folders are never filled.");
                if (string.IsNullOrWhiteSpace(rule.match)) errors.Add("Rule for '" + rule.folderKey + "' has an empty match.");
                else if (rule.kind == LayoutRuleKind.NamePattern)
                {
                    try { new Regex(rule.match); } catch (ArgumentException e) { errors.Add("Bad pattern '" + rule.match + "': " + e.Message); }
                }
            }
            foreach (var group in kinds.GroupBy(k => k.key).Where(g => g.Count() > 1)) errors.Add("Duplicate kind key: " + group.Key);
            foreach (var kind in kinds)
            {
                if (string.IsNullOrWhiteSpace(kind.nameTemplate)) errors.Add("Kind '" + kind.key + "' needs a name template.");
                if (!string.IsNullOrEmpty(kind.folderKey) && Folder(kind.folderKey) == null) errors.Add("Kind '" + kind.key + "' points at unknown folder '" + kind.folderKey + "'.");
            }
            return errors;
        }
    }
}
