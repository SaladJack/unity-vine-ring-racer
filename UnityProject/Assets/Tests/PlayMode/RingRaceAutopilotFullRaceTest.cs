using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using CyberCity.Unity;
using NUnit.Framework;
using RingRace.Core;
using RingRace.Unity;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace AeroplaneChess.Tests.PlayMode
{
    /// <summary>
    /// UNI-13 regression: player AI autopilot full 3-lap race + real-time 60 FPS stability benchmark.
    /// </summary>
    public sealed class RingRaceAutopilotFullRaceTest
    {
        private const string OutDir = "/tmp/autopilot_fullrace";
        private const float MaxSimSeconds = 300f;

        private static string F(float v, string fmt = "F2") => v.ToString(fmt, CultureInfo.InvariantCulture);

        private static IEnumerator LoadRaceScene()
        {
            var loadOp = SceneManager.LoadSceneAsync("AntiGravityRingRace", LoadSceneMode.Single);
            Assert.IsNotNull(loadOp, "AntiGravityRingRace scene must be registered in Build Settings");
            while (!loadOp.isDone) yield return null;
            yield return null;
            yield return null;
        }

        private static string SegmentLabel(RingRaceController c, AntiGravityRacer r)
        {
            float t = r.CurrentT;
            string zone = r.CurrentZone.ToString() + (r.CurrentZoneId >= 0 ? "#" + r.CurrentZoneId : "");
            string feat = "";
            var g = c.Graph;
            if (g != null)
            {
                foreach (var f in g.Forks)
                    if (t >= f.TStart - 0.03f && t <= f.TEnd + 0.02f) feat += $" fork{f.Id}[{F(f.TStart, "F3")}-{F(f.TEnd, "F3")}]";
                foreach (var l in g.Loops)
                    if (t >= l.TEntry - 0.02f && t <= l.TEntry + l.MergeDt + 0.03f) feat += $" loop{l.Id}@entry{F(l.TEntry, "F3")}";
                foreach (var rp in g.JumpRamps)
                    if (Mathf.Abs(t - rp.T) <= 0.02f) feat += $" ramp{rp.Id}@{F(rp.T, "F3")}";
            }
            return zone + feat;
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator AutopilotCompletesFullThreeLapRace()
        {
            Directory.CreateDirectory(OutDir);
            var sb = new StringBuilder();
            float prevCapture = Time.captureDeltaTime;
            yield return LoadRaceScene();

            var c = UnityEngine.Object.FindAnyObjectByType<RingRaceController>();
            Assert.IsNotNull(c, "RingRaceController missing");
            Assert.IsNotNull(c.PlayerRacer, "PlayerRacer missing");
            var p = c.PlayerRacer;

            bool defaultEnabled = c.AutopilotEnabled;
            bool defaultExternal = p.UseExternalControl;
            sb.AppendLine($"[AP-INIT] autopilotEnabledByDefault={defaultEnabled} playerUseExternalControl={defaultExternal} racers={c.AllRacers.Count} fixedDt={F(Time.fixedDeltaTime, "F4")} trackLen={F(c.Spline.TotalLength)}m totalLaps={c.Tracker.TotalLaps}");
            if (!defaultEnabled)
            {
                c.SetAutopilot(true);
                sb.AppendLine("[AP-INIT] autopilot was OFF by default -> enabled by test");
            }

            // Telemetry state
            var lapCrossTimes = new List<float>();
            var respawns = new List<string>();
            var stuckEvents = new List<string>();
            var zoneVisits = new Dictionary<string, int>();
            var zoneSeenThisLap = new HashSet<string>();
            int lastCompleted = 0;
            float simTime = 0f;
            float nextLog = 0f;
            float slowTimer = 0f;
            bool slowLogged = false;
            float slowStartT = 0f;
            float speedSum = 0f, speedMin = float.MaxValue, speedMax = 0f;
            int speedSamples = 0;
            float maxDist = 0f;
            int airborneFrames = 0, totalFrames = 0;
            float maxAir = 0f;
            Vector3 prevPos = p.transform.position;
            float prevT = p.CurrentT;
            int prevHint = p.HintSampleIndex;
            float dt = Time.fixedDeltaTime;
            int denseCounter = 0;
            var dense = new StringBuilder();
            int inPlaceResets = 0;
            float prevSpeedKmh = 0f;
            float lastProbe = -100f;
            float finishSimTime = -1f;
            int respawnCount = 0;
            float lastRespawnTime = -10f;

            try
            {
                Time.captureDeltaTime = Time.fixedDeltaTime;
                // Let one frame pass so captureDeltaTime takes effect
                yield return null;
                prevPos = p.Body != null ? p.Body.position : p.transform.position;

                while (simTime < MaxSimSeconds)
                {
                    yield return new WaitForFixedUpdate();
                    simTime += dt;
                    totalFrames++;

                    var prog = c.Tracker.FindRacer(p.RacerId);
                    Vector3 pos = p.Body != null ? p.Body.position : p.transform.position;
                    float speed = p.SpeedKmh;
                    var match = c.Graph.FindNearestSurface(pos, p.HintSampleIndex);
                    float dist = match.Distance;

                    // Respawn / reset detection: teleport much larger than physically possible in one step
                    float jump = Vector3.Distance(pos, prevPos);
                    float maxPlausible = Mathf.Max(6f, (p.Body != null ? p.Body.linearVelocity.magnitude : 0f) * dt * 3f + 4f);
                    if (jump > maxPlausible && simTime - lastRespawnTime > 0.1f)
                    {
                        respawnCount++;
                        lastRespawnTime = simTime;
                        string kind = jump > 0f ? "" : "";
                        respawns.Add($"t={F(simTime)}s lap={prog.CompletedLaps + 1} fromTrackT={F(prevT, "F4")} toTrackT={F(p.CurrentT, "F4")} jump={F(jump, "F1")}m posBefore={prevPos} posAfter={pos} zoneBefore=? speedNow={F(speed, "F1")}km/h dist={F(dist, "F1")}m");
                        sb.AppendLine("[AP-RESPAWN] " + respawns[respawns.Count - 1] + kind);
                    }
                    prevPos = pos;
                    prevT = p.CurrentT;

                    // Dense trace (every 0.1 s) for root-cause analysis
                    denseCounter++;
                    if (denseCounter % 5 == 0)
                    {
                        float align = Vector3.Dot(p.transform.forward, p.TrackForward);
                        dense.AppendLine($"{F(simTime)} lap{prog.CompletedLaps + 1} T={F(p.CurrentT, "F4")} {p.CurrentZone}#{p.CurrentZoneId} zp={F(p.CurrentZoneProgress, "F2")} spd={F(speed, "F1")} fwd={F(p.ForwardSpeed, "F1")} lat={F(p.LateralOffset)} latV={F(p.LateralVelocity)} dist={F(dist, "F1")} g={p.GroundedCorners} air={F(p.AirTime)} align={F(align)} upDotN={F(Vector3.Dot(p.transform.up, p.TrackNormal))} pos=({F(pos.x, "F1")},{F(pos.y, "F1")},{F(pos.z, "F1")})");
                    }

                    if (speed < 1f && simTime - lastProbe > 20f && simTime > 15f)
                    {
                        lastProbe = simTime;
                        var cols = Physics.OverlapSphere(pos, 7f, ~0, QueryTriggerInteraction.Collide);
                        sb.AppendLine($"[AP-PROBE] t={F(simTime)}s pos={pos} rot={p.transform.rotation.eulerAngles} sleeping={p.Body.IsSleeping()} kinematic={p.Body.isKinematic} vel={p.Body.linearVelocity} constraints={p.Body.constraints} overlaps={cols.Length}");
                        foreach (var col in cols)
                        {
                            sb.AppendLine($"    overlap: {col.name} root={col.transform.root.name} layer={col.gameObject.layer} trigger={col.isTrigger} type={col.GetType().Name} bounds={col.bounds}");
                        }
                        // ray forward from car nose
                        if (Physics.Raycast(pos + p.transform.up * 0.5f, p.transform.forward, out RaycastHit fh, 12f, ~0, QueryTriggerInteraction.Collide))
                            sb.AppendLine($"    forward ray hit: {fh.collider.name} layer={fh.collider.gameObject.layer} dist={F(fh.distance)} normal={fh.normal}");
                        var selfCol = p.GetComponent<Collider>();
                        foreach (var col in cols)
                        {
                            if (col == selfCol) continue;
                            if (Physics.ComputePenetration(selfCol, p.transform.position, p.transform.rotation, col, col.transform.position, col.transform.rotation, out Vector3 dir, out float pen))
                                sb.AppendLine($"    PENETRATION with {col.name}: depth={F(pen, "F3")}m dir={dir}");
                        }
                        foreach (var rr in c.AllRacers) sb.AppendLine($"    racer {rr.RacerId} pos={rr.transform.position} T={F(rr.CurrentT, "F4")} spd={F(rr.SpeedKmh, "F1")} distToPlayer={F(Vector3.Distance(rr.transform.position, pos))}");
                    }

                    // In-place stuck reset detection: speed snaps up to exactly 24 m/s (86.4 km/h) from < 3.5 m/s
                    if (prevSpeedKmh < 12.6f && Mathf.Abs(speed - 86.4f) < 0.6f)
                    {
                        inPlaceResets++;
                        sb.AppendLine($"[AP-INPLACE-RESET] t={F(simTime)}s lap={prog.CompletedLaps + 1} trackT={F(p.CurrentT, "F4")} seg={SegmentLabel(c, p)} speedBefore={F(prevSpeedKmh, "F1")} speedAfter={F(speed, "F1")}km/h");
                    }
                    prevSpeedKmh = speed;

                    // Zone visit tracking
                    string zk = p.CurrentZone + (p.CurrentZoneId >= 0 ? "#" + p.CurrentZoneId : "");
                    if (p.CurrentZone != TrackZoneType.MainTrack && zoneSeenThisLap.Add(zk))
                    {
                        zoneVisits.TryGetValue(zk, out int n);
                        zoneVisits[zk] = n + 1;
                        sb.AppendLine($"[AP-ZONE] t={F(simTime)}s lap={prog.CompletedLaps + 1} entered {zk} progress={F(p.CurrentZoneProgress, "F2")} trackT={F(p.CurrentT, "F4")} speed={F(speed, "F1")}km/h");
                    }

                    if (p.IsAirborne) airborneFrames++;
                    if (p.AirTime > maxAir) maxAir = p.AirTime;
                    if (dist > maxDist) maxDist = dist;

                    if (prog.HasStarted || simTime > 2f)
                    {
                        speedSum += speed; speedSamples++;
                        if (speed < speedMin) speedMin = speed;
                        if (speed > speedMax) speedMax = speed;
                    }

                    // Stuck detection: < 5 km/h for > 3 s
                    if (speed < 5f && !prog.IsFinished)
                    {
                        if (slowTimer == 0f) slowStartT = p.CurrentT;
                        slowTimer += dt;
                        if (slowTimer > 3f && !slowLogged)
                        {
                            slowLogged = true;
                            string s = $"t={F(simTime)}s lap={prog.CompletedLaps + 1} trackT={F(p.CurrentT, "F4")} (slow since T={F(slowStartT, "F4")}) seg={SegmentLabel(c, p)} pos={pos} dist={F(dist, "F1")} grounded={p.GroundedCorners}";
                            stuckEvents.Add(s);
                            sb.AppendLine("[AP-STUCK] " + s);
                        }
                    }
                    else
                    {
                        slowTimer = 0f;
                        slowLogged = false;
                    }

                    // Lap crossings
                    if (prog.CompletedLaps > lastCompleted)
                    {
                        for (int k = lastCompleted; k < prog.CompletedLaps; k++) lapCrossTimes.Add(c.Tracker.RaceTime);
                        sb.AppendLine($"[AP-LAP] t={F(simTime)}s completedLaps={prog.CompletedLaps} lastLapTime={F(prog.LastLapTime)}s raceTime={F(c.Tracker.RaceTime)}s respawnsSoFar={respawnCount}");
                        lastCompleted = prog.CompletedLaps;
                        zoneSeenThisLap.Clear();
                    }

                    if (simTime >= nextLog)
                    {
                        nextLog += 5f;
                        var others = new StringBuilder();
                        foreach (var r in c.AllRacers)
                        {
                            if (r == p) continue;
                            var rp = c.Tracker.FindRacer(r.RacerId);
                            others.Append($" | {r.DisplayName}: lap{rp.CompletedLaps + 1} T={F(r.CurrentT, "F3")} {(rp.IsFinished ? "FIN " + F(rp.FinishTime) : "")}");
                        }
                        sb.AppendLine($"[AP-TELEM] sim={F(simTime, "F1")}s race={F(c.Tracker.RaceTime, "F1")}s lap={prog.CompletedLaps + 1} done={prog.CompletedLaps} cp={prog.HighestCheckpoint} T={F(p.CurrentT, "F4")} zone={SegmentLabel(c, p)} zp={F(p.CurrentZoneProgress, "F2")} speed={F(speed, "F1")}km/h lat={F(p.LateralOffset)} pos=({F(pos.x, "F1")},{F(pos.y, "F1")},{F(pos.z, "F1")}) distToSurface={F(dist, "F1")}m grounded={p.GroundedCorners} air={F(p.AirTime)} nitro={F(p.Nitro, "F0")} respawns={respawnCount} autopilot={c.AutopilotEnabled} rank={prog.Rank}{others}");
                    }

                    if (prog.IsFinished)
                    {
                        finishSimTime = simTime;
                        break;
                    }
                }
            }
            finally
            {
                Time.captureDeltaTime = 0f;
            }

            var pp = c.Tracker.FindRacer(p.RacerId);
            var summary = new StringBuilder();
            summary.AppendLine("===== AUTOPILOT FULL RACE SUMMARY =====");
            summary.AppendLine($"autopilotEnabledByDefault={defaultEnabled}");
            summary.AppendLine($"finished={pp.IsFinished} completedLaps={pp.CompletedLaps}/{c.Tracker.TotalLaps} finishTime={F(pp.FinishTime)}s simulatedTime={F(simTime)}s raceClock={F(c.Tracker.RaceTime)}s finishSimTime={F(finishSimTime)}s");
            var lapTimes = new List<string>();
            float prevCross = 0f;
            // Use tracker lap times where possible: reconstruct from crossings
            for (int i = 0; i < lapCrossTimes.Count; i++)
            {
                lapTimes.Add($"lap{i + 1}={(lapCrossTimes[i] - prevCross).ToString("F2", CultureInfo.InvariantCulture)}s (cross@{lapCrossTimes[i].ToString("F2", CultureInfo.InvariantCulture)}s)");
                prevCross = lapCrossTimes[i];
            }
            summary.AppendLine("lapCrossings: " + string.Join(", ", lapTimes) + $" | bestLap={F(pp.BestLapTime)}s lastLap={F(pp.LastLapTime)}s");
            summary.AppendLine($"speed km/h: avg={F(speedSamples > 0 ? speedSum / speedSamples : 0f, "F1")} min={F(speedMin == float.MaxValue ? 0f : speedMin, "F1")} max={F(speedMax, "F1")}");
            summary.AppendLine($"off-track respawns (teleport, reset speed 22 m/s)={respawnCount}; in-place stuck resets (speed snap to 24 m/s)={inPlaceResets}; total resets={respawnCount + inPlaceResets}");
            foreach (var r in respawns) summary.AppendLine("  respawn: " + r);
            summary.AppendLine($"stuck intervals (speed<5km/h >3s)={stuckEvents.Count}");
            foreach (var s in stuckEvents) summary.AppendLine("  stuck: " + s);
            summary.AppendLine($"maxDistanceFromTrackSurface={F(maxDist, "F1")}m airborneFrames={airborneFrames}/{totalFrames} maxContinuousAirTime={F(maxAir)}s");
            var zv = new List<string>();
            foreach (var kv in zoneVisits) zv.Add($"{kv.Key}x{kv.Value}");
            summary.AppendLine("zone entries (shortcut/loop): " + string.Join(", ", zv));
            summary.AppendLine($"player rank={pp.Rank}");
            foreach (var r in c.AllRacers)
            {
                var rp = c.Tracker.FindRacer(r.RacerId);
                summary.AppendLine($"  racer {r.RacerId} {r.DisplayName}{(r.IsPlayer ? " [PLAYER]" : "")}: completedLaps={rp.CompletedLaps} currentLap={rp.CurrentLap} T={F(r.CurrentT, "F4")} cp={rp.HighestCheckpoint} finished={rp.IsFinished} finishTime={F(rp.FinishTime)}s rank={rp.Rank} zone={r.CurrentZone} speed={F(r.SpeedKmh, "F1")}km/h");
            }
            sb.Append(summary);
            File.WriteAllText(Path.Combine(OutDir, "fullrace_telemetry.txt"), sb.ToString());
            File.WriteAllText(Path.Combine(OutDir, "fullrace_dense_trace.txt"), dense.ToString());
            Debug.Log(summary.ToString());

            Assert.IsTrue(pp.IsFinished && pp.CompletedLaps >= 3,
                $"Player autopilot did NOT finish 3 laps within {MaxSimSeconds}s simulated. completedLaps={pp.CompletedLaps}, T={F(p.CurrentT, "F4")}, respawns={respawnCount}, stuck={stuckEvents.Count}. See {OutDir}/fullrace_telemetry.txt");
            Assert.AreEqual(0, stuckEvents.Count, $"Autopilot had {stuckEvents.Count} stuck intervals. See telemetry.");
        }

        private sealed class FrameStats
        {
            public string Label;
            public List<float> Ms = new List<float>();
        }

        private static string Describe(FrameStats s)
        {
            var arr = s.Ms.ToArray();
            Array.Sort(arr);
            int n = arr.Length;
            if (n == 0) return $"{s.Label}: no frames";
            double sum = 0; foreach (var v in arr) sum += v;
            double avgMs = sum / n;
            float median = arr[n / 2];
            float p95 = arr[Math.Min(n - 1, (int)Math.Floor(n * 0.95))];
            float p99 = arr[Math.Min(n - 1, (int)Math.Floor(n * 0.99))];
            float max = arr[n - 1];
            float min = arr[0];
            int ge60 = 0; foreach (var v in arr) if (v <= 16.667f) ge60++;
            return $"{s.Label}: frames={n} avgFPS={1000.0 / avgMs:F1} minFPS={1000f / max:F1} maxFPS={1000f / min:F1} 1%lowFPS={1000f / p99:F1} medianMs={median:F2} p95Ms={p95:F2} p99Ms={p99:F2} maxMs={max:F2} minMs={min:F2} pctFrames>=60FPS={100.0 * ge60 / n:F1}%";
        }

        private static IEnumerator MeasureWindow(FrameStats stats, float seconds, List<ProfilerRecorder> recs, Dictionary<string, double> recSum, Dictionary<string, int> recN)
        {
            var sw = Stopwatch.StartNew();
            double last = 0;
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                yield return null;
                double now = sw.Elapsed.TotalMilliseconds;
                stats.Ms.Add((float)(now - last));
                last = now;
                if (recs != null)
                {
                    foreach (var r in recs)
                    {
                        if (!r.Valid) continue;
                        string key = stats.Label + "|" + r.ToString();
                    }
                }
            }
        }

        [UnityTest]
        [Timeout(600000)]
        public IEnumerator PlayModeFpsStabilityBenchmark()
        {
            Directory.CreateDirectory(OutDir);
            var sb = new StringBuilder();
            yield return LoadRaceScene();
            var c = UnityEngine.Object.FindAnyObjectByType<RingRaceController>();
            Assert.IsNotNull(c);
            if (!c.AutopilotEnabled) c.SetAutopilot(true);
            var city = UnityEngine.Object.FindAnyObjectByType<CyberCitySimulationBridge>();

            int prevVsync = QualitySettings.vSyncCount;
            int prevTarget = Application.targetFrameRate;
            float prevCapture = Time.captureDeltaTime;
            var results = new List<string>();
            try
            {
                Time.captureDeltaTime = 0f;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;

                sb.AppendLine($"graphicsDeviceName={SystemInfo.graphicsDeviceName}");
                sb.AppendLine($"graphicsDeviceVendor={SystemInfo.graphicsDeviceVendor}");
                sb.AppendLine($"graphicsDeviceType={SystemInfo.graphicsDeviceType}");
                sb.AppendLine($"graphicsDeviceVersion={SystemInfo.graphicsDeviceVersion}");
                sb.AppendLine($"processor={SystemInfo.processorType} cores={SystemInfo.processorCount} memMB={SystemInfo.systemMemorySize}");
                sb.AppendLine($"screen={Screen.width}x{Screen.height} batchmode={Application.isBatchMode} isEditor={Application.isEditor} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]}");
                sb.AppendLine($"city bridge present={city != null} autopilot={c.AutopilotEnabled}");
                var cam = Camera.main;
                if (cam != null) sb.AppendLine($"mainCamera pixel={cam.pixelWidth}x{cam.pixelHeight} targetTexture={(cam.targetTexture != null ? cam.targetTexture.width + "x" + cam.targetTexture.height : "none")}");

                // Profiler markers (best effort)
                var markerDefs = new (ProfilerCategory cat, string name)[]
                {
                    (ProfilerCategory.Scripts, "RingRaceController.FixedUpdate()"),
                    (ProfilerCategory.Scripts, "RingRaceController.Update()"),
                    (ProfilerCategory.Scripts, "RingRaceController.LateUpdate()"),
                    (ProfilerCategory.Scripts, "CyberCitySimulationBridge.Update()"),
                    (ProfilerCategory.Scripts, "CyberCitySimulationBridge.FixedUpdate()"),
                    (ProfilerCategory.Scripts, "AntiGravityRacer.StepPhysics()"),
                    (ProfilerCategory.Physics, "Physics.Processing"),
                    (ProfilerCategory.Physics, "Physics.Simulate"),
                    (ProfilerCategory.Render, "Camera.Render"),
                    (ProfilerCategory.Render, "RenderPipelineManager.DoRenderLoop_Internal"),
                    (ProfilerCategory.Render, "UniversalRenderTotal"),
                };
                var recs = new List<(string name, ProfilerRecorder rec)>();
                foreach (var m in markerDefs)
                {
                    try { recs.Add((m.name, ProfilerRecorder.StartNew(m.cat, m.name, 64))); } catch { }
                }

                // Warmup ~3s
                var warm = Stopwatch.StartNew();
                while (warm.Elapsed.TotalSeconds < 3.0) yield return null;

                // Window A: full scene, 15s real time
                var a = new FrameStats { Label = "A_full_scene" };
                var sums = new Dictionary<string, double>();
                var maxs = new Dictionary<string, double>();
                var cnts = new Dictionary<string, int>();
                var sw = Stopwatch.StartNew();
                double last = sw.Elapsed.TotalMilliseconds;
                var p0 = c.PlayerRacer.transform.position;
                while (sw.Elapsed.TotalSeconds < 15.0)
                {
                    yield return null;
                    double now = sw.Elapsed.TotalMilliseconds;
                    a.Ms.Add((float)(now - last));
                    last = now;
                    foreach (var (name, rec) in recs)
                    {
                        if (!rec.Valid || rec.Count == 0) continue;
                        double ms = rec.LastValue / 1e6;
                        sums.TryGetValue(name, out double s0); sums[name] = s0 + ms;
                        cnts.TryGetValue(name, out int c0); cnts[name] = c0 + 1;
                        maxs.TryGetValue(name, out double m0); if (ms > m0) maxs[name] = ms;
                    }
                }
                results.Add(Describe(a));
                var prog = c.Tracker.FindRacer(c.PlayerRacer.RacerId);
                results.Add($"A_full_scene race progress: raceTime={F(c.Tracker.RaceTime)}s playerLap={prog.CompletedLaps + 1} T={F(c.PlayerRacer.CurrentT, "F3")} speed={F(c.PlayerRacer.SpeedKmh, "F0")}km/h moved={Vector3.Distance(p0, c.PlayerRacer.transform.position):F1}m");
                foreach (var (name, rec) in recs)
                {
                    if (cnts.TryGetValue(name, out int n) && n > 0)
                    {
                        sums.TryGetValue(name, out double sAvg);
                        maxs.TryGetValue(name, out double mMax);
                        results.Add($"  marker {name}: avg={sAvg / n:F3}ms max={mMax:F3}ms samples={n}");
                    }
                    else
                        results.Add($"  marker {name}: unavailable (valid={rec.Valid})");
                }

                // Window B: city bridge disabled (isolates CyberCity ECS + instanced rendering cost)
                if (city != null)
                {
                    city.enabled = false;
                    warm.Restart();
                    while (warm.Elapsed.TotalSeconds < 1.5) yield return null;
                    var b = new FrameStats { Label = "B_city_bridge_disabled" };
                    sw.Restart();
                    last = sw.Elapsed.TotalMilliseconds;
                    while (sw.Elapsed.TotalSeconds < 8.0)
                    {
                        yield return null;
                        double now = sw.Elapsed.TotalMilliseconds;
                        b.Ms.Add((float)(now - last));
                        last = now;
                    }
                    results.Add(Describe(b));
                    city.enabled = true;
                }

                // Window C: rendering disabled (all cameras off) -> CPU-only cost of scripts/ECS/physics
                var cams = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);
                foreach (var cc in cams) cc.enabled = false;
                warm.Restart();
                while (warm.Elapsed.TotalSeconds < 1.5) yield return null;
                var cst = new FrameStats { Label = "C_cameras_disabled_cpu_only" };
                sw.Restart();
                last = sw.Elapsed.TotalMilliseconds;
                while (sw.Elapsed.TotalSeconds < 8.0)
                {
                    yield return null;
                    double now = sw.Elapsed.TotalMilliseconds;
                    cst.Ms.Add((float)(now - last));
                    last = now;
                }
                results.Add(Describe(cst));
                foreach (var cc in cams) cc.enabled = true;

                foreach (var (_, rec) in recs) rec.Dispose();
            }
            finally
            {
                QualitySettings.vSyncCount = prevVsync;
                Application.targetFrameRate = prevTarget;
                Time.captureDeltaTime = prevCapture;
            }

            foreach (var r in results) sb.AppendLine(r);
            string tag = Application.isBatchMode && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null ? "nographics" : "rendered";
            string path = Path.Combine(OutDir, $"fps_{tag}_{SystemInfo.graphicsDeviceType}.txt");
            File.WriteAllText(path, sb.ToString());
            Debug.Log("[FPS-BENCH]\n" + sb.ToString());
        }
    }
}
