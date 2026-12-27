using System;
using RingRace.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace RingRace.Unity
{
    public sealed class RingRaceHUD : MonoBehaviour
    {
        public Canvas Canvas { get; private set; }
        public MobileDrivingInputState TouchInput { get; } = new MobileDrivingInputState();
        public bool TouchControlsVisible { get; private set; }
        public event Action OnRestartRequested;
        public event Action OnAutopilotToggleRequested;
        public event Action OnResetRequested;
        public event Action OnSwitchSceneRequested;

        private bool _autopilotEnabled = true;
        private Text _autopilotButtonText;
        private Text _routeBadgeText;
        private GameObject _forkPromptPanel;
        private Text _forkPromptText;
        private GameObject _jumpBannerPanel;
        private Text _jumpBannerText;
        private Image _autopilotButtonImage;
        private GameObject _autopilotBadge;
        private Text _autopilotBadgeText;
        private GameObject _controlsHintPanel;
        private Text _controlsHintText;
        private RectTransform _speedPanelRect;
        private RingRaceTouchControls _touchControls;

        private Font _regularFont;
        private Font _boldFont;

        private Text _lapText;
        private Text _rankText;
        private Text _timeText;
        private Text _bestLapText;
        private Text _gravityBadgeText;
        private Text _speedText;
        private Text _boostStatusText;
        private RectTransform _nitroFillRect;
        private Image _nitroFillImage;

        private GameObject _finishPanel;
        private Text _finishTitleText;
        private Text _finishDetailText;

        // Cached telemetry state to avoid per-frame string allocations & Canvas rebuilds
        private int _lastLap = -1;
        private int _lastTotalLaps = -1;
        private int _lastRank = -1;
        private int _lastRacerCount = -1;
        private int _lastHudTick = -1;
        private int _lastBestLapTick = int.MinValue;
        private int _lastRingDeg = -1;
        private bool _lastInverted;
        private int _lastKmh = -1;
        private bool _lastBoostingSpeed;
        private int _lastNitroPct = -1;
        private int _lastBoostMode = -1;

        private void ResetTelemetryCache()
        {
            _lastLap = -1;
            _lastTotalLaps = -1;
            _lastRank = -1;
            _lastRacerCount = -1;
            _lastHudTick = -1;
            _lastBestLapTick = int.MinValue;
            _lastRingDeg = -1;
            _lastInverted = false;
            _lastKmh = -1;
            _lastBoostingSpeed = false;
            _lastNitroPct = -1;
            _lastBoostMode = -1;
        }

        public void BuildUI()
        {
            ResetTelemetryCache();
            _regularFont = Resources.Load<Font>("Fonts/NotoSansCJKsc-Regular") ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _boldFont = Resources.Load<Font>("Fonts/NotoSansCJKsc-Bold") ?? _regularFont;

            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                es.transform.SetParent(transform, false);
            }

            var canvasObj = new GameObject("RingRaceHUDCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObj.transform.SetParent(transform, false);
            Canvas = canvasObj.GetComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.sortingOrder = 10;

            var scaler = canvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Safe-area container keeps HUD & touch controls clear of Dynamic Island and Home Indicator
            var safeObj = new GameObject("SafeAreaRoot", typeof(RectTransform), typeof(SafeAreaFitter));
            safeObj.transform.SetParent(canvasObj.transform, false);
            var safeRt = safeObj.GetComponent<RectTransform>();
            safeRt.anchorMin = Vector2.zero;
            safeRt.anchorMax = Vector2.one;
            safeRt.offsetMin = Vector2.zero;
            safeRt.offsetMax = Vector2.zero;
            Transform uiRoot = safeObj.transform;

            // Top-Left Telemetry Card (Lap / Rank / Timer)
            var topLeft = CreatePanel(uiRoot, "TopLeftPanel",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(36f, -32f), new Vector2(430f, 198f),
                new Color(0.04f, 0.08f, 0.14f, 0.78f));

            _lapText = CreateText(topLeft.transform, "LapText", "第 1 / 3 圈", 34, true, new Color(0.28f, 0.98f, 0.82f),
                new Vector2(22f, -18f), new Vector2(210f, 46f), TextAnchor.MiddleLeft);
            _rankText = CreateText(topLeft.transform, "RankText", "第 1 / 4 名", 34, true, new Color(1.0f, 0.86f, 0.30f),
                new Vector2(225f, -18f), new Vector2(190f, 46f), TextAnchor.MiddleRight);
            _timeText = CreateText(topLeft.transform, "TimeText", "用时  00:00.00", 26, false, Color.white,
                new Vector2(22f, -82f), new Vector2(386f, 40f), TextAnchor.MiddleLeft);
            _bestLapText = CreateText(topLeft.transform, "BestLapText", "最佳圈速  --:--.--", 24, false, new Color(0.75f, 0.88f, 0.96f),
                new Vector2(22f, -134f), new Vector2(386f, 38f), TextAnchor.MiddleLeft);

            // Top-Right Anti-Gravity Indicator Card
            var topRight = CreatePanel(uiRoot, "TopRightPanel",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-36f, -32f), new Vector2(430f, 108f),
                new Color(0.04f, 0.08f, 0.14f, 0.78f));

            CreateText(topRight.transform, "TitleBadge", "巨环树藤反重力赛", 22, true, new Color(0.35f, 1.0f, 0.65f),
                new Vector2(20f, -12f), new Vector2(390f, 34f), TextAnchor.MiddleRight);
            _gravityBadgeText = CreateText(topRight.transform, "GravityBadge", "反重力：离心向外 · 0°", 26, true, new Color(0.28f, 0.94f, 1.0f),
                new Vector2(20f, -52f), new Vector2(390f, 40f), TextAnchor.MiddleRight);

            // Bottom-Right Speedometer & Nitro Gauge (repositioned to Top-Right below gravity card on touch screens)
            var botRight = CreatePanel(uiRoot, "BottomRightPanel",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-36f, 36f), new Vector2(380f, 178f),
                new Color(0.04f, 0.08f, 0.14f, 0.80f));
            _speedPanelRect = botRight.GetComponent<RectTransform>();

            _speedText = CreateText(botRight.transform, "SpeedText", "0 km/h", 56, true, Color.white,
                new Vector2(20f, -14f), new Vector2(340f, 74f), TextAnchor.MiddleRight);

            _boostStatusText = CreateText(botRight.transform, "NitroLabel", "氮气推进  100%", 22, true, new Color(0.30f, 0.95f, 1.0f),
                new Vector2(22f, -98f), new Vector2(336f, 32f), TextAnchor.MiddleLeft);

            // Nitro Bar Background + Fill
            var barBg = CreatePanel(botRight.transform, "NitroBarBg",
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(22f, 22f), new Vector2(336f, 22f),
                new Color(0.14f, 0.20f, 0.28f, 0.95f));

            var fillObj = new GameObject("NitroFill", typeof(RectTransform), typeof(Image));
            fillObj.transform.SetParent(barBg.transform, false);
            _nitroFillRect = fillObj.GetComponent<RectTransform>();
            _nitroFillRect.anchorMin = new Vector2(0f, 0f);
            _nitroFillRect.anchorMax = new Vector2(1f, 1f);
            _nitroFillRect.pivot = new Vector2(0f, 0.5f);
            _nitroFillRect.offsetMin = Vector2.zero;
            _nitroFillRect.offsetMax = Vector2.zero;
            _nitroFillImage = fillObj.GetComponent<Image>();
            _nitroFillImage.color = new Color(0.18f, 0.96f, 1.0f, 1f);

            // Bottom-Center Controls Hint (desktop only; hidden when mobile touch pedals are active)
            _controlsHintPanel = CreatePanel(uiRoot, "ControlsHintPanel",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 28f), new Vector2(900f, 52f),
                new Color(0.04f, 0.08f, 0.14f, 0.68f));

            _controlsHintText = CreateText(_controlsHintPanel.transform, "ControlsHintText",
                "WASD / 方向键 驾驶 · 拖动画面转动镜头 · Space / Shift 氮气加速 · R 复位赛道 · T 切换 AI 托管",
                22, false, new Color(0.86f, 0.93f, 0.98f),
                new Vector2(16f, -8f), new Vector2(868f, 36f), TextAnchor.MiddleCenter);

            // Top-Center AI Autopilot toggle button + status badge
            var autoBtnObj = CreatePanel(uiRoot, "AutopilotToggleButton",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -32f), new Vector2(300f, 72f),
                new Color(0.12f, 0.78f, 0.66f, 0.96f));
            _autopilotButtonImage = autoBtnObj.GetComponent<Image>();
            var autoBtn = autoBtnObj.AddComponent<Button>();
            autoBtn.onClick.AddListener(() => OnAutopilotToggleRequested?.Invoke());
            _autopilotButtonText = CreateText(autoBtnObj.transform, "AutopilotButtonLabel", "AI 托管：开", 32, true, new Color(0.02f, 0.08f, 0.10f),
                new Vector2(0f, -12f), new Vector2(300f, 48f), TextAnchor.MiddleCenter);

            // Scene switch button (to 2D Aeroplane Chess) shown only when MainGame is included in the build
            if (Application.CanStreamedLevelBeLoaded("MainGame"))
            {
                var switchBtnObj = CreatePanel(uiRoot, "SwitchToChessButton",
                    new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                    new Vector2(235f, -32f), new Vector2(146f, 72f),
                    new Color(0.18f, 0.28f, 0.44f, 0.92f));
                var switchBtn = switchBtnObj.AddComponent<Button>();
                switchBtn.onClick.AddListener(() => OnSwitchSceneRequested?.Invoke());
                CreateText(switchBtnObj.transform, "SwitchLabel", "切换飞行棋", 24, true, Color.white,
                    new Vector2(0f, -12f), new Vector2(146f, 48f), TextAnchor.MiddleCenter);
            }

            _autopilotBadge = CreatePanel(uiRoot, "AutopilotStatusBadge",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -114f), new Vector2(440f, 50f),
                new Color(0.04f, 0.10f, 0.16f, 0.82f));
            _autopilotBadge.GetComponent<Image>().raycastTarget = false;
            _autopilotBadgeText = CreateText(_autopilotBadge.transform, "AutopilotBadgeText", "AI 托管跑图中 · 按 T 切回手动", 24, true, new Color(0.36f, 1.0f, 0.84f),
                new Vector2(10f, -8f), new Vector2(420f, 36f), TextAnchor.MiddleCenter);

            // Mobile Multi-Touch Driving Controls
            var touchObj = new GameObject("RingRaceTouchControls");
            touchObj.transform.SetParent(uiRoot, false);
            _touchControls = touchObj.AddComponent<RingRaceTouchControls>();
            _touchControls.Build(uiRoot, TouchInput, _boldFont, _regularFont);
            _touchControls.OnResetClicked += () => OnResetRequested?.Invoke();

            SetTouchControlsVisible(ShouldEnableTouchControls());

            // Finish Overlay Modal (hidden until race completed)
            _finishPanel = CreatePanel(uiRoot, "FinishOverlay",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(640f, 380f),
                new Color(0.04f, 0.08f, 0.15f, 0.94f));

            _finishTitleText = CreateText(_finishPanel.transform, "FinishTitle", "完赛！第 1 名", 48, true, new Color(1.0f, 0.86f, 0.28f),
                new Vector2(40f, -38f), new Vector2(560f, 68f), TextAnchor.MiddleCenter);
            _finishDetailText = CreateText(_finishPanel.transform, "FinishDetail", "", 28, false, Color.white,
                new Vector2(40f, -124f), new Vector2(560f, 120f), TextAnchor.MiddleCenter);

            var btnObj = CreatePanel(_finishPanel.transform, "RestartButton",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 38f), new Vector2(240f, 64f),
                new Color(0.16f, 0.82f, 0.72f, 1f));
            var btn = btnObj.AddComponent<Button>();
            btn.onClick.AddListener(() => OnRestartRequested?.Invoke());
            CreateText(btnObj.transform, "RestartLabel", "再来一局", 28, true, new Color(0.03f, 0.08f, 0.12f),
                new Vector2(0f, -10f), new Vector2(240f, 44f), TextAnchor.MiddleCenter);

            _finishPanel.SetActive(false);
        }

        public void UpdateTelemetry(AntiGravityRacer player, RacerProgress progress, RaceTracker tracker, ForkBranch approachingFork = null)
        {
            if (player == null || progress == null || tracker == null) return;

            int lap = progress.CurrentLap;
            int totalLaps = progress.TotalLaps;
            if (lap != _lastLap || totalLaps != _lastTotalLaps)
            {
                _lastLap = lap;
                _lastTotalLaps = totalLaps;
                _lapText.text = $"第 {lap} / {totalLaps} 圈";
            }

            int rank = progress.Rank;
            int racerCount = tracker.Racers.Count;
            if (rank != _lastRank || racerCount != _lastRacerCount)
            {
                _lastRank = rank;
                _lastRacerCount = racerCount;
                _rankText.text = $"第 {rank} / {racerCount} 名";
            }

            int bestLapTick = float.IsInfinity(progress.BestLapTime) ? -1 : Mathf.FloorToInt(progress.BestLapTime * 100f);
            if (bestLapTick != _lastBestLapTick)
            {
                _lastBestLapTick = bestLapTick;
                _bestLapText.text = bestLapTick < 0
                    ? "最佳圈速  --:--.--"
                    : $"最佳圈速  {FormatTime(progress.BestLapTime)}";
            }

            bool isBoosting = player.IsBoosting;
            if (isBoosting != _lastBoostingSpeed)
            {
                _lastBoostingSpeed = isBoosting;
                _speedText.color = isBoosting ? new Color(1.0f, 0.90f, 0.32f) : Color.white;
                _nitroFillImage.color = isBoosting
                    ? new Color(1.0f, 0.86f, 0.25f, 1f)
                    : new Color(0.18f, 0.96f, 1.0f, 1f);
            }

            // Throttle continuous numeric text/bar updates to 10 Hz to avoid per-frame Canvas rebuilds
            int hudTick = Mathf.FloorToInt(tracker.RaceTime * 10f);
            if (hudTick != _lastHudTick || _lastHudTick < 0)
            {
                _lastHudTick = hudTick;
                _timeText.text = $"用时  {FormatTime(tracker.RaceTime)}";

                float ringDegF = Mathf.Repeat(player.CurrentT * 360f, 360f);
                int ringDeg = Mathf.RoundToInt(ringDegF);
                bool inverted = ringDegF > 110f && ringDegF < 250f;
                if (ringDeg != _lastRingDeg || inverted != _lastInverted)
                {
                    _lastRingDeg = ringDeg;
                    _lastInverted = inverted;
                    _gravityBadgeText.text = inverted
                        ? $"反重力：离心向外 · 倒悬 {ringDeg}°"
                        : $"反重力：离心向外 · {ringDeg}°";
                }

                int kmh = Mathf.RoundToInt(player.SpeedKmh);
                if (kmh != _lastKmh)
                {
                    _lastKmh = kmh;
                    _speedText.text = $"{kmh} km/h";
                }

                int nitroPct = Mathf.RoundToInt(player.Nitro);
                int boostMode = player.BoostPadTimer > 0f ? 2 : (isBoosting ? 1 : 0);
                if (nitroPct != _lastNitroPct || boostMode != _lastBoostMode)
                {
                    bool pctChanged = nitroPct != _lastNitroPct;
                    _lastNitroPct = nitroPct;
                    _lastBoostMode = boostMode;
                    _boostStatusText.text = boostMode == 2
                        ? $"加速带推进！  {nitroPct}%"
                        : (boostMode == 1 ? $"氮气爆发中  {nitroPct}%" : $"氮气推进  {nitroPct}%");
                    if (pctChanged)
                    {
                        _nitroFillRect.anchorMax = new Vector2(Mathf.Clamp01(nitroPct * 0.01f), 1f);
                        _touchControls?.UpdateNitroAvailability(player.Nitro);
                    }
                }
            }

            if (_routeBadgeText != null)
            {
                if (player.IsAirborne)
                {
                    _routeBadgeText.text = $"腾空飞跃 {player.AirTime:F1}s";
                    _routeBadgeText.color = new Color(1f, 0.84f, 0.25f);
                }
                else if (player.CurrentZone == TrackZoneType.VerticalLoop)
                {
                    _routeBadgeText.text = "360° 过山车大回环";
                    _routeBadgeText.color = new Color(1f, 0.45f, 0.20f);
                }
                else if (player.CurrentZone == TrackZoneType.Shortcut)
                {
                    _routeBadgeText.text = "抄近道藤桥 · 加速超车";
                    _routeBadgeText.color = new Color(0.32f, 1f, 0.62f);
                }
                else
                {
                    _routeBadgeText.text = $"主赛道 · {player.GroundedCorners}/4 悬挂接地";
                    _routeBadgeText.color = new Color(0.45f, 0.96f, 1f);
                }
            }

            if (_forkPromptPanel != null && _forkPromptText != null)
            {
                bool showFork = approachingFork != null && player.CurrentZone == TrackZoneType.MainTrack;
                _forkPromptPanel.SetActive(showFork);
                if (showFork)
                {
                    _forkPromptText.text = approachingFork.SideSign < 0f
                        ? $"前方分叉：← 左转 抄近道 ({approachingFork.Name})  |  右转 主赛道 →"
                        : $"前方分叉：← 左转 主赛道  |  右转 抄近道 ({approachingFork.Name}) →";
                }
            }

            if (_jumpBannerPanel != null && _jumpBannerText != null)
            {
                bool showJump = player.JumpBannerTimer > 0f && !string.IsNullOrEmpty(player.LastJumpBanner);
                _jumpBannerPanel.SetActive(showJump);
                if (showJump) _jumpBannerText.text = player.LastJumpBanner;
            }

            if (progress.IsFinished && !_finishPanel.activeSelf)
            {
                _finishPanel.SetActive(true);
                _finishTitleText.text = $"完赛！第 {progress.Rank} 名";
                string bestStr = float.IsInfinity(progress.BestLapTime) ? "--:--.--" : FormatTime(progress.BestLapTime);
                string tail = _autopilotEnabled ? "AI 托管继续巡航中 · 点击「再来一局」重新开始" : "巨环树藤反重力赛已完成";
                _finishDetailText.text = $"总用时：{FormatTime(progress.FinishTime)}\n最佳圈速：{bestStr}\n{tail}";
            }
        }

        public bool AutopilotBadgeVisible => _autopilotBadge != null && _autopilotBadge.activeSelf;
        public string AutopilotButtonLabel => _autopilotButtonText != null ? _autopilotButtonText.text : string.Empty;

        public static bool ShouldEnableTouchControls()
        {
            return Application.isMobilePlatform || Touchscreen.current != null;
        }

        public void SetTouchControlsVisible(bool visible)
        {
            TouchControlsVisible = visible;
            _touchControls?.SetVisible(visible);

            if (_controlsHintPanel != null)
            {
                _controlsHintPanel.SetActive(!visible);
            }

            // Place the Speedometer / Nitro gauge below Top-Right card on touch screens so it never overlaps the right-thumb pedals
            if (_speedPanelRect != null)
            {
                if (visible)
                {
                    _speedPanelRect.anchorMin = new Vector2(1f, 1f);
                    _speedPanelRect.anchorMax = new Vector2(1f, 1f);
                    _speedPanelRect.pivot = new Vector2(1f, 1f);
                    _speedPanelRect.anchoredPosition = new Vector2(-36f, -154f);
                }
                else
                {
                    _speedPanelRect.anchorMin = new Vector2(1f, 0f);
                    _speedPanelRect.anchorMax = new Vector2(1f, 0f);
                    _speedPanelRect.pivot = new Vector2(1f, 0f);
                    _speedPanelRect.anchoredPosition = new Vector2(-36f, 36f);
                }
            }

            if (_autopilotBadgeText != null)
            {
                _autopilotBadgeText.text = visible
                    ? "AI 托管跑图中 · 轻触方向/油门即接管"
                    : "AI 托管跑图中 · 按 T 切回手动";
            }
        }

        public void SetAutopilotState(bool enabled)
        {
            _autopilotEnabled = enabled;
            if (_autopilotButtonText != null)
            {
                _autopilotButtonText.text = enabled ? "AI 托管：开" : "AI 托管：关";
                _autopilotButtonText.color = enabled ? new Color(0.02f, 0.08f, 0.10f) : Color.white;
            }
            if (_autopilotButtonImage != null)
            {
                _autopilotButtonImage.color = enabled
                    ? new Color(0.12f, 0.78f, 0.66f, 0.96f)
                    : new Color(0.22f, 0.26f, 0.34f, 0.94f);
            }
            if (_autopilotBadge != null)
            {
                _autopilotBadge.SetActive(enabled);
            }
            if (_controlsHintText != null)
            {
                _controlsHintText.text = enabled
                    ? "AI 托管自动跑图中 · 拖动画面转动镜头 · 按 T 或点击上方按钮切回手动 · R 复位赛道"
                    : "WASD / 方向键 驾驶 · 拖动画面转动镜头 · Space / Shift 氮气加速 · R 复位赛道 · T 开启 AI 托管";
            }
        }

        public void HideFinishOverlay()
        {
            if (_finishPanel != null) _finishPanel.SetActive(false);
            ResetTelemetryCache();
        }

        private static string FormatTime(float sec)
        {
            int mins = Mathf.FloorToInt(sec / 60f);
            float rem = sec - mins * 60f;
            return $"{mins:00}:{rem:00.00}";
        }

        private GameObject CreatePanel(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            go.GetComponent<Image>().color = color;
            return go;
        }

        private Text CreateText(
            Transform parent,
            string name,
            string content,
            int fontSize,
            bool bold,
            Color color,
            Vector2 anchoredPos,
            Vector2 size,
            TextAnchor align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            var txt = go.GetComponent<Text>();
            txt.text = content;
            txt.font = bold ? _boldFont : _regularFont;
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = align;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            return txt;
        }
    }
}
