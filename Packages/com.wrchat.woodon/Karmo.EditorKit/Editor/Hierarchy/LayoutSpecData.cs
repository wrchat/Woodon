using System;

namespace Karmo.EditorKit.Hierarchy
{
    // One asset (prefab or scene root) a spec applies to.
    [Serializable]
    public sealed class LayoutTarget
    {
        // Prefab asset path, or scene asset path (then RootName picks the scene root object).
        public string assetPath;
        public string rootName;
        // Path under the root whose direct children are laid out. Empty means the root itself.
        public string containerPath;
        public bool IsScene => assetPath != null && assetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase);
    }

    // A folder object in the hierarchy. Existing folders are only located, never created, and their content is not touched.
    [Serializable]
    public sealed class LayoutFolder
    {
        public string key;
        public string name;
        public int order;
        public string parentKey;
        public bool existing;
    }

    public enum LayoutRuleKind
    {
        // match = type name (full or simple), subclasses included.
        ComponentType = 0,
        // match = regular expression tested against the object name.
        NamePattern = 1,
    }

    // Rules are tried in list order; the first match decides the folder.
    [Serializable]
    public sealed class LayoutRule
    {
        public string folderKey;
        public LayoutRuleKind kind;
        public string match;
    }

    // A repeating unit that code looks up by (kind, number) instead of by a hard-coded object name.
    [Serializable]
    public sealed class LayoutKind
    {
        public string key;
        // Placeholders: {n} the number as written in the name, {i} number minus one.
        public string nameTemplate;
        public string folderKey;
        // True when the folder sits directly under the asset root instead of under the target container.
        public bool atRoot;
    }
}
