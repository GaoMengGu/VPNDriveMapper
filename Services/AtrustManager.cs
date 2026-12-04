using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace VPNDriveMapper.Services
{
    public static class AtrustManager
    {
        public static bool IsDetected
        {
            get
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\aTrustService"))
                    return key != null;
            }
        }

        private static string InstallPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VPNDriveMapper", "AtrustGuard.ps1"); }
        }

        private static string ScriptText
        {
            get
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("VPNDriveMapper.Scripts.AtrustGuard.ps1"))
                using (StreamReader reader = new StreamReader(stream))
                    return reader.ReadToEnd();
            }
        }

        public static bool IsInstalled
        {
            get
            {
                try { return File.ReadAllText(InstallPath) == ScriptText && File.Exists(Path.ChangeExtension(InstallPath, ".installed")); }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        public static async Task RunAsync(string action)
        {
            if (action != "Install" && action != "Start" && action != "Stop" && action != "Restore")
                throw new ArgumentException("未知 aTrust 操作。", "action");
            string script = InstallPath;
            string staging = null;
            try
            {
                if (action == "Install")
                {
                    staging = Path.Combine(Path.GetTempPath(), "VPNDriveMapper-" + Guid.NewGuid().ToString("N") + ".ps1");
                    File.WriteAllText(staging, ScriptText, new System.Text.UTF8Encoding(true));
                    script = staging;
                }
                string sid = WindowsIdentity.GetCurrent().User.Value;
                using (Process process = Process.Start(new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -Action " + action + " -UserSid " + sid,
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                }))
                {
                    await Task.Run(() => process.WaitForExit());
                    if (process.ExitCode != 0)
                        throw new InvalidOperationException("aTrust 操作失败，请查看 Program Files\\VPNDriveMapper\\guard.log。原设置已备份。");
                }
            }
            finally
            {
                if (staging != null && File.Exists(staging)) File.Delete(staging);
            }
        }

        public static void OpenClient()
        {
            foreach (string root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                string path = Path.Combine(root, @"Sangfor\aTrust\aTrustTray\aTrustTray.exe");
                if (File.Exists(path)) { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); return; }
            }
            throw new FileNotFoundException("未找到 aTrust 客户端，请检查安装目录。");
        }
    }
}
