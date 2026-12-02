using System;
using System.IO;
using Microsoft.Win32;

namespace AutoBlack
{
    internal static class AutoBlackSettings
    {
        internal const string RegistryPath = @"Software\AutoBlack";
        internal const int DefaultNear = -62;
        internal const int DefaultAway = -78;
        internal const int MinimumSignal = -126;
        internal const int MaximumSignal = 20;

        internal static string DataDirectory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoBlack"); }
        }

        internal static bool GetFlag(string name, bool fallback)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                object value = key == null ? null : key.GetValue(name);
                return value is int ? (int)value != 0 : fallback;
            }
        }

        internal static void SetFlag(string name, bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath))
                key.SetValue(name, enabled ? 1 : 0, RegistryValueKind.DWord);
        }

        internal static bool ValidSignals(int near, int away)
        {
            return near <= MaximumSignal && away >= MinimumSignal && near > away;
        }

        internal static void GetSignals(out int near, out int away)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                var saved = key == null ? null : key.GetValue("WatchSignalThresholds") as string[];
                if (saved != null && saved.Length == 2 && int.TryParse(saved[0], out near) &&
                    int.TryParse(saved[1], out away) && ValidSignals(near, away))
                    return;
            }
            near = DefaultNear;
            away = DefaultAway;
        }

        internal static void SetSignals(int near, int away)
        {
            if (!ValidSignals(near, away))
                throw new ArgumentException("靠近阈值必须高于离开阈值。");
            using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath))
                key.SetValue("WatchSignalThresholds", new[] { near.ToString(), away.ToString() }, RegistryValueKind.MultiString);
        }
    }
}
