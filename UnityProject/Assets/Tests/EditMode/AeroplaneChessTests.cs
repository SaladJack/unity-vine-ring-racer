using System.Collections.Generic;
using AeroplaneChess.Core;
using NUnit.Framework;

namespace AeroplaneChess.Tests
{
    internal sealed class QueueRandomProvider : IRandomProvider
    {
        private readonly Queue<int> _rolls;

        public QueueRandomProvider(params int[] rolls)
        {
            _rolls = new Queue<int>(rolls);
        }

        public int NextDice()
        {
            if (_rolls.Count == 0) return 1;
            return _rolls.Dequeue();
        }
    }

    public sealed class AeroplaneChessTests
    {
        [Test]
        public void BoardGeometry_Has52UniqueOuterTilesAndConsistentColors()
        {
            Assert.AreEqual(52, BoardGeometry.OuterTiles.Length);
            var seen = new HashSet<BoardCoord>();
            for (int i = 0; i < 52; i++)
            {
                Assert.IsTrue(seen.Add(BoardGeometry.OuterTiles[i]), $"Duplicate outer tile coordinate at index {i}");
            }

            // Every player's shortcut start (step 18), shortcut end (step 30), and home entry (step 50) must match their own color.
            for (int c = 0; c < 4; c++)
            {
                var color = (PlayerColor)c;
                Assert.AreEqual(color, BoardGeometry.GetOuterTileColor(BoardGeometry.GetOuterIndex(color, 18)), $"{color} shortcut start color");
                Assert.AreEqual(color, BoardGeometry.GetOuterTileColor(BoardGeometry.GetOuterIndex(color, 30)), $"{color} shortcut end color");
                Assert.AreEqual(color, BoardGeometry.GetOuterTileColor(BoardGeometry.GetOuterIndex(color, 50)), $"{color} home entry color");
            }
        }

        [Test]
        public void Takeoff_RequiresSix_NoTakeoffOnOneToFive()
        {
            var rng = new QueueRandomProvider(1, 2, 3, 4, 5, 6);
            var engine = new AeroplaneChessEngine(new GameConfig { PlayerCount = 4 }, rng);

            for (int i = 1; i <= 5; i++)
            {
                var r = engine.RollDice();
                Assert.AreEqual(i, r.DiceValue);
                Assert.IsTrue(r.NoLegalMoves, $"Roll {i} from empty board should have no legal moves");
                Assert.AreEqual(0, r.LegalMoves.Count);
            }

            // 6th roll (Yellow's second turn) is a 6 -> all 4 hangar planes can take off
            var r6 = engine.RollDice();
            Assert.AreEqual(6, r6.DiceValue);
            Assert.IsFalse(r6.NoLegalMoves);
            Assert.AreEqual(4, r6.LegalMoves.Count);
            Assert.IsTrue(r6.LegalMoves[0].IsTakeoff);

            var move = engine.ApplyMove(0);
            Assert.IsTrue(move.IsTakeoff);
            Assert.AreEqual(0, move.FinalStep);
            Assert.AreEqual(PlaneState.OnLaunchPad, engine.GetPlane(r6.Player, 0).State);
        }

        [Test]
        public void BonusRollOnSix_AndThreeConsecutiveSixesForfeitsTurn()
        {
            var rng = new QueueRandomProvider(6, 6, 6, 3);
            var engine = new AeroplaneChessEngine(new GameConfig { PlayerCount = 2 }, rng);

            // 1st six: Red takes off plane 0, keeps turn
            var r1 = engine.RollDice();
            Assert.AreEqual(PlayerColor.Red, r1.Player);
            Assert.AreEqual(1, r1.ConsecutiveSixes);
            var m1 = engine.ApplyMove(0);
            Assert.IsTrue(m1.GrantedBonusRoll);
            Assert.AreEqual(PlayerColor.Red, engine.CurrentPlayerColor);

            // 2nd six: Red takes off plane 1, keeps turn
            var r2 = engine.RollDice();
            Assert.AreEqual(PlayerColor.Red, r2.Player);
            Assert.AreEqual(2, r2.ConsecutiveSixes);
            var m2 = engine.ApplyMove(1);
            Assert.IsTrue(m2.GrantedBonusRoll);
            Assert.AreEqual(PlayerColor.Red, engine.CurrentPlayerColor);

            // 3rd six: forfeited! Turn passes to Blue without moving any plane
            var r3 = engine.RollDice();
            Assert.AreEqual(PlayerColor.Red, r3.Player);
            Assert.IsTrue(r3.ForfeitedThreeSixes);
            Assert.AreEqual(0, r3.LegalMoves.Count);
            Assert.AreEqual(PlayerColor.Blue, engine.CurrentPlayerColor);
            Assert.AreEqual(TurnPhase.WaitingForRoll, engine.Phase);
        }

        [Test]
        public void SameColorJump_AdvancesExtraFourTiles()
        {
            // Red step 2 is own color -> jumping +4 lands on step 6.
            var rng = new QueueRandomProvider(2);
            var engine = new AeroplaneChessEngine(new GameConfig { PlayerCount = 2 }, rng);
            engine.SetPlaneStepForTest(PlayerColor.Red, 0, 0); // OnLaunchPad

            var r = engine.RollDice();
            Assert.AreEqual(2, r.DiceValue);
            var move = engine.ApplyMove(0);

            Assert.IsTrue(move.TriggeredSameColorJump);
            Assert.IsFalse(move.TriggeredShortcut);
            Assert.AreEqual(6, move.FinalStep);
            Assert.AreEqual(6, engine.GetPlane(PlayerColor.Red, 0).Step);
        }

        [Test]
        public void ShortcutJump_JumpsTwelveAndKicksOpponentInCrossedHomeColumnAndDestination()
        {
            var rng = new QueueRandomProvider(3);
            var engine = new AeroplaneChessEngine(new GameConfig { PlayerCount = 2 }, rng);

            // Place Red plane 0 at step 15 -> roll 3 -> lands on step 18 (Red shortcut start: outer 13)
            // Shortcut jumps to step 30 (outer 25) and crosses Blue's Home Column at step 53!
            engine.SetPlaneStepForTest(PlayerColor.Red, 0, 15);
            // Place Blue plane 0 on Blue's crossed home column tile (step 53)
            engine.SetPlaneStepForTest(PlayerColor.Blue, 0, BoardGeometry.CrossedHomeColumnStep);
            // Place Blue plane 1 on Red's shortcut destination (outer index 25 -> Blue step 4)
            // Verify: Blue start is 22; step 4 -> (22 + 3) % 52 = 25!
            engine.SetPlaneStepForTest(PlayerColor.Blue, 1, 4);

            engine.RollDice();
            var move = engine.ApplyMove(0);

            Assert.IsTrue(move.TriggeredShortcut);
            Assert.AreEqual(30, move.FinalStep);
            Assert.AreEqual(2, move.Captures.Count);
            Assert.AreEqual(PlaneState.InHangar, engine.GetPlane(PlayerColor.Blue, 0).State);
            Assert.AreEqual(PlaneState.InHangar, engine.GetPlane(PlayerColor.Blue, 1).State);
        }

        [Test]
        public void PreShortcutSameColorJump_ChainsIntoShortcut()
        {
            // Red at step 11, rolls 3 -> lands on step 14 (Red) -> +4 to 18 (Shortcut Start) -> +12 to 30!
            var rng = new QueueRandomProvider(3);
            var engine = new AeroplaneChessEngine(new GameConfig { PlayerCount = 2 }, rng);
            engine.SetPlaneStepForTest(PlayerColor.Red, 0, 11);

            engine.RollDice();
            var move = engine.ApplyMove(0);

            Assert.IsTrue(move.TriggeredSameColorJump);
            Assert.IsTrue(move.TriggeredShortcut);
            Assert.AreEqual(30, move.FinalStep);
        }

        [Test]
        public void Capture_LandingOnOpponentOuterTileSendsOpponentBackToHangar()
        {
            var rng = new QueueRandomProvider(3);
            var engine = new AeroplaneChessEngine(new GameConfig { PlayerCount = 2 }, rng);

            // Red at step 1 (outer 48), rolls 3 -> step 4 (outer 51, which is Blue color so no jump).
            // Blue step 30 is outer (22 + 29) % 52 = 51!
            engine.SetPlaneStepForTest(PlayerColor.Red, 0, 1);
            engine.SetPlaneStepForTest(PlayerColor.Blue, 2, 30);

            engine.RollDice();
            var move = engine.ApplyMove(0);

            Assert.AreEqual(4, move.FinalStep);
            Assert.AreEqual(1, move.Captures.Count);
            Assert.AreEqual(PlayerColor.Blue, move.Captures[0].Color);
            Assert.AreEqual(2, move.Captures[0].PlaneId);
            Assert.AreEqual(PlaneState.InHangar, engine.GetPlane(PlayerColor.Blue, 2).State);
            Assert.AreEqual(-1, engine.GetPlane(PlayerColor.Blue, 2).Step);
        }

        [Test]
        public void HomeColumn_ExactFinishAndOvershootBounceBack()
        {
            var rng = new QueueRandomProvider(5, 3);
            var engine = new AeroplaneChessEngine(new GameConfig { PlayerCount = 2 }, rng);

            // Red plane 0 at step 54 (2 steps from Finish 56). Roll 5 -> 59 -> bounce back 3 to step 53.
            engine.SetPlaneStepForTest(PlayerColor.Red, 0, 54);
            engine.RollDice();
            var bounceMove = engine.ApplyMove(0);

            Assert.IsTrue(bounceMove.TriggeredBounceBack);
            Assert.IsFalse(bounceMove.ReachedFinish);
            Assert.AreEqual(53, bounceMove.FinalStep);
            Assert.AreEqual(PlaneState.InHomeColumn, engine.GetPlane(PlayerColor.Red, 0).State);

            // Switch back to Red, roll 3 from step 53 -> exact 56 Finish!
            engine.SetCurrentPlayerForTest(PlayerColor.Red);
            engine.RollDice();
            var finishMove = engine.ApplyMove(0);

            Assert.IsFalse(finishMove.TriggeredBounceBack);
            Assert.IsTrue(finishMove.ReachedFinish);
            Assert.AreEqual(56, finishMove.FinalStep);
            Assert.AreEqual(PlaneState.Finished, engine.GetPlane(PlayerColor.Red, 0).State);
        }

        [Test]
        public void WinCondition_FourthPlaneFinishingEndsGame()
        {
            var rng = new QueueRandomProvider(2);
            var engine = new AeroplaneChessEngine(new GameConfig { PlayerCount = 2 }, rng);

            engine.SetPlaneStepForTest(PlayerColor.Red, 0, 56);
            engine.SetPlaneStepForTest(PlayerColor.Red, 1, 56);
            engine.SetPlaneStepForTest(PlayerColor.Red, 2, 56);
            engine.SetPlaneStepForTest(PlayerColor.Red, 3, 54);

            engine.RollDice();
            var move = engine.ApplyMove(3);

            Assert.IsTrue(move.WonGame);
            Assert.IsTrue(engine.IsGameOver);
            Assert.AreEqual(PlayerColor.Red, engine.Winner);
            Assert.AreEqual(TurnPhase.GameOver, engine.Phase);
        }

        [Test]
        public void FullAIvsAISimulation_TwentySeededFourPlayerGamesFinishCleanly()
        {
            for (int seed = 1001; seed <= 1020; seed++)
            {
                var rng = new SystemRandomProvider(seed);
                var engine = new AeroplaneChessEngine(new GameConfig
                {
                    PlayerCount = 4,
                    AllAI = true
                }, rng);

                int guard = 0;
                const int maxTurns = 5000;
                while (!engine.IsGameOver && guard < maxTurns)
                {
                    guard++;
                    var roll = engine.RollDice();
                    if (roll.ForfeitedThreeSixes || roll.NoLegalMoves)
                        continue;

                    var choice = AeroplaneChessAI.ChooseBestMove(engine, roll.LegalMoves);
                    Assert.IsNotNull(choice, $"AI returned null choice on seed {seed}, turn {guard}");
                    engine.ApplyMove(choice.PlaneId);
                }

                Assert.IsTrue(engine.IsGameOver, $"Seed {seed} did not finish within {maxTurns} turns.");
                Assert.IsNotNull(engine.Winner, $"Seed {seed} finished without a winner.");
                Assert.AreEqual(4, engine.GetPlayer(engine.Winner.Value).FinishedCount);
            }
        }
    }
}
