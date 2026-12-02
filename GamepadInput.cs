using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AutoBlack
{
    internal sealed class GamepadInput
    {
        private const uint RawPreparsedData = 0x20000005;
        private const int HidSuccess = 0x00110000;
        private const int InputReport = 0;
        private const ushort ButtonPage = 9;

        private readonly byte[] descriptor;
        private readonly InputData[] data;
        private readonly Dictionary<int, Control> controls = new Dictionary<int, Control>();
        private readonly List<Control> buttons = new List<Control>();

        private GamepadInput(byte[] descriptor, uint maxData)
        {
            this.descriptor = descriptor;
            data = new InputData[maxData];
        }

        internal static GamepadInput Open(IntPtr device)
        {
            uint bytes = 0;
            if (GetRawInputDeviceInfo(device, RawPreparsedData, null, ref bytes) != 0 || bytes == 0)
                return null;

            var descriptor = new byte[bytes];
            if (GetRawInputDeviceInfo(device, RawPreparsedData, descriptor, ref bytes) == uint.MaxValue)
                return null;

            CollectionCaps collection;
            if (HidP_GetCaps(descriptor, out collection) != HidSuccess)
                return null;

            uint maxData = HidP_MaxDataListLength(InputReport, descriptor);
            if (maxData == 0)
                return null;

            var result = new GamepadInput(descriptor, maxData);
            result.AddButtons(collection.InputButtons);
            result.AddAxes(collection.InputValues);
            return result.controls.Count > 0 ? result : null;
        }

        internal bool HasActivity(IntPtr report, uint length)
        {
            uint count = (uint)data.Length;
            if (HidP_GetData(InputReport, data, ref count, descriptor, report, length) != HidSuccess)
                return false;

            byte reportId = Marshal.ReadByte(report);
            bool changed = false;
            for (int i = 0; i < count; i++)
            {
                Control control;
                if (!controls.TryGetValue(data[i].Index, out control) || control.ReportId != reportId)
                    continue;

                if (control.IsButton)
                    control.Pressed = true;
                else
                    changed |= control.Update(data[i].Value);
            }

            foreach (Control button in buttons)
            {
                if (button.ReportId != reportId)
                    continue;
                changed |= button.Update(button.Pressed ? 1u : 0u);
                button.Pressed = false;
            }
            return changed;
        }

        private void AddButtons(ushort count)
        {
            if (count == 0)
                return;
            var caps = new ButtonCaps[count];
            if (HidP_GetButtonCaps(InputReport, caps, ref count, descriptor) != HidSuccess)
                return;

            for (int i = 0; i < count; i++)
            {
                ButtonCaps cap = caps[i];
                if (cap.Page != ButtonPage)
                    continue;
                int last = cap.Range != 0 ? cap.IndexMax : cap.IndexMin;
                for (int index = cap.IndexMin; index <= last; index++)
                {
                    if (controls.ContainsKey(index))
                        continue;
                    var button = new Control { ReportId = cap.ReportId, IsButton = true, Threshold = 1, HasValue = true };
                    controls.Add(index, button);
                    buttons.Add(button);
                }
            }
        }

        private void AddAxes(ushort count)
        {
            if (count == 0)
                return;
            var caps = new ValueCaps[count];
            if (HidP_GetValueCaps(InputReport, caps, ref count, descriptor) != HidSuccess)
                return;

            for (int i = 0; i < count; i++)
            {
                ValueCaps cap = caps[i];
                if (cap.BitSize == 0 || cap.BitSize > 32)
                    continue;

                int last = cap.Range != 0 ? cap.IndexMax : cap.IndexMin;
                for (int index = cap.IndexMin; index <= last; index++)
                {
                    int usage = cap.UsageMin + index - cap.IndexMin;
                    if (controls.ContainsKey(index) || !IsGamepadAxis(cap.Page, usage))
                        continue;

                    bool hat = cap.Page == 1 && usage == 0x39;
                    // Some unsigned HID axes report their maximum as a sign-extended LONG.
                    long logicalMax = cap.LogicalMin < 0
                        ? cap.LogicalMax
                        : (uint)cap.LogicalMax & ((1L << cap.BitSize) - 1);
                    controls.Add(index, new Control
                    {
                        ReportId = cap.ReportId,
                        BitSize = cap.BitSize,
                        LogicalMin = cap.LogicalMin,
                        LogicalMax = logicalMax,
                        NullHat = hat && cap.HasNull != 0,
                        Threshold = hat ? 1 : Math.Max(1, (logicalMax - cap.LogicalMin) / 16)
                    });
                }
            }
        }

        private static bool IsGamepadAxis(int page, int usage)
        {
            return (page == 1 && usage >= 0x30 && usage <= 0x39) ||
                   (page == 2 && (usage == 0xBA || usage == 0xBB || usage == 0xC4 || usage == 0xC5));
        }

        private sealed class Control
        {
            internal byte ReportId;
            internal bool IsButton, Pressed, HasValue, NullHat;
            internal int BitSize, LogicalMin;
            internal long LogicalMax, Threshold;
            private long lastValue;

            internal bool Update(uint raw)
            {
                long value = raw;
                if (LogicalMin < 0)
                {
                    int shift = 32 - BitSize;
                    value = (int)(raw << shift) >> shift;
                }
                if (NullHat && (value < LogicalMin || value > LogicalMax))
                    value = (long)LogicalMax + 1;

                if (!HasValue)
                {
                    HasValue = true;
                    lastValue = value;
                    // A first report is a baseline, unless the hat is already directional.
                    return NullHat && value <= LogicalMax;
                }
                if (Math.Abs(value - lastValue) < Threshold)
                    return false;
                lastValue = value;
                return true;
            }
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct CollectionCaps
        {
            [FieldOffset(46)] public ushort InputButtons;
            [FieldOffset(48)] public ushort InputValues;
        }

        [StructLayout(LayoutKind.Explicit, Size = 72)]
        private struct ButtonCaps
        {
            [FieldOffset(0)] public ushort Page;
            [FieldOffset(2)] public byte ReportId;
            [FieldOffset(12)] public byte Range;
            [FieldOffset(68)] public ushort IndexMin;
            [FieldOffset(70)] public ushort IndexMax;
        }

        [StructLayout(LayoutKind.Explicit, Size = 72)]
        private struct ValueCaps
        {
            [FieldOffset(0)] public ushort Page;
            [FieldOffset(2)] public byte ReportId;
            [FieldOffset(12)] public byte Range;
            [FieldOffset(16)] public byte HasNull;
            [FieldOffset(18)] public ushort BitSize;
            [FieldOffset(40)] public int LogicalMin;
            [FieldOffset(44)] public int LogicalMax;
            [FieldOffset(56)] public ushort UsageMin;
            [FieldOffset(68)] public ushort IndexMin;
            [FieldOffset(70)] public ushort IndexMax;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct InputData
        {
            public ushort Index, Reserved;
            public uint Value;
        }

        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
        private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, [Out] byte[] data, ref uint size);

        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps([In] byte[] descriptor, out CollectionCaps caps);

        [DllImport("hid.dll")]
        private static extern uint HidP_MaxDataListLength(int reportType, [In] byte[] descriptor);

        [DllImport("hid.dll")]
        private static extern int HidP_GetButtonCaps(int reportType, [Out] ButtonCaps[] caps, ref ushort count, [In] byte[] descriptor);

        [DllImport("hid.dll")]
        private static extern int HidP_GetValueCaps(int reportType, [Out] ValueCaps[] caps, ref ushort count, [In] byte[] descriptor);

        [DllImport("hid.dll")]
        private static extern int HidP_GetData(int reportType, [Out] InputData[] data, ref uint count, [In] byte[] descriptor, IntPtr report, uint length);
    }
}
