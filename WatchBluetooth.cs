using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace AutoBlack
{
    internal sealed class WatchBluetooth : IDisposable
    {
        private const string DeviceAddress = "System.Devices.Aep.DeviceAddress";
        private readonly object gate = new object();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly WatchPresence presence = new WatchPresence();
        private readonly Dictionary<ulong, Match> resolutions = new Dictionary<ulong, Match>();
        private readonly string deviceId;
        private readonly bool probe;
        private BluetoothLEAdvertisementWatcher watcher;
        private Task<Hardware> hardwareCheck;
        private Hardware hardware = new Hardware("正在检查蓝牙");
        private TimeSpan nextHardwareCheck;
        private TimeSpan nextScanStart;
        private TimeSpan scanDeadline;
        private TimeSpan lastPoll;
        private int pendingResolutions;
        private long packets, applePackets, watchPackets, addressChanges;
        private ulong? lastWatchAddress;
        private DateTimeOffset? lastSample;

        internal WatchBluetooth(string deviceId, bool probe)
        {
            this.deviceId = deviceId;
            this.probe = probe;
            int near, away;
            AutoBlackSettings.GetSignals(out near, out away);
            SetThresholds(near, away);
        }

        internal void SetThresholds(int near, int away)
        {
            lock (gate)
                presence.SetThresholds(near, away, clock.Elapsed);
        }

        internal static Task<DeviceInformationCollection> GetPairedDevices(CancellationToken token)
        {
            return DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
                new[] { DeviceAddress }).AsTask(token);
        }

        internal Snapshot Poll(bool recheckNearby)
        {
            lock (gate)
            {
                if (recheckNearby)
                    presence.RecheckNearby();
                TimeSpan now = clock.Elapsed;
                if (now - lastPoll > TimeSpan.FromSeconds(5))
                {
                    StopScan();
                    hardware = new Hardware("正在检查蓝牙");
                    hardwareCheck = null;
                    nextHardwareCheck = now;
                    nextScanStart = now;
                }
                lastPoll = now;

                if (hardwareCheck != null && hardwareCheck.IsCompleted)
                {
                    Hardware result = hardwareCheck.GetAwaiter().GetResult();
                    if (hardware.RadioOn != result.RadioOn || hardware.Paired != result.Paired)
                        StopScan();
                    hardware = result;
                    hardwareCheck = null;
                    nextHardwareCheck = now + TimeSpan.FromSeconds(3);
                }
                if (hardwareCheck == null && now >= nextHardwareCheck)
                    hardwareCheck = Task.Run(() => CheckHardware());

                if (watcher != null)
                {
                    BluetoothLEAdvertisementWatcherStatus state = watcher.Status;
                    if (state == BluetoothLEAdvertisementWatcherStatus.Aborted ||
                        state == BluetoothLEAdvertisementWatcherStatus.Stopped ||
                        (state != BluetoothLEAdvertisementWatcherStatus.Started && now >= scanDeadline))
                        StopScan();
                }
                if (hardware.RadioOn && watcher == null && now >= nextScanStart)
                {
                    nextScanStart = now + TimeSpan.FromSeconds(5);
                    scanDeadline = nextScanStart;
                    StartScan();
                }

                presence.Update(now);
                string status = hardware.Status;
                if (hardware.RadioOn)
                {
                    status = watcher == null || watcher.Status != BluetoothLEAdvertisementWatcherStatus.Started ? "等待 BLE 扫描" :
                        deviceId == null ? "等待绑定手表" :
                        !hardware.Paired ? "找不到已配对的手表" :
                        presence.Distance == WatchDistance.Near ? "手表在附近" :
                        presence.CoverReason != null ? "手表已离开" :
                        presence.ShouldKeepDisplayOn ? "已手动恢复，等待手表回来" : "等待手表靠近";
                }
                return new Snapshot(status, presence, packets, applePackets, watchPackets, addressChanges, lastSample);
            }
        }

        internal void Restore()
        {
            lock (gate)
                presence.Restore();
        }

        private async Task<Hardware> CheckHardware()
        {
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                {
                    BluetoothAdapter adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(timeout.Token).ConfigureAwait(false);
                    if (adapter == null || !adapter.IsLowEnergySupported)
                        return new Hardware("找不到支持 BLE 的蓝牙适配器");
                    Radio radio = await adapter.GetRadioAsync().AsTask(timeout.Token).ConfigureAwait(false);
                    if (radio == null || radio.State != RadioState.On)
                        return new Hardware("蓝牙已关闭或不可用");

                    ulong? address = null;
                    bool isPaired = false;
                    if (deviceId != null)
                    {
                        DeviceInformationCollection paired = await GetPairedDevices(timeout.Token).ConfigureAwait(false);
                        DeviceInformation device = paired.FirstOrDefault(item =>
                            string.Equals(item.Id, deviceId, StringComparison.OrdinalIgnoreCase));
                        isPaired = device != null;
                        object value;
                        ulong parsed;
                        if (device != null && device.Properties.TryGetValue(DeviceAddress, out value) && value is string &&
                            ulong.TryParse(((string)value).Replace(":", "").Replace("-", ""), NumberStyles.HexNumber,
                                CultureInfo.InvariantCulture, out parsed) && parsed != 0)
                            address = parsed;
                    }
                    return new Hardware("BLE 可用", true, isPaired, address);
                }
            }
            catch (Exception error)
            {
                return new Hardware("蓝牙检查失败 (" + error.GetType().Name + ")");
            }
        }

        private void StartScan()
        {
            try
            {
                watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
                watcher.Received += OnPacket;
                watcher.Start();
            }
            catch (Exception)
            {
                StopScan();
            }
        }

        private void StopScan()
        {
            BluetoothLEAdvertisementWatcher previous = watcher;
            watcher = null;
            presence.Reset();
            lastSample = null;
            resolutions.Clear();
            if (previous != null)
            {
                previous.Received -= OnPacket;
                previous.Stop();
            }
        }

        private void OnPacket(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs packet)
        {
            short signal = packet.RawSignalStrengthInDBm;
            ulong address = packet.BluetoothAddress;
            BluetoothAddressType addressType = packet.BluetoothAddressType;
            bool apple = packet.Advertisement.ManufacturerData.Any(data => data.CompanyId == 0x004c);
            lock (gate)
            {
                if (watcher != sender)
                    return;
                if (probe)
                {
                    packets++;
                    if (apple)
                        applePackets++;
                }
                if (!hardware.Paired || address == 0 || signal < -126 || signal > 20)
                    return;

                if (hardware.Address == address)
                {
                    Observe(address, signal);
                    return;
                }
                if (!apple)
                    return;

                Match known;
                if (resolutions.TryGetValue(address, out known) && clock.Elapsed < known.Expires)
                {
                    if (known.Selected)
                        Observe(address, signal);
                    return;
                }
                if (pendingResolutions >= 4)
                    return;
                if (resolutions.Count >= 512)
                    resolutions.Clear();
                resolutions[address] = new Match(false, clock.Elapsed + TimeSpan.FromSeconds(4));
                pendingResolutions++;
            }
            Resolve(sender, address, addressType);
        }

        private async void Resolve(BluetoothLEAdvertisementWatcher sender, ulong address, BluetoothAddressType addressType)
        {
            bool selected = false;
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                using (BluetoothLEDevice device = await BluetoothLEDevice.FromBluetoothAddressAsync(address, addressType)
                    .AsTask(timeout.Token).ConfigureAwait(false))
                {
                    selected = device != null && device.DeviceInformation.Pairing.IsPaired &&
                        string.Equals(device.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception)
            {
                // WinRT may not resolve private addresses on every adapter.
            }
            finally
            {
                lock (gate)
                {
                    pendingResolutions--;
                    if (watcher == sender)
                        resolutions[address] = new Match(selected, clock.Elapsed + TimeSpan.FromSeconds(selected ? 120 : 12));
                }
            }
        }

        private void Observe(ulong address, short signal)
        {
            if (lastWatchAddress.HasValue && lastWatchAddress.Value != address)
                addressChanges++;
            lastWatchAddress = address;
            watchPackets++;
            lastSample = DateTimeOffset.Now;
            presence.Sample(clock.Elapsed, signal);
        }

        public void Dispose()
        {
            lock (gate)
                StopScan();
        }

        private sealed class Hardware
        {
            internal readonly string Status;
            internal readonly bool RadioOn;
            internal readonly bool Paired;
            internal readonly ulong? Address;

            internal Hardware(string status, bool radioOn = false, bool paired = false, ulong? address = null)
            {
                Status = status;
                RadioOn = radioOn;
                Paired = paired;
                Address = address;
            }
        }

        private struct Match
        {
            internal readonly bool Selected;
            internal readonly TimeSpan Expires;

            internal Match(bool selected, TimeSpan expires)
            {
                Selected = selected;
                Expires = expires;
            }
        }

        internal sealed class Snapshot
        {
            internal readonly string Status;
            internal readonly string CoverReason;
            internal readonly bool KeepDisplayOn;
            internal readonly bool IsNearby;
            internal readonly long Packets, ApplePackets, WatchPackets, AddressChanges;
            internal readonly short? Signal;
            internal readonly DateTimeOffset? SampleTime;

            internal Snapshot(string status, WatchPresence presence, long packets, long applePackets,
                long watchPackets, long addressChanges, DateTimeOffset? sampleTime)
            {
                Status = status;
                CoverReason = presence.CoverReason;
                KeepDisplayOn = presence.ShouldKeepDisplayOn;
                IsNearby = presence.Distance == WatchDistance.Near;
                Packets = packets;
                ApplePackets = applePackets;
                WatchPackets = watchPackets;
                AddressChanges = addressChanges;
                Signal = presence.LastSignal;
                SampleTime = sampleTime;
            }
        }
    }
}
