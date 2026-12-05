using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hub
{
    // Type and version lookups by name. The kit never takes a compile-time dependency on TextMeshPro, the VRChat SDK
    // or Woodon, so it compiles in a project where any of them is missing or has another version.
    public static class KarmoReflect
    {
        public static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = assembly.GetType(fullName, false);
                    if (type != null) return type;
                }
                catch (Exception) { }
            }
            return null;
        }

        public static int CountAssembliesDefining(string fullName)
        {
            int count = 0;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { if (assembly.GetType(fullName, false) != null) count++; }
                catch (Exception) { }
            }
            return count;
        }

        // Installed version of a package: Package Manager first, then Packages/vpm-manifest.json, then the package folder.
        // Null when it cannot be determined (the caller reports "unknown", never throws).
        public static string PackageVersion(string packageName)
        {
            try
            {
                foreach (var package in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
                    if (package.name == packageName && !string.IsNullOrEmpty(package.version)) return package.version;
            }
            catch (Exception) { }
            try
            {
                string manifest = KarmoPaths.Full("Packages/vpm-manifest.json");
                if (File.Exists(manifest))
                {
                    var match = Regex.Match(File.ReadAllText(manifest), "\"" + Regex.Escape(packageName) + "\"\\s*:\\s*\\{\\s*\"version\"\\s*:\\s*\"([^\"]+)\"");
                    if (match.Success) return match.Groups[1].Value;
                }
            }
            catch (Exception) { }
            try
            {
                string json = KarmoPaths.Full("Packages/" + packageName + "/package.json");
                if (File.Exists(json))
                {
                    var match = Regex.Match(File.ReadAllText(json), "\"version\"\\s*:\\s*\"([^\"]+)\"");
                    if (match.Success) return match.Groups[1].Value;
                }
            }
            catch (Exception) { }
            return null;
        }
    }

    // Numeric major.minor.patch compare. Pre-release and build suffixes are ignored.
    public static class KarmoSemVer
    {
        public static bool TryParse(string text, out int[] parts)
        {
            parts = new int[3];
            if (string.IsNullOrWhiteSpace(text)) return false;
            string core = text.Trim().TrimStart('v', 'V');
            int cut = core.IndexOfAny(new[] { '-', '+' });
            if (cut >= 0) core = core.Substring(0, cut);
            string[] pieces = core.Split('.');
            if (pieces.Length == 0 || pieces.Length > 3) return false;
            for (int i = 0; i < pieces.Length; i++)
                if (!int.TryParse(pieces[i], out parts[i]) || parts[i] < 0) return false;
            return true;
        }

        public static int Compare(int[] a, int[] b)
        {
            for (int i = 0; i < 3; i++)
                if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            return 0;
        }

        // Inclusive minimum, exclusive maximum; either bound may be empty.
        public static bool InRange(string version, string minInclusive, string maxExclusive, out bool parsed)
        {
            parsed = TryParse(version, out int[] v);
            if (!parsed) return false;
            if (!string.IsNullOrEmpty(minInclusive) && TryParse(minInclusive, out int[] lo) && Compare(v, lo) < 0) return false;
            if (!string.IsNullOrEmpty(maxExclusive) && TryParse(maxExclusive, out int[] hi) && Compare(v, hi) >= 0) return false;
            return true;
        }
    }
}
