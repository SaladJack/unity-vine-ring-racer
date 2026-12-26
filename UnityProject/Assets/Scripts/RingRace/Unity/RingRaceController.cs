using System.Collections.Generic;
using RingRace.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace RingRace.Unity
{
    public sealed class RingRaceController : MonoBehaviour
    {
        public VineRingSpline Spline { get; private set; }
        public TrackGraph Graph { get; private set; }
        public RaceTracker Tracker { get; private set; }
        public AntiGravityRacer PlayerRacer { get; private set; }
        public RingChaseCamera ChaseCamera { get; private set; }
        public RingRaceHUD Hud { get; private set; }
        public IReadOnlyList<AntiGravityRacer> AllRacers => _racers;

        private VineRingTrackBuilder _trackBuilder;
        private GameObject _worldRoot;
        private readonly List<AntiGravityRacer> _racers = new List<AntiGravityRacer>();
        private readonly List<RacerProgress> _racerProgresses = new List<RacerProgress>();
        private readonly List<AntiGravityAI> _ais = new List<AntiGravityAI>();
        private readonly List<RacerProgress> _aiProgresses = new List<RacerProgress>();
        private AntiGravityAI _playerAutopilotDriver;
        private RacerProgress _playerProgress;
        private bool _isBootstrapped;

        /// <summary>AI autopilot ("AI 自动托管跑图") driving the player car. ON by default.</summary>
        public AutopilotController Autopilot { get; } = new AutopilotController();
        public bool AutopilotEnabled => Autopilot.Enabled;
        public AutopilotCommand LastAutopilotCommand => Autopilot.LastCommand;

        private void Start()
        {
            if (Application.isMobilePlatform)
            {
                Application.targetFrameRate = 60;
            }
            BootstrapRace();
        }

        public void BootstrapRace()
        {
            if (_isBootstrapped)
            {
                RestartRace();
                return;
            }

            ConfigureCameraAndLighting();

            Spline = new VineRingSpline();
            Graph = new TrackGraph(Spline);
            _trackBuilder = new VineRingTrackBuilder();
            _worldRoot = _trackBuilder.BuildWorld(Spline, Graph);

            var hudObj = new GameObject("RingRaceHUD");
            hudObj.transform.SetParent(transform, false);
            Hud = hudObj.AddComponent<RingRaceHUD>();
            Hud.BuildUI();
            Hud.OnRestartRequested += RestartRace;
            Hud.OnAutopilotToggleRequested += ToggleAutopilot;
            Hud.OnResetRequested += HandleResetRequested;
            Hud.OnSwitchSceneRequested += SwitchToAeroplaneChessScene;
            Hud.SetAutopilotState(Autopilot.Enabled);

            SpawnRacers();
            _isBootstrapped = true;
        }

        private void HandleResetRequested()
        {
            if (PlayerRacer != null)
            {
                Hud?.TouchInput?.ConsumeReset();
                PlayerRacer.ResetToCenterline();
            }
        }

        private void SwitchToAeroplaneChessScene()
        {
            SceneManager.LoadScene("MainGame");
        }

        public void RestartRace()
        {
            for (int i = 0; i < _racers.Count; i++)
            {
                if (_racers[i] != null) Destroy(_racers[i].gameObject);
            }
            _racers.Clear();
            _racerProgresses.Clear();
            _ais.Clear();
            _aiProgresses.Clear();
            _playerAutopilotDriver = null;
            _playerProgress = null;

            Hud?.HideFinishOverlay();
            SpawnRacers();
        }

        public void EnablePlayerDemoPilot(bool enable) => SetAutopilot(enable);

        public void SetAutopilot(bool enabled)
        {
            Autopilot.SetEnabled(enabled);
            if (PlayerRacer != null)
            {
                PlayerRacer.UseExternalControl = enabled;
                if (!enabled) PlayerRacer.SetControlInput(0f, 0f, false);
            }
            Hud?.SetAutopilotState(enabled);
        }

        public void ToggleAutopilot() => SetAutopilot(!Autopilot.Enabled);

        private void FixedUpdate()
        {
            if (!_isBootstrapped || Tracker == null) return;
            StepPhysicsSimulation(Time.fixedDeltaTime);
        }

        public void StepPhysicsSimulation(float dt)
        {
            if (!_isBootstrapped || Tracker == null) return;
            Tracker.AdvanceTime(dt);

            if (PlayerRacer != null)
            {
                if (Autopilot.Enabled && Hud?.TouchInput != null && Hud.TouchInput.HasManualDrivingInput)
                {
                    SetAutopilot(false);
                }

                PlayerRacer.UseExternalControl = Autopilot.Enabled;
                if (Autopilot.Enabled && _playerAutopilotDriver != null)
                {
                    int lap = _playerProgress != null ? _playerProgress.CompletedLaps + 1 : 1;
                    _playerAutopilotDriver.StepAI(dt, lap, isPlayerAutopilot: true);
                }
            }

            for (int i = 0; i < _ais.Count; i++)
            {
                var ai = _ais[i];
                var prog = i < _aiProgresses.Count ? _aiProgresses[i] : null;
                ai.StepAI(dt, prog != null ? prog.CompletedLaps + 1 : 1, isPlayerAutopilot: false);
            }

            for (int i = 0; i < _racers.Count; i++)
            {
                var r = _racers[i];
                r.StepPhysics(dt);
                Tracker.UpdateRacerPosition(r.RacerId, r.CurrentT);
            }
        }

        /// <summary>Backwards-compatible simulation step helper for tests.</summary>
        public void StepSimulation(float dt)
        {
            StepPhysicsSimulation(dt);
            StepVisuals(dt);
        }

        private void Update()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (_isBootstrapped && kb != null && kb.tKey.wasPressedThisFrame)
            {
                ToggleAutopilot();
            }
        }

        private void LateUpdate()
        {
            if (!_isBootstrapped || Tracker == null) return;
            StepVisuals(Mathf.Min(Time.deltaTime, 0.05f));
        }

        private void StepVisuals(float dt)
        {
            if (_trackBuilder?.CenterCoreTransform != null)
            {
                _trackBuilder.CenterCoreTransform.Rotate(Vector3.up, 18f * dt, Space.World);
                _trackBuilder.CenterCoreTransform.Rotate(Vector3.forward, 9f * dt, Space.World);
            }

            ChaseCamera?.StepCamera(dt);

            if (Hud != null && PlayerRacer != null)
            {
                ForkBranch approachingFork = Graph?.GetApproachingFork(PlayerRacer.CurrentT);
                Hud.UpdateTelemetry(PlayerRacer, _playerProgress, Tracker, approachingFork);
            }
        }

        private void SpawnRacers()
        {
            Tracker = new RaceTracker(totalLaps: 3);

            // Player Hypercar: metallic electric cyan-crimson flagship
            PlayerRacer = CreateRacer(
                0, "赤焰先锋 (玩家)", true,
                startT: 0.006f, startLat: -2.2f,
                primaryColor: new Color(0.12f, 0.70f, 0.98f),
                glowColor: new Color(1.0f, 0.34f, 0.12f),
                speedMult: 1.02f);

            _playerProgress = _racerProgresses[0];
            _playerAutopilotDriver = PlayerRacer.gameObject.AddComponent<AntiGravityAI>();
            _playerAutopilotDriver.Initialize(PlayerRacer, Graph, _trackBuilder.BoostPads, 0f, 0.4f, true, true, _racers);
            PlayerRacer.UseExternalControl = Autopilot.Enabled;
            if (Hud != null)
            {
                Hud.TouchInput.Clear();
                PlayerRacer.TouchInput = Hud.TouchInput;
            }

            // 3 AI Rivals splitting across Main & Shortcut routes!
            var aiConfigs = new[]
            {
                (id: 1, name: "金色闪电", t: 0.014f, lat:  2.4f, primary: new Color(0.98f, 0.72f, 0.14f), glow: new Color(1.0f, 0.88f, 0.28f), mult: 0.96f, phase: 1.1f, sc0: false, sc1: true),
                (id: 2, name: "翡翠藤影", t: 0.022f, lat: -2.4f, primary: new Color(0.12f, 0.84f, 0.48f), glow: new Color(0.26f, 1.0f, 0.62f), mult: 0.94f, phase: 2.4f, sc0: true,  sc1: false),
                (id: 3, name: "紫晶脉冲", t: 0.030f, lat:  2.2f, primary: new Color(0.76f, 0.22f, 0.96f), glow: new Color(0.94f, 0.38f, 1.0f), mult: 0.92f, phase: 3.9f, sc0: false, sc1: false),
            };

            foreach (var cfg in aiConfigs)
            {
                var aiRacer = CreateRacer(cfg.id, cfg.name, false, cfg.t, cfg.lat, cfg.primary, cfg.glow, cfg.mult);
                var ai = aiRacer.gameObject.AddComponent<AntiGravityAI>();
                ai.Initialize(aiRacer, Graph, _trackBuilder.BoostPads, cfg.lat * 0.6f, cfg.phase, cfg.sc0, cfg.sc1, _racers);
                _ais.Add(ai);
                _aiProgresses.Add(_racerProgresses[_racerProgresses.Count - 1]);
            }

            Hud?.SetAutopilotState(Autopilot.Enabled);

            if (ChaseCamera != null)
            {
                ChaseCamera.Target = PlayerRacer;
                ChaseCamera.SnapToTarget();
            }

            if (Hud != null && PlayerRacer != null)
            {
                Hud.UpdateTelemetry(PlayerRacer, _playerProgress, Tracker, null);
            }
        }

        private AntiGravityRacer CreateRacer(
            int id, string displayName, bool isPlayer,
            float startT, float startLat,
            Color primaryColor, Color glowColor, float speedMult)
        {
            var go = new GameObject($"Racer_{id}_{displayName}");
            var racer = go.AddComponent<AntiGravityRacer>();
            racer.Initialize(id, displayName, isPlayer, Spline, Graph, _trackBuilder.BoostPads, startT, startLat, primaryColor, glowColor, speedMult);
            racer.SetRoadDeckCollider(_trackBuilder.RoadDeckCollider);
            _racers.Add(racer);
            var prog = Tracker.RegisterRacer(id, displayName, isPlayer, startT);
            _racerProgresses.Add(prog);
            return racer;
        }

        private void ConfigureCameraAndLighting()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                var camObj = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                camObj.tag = "MainCamera";
                cam = camObj.GetComponent<Camera>();
            }

            cam.orthographic = false;
            cam.fieldOfView = 65f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 3200f;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.42f, 0.74f, 0.88f, 1f);

            var urpCamData = cam.GetComponent<UniversalAdditionalCameraData>();
            if (urpCamData == null) urpCamData = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            urpCamData.SetRenderer(1);
            urpCamData.renderPostProcessing = true;
            urpCamData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

            ChaseCamera = cam.GetComponent<RingChaseCamera>();
            if (ChaseCamera == null) ChaseCamera = cam.gameObject.AddComponent<RingChaseCamera>();

            if (RenderSettings.skybox == null)
            {
                Shader sky = Shader.Find("Skybox/Procedural");
                if (sky != null)
                {
                    var skyMat = new Material(sky);
                    if (skyMat.HasProperty("_SkyTint")) skyMat.SetColor("_SkyTint", new Color(0.42f, 0.68f, 0.86f));
                    if (skyMat.HasProperty("_GroundColor")) skyMat.SetColor("_GroundColor", new Color(0.55f, 0.74f, 0.78f));
                    if (skyMat.HasProperty("_AtmosphereThickness")) skyMat.SetFloat("_AtmosphereThickness", 0.85f);
                    if (skyMat.HasProperty("_Exposure")) skyMat.SetFloat("_Exposure", 1.25f);
                    RenderSettings.skybox = skyMat;
                }
            }

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.52f, 0.76f, 0.90f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.46f, 0.62f, 0.48f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.22f, 0.28f, 0.20f, 1f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.62f, 0.82f, 0.88f, 1f);
            RenderSettings.fogDensity = 0.00028f;

            Light sun = null;
            foreach (var light in FindObjectsByType<Light>())
            {
                if (light.type == LightType.Directional)
                {
                    sun = light;
                    break;
                }
            }
            if (sun == null)
            {
                var lightObj = new GameObject("Sky Garden Sun");
                sun = lightObj.AddComponent<Light>();
                sun.type = LightType.Directional;
            }
            sun.color = new Color(1.0f, 0.96f, 0.86f);
            sun.intensity = 1.85f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(48f, -28f, 0f);
        }
    }
}
