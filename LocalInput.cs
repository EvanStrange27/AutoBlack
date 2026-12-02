using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AutoBlack
{
    internal sealed class LocalInput : NativeWindow, IDisposable
    {
        internal const string RestoreShortcut = "键盘恢复快捷键（Ctrl+Alt+Shift+B）";
        private const int WmInput = 0x00FF;
        private const int WmInputDeviceChange = 0x00FE;
        private const int WmDisplayChange = 0x007E;
        private const int WmHotKey = 0x0312;
        private const uint RemoveDevice = 0x0001;
        private const uint InputSink = 0x0100;
        private const uint DeviceNotify = 0x2000;
        private const uint RawDataInput = 0x10000003;
        private const uint RawDeviceName = 0x20000007;
        private const uint RawMouse = 0;
        private const uint RawKeyboard = 1;
        private const uint RawHid = 2;
        private const uint HeaderSize32 = 16;
        private const uint HeaderSize64 = 24;
        private const int RestoreHotKey = 1;
        private const uint AltControlShiftNoRepeat = 0x4007;
        private readonly Dictionary<IntPtr, bool> localDevices = new Dictionary<IntPtr, bool>();
        private readonly Dictionary<IntPtr, GamepadInput> gamepads = new Dictionary<IntPtr, GamepadInput>();
        private readonly Dictionary<IntPtr, int> heldKeys = new Dictionary<IntPtr, int>();
        private readonly Action<string> activity;
        private readonly Action displayChanged;
        private readonly Action physicalRestore;
        private IntPtr buffer;
        private uint bufferSize = 64;
        private bool rawInputRegistered;

        internal LocalInput(Action<string> activity, Action displayChanged, Action physicalRestore)
        {
            this.activity = activity;
            this.displayChanged = displayChanged;
            this.physicalRestore = physicalRestore;
            buffer = Marshal.AllocHGlobal((int)bufferSize);

            try
            {
                CreateHandle(new CreateParams());
                if (!RegisterInput(InputSink | DeviceNotify, Handle, physicalRestore != null))
                    throw new Win32Exception();
                rawInputRegistered = true;

                if (physicalRestore == null && !RegisterHotKey(Handle, RestoreHotKey, AltControlShiftNoRepeat, (uint)Keys.B))
                    throw new Win32Exception();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        protected override void WndProc(ref Message message)
        {
            switch (message.Msg)
            {
                case WmInput:
                    string source = ReadActivitySource(message.LParam);
                    if (source != null)
                        activity(source);
                    break;
                case WmInputDeviceChange:
                    localDevices.Remove(message.LParam);
                    gamepads.Remove(message.LParam);
                    heldKeys.Remove(message.LParam);
                    break;
                case WmDisplayChange:
                    displayChanged();
                    break;
                case WmHotKey:
                    if (message.WParam.ToInt32() == RestoreHotKey)
                        activity(RestoreShortcut);
                    break;
            }

            base.WndProc(ref message);
        }

        private string ReadActivitySource(IntPtr input)
        {
            uint size = bufferSize;
            uint headerSize = IntPtr.Size == 8 ? HeaderSize64 : HeaderSize32;
            uint bytesRead = GetRawInputData(input, RawDataInput, buffer, ref size, headerSize);
            if (bytesRead == uint.MaxValue)
            {
                size = 0;
                if (GetRawInputData(input, RawDataInput, IntPtr.Zero, ref size, headerSize) != 0 || size <= bufferSize || size > int.MaxValue)
                    return null;
                buffer = Marshal.ReAllocHGlobal(buffer, new IntPtr((int)size));
                bufferSize = size;
                bytesRead = GetRawInputData(input, RawDataInput, buffer, ref size, headerSize);
            }
            if (bytesRead == uint.MaxValue || bytesRead < headerSize)
                return null;

            uint kind = (uint)Marshal.ReadInt32(buffer);
            int data = (int)headerSize;
            IntPtr device = Marshal.ReadIntPtr(buffer, 8);
            if (device == IntPtr.Zero)
                return null;

            if (kind == RawHid && bytesRead >= headerSize + 8)
                return HasGamepadActivity(device, data, bytesRead - headerSize - 8) ? "本机手柄输入" : null;

            if (kind == RawMouse && bytesRead >= headerSize + 24)
            {
                const int ButtonDownOrWheel = 0x0D55;
                int flags = Marshal.ReadInt16(buffer, data + 4);
                if ((flags & ButtonDownOrWheel) == 0 && Marshal.ReadInt32(buffer, data + 12) == 0 && Marshal.ReadInt32(buffer, data + 16) == 0)
                    return null;
                return IsLocalKeyboardOrMouse(device) ? "本机鼠标输入" : null;
            }
            else if (kind == RawKeyboard && bytesRead >= headerSize + 16)
            {
                if (physicalRestore != null && CheckRestoreChord(device, data))
                    return null;
                const int KeyRelease = 1;
                int flags = Marshal.ReadInt16(buffer, data + 2);
                int key = Marshal.ReadInt16(buffer, data + 6);
                if ((flags & KeyRelease) != 0 || key == 0 || key == 255)
                    return null;
                return IsLocalKeyboardOrMouse(device) ? "本机键盘输入" : null;
            }

            return null;
        }

        private bool IsLocalKeyboardOrMouse(IntPtr device)
        {
            bool local;
            if (!localDevices.TryGetValue(device, out local))
            {
                local = IsPhysicalDevice(device);
                localDevices.Add(device, local);
            }
            return local;
        }

        private bool CheckRestoreChord(IntPtr device, int data)
        {
            int flags = Marshal.ReadInt16(buffer, data + 2);
            int scan = Marshal.ReadInt16(buffer, data);
            var key = (Keys)Marshal.ReadInt16(buffer, data + 6);
            int bit;
            switch (key)
            {
                case Keys.ControlKey: bit = (flags & 2) == 0 ? 1 : 2; break;
                case Keys.LControlKey: bit = 1; break;
                case Keys.RControlKey: bit = 2; break;
                case Keys.Menu: bit = (flags & 2) == 0 ? 4 : 8; break;
                case Keys.LMenu: bit = 4; break;
                case Keys.RMenu: bit = 8; break;
                case Keys.ShiftKey:
                    if ((flags & 2) != 0)
                        return false;
                    bit = scan == 0x36 ? 32 : 16;
                    break;
                case Keys.LShiftKey: bit = 16; break;
                case Keys.RShiftKey: bit = 32; break;
                case Keys.B: bit = 64; break;
                default: return false;
            }
            if (!IsLocalKeyboardOrMouse(device))
                return false;

            int previous;
            heldKeys.TryGetValue(device, out previous);
            int current = (flags & 1) == 0 ? previous | bit : previous & ~bit;
            heldKeys[device] = current;
            if (HasRestoreChord(current) && !HasRestoreChord(previous))
            {
                physicalRestore();
                return true;
            }
            return false;
        }

        private static bool HasRestoreChord(int keys)
        {
            return (keys & 3) != 0 && (keys & 12) != 0 && (keys & 48) != 0 && (keys & 64) != 0;
        }

        private bool HasGamepadActivity(IntPtr device, int data, uint payloadLength)
        {
            uint reportSize = (uint)Marshal.ReadInt32(buffer, data);
            uint count = (uint)Marshal.ReadInt32(buffer, data + 4);
            if (reportSize == 0 || count == 0 || (ulong)reportSize * count > payloadLength)
                return false;

            GamepadInput gamepad;
            if (!gamepads.TryGetValue(device, out gamepad))
            {
                gamepad = IsPhysicalDevice(device) ? GamepadInput.Open(device) : null;
                gamepads.Add(device, gamepad);
            }
            if (gamepad == null)
                return false;

            bool active = false;
            IntPtr report = IntPtr.Add(buffer, data + 8);
            for (uint index = 0; index < count; index++)
            {
                active |= gamepad.HasActivity(report, reportSize);
                report = IntPtr.Add(report, (int)reportSize);
            }
            return active;
        }

        private static bool IsPhysicalDevice(IntPtr device)
        {
            uint size = 0;
            if (GetRawInputDeviceInfo(device, RawDeviceName, null, ref size) == uint.MaxValue || size == 0)
                return false;

            var name = new StringBuilder((int)size);
            if (GetRawInputDeviceInfo(device, RawDeviceName, name, ref size) == uint.MaxValue)
                return false;

            string path = name.ToString();
            int interfaceSuffix = path.LastIndexOf("#{", StringComparison.Ordinal);
            if (interfaceSuffix <= 4 || (!path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\??\", StringComparison.Ordinal)))
                return false;

            string instanceId = path.Substring(4, interfaceSuffix - 4).Replace('#', '\\');
            uint node;
            if (CM_Locate_DevNode(out node, instanceId, 0) != 0)
                return false;

            var id = new StringBuilder(200);
            for (int depth = 0; depth < 32; depth++)
            {
                if (CM_Get_Device_ID(node, id, id.Capacity, 0) != 0)
                    return false;
                string current = id.ToString();
                if (HasBus(current, "ROOT") || HasBus(current, "SWD") || HasBus(current, "VHF") ||
                    HasBus(current, "RDPBUS") || HasBus(current, "UMB"))
                    return false;
                if (HasBus(current, "PCI") || HasBus(current, "ACPI"))
                    return true;
                if (CM_Get_Parent(out node, node, 0) != 0)
                    break;
            }
            return false;
        }

        private static bool HasBus(string id, string bus)
        {
            return id.StartsWith(bus + "\\", StringComparison.OrdinalIgnoreCase);
        }

        public void Dispose()
        {
            if (rawInputRegistered)
            {
                RegisterInput(RemoveDevice, IntPtr.Zero, physicalRestore != null);
                rawInputRegistered = false;
            }
            if (Handle != IntPtr.Zero)
            {
                if (physicalRestore == null)
                    UnregisterHotKey(Handle, RestoreHotKey);
                DestroyHandle();
            }
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
                buffer = IntPtr.Zero;
            }
        }

        private static bool RegisterInput(uint flags, IntPtr target, bool keyboardOnly)
        {
            var keyboard = new RawInputDevice { Page = 1, Usage = 6, Flags = flags, Target = target };
            if (keyboardOnly)
                return RegisterRawInputDevices(new[] { keyboard }, 1, (uint)Marshal.SizeOf(typeof(RawInputDevice)));

            var devices = new[]
            {
                new RawInputDevice { Page = 1, Usage = 2, Flags = flags, Target = target },
                new RawInputDevice { Page = 1, Usage = 4, Flags = flags, Target = target },
                new RawInputDevice { Page = 1, Usage = 5, Flags = flags, Target = target },
                keyboard
            };
            return RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(RawInputDevice)));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RawInputDevice
        {
            public ushort Page, Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint deviceSize);

        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint headerSize);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, StringBuilder data, ref uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Locate_DevNode(out uint node, string instanceId, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_ID(uint node, StringBuilder instanceId, int length, uint flags);

        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
    }
}
