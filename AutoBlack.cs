using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace AutoBlack
{
    public static class Program
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

        public static void Run(int idleSeconds, string imagePath, int previewSeconds, string sunshineLogPath, string iconPath = null)
        {
            Run(idleSeconds, imagePath, previewSeconds, sunshineLogPath, false, false, iconPath);
        }

        internal static void Run(int idleSeconds, string imagePath, int previewSeconds, string sunshineLogPath,
            bool watchPresence, bool watchProbe, string iconPath = null)
        {
            bool firstInstance;
            using (var instance = new Mutex(false, @"Local\AutoBlack", out firstInstance))
            {
                if (!firstInstance)
                    throw new InvalidOperationException("AutoBlack 已在托盘运行。");

                IntPtr previousContext = SetThreadDpiAwarenessContext(new IntPtr(-4));
                if (previousContext == IntPtr.Zero)
                    throw new Win32Exception();

                try
                {
                    using (Bitmap image = LoadImage(imagePath))
                    using (Icon displayOnIcon = LoadTrayIcon(iconPath, "DisplayOn.ico"))
                    using (Icon blackIcon = LoadTrayIcon(null, "AutoBlack.ico"))
                    using (var app = new OverlayApplication(idleSeconds, image, previewSeconds, sunshineLogPath,
                        displayOnIcon, blackIcon, watchPresence, watchProbe))
                    {
                        Application.Run(app);
                    }
                }
                finally
                {
                    SetThreadDpiAwarenessContext(previousContext);
                }
            }
        }

        private static Bitmap LoadImage(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;

            using (Image image = Image.FromFile(path))
                return new Bitmap(image);
        }

        private static Icon LoadTrayIcon(string path, string resourceName)
        {
            Size size = SystemInformation.SmallIconSize;
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                return new Icon(path, size);

            using (Stream resource = typeof(Program).Assembly.GetManifestResourceStream(resourceName))
                return resource == null ? (Icon)SystemIcons.Application.Clone() : new Icon(resource, size);
        }
    }

    internal sealed class OverlayApplication : ApplicationContext
    {
        private const string StreamingCoverReason = "Moonlight 客户端已连接 Sunshine 串流";
        private const string PreviewCoverReason = "预览遮罩";
        private readonly RunLog log = new RunLog(Path.Combine(AutoBlackSettings.DataDirectory, "logs"));
        private readonly List<CoverWindow> covers = new List<CoverWindow>();
        private readonly Stopwatch idle = Stopwatch.StartNew();
        private readonly Stopwatch coveredFor = new Stopwatch();
        private readonly EventWaitHandle updateExit;
        private readonly int idleSeconds;
        private readonly int previewSeconds;
        private readonly Bitmap image;
        private readonly Timer timer;
        private readonly LocalInput input;
        private readonly ContextMenuStrip menu;
        private readonly NotifyIcon tray;
        private readonly Icon displayOnIcon, blackIcon;
        private readonly SunshineSessionLog sunshine;
        private WatchSession watch;
        private readonly BarkNotifications bark;
        private readonly ToolStripMenuItem watchMenu;
        private bool manualCoverRequested;
        private string idleCoverReason;
        private bool editingThresholds;
        private bool layoutChanged;
        private bool wasStreaming;
        private bool sunshineEnabled;
        private bool sunshineCover;
        private bool watchPollFailed;
        private bool disposed;

        internal OverlayApplication(int idleSeconds, Bitmap image, int previewSeconds, string sunshineLogPath,
            Icon displayOnIcon, Icon blackIcon, bool watchPresence, bool watchProbe)
        {
            this.idleSeconds = idleSeconds;
            this.image = image;
            this.previewSeconds = previewSeconds;
            this.displayOnIcon = displayOnIcon;
            this.blackIcon = blackIcon;

            if (previewSeconds == 0 && !watchProbe)
            {
                string logPath = sunshineLogPath ?? SunshineSessionLog.FindDefaultPath();
                if (!string.IsNullOrEmpty(logPath))
                    sunshine = new SunshineSessionLog(logPath);
            }

            if (!watchProbe)
                input = new LocalInput(OnActivity, () => layoutChanged = true,
                    previewSeconds == 0 ? (Action)(() => RestoreManually(LocalInput.RestoreShortcut)) : null);
            timer = new Timer { Interval = 250 };
            timer.Tick += OnTick;
            using (var self = Process.GetCurrentProcess())
                updateExit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AutoBlack.UpdateExit." + self.Id);

            try
            {
                if (previewSeconds > 0)
                {
                    log.Write("启动", "预览模式，时长 " + previewSeconds + " 秒");
                    ShowCovers(PreviewCoverReason);
                    idle.Restart();
                }
                else
                {
                    menu = new ContextMenuStrip();
                    if (watchProbe)
                        watch = new WatchSession(true, menu.Items, log);
                    else
                    {
                        bool hasWatch = File.Exists(Path.Combine(AutoBlackSettings.DataDirectory, "watch-device.txt"));
                        bool defaultWatch = watchPresence || (hasWatch && sunshineLogPath == null && image == null && idleSeconds == 180);
                        bool watchEnabled = AutoBlackSettings.GetFlag("WatchEnabled", defaultWatch);
                        AddSwitch("Apple Watch 在场检测", "WatchEnabled", watchEnabled, SetWatchEnabled);
                        watchMenu = new ToolStripMenuItem("Apple Watch 设置");
                        menu.Items.Add(watchMenu);
                        watchMenu.DropDownItems.Add("信号阈值…", null, (sender, args) => EditThresholds());
                        AddDisplayCommands();
                        if (sunshine != null)
                        {
                            sunshineEnabled = AutoBlackSettings.GetFlag("SunshineAutoCover", true);
                            AddSwitch("Moonlight 串流时自动黑屏", "SunshineAutoCover", sunshineEnabled, enabled =>
                            {
                                sunshineEnabled = enabled;
                                wasStreaming = sunshineCover = false;
                            });
                        }
                        bark = new BarkNotifications(log);
                        bark.Enabled = AutoBlackSettings.GetFlag("BarkEnabled", bark.IsConfigured);
                        AddSwitch("Bark 通知", "BarkEnabled", bark.Enabled, enabled => bark.Enabled = enabled);
                        menu.Items.Add("Bark 分组…", null, (sender, args) => bark.EditGroup());
                        SetWatchEnabled(watchEnabled);
                    }
                    LogStart(watchProbe);
                    menu.Items.Add("打开日志文件夹", null, (sender, args) => OpenLogDirectory());
                    menu.Items.Add("检查更新…", null, (sender, args) => UpdateLauncher.Check());
                    menu.Items.Add("退出", null, (sender, args) => ExitThread());
                    tray = new NotifyIcon
                    {
                        Icon = displayOnIcon,
                        Text = watchProbe ? "AutoBlack · Apple Watch 扫描" :
                            watch != null ? "AutoBlack · Apple Watch" :
                            sunshine == null ? "AutoBlack" : "AutoBlack · Sunshine",
                        ContextMenuStrip = menu,
                        Visible = true
                    };
                }
                timer.Start();
            }
            catch (Exception error)
            {
                log.Write("错误", "AutoBlack 初始化失败（" + error.GetType().Name + "）");
                Dispose();
                throw;
            }
        }

        private void LogStart(bool watchProbe)
        {
            string mode = idleSeconds > 0 ? "本机无输入 " + idleSeconds + " 秒后遮罩" : "手动遮罩";
            if (watch != null)
            {
                int near, away;
                AutoBlackSettings.GetSignals(out near, out away);
                mode = (watchProbe ? "Apple Watch 扫描" : "Apple Watch 在场检测") +
                    string.Format(CultureInfo.InvariantCulture, "（靠近 ≥ {0} dBm，离开 ≤ {1} dBm）", near, away);
            }
            log.Write("启动", mode + "，Moonlight 串流遮罩" + (sunshineEnabled ? "开启" : "关闭") +
                "，Bark 通知" + (bark != null && bark.Enabled && bark.IsConfigured ? "开启" : "关闭"));
        }

        private void OpenLogDirectory()
        {
            try
            {
                Process.Start(new ProcessStartInfo(log.DirectoryPath) { UseShellExecute = true });
            }
            catch (Win32Exception error)
            {
                MessageBox.Show(error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void AddSwitch(string label, string setting, bool initial, Action<bool> change)
        {
            var item = new ToolStripMenuItem(label) { Checked = initial };
            item.Click += (sender, args) =>
            {
                bool enabled = !item.Checked;
                try
                {
                    AutoBlackSettings.SetFlag(setting, enabled);
                    change(enabled);
                    item.Checked = enabled;
                    log.Write("设置", label + (enabled ? "已开启" : "已关闭"));
                }
                catch (Exception error)
                {
                    MessageBox.Show(error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            menu.Items.Add(item);
        }

        private void AddDisplayCommands()
        {
            menu.Items.Add("立即黑屏", null, (sender, args) =>
            {
                manualCoverRequested = true;
                ApplyCover(null, null);
            });
            menu.Items.Add("恢复显示", null, (sender, args) => RestoreManually("托盘菜单恢复显示"));
        }

        private void SetWatchEnabled(bool enabled)
        {
            if (enabled && watch == null)
                watch = new WatchSession(false, watchMenu.DropDownItems, log);
            else if (!enabled && watch != null)
            {
                watch.Dispose();
                watch = null;
            }
            if (tray != null)
                tray.Text = enabled ? "AutoBlack · Apple Watch" : sunshine == null ? "AutoBlack" : "AutoBlack · Sunshine";
            if (!manualCoverRequested)
                RestoreManually("切换 Apple Watch 在场检测");
        }

        private void EditThresholds()
        {
            int near, away;
            AutoBlackSettings.GetSignals(out near, out away);
            using (var dialog = new Form { Text = "手表信号阈值", ClientSize = new Size(390, 163),
                StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Font })
            using (var sample = new Label { AutoSize = true, Location = new Point(12, 13) })
            using (var nearby = SignalField(near, 43))
            using (var distant = SignalField(away, 78))
            using (var save = new Button { Text = "保存", DialogResult = DialogResult.OK, Location = new Point(217, 121) })
            using (var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(303, 121) })
            using (var refresh = new Timer { Interval = 500 })
            {
                Action updateSample = () =>
                {
                    var reading = watch == null ? null : watch.LastReading;
                    sample.Text = reading == null || !reading.SampleTime.HasValue ? "最近采样：暂无" :
                        string.Format("最近采样：{0} dBm，{1:HH:mm:ss}", reading.Signal, reading.SampleTime.Value);
                };
                refresh.Tick += (sender, args) => updateSample();
                dialog.Controls.AddRange(new Control[] { sample,
                    new Label { Text = "靠近阈值（dBm）", Location = new Point(12, 45), AutoSize = true }, nearby,
                    new Label { Text = "离开阈值（dBm）", Location = new Point(12, 80), AutoSize = true }, distant,
                    save, cancel });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                dialog.FormClosing += (sender, args) =>
                {
                    if (dialog.DialogResult != DialogResult.OK)
                        return;
                    try
                    {
                        AutoBlackSettings.SetSignals((int)nearby.Value, (int)distant.Value);
                        if (watch != null)
                            watch.SetThresholds((int)nearby.Value, (int)distant.Value);
                        log.Write("设置", string.Format(CultureInfo.InvariantCulture,
                            "Apple Watch 靠近阈值 {0} dBm，离开阈值 {1} dBm", nearby.Value, distant.Value));
                    }
                    catch (Exception error)
                    {
                        args.Cancel = true;
                        MessageBox.Show(dialog, error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                };
                editingThresholds = true;
                try
                {
                    updateSample();
                    refresh.Start();
                    dialog.ShowDialog();
                }
                finally { editingThresholds = false; }
            }
        }

        private static NumericUpDown SignalField(int value, int top)
        {
            return new NumericUpDown { Minimum = AutoBlackSettings.MinimumSignal, Maximum = AutoBlackSettings.MaximumSignal,
                Value = value, Location = new Point(155, top), Width = 86 };
        }

        private void OnTick(object sender, EventArgs args)
        {
            if (updateExit.WaitOne(0) && !coveredFor.IsRunning && !editingThresholds &&
                (Form.ActiveForm == null || !Form.ActiveForm.Modal))
            {
                ExitThread();
                return;
            }
            if (previewSeconds > 0 && idle.Elapsed.TotalSeconds >= previewSeconds)
            {
                RestoreDisplay("预览时间结束");
                ExitThread();
                return;
            }

            string sunshineRestoreReason = null;
            bool streamCoverEnded = false;
            if (sunshineEnabled)
            {
                bool clientConnected;
                bool streaming = sunshine.Read(out clientConnected);
                if (!streaming)
                {
                    streamCoverEnded = sunshineCover;
                    sunshineCover = false;
                }
                else if (!wasStreaming || clientConnected)
                {
                    sunshineCover = true;
                    log.Write("串流", StreamingCoverReason);
                }

                if (wasStreaming && !streaming)
                {
                    sunshineRestoreReason = "Sunshine 串流结束";
                    log.Write("串流", sunshineRestoreReason);
                }
                wasStreaming = streaming;
            }

            if (watch != null)
            {
                string coverReason;
                string restoreReason;
                try
                {
                    coverReason = watch.Poll(streamCoverEnded, out restoreReason);
                    watchPollFailed = false;
                }
                catch (Exception error)
                {
                    if (!watchPollFailed)
                        log.Write("错误", "Apple Watch 检测出错（" + error.GetType().Name + "）");
                    watchPollFailed = true;
                    if (manualCoverRequested || sunshineCover || watch.WaitingForNearby)
                    {
                        ApplyCover(watch.WaitingForNearby ? WatchSession.WaitingForNearbyReason : null, null);
                        return;
                    }
                    RestoreDisplay("Apple Watch 检测出错");
                    ExitThread();
                    MessageBox.Show(error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                ApplyCover(coverReason, sunshineRestoreReason ?? restoreReason);
                return;
            }

            if (previewSeconds != 0)
            {
                if (layoutChanged && covers.Count > 0)
                {
                    layoutChanged = false;
                    ShowCoversOrReport(PreviewCoverReason);
                }
                return;
            }

            if (idleCoverReason == null && idleSeconds > 0 && idle.Elapsed.TotalSeconds >= idleSeconds)
                idleCoverReason = "本机无输入已达到 " + idleSeconds + " 秒";
            ApplyCover(idleCoverReason, sunshineRestoreReason);
        }

        private void ApplyCover(string coverReason, string restoreReason)
        {
            bool rebuild = layoutChanged;
            layoutChanged = false;
            if (manualCoverRequested)
                coverReason = "托盘菜单「立即黑屏」";
            bool showThresholds = editingThresholds && !manualCoverRequested && !sunshineCover &&
                (watch == null || !watch.WaitingForNearby);
            if (showThresholds || (coverReason == null && !sunshineCover))
            {
                RestoreDisplay(showThresholds ? "正在调整手表信号阈值" : restoreReason ?? "自动遮罩已解除");
                return;
            }
            if (covers.Count > 0 && !rebuild)
                return;
            if (sunshineCover)
                coverReason = coverReason == null ? StreamingCoverReason : coverReason + "；" + StreamingCoverReason;
            ShowCoversOrReport(coverReason);
        }

        private void OnActivity(string source)
        {
            if (manualCoverRequested || watch != null || sunshineCover)
                return;
            idle.Restart();
            if (previewSeconds > 0)
            {
                RestoreDisplay(source);
                ExitThread();
            }
            else
                RestoreManually(source);
        }

        private void RestoreManually(string source)
        {
            manualCoverRequested = false;
            idleCoverReason = null;
            sunshineCover = false;
            idle.Restart();
            if (watch != null)
                watch.Restore();
            RestoreDisplay(source);
        }

        private void ShowCoversOrReport(string reason)
        {
            try
            {
                ShowCovers(reason);
            }
            catch (Win32Exception error)
            {
                log.Write("错误", "创建显示遮罩失败，Win32 错误 " + error.NativeErrorCode);
                RestoreDisplay("重建显示遮罩失败");
                ExitThread();
                MessageBox.Show(error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ShowCovers(string reason)
        {
            var replacements = new List<CoverWindow>();
            try
            {
                foreach (Screen screen in Screen.AllScreens)
                {
                    var cover = new CoverWindow(screen.Bounds, image);
                    replacements.Add(cover);
                    cover.ExcludeFromCapture();
                }

                foreach (CoverWindow cover in replacements)
                    cover.Show();
            }
            catch
            {
                foreach (CoverWindow cover in replacements)
                    cover.Dispose();
                throw;
            }
            // Sunshine can restore the monitor layout as it disconnects. Keep the old
            // windows visible until all replacement covers are on screen.
            HideCovers();
            covers.AddRange(replacements);
            if (!coveredFor.IsRunning && covers.Count > 0)
            {
                coveredFor.Restart();
                RecordDisplay(true, reason);
            }
        }

        private void HideCovers()
        {
            foreach (CoverWindow cover in covers)
                cover.Dispose();

            covers.Clear();
        }

        private void RestoreDisplay(string source)
        {
            HideCovers();
            if (coveredFor.IsRunning)
            {
                coveredFor.Stop();
                RecordDisplay(false, source);
            }
        }

        private void RecordDisplay(bool black, string reason)
        {
            if (tray != null)
                tray.Icon = black ? blackIcon : displayOnIcon;
            DateTimeOffset time = DateTimeOffset.Now;
            string detail = black ? reason : string.Format(CultureInfo.InvariantCulture,
                "{0}（黑屏持续 {1:0.0} 秒）", reason, coveredFor.Elapsed.TotalSeconds);
            log.Write(time, black ? "黑屏" : "亮屏", detail);
            if (bark != null)
                bark.Queue(black, reason, time);
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            RestoreManually("退出 AutoBlack");
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                timer.Dispose();
                updateExit.Dispose();
                RestoreDisplay("退出 AutoBlack");
                if (watch != null)
                    watch.Dispose();
                if (input != null)
                    input.Dispose();
                if (tray != null)
                {
                    tray.Visible = false;
                    tray.Dispose();
                }
                if (menu != null)
                    menu.Dispose();
                if (bark != null)
                    bark.Dispose();
                log.Write("退出", "AutoBlack 退出");
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class CoverWindow : Form
    {
        private const int Layered = 0x00080000;
        private const int Transparent = 0x00000020;
        private const int ToolWindow = 0x00000080;
        private const int NoActivate = 0x08000000;
        private const uint Exclude = 0x11;
        private const uint UseAlpha = 0x02;
        private readonly Bitmap photo;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint colorKey, byte opacity, uint flags);

        internal CoverWindow(Rectangle bounds, Bitmap photo)
        {
            this.photo = photo;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            TopMost = true;
            BackColor = Color.Black;
            Bounds = bounds;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= Layered | Transparent | ToolWindow | NoActivate;
                return parameters;
            }
        }

        internal void ExcludeFromCapture()
        {
            if (!SetLayeredWindowAttributes(Handle, 0, 255, UseAlpha))
                throw new Win32Exception();
            if (!SetWindowDisplayAffinity(Handle, Exclude))
                throw new Win32Exception();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (photo == null)
                return;

            if (photo.Size == ClientSize)
            {
                e.Graphics.DrawImageUnscaled(photo, 0, 0);
                return;
            }

            double scale = Math.Max((double)ClientSize.Width / photo.Width, (double)ClientSize.Height / photo.Height);
            int width = (int)Math.Ceiling(photo.Width * scale);
            int height = (int)Math.Ceiling(photo.Height * scale);
            var bounds = new Rectangle((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(photo, bounds, new Rectangle(Point.Empty, photo.Size), GraphicsUnit.Pixel);
        }
    }
}
