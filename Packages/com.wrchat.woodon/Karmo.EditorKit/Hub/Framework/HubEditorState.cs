using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Karmo.EditorKit.Hub
{
    // The conditions under which a button may change files. Everything is a plain Korean sentence with the next step.
    public static class HubEditorState
    {
        public static HubReport CheckCanChangeAssets(bool requireSavedScenes)
        {
            var report = new HubReport();
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                report.Add(HubStatus.Red, "Play 중에는 실행하지 않습니다. 재생 버튼을 눌러 Play 를 멈춘 뒤 다시 누르세요.");
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                report.Add(HubStatus.Red, "Unity 가 컴파일 또는 가져오기 중입니다. 오른쪽 아래 진행 표시가 끝난 뒤 다시 누르세요.");
            if (requireSavedScenes)
            {
                var dirty = DirtyScenes();
                if (dirty.Count > 0)
                    report.Add(HubStatus.Red, "저장되지 않은 씬이 있습니다: " + string.Join(", ", dirty) +
                        ". 저장 방법: 메뉴 File > Save (Ctrl+S). 제목이 없는 씬은 File > Save As 로 이름을 정해 저장하세요. 저장한 뒤 다시 누르세요.");
                var stage = PrefabStageUtility.GetCurrentPrefabStage();
                if (stage != null && stage.scene.isDirty)
                    report.Add(HubStatus.Red, "프리팹 편집 화면(Prefab Mode)에 저장하지 않은 변경이 있습니다. 저장하거나 왼쪽 위 화살표로 나간 뒤 다시 누르세요.");
            }
            return report;
        }

        public static List<string> DirtyScenes()
        {
            var names = new List<string>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && scene.isDirty) names.Add(string.IsNullOrEmpty(scene.path) ? "(제목 없는 씬)" : scene.path);
            }
            return names;
        }

        public static List<string> OpenScenePaths()
        {
            var paths = new List<string>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && !string.IsNullOrEmpty(scene.path)) paths.Add(scene.path);
            }
            return paths;
        }
    }
}
