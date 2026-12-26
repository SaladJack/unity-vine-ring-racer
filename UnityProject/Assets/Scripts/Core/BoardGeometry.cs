using System;

namespace AeroplaneChess.Core
{
    /// <summary>
    /// Classic 15x15 cross-shaped Aeroplane Chess (飞行棋) board geometry.
    /// Coordinates use x in [0..14] (left to right) and y in [0..14] (bottom to top), center at (7, 7).
    /// </summary>
    public static class BoardGeometry
    {
        public const int GridSize = 15;
        public const int OuterTrackLength = 52;
        public const int HomeEntryStep = 50;
        public const int ShortcutStartStep = 18;
        public const int ShortcutEndStep = 30;
        public const int PreShortcutJumpStep = 14;
        public const int CrossedHomeColumnStep = 53;
        public const int FinishStep = 56;

        // 52 outer track tiles going clockwise around the 15x15 cross.
        public static readonly BoardCoord[] OuterTiles = new BoardCoord[OuterTrackLength]
        {
            // Quadrant 0 (indices 0..12): Top arm
            new BoardCoord(4, 11),  // 0  - Green shortcut start
            new BoardCoord(4, 12),  // 1
            new BoardCoord(4, 13),  // 2
            new BoardCoord(4, 14),  // 3
            new BoardCoord(5, 14),  // 4
            new BoardCoord(6, 14),  // 5
            new BoardCoord(7, 14),  // 6  - Yellow home entry
            new BoardCoord(8, 14),  // 7
            new BoardCoord(9, 14),  // 8
            new BoardCoord(10, 14), // 9  - Yellow step 1
            new BoardCoord(10, 13), // 10
            new BoardCoord(10, 12), // 11
            new BoardCoord(10, 11), // 12 - Green shortcut end

            // Quadrant 1 (indices 13..25): Right arm
            new BoardCoord(11, 10), // 13 - Red shortcut start
            new BoardCoord(12, 10), // 14
            new BoardCoord(13, 10), // 15
            new BoardCoord(14, 10), // 16
            new BoardCoord(14, 9),  // 17
            new BoardCoord(14, 8),  // 18
            new BoardCoord(14, 7),  // 19 - Blue home entry
            new BoardCoord(14, 6),  // 20
            new BoardCoord(14, 5),  // 21
            new BoardCoord(14, 4),  // 22 - Blue step 1
            new BoardCoord(13, 4),  // 23
            new BoardCoord(12, 4),  // 24
            new BoardCoord(11, 4),  // 25 - Red shortcut end

            // Quadrant 2 (indices 26..38): Bottom arm
            new BoardCoord(10, 3),  // 26 - Yellow shortcut start
            new BoardCoord(10, 2),  // 27
            new BoardCoord(10, 1),  // 28
            new BoardCoord(10, 0),  // 29
            new BoardCoord(9, 0),   // 30
            new BoardCoord(8, 0),   // 31
            new BoardCoord(7, 0),   // 32 - Green home entry
            new BoardCoord(6, 0),   // 33
            new BoardCoord(5, 0),   // 34
            new BoardCoord(4, 0),   // 35 - Green step 1
            new BoardCoord(4, 1),   // 36
            new BoardCoord(4, 2),   // 37
            new BoardCoord(4, 3),   // 38 - Yellow shortcut end

            // Quadrant 3 (indices 39..51): Left arm
            new BoardCoord(3, 4),   // 39 - Blue shortcut start
            new BoardCoord(2, 4),   // 40
            new BoardCoord(1, 4),   // 41
            new BoardCoord(0, 4),   // 42
            new BoardCoord(0, 5),   // 43
            new BoardCoord(0, 6),   // 44
            new BoardCoord(0, 7),   // 45 - Red home entry
            new BoardCoord(0, 8),   // 46
            new BoardCoord(0, 9),   // 47
            new BoardCoord(0, 10),  // 48 - Red step 1
            new BoardCoord(1, 10),  // 49
            new BoardCoord(2, 10),  // 50
            new BoardCoord(3, 10),  // 51 - Blue shortcut end
        };

        // Start outer track index (step 1) for each player color.
        public static readonly int[] StartOuterIndex = new int[4]
        {
            48, // Red
            9,  // Yellow
            22, // Blue
            35  // Green
        };

        // Launch pads sit immediately outside each corner hangar, adjacent to step 1.
        public static readonly BoardCoord[] LaunchPads = new BoardCoord[4]
        {
            new BoardCoord(0, 11),  // Red (above 0,10)
            new BoardCoord(11, 14), // Yellow (right of 10,14)
            new BoardCoord(14, 3),  // Blue (below 14,4)
            new BoardCoord(3, 0)    // Green (left of 4,0)
        };

        // 4 Hangar slot coordinates per player inside the 4 corner bases.
        public static readonly BoardCoord[,] HangarSlots = new BoardCoord[4, 4]
        {
            // Red (Top-Left corner: x in [0..3], y in [11.5..14])
            { new BoardCoord(0.8f, 13.7f), new BoardCoord(2.5f, 13.7f), new BoardCoord(0.8f, 12.2f), new BoardCoord(2.5f, 12.2f) },
            // Yellow (Top-Right corner: x in [11..14], y in [11..13.5])
            { new BoardCoord(11.6f, 13.1f), new BoardCoord(13.3f, 13.1f), new BoardCoord(11.6f, 11.6f), new BoardCoord(13.3f, 11.6f) },
            // Blue (Bottom-Right corner: x in [11..14], y in [0..2.5])
            { new BoardCoord(11.5f, 1.8f), new BoardCoord(13.2f, 1.8f), new BoardCoord(11.5f, 0.3f), new BoardCoord(13.2f, 0.3f) },
            // Green (Bottom-Left corner: x in [0..3], y in [0.5..3])
            { new BoardCoord(0.7f, 2.4f), new BoardCoord(2.4f, 2.4f), new BoardCoord(0.7f, 0.9f), new BoardCoord(2.4f, 0.9f) }
        };

        // 5 Home Column tiles (steps 51..55) + Finish position (step 56) per color.
        public static readonly BoardCoord[,] HomeColumns = new BoardCoord[4, 6]
        {
            // Red: Left -> Center
            { new BoardCoord(1, 7), new BoardCoord(2, 7), new BoardCoord(3, 7), new BoardCoord(4, 7), new BoardCoord(5, 7), new BoardCoord(6.2f, 7) },
            // Yellow: Top -> Center
            { new BoardCoord(7, 13), new BoardCoord(7, 12), new BoardCoord(7, 11), new BoardCoord(7, 10), new BoardCoord(7, 9), new BoardCoord(7, 7.8f) },
            // Blue: Right -> Center
            { new BoardCoord(13, 7), new BoardCoord(12, 7), new BoardCoord(11, 7), new BoardCoord(10, 7), new BoardCoord(9, 7), new BoardCoord(7.8f, 7) },
            // Green: Bottom -> Center
            { new BoardCoord(7, 1), new BoardCoord(7, 2), new BoardCoord(7, 3), new BoardCoord(7, 4), new BoardCoord(7, 5), new BoardCoord(7, 6.2f) }
        };

        public static PlayerColor GetOuterTileColor(int outerIndex)
        {
            int normalized = ((outerIndex % OuterTrackLength) + OuterTrackLength) % OuterTrackLength;
            return (PlayerColor)((normalized + 3) % 4);
        }

        public static int GetOuterIndex(PlayerColor color, int step)
        {
            if (step < 1 || step > HomeEntryStep)
                throw new ArgumentOutOfRangeException(nameof(step), "Outer track step must be in [1..50].");
            return (StartOuterIndex[(int)color] + (step - 1)) % OuterTrackLength;
        }

        public static PlayerColor GetShortcutCrossedOpponentColor(PlayerColor color)
        {
            return (PlayerColor)(((int)color + 2) % 4);
        }

        public static BoardCoord GetShortcutCrossedCoord(PlayerColor color)
        {
            PlayerColor opponent = GetShortcutCrossedOpponentColor(color);
            return HomeColumns[(int)opponent, CrossedHomeColumnStep - 51];
        }

        public static BoardCoord GetCoordForPlane(PlayerColor color, int planeId, int step)
        {
            if (step < 0)
                return HangarSlots[(int)color, planeId];
            if (step == 0)
                return LaunchPads[(int)color];
            if (step <= HomeEntryStep)
                return OuterTiles[GetOuterIndex(color, step)];
            if (step <= FinishStep)
                return HomeColumns[(int)color, step - 51];
            return HomeColumns[(int)color, 5];
        }

        /// <summary>
        /// Returns travel heading angle in degrees (0 = Up, -90 = Right, 180 = Down, 90 = Left)
        /// suitable for rotating an upward-pointing airplane sprite.
        /// </summary>
        public static float GetHeadingDegrees(PlayerColor color, int step)
        {
            BoardCoord from;
            BoardCoord to;

            if (step < 0)
            {
                from = LaunchPads[(int)color];
                to = OuterTiles[StartOuterIndex[(int)color]];
            }
            else if (step == 0)
            {
                from = LaunchPads[(int)color];
                to = OuterTiles[StartOuterIndex[(int)color]];
            }
            else if (step < HomeEntryStep)
            {
                from = OuterTiles[GetOuterIndex(color, step)];
                to = OuterTiles[GetOuterIndex(color, step + 1)];
            }
            else if (step < FinishStep)
            {
                from = GetCoordForPlane(color, 0, step);
                to = GetCoordForPlane(color, 0, step + 1);
            }
            else
            {
                from = GetCoordForPlane(color, 0, FinishStep - 1);
                to = GetCoordForPlane(color, 0, FinishStep);
            }

            float dx = to.X - from.X;
            float dy = to.Y - from.Y;
            if (Math.Abs(dx) < 0.001f && Math.Abs(dy) < 0.001f) return 0f;
            double rad = Math.Atan2(dy, dx);
            float degFromRight = (float)(rad * 180.0 / Math.PI);
            return degFromRight - 90f; // sprite points UP (+Y) at 0 deg
        }
    }
}
