using System;
using System.Collections.Generic;

namespace AeroplaneChess.Core
{
    public sealed class AeroplaneChessEngine
    {
        private readonly IRandomProvider _rng;
        private readonly PlayerData[] _players = new PlayerData[4];
        private readonly List<PlayerColor> _turnOrder = new List<PlayerColor>();
        private int _currentTurnIndex;

        public GameConfig Config { get; }
        public TurnPhase Phase { get; private set; }
        public int LastDiceRoll { get; private set; }
        public int ConsecutiveSixes { get; private set; }
        public int TurnCount { get; private set; }
        public PlayerColor? Winner { get; private set; }
        public bool IsGameOver => Winner.HasValue;
        public PlayerColor CurrentPlayerColor => _turnOrder[_currentTurnIndex];
        public PlayerData CurrentPlayer => _players[(int)CurrentPlayerColor];
        public IReadOnlyList<PlayerColor> ActivePlayers => _turnOrder;

        public AeroplaneChessEngine(GameConfig config = null, IRandomProvider rng = null)
        {
            Config = config ?? new GameConfig();
            _rng = rng ?? new SystemRandomProvider();

            int count = Math.Clamp(Config.PlayerCount, 2, 4);
            var activeSet = GetActiveColors(count);

            for (int i = 0; i < 4; i++)
            {
                var color = (PlayerColor)i;
                bool active = activeSet.Contains(color);
                bool isHuman = active && !Config.AllAI && color == Config.HumanColor;
                _players[i] = new PlayerData(color, isHuman, active);
            }

            _turnOrder.AddRange(activeSet);
            _currentTurnIndex = 0;
            Phase = TurnPhase.WaitingForRoll;
            LastDiceRoll = 0;
            ConsecutiveSixes = 0;
            TurnCount = 0;
            Winner = null;
        }

        private static List<PlayerColor> GetActiveColors(int playerCount)
        {
            return playerCount switch
            {
                2 => new List<PlayerColor> { PlayerColor.Red, PlayerColor.Blue },
                3 => new List<PlayerColor> { PlayerColor.Red, PlayerColor.Yellow, PlayerColor.Blue },
                _ => new List<PlayerColor> { PlayerColor.Red, PlayerColor.Yellow, PlayerColor.Blue, PlayerColor.Green }
            };
        }

        public PlayerData GetPlayer(PlayerColor color) => _players[(int)color];

        public PlaneData GetPlane(PlayerColor color, int planeId) => _players[(int)color].Planes[planeId];

        /// <summary>
        /// Helper for tests to position a plane directly.
        /// </summary>
        public void SetPlaneStepForTest(PlayerColor color, int planeId, int step)
        {
            var plane = GetPlane(color, planeId);
            plane.Step = step;
            plane.State = StepToState(step);
        }

        public void SetCurrentPlayerForTest(PlayerColor color)
        {
            int idx = _turnOrder.IndexOf(color);
            if (idx < 0) throw new InvalidOperationException($"Player {color} is not active.");
            _currentTurnIndex = idx;
            Phase = TurnPhase.WaitingForRoll;
            ConsecutiveSixes = 0;
        }

        public RollResult RollDice()
        {
            if (IsGameOver)
                throw new InvalidOperationException("Game is already over.");
            if (Phase != TurnPhase.WaitingForRoll)
                throw new InvalidOperationException($"Cannot roll dice during phase {Phase}.");

            var color = CurrentPlayerColor;
            int dice = _rng.NextDice();
            LastDiceRoll = dice;
            TurnCount++;

            var result = new RollResult
            {
                Player = color,
                DiceValue = dice
            };

            if (dice == 6)
            {
                ConsecutiveSixes++;
                result.ConsecutiveSixes = ConsecutiveSixes;
                if (ConsecutiveSixes >= 3)
                {
                    result.ForfeitedThreeSixes = true;
                    result.Message = $"{color.ToChineseName()} 连续掷出三个 6，本回合取消！";
                    ConsecutiveSixes = 0;
                    AdvanceToNextPlayer();
                    Phase = TurnPhase.WaitingForRoll;
                    return result;
                }
            }
            else
            {
                ConsecutiveSixes = 0;
                result.ConsecutiveSixes = 0;
            }

            var moves = GetLegalMoves(color, dice);
            result.LegalMoves.AddRange(moves);

            if (moves.Count == 0)
            {
                result.NoLegalMoves = true;
                result.Message = $"{color.ToChineseName()} 掷出 {dice}，无棋可走";
                AdvanceToNextPlayer();
                Phase = TurnPhase.WaitingForRoll;
            }
            else
            {
                Phase = TurnPhase.WaitingForMoveSelection;
                result.Message = dice == 6
                    ? $"{color.ToChineseName()} 掷出 6（可起飞/连掷）"
                    : $"{color.ToChineseName()} 掷出 {dice}";
            }

            return result;
        }

        public List<MoveOption> GetLegalMoves(PlayerColor color, int dice)
        {
            var list = new List<MoveOption>();
            var player = _players[(int)color];

            for (int i = 0; i < 4; i++)
            {
                var plane = player.Planes[i];
                if (plane.State == PlaneState.Finished)
                    continue;

                if (plane.State == PlaneState.InHangar)
                {
                    if (dice == 6)
                    {
                        list.Add(new MoveOption
                        {
                            PlaneId = i,
                            FromStep = -1,
                            InitialTargetStep = 0,
                            FinalStep = 0,
                            IsTakeoff = true
                        });
                    }
                    continue;
                }

                list.Add(SimulateMoveOption(color, plane, dice));
            }

            return list;
        }

        private MoveOption SimulateMoveOption(PlayerColor color, PlaneData plane, int dice)
        {
            var opt = new MoveOption
            {
                PlaneId = plane.PlaneId,
                FromStep = plane.Step
            };

            int rawTarget = plane.Step + dice;
            int step;
            if (rawTarget <= BoardGeometry.FinishStep)
            {
                step = rawTarget;
            }
            else
            {
                step = BoardGeometry.FinishStep - (rawTarget - BoardGeometry.FinishStep);
                opt.TriggersBounceBack = true;
            }

            opt.InitialTargetStep = step;

            if (step >= 1 && step <= BoardGeometry.HomeEntryStep)
            {
                CollectOuterCaptures(color, BoardGeometry.GetOuterIndex(color, step), opt.ExpectedCaptures);

                if (step == BoardGeometry.ShortcutStartStep)
                {
                    opt.TriggersShortcut = true;
                    CollectShortcutHomeCaptures(color, opt.ExpectedCaptures);
                    step = BoardGeometry.ShortcutEndStep;
                    CollectOuterCaptures(color, BoardGeometry.GetOuterIndex(color, step), opt.ExpectedCaptures);
                }
                else if (step == BoardGeometry.PreShortcutJumpStep)
                {
                    opt.TriggersSameColorJump = true;
                    step = BoardGeometry.ShortcutStartStep;
                    CollectOuterCaptures(color, BoardGeometry.GetOuterIndex(color, step), opt.ExpectedCaptures);

                    opt.TriggersShortcut = true;
                    CollectShortcutHomeCaptures(color, opt.ExpectedCaptures);
                    step = BoardGeometry.ShortcutEndStep;
                    CollectOuterCaptures(color, BoardGeometry.GetOuterIndex(color, step), opt.ExpectedCaptures);
                }
                else if (step < BoardGeometry.HomeEntryStep &&
                         BoardGeometry.GetOuterTileColor(BoardGeometry.GetOuterIndex(color, step)) == color)
                {
                    opt.TriggersSameColorJump = true;
                    step += 4;
                    CollectOuterCaptures(color, BoardGeometry.GetOuterIndex(color, step), opt.ExpectedCaptures);
                }
            }

            opt.FinalStep = step;
            opt.ReachesFinish = (step == BoardGeometry.FinishStep);
            return opt;
        }

        public MoveResult ApplyMove(int planeId)
        {
            if (IsGameOver)
                throw new InvalidOperationException("Game is already over.");
            if (Phase != TurnPhase.WaitingForMoveSelection)
                throw new InvalidOperationException($"Cannot apply move during phase {Phase}.");
            if (planeId < 0 || planeId >= 4)
                throw new ArgumentOutOfRangeException(nameof(planeId));

            var color = CurrentPlayerColor;
            var plane = GetPlane(color, planeId);
            int dice = LastDiceRoll;

            if (plane.State == PlaneState.Finished)
                throw new InvalidOperationException("Plane has already finished.");
            if (plane.State == PlaneState.InHangar && dice != 6)
                throw new InvalidOperationException("Need a 6 to take off from Hangar.");

            var result = new MoveResult
            {
                Player = color,
                PlaneId = planeId,
                DiceValue = dice,
                FromStep = plane.Step
            };

            result.Waypoints.Add(BoardGeometry.GetCoordForPlane(color, planeId, plane.Step));

            if (plane.State == PlaneState.InHangar)
            {
                result.IsTakeoff = true;
                plane.Step = 0;
                plane.State = PlaneState.OnLaunchPad;
                result.FinalStep = 0;
                result.Waypoints.Add(BoardGeometry.GetCoordForPlane(color, planeId, 0));
            }
            else
            {
                int rawTarget = plane.Step + dice;
                int currentStep;
                if (rawTarget <= BoardGeometry.FinishStep)
                {
                    for (int s = plane.Step + 1; s <= rawTarget; s++)
                    {
                        result.Waypoints.Add(BoardGeometry.GetCoordForPlane(color, planeId, s));
                    }
                    currentStep = rawTarget;
                }
                else
                {
                    result.TriggeredBounceBack = true;
                    for (int s = plane.Step + 1; s <= BoardGeometry.FinishStep; s++)
                    {
                        result.Waypoints.Add(BoardGeometry.GetCoordForPlane(color, planeId, s));
                    }
                    int finalAfterBounce = BoardGeometry.FinishStep - (rawTarget - BoardGeometry.FinishStep);
                    for (int s = BoardGeometry.FinishStep - 1; s >= finalAfterBounce; s--)
                    {
                        result.Waypoints.Add(BoardGeometry.GetCoordForPlane(color, planeId, s));
                    }
                    currentStep = finalAfterBounce;
                }

                if (currentStep >= 1 && currentStep <= BoardGeometry.HomeEntryStep)
                {
                    ExecuteOuterCaptures(color, BoardGeometry.GetOuterIndex(color, currentStep), result.Captures);

                    if (currentStep == BoardGeometry.ShortcutStartStep)
                    {
                        result.TriggeredShortcut = true;
                        ExecuteShortcutHomeCaptures(color, result.Captures);
                        result.Waypoints.Add(BoardGeometry.GetShortcutCrossedCoord(color));
                        currentStep = BoardGeometry.ShortcutEndStep;
                        result.Waypoints.Add(BoardGeometry.GetCoordForPlane(color, planeId, currentStep));
                        ExecuteOuterCaptures(color, BoardGeometry.GetOuterIndex(color, currentStep), result.Captures);
                    }
                    else if (currentStep == BoardGeometry.PreShortcutJumpStep)
                    {
                        result.TriggeredSameColorJump = true;
                        currentStep = BoardGeometry.ShortcutStartStep;
                        result.Waypoints.Add(BoardGeometry.GetCoordForPlane(color, planeId, currentStep));
                        ExecuteOuterCaptures(color, BoardGeometry.GetOuterIndex(color, currentStep), result.Captures);

                        result.TriggeredShortcut = true;
                        ExecuteShortcutHomeCaptures(color, result.Captures);
                        result.Waypoints.Add(BoardGeometry.GetShortcutCrossedCoord(color));
                        currentStep = BoardGeometry.ShortcutEndStep;
                        result.Waypoints.Add(BoardGeometry.GetCoordForPlane(color, planeId, currentStep));
                        ExecuteOuterCaptures(color, BoardGeometry.GetOuterIndex(color, currentStep), result.Captures);
                    }
                    else if (currentStep < BoardGeometry.HomeEntryStep &&
                             BoardGeometry.GetOuterTileColor(BoardGeometry.GetOuterIndex(color, currentStep)) == color)
                    {
                        result.TriggeredSameColorJump = true;
                        currentStep += 4;
                        result.Waypoints.Add(BoardGeometry.GetCoordForPlane(color, planeId, currentStep));
                        ExecuteOuterCaptures(color, BoardGeometry.GetOuterIndex(color, currentStep), result.Captures);
                    }
                }

                plane.Step = currentStep;
                plane.State = StepToState(currentStep);
                result.FinalStep = currentStep;
                result.ReachedFinish = (currentStep == BoardGeometry.FinishStep);
            }

            if (GetPlayer(color).FinishedCount == 4)
            {
                Winner = color;
                result.WonGame = true;
                Phase = TurnPhase.GameOver;
            }
            else if (dice == 6)
            {
                result.GrantedBonusRoll = true;
                Phase = TurnPhase.WaitingForRoll;
            }
            else
            {
                ConsecutiveSixes = 0;
                AdvanceToNextPlayer();
                Phase = TurnPhase.WaitingForRoll;
            }

            result.Message = FormatMoveMessage(result);
            return result;
        }

        public List<PlayerData> GetRankings()
        {
            var list = new List<PlayerData>();
            foreach (var color in _turnOrder)
            {
                list.Add(_players[(int)color]);
            }
            list.Sort((a, b) =>
            {
                int cmp = b.FinishedCount.CompareTo(a.FinishedCount);
                if (cmp != 0) return cmp;
                return b.TotalProgress.CompareTo(a.TotalProgress);
            });
            return list;
        }

        private void AdvanceToNextPlayer()
        {
            _currentTurnIndex = (_currentTurnIndex + 1) % _turnOrder.Count;
        }

        private void CollectOuterCaptures(PlayerColor mover, int outerIndex, List<CapturedPlaneInfo> target)
        {
            foreach (var otherColor in _turnOrder)
            {
                if (otherColor == mover) continue;
                var other = _players[(int)otherColor];
                for (int i = 0; i < 4; i++)
                {
                    var p = other.Planes[i];
                    if (p.State == PlaneState.OnTrack && BoardGeometry.GetOuterIndex(otherColor, p.Step) == outerIndex)
                    {
                        AddUniqueCapture(target, otherColor, i, false);
                    }
                }
            }
        }

        private void CollectShortcutHomeCaptures(PlayerColor mover, List<CapturedPlaneInfo> target)
        {
            var opponentColor = BoardGeometry.GetShortcutCrossedOpponentColor(mover);
            var opponent = _players[(int)opponentColor];
            if (!opponent.IsActive) return;

            for (int i = 0; i < 4; i++)
            {
                var p = opponent.Planes[i];
                if (p.State == PlaneState.InHomeColumn && p.Step == BoardGeometry.CrossedHomeColumnStep)
                {
                    AddUniqueCapture(target, opponentColor, i, true);
                }
            }
        }

        private void ExecuteOuterCaptures(PlayerColor mover, int outerIndex, List<CapturedPlaneInfo> log)
        {
            foreach (var otherColor in _turnOrder)
            {
                if (otherColor == mover) continue;
                var other = _players[(int)otherColor];
                for (int i = 0; i < 4; i++)
                {
                    var p = other.Planes[i];
                    if (p.State == PlaneState.OnTrack && BoardGeometry.GetOuterIndex(otherColor, p.Step) == outerIndex)
                    {
                        p.ResetToHangar();
                        AddUniqueCapture(log, otherColor, i, false);
                    }
                }
            }
        }

        private void ExecuteShortcutHomeCaptures(PlayerColor mover, List<CapturedPlaneInfo> log)
        {
            var opponentColor = BoardGeometry.GetShortcutCrossedOpponentColor(mover);
            var opponent = _players[(int)opponentColor];
            if (!opponent.IsActive) return;

            for (int i = 0; i < 4; i++)
            {
                var p = opponent.Planes[i];
                if (p.State == PlaneState.InHomeColumn && p.Step == BoardGeometry.CrossedHomeColumnStep)
                {
                    p.ResetToHangar();
                    AddUniqueCapture(log, opponentColor, i, true);
                }
            }
        }

        private static void AddUniqueCapture(List<CapturedPlaneInfo> list, PlayerColor color, int planeId, bool inHome)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Color == color && list[i].PlaneId == planeId)
                    return;
            }
            list.Add(new CapturedPlaneInfo { Color = color, PlaneId = planeId, WasInHomeColumn = inHome });
        }

        private static PlaneState StepToState(int step)
        {
            if (step < 0) return PlaneState.InHangar;
            if (step == 0) return PlaneState.OnLaunchPad;
            if (step <= BoardGeometry.HomeEntryStep) return PlaneState.OnTrack;
            if (step < BoardGeometry.FinishStep) return PlaneState.InHomeColumn;
            return PlaneState.Finished;
        }

        private static string FormatMoveMessage(MoveResult r)
        {
            string name = r.Player.ToChineseName();
            string planeLabel = $"{r.PlaneId + 1}号机";

            if (r.IsTakeoff)
                return $"{name} 掷出 6，{planeLabel}起飞！";

            string msg = $"{name} {planeLabel}前进 {r.DiceValue} 格";
            if (r.TriggeredSameColorJump && r.TriggeredShortcut)
                msg += "，同色连跳并飞跃航道！";
            else if (r.TriggeredShortcut)
                msg += "，触发飞跃航道 (+12)！";
            else if (r.TriggeredSameColorJump)
                msg += "，触发同色跳跃 (+4)！";

            if (r.TriggeredBounceBack)
                msg += "，终点反弹！";
            if (r.ReachedFinish)
                msg += "，抵达终点！";

            if (r.Captures.Count > 0)
            {
                var c = r.Captures[0];
                msg += $" 撞回{c.Color.ToChineseName()}{c.PlaneId + 1}号机！";
            }

            if (r.WonGame)
                msg += $" 🏆 {name}获胜！";

            return msg;
        }
    }
}
