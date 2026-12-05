using UnityEngine;

namespace Karmo.EditorKit
{
    // Marker for an object that an artist is expected to move (a placement anchor). It is a plain component, not an
    // UdonBehaviour, and holds no logic. Tools find the anchor by this component, so renaming or moving the object in
    // the hierarchy does not break lookups. An anchor is never deleted or recreated by an update: Unity keeps an
    // instance's position override only while the object keeps its identity inside the prefab.
    [DisallowMultipleComponent]
    [AddComponentMenu("Karmo/Anchor")]
    public sealed class KarmoAnchor : MonoBehaviour
    {
        [Tooltip("종류 이름. 예: Door. 같은 종류 안에서 index 로 구분합니다.")]
        public string kind = "";

        [Tooltip("같은 종류 안의 번호.")]
        public int index;

        [Tooltip("더 이상 쓰지 않는 앵커. 지우지 않고 표시만 하며, 조회와 복원에서 제외됩니다.")]
        public bool retired;

        public string Id => MakeId(kind, index);

        public static string MakeId(string kind, int index)
        {
            return kind + "#" + index;
        }
    }
}
