using System;
using System.Collections.Generic;

namespace RingRace.Core
{
    public sealed class RacerProgress
    {
        public int Id { get; }
        public string DisplayName { get; }
        public bool IsPlayer { get; }

        public int CompletedLaps { get; internal set; }
        public int CurrentLap => Math.Min(CompletedLaps + 1, TotalLaps);
        public int TotalLaps { get; }
        public int HighestCheckpoint { get; internal set; }
        public float LastNormalizedT { get; internal set; }
        public bool HasStarted { get; internal set; }
        public bool IsFinished { get; internal set; }
        public float FinishTime { get; internal set; }
        public float CurrentLapStartTime { get; internal set; }
        public float BestLapTime { get; internal set; } = float.PositiveInfinity;
        public float LastLapTime { get; internal set; } = -1f;
        public int Rank { get; internal set; } = 1;

        public float TotalProgress
        {
            get
            {
                if (IsFinished)
                {
                    return TotalLaps + 1f;
                }
                // Guard against pre-start negative offset (e.g. starting at t=0.985) counting as 98% of lap 1
                float lapFraction = (!HasStarted && LastNormalizedT > 0.85f) ? (LastNormalizedT - 1f) : LastNormalizedT;
                return CompletedLaps + lapFraction;
            }
        }

        public RacerProgress(int id, string displayName, bool isPlayer, int totalLaps, float initialT)
        {
            Id = id;
            DisplayName = displayName;
            IsPlayer = isPlayer;
            TotalLaps = Math.Max(1, totalLaps);
            LastNormalizedT = VineRingSpline.Repeat01(initialT);
            HasStarted = initialT < 0.5f;
        }
    }

    /// <summary>
    /// Tracks lap completion, anti-reverse checkpoints, race clock, best lap, and live rankings.
    /// </summary>
    public sealed class RaceTracker
    {
        public int TotalLaps { get; }
        public float RaceTime { get; private set; }
        public bool IsRaceActive { get; private set; } = true;

        private readonly List<RacerProgress> _racers = new List<RacerProgress>();
        private readonly List<RacerProgress> _sorted = new List<RacerProgress>();

        public IReadOnlyList<RacerProgress> Racers => _racers;
        public IReadOnlyList<RacerProgress> Rankings => _sorted;

        public RaceTracker(int totalLaps = 3)
        {
            TotalLaps = Math.Max(1, totalLaps);
        }

        public RacerProgress RegisterRacer(int id, string displayName, bool isPlayer, float initialT = 0f)
        {
            var progress = new RacerProgress(id, displayName, isPlayer, TotalLaps, initialT);
            _racers.Add(progress);
            _sorted.Add(progress);
            UpdateRankings();
            return progress;
        }

        public void AdvanceTime(float dt)
        {
            if (IsRaceActive && dt > 0f)
            {
                RaceTime += dt;
            }
        }

        public void UpdateRacerPosition(int id, float normalizedT)
        {
            RacerProgress r = FindRacer(id);
            if (r == null || r.IsFinished)
            {
                return;
            }

            float t = VineRingSpline.Repeat01(normalizedT);
            float prevT = r.LastNormalizedT;

            // Detect crossing start line from behind (e.g. starting grid at t=0.985 -> 0.01)
            if (!r.HasStarted)
            {
                if (prevT > 0.8f && t < 0.2f)
                {
                    r.HasStarted = true;
                    r.HighestCheckpoint = 0;
                    r.CurrentLapStartTime = RaceTime;
                }
                else if (t >= 0.02f && t < 0.5f)
                {
                    r.HasStarted = true;
                }
                r.LastNormalizedT = t;
                UpdateRankings();
                return;
            }

            // Forward progression through sequential checkpoints: 1 (>=0.25), 2 (>=0.50), 3 (>=0.75)
            if (r.HighestCheckpoint == 0 && t >= 0.22f && t < 0.48f)
            {
                r.HighestCheckpoint = 1;
            }
            else if (r.HighestCheckpoint == 1 && t >= 0.48f && t < 0.74f)
            {
                r.HighestCheckpoint = 2;
            }
            else if (r.HighestCheckpoint == 2 && t >= 0.74f && t < 0.99f)
            {
                r.HighestCheckpoint = 3;
            }

            // Valid forward lap crossing: was near end (>0.80), now near start (<0.20), AND passed all 3 checkpoints
            bool crossedForward = prevT > 0.80f && t < 0.20f;
            if (crossedForward && r.HighestCheckpoint == 3)
            {
                float lapTime = RaceTime - r.CurrentLapStartTime;
                if (lapTime > 0.01f)
                {
                    r.LastLapTime = lapTime;
                    if (lapTime < r.BestLapTime)
                    {
                        r.BestLapTime = lapTime;
                    }
                }

                r.CompletedLaps++;
                r.HighestCheckpoint = 0;
                r.CurrentLapStartTime = RaceTime;

                if (r.CompletedLaps >= TotalLaps)
                {
                    r.IsFinished = true;
                    r.FinishTime = RaceTime;
                }
            }

            r.LastNormalizedT = t;
            UpdateRankings();
        }

        public RacerProgress FindRacer(int id)
        {
            for (int i = 0; i < _racers.Count; i++)
            {
                if (_racers[i].Id == id) return _racers[i];
            }
            return null;
        }

        private static int CompareRankings(RacerProgress a, RacerProgress b)
        {
            if (a.IsFinished && b.IsFinished)
            {
                return a.FinishTime.CompareTo(b.FinishTime);
            }
            if (a.IsFinished != b.IsFinished)
            {
                return a.IsFinished ? -1 : 1;
            }
            return b.TotalProgress.CompareTo(a.TotalProgress);
        }

        private void UpdateRankings()
        {
            int count = _sorted.Count;
            for (int i = 1; i < count; i++)
            {
                RacerProgress key = _sorted[i];
                int j = i - 1;
                while (j >= 0 && CompareRankings(_sorted[j], key) > 0)
                {
                    _sorted[j + 1] = _sorted[j];
                    j--;
                }
                _sorted[j + 1] = key;
            }

            for (int i = 0; i < count; i++)
            {
                _sorted[i].Rank = i + 1;
            }
        }
    }
}
