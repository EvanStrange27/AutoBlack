using System;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace AutoBlack
{
    internal static class DesktopEntry
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                int? idleSeconds = null;
                int previewSeconds = 0;
                string imagePath = null;
                string sunshineLogPath = null;
                bool watchPresence = false;
                bool watchProbe = false;

                for (int index = 0; index < args.Length; index++)
                {
                    string option = args[index];
                    if (string.Equals(option, "-WatchPresence", StringComparison.OrdinalIgnoreCase))
                    {
                        watchPresence = true;
                        continue;
                    }
                    if (string.Equals(option, "-WatchProbe", StringComparison.OrdinalIgnoreCase))
                    {
                        watchProbe = true;
                        continue;
                    }
                    if (index + 1 == args.Length)
                        throw new ArgumentException(option + " 需要一个参数值。");

                    string value = args[++index];
                    switch (option.ToLowerInvariant())
                    {
                        case "-idleseconds":
                            idleSeconds = ReadSeconds(option, value, 86400);
                            break;
                        case "-previewseconds":
                            previewSeconds = ReadSeconds(option, value, 60);
                            break;
                        case "-imagepath":
                            imagePath = Path.GetFullPath(value);
                            break;
                        case "-sunshinelogpath":
                            sunshineLogPath = Path.GetFullPath(value);
                            break;
                        default:
                            throw new ArgumentException("无法识别的参数 " + option);
                    }
                }

                bool watchMode = watchPresence || watchProbe;
                if (watchPresence && watchProbe)
                    throw new ArgumentException("请选择 -WatchPresence 或 -WatchProbe。");
                if (watchMode && (previewSeconds > 0 || idleSeconds.GetValueOrDefault() > 0 ||
                    imagePath != null || sunshineLogPath != null))
                    throw new ArgumentException("手表模式有独立的遮罩规则，请单独运行。");

                Program.Run(idleSeconds ?? (sunshineLogPath == null && !watchMode ? 180 : 0), imagePath,
                    previewSeconds, sunshineLogPath, watchPresence: watchPresence, watchProbe: watchProbe);
                return 0;
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static int ReadSeconds(string option, string value, int maximum)
        {
            int seconds;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds) || seconds < 0 || seconds > maximum)
                throw new ArgumentException(string.Format("{0} 需要 0 到 {1} 之间的秒数。", option, maximum));
            return seconds;
        }
    }
}
