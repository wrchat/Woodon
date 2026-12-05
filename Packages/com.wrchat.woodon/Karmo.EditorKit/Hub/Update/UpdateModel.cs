using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace Karmo.EditorKit.Hub
{
    public sealed class MigrationOutcome
    {
        public bool ok;
        public string message = "";
        public static MigrationOutcome Ok(string message) { return new MigrationOutcome { ok = true, message = message }; }
        public static MigrationOutcome Fail(string message) { return new MigrationOutcome { ok = false, message = message }; }
    }

    // One step that moves a project from an older schema to this one. Declared in a list on the profile and applied
    // in version order, so skipping from 1.0 to 1.3 runs 1.1, 1.2 and 1.3. A migration must be idempotent.
    public sealed class KarmoMigration
    {
        public int major;
        public int minor;
        public string title = "";
        public Func<KarmoUpdateProfile, MigrationOutcome> run;
        public VersionInfo Version => new VersionInfo(major, minor);
    }

    // What an update touches and where it is kept. Declared by the project adapter; the kit has no defaults that
    // name a project.
    public sealed class KarmoUpdateProfile
    {
        public string[] sceneFolders = { "Assets" };
        public string[] prefabFolders = { "Assets" };
        public string[] excludeFolders = { "Assets/Karmo.EditorKit", "Assets/UdonSharp", "Assets/TextMesh Pro", "Assets/_KarmoScratch" };
        public string versionAssetPath = "";
        public string setupPrefabPath = "";
        public string backupRoot = "KarmoBackups";   // relative to the project root, never inside Assets
        public long maxBackupBytes = 2L * 1024 * 1024 * 1024;
        public int maxSceneFiles = 300;
        public readonly List<KarmoMigration> migrations = new List<KarmoMigration>();

        public string BackupRootFull => KarmoPaths.Full(backupRoot);

        public string ValidateBackupRoot()
        {
            if (string.IsNullOrWhiteSpace(backupRoot) || Path.IsPathRooted(backupRoot) || backupRoot.Contains(".."))
                return "백업 폴더는 프로젝트 폴더 안의 상대 경로여야 합니다: " + backupRoot;
            if (KarmoPaths.IsUnder(BackupRootFull, KarmoWriteGuard.AssetsRoot))
                return "백업 폴더가 Assets 안에 있으면 Unity 가 가져오기 때문에 쓸 수 없습니다: " + backupRoot;
            return null;
        }
    }

    [Serializable]
    public sealed class FileFingerprint
    {
        public string path = "";
        public string sha256 = "";
    }

    [Serializable]
    public sealed class UpdateState
    {
        public int schema = 1;
        public bool hasFrom;
        public int fromMajor;
        public int fromMinor;
        public string lastBackup = "";
        public bool hasApplied;
        public int appliedMajor;
        public int appliedMinor;
        public List<FileFingerprint> settings = new List<FileFingerprint>();

        public static string PathFor(KarmoUpdateProfile profile) { return Path.Combine(profile.BackupRootFull, "state.json"); }

        public static UpdateState Load(KarmoUpdateProfile profile)
        {
            try
            {
                string path = PathFor(profile);
                if (File.Exists(path))
                {
                    var state = JsonUtility.FromJson<UpdateState>(File.ReadAllText(path));
                    if (state != null) return state;
                }
            }
            catch (Exception) { }
            return new UpdateState();
        }

        public void Save(KarmoUpdateProfile profile)
        {
            KarmoWriteGuard.WriteAllText(PathFor(profile), JsonUtility.ToJson(this, true));
        }
    }

    [Serializable]
    public sealed class BackupFile
    {
        public string assetPath = "";
        public long size;
        public string sha256 = "";
    }

    [Serializable]
    public sealed class BackupManifest
    {
        public int schema = 1;
        public string createdAt = "";
        public bool hasVersion;
        public int versionMajor;
        public int versionMinor;
        public List<string> openScenes = new List<string>();
        public List<BackupFile> files = new List<BackupFile>();
    }

    // Project-wide settings the kit promises not to change. It only reads them, to notice a change after an import.
    public static class ProjectSettingsGuard
    {
        public static readonly string[] Files =
        {
            "ProjectSettings/InputManager.asset", "ProjectSettings/TagManager.asset", "ProjectSettings/DynamicsManager.asset",
            "ProjectSettings/Physics2DSettings.asset", "ProjectSettings/QualitySettings.asset", "ProjectSettings/GraphicsSettings.asset"
        };

        public static List<FileFingerprint> Capture()
        {
            var list = new List<FileFingerprint>();
            foreach (string relative in Files)
            {
                string sha = Sha256Of(KarmoPaths.Full(relative));
                if (sha != null) list.Add(new FileFingerprint { path = relative, sha256 = sha });
            }
            return list;
        }

        // Names of recorded files whose content changed, or that vanished.
        public static List<string> Changed(List<FileFingerprint> recorded)
        {
            var changed = new List<string>();
            foreach (var item in recorded)
            {
                string now = Sha256Of(KarmoPaths.Full(item.path));
                if (now != item.sha256) changed.Add(item.path);
            }
            return changed;
        }

        public static string Sha256Of(string fullPath)
        {
            try
            {
                if (!File.Exists(fullPath)) return null;
                using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            }
            catch (Exception) { return null; }
        }
    }
}
