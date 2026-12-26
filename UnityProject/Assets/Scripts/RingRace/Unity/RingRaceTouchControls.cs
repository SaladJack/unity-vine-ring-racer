using System;
using System.Collections.Generic;
using RingRace.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RingRace.Unity
{
    /// <summary>
    /// Multi-touch hold button that tracks active pointer IDs independently so simultaneous
    /// thumb inputs (steering + gas + nitro) never interfere with one another.
    /// </summary>
    public sealed class TouchHoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        private readonly HashSet<int> _activePointers = new HashSet<int>();
        private Image _background;
        private Color _normalColor;
        private Color _pressedColor;
        private Action<bool> _onStateChanged;
        private bool _isPressed;

        public bool IsPressed => _isPressed;

        public void Initialize(Image background, Color normalColor, Color pressedColor, Action<bool> onStateChanged)
        {
            _background = background;
            _normalColor = normalColor;
            _pressedColor = pressedColor;
            _onStateChanged = onStateChanged;
            ApplyVisual(false);
        }

        public void SetColors(Color normalColor, Color pressedColor)
        {
            _normalColor = normalColor;
            _pressedColor = pressedColor;
            ApplyVisual(_isPressed);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData == null) return;
            _activePointers.Add(eventData.pointerId);
            UpdatePressedState();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData == null) return;
            _activePointers.Remove(eventData.pointerId);
            UpdatePressedState();
        }

        private void OnDisable()
        {
            ReleaseAll();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) ReleaseAll();
        }

        public void ReleaseAll()
        {
            _activePointers.Clear();
            UpdatePressedState();
        }

        private void UpdatePressedState()
        {
            bool next = _activePointers.Count > 0;
            if (next == _isPressed) return;
            _isPressed = next;
            ApplyVisual(next);
            _onStateChanged?.Invoke(next);
        }

        private void ApplyVisual(bool pressed)
        {
            if (_background != null)
            {
                _background.color = pressed ? _pressedColor : _normalColor;
            }
            transform.localScale = pressed ? Vector3.one * 0.94f : Vector3.one;
        }
    }

    /// <summary>
    /// Unified left-thumb steering pad with visual Left / Right halves.
    /// Supports both direct tap and smooth thumb sliding between left and right without lifting.
    /// </summary>
    public sealed class TouchSteeringPad : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private RectTransform _rect;
        private Image _leftBg;
        private Image _rightBg;
        private Color _idleColor;
        private Color _activeColor;
        private Action<float> _onSteerChanged;
        private int _activePointerId = int.MinValue;
        private float _currentSteer;

        public float CurrentSteer => _currentSteer;

        public void Initialize(
            RectTransform rect,
            Image leftBg,
            Image rightBg,
            Color idleColor,
            Color activeColor,
            Action<float> onSteerChanged)
        {
            _rect = rect;
            _leftBg = leftBg;
            _rightBg = rightBg;
            _idleColor = idleColor;
            _activeColor = activeColor;
            _onSteerChanged = onSteerChanged;
            SetSteer(0f);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData == null) return;
            _activePointerId = eventData.pointerId;
            UpdateFromPointer(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData == null || eventData.pointerId != _activePointerId) return;
            UpdateFromPointer(eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData == null || eventData.pointerId != _activePointerId) return;
            _activePointerId = int.MinValue;
            SetSteer(0f);
        }

        private void OnDisable()
        {
            _activePointerId = int.MinValue;
            SetSteer(0f);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                _activePointerId = int.MinValue;
                SetSteer(0f);
            }
        }

        private void UpdateFromPointer(PointerEventData eventData)
        {
            if (_rect == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _rect, eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
            {
                return;
            }

            float halfW = Mathf.Max(1f, _rect.rect.width * 0.5f);
            float normalized = Mathf.Clamp(localPoint.x / halfW, -1f, 1f);

            // Responsive curve: slight deadzone in the seam, fast ramp to full lock on outer 65%
            float abs = Mathf.Abs(normalized);
            float mapped = abs < 0.06f
                ? 0f
                : Mathf.Sign(normalized) * Mathf.Clamp01((abs - 0.06f) / 0.55f);

            SetSteer(mapped);
        }

        private void SetSteer(float value)
        {
            _currentSteer = value;
            if (_leftBg != null)
            {
                _leftBg.color = value < -0.05f
                    ? Color.Lerp(_idleColor, _activeColor, Mathf.Clamp01(-value))
                    : _idleColor;
            }
            if (_rightBg != null)
            {
                _rightBg.color = value > 0.05f
                    ? Color.Lerp(_idleColor, _activeColor, Mathf.Clamp01(value))
                    : _idleColor;
            }
            _onSteerChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Builds and manages mobile touch driving controls for Anti-Gravity Vine Ring Racer:
    /// bottom-left thumb steering pad (Left/Right + slide), bottom-right Gas / Brake / Nitro
    /// hold pedals, and top-bar Reset button.
    /// </summary>
    public sealed class RingRaceTouchControls : MonoBehaviour
    {
        public MobileDrivingInputState InputState { get; private set; }
        public event Action OnResetClicked;

        private GameObject _controlsRoot;
        private TouchHoldButton _nitroButton;
        private Text _nitroLabel;
        private bool _lastNitroReady = true;

        private static readonly Color NitroReadyNormal = new Color(0.95f, 0.56f, 0.12f, 0.88f);
        private static readonly Color NitroReadyPressed = new Color(1.00f, 0.78f, 0.24f, 0.98f);
        private static readonly Color NitroLowNormal = new Color(0.28f, 0.30f, 0.36f, 0.62f);
        private static readonly Color NitroLowPressed = new Color(0.36f, 0.38f, 0.44f, 0.78f);

        public void Build(Transform safeAreaParent, MobileDrivingInputState inputState, Font boldFont, Font regularFont)
        {
            InputState = inputState ?? new MobileDrivingInputState();

            _controlsRoot = new GameObject("MobileTouchControls", typeof(RectTransform));
            _controlsRoot.transform.SetParent(safeAreaParent, false);
            var rootRt = _controlsRoot.GetComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;

            BuildSteeringPad(_controlsRoot.transform, boldFont);
            BuildRightPedals(_controlsRoot.transform, boldFont, regularFont);
            BuildResetButton(_controlsRoot.transform, boldFont);
        }

        public void SetVisible(bool visible)
        {
            if (_controlsRoot != null)
            {
                _controlsRoot.SetActive(visible);
            }
            if (!visible)
            {
                InputState?.Clear();
            }
        }

        public void UpdateNitroAvailability(float nitroPercent)
        {
            bool ready = nitroPercent >= 5f;
            if (ready == _lastNitroReady) return;
            _lastNitroReady = ready;

            if (_nitroButton != null)
            {
                _nitroButton.SetColors(
                    ready ? NitroReadyNormal : NitroLowNormal,
                    ready ? NitroReadyPressed : NitroLowPressed);
            }
            if (_nitroLabel != null)
            {
                _nitroLabel.color = ready ? new Color(0.06f, 0.04f, 0.02f, 1f) : new Color(0.75f, 0.78f, 0.84f, 0.85f);
            }
        }

        private void BuildSteeringPad(Transform parent, Font boldFont)
        {
            var padObj = new GameObject("TouchSteeringPad", typeof(RectTransform), typeof(Image));
            padObj.transform.SetParent(parent, false);
            var padRt = padObj.GetComponent<RectTransform>();
            padRt.anchorMin = new Vector2(0f, 0f);
            padRt.anchorMax = new Vector2(0f, 0f);
            padRt.pivot = new Vector2(0f, 0f);
            padRt.anchoredPosition = new Vector2(36f, 34f);
            padRt.sizeDelta = new Vector2(420f, 196f);

            // Transparent hit surface spanning both halves + middle seam so thumb slides stay tracked
            var hitImg = padObj.GetComponent<Image>();
            hitImg.color = new Color(0f, 0f, 0f, 0.001f);

            Color idleColor = new Color(0.07f, 0.14f, 0.24f, 0.76f);
            Color activeColor = new Color(0.16f, 0.76f, 0.96f, 0.94f);

            var leftImg = CreateSubPanel(padObj.transform, "SteerLeftVisual",
                new Vector2(0f, 0f), new Vector2(0.485f, 1f), idleColor);
            leftImg.raycastTarget = false;
            CreateCenteredLabel(leftImg.transform, "LeftGlyph", "◀\n左转", boldFont, 34, Color.white);

            var rightImg = CreateSubPanel(padObj.transform, "SteerRightVisual",
                new Vector2(0.515f, 0f), new Vector2(1f, 1f), idleColor);
            rightImg.raycastTarget = false;
            CreateCenteredLabel(rightImg.transform, "RightGlyph", "▶\n右转", boldFont, 34, Color.white);

            var steerPad = padObj.AddComponent<TouchSteeringPad>();
            steerPad.Initialize(padRt, leftImg, rightImg, idleColor, activeColor, value =>
            {
                InputState.AnalogSteer = value;
                InputState.SteerLeftHeld = value < -0.05f;
                InputState.SteerRightHeld = value > 0.05f;
            });
        }

        private void BuildRightPedals(Transform parent, Font boldFont, Font regularFont)
        {
            // Brake / Reverse pedal (left of Gas)
            CreateHoldPedal(
                parent,
                "TouchBrakeButton",
                "刹车\n倒车",
                boldFont,
                30,
                new Vector2(-248f, 34f),
                new Vector2(168f, 168f),
                new Color(0.84f, 0.26f, 0.26f, 0.80f),
                new Color(1.00f, 0.40f, 0.36f, 0.96f),
                Color.white,
                pressed => InputState.BrakeHeld = pressed);

            // Primary Gas / Accelerate pedal (bottom-right)
            CreateHoldPedal(
                parent,
                "TouchGasButton",
                "加速\nGAS",
                boldFont,
                34,
                new Vector2(-36f, 34f),
                new Vector2(194f, 194f),
                new Color(0.10f, 0.78f, 0.56f, 0.84f),
                new Color(0.24f, 0.96f, 0.74f, 0.98f),
                new Color(0.02f, 0.10f, 0.08f, 1f),
                pressed => InputState.ThrottleHeld = pressed);

            // Nitro Boost pedal (directly above Gas for quick right-thumb press)
            (_nitroButton, _nitroLabel) = CreateHoldPedal(
                parent,
                "TouchNitroButton",
                "氮气加速",
                boldFont,
                28,
                new Vector2(-36f, 246f),
                new Vector2(194f, 114f),
                NitroReadyNormal,
                NitroReadyPressed,
                new Color(0.06f, 0.04f, 0.02f, 1f),
                pressed => InputState.BoostHeld = pressed);
        }

        private void BuildResetButton(Transform parent, Font boldFont)
        {
            var go = new GameObject("TouchResetButton", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(-235f, -32f);
            rt.sizeDelta = new Vector2(146f, 72f);

            var img = go.GetComponent<Image>();
            img.color = new Color(0.14f, 0.22f, 0.34f, 0.90f);

            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(() =>
            {
                InputState.RequestReset();
                OnResetClicked?.Invoke();
            });

            CreateCenteredLabel(go.transform, "ResetLabel", "复位赛道", boldFont, 26, Color.white);
        }

        private static (TouchHoldButton, Text) CreateHoldPedal(
            Transform parent,
            string name,
            string label,
            Font font,
            int fontSize,
            Vector2 anchoredPos,
            Vector2 size,
            Color normalColor,
            Color pressedColor,
            Color textColor,
            Action<bool> onStateChanged)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            var img = go.GetComponent<Image>();
            img.color = normalColor;

            var txt = CreateCenteredLabel(go.transform, "Label", label, font, fontSize, textColor);
            var holdBtn = go.AddComponent<TouchHoldButton>();
            holdBtn.Initialize(img, normalColor, pressedColor, onStateChanged);
            return (holdBtn, txt);
        }

        private static Image CreateSubPanel(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var img = go.GetComponent<Image>();
            img.color = color;
            return img;
        }

        private static Text CreateCenteredLabel(Transform parent, string name, string text, Font font, int fontSize, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var txt = go.GetComponent<Text>();
            txt.text = text;
            txt.font = font;
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.raycastTarget = false;
            return txt;
        }
    }
}
