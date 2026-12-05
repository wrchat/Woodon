using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hub
{
    public readonly struct VersionInfo : IComparable<VersionInfo>
    {
        public readonly int major;
        public readonly int minor;

        public VersionInfo(int major, int minor)
        {
            this.major = major;
            this.minor = minor;
        }

        public int CompareTo(VersionInfo other)
        {
            return major != other.major ? major.CompareTo(other.major) : minor.CompareTo(other.minor);
        }

        public static bool operator ==(VersionInfo a, VersionInfo b) { return a.CompareTo(b) == 0; }
        public static bool operator !=(VersionInfo a, VersionInfo b) { return a.CompareTo(b) != 0; }
        public override bool Equals(object other) { return other is VersionInfo v && v == this; }
        public override int GetHashCode() { return major * 397 ^ minor; }

        public static bool operator <(VersionInfo a, VersionInfo b) { return a.CompareTo(b) < 0; }
        public static bool operator >(VersionInfo a, VersionInfo b) { return a.CompareTo(b) > 0; }
        public static bool operator <=(VersionInfo a, VersionInfo b) { return a.CompareTo(b) <= 0; }
        public static bool operator >=(VersionInfo a, VersionInfo b) { return a.CompareTo(b) >= 0; }

        public override string ToString() { return major + "." + minor; }
    }

    [Serializable]
    public sealed class ChangelogEntry
    {
        public int major;
        public int minor;
        public string date = "";
        [TextArea(2, 6)] public List<string> lines = new List<string>();
    }

    // The version of a delivered package. It travels inside the package, so after an import the asset in the project
    // holds the NEW version while the version recorded before the import (see KarmoUpdate.Backup) is the old one.
    // Schema rule: the same major only adds; removing or renaming something raises the major and ships a migration.
    [CreateAssetMenu(menuName = "Karmo/Package Version", fileName = "PackageVersion")]
    public sealed class KarmoPackageVersion : ScriptableObject
    {
        public int schemaMajor = 1;
        public int schemaMinor;
        public string label = "";
        public List<ChangelogEntry> changelog = new List<ChangelogEntry>();

        public VersionInfo Version => new VersionInfo(schemaMajor, schemaMinor);

        // Entries after `previous` up to and including `to`, oldest first.
        public List<ChangelogEntry> EntriesBetween(VersionInfo previous, VersionInfo to)
        {
            return changelog.Where(e => new VersionInfo(e.major, e.minor) > previous && new VersionInfo(e.major, e.minor) <= to)
                .OrderBy(e => e.major).ThenBy(e => e.minor).ToList();
        }

        public static KarmoPackageVersion Load(string assetPath)
        {
            return string.IsNullOrEmpty(assetPath) ? null : AssetDatabase.LoadAssetAtPath<KarmoPackageVersion>(assetPath);
        }
    }
}
