using System;
using System.Collections;
using System.Collections.Generic;
using AeroplaneChess.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace AeroplaneChess.Unity
{
    public sealed class AeroplaneChessController : MonoBehaviour
    {
        private const float CellSize = 59f;
        private const float BoardInnerSize = CellSize * BoardGeometry.GridSize; // 885px

        private static readonly Color BgColor = new Color(0.086f, 0.106f, 0.149f, 1f);
        private static readonly Color BoardFrameColor = new Color(0.18f, 0.21f, 0.28f, 1f);
        private static readonly Color BoardPaperColor = new Color(0.965f, 0.949f, 0.906f, 1f);
        private static readonly Color HudPanelColor = new Color(0.125f, 0.153f, 0.212f, 1f);
        private static readonly Color HudCardColor = new Color(0.165f, 0.200f, 0.275f, 1f);

        private static readonly Color[] PlayerColors = new Color[4]
        {
            new Color(0.91f, 0.29f, 0.37f, 1f), // Red
            new Color(0.95f, 0.72f, 0.20f, 1f), // Yellow
            new Color(0.23f, 0.51f, 0.96f, 1f), // Blue
            new Color(0.14f, 0.75f, 0.42f, 1f)  // Green
        };

        private static readonly Color[] PlayerSoftColors = new Color[4]
        {
            new Color(0.98f, 0.82f, 0.84f, 1f),
            new Color(0.99f, 0.93f, 0.76f, 1f),
            new Color(0.80f, 0.89f, 0.99f, 1f),
            new Color(0.79f, 0.95f, 0.85f, 1f)
        };

        private Font _regularFont;
        private Font _boldFont;

        private AeroplaneChessEngine _engine;
        private int _selectedPlayerCount = 4;
        private bool _isAnimating;

        private RectTransform _piecesRoot;
        private readonly PlaneView[,] _planeViews = new PlaneView[4, 4];

        // HUD elements
        private Image _turnColorBar;
        private Text _turnHeaderText;
        private Image _diceImage;
        private Button _rollButton;
        private Text _rollButtonText;
        private Text _promptText;
        private Text _logText;
        private readonly List<string> _logEntries = new List<string>();
        private readonly Button[] _modeButtons = new Button[3];
        private readonly Image[] _modeButtonImages = new Image[3];

        // Player cards
        private readonly Image[] _cardBorders = new Image[4];
        private readonly Text[] _cardTitleTexts = new Text[4];
        private readonly Text[] _cardCountTexts = new Text[4];
        private readonly Image[,] _cardProgressDots = new Image[4, 4];

        // Victory overlay
        private GameObject _victoryModal;
        private Text _victoryTitleText;
        private Text _victoryRankingsText;

        private RectTransform _safeAreaRoot;
        private Rect _lastSafeArea = Rect.zero;
        private Vector2Int _lastScreenSize = Vector2Int.zero;

        private void Awake()
        {
            if (Application.isMobilePlatform)
            {
                Application.targetFrameRate = 60;
            }
            ProceduralSprites.EnsureInitialized();
            LoadFonts();
            EnsureCameraAndEventSystem();
            BuildUI();
            StartNewGame(_selectedPlayerCount);
        }

        private void Update()
        {
            ApplySafeAreaIfChanged();

            if (_engine == null || _engine.IsGameOver || _isAnimating) return;

            // Spacebar shortcut for human player to roll dice
            if (_engine.CurrentPlayer.IsHuman &&
                _engine.Phase == TurnPhase.WaitingForRoll &&
                Keyboard.current != null &&
                Keyboard.current.spaceKey.wasPressedThisFrame)
            {
                OnHumanRollClicked();
            }
        }

        private void ApplySafeAreaIfChanged()
        {
            if (_safeAreaRoot == null || Screen.width <= 0 || Screen.height <= 0) return;
            Rect safe = Screen.safeArea;
            if (safe == _lastSafeArea && _lastScreenSize.x == Screen.width && _lastScreenSize.y == Screen.height) return;
            _lastSafeArea = safe;
            _lastScreenSize = new Vector2Int(Screen.width, Screen.height);
            _safeAreaRoot.anchorMin = new Vector2(Mathf.Clamp01(safe.x / Screen.width), Mathf.Clamp01(safe.y / Screen.height));
            _safeAreaRoot.anchorMax = new Vector2(Mathf.Clamp01((safe.x + safe.width) / Screen.width), Mathf.Clamp01((safe.y + safe.height) / Screen.height));
            _safeAreaRoot.offsetMin = Vector2.zero;
            _safeAreaRoot.offsetMax = Vector2.zero;
        }

        private void LoadFonts()
        {
            _regularFont = Resources.Load<Font>("Fonts/NotoSansCJKsc-Regular");
            _boldFont = Resources.Load<Font>("Fonts/NotoSansCJKsc-Bold");
            if (_regularFont == null) _regularFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_boldFont == null) _boldFont = _regularFont;
        }

        private static void EnsureCameraAndEventSystem()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var camObj = new GameObject("Main Camera", typeof(Camera));
                camObj.tag = "MainCamera";
                cam = camObj.GetComponent<Camera>();
            }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = BgColor;
            cam.orthographic = true;

            var es = FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                var esObj = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                es = esObj.GetComponent<EventSystem>();
            }
            else if (es.GetComponent<InputSystemUIInputModule>() == null)
            {
                var legacy = es.GetComponent<StandaloneInputModule>();
                if (legacy != null) Destroy(legacy);
                es.gameObject.AddComponent<InputSystemUIInputModule>();
            }
        }

        private void BuildUI()
        {
            var canvasObj = new GameObject("GameCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = canvasObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.pixelPerfect = false;

            var scaler = canvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Full-screen background
            var bg = CreatePanel(canvasObj.transform, "Background", BgColor, null);
            StretchFull(bg.GetComponent<RectTransform>());

            // Safe-area container (respects Dynamic Island & Home Indicator on iPhone)
            var safeObj = new GameObject("SafeAreaRoot", typeof(RectTransform));
            safeObj.transform.SetParent(canvasObj.transform, false);
            _safeAreaRoot = safeObj.GetComponent<RectTransform>();
            StretchFull(_safeAreaRoot);
            ApplySafeAreaIfChanged();

            // Main horizontal layout container
            var root = new GameObject("MainLayout", typeof(RectTransform));
            root.transform.SetParent(_safeAreaRoot, false);
            var rootRect = root.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.sizeDelta = new Vector2(1620f, 990f);

            BuildBoardPanel(root.transform);
            BuildHudPanel(root.transform);
            BuildVictoryModal(_safeAreaRoot);
        }

        private void BuildBoardPanel(Transform parent)
        {
            // Outer dark frame
            var frame = CreatePanel(parent, "BoardFrame", BoardFrameColor, ProceduralSprites.RoundedTile);
            var frameRect = frame.GetComponent<RectTransform>();
            frameRect.anchorMin = new Vector2(0f, 0.5f);
            frameRect.anchorMax = new Vector2(0f, 0.5f);
            frameRect.pivot = new Vector2(0f, 0.5f);
            frameRect.sizeDelta = new Vector2(970f, 970f);
            frameRect.anchoredPosition = new Vector2(10f, 0f);

            // Inner cream paper surface
            var paper = CreatePanel(frame.transform, "BoardPaper", BoardPaperColor, ProceduralSprites.RoundedTile);
            var paperRect = paper.GetComponent<RectTransform>();
            paperRect.sizeDelta = new Vector2(936f, 936f);

            // Grid container centered on paper
            var gridObj = new GameObject("BoardGrid", typeof(RectTransform));
            gridObj.transform.SetParent(paper.transform, false);
            var gridRect = gridObj.GetComponent<RectTransform>();
            gridRect.sizeDelta = new Vector2(BoardInnerSize, BoardInnerSize);

            // 1. Corner Hangar Bases
            BuildHangarZone(gridObj.transform, PlayerColor.Red, new Vector2(1.65f, 13.05f), "红方停机坪");
            BuildHangarZone(gridObj.transform, PlayerColor.Yellow, new Vector2(12.45f, 12.45f), "黄方停机坪");
            BuildHangarZone(gridObj.transform, PlayerColor.Blue, new Vector2(12.35f, 1.15f), "蓝方停机坪");
            BuildHangarZone(gridObj.transform, PlayerColor.Green, new Vector2(1.55f, 1.75f), "绿方停机坪");

            // 2. Shortcut dashed flight lanes (drawn underneath track tiles)
            BuildShortcutLine(gridObj.transform, PlayerColor.Red, new BoardCoord(11, 10), new BoardCoord(11, 4));
            BuildShortcutLine(gridObj.transform, PlayerColor.Yellow, new BoardCoord(10, 3), new BoardCoord(4, 3));
            BuildShortcutLine(gridObj.transform, PlayerColor.Blue, new BoardCoord(3, 4), new BoardCoord(3, 10));
            BuildShortcutLine(gridObj.transform, PlayerColor.Green, new BoardCoord(4, 11), new BoardCoord(10, 11));

            // 3. 52 Outer Track Tiles
            for (int i = 0; i < BoardGeometry.OuterTrackLength; i++)
            {
                var coord = BoardGeometry.OuterTiles[i];
                var tileColor = BoardGeometry.GetOuterTileColor(i);
                bool isShortcutStart = (i == 13 || i == 26 || i == 39 || i == 0);
                bool isHomeEntry = (i == 45 || i == 6 || i == 19 || i == 32);

                string glyph = isShortcutStart ? "✈" : (isHomeEntry ? "★" : "");
                CreateTile(gridObj.transform, $"Outer_{i}", coord, PlayerColors[(int)tileColor], glyph, 52f);
            }

            // 4. 4 Launch Pads
            for (int c = 0; c < 4; c++)
            {
                CreateLaunchPad(gridObj.transform, (PlayerColor)c, BoardGeometry.LaunchPads[c]);
            }

            // 5. 4 Home Columns (5 tiles each)
            for (int c = 0; c < 4; c++)
            {
                string arrow = c switch
                {
                    0 => "→",
                    1 => "↓",
                    2 => "←",
                    _ => "↑"
                };
                for (int h = 0; h < 5; h++)
                {
                    CreateTile(gridObj.transform, $"Home_{c}_{h}", BoardGeometry.HomeColumns[c, h],
                        PlayerSoftColors[c], arrow, 50f, PlayerColors[c]);
                }
            }

            // 6. Center 3x3 Finish Emblem
            var centerObj = new GameObject("CenterFinish", typeof(RectTransform), typeof(Image));
            centerObj.transform.SetParent(gridObj.transform, false);
            var centerRect = centerObj.GetComponent<RectTransform>();
            centerRect.anchoredPosition = GridToBoardPos(new BoardCoord(7f, 7f));
            centerRect.sizeDelta = new Vector2(CellSize * 2.85f, CellSize * 2.85f);
            var centerImg = centerObj.GetComponent<Image>();
            centerImg.sprite = ProceduralSprites.CenterFinish;
            centerImg.raycastTarget = false;

            var finishLabel = CreateText(centerObj.transform, "FinishLabel", "终点", _boldFont, 22, new Color(0.22f, 0.16f, 0.04f, 1f), TextAnchor.MiddleCenter);
            StretchFull(finishLabel.rectTransform);

            // 7. Pieces layer on top of board
            var piecesObj = new GameObject("PiecesLayer", typeof(RectTransform));
            piecesObj.transform.SetParent(gridObj.transform, false);
            _piecesRoot = piecesObj.GetComponent<RectTransform>();
            StretchFull(_piecesRoot);

            for (int c = 0; c < 4; c++)
            {
                for (int p = 0; p < 4; p++)
                {
                    var pObj = new GameObject($"Plane_{(PlayerColor)c}_{p}", typeof(RectTransform));
                    pObj.transform.SetParent(_piecesRoot, false);
                    var view = pObj.AddComponent<PlaneView>();
                    view.Initialize((PlayerColor)c, p, PlayerColors[c], _boldFont, OnHumanPlaneClicked);
                    _planeViews[c, p] = view;
                }
            }
        }

        private void BuildHangarZone(Transform parent, PlayerColor color, Vector2 centerGrid, string label)
        {
            var zone = CreatePanel(parent, $"Hangar_{color}", PlayerSoftColors[(int)color], ProceduralSprites.RoundedTile);
            var rect = zone.GetComponent<RectTransform>();
            rect.anchoredPosition = GridToBoardPos(new BoardCoord(centerGrid.x, centerGrid.y));
            rect.sizeDelta = new Vector2(CellSize * 3.35f, CellSize * 3.05f);

            // Header strip inside hangar
            var title = CreateText(zone.transform, "Label", label, _boldFont, 16, PlayerColors[(int)color], TextAnchor.UpperCenter);
            var tRect = title.rectTransform;
            tRect.anchorMin = new Vector2(0f, 1f);
            tRect.anchorMax = new Vector2(1f, 1f);
            tRect.pivot = new Vector2(0.5f, 1f);
            tRect.sizeDelta = new Vector2(0f, 24f);
            tRect.anchoredPosition = new Vector2(0f, -3f);

            // 4 circular parking slots
            for (int i = 0; i < 4; i++)
            {
                var slotCoord = BoardGeometry.HangarSlots[(int)color, i];
                var slot = new GameObject($"Slot_{color}_{i}", typeof(RectTransform), typeof(Image));
                slot.transform.SetParent(parent, false);
                var sRect = slot.GetComponent<RectTransform>();
                sRect.anchoredPosition = GridToBoardPos(slotCoord);
                sRect.sizeDelta = new Vector2(46f, 46f);
                var sImg = slot.GetComponent<Image>();
                sImg.sprite = ProceduralSprites.Circle;
                sImg.color = Color.white;
                sImg.raycastTarget = false;

                var inner = new GameObject("Inner", typeof(RectTransform), typeof(Image));
                inner.transform.SetParent(slot.transform, false);
                var iRect = inner.GetComponent<RectTransform>();
                iRect.sizeDelta = new Vector2(36f, 36f);
                var iImg = inner.GetComponent<Image>();
                iImg.sprite = ProceduralSprites.Circle;
                iImg.color = PlayerSoftColors[(int)color];
                iImg.raycastTarget = false;
            }
        }

        private void BuildShortcutLine(Transform parent, PlayerColor color, BoardCoord from, BoardCoord to)
        {
            Vector2 p0 = GridToBoardPos(from);
            Vector2 p1 = GridToBoardPos(to);
            int dashes = 9;
            Color dashCol = PlayerColors[(int)color];
            dashCol.a = 0.72f;

            for (int i = 1; i < dashes; i++)
            {
                float u = (float)i / dashes;
                Vector2 pos = Vector2.Lerp(p0, p1, u);
                var dot = new GameObject($"Dash_{color}_{i}", typeof(RectTransform), typeof(Image));
                dot.transform.SetParent(parent, false);
                var r = dot.GetComponent<RectTransform>();
                r.anchoredPosition = pos;
                bool horizontal = Mathf.Abs(p1.x - p0.x) > Mathf.Abs(p1.y - p0.y);
                r.sizeDelta = horizontal ? new Vector2(22f, 8f) : new Vector2(8f, 22f);
                var img = dot.GetComponent<Image>();
                img.sprite = ProceduralSprites.RoundedTile;
                img.color = dashCol;
                img.raycastTarget = false;
            }
        }

        private void CreateTile(Transform parent, string name, BoardCoord coord, Color bg, string symbol, float size, Color? symbolColor = null)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(Image));
            obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>();
            rect.anchoredPosition = GridToBoardPos(coord);
            rect.sizeDelta = new Vector2(size, size);
            var img = obj.GetComponent<Image>();
            img.sprite = ProceduralSprites.RoundedTile;
            img.color = bg;
            img.raycastTarget = false;

            if (!string.IsNullOrEmpty(symbol))
            {
                var txt = CreateText(obj.transform, "Sym", symbol, _boldFont, 22, symbolColor ?? Color.white, TextAnchor.MiddleCenter);
                StretchFull(txt.rectTransform);
            }
        }

        private void CreateLaunchPad(Transform parent, PlayerColor color, BoardCoord coord)
        {
            var obj = new GameObject($"LaunchPad_{color}", typeof(RectTransform), typeof(Image));
            obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>();
            rect.anchoredPosition = GridToBoardPos(coord);
            rect.sizeDelta = new Vector2(52f, 52f);
            var img = obj.GetComponent<Image>();
            img.sprite = ProceduralSprites.Circle;
            img.color = PlayerColors[(int)color];
            img.raycastTarget = false;

            var inner = new GameObject("Inner", typeof(RectTransform), typeof(Image));
            inner.transform.SetParent(obj.transform, false);
            var iRect = inner.GetComponent<RectTransform>();
            iRect.sizeDelta = new Vector2(40f, 40f);
            var iImg = inner.GetComponent<Image>();
            iImg.sprite = ProceduralSprites.Circle;
            iImg.color = Color.white;
            iImg.raycastTarget = false;

            var txt = CreateText(inner.transform, "Lbl", "起飞", _boldFont, 13, PlayerColors[(int)color], TextAnchor.MiddleCenter);
            StretchFull(txt.rectTransform);
        }

        private void BuildHudPanel(Transform parent)
        {
            var hud = CreatePanel(parent, "HudPanel", HudPanelColor, ProceduralSprites.RoundedTile);
            var hudRect = hud.GetComponent<RectTransform>();
            hudRect.anchorMin = new Vector2(1f, 0.5f);
            hudRect.anchorMax = new Vector2(1f, 0.5f);
            hudRect.pivot = new Vector2(1f, 0.5f);
            hudRect.sizeDelta = new Vector2(600f, 970f);
            hudRect.anchoredPosition = new Vector2(-10f, 0f);

            float y = -22f;

            // Title Header
            var title = CreateText(hud.transform, "Title", "经典飞行棋", _boldFont, 34, Color.white, TextAnchor.MiddleLeft);
            title.verticalOverflow = VerticalWrapMode.Overflow;
            PlaceTop(title.rectTransform, 28f, y - 4f, 220f, 52f);

            var sub = CreateText(hud.transform, "Subtitle", "单机 · 1 玩家 + AI", _regularFont, 16, new Color(0.68f, 0.74f, 0.85f, 1f), TextAnchor.MiddleLeft);
            PlaceTop(sub.rectTransform, 232f, y + 6f, 175f, 34f);

            var (raceBtn, _, _) = CreateButton(hud.transform, "SwitchToRaceBtn", "反重力赛车", _boldFont, 18,
                new Color(0.12f, 0.62f, 0.78f, 1f), Color.white);
            PlaceTop(raceBtn.GetComponent<RectTransform>(), 416f, y + 2f, 156f, 44f);
            raceBtn.onClick.AddListener(() => SceneManager.LoadScene("AntiGravityRingRace"));
            y -= 58f;

            // Mode selector row (2人 / 3人 / 4人 + 重新开始)
            int[] counts = { 2, 3, 4 };
            for (int i = 0; i < 3; i++)
            {
                int count = counts[i];
                var (btn, img, _) = CreateButton(hud.transform, $"Mode_{count}", $"{count}人局", _boldFont, 19,
                    new Color(0.22f, 0.27f, 0.36f, 1f), Color.white);
                PlaceTop(btn.GetComponent<RectTransform>(), 28f + i * 116f, y, 106f, 44f);
                btn.onClick.AddListener(() => StartNewGame(count));
                _modeButtons[i] = btn;
                _modeButtonImages[i] = img;
            }

            var (restartBtn, _, _) = CreateButton(hud.transform, "RestartBtn", "重新开始", _boldFont, 19,
                new Color(0.84f, 0.34f, 0.26f, 1f), Color.white);
            PlaceTop(restartBtn.GetComponent<RectTransform>(), 392f, y, 180f, 44f);
            restartBtn.onClick.AddListener(() => StartNewGame(_selectedPlayerCount));
            y -= 62f;

            // Turn & Dice Card
            var turnCard = CreatePanel(hud.transform, "TurnCard", HudCardColor, ProceduralSprites.RoundedTile);
            PlaceTop(turnCard.GetComponent<RectTransform>(), 24f, y, 552f, 212f);

            var colorBar = CreatePanel(turnCard.transform, "ColorBar", PlayerColors[0], ProceduralSprites.RoundedTile);
            PlaceTop(colorBar.GetComponent<RectTransform>(), 16f, -16f, 520f, 44f);
            _turnColorBar = colorBar.GetComponent<Image>();

            _turnHeaderText = CreateText(colorBar.transform, "TurnText", "当前回合：红方（你）", _boldFont, 22, Color.white, TextAnchor.MiddleCenter);
            StretchFull(_turnHeaderText.rectTransform);

            // Dice visual
            var diceObj = new GameObject("DiceImage", typeof(RectTransform), typeof(Image));
            diceObj.transform.SetParent(turnCard.transform, false);
            var diceRect = diceObj.GetComponent<RectTransform>();
            diceRect.anchorMin = new Vector2(0f, 1f);
            diceRect.anchorMax = new Vector2(0f, 1f);
            diceRect.pivot = new Vector2(0f, 1f);
            diceRect.anchoredPosition = new Vector2(28f, -74f);
            diceRect.sizeDelta = new Vector2(102f, 102f);
            _diceImage = diceObj.GetComponent<Image>();
            _diceImage.sprite = ProceduralSprites.DiceFaces[6];

            // Roll Dice Button
            var (rollBtn, _, rollTxt) = CreateButton(turnCard.transform, "RollButton", "掷骰子", _boldFont, 28,
                new Color(0.16f, 0.68f, 0.42f, 1f), Color.white);
            PlaceTop(rollBtn.GetComponent<RectTransform>(), 152f, -78f, 380f, 64f);
            rollBtn.onClick.AddListener(OnHumanRollClicked);
            _rollButton = rollBtn;
            _rollButtonText = rollTxt;

            // Prompt line
            _promptText = CreateText(turnCard.transform, "Prompt", "点击“掷骰子”或按空格键开始", _regularFont, 18, new Color(0.86f, 0.90f, 0.97f, 1f), TextAnchor.MiddleLeft);
            PlaceTop(_promptText.rectTransform, 154f, -152f, 380f, 40f);
            y -= 230f;

            // 4 Player Status Cards (2x2 grid)
            for (int c = 0; c < 4; c++)
            {
                int col = c % 2;
                int row = c / 2;
                var border = CreatePanel(hud.transform, $"PlayerCardBorder_{c}", new Color(0.24f, 0.29f, 0.38f, 1f), ProceduralSprites.RoundedTile);
                PlaceTop(border.GetComponent<RectTransform>(), 24f + col * 282f, y - row * 102f, 270f, 92f);
                _cardBorders[c] = border.GetComponent<Image>();

                var inner = CreatePanel(border.transform, "Inner", HudCardColor, ProceduralSprites.RoundedTile);
                var iRect = inner.GetComponent<RectTransform>();
                iRect.anchorMin = Vector2.zero;
                iRect.anchorMax = Vector2.one;
                iRect.offsetMin = new Vector2(3f, 3f);
                iRect.offsetMax = new Vector2(-3f, -3f);

                // Color swatch
                var swatch = new GameObject("Swatch", typeof(RectTransform), typeof(Image));
                swatch.transform.SetParent(inner.transform, false);
                var swRect = swatch.GetComponent<RectTransform>();
                swRect.anchorMin = new Vector2(0f, 1f);
                swRect.anchorMax = new Vector2(0f, 1f);
                swRect.pivot = new Vector2(0f, 1f);
                swRect.anchoredPosition = new Vector2(12f, -14f);
                swRect.sizeDelta = new Vector2(22f, 22f);
                var swImg = swatch.GetComponent<Image>();
                swImg.sprite = ProceduralSprites.Circle;
                swImg.color = PlayerColors[c];

                _cardTitleTexts[c] = CreateText(inner.transform, "Name", $"{((PlayerColor)c).ToChineseName()}", _boldFont, 20, Color.white, TextAnchor.MiddleLeft);
                PlaceTop(_cardTitleTexts[c].rectTransform, 42f, -10f, 140f, 30f);

                _cardCountTexts[c] = CreateText(inner.transform, "Count", "0 / 4", _boldFont, 18, new Color(0.78f, 0.84f, 0.94f, 1f), TextAnchor.MiddleRight);
                PlaceTop(_cardCountTexts[c].rectTransform, 178f, -10f, 74f, 30f);

                // 4 plane progress dots
                for (int p = 0; p < 4; p++)
                {
                    var dot = new GameObject($"Dot_{p}", typeof(RectTransform), typeof(Image));
                    dot.transform.SetParent(inner.transform, false);
                    var dRect = dot.GetComponent<RectTransform>();
                    dRect.anchorMin = new Vector2(0f, 0f);
                    dRect.anchorMax = new Vector2(0f, 0f);
                    dRect.pivot = new Vector2(0f, 0f);
                    dRect.anchoredPosition = new Vector2(16f + p * 34f, 14f);
                    dRect.sizeDelta = new Vector2(22f, 22f);
                    var dImg = dot.GetComponent<Image>();
                    dImg.sprite = ProceduralSprites.Circle;
                    dImg.color = new Color(0.32f, 0.37f, 0.46f, 1f);
                    _cardProgressDots[c, p] = dImg;
                }
            }
            y -= 214f;

            // Action Log Card
            var logCard = CreatePanel(hud.transform, "LogCard", HudCardColor, ProceduralSprites.RoundedTile);
            PlaceTop(logCard.GetComponent<RectTransform>(), 24f, y, 552f, 294f);

            var logTitle = CreateText(logCard.transform, "LogTitle", "战况记录", _boldFont, 20, new Color(0.80f, 0.86f, 0.96f, 1f), TextAnchor.MiddleLeft);
            PlaceTop(logTitle.rectTransform, 18f, -10f, 200f, 30f);

            _logText = CreateText(logCard.transform, "LogBody", "", _regularFont, 17, new Color(0.86f, 0.90f, 0.95f, 1f), TextAnchor.UpperLeft);
            _logText.lineSpacing = 1.25f;
            PlaceTop(_logText.rectTransform, 18f, -44f, 516f, 240f);
            y -= 308f;

            // Rules Footer
            var rules = CreateText(hud.transform, "Rules",
                "规则：掷出6可起飞并连掷 · 连续三个6本回合取消\n同色格子自动跳+4 · 飞跃航道直跨+12 · 终点超步反弹",
                _regularFont, 15, new Color(0.62f, 0.69f, 0.80f, 1f), TextAnchor.MiddleCenter);
            PlaceTop(rules.rectTransform, 20f, y, 560f, 54f);
        }

        private void BuildVictoryModal(Transform parent)
        {
            _victoryModal = CreatePanel(parent, "VictoryModal", new Color(0.03f, 0.05f, 0.09f, 0.78f), null);
            StretchFull(_victoryModal.GetComponent<RectTransform>());

            var card = CreatePanel(_victoryModal.transform, "VictoryCard", HudPanelColor, ProceduralSprites.RoundedTile);
            var cardRect = card.GetComponent<RectTransform>();
            cardRect.sizeDelta = new Vector2(540f, 410f);

            _victoryTitleText = CreateText(card.transform, "Title", "红方获胜！", _boldFont, 40, new Color(1f, 0.86f, 0.32f, 1f), TextAnchor.MiddleCenter);
            PlaceTop(_victoryTitleText.rectTransform, 20f, -34f, 500f, 60f);

            _victoryRankingsText = CreateText(card.transform, "Rankings", "", _regularFont, 24, Color.white, TextAnchor.UpperCenter);
            _victoryRankingsText.lineSpacing = 1.35f;
            PlaceTop(_victoryRankingsText.rectTransform, 40f, -112f, 460f, 190f);

            var (againBtn, _, _) = CreateButton(card.transform, "PlayAgainBtn", "再来一局", _boldFont, 26,
                new Color(0.16f, 0.68f, 0.42f, 1f), Color.white);
            PlaceTop(againBtn.GetComponent<RectTransform>(), 150f, -320f, 240f, 58f);
            againBtn.onClick.AddListener(() => StartNewGame(_selectedPlayerCount));

            _victoryModal.SetActive(false);
        }

        public void StartNewGame(int playerCount)
        {
            StopAllCoroutines();
            _isAnimating = false;
            _selectedPlayerCount = Mathf.Clamp(playerCount, 2, 4);
            _engine = new AeroplaneChessEngine(new GameConfig
            {
                PlayerCount = _selectedPlayerCount,
                HumanColor = PlayerColor.Red,
                AllAI = false
            });

            _logEntries.Clear();
            _victoryModal.SetActive(false);
            AddLog($"新对局开始（{_selectedPlayerCount}人局：你执红方，其余为AI）");

            // Highlight active mode button
            int[] counts = { 2, 3, 4 };
            for (int i = 0; i < 3; i++)
            {
                _modeButtonImages[i].color = counts[i] == _selectedPlayerCount
                    ? new Color(0.23f, 0.51f, 0.96f, 1f)
                    : new Color(0.22f, 0.27f, 0.36f, 1f);
            }

            SyncAllPlanePositionsImmediate();
            ClearAllSelections();
            RefreshHud();
            KickNextTurnIfAI();
        }

        /// <summary>
        /// Advances a few simulated AI turns so a screenshot shows an active mid-game board.
        /// </summary>
        public void FastForwardDemoTurns(int rolls, int seed = 2026)
        {
            StopAllCoroutines();
            _isAnimating = false;
            var rng = new SystemRandomProvider(seed);
            _engine = new AeroplaneChessEngine(new GameConfig
            {
                PlayerCount = 4,
                HumanColor = PlayerColor.Red,
                AllAI = false
            }, rng);

            _logEntries.Clear();
            AddLog("新对局开始（4人局：你执红方，其余为AI）");

            for (int i = 0; i < rolls && !_engine.IsGameOver; i++)
            {
                var roll = _engine.RollDice();
                if (roll.ForfeitedThreeSixes || roll.NoLegalMoves)
                {
                    AddLog(roll.Message);
                    continue;
                }
                var best = AeroplaneChessAI.ChooseBestMove(_engine, roll.LegalMoves);
                var move = _engine.ApplyMove(best.PlaneId);
                AddLog(move.Message);
                if (_engine.LastDiceRoll > 0)
                    _diceImage.sprite = ProceduralSprites.DiceFaces[_engine.LastDiceRoll];
            }

            // Ensure it's human's turn for a clean playable state
            while (!_engine.IsGameOver && !_engine.CurrentPlayer.IsHuman)
            {
                var roll = _engine.RollDice();
                if (roll.ForfeitedThreeSixes || roll.NoLegalMoves)
                {
                    AddLog(roll.Message);
                    continue;
                }
                var best = AeroplaneChessAI.ChooseBestMove(_engine, roll.LegalMoves);
                var move = _engine.ApplyMove(best.PlaneId);
                AddLog(move.Message);
                _diceImage.sprite = ProceduralSprites.DiceFaces[_engine.LastDiceRoll];
            }

            SyncAllPlanePositionsImmediate();
            ClearAllSelections();
            RefreshHud();
        }

        private void OnHumanRollClicked()
        {
            if (_engine == null || _engine.IsGameOver || _isAnimating) return;
            if (!_engine.CurrentPlayer.IsHuman || _engine.Phase != TurnPhase.WaitingForRoll) return;
            StartCoroutine(ExecuteRollRoutine(isHuman: true));
        }

        private void OnHumanPlaneClicked(int planeId)
        {
            if (_engine == null || _engine.IsGameOver || _isAnimating) return;
            if (!_engine.CurrentPlayer.IsHuman || _engine.Phase != TurnPhase.WaitingForMoveSelection) return;
            ClearAllSelections();
            StartCoroutine(ExecuteMoveRoutine(planeId));
        }

        private void KickNextTurnIfAI()
        {
            if (_engine == null || _engine.IsGameOver || _isAnimating) return;
            if (!_engine.CurrentPlayer.IsHuman && _engine.Phase == TurnPhase.WaitingForRoll)
            {
                StartCoroutine(ExecuteAITurnRoutine());
            }
        }

        private IEnumerator ExecuteAITurnRoutine()
        {
            _isAnimating = true;
            RefreshHud();
            yield return new WaitForSeconds(0.45f);
            yield return ExecuteRollRoutine(isHuman: false);
        }

        private IEnumerator ExecuteRollRoutine(bool isHuman)
        {
            _isAnimating = true;
            _rollButton.interactable = false;

            // Tumble dice animation
            float elapsed = 0f;
            const float tumbleDuration = 0.34f;
            while (elapsed < tumbleDuration)
            {
                int fake = UnityEngine.Random.Range(1, 7);
                _diceImage.sprite = ProceduralSprites.DiceFaces[fake];
                _diceImage.rectTransform.localRotation = Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(-14f, 14f));
                elapsed += 0.055f;
                yield return new WaitForSeconds(0.055f);
            }
            _diceImage.rectTransform.localRotation = Quaternion.identity;

            var roll = _engine.RollDice();
            _diceImage.sprite = ProceduralSprites.DiceFaces[roll.DiceValue];

            if (roll.ForfeitedThreeSixes || roll.NoLegalMoves)
            {
                AddLog(roll.Message);
                _promptText.text = roll.Message;
                _isAnimating = false;
                RefreshHud();
                yield return new WaitForSeconds(0.55f);
                KickNextTurnIfAI();
                yield break;
            }

            if (isHuman)
            {
                _isAnimating = false;
                HighlightLegalMoves(roll.Player, roll.LegalMoves);
                _promptText.text = roll.DiceValue == 6
                    ? "掷出 6！请点击高亮飞机起飞或前进（获额外回合）"
                    : $"掷出 {roll.DiceValue}，请点击高亮飞机移动";
                RefreshHud(keepPrompt: true);
            }
            else
            {
                _promptText.text = $"{roll.Player.ToChineseName()} 掷出 {roll.DiceValue}，正在决策...";
                yield return new WaitForSeconds(0.32f);
                var best = AeroplaneChessAI.ChooseBestMove(_engine, roll.LegalMoves);
                yield return ExecuteMoveRoutine(best.PlaneId);
            }
        }

        private IEnumerator ExecuteMoveRoutine(int planeId)
        {
            _isAnimating = true;
            var moverColor = _engine.CurrentPlayerColor;
            var move = _engine.ApplyMove(planeId);

            // Convert grid waypoints to board screen positions
            var points = new List<Vector2>(move.Waypoints.Count);
            for (int i = 0; i < move.Waypoints.Count; i++)
            {
                points.Add(GridToBoardPos(move.Waypoints[i]));
            }

            var view = _planeViews[(int)moverColor, planeId];
            float finalHeading = BoardGeometry.GetHeadingDegrees(moverColor, move.FinalStep);
            yield return view.AnimateAlongPath(points, finalHeading, 0.085f);

            // Snap all planes (handles captures returning to hangar + tile fan-out stacking)
            SyncAllPlanePositionsImmediate();
            AddLog(move.Message);

            _isAnimating = false;
            RefreshHud();

            if (move.WonGame)
            {
                ShowVictoryModal();
                yield break;
            }

            yield return new WaitForSeconds(0.28f);
            KickNextTurnIfAI();
        }

        private void HighlightLegalMoves(PlayerColor color, List<MoveOption> moves)
        {
            ClearAllSelections();
            for (int i = 0; i < moves.Count; i++)
            {
                _planeViews[(int)color, moves[i].PlaneId].SetSelectable(true);
            }
        }

        private void ClearAllSelections()
        {
            for (int c = 0; c < 4; c++)
            {
                for (int p = 0; p < 4; p++)
                {
                    if (_planeViews[c, p] != null)
                        _planeViews[c, p].SetSelectable(false);
                }
            }
        }

        private void SyncAllPlanePositionsImmediate()
        {
            // Group planes occupying the exact same board coordinate so stacked planes fan out cleanly
            var groups = new Dictionary<BoardCoord, List<(int c, int p, int step)>>();

            for (int c = 0; c < 4; c++)
            {
                var player = _engine.GetPlayer((PlayerColor)c);
                for (int p = 0; p < 4; p++)
                {
                    var view = _planeViews[c, p];
                    view.gameObject.SetActive(player.IsActive);
                    if (!player.IsActive) continue;

                    var plane = player.Planes[p];
                    var coord = BoardGeometry.GetCoordForPlane((PlayerColor)c, p, plane.Step);
                    if (!groups.TryGetValue(coord, out var list))
                    {
                        list = new List<(int, int, int)>();
                        groups[coord] = list;
                    }
                    list.Add((c, p, plane.Step));
                }
            }

            foreach (var kv in groups)
            {
                Vector2 basePos = GridToBoardPos(kv.Key);
                var list = kv.Value;
                int count = list.Count;
                for (int i = 0; i < count; i++)
                {
                    var (c, p, step) = list[i];
                    Vector2 offset = GetStackOffset(i, count);
                    float scale = count > 1 ? 0.84f : 1.0f;
                    if (step == BoardGeometry.FinishStep) scale = 0.78f;
                    float heading = BoardGeometry.GetHeadingDegrees((PlayerColor)c, step);
                    _planeViews[c, p].SetPositionImmediate(basePos + offset, heading, scale);
                }
            }
        }

        private static Vector2 GetStackOffset(int index, int count)
        {
            if (count <= 1) return Vector2.zero;
            if (count == 2) return index == 0 ? new Vector2(-10f, 6f) : new Vector2(10f, -6f);
            float angle = (index / (float)count) * Mathf.PI * 2f + Mathf.PI * 0.25f;
            return new Vector2(Mathf.Cos(angle) * 12f, Mathf.Sin(angle) * 12f);
        }

        private void RefreshHud(bool keepPrompt = false)
        {
            if (_engine == null) return;

            var cur = _engine.CurrentPlayer;
            _turnColorBar.color = PlayerColors[(int)cur.Color];
            string role = cur.IsHuman ? "你" : "AI";
            _turnHeaderText.text = _engine.IsGameOver
                ? $"对局结束 · {_engine.Winner.Value.ToChineseName()}获胜"
                : $"当前回合：{cur.Color.ToChineseName()}（{role}）";

            bool canHumanRoll = !_engine.IsGameOver && !_isAnimating && cur.IsHuman && _engine.Phase == TurnPhase.WaitingForRoll;
            _rollButton.interactable = canHumanRoll;
            _rollButtonText.text = canHumanRoll ? "掷骰子" : (cur.IsHuman ? "请选择飞机" : "AI 回合");

            if (!keepPrompt)
            {
                if (_engine.IsGameOver)
                    _promptText.text = $"{_engine.Winner.Value.ToChineseName()} 全部飞机抵达终点！";
                else if (canHumanRoll)
                    _promptText.text = Application.isMobilePlatform
                        ? "点击“掷骰子”开始"
                        : "点击“掷骰子”或按空格键掷骰";
                else if (!cur.IsHuman)
                    _promptText.text = $"{cur.Color.ToChineseName()} AI 行动中...";
            }

            // Update 4 player status cards
            for (int c = 0; c < 4; c++)
            {
                var p = _engine.GetPlayer((PlayerColor)c);
                bool isCurrent = !_engine.IsGameOver && p.IsActive && _engine.CurrentPlayerColor == p.Color;
                _cardBorders[c].color = isCurrent ? PlayerColors[c] : new Color(0.24f, 0.29f, 0.38f, 1f);

                if (!p.IsActive)
                {
                    _cardTitleTexts[c].text = $"{p.Color.ToChineseName()} (未参战)";
                    _cardTitleTexts[c].color = new Color(0.50f, 0.54f, 0.62f, 1f);
                    _cardCountTexts[c].text = "--";
                    for (int k = 0; k < 4; k++)
                        _cardProgressDots[c, k].color = new Color(0.22f, 0.25f, 0.32f, 1f);
                }
                else
                {
                    string tag = p.IsHuman ? "你" : "AI";
                    _cardTitleTexts[c].text = $"{p.Color.ToChineseName()} ({tag})";
                    _cardTitleTexts[c].color = Color.white;
                    _cardCountTexts[c].text = $"终点 {p.FinishedCount}/4";

                    for (int k = 0; k < 4; k++)
                    {
                        var st = p.Planes[k].State;
                        _cardProgressDots[c, k].color = st switch
                        {
                            PlaneState.Finished => PlayerColors[c],
                            PlaneState.InHomeColumn => Color.Lerp(PlayerColors[c], Color.white, 0.35f),
                            PlaneState.OnTrack or PlaneState.OnLaunchPad => new Color(0.95f, 0.90f, 0.55f, 1f),
                            _ => new Color(0.30f, 0.35f, 0.44f, 1f)
                        };
                    }
                }
            }
        }

        private void AddLog(string line)
        {
            _logEntries.Add($"• {line}");
            if (_logEntries.Count > 10)
                _logEntries.RemoveAt(0);
            _logText.text = string.Join("\n", _logEntries);
        }

        private void ShowVictoryModal()
        {
            var winner = _engine.Winner.Value;
            _victoryTitleText.text = $"{winner.ToChineseName()} 获胜！";
            var rankings = _engine.GetRankings();
            var lines = new List<string>();
            for (int i = 0; i < rankings.Count; i++)
            {
                var p = rankings[i];
                string tag = p.IsHuman ? "玩家" : "AI";
                lines.Add($"第 {i + 1} 名：{p.Color.ToChineseName()}（{tag}）  已抵达 {p.FinishedCount}/4 架");
            }
            _victoryRankingsText.text = string.Join("\n", lines);
            _victoryModal.SetActive(true);
        }

        private static Vector2 GridToBoardPos(BoardCoord coord)
        {
            float x = (coord.X - 7f) * CellSize;
            float y = (coord.Y - 7f) * CellSize;
            return new Vector2(x, y);
        }

        private static GameObject CreatePanel(Transform parent, string name, Color color, Sprite sprite)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(Image));
            obj.transform.SetParent(parent, false);
            var img = obj.GetComponent<Image>();
            img.color = color;
            img.sprite = sprite;
            if (sprite == ProceduralSprites.RoundedTile)
            {
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1.6f;
            }
            return obj;
        }

        private static Text CreateText(Transform parent, string name, string text, Font font, int fontSize, Color color, TextAnchor align)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(Text));
            obj.transform.SetParent(parent, false);
            var t = obj.GetComponent<Text>();
            t.text = text;
            t.font = font;
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            return t;
        }

        private static (Button, Image, Text) CreateButton(Transform parent, string name, string label, Font font, int fontSize, Color bgColor, Color textColor)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            obj.transform.SetParent(parent, false);
            var img = obj.GetComponent<Image>();
            img.sprite = ProceduralSprites.RoundedTile;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1.8f;
            img.color = bgColor;

            var btn = obj.GetComponent<Button>();
            var colors = btn.colors;
            colors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
            colors.pressedColor = new Color(0.86f, 0.86f, 0.86f, 1f);
            colors.disabledColor = new Color(0.45f, 0.48f, 0.54f, 0.85f);
            btn.colors = colors;

            var txt = CreateText(obj.transform, "Text", label, font, fontSize, textColor, TextAnchor.MiddleCenter);
            StretchFull(txt.rectTransform);
            return (btn, img, txt);
        }

        private static void StretchFull(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void PlaceTop(RectTransform rect, float x, float y, float w, float h)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(w, h);
        }
    }
}
