using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security;
using System.Security.Authentication;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AutoBlack
{
    internal sealed class BarkNotifications : IDisposable
    {
        private const string DefaultGroup = "AutoBlack";
        private const string RegistryPath = @"HKEY_CURRENT_USER\Software\AutoBlack";
        private const string GroupSetting = "BarkGroup";
        private const string IconDirectory = "https://raw.githubusercontent.com/EvanStrange27/bark-icon/main/icons/";
        private readonly HttpClient client;
        private readonly RunLog log;
        private readonly Uri pushUrl;
        private readonly string deviceKey;
        private string group = ReadGroup();
        private Task pending = Task.FromResult(0);
        private volatile bool enabled;

        internal bool IsConfigured { get { return client != null; } }
        internal bool Enabled { get { return enabled; } set { enabled = value; } }

        internal BarkNotifications(RunLog log)
        {
            this.log = log;
            Uri endpoint = ReadEndpoint();
            if (endpoint == null)
                return;

            deviceKey = Uri.UnescapeDataString(endpoint.Segments[endpoint.Segments.Length - 1]);
            pushUrl = new Uri(endpoint, "./push");
            client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                SslProtocols = SslProtocols.Tls12
            })
            {
                Timeout = TimeSpan.FromSeconds(8)
            };
        }

        internal void Queue(bool black, string reason, DateTimeOffset time)
        {
            if (client == null || !enabled)
                return;

            var payload = CreatePayload(black, reason, time);
            pending = pending.ContinueWith(previous => SendAsync(payload), TaskScheduler.Default).Unwrap();
        }

        private Dictionary<string, string> CreatePayload(bool black, string reason, DateTimeOffset time)
        {
            string computer = Environment.MachineName;
            string localTime = time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return new Dictionary<string, string>
            {
                { "device_key", deviceKey },
                { "title", computer + (black ? " 已黑屏" : " 已亮屏") },
                { "body", "时间：" + localTime + (black ? "\n黑屏原因：" : "\n亮屏方式：") + reason },
                { "group", group },
                { "level", black || reason == WatchSession.NearbyRestoreReason ? "passive" : "active" },
                { "icon", IconDirectory + (black ? "autoblack.png" : "autoblack-on.png") }
            };
        }

        private async Task SendAsync(Dictionary<string, string> payload)
        {
            if (!enabled)
                return;
            try
            {
                var json = new JavaScriptSerializer();
                using (var content = new StringContent(json.Serialize(payload), Encoding.UTF8, "application/json"))
                using (HttpResponseMessage response = await client.PostAsync(pushUrl, content).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        log.Write("Bark", payload["title"] + "推送失败，HTTP " + (int)response.StatusCode);
                        return;
                    }
                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var result = json.Deserialize<Dictionary<string, object>>(body);
                    object code;
                    if (result == null || !result.TryGetValue("code", out code) || !Equals(code, 200))
                        throw new InvalidDataException("Bark rejected the push request.");
                }
            }
            catch (Exception error)
            {
                log.Write("Bark", payload["title"] + "推送失败（" + error.GetType().Name + "）");
            }
        }

        internal void EditGroup()
        {
            using (var dialog = new Form { Text = "Bark 通知分组", StartPosition = FormStartPosition.CenterScreen,
                ClientSize = new Size(380, 89), FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Font })
            using (var name = new TextBox { Text = group, Location = new Point(12, 12), Width = 356, TabIndex = 0 })
            using (var save = new Button { Text = "保存", Location = new Point(208, 52), DialogResult = DialogResult.OK, TabIndex = 1 })
            using (var cancel = new Button { Text = "取消", Location = new Point(293, 52), DialogResult = DialogResult.Cancel, TabIndex = 2 })
            {
                dialog.Controls.AddRange(new Control[] { name, save, cancel });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                name.SelectAll();
                if (dialog.ShowDialog() != DialogResult.OK)
                    return;

                try
                {
                    string value = name.Text.Trim();
                    if (value.Length == 0)
                        value = DefaultGroup;
                    Registry.SetValue(RegistryPath, GroupSetting, value);
                    group = value;
                }
                catch (Exception error)
                {
                    MessageBox.Show("无法保存 Bark 分组。\n" + error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string ReadGroup()
        {
            try
            {
                return Registry.GetValue(RegistryPath, GroupSetting, DefaultGroup) as string ?? DefaultGroup;
            }
            catch (SecurityException) { return DefaultGroup; }
            catch (IOException) { return DefaultGroup; }
            catch (UnauthorizedAccessException) { return DefaultGroup; }
        }

        private static Uri ReadEndpoint()
        {
            string path = Path.Combine(AutoBlackSettings.DataDirectory, "bark-url.txt");
            try
            {
                Uri uri;
                if (Uri.TryCreate(File.ReadAllText(path).Trim().TrimEnd('/'), UriKind.Absolute, out uri) &&
                    uri.Scheme == Uri.UriSchemeHttps && uri.Segments.Length > 1 &&
                    uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0)
                    return uri;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        public void Dispose()
        {
            if (client == null)
                return;

            // Let the final restore notification finish after the tray has closed.
            pending.Wait(TimeSpan.FromSeconds(17));
            client.Dispose();
        }
    }
}
