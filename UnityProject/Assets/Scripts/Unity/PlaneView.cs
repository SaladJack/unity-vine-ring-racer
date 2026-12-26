using System;
using System.Collections;
using System.Collections.Generic;
using AeroplaneChess.Core;
using UnityEngine;
using UnityEngine.UI;

namespace AeroplaneChess.Unity
{
    public sealed class PlaneView : MonoBehaviour
    {
        public PlayerColor PlayerColor { get; private set; }
        public int PlaneId { get; private set; }

        private RectTransform _rect;
        private Image _glowRing;
        private Image _body;
        private Image _shadow;
        private Text _badgeText;
        private Button _button;

        private bool _selectable;
        private float _pulseTime;
        private Action<int> _onClick;

        public void Initialize(
            PlayerColor color,
            int planeId,
            Color tint,
            Font boldFont,
            Action<int> onClick)
        {
            PlayerColor = color;
            PlaneId = planeId;
            _onClick = onClick;

            _rect = GetComponent<RectTransform>();
            float hitSize = Application.isMobilePlatform ? 66f : 54f;
            _rect.sizeDelta = new Vector2(hitSize, hitSize);

            // Click target
            var hitImg = gameObject.AddComponent<Image>();
            hitImg.color = new Color(1f, 1f, 1f, 0f);
            _button = gameObject.AddComponent<Button>();
            _button.transition = Selectable.Transition.None;
            _button.onClick.AddListener(HandleClick);
            _button.interactable = false;

            // Pulsing glow ring behind selectable plane
            var glowObj = new GameObject("GlowRing", typeof(RectTransform), typeof(Image));
            glowObj.transform.SetParent(transform, false);
            var glowRect = glowObj.GetComponent<RectTransform>();
            glowRect.sizeDelta = new Vector2(68f, 68f);
            _glowRing = glowObj.GetComponent<Image>();
            _glowRing.sprite = ProceduralSprites.GlowRing;
            _glowRing.raycastTarget = false;
            _glowRing.enabled = false;

            // Subtle drop shadow
            var shadowObj = new GameObject("Shadow", typeof(RectTransform), typeof(Image));
            shadowObj.transform.SetParent(transform, false);
            var shadowRect = shadowObj.GetComponent<RectTransform>();
            shadowRect.sizeDelta = new Vector2(44f, 44f);
            shadowRect.anchoredPosition = new Vector2(2f, -3f);
            _shadow = shadowObj.GetComponent<Image>();
            _shadow.sprite = ProceduralSprites.Airplane;
            _shadow.color = new Color(0f, 0f, 0f, 0.35f);
            _shadow.raycastTarget = false;

            // Main colored airplane body
            var bodyObj = new GameObject("Body", typeof(RectTransform), typeof(Image));
            bodyObj.transform.SetParent(transform, false);
            var bodyRect = bodyObj.GetComponent<RectTransform>();
            bodyRect.sizeDelta = new Vector2(44f, 44f);
            _body = bodyObj.GetComponent<Image>();
            _body.sprite = ProceduralSprites.Airplane;
            _body.color = tint;
            _body.raycastTarget = false;

            // Upright number badge (1..4)
            var badgeObj = new GameObject("Badge", typeof(RectTransform), typeof(Image));
            badgeObj.transform.SetParent(transform, false);
            var badgeRect = badgeObj.GetComponent<RectTransform>();
            badgeRect.sizeDelta = new Vector2(19f, 19f);
            badgeRect.anchoredPosition = new Vector2(14f, -13f);
            var badgeImg = badgeObj.GetComponent<Image>();
            badgeImg.sprite = ProceduralSprites.Circle;
            badgeImg.color = new Color(0.10f, 0.13f, 0.19f, 0.92f);
            badgeImg.raycastTarget = false;

            var numObj = new GameObject("Num", typeof(RectTransform), typeof(Text));
            numObj.transform.SetParent(badgeObj.transform, false);
            var numRect = numObj.GetComponent<RectTransform>();
            numRect.anchorMin = Vector2.zero;
            numRect.anchorMax = Vector2.one;
            numRect.offsetMin = Vector2.zero;
            numRect.offsetMax = Vector2.zero;
            _badgeText = numObj.GetComponent<Text>();
            _badgeText.font = boldFont;
            _badgeText.text = (planeId + 1).ToString();
            _badgeText.fontSize = 12;
            _badgeText.alignment = TextAnchor.MiddleCenter;
            _badgeText.color = Color.white;
            _badgeText.raycastTarget = false;
        }

        public void SetSelectable(bool selectable)
        {
            _selectable = selectable;
            _button.interactable = selectable;
            _glowRing.enabled = selectable;
            _pulseTime = 0f;
            if (!selectable)
            {
                transform.localScale = Vector3.one;
            }
            else
            {
                transform.SetAsLastSibling();
            }
        }

        public void SetPositionImmediate(Vector2 anchoredPos, float headingDegrees, float scale = 1f)
        {
            _rect.anchoredPosition = anchoredPos;
            SetHeading(headingDegrees);
            transform.localScale = Vector3.one * scale;
        }

        public void SetHeading(float headingDegrees)
        {
            var rot = Quaternion.Euler(0f, 0f, headingDegrees);
            _body.rectTransform.localRotation = rot;
            _shadow.rectTransform.localRotation = rot;
        }

        public IEnumerator AnimateAlongPath(List<Vector2> screenPoints, float finalHeading, float stepDuration = 0.10f)
        {
            transform.SetAsLastSibling();
            for (int i = 1; i < screenPoints.Count; i++)
            {
                Vector2 start = screenPoints[i - 1];
                Vector2 end = screenPoints[i];
                Vector2 delta = end - start;
                if (delta.sqrMagnitude > 1f)
                {
                    float deg = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg - 90f;
                    SetHeading(deg);
                }

                float dist = delta.magnitude;
                float dur = dist > 140f ? stepDuration * 2.2f : stepDuration;
                float t = 0f;
                while (t < dur)
                {
                    t += Time.deltaTime;
                    float u = Mathf.Clamp01(t / dur);
                    float smooth = u * u * (3f - 2f * u);
                    _rect.anchoredPosition = Vector2.Lerp(start, end, smooth);
                    float hop = 1f + Mathf.Sin(u * Mathf.PI) * (dist > 140f ? 0.34f : 0.18f);
                    transform.localScale = Vector3.one * hop;
                    yield return null;
                }
                _rect.anchoredPosition = end;
            }

            SetHeading(finalHeading);
            transform.localScale = Vector3.one;
        }

        private void Update()
        {
            if (!_selectable) return;
            _pulseTime += Time.deltaTime * 5.2f;
            float s = 1.0f + Mathf.Sin(_pulseTime) * 0.12f;
            _glowRing.rectTransform.localScale = Vector3.one * (1.05f + Mathf.Sin(_pulseTime) * 0.14f);
            transform.localScale = Vector3.one * s;
        }

        private void HandleClick()
        {
            if (_selectable)
            {
                _onClick?.Invoke(PlaneId);
            }
        }
    }
}
