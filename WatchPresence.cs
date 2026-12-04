using System;
using System.Globalization;

namespace AutoBlack
{
    internal enum WatchDistance
    {
        Unknown,
        Near,
        Away
    }

    internal sealed class WatchPresence
    {
        private int nearSignal = AutoBlackSettings.DefaultNear;
        private int awaySignal = AutoBlackSettings.DefaultAway;
        private static readonly TimeSpan NearDelay = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan AwayDelay = TimeSpan.FromSeconds(8);
        private static readonly TimeSpan SampleGap = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan StaleSignal = TimeSpan.FromSeconds(20);
        private TimeSpan? nearSince;
        private TimeSpan? weakSince;
        private TimeSpan? lastNear;
        private TimeSpan? lastKeep;
        private TimeSpan? lastWeak;
        private TimeSpan lastSampleTime;
        private string awayReason;
        private bool manualRestore;

        internal WatchDistance Distance { get; private set; }
        internal short? LastSignal { get; private set; }
        internal string CoverReason { get { return manualRestore ? null : awayReason; } }
        internal bool ShouldKeepDisplayOn { get { return Distance == WatchDistance.Near || manualRestore; } }

        internal void RecheckNearby()
        {
            nearSince = lastNear = null;
            if (Distance == WatchDistance.Near)
                Distance = WatchDistance.Unknown;
            manualRestore = false;
        }

        internal void SetThresholds(int near, int away, TimeSpan time)
        {
            if (near == nearSignal && away == awaySignal)
                return;
            nearSignal = near;
            awaySignal = away;
            nearSince = lastNear = weakSince = lastWeak = null;
            lastKeep = Distance == WatchDistance.Near ? (TimeSpan?)time : null;
        }

        internal void Sample(TimeSpan time, short signal)
        {
            lastSampleTime = time;
            LastSignal = signal;
            if (signal > awaySignal)
                lastKeep = time;

            if (signal >= nearSignal)
            {
                if (!lastNear.HasValue || time - lastNear.Value > SampleGap)
                    nearSince = time;
                lastNear = time;
                if (time - nearSince.Value >= NearDelay)
                {
                    Distance = WatchDistance.Near;
                    awayReason = null;
                    manualRestore = false;
                }
            }
            else
            {
                nearSince = lastNear = null;
            }

            if (signal <= awaySignal)
            {
                if (!lastWeak.HasValue || time - lastWeak.Value > SampleGap)
                    weakSince = time;
                lastWeak = time;
                if (Distance == WatchDistance.Near && time - weakSince.Value >= AwayDelay)
                {
                    Distance = WatchDistance.Away;
                    awayReason = string.Format(CultureInfo.InvariantCulture,
                        "Apple Watch 信号持续偏弱 {0:0.0} 秒（离开阈值 ≤ {1} dBm，最近采样 {2} dBm）",
                        (time - weakSince.Value).TotalSeconds, awaySignal, signal);
                }
            }
            else
            {
                weakSince = lastWeak = null;
            }
        }

        internal void Update(TimeSpan time)
        {
            if (Distance == WatchDistance.Near && lastKeep.HasValue && time - lastKeep.Value >= StaleSignal)
            {
                Distance = WatchDistance.Away;
                awayReason = string.Format(CultureInfo.InvariantCulture,
                    "Apple Watch 有效信号超时，{0:0.0} 秒未收到高于 {1} dBm 的信号（最近采样 {2} dBm，在判定前 {3:0.0} 秒）",
                    (time - lastKeep.Value).TotalSeconds, awaySignal, LastSignal, (time - lastSampleTime).TotalSeconds);
            }
        }

        internal void Restore()
        {
            if (Distance == WatchDistance.Away)
                manualRestore = true;
        }

        internal void Reset()
        {
            Distance = WatchDistance.Unknown;
            nearSince = lastNear = weakSince = lastWeak = lastKeep = null;
            LastSignal = null;
            awayReason = null;
            manualRestore = false;
        }
    }
}
