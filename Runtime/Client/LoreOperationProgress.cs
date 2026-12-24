#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Lore.Unity
{
    /// <summary>
    /// Immutable snapshot describing an in-flight or completed Lore VCS operation,
    /// including start time, end time, elapsed duration, and normalized progress [0..1].
    /// </summary>
    public sealed class LoreProgressSnapshot
    {
        public string OperationName { get; set; } = string.Empty;
        public string StatusText { get; set; } = string.Empty;
        public float Progress01 { get; set; }
        public DateTime StartTimeUtc { get; set; }
        public DateTime? EndTimeUtc { get; set; }
        public double ElapsedMs { get; set; }
        public bool IsCompleted { get; set; }
        public bool Succeeded { get; set; }
        public string? ErrorMessage { get; set; }

        public string StartTimeLocalFormatted => StartTimeUtc.ToLocalTime().ToString("HH:mm:ss");
        public string EndTimeLocalFormatted => EndTimeUtc.HasValue
            ? EndTimeUtc.Value.ToLocalTime().ToString("HH:mm:ss")
            : "Running...";

        public string ElapsedFormatted =>
            ElapsedMs < 1000.0
                ? $"{ElapsedMs:F0} ms"
                : $"{ElapsedMs / 1000.0:F2} s";
    }

    /// <summary>
    /// Thread-safe progress tracker that records start time, step updates, end time,
    /// elapsed duration, and a bounded history of recent operations for UI feedback.
    /// </summary>
    public sealed class LoreProgressTracker
    {
        private readonly object _gate = new object();
        private readonly List<LoreProgressSnapshot> _history = new List<LoreProgressSnapshot>();
        private readonly int _maxHistory;
        private Stopwatch? _activeStopwatch;
        private LoreProgressSnapshot? _current;

        public event Action<LoreProgressSnapshot>? OnProgressChanged;

        public LoreProgressTracker(int maxHistory = 20)
        {
            _maxHistory = Math.Max(1, maxHistory);
        }

        public LoreProgressSnapshot? Current
        {
            get
            {
                lock (_gate)
                {
                    if (_current == null) return null;
                    return Clone(_current, _current.IsCompleted ? _current.ElapsedMs : (_activeStopwatch?.Elapsed.TotalMilliseconds ?? 0));
                }
            }
        }

        public IReadOnlyList<LoreProgressSnapshot> History
        {
            get
            {
                lock (_gate)
                {
                    var copy = new List<LoreProgressSnapshot>(_history.Count);
                    for (var i = 0; i < _history.Count; i++)
                    {
                        copy.Add(Clone(_history[i], _history[i].ElapsedMs));
                    }
                    return copy;
                }
            }
        }

        public LoreProgressSnapshot Begin(string operationName, string initialStatus = "Starting...")
        {
            LoreProgressSnapshot snapshot;
            lock (_gate)
            {
                _activeStopwatch = Stopwatch.StartNew();
                _current = new LoreProgressSnapshot
                {
                    OperationName = operationName,
                    StatusText = initialStatus,
                    Progress01 = 0.05f,
                    StartTimeUtc = DateTime.UtcNow,
                    EndTimeUtc = null,
                    ElapsedMs = 0,
                    IsCompleted = false,
                    Succeeded = false
                };
                snapshot = Clone(_current, 0);
            }

            OnProgressChanged?.Invoke(snapshot);
            return snapshot;
        }

        public void Report(string statusText, float progress01)
        {
            LoreProgressSnapshot? snapshot = null;
            lock (_gate)
            {
                if (_current == null || _current.IsCompleted) return;
                _current.StatusText = statusText;
                _current.Progress01 = Math.Max(0f, Math.Min(1f, progress01));
                _current.ElapsedMs = _activeStopwatch?.Elapsed.TotalMilliseconds ?? 0;
                snapshot = Clone(_current, _current.ElapsedMs);
            }

            if (snapshot != null)
            {
                OnProgressChanged?.Invoke(snapshot);
            }
        }

        public LoreProgressSnapshot Complete(bool succeeded, string statusText, string? errorMessage = null)
        {
            LoreProgressSnapshot snapshot;
            lock (_gate)
            {
                _activeStopwatch?.Stop();
                var elapsed = _activeStopwatch?.Elapsed.TotalMilliseconds ?? 0;
                var now = DateTime.UtcNow;

                if (_current == null)
                {
                    _current = new LoreProgressSnapshot
                    {
                        OperationName = "Operation",
                        StartTimeUtc = now
                    };
                }

                _current.EndTimeUtc = now;
                _current.ElapsedMs = elapsed;
                _current.IsCompleted = true;
                _current.Succeeded = succeeded;
                _current.StatusText = statusText;
                _current.ErrorMessage = errorMessage;
                _current.Progress01 = 1f;

                snapshot = Clone(_current, elapsed);
                _history.Insert(0, snapshot);
                while (_history.Count > _maxHistory)
                {
                    _history.RemoveAt(_history.Count - 1);
                }
            }

            OnProgressChanged?.Invoke(snapshot);
            return snapshot;
        }

        private static LoreProgressSnapshot Clone(LoreProgressSnapshot s, double elapsedMs) =>
            new LoreProgressSnapshot
            {
                OperationName = s.OperationName,
                StatusText = s.StatusText,
                Progress01 = s.Progress01,
                StartTimeUtc = s.StartTimeUtc,
                EndTimeUtc = s.EndTimeUtc,
                ElapsedMs = elapsedMs,
                IsCompleted = s.IsCompleted,
                Succeeded = s.Succeeded,
                ErrorMessage = s.ErrorMessage
            };
    }
}
