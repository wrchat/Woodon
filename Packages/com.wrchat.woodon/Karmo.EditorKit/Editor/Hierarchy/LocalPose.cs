using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // The local placement of an object (plain transform and RectTransform fields), captured before a reparent and
    // written back after it, so a move under an identity folder keeps every local value bit for bit.
    internal struct LocalPose
    {
        private Vector3 position;
        private Quaternion rotation;
        private Vector3 scale;
        private bool isRect;
        private Vector2 anchorMin, anchorMax, sizeDelta, pivot;
        private Vector3 anchoredPosition3D;

        public static LocalPose Capture(Transform transform)
        {
            var pose = new LocalPose { position = transform.localPosition, rotation = transform.localRotation, scale = transform.localScale };
            if (transform is RectTransform rect)
            {
                pose.isRect = true;
                pose.anchorMin = rect.anchorMin; pose.anchorMax = rect.anchorMax; pose.sizeDelta = rect.sizeDelta;
                pose.pivot = rect.pivot; pose.anchoredPosition3D = rect.anchoredPosition3D;
            }
            return pose;
        }

        public void Restore(Transform transform)
        {
            if (isRect && transform is RectTransform rect)
            {
                rect.anchorMin = anchorMin; rect.anchorMax = anchorMax; rect.pivot = pivot;
                rect.sizeDelta = sizeDelta; rect.anchoredPosition3D = anchoredPosition3D;
            }
            transform.localPosition = position;
            transform.localRotation = rotation;
            transform.localScale = scale;
        }
    }
}
