using System.Collections.Generic;
using NUnit.Framework;
using RingRace.Core;
using UnityEngine;

namespace AeroplaneChess.Tests
{
    public sealed class RingRaceTests
    {
        [Test]
        public void ClosedLoopContinuity_AtZeroAndOne_MatchesPositionTangentNormal()
        {
            var spline = new VineRingSpline();
            SplineFrame f0 = spline.EvaluateFrame(0f);
            SplineFrame f1 = spline.EvaluateFrame(1f);
            SplineFrame fNeg = spline.EvaluateFrame(-1e-5f);
            SplineFrame fPos = spline.EvaluateFrame(1e-5f);

            Assert.Less(Vector3.Distance(f0.Position, f1.Position), 1e-3f, "Position must match at t=0 and t=1");
            Assert.Greater(Vector3.Dot(f0.Tangent, f1.Tangent), 0.9999f, "Tangent must match at t=0 and t=1");
            Assert.Greater(Vector3.Dot(f0.Normal, f1.Normal), 0.9999f, "Normal must match at t=0 and t=1");
            Assert.Greater(Vector3.Dot(f0.Right, f1.Right), 0.9999f, "Right must match at t=0 and t=1");

            Assert.Less(Vector3.Distance(fNeg.Position, fPos.Position), 0.2f, "Position should be smooth across seam");
            Assert.Greater(Vector3.Dot(fNeg.Tangent, fPos.Tangent), 0.999f, "Tangent should be smooth across seam");
        }

        [Test]
        public void OutwardGravity_AlwaysPointsRadiallyAwayFromRingCenter_AroundFull360()
        {
            var spline = new VineRingSpline();
            const int checks = 180;
            for (int i = 0; i < checks; i++)
            {
                float t = (float)i / checks;
                SplineFrame f = spline.EvaluateFrame(t);
                Vector3 expectedOutward = new Vector3(f.Position.x, f.Position.y, 0f).normalized;
                Vector3 computed = VineRingSpline.GetOutwardGravityDirection(f.Position);

                Assert.Greater(Vector3.Dot(computed, expectedOutward), 0.999f,
                    $"Gravity must point radially outward at t={t:F3}");
                Assert.Greater(Vector3.Dot(f.GravityDir, expectedOutward), 0.999f,
                    $"Frame GravityDir must match outward radial vector at t={t:F3}");
                Assert.Less(Mathf.Abs(computed.z), 1e-5f,
                    "Outward ring gravity must lie strictly in XY plane");
            }
        }

        [Test]
        public void TrackSurfaceNormal_AlwaysFacesInwardTowardRingCenter_AroundFull360()
        {
            var spline = new VineRingSpline();
            const int checks = 180;
            for (int i = 0; i < checks; i++)
            {
                float t = (float)i / checks;
                SplineFrame f = spline.EvaluateFrame(t);
                Vector3 inward = -f.GravityDir;
                float dot = Vector3.Dot(f.Normal, inward);

                Assert.Greater(dot, 0.85f,
                    $"Track surface normal must strongly face inward toward ring center at t={t:F3}, got dot={dot:F3}");
                Assert.Less(Mathf.Abs(Vector3.Dot(f.Normal, f.Tangent)), 1e-4f, "Normal must be orthogonal to Tangent");
                Assert.Less(Mathf.Abs(Vector3.Dot(f.Right, f.Tangent)), 1e-4f, "Right must be orthogonal to Tangent");
                Assert.Less(Mathf.Abs(Vector3.Dot(f.Right, f.Normal)), 1e-4f, "Right must be orthogonal to Normal");
            }
        }

        [Test]
        public void VineTrackGeometry_HasSignificantLateralWindingAndRadialUndulation()
        {
            var spline = new VineRingSpline();
            float minZ = float.MaxValue, maxZ = float.MinValue;
            float minR = float.MaxValue, maxR = float.MinValue;

            for (int i = 0; i < spline.SampleCount; i++)
            {
                Vector3 p = spline.GetSample(i).Position;
                float r = Mathf.Sqrt(p.x * p.x + p.y * p.y);
                if (p.z < minZ) minZ = p.z;
                if (p.z > maxZ) maxZ = p.z;
                if (r < minR) minR = r;
                if (r > maxR) maxR = r;
            }

            Assert.Greater(maxZ - minZ, 50f, "Vine track should wind dramatically in Z");
            Assert.Greater(maxR - minR, 20f, "Vine track should have gentle radial hills/dips");
        }

        [Test]
        public void FindClosestSample_IsAccurateWithAndWithoutHint_IncludingSeamWrap()
        {
            var spline = new VineRingSpline();
            float[] testTs = { 0.0f, 0.004f, 0.237f, 0.512f, 0.789f, 0.996f };

            foreach (float t in testTs)
            {
                SplineFrame f = spline.EvaluateFrame(t);
                Vector3 queryPos = f.Position + f.Right * 3.2f + f.Normal * 1.1f;

                ClosestSampleResult fullRes = spline.FindClosestSample(queryPos, -1);
                int hint = Mathf.FloorToInt(t * spline.SampleCount) % spline.SampleCount;
                ClosestSampleResult hintRes = spline.FindClosestSample(queryPos, hint);

                float deltaFull = Mathf.Abs(Mathf.DeltaAngle(t * 360f, fullRes.T * 360f)) / 360f;
                float deltaHint = Mathf.Abs(Mathf.DeltaAngle(t * 360f, hintRes.T * 360f)) / 360f;

                Assert.Less(deltaFull, 0.004f, $"Full scan T inaccurate for t={t}");
                Assert.Less(deltaHint, 0.004f, $"Hint scan T inaccurate for t={t}");
                Assert.AreEqual(3.2f, hintRes.LateralOffset, 0.35f, $"Lateral offset mismatch for t={t}");
                Assert.AreEqual(1.1f, hintRes.VerticalOffset, 0.35f, $"Vertical offset mismatch for t={t}");
            }
        }

        [Test]
        public void RaceTracker_CountsValidLaps_PreventsReverseCheating_AndRanksCorrectly()
        {
            var tracker = new RaceTracker(totalLaps: 3);
            var player = tracker.RegisterRacer(0, "Player", true, 0.01f);
            var ai = tracker.RegisterRacer(1, "AI", false, 0.02f);

            // Reverse across start/finish line must NOT increment lap
            tracker.AdvanceTime(2f);
            tracker.UpdateRacerPosition(0, 0.98f);
            tracker.UpdateRacerPosition(0, 0.02f);
            Assert.AreEqual(0, player.CompletedLaps, "Reversing across start line must not grant a lap");

            // Complete 3 valid forward laps for player
            for (int lap = 0; lap < 3; lap++)
            {
                tracker.AdvanceTime(4f);
                tracker.UpdateRacerPosition(0, 0.30f);
                tracker.AdvanceTime(4f);
                tracker.UpdateRacerPosition(0, 0.58f);
                tracker.AdvanceTime(4f);
                tracker.UpdateRacerPosition(0, 0.86f);
                tracker.AdvanceTime(3f);
                tracker.UpdateRacerPosition(0, 0.04f);
            }

            Assert.AreEqual(3, player.CompletedLaps);
            Assert.IsTrue(player.IsFinished);
            Assert.AreEqual(1, player.Rank);
            Assert.Less(player.BestLapTime, 20f);
            Assert.AreEqual(2, ai.Rank);
        }
    
        // ---------------- AI Autopilot (AI 自动托管跑图) ----------------

        private static AutopilotObservation BaseObservation(float lateral, float lateralVel = 0f, float speed = 50f, float nitro = 100f)
        {
            return new AutopilotObservation
            {
                CurrentT = 0.10f,
                LateralOffset = lateral,
                LateralVelocity = lateralVel,
                ForwardSpeed = speed,
                Nitro = nitro,
                TrackWidth = VineRingSpline.DefaultTrackWidth,
                TrackLength = 1000f,
                RaceFinished = false,
                Pads = null,
                Rivals = null,
            };
        }

        [Test]
        public void Autopilot_SteersRight_WhenTargetLaneIsToTheRight()
        {
            var spline = new VineRingSpline();
            var ap = new AutopilotController();
            // Car is left of centerline; center target lane is to its right.
            var cmd = ap.Compute(spline, BaseObservation(lateral: -4.5f));
            Assert.Greater(cmd.Steer, 0.2f, "Autopilot should steer right (positive) when target is to the right");
            Assert.LessOrEqual(cmd.Steer, 1f);
        }

        [Test]
        public void Autopilot_SteersLeft_WhenTargetLaneIsToTheLeft()
        {
            var spline = new VineRingSpline();
            var ap = new AutopilotController();
            var cmd = ap.Compute(spline, BaseObservation(lateral: 4.5f));
            Assert.Less(cmd.Steer, -0.2f, "Autopilot should steer left (negative) when target is to the left");
            Assert.GreaterOrEqual(cmd.Steer, -1f);
        }

        [Test]
        public void Autopilot_AimsForUpcomingBoostPadLane()
        {
            var spline = new VineRingSpline();
            var ap = new AutopilotController();
            var obs = BaseObservation(lateral: 0f);
            obs.Pads = new List<AutopilotPad> { new AutopilotPad(0.12f, 3.0f), new AutopilotPad(0.60f, -3.0f) };
            var cmd = ap.Compute(spline, obs);
            Assert.AreEqual(3.0f, cmd.TargetLane, 0.01f, "Should target the nearest boost pad ahead");
            Assert.Greater(cmd.Steer, 0.2f, "Pad on the right => steer right");
        }

        [Test]
        public void Autopilot_AppliesForwardThrottle()
        {
            var spline = new VineRingSpline();
            var ap = new AutopilotController();
            var cmd = ap.Compute(spline, BaseObservation(lateral: 0f, speed: 5f));
            Assert.Greater(cmd.Throttle, 0.5f, "Autopilot should accelerate forward");

            var cruise = BaseObservation(lateral: 0f, speed: 50f);
            cruise.RaceFinished = true;
            var cruiseCmd = ap.Compute(spline, cruise);
            Assert.Greater(cruiseCmd.Throttle, 0.3f, "After finishing, autopilot keeps cruising");
        }

        [Test]
        public void Autopilot_BoostsOnClearStraight_ButNotWithoutNitro()
        {
            var spline = new VineRingSpline();
            var ap = new AutopilotController();

            // Find a straight-ish point on the vine ring.
            float straightT = -1f;
            for (int i = 0; i < 200; i++)
            {
                float t = i / 200f;
                if (AutopilotController.EstimateCurvatureDegrees(spline, t, 0.055f) < AutopilotController.SharpTurnDegrees)
                {
                    straightT = t;
                    break;
                }
            }
            Assert.GreaterOrEqual(straightT, 0f, "Track should contain at least one relatively straight section");

            var obs = BaseObservation(lateral: 0f, speed: 50f, nitro: 100f);
            obs.CurrentT = straightT;
            var cmd = ap.Compute(spline, obs);
            Assert.IsTrue(cmd.Boost, "Autopilot should boost with full nitro on a clear straight");

            obs.Nitro = 10f;
            var lowNitro = ap.Compute(spline, obs);
            Assert.IsFalse(lowNitro.Boost, "Autopilot should not boost when nitro is low");
        }

        [Test]
        public void Autopilot_OvertakesRivalAheadInSameLane()
        {
            var spline = new VineRingSpline();
            var ap = new AutopilotController();
            var obs = BaseObservation(lateral: 0f);
            obs.Rivals = new List<AutopilotRival> { new AutopilotRival(obs.CurrentT + 0.010f, 0f, 40f) };
            var cmd = ap.Compute(spline, obs);
            Assert.IsTrue(cmd.Overtaking, "Rival directly ahead should trigger overtaking");
            Assert.Greater(Mathf.Abs(cmd.TargetLane), 2.0f, "Overtake lane should move away from rival lane");
            float halfLimit = VineRingSpline.DefaultTrackWidth * 0.5f - 1.5f;
            Assert.LessOrEqual(Mathf.Abs(cmd.TargetLane), halfLimit + 0.001f, "Overtake lane must stay on track");
        }

        [Test]
        public void Autopilot_ToggleOffAndOn_WorksCleanly_AndDefaultsToOn()
        {
            var ap = new AutopilotController();
            Assert.IsTrue(ap.Enabled, "AI autopilot should be ON by default");

            Assert.IsFalse(ap.Toggle());
            Assert.IsFalse(ap.Enabled);

            Assert.IsTrue(ap.Toggle());
            Assert.IsTrue(ap.Enabled);

            ap.SetEnabled(false);
            Assert.IsFalse(ap.Enabled);
            ap.SetEnabled(true);
            Assert.IsTrue(ap.Enabled);

            // Commands remain valid after toggling back on.
            var cmd = ap.Compute(new VineRingSpline(), BaseObservation(lateral: -3f));
            Assert.Greater(cmd.Throttle, 0.5f);
            Assert.Greater(cmd.Steer, 0f);
        }

        [Test]
        public void Autopilot_SimulatedPlayerCar_CompletesThreeLapsAroundVineRing()
        {
            // Lightweight kinematic replica of AntiGravityRacer longitudinal/lateral dynamics.
            var spline = new VineRingSpline();
            var ap = new AutopilotController();
            var tracker = new RaceTracker(totalLaps: 3);
            var me = tracker.RegisterRacer(0, "Player", true, 0.006f);

            float[] padT = { 0.055f, 0.145f, 0.245f, 0.345f, 0.445f, 0.545f, 0.645f, 0.745f, 0.845f, 0.935f };
            float[] padLat = { 0f, -2.5f, 2.5f, 0f, -2.2f, 2.2f, 0f, -2.4f, 2.4f, 0f };
            var pads = new List<AutopilotPad>();
            for (int i = 0; i < padT.Length; i++) pads.Add(new AutopilotPad(padT[i], padLat[i]));

            float t = 0.006f, lat = -2.2f, latVel = 0f, speed = 0f, nitro = 100f, padTimer = 0f;
            float[] rivalT = { 0.015f, 0.022f, 0.029f };
            float[] rivalLat = { 2.3f, -2.5f, 2.1f };
            float[] rivalSpeed = { 62f * 0.95f, 62f * 0.92f, 62f * 0.90f };
            var rivals = new List<AutopilotRival>();

            const float dt = 1f / 60f;
            float halfLimit = spline.TrackWidth * 0.5f - 1.15f;
            int boostFrames = 0, padHits = 0;
            float simTime = 0f;
            for (int step = 0; step < 60 * 240 && !me.IsFinished; step++)
            {
                simTime += dt;
                rivals.Clear();
                for (int i = 0; i < 3; i++)
                {
                    rivalT[i] = VineRingSpline.Repeat01(rivalT[i] + rivalSpeed[i] / spline.TotalLength * dt);
                    rivals.Add(new AutopilotRival(rivalT[i], rivalLat[i], rivalSpeed[i]));
                }

                var obs = new AutopilotObservation
                {
                    CurrentT = t, LateralOffset = lat, LateralVelocity = latVel, ForwardSpeed = speed, Nitro = nitro,
                    TrackWidth = spline.TrackWidth, TrackLength = spline.TotalLength, RaceFinished = me.IsFinished,
                    Pads = pads, Rivals = rivals,
                };
                var cmd = ap.Compute(spline, obs, dt);

                padTimer = Mathf.Max(0f, padTimer - dt);
                bool nitroActive = cmd.Boost && nitro > 2f;
                nitro = nitroActive ? Mathf.Max(0f, nitro - 28f * dt) : Mathf.Min(100f, nitro + 9.5f * dt);
                if (nitroActive) boostFrames++;
                bool boosting = nitroActive || padTimer > 0f;
                float maxSpd = boosting ? 90f : 62f;
                if (cmd.Throttle > 0.01f) speed += (40f + (boosting ? 36f : 0f)) * cmd.Throttle * dt;
                speed = Mathf.Clamp(speed, -18f, maxSpd);

                float sf = Mathf.Clamp01(Mathf.Abs(speed) / 14f);
                if (Mathf.Abs(cmd.Steer) > 0.01f) latVel += cmd.Steer * 48f * (0.35f + 0.65f * sf) * dt;
                else latVel = Mathf.MoveTowards(latVel, 0f, 34f * dt);
                latVel = Mathf.Clamp(latVel, -20f, 20f);
                lat += latVel * dt;
                if (lat > halfLimit) { lat = halfLimit; latVel = -Mathf.Abs(latVel) * 0.42f; }
                if (lat < -halfLimit) { lat = -halfLimit; latVel = Mathf.Abs(latVel) * 0.42f; }

                t = VineRingSpline.Repeat01(t + speed / spline.TotalLength * dt);
                for (int i = 0; i < padT.Length; i++)
                {
                    float tDiff = Mathf.Abs(Mathf.DeltaAngle(t * 360f, padT[i] * 360f)) / 360f;
                    if (tDiff < 0.0085f && Mathf.Abs(lat - padLat[i]) < 2.8f && padTimer <= 0f)
                    {
                        padTimer = 1.65f; padHits++;
                        nitro = Mathf.Min(100f, nitro + 25f);
                    }
                }

                tracker.AdvanceTime(dt);
                tracker.UpdateRacerPosition(0, t);
            }

            Assert.IsTrue(me.IsFinished, $"Autopilot should finish 3 laps (completed {me.CompletedLaps}, sim {simTime:F1}s)");
            Assert.AreEqual(3, me.CompletedLaps);
            Assert.Greater(boostFrames, 0, "Autopilot should use nitro boost during the race");
            Assert.Greater(padHits, 5, "Autopilot should hit a good share of boost pads");
            Debug.Log($"[AutopilotSim] finished in {simTime:F1}s, pad hits {padHits}, boost frames {boostFrames}");
        }

        [Test]
        public void TrackGraph_RollerCoasterLoops_AreSmooth360AndNonSelfIntersecting()
        {
            var spline = new VineRingSpline();
            var graph = new TrackGraph(spline);
            Assert.GreaterOrEqual(graph.Loops.Count, 2, "Must have at least 2 roller-coaster vertical loops");

            foreach (var lp in graph.Loops)
            {
                SplineFrame mainEntry = spline.EvaluateFrame(lp.TEntry);
                SplineFrame f0 = lp.EvaluateLoopFrame(0f);
                SplineFrame fTop = lp.EvaluateLoopFrame(0.5f);
                SplineFrame f1 = lp.EvaluateLoopFrame(1f);

                // Flush C1 entry on main road
                Vector3 expectedEntry = mainEntry.Position + mainEntry.Right * lp.EntryLat;
                Assert.Less(Vector3.Distance(f0.Position, expectedEntry), 0.05f, $"Loop {lp.Id} entry must be flush with main road");
                Assert.Greater(Vector3.Dot(f0.Tangent, mainEntry.Tangent), 0.99f, $"Loop {lp.Id} entry tangent must match main road");

                // Upside-down at top of 360-deg loop (u=0.5)
                Assert.Less(Vector3.Dot(fTop.Normal, mainEntry.Normal), -0.95f, $"Loop {lp.Id} top must be inverted 180 deg");
                Assert.Greater(Vector3.Distance(fTop.Position, f0.Position), lp.Radius * 1.8f, $"Loop {lp.Id} must rise to ~2R height");

                // Helix separation guarantees zero self-intersection between entry & exit
                float separation = Mathf.Abs(lp.ExitLat - lp.EntryLat);
                Assert.Greater(separation, lp.Width + 1.5f, $"Loop {lp.Id} helix separation ({separation:F1}m) must exceed width ({lp.Width:F1}m)");
                Assert.Greater(Vector3.Dot(f1.Tangent, mainEntry.Tangent), 0.99f, $"Loop {lp.Id} exit tangent must match forward road");
            }
        }

        [Test]
        public void TrackGraph_BranchingShortcuts_AreStrictlyShorterAndConvergeToSingleFinish()
        {
            var spline = new VineRingSpline();
            var graph = new TrackGraph(spline);
            Assert.GreaterOrEqual(graph.Forks.Count, 2, "Must have at least 2 branching shortcut forks");

            foreach (var fk in graph.Forks)
            {
                Assert.Less(fk.ShortcutArcLength, fk.MainArcLength - 3.0f,
                    $"Shortcut {fk.Id} ({fk.ShortcutArcLength:F1}m) must be strictly shorter than Main ({fk.MainArcLength:F1}m)");
                Assert.Greater(fk.TStart, 0.02f, "Fork must split after Start/Finish");
                Assert.Less(fk.TEnd, 0.95f, "Fork must converge back to single main track before Finish line at t=0/1");

                SplineFrame f0 = fk.EvaluateFrame(0f);
                SplineFrame f1 = fk.EvaluateFrame(1f);
                SplineFrame m0 = spline.EvaluateFrame(fk.TStart);
                SplineFrame m1 = spline.EvaluateFrame(fk.TEnd);
                Assert.Less(Vector3.Distance(f0.Position, m0.Position), 4.0f, $"Fork {fk.Id} start must connect to main road");
                Assert.Less(Vector3.Distance(f1.Position, m1.Position), 4.0f, $"Fork {fk.Id} merge must reconnect to main road");
            }
        }

        [Test]
        public void TrackGraph_JumpRamps_HaveFlushEntryAndValidLaunchAngles()
        {
            var spline = new VineRingSpline();
            var graph = new TrackGraph(spline);
            Assert.GreaterOrEqual(graph.JumpRamps.Count, 3, "Must have at least 3 jump ramps");

            foreach (var rp in graph.JumpRamps)
            {
                Assert.AreEqual(0f, rp.EvaluateHeight(0f), 1e-5f, $"Ramp {rp.Id} entry height must be 0");
                Assert.AreEqual(rp.Height, rp.EvaluateHeight(1f), 1e-4f, $"Ramp {rp.Id} lip height must match");
                Assert.Greater(rp.LaunchAngleDegrees, 11f, $"Ramp {rp.Id} launch angle too shallow");
                Assert.Less(rp.LaunchAngleDegrees, 24f, $"Ramp {rp.Id} launch angle too steep");
            }
        }

        [Test]
        public void MobileDrivingInputState_CombinesTouchAndKeyboard_AndConsumesOneShotReset()
        {
            var input = new MobileDrivingInputState();
            Assert.IsFalse(input.HasManualDrivingInput);

            // Multi-touch: steer left + gas + nitro simultaneously
            input.AnalogSteer = -0.8f;
            input.ThrottleHeld = true;
            input.BoostHeld = true;
            Assert.IsTrue(input.HasManualDrivingInput);

            input.CombineWithKeyboard(0f, 0f, false, false, out float throttle, out float steer, out bool boost, out bool reset);
            Assert.AreEqual(1f, throttle, 1e-4f);
            Assert.AreEqual(-0.8f, steer, 1e-4f);
            Assert.IsTrue(boost);
            Assert.IsFalse(reset);

            // Keyboard + touch clamp cleanly to [-1, 1]
            input.CombineWithKeyboard(1f, -0.6f, false, false, out throttle, out steer, out boost, out reset);
            Assert.AreEqual(1f, throttle, 1e-4f);
            Assert.AreEqual(-1f, steer, 1e-4f);

            // One-shot reset is consumed on first read
            input.RequestReset();
            Assert.IsTrue(input.HasResetPending);
            input.CombineWithKeyboard(0f, 0f, false, false, out _, out _, out _, out reset);
            Assert.IsTrue(reset);
            Assert.IsFalse(input.HasResetPending);
            input.CombineWithKeyboard(0f, 0f, false, false, out _, out _, out _, out reset);
            Assert.IsFalse(reset);

            // Brake + Gas cancel out to neutral throttle; Clear resets all state
            input.BrakeHeld = true;
            Assert.AreEqual(0f, input.ComputeTouchThrottle(), 1e-4f);
            input.Clear();
            Assert.IsFalse(input.HasManualDrivingInput);
            Assert.AreEqual(0f, input.ComputeTouchSteer(), 1e-4f);
            Assert.AreEqual(0f, input.ComputeTouchThrottle(), 1e-4f);
        }

        [Test]
        public void SteeringPad_LeftHalfSteersLeft_EvenWhenPivotIsBottomLeft()
        {
            // Bottom-left pivot: local X is 0 on the left edge and width on the right edge.
            const float width = 420f;
            float left = SteeringPadMath.Normalize(width * 0.18f, width * 0.5f, width * 0.5f);
            float right = SteeringPadMath.Normalize(width * 0.82f, width * 0.5f, width * 0.5f);
            float center = SteeringPadMath.Normalize(width * 0.5f, width * 0.5f, width * 0.5f);

            Assert.Less(left, -0.5f, "Pressing the left half must steer left");
            Assert.Greater(right, 0.5f, "Pressing the right half must steer right");
            Assert.AreEqual(0f, center, 1e-4f);
        }

        [Test]
        public void SteerPid_TurnsTowardError_AndIntegralCorrectsAHeldBias()
        {
            var pid = new SteerPid(0.42f, 0.20f, 0.05f);
            float first = pid.Step(1.0f, 0f, 0.02f);
            Assert.Greater(first, 0.2f);

            float later = first;
            for (int i = 0; i < 40; i++)
            {
                later = pid.Step(1.0f, 0f, 0.02f);
            }
            Assert.Greater(later, first, "Integral term should keep correcting a held lane error");
            Assert.LessOrEqual(later, 1f);

            float damped = pid.Step(1.0f, 4.0f, 0.02f);
            Assert.Less(damped, later, "Yaw-rate damping should reduce steer while the car is already turning");
        }
    }
}
