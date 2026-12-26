using System;
using System.Collections.Generic;

namespace AeroplaneChess.Core
{
    public enum PlayerColor
    {
        Red = 0,
        Yellow = 1,
        Blue = 2,
        Green = 3
    }

    public enum PlaneState
    {
        InHangar,
        OnLaunchPad,
        OnTrack,
        InHomeColumn,
        Finished
    }

    public enum TurnPhase
    {
        WaitingForRoll,
        WaitingForMoveSelection,
        GameOver
    }

    public readonly struct BoardCoord : IEquatable<BoardCoord>
    {
        public readonly float X;
        public readonly float Y;

        public BoardCoord(float x, float y)
        {
            X = x;
            Y = y;
        }

        public bool Equals(BoardCoord other) => Math.Abs(X - other.X) < 0.001f && Math.Abs(Y - other.Y) < 0.001f;
        public override bool Equals(object obj) => obj is BoardCoord other && Equals(other);
        public override int GetHashCode() => HashCode.Combine((int)Math.Round(X * 100), (int)Math.Round(Y * 100));
        public override string ToString() => $"({X:0.##}, {Y:0.##})";
    }

    public sealed class PlaneData
    {
        public PlayerColor Color { get; }
        public int PlaneId { get; } // 0..3
        public int Step { get; internal set; } // -1 Hangar, 0 LaunchPad, 1..50 Outer, 51..55 Home, 56 Finished
        public PlaneState State { get; internal set; }

        public PlaneData(PlayerColor color, int planeId)
        {
            Color = color;
            PlaneId = planeId;
            Step = -1;
            State = PlaneState.InHangar;
        }

        public void ResetToHangar()
        {
            Step = -1;
            State = PlaneState.InHangar;
        }
    }

    public sealed class PlayerData
    {
        public PlayerColor Color { get; }
        public bool IsHuman { get; }
        public bool IsActive { get; }
        public PlaneData[] Planes { get; }

        public PlayerData(PlayerColor color, bool isHuman, bool isActive)
        {
            Color = color;
            IsHuman = isHuman;
            IsActive = isActive;
            Planes = new PlaneData[4];
            for (int i = 0; i < 4; i++)
            {
                Planes[i] = new PlaneData(color, i);
            }
        }

        public int FinishedCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Planes.Length; i++)
                {
                    if (Planes[i].State == PlaneState.Finished) count++;
                }
                return count;
            }
        }

        public int TotalProgress
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Planes.Length; i++)
                {
                    if (Planes[i].Step >= 0) sum += Planes[i].Step + 1;
                }
                return sum;
            }
        }
    }

    public sealed class CapturedPlaneInfo
    {
        public PlayerColor Color { get; set; }
        public int PlaneId { get; set; }
        public bool WasInHomeColumn { get; set; }
    }

    public sealed class MoveOption
    {
        public int PlaneId { get; set; }
        public int FromStep { get; set; }
        public int InitialTargetStep { get; set; }
        public int FinalStep { get; set; }
        public bool IsTakeoff { get; set; }
        public bool TriggersSameColorJump { get; set; }
        public bool TriggersShortcut { get; set; }
        public bool TriggersBounceBack { get; set; }
        public bool ReachesFinish { get; set; }
        public List<CapturedPlaneInfo> ExpectedCaptures { get; } = new List<CapturedPlaneInfo>();
    }

    public sealed class RollResult
    {
        public PlayerColor Player { get; set; }
        public int DiceValue { get; set; }
        public int ConsecutiveSixes { get; set; }
        public bool ForfeitedThreeSixes { get; set; }
        public bool NoLegalMoves { get; set; }
        public List<MoveOption> LegalMoves { get; } = new List<MoveOption>();
        public string Message { get; set; }
    }

    public sealed class MoveResult
    {
        public PlayerColor Player { get; set; }
        public int PlaneId { get; set; }
        public int DiceValue { get; set; }
        public int FromStep { get; set; }
        public int FinalStep { get; set; }
        public bool IsTakeoff { get; set; }
        public bool TriggeredSameColorJump { get; set; }
        public bool TriggeredShortcut { get; set; }
        public bool TriggeredBounceBack { get; set; }
        public bool ReachedFinish { get; set; }
        public bool GrantedBonusRoll { get; set; }
        public bool WonGame { get; set; }
        public List<CapturedPlaneInfo> Captures { get; } = new List<CapturedPlaneInfo>();
        public List<BoardCoord> Waypoints { get; } = new List<BoardCoord>();
        public string Message { get; set; }
    }

    public interface IRandomProvider
    {
        int NextDice();
    }

    public sealed class SystemRandomProvider : IRandomProvider
    {
        private readonly Random _random;
        public SystemRandomProvider() => _random = new Random();
        public SystemRandomProvider(int seed) => _random = new Random(seed);
        public int NextDice() => _random.Next(1, 7);
    }

    public sealed class GameConfig
    {
        public int PlayerCount { get; set; } = 4; // 2, 3, or 4
        public PlayerColor HumanColor { get; set; } = PlayerColor.Red;
        public bool AllAI { get; set; } = false;
    }

    public static class PlayerColorExtensions
    {
        public static string ToChineseName(this PlayerColor color)
        {
            return color switch
            {
                PlayerColor.Red => "红方",
                PlayerColor.Yellow => "黄方",
                PlayerColor.Blue => "蓝方",
                PlayerColor.Green => "绿方",
                _ => color.ToString()
            };
        }
    }
}
