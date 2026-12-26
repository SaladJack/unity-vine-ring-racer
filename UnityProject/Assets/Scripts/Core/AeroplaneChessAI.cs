using System.Collections.Generic;

namespace AeroplaneChess.Core
{
    public static class AeroplaneChessAI
    {
        public static MoveOption ChooseBestMove(AeroplaneChessEngine engine, IReadOnlyList<MoveOption> legalMoves)
        {
            if (legalMoves == null || legalMoves.Count == 0)
                return null;
            if (legalMoves.Count == 1)
                return legalMoves[0];

            var color = engine.CurrentPlayerColor;
            MoveOption best = legalMoves[0];
            float bestScore = float.NegativeInfinity;

            for (int i = 0; i < legalMoves.Count; i++)
            {
                var opt = legalMoves[i];
                float score = ScoreMove(engine, color, opt);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = opt;
                }
            }

            return best;
        }

        private static float ScoreMove(AeroplaneChessEngine engine, PlayerColor color, MoveOption opt)
        {
            float score = 0f;

            // 1. Reaching finish is highest priority
            if (opt.ReachesFinish)
                score += 1000f;

            // 2. Capturing opponent planes is hugely valuable
            if (opt.ExpectedCaptures.Count > 0)
                score += 420f * opt.ExpectedCaptures.Count;

            // 3. Shortcut jump (+12 tiles!)
            if (opt.TriggersShortcut)
                score += 360f;

            // 4. Same-color jump (+4 tiles)
            if (opt.TriggersSameColorJump)
                score += 170f;

            // 5. Taking off from hangar on a 6
            if (opt.IsTakeoff)
            {
                int activeOut = CountActiveTrackPlanes(engine, color);
                score += activeOut == 0 ? 320f : (activeOut == 1 ? 230f : 150f);
            }

            // 6. Entering safe home column
            if (opt.FromStep <= BoardGeometry.HomeEntryStep && opt.FinalStep > BoardGeometry.HomeEntryStep)
                score += 240f;

            // 7. Leaving launch pad onto main track
            if (opt.FromStep == 0 && opt.FinalStep > 0)
                score += 85f;

            // 8. Slight penalty for bouncing back from finish
            if (opt.TriggersBounceBack)
                score -= 65f;

            // 9. Danger avoidance: check if current or destination outer tile is threatened within 1..6 steps
            if (opt.FromStep >= 1 && opt.FromStep <= BoardGeometry.HomeEntryStep)
            {
                if (IsThreatened(engine, color, BoardGeometry.GetOuterIndex(color, opt.FromStep)))
                    score += 75f; // escaping danger
            }
            if (opt.FinalStep >= 1 && opt.FinalStep <= BoardGeometry.HomeEntryStep)
            {
                if (IsThreatened(engine, color, BoardGeometry.GetOuterIndex(color, opt.FinalStep)))
                    score -= 60f; // walking into danger
            }

            // 10. Prefer advancing planes further along the board
            score += opt.FinalStep * 1.6f;

            return score;
        }

        private static int CountActiveTrackPlanes(AeroplaneChessEngine engine, PlayerColor color)
        {
            var player = engine.GetPlayer(color);
            int count = 0;
            for (int i = 0; i < 4; i++)
            {
                var s = player.Planes[i].State;
                if (s == PlaneState.OnLaunchPad || s == PlaneState.OnTrack || s == PlaneState.InHomeColumn)
                    count++;
            }
            return count;
        }

        private static bool IsThreatened(AeroplaneChessEngine engine, PlayerColor myColor, int myOuterIndex)
        {
            var active = engine.ActivePlayers;
            for (int p = 0; p < active.Count; p++)
            {
                var oppColor = active[p];
                if (oppColor == myColor) continue;
                var opp = engine.GetPlayer(oppColor);
                for (int i = 0; i < 4; i++)
                {
                    var plane = opp.Planes[i];
                    if (plane.State != PlaneState.OnTrack) continue;
                    int oppIdx = BoardGeometry.GetOuterIndex(oppColor, plane.Step);
                    int dist = (myOuterIndex - oppIdx + BoardGeometry.OuterTrackLength) % BoardGeometry.OuterTrackLength;
                    if (dist >= 1 && dist <= 6 && plane.Step + dist <= BoardGeometry.HomeEntryStep)
                        return true;
                }
            }
            return false;
        }
    }
}
