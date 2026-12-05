using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Hub
{
    public struct TmpState
    {
        public bool packagePresent;
        public bool settingsPresent;
        public bool defaultFontPresent;
        public string essentialsPackagePath;
    }

    // TextMeshPro "Essentials" (the TMP Settings asset, default font and shaders) lives in the recipient's Assets.
    // A fresh project does not have it until it is imported once. The probe and the importer are replaceable so a
    // test can pretend it is missing without touching the real asset.
    public static class TmpEssentials
    {
        public const string MenuFallback = "Window/TextMeshPro/Import TMP Essential Resources";

        public static Func<TmpState> Probe = RealProbe;
        public static Func<TmpState, bool> Import = RealImport;

        public static TmpState RealProbe()
        {
            var state = new TmpState();
            var settingsType = KarmoReflect.FindType("TMPro.TMP_Settings");
            state.packagePresent = settingsType != null;
            if (settingsType == null) return state;
            state.settingsPresent = AssetDatabase.FindAssets("t:TMP_Settings").Length > 0;
            try
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(settingsType.Assembly);
                if (info != null)
                {
                    string path = Path.Combine(info.resolvedPath, "Package Resources", "TMP Essential Resources.unitypackage");
                    if (File.Exists(path)) state.essentialsPackagePath = path;
                }
            }
            catch (Exception) { }
            if (state.settingsPresent)
            {
                try
                {
                    var property = settingsType.GetProperty("defaultFontAsset", BindingFlags.Public | BindingFlags.Static);
                    state.defaultFontPresent = property != null && (UnityEngine.Object)property.GetValue(null) != null;
                }
                catch (Exception) { state.defaultFontPresent = true; } // cannot tell: do not warn
            }
            return state;
        }

        // Non-interactive import of the Essentials package that ships with the TMP package. It writes only
        // under Assets/TextMesh Pro. When the package file cannot be found, the TMP import window is opened instead.
        public static bool RealImport(TmpState state)
        {
            if (!string.IsNullOrEmpty(state.essentialsPackagePath))
            {
                // The public ImportPackage queues the import for a later editor tick. The immediate variant (the one the
                // import window itself ends in) finishes before returning, so the result can be checked right away.
                var immediate = typeof(AssetDatabase).GetMethod("ImportPackageImmediately", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(string) }, null);
                if (immediate != null) immediate.Invoke(null, new object[] { state.essentialsPackagePath });
                else AssetDatabase.ImportPackage(state.essentialsPackagePath, false);
                return true;
            }
            return EditorApplication.ExecuteMenuItem(MenuFallback);
        }

        public static HubCheck Check()
        {
            return new HubCheck
            {
                id = "tmp-essentials",
                title = "TextMeshPro 기본 자료",
                fixLabel = "TMP 기본 자료 가져오기",
                fixWhatChanges = "Assets/TextMesh Pro 폴더에 TMP 기본 자료(설정, 글꼴, 셰이더)가 추가됩니다. 이미 있는 다른 파일은 바꾸지 않습니다.",
                check = () =>
                {
                    var state = Probe();
                    if (!state.packagePresent)
                        return HubCheckResult.Red("TextMeshPro 패키지가 설치돼 있지 않습니다. Window > Package Manager 에서 TextMeshPro 를 설치하세요.");
                    if (!state.settingsPresent)
                        return HubCheckResult.Red("TMP 기본 자료(TMP Settings)가 없습니다. 글자가 보이지 않을 수 있습니다. 오른쪽 버튼으로 가져오세요.");
                    if (!state.defaultFontPresent)
                        return HubCheckResult.Yellow("TMP Settings 는 있지만 기본 글꼴이 비어 있습니다. Project Settings > TextMesh Pro 에서 확인하세요.");
                    return HubCheckResult.Green("TMP 기본 자료가 있습니다. 패키지의 TMP 자료와 겹치면 받는 쪽 것을 정본으로 합니다.");
                },
                fix = () =>
                {
                    var before = Probe();
                    if (!before.packagePresent) return HubFixResult.Fail("TextMeshPro 패키지가 없어 가져올 수 없습니다. Window > Package Manager 에서 먼저 설치하세요.");
                    if (before.settingsPresent) return HubFixResult.Ok("이미 TMP 기본 자료가 있어 아무것도 바꾸지 않았습니다.");
                    if (!Import(before)) return HubFixResult.Fail("가져오기를 시작하지 못했습니다. 메뉴 Window > TextMeshPro > Import TMP Essential Resources 를 직접 누르세요.");
                    var after = Probe();
                    return after.settingsPresent
                        ? HubFixResult.Ok("TMP 기본 자료를 가져왔습니다.")
                        : HubFixResult.Ok("가져오기를 시작했습니다. Unity 의 가져오기가 끝난 뒤 다시 점검하세요.");
                }
            };
        }
    }

    // Data-driven environment checks. Each factory returns a HubCheck that fails soft: a missing package, type or
    // file becomes a Korean message, never an exception.
    public static class EnvironmentChecks
    {
        public const string KitAssemblyPrefix = "Karmo.EditorKit";

        // Replaceable for tests: (assembly name, asset path) of every Karmo.EditorKit asmdef, and how many loaded
        // assemblies define the anchor type.
        public static Func<List<KeyValuePair<string, string>>> KitAsmdefScan = RealKitAsmdefScan;
        public static Func<int> KitTypeCount = () => KarmoReflect.CountAssembliesDefining("Karmo.EditorKit.KarmoAnchor");

        public static HubCheck Package(string displayName, string packageName, string minInclusive, string maxExclusive, bool required)
        {
            return new HubCheck
            {
                id = "package-" + packageName,
                title = displayName + " 버전",
                optional = !required,
                check = () =>
                {
                    string version = KarmoReflect.PackageVersion(packageName);
                    string range = (string.IsNullOrEmpty(minInclusive) ? "" : minInclusive) + " 이상 " + (string.IsNullOrEmpty(maxExclusive) ? "" : maxExclusive + " 미만");
                    if (version == null)
                        return required
                            ? HubCheckResult.Red(displayName + " 가 설치돼 있지 않거나 버전을 읽지 못했습니다 (필요: " + range + "). 설치 안내를 확인하세요.")
                            : HubCheckResult.Yellow(displayName + " 가 설치돼 있지 않습니다 (선택 사항).");
                    bool inRange = KarmoSemVer.InRange(version, minInclusive, maxExclusive, out bool parsed);
                    if (!parsed) return HubCheckResult.Yellow(displayName + " 버전 " + version + " 을 해석하지 못했습니다. 지원 범위: " + range + ". 계속할지는 직접 판단하세요.");
                    return inRange
                        ? HubCheckResult.Green(displayName + " " + version + " (지원 범위 " + range + ")")
                        : HubCheckResult.Yellow(displayName + " " + version + " 은 확인된 범위(" + range + ") 밖입니다. 동작은 시험되지 않았습니다. 계속할지는 직접 선택하세요.");
                }
            };
        }

        public static HubCheck UnityVersion(string prefix)
        {
            return new HubCheck
            {
                id = "unity-version",
                title = "Unity 버전",
                check = () => Application.unityVersion.StartsWith(prefix, StringComparison.Ordinal)
                    ? HubCheckResult.Green("Unity " + Application.unityVersion)
                    : HubCheckResult.Yellow("Unity " + Application.unityVersion + " 은 확인된 " + prefix + "x 와 다릅니다. VRChat 은 정해진 Unity 버전을 요구합니다.")
            };
        }

        // An optional add-on, found by a type name. Missing is yellow: only that feature is off.
        public static HubCheck OptionalType(string id, string displayName, string typeFullName, string hint)
        {
            return new HubCheck
            {
                id = id,
                title = displayName,
                optional = true,
                check = () => KarmoReflect.FindType(typeFullName) != null
                    ? HubCheckResult.Green(displayName + " 가 있습니다.")
                    : HubCheckResult.Yellow(displayName + " 가 없습니다. 그 기능만 쓸 수 없고 나머지는 동작합니다. " + hint)
            };
        }

        public static HubCheck KoreanFont()
        {
            return new HubCheck
            {
                id = "korean-font",
                title = "한글 글꼴",
                check = () =>
                {
                    var fontType = KarmoReflect.FindType("TMPro.TMP_FontAsset");
                    if (fontType == null) return HubCheckResult.Skipped("TextMeshPro 가 없어 한글 글꼴 점검을 건너뜁니다.");
                    var covered = new List<string>();
                    foreach (string guid in AssetDatabase.FindAssets("t:TMP_FontAsset"))
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        var asset = AssetDatabase.LoadAssetAtPath(path, fontType);
                        if (asset != null && FontCoversHangul(asset, fontType)) covered.Add(Path.GetFileNameWithoutExtension(path));
                    }
                    return covered.Count > 0
                        ? HubCheckResult.Green("한글을 표시할 수 있는 글꼴: " + string.Join(", ", covered.Take(3)))
                        : HubCheckResult.Yellow("한글 글꼴(TMP Font Asset)을 찾지 못했습니다. 한글이 네모로 보일 수 있습니다.");
                }
            };
        }

        public static bool FontCoversHangul(UnityEngine.Object asset, Type fontType)
        {
            try
            {
                var table = fontType.GetProperty("characterLookupTable")?.GetValue(asset) as IDictionary;
                if (table != null && table.Contains((uint)0xAC00)) return true;
                string mode = fontType.GetProperty("atlasPopulationMode")?.GetValue(asset)?.ToString();
                if (mode == "Dynamic" && fontType.GetProperty("sourceFontFile")?.GetValue(asset) is Font source && source.HasCharacter('가')) return true;
            }
            catch (Exception) { }
            return false;
        }

        public static HubCheck DuplicateKit()
        {
            return new HubCheck
            {
                id = "kit-duplicate",
                title = "Karmo.EditorKit 중복",
                check = () =>
                {
                    var scan = KitAsmdefScan();
                    var dupes = scan.GroupBy(s => s.Key).Where(g => g.Count() > 1).ToList();
                    int typeCount = KitTypeCount();
                    if (dupes.Count > 0)
                        return HubCheckResult.Red("Karmo.EditorKit 이 두 곳 이상에 있습니다: " + string.Join("; ", dupes.Select(g => g.Key + " -> " + string.Join(", ", g.Select(x => x.Value)))) + ". 한 곳만 남기고 지우세요.");
                    if (typeCount > 1)
                        return HubCheckResult.Red("같은 형식(KarmoAnchor)이 " + typeCount + "개 어셈블리에 정의돼 있습니다. 이전 사본이 남아 있는지 확인하세요.");
                    return HubCheckResult.Green("Karmo.EditorKit 사본은 1벌입니다" + (scan.Count > 0 ? " (" + scan[0].Value + ")" : "") + ".");
                }
            };
        }

        public static List<KeyValuePair<string, string>> RealKitAsmdefScan()
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (string guid in AssetDatabase.FindAssets("t:AssemblyDefinitionAsset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                try
                {
                    var match = Regex.Match(File.ReadAllText(KarmoPaths.Full(path)), "\"name\"\\s*:\\s*\"([^\"]+)\"");
                    if (match.Success && match.Groups[1].Value.StartsWith(KitAssemblyPrefix, StringComparison.Ordinal))
                        list.Add(new KeyValuePair<string, string>(match.Groups[1].Value, path));
                }
                catch (Exception) { }
            }
            return list;
        }

        // The recipient's own scene descriptor is theirs. This only reports; nothing is added or removed.
        public static HubCheck SceneDescriptor()
        {
            return new HubCheck
            {
                id = "scene-descriptor",
                title = "Scene Descriptor",
                check = () =>
                {
                    var type = KarmoReflect.FindType("VRC.SDK3.Components.VRCSceneDescriptor");
                    if (type == null) return HubCheckResult.Skipped("VRChat SDK 를 찾지 못해 Scene Descriptor 점검을 건너뜁니다.");
                    int count = UnityEngine.Object.FindObjectsOfType(type, true).Length;
                    if (count == 1) return HubCheckResult.Green("열린 씬에 Scene Descriptor 가 1개 있습니다. 이 도구는 건드리지 않습니다.");
                    if (count == 0) return HubCheckResult.Yellow("열린 씬에 Scene Descriptor 가 없습니다. 월드 씬이 아니면 정상입니다. 이 도구는 추가하지 않습니다.");
                    return HubCheckResult.Red("열린 씬에 Scene Descriptor 가 " + count + "개 있습니다. 하나만 남겨야 업로드됩니다.");
                }
            };
        }

        public static HubCheck ProjectSettings(KarmoUpdateProfile profile)
        {
            return new HubCheck
            {
                id = "project-settings",
                title = "프로젝트 전역 설정",
                check = () =>
                {
                    var state = UpdateState.Load(profile);
                    if (state.settings.Count == 0)
                        return HubCheckResult.Green("이 도구는 입력축, 레이어, 충돌 행렬, 점프 같은 전역 설정을 쓰지 않습니다. (비교 기준은 업데이트 전 백업 때 기록됩니다.)");
                    var changed = ProjectSettingsGuard.Changed(state.settings);
                    return changed.Count == 0
                        ? HubCheckResult.Green("전역 설정이 마지막 백업 때와 같습니다.")
                        : HubCheckResult.Yellow("마지막 백업 이후 바뀐 전역 설정 파일: " + string.Join(", ", changed) + ". 직접 바꾼 것이 아니라면 확인하세요.");
                }
            };
        }
    }
}
