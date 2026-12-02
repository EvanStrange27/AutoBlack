using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("AutoBlack")]
[assembly: AssemblyProduct("AutoBlack")]
[assembly: AssemblyVersion(AutoBlack.UpdateLauncher.Version)]
[assembly: AssemblyFileVersion(AutoBlack.UpdateLauncher.Version)]
[assembly: AssemblyInformationalVersion(AutoBlack.UpdateLauncher.Version)]

namespace AutoBlack
{
    internal static class UpdateLauncher
    {
        internal const string Version = "1.0.0";
        internal const string Project = "EvanStrange27/AutoBlack";

        internal static void Check()
        {
            try
            {
                string directory = Path.Combine(AutoBlackSettings.DataDirectory, "updater");
                Directory.CreateDirectory(directory);
                string script = Path.Combine(directory, "Update-AutoBlack.ps1");
                using (Stream resource = typeof(UpdateLauncher).Assembly.GetManifestResourceStream("Update-AutoBlack.ps1"))
                using (var file = new FileStream(script, FileMode.Create, FileAccess.Write, FileShare.None))
                    resource.CopyTo(file);

                // A working directory avoids passing user paths through a shell command string.
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,
                    @"WindowsPowerShell\v1.0\powershell.exe"))
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath),
                    Arguments = "-NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File \"" + script +
                        "\" -RepositoryUrl https://github.com/" + Project + " -InstallDirectory . -Interactive"
                };
                using (Process process = Process.Start(start)) { }
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is Win32Exception))
                    throw;
                MessageBox.Show(error.Message, "AutoBlack", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
