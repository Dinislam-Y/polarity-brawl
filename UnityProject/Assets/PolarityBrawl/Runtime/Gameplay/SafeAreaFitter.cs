using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        private RectTransform rectTransform;
        private Rect lastSafeArea;
        private Vector2Int lastScreenSize;
        private bool hasSimulatedSafeArea;
        private Rect simulatedSafeArea;

        public Rect AppliedSafeArea => lastSafeArea;

        private void Awake()
        {
            rectTransform = GetComponent<RectTransform>();
            ApplyNow();
        }

        private void Update()
        {
            var safe = hasSimulatedSafeArea ? simulatedSafeArea : Screen.safeArea;
            var size = new Vector2Int(Screen.width, Screen.height);
            if (safe == lastSafeArea && size == lastScreenSize) return;
            Apply(safe, size.x, size.y);
        }

        public void SetSimulatedSafeArea(Rect safeAreaPixels)
        {
            hasSimulatedSafeArea = true;
            simulatedSafeArea = safeAreaPixels;
            ApplyNow();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public void SetSimulatedSafeArea(Rect safeAreaPixels, int referenceWidth, int referenceHeight)
        {
            hasSimulatedSafeArea = true;
            simulatedSafeArea = safeAreaPixels;
            if (rectTransform == null) rectTransform = GetComponent<RectTransform>();
            Apply(simulatedSafeArea, referenceWidth, referenceHeight);
        }
#endif

        public void ClearSimulatedSafeArea()
        {
            hasSimulatedSafeArea = false;
            ApplyNow();
        }

        public void ApplyNow()
        {
            if (rectTransform == null) rectTransform = GetComponent<RectTransform>();
            Apply(hasSimulatedSafeArea ? simulatedSafeArea : Screen.safeArea, Screen.width, Screen.height);
        }

        private void Apply(Rect safeArea, int width, int height)
        {
            if (width <= 0 || height <= 0) return;
            var anchorMin = safeArea.position;
            var anchorMax = safeArea.position + safeArea.size;
            anchorMin.x /= width;
            anchorMin.y /= height;
            anchorMax.x /= width;
            anchorMax.y /= height;
            rectTransform.anchorMin = anchorMin;
            rectTransform.anchorMax = anchorMax;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
            lastSafeArea = safeArea;
            lastScreenSize = new Vector2Int(width, height);
        }
    }
}
