using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;

namespace AutoBlack
{
    internal sealed class WatchSession : IDisposable
    {
        internal const string NearbyRestoreReason = "Apple Watch 靠近";
        internal const string WaitingForNearbyReason = "Sunshine 串流结束，等待确认 Apple Watch 靠近";
        private const uint Continuous = 0x80000000;
        private const uint DisplayRequired = 0x00000002;
        private readonly string deviceFile;
        private readonly string reportFile;
        private readonly bool probe;
        private readonly RunLog log;
        private readonly ToolStripMenuItem status;
        private readonly ToolStripMenuItem pairItem;
        private readonly ToolStripMenuItem bindItem;
        private readonly StreamWriter report;
        private readonly ToolStripItem reportItem;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private WatchBluetooth bluetooth;
        private GattServiceProvider pairing;
        private TimeSpan pairingDeadline;
        private TimeSpan nextReport;
        private bool displayOn;
        private bool disposed;

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint flags);

        internal WatchBluetooth.Snapshot LastReading { get; private set; }
        internal bool WaitingForNearby { get; private set; }

        internal WatchSession(bool probe, ToolStripItemCollection items, RunLog log)
        {
            this.probe = probe;
            this.log = log;
            string directory = AutoBlackSettings.DataDirectory;
            Directory.CreateDirectory(directory);
            deviceFile = Path.Combine(directory, "watch-device.txt");
            reportFile = Path.Combine(directory, "watch-probe.csv");
            string id = File.Exists(deviceFile) ? File.ReadAllText(deviceFile).Trim() : "";
            bluetooth = new WatchBluetooth(id.Length == 0 ? null : id, probe);

            status = new ToolStripMenuItem("正在检查蓝牙") { Enabled = false };
            items.Add(status);
            pairItem = (ToolStripMenuItem)items.Add("配对 Apple Watch（2 分钟）", null, StartPairing);
            bindItem = (ToolStripMenuItem)items.Add("绑定已配对 Apple Watch…", null, BindDevice);
            if (probe)
            {
                report = new StreamWriter(reportFile, false) { AutoFlush = true };
                report.WriteLine("time,ble_packets,apple_packets,watch_packets,watch_address_changes,last_rssi_dbm,status");
                reportItem = items.Add("打开扫描记录", null, (sender, args) => Process.Start(new ProcessStartInfo(reportFile) { UseShellExecute = true }));
            }
        }

        internal string Poll(bool streamCoverEnded, out string restoreReason)
        {
            restoreReason = null;
            if (streamCoverEnded)
                WaitingForNearby = true;
            WatchBluetooth.Snapshot reading = bluetooth.Poll(streamCoverEnded);
            TimeSpan now = clock.Elapsed;
            if (pairing != null && (now >= pairingDeadline ||
                pairing.AdvertisementStatus == GattServiceProviderAdvertisementStatus.Aborted))
                StopPairing();

            if (!probe && (LastReading == null || LastReading.Status != reading.Status))
            {
                string sample = reading.SampleTime.HasValue ? string.Format(CultureInfo.InvariantCulture,
                    "，最近采样 {0} dBm（{1:HH:mm:ss.fff}）", reading.Signal, reading.SampleTime.Value) : "";
                log.Write("手表", reading.Status + sample);
            }
            LastReading = reading;
            string signal = reading.Signal.HasValue ? " (" + reading.Signal.Value + " dBm)" : "";
            string nextStatus = reading.Status + signal;
            if (pairing != null)
                nextStatus = "在手表的「设置 → 蓝牙」中选择本机";
            if (status.Text != nextStatus)
                status.Text = nextStatus;

            if (report != null && now >= nextReport)
            {
                nextReport = now + TimeSpan.FromSeconds(1);
                report.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:O},{1},{2},{3},{4},{5},{6}",
                    DateTimeOffset.Now, reading.Packets, reading.ApplePackets, reading.WatchPackets,
                    reading.AddressChanges, reading.Signal, reading.Status));
            }

            if (probe)
                return null;

            if (reading.IsNearby)
                WaitingForNearby = false;
            bool keepDisplayOn = !WaitingForNearby && (reading.KeepDisplayOn || pairing != null);
            if (displayOn != keepDisplayOn && SetThreadExecutionState(Continuous | (keepDisplayOn ? DisplayRequired : 0)) != 0)
                displayOn = keepDisplayOn;
            if (WaitingForNearby)
                return reading.CoverReason ?? WaitingForNearbyReason;
            string coverReason = pairing == null ? reading.CoverReason : null;
            if (coverReason == null)
                restoreReason = pairing != null ? "开始 Apple Watch 配对" :
                    reading.KeepDisplayOn ? NearbyRestoreReason :
                    "Apple Watch 蓝牙检测状态变化";
            return coverReason;
        }

        internal void Restore()
        {
            WaitingForNearby = false;
            bluetooth.Restore();
        }

        internal void SetThresholds(int near, int away)
        {
            bluetooth.SetThresholds(near, away);
        }

        private async void StartPairing(object sender, EventArgs args)
        {
            if (pairing != null)
            {
                StopPairing();
                return;
            }
            pairItem.Enabled = false;
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
                {
                    GattServiceProvider provider = await WatchPairing.Create(timeout.Token);
                    if (disposed)
                        return;
                    provider.StartAdvertising(new GattServiceProviderAdvertisingParameters
                    {
                        IsConnectable = true,
                        IsDiscoverable = true
                    });
                    pairing = provider;
                    pairingDeadline = clock.Elapsed + TimeSpan.FromMinutes(2);
                    pairItem.Text = "结束配对广播";
                }
            }
            catch (Exception error)
            {
                if (!disposed)
                    MessageBox.Show(error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!disposed)
                    pairItem.Enabled = true;
            }
        }

        private void StopPairing()
        {
            if (pairing == null)
                return;
            try
            {
                pairing.StopAdvertising();
            }
            finally
            {
                pairing = null;
                pairItem.Text = "配对 Apple Watch（2 分钟）";
            }
        }

        private async void BindDevice(object sender, EventArgs args)
        {
            bindItem.Enabled = false;
            try
            {
                DeviceInformationCollection paired;
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                    paired = await WatchBluetooth.GetPairedDevices(timeout.Token);
                if (disposed)
                    return;
                var devices = paired.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
                if (devices.Length == 0)
                {
                    MessageBox.Show("Windows 中没有已配对的 BLE 设备。", "AutoBlack");
                    return;
                }
                using (var picker = new Form { Text = "选择已配对的 Apple Watch", StartPosition = FormStartPosition.CenterScreen,
                    ClientSize = new System.Drawing.Size(430, 260), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false })
                using (var list = new ListBox { Dock = DockStyle.Fill, DisplayMember = "Name" })
                using (var confirm = new Button { Dock = DockStyle.Bottom, Text = "绑定", DialogResult = DialogResult.OK, Height = 34 })
                {
                    picker.Controls.Add(list);
                    picker.Controls.Add(confirm);
                    picker.AcceptButton = confirm;
                    list.Items.AddRange(devices);
                    list.SelectedIndex = Array.FindIndex(devices, device =>
                        device.Name.IndexOf("Watch", StringComparison.OrdinalIgnoreCase) >= 0);
                    confirm.Enabled = list.SelectedIndex >= 0;
                    list.SelectedIndexChanged += (s, e) => confirm.Enabled = list.SelectedIndex >= 0;
                    if (picker.ShowDialog() == DialogResult.OK && !disposed)
                    {
                        var selected = (DeviceInformation)list.SelectedItem;
                        File.WriteAllText(deviceFile, selected.Id);
                        bluetooth.Dispose();
                        bluetooth = new WatchBluetooth(selected.Id, probe);
                        LastReading = null;
                        StopPairing();
                    }
                }
            }
            catch (Exception error)
            {
                if (!disposed)
                    MessageBox.Show(error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!disposed)
                    bindItem.Enabled = true;
            }
        }

        public void Dispose()
        {
            disposed = true;
            if (displayOn)
                SetThreadExecutionState(Continuous);
            bluetooth.Dispose();
            StopPairing();
            if (report != null)
                report.Dispose();
            if (reportItem != null)
                reportItem.Dispose();
            status.Dispose();
            pairItem.Dispose();
            bindItem.Dispose();
        }
    }
}
