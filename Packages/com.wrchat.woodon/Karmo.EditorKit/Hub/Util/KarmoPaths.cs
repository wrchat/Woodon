using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Karmo.EditorKit.Hub
{
    // The only place that turns a project-relative path into a disk path. Nothing in the kit hard-codes a drive,
    // a separator or a language, so Korean and space-containing paths behave like any other.
    public static class KarmoPaths
    {
        public static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        public static string Full(string projectRelative)
        {
            return Path.GetFullPath(Path.Combine(ProjectRoot, projectRelative));
        }

        public static string Normalize(string path)
        {
            return (path ?? "").Replace('\\', '/').TrimEnd('/');
        }

        public static StringComparison Comparison =>
            Path.DirectorySeparatorChar == '\\' || Application.platform == RuntimePlatform.OSXEditor
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        // True when fullPath is the folder itself or inside it (after resolving ".." segments).
        public static bool IsUnder(string fullPath, string folderFull)
        {
            string a = Normalize(Path.GetFullPath(fullPath)), b = Normalize(Path.GetFullPath(folderFull));
            return a.Equals(b, Comparison) || a.StartsWith(b + "/", Comparison);
        }

        public static string RelativeToProject(string fullPath)
        {
            string root = Normalize(ProjectRoot), full = Normalize(Path.GetFullPath(fullPath));
            return full.StartsWith(root + "/", Comparison) ? full.Substring(root.Length + 1) : full;
        }
    }

    // Every file the kit writes outside the AssetDatabase goes through here. Allowed: Assets/ and the declared
    // backup folder (plus a folder a caller explicitly allows, used by the test runner for .validation/).
    public static class KarmoWriteGuard
    {
        private static readonly List<string> Extra = new List<string>();

        public static string AssetsRoot => Path.GetFullPath(Application.dataPath);

        public static void Allow(string folderFull)
        {
            string full = Path.GetFullPath(folderFull);
            if (!Extra.Contains(full)) Extra.Add(full);
        }

        public static void ResetAllowed()
        {
            Extra.Clear();
        }

        public static bool IsAllowed(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception) { return false; }
            if (KarmoPaths.IsUnder(full, AssetsRoot)) return true;
            foreach (string folder in Extra) if (KarmoPaths.IsUnder(full, folder)) return true;
            return false;
        }

        public static void Require(string path)
        {
            if (!IsAllowed(path))
                throw new UnauthorizedAccessException("허용되지 않은 위치에는 쓰지 않습니다 (Assets 폴더와 백업 폴더만 가능): " + path);
        }

        public static void CreateDirectory(string path)
        {
            Require(path);
            Directory.CreateDirectory(path);
        }

        public static void WriteAllText(string path, string text)
        {
            Require(path);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, text, new System.Text.UTF8Encoding(false));
        }

        public static void Move(string source, string destination)
        {
            Require(source);
            Require(destination);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination)));
            File.Move(source, destination);
        }

        public static void Copy(string source, string destination, bool overwrite)
        {
            Require(destination);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination)));
            File.Copy(source, destination, overwrite);
        }
    }
}
