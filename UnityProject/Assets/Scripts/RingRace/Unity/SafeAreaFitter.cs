using UnityEngine;

namespace RingRace.Unity
{
    /// <summary>
    /// Constrains a RectTransform to <see cref="Screen.safeArea"/> so UI elements stay clear of
    /// Dynamic Island, camera cutouts, and the bottom Home Indicator on modern iPhones.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        private RectTransform _rect;
        private Rect _lastSafeArea = Rect.zero;
        private Vector2Int _lastScreenSize = Vector2Int.zero;

        private void Awake()
        {
            _rect = GetComponent<RectTransform>();
            ApplyIfChanged();
        }

        private void OnEnable()
        {
            if (_rect == null) _rect = GetComponent<RectTransform>();
            ApplyIfChanged();
        }

        private void Update()
        {
            ApplyIfChanged();
        }

        public void ApplyIfChanged()
        {
            if (_rect == null) return;

            int screenW = Screen.width;
            int screenH = Screen.height;
            if (screenW <= 0 || screenH <= 0) return;

            Rect safe = Screen.safeArea;
            if (safe == _lastSafeArea && _lastScreenSize.x == screenW && _lastScreenSize.y == screenH)
            {
                return;
            }

            _lastSafeArea = safe;
            _lastScreenSize = new Vector2Int(screenW, screenH);

            Vector2 anchorMin = new Vector2(
                Mathf.Clamp01(safe.x / screenW),
                Mathf.Clamp01(safe.y / screenH));
            Vector2 anchorMax = new Vector2(
                Mathf.Clamp01((safe.x + safe.width) / screenW),
                Mathf.Clamp01((safe.y + safe.height) / screenH));

            _rect.anchorMin = anchorMin;
            _rect.anchorMax = anchorMax;
            _rect.offsetMin = Vector2.zero;
            _rect.offsetMax = Vector2.zero;
        }
    }
}
