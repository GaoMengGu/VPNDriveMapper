using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VPNDriveMapper.Services
{
    public sealed class UpdateManager : IDisposable
    {
        public const string Repository = "GaoMengGu/VPNDriveMapper";
        private readonly HttpClient _client;
        public string ReadyExecutable { get; private set; }
        public Version ReadyVersion { get; private set; }
        public static Version CurrentVersion { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

        public UpdateManager()
            : this(new HttpClient())
        {
        }

        public UpdateManager(HttpClient client)
        {
            _client = client;
            _client.Timeout = TimeSpan.FromSeconds(90);
            _client.DefaultRequestHeaders.UserAgent.ParseAdd("VPNDriveMapper/" + CurrentVersion);
        }

        public static Version ParseVersion(string tag)
        {
            Version version;
            if (string.IsNullOrEmpty(tag) || !Version.TryParse(tag.TrimStart('v', 'V'), out version))
                throw new InvalidDataException("Release 版本号无效。");
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
        }

        public static ReleaseInfo ParseRelease(string json, Version current)
        {
            ReleaseInfo release = new JavaScriptSerializer().Deserialize<ReleaseInfo>(json);
            if (release == null || release.draft || release.prerelease) return null;
            Version version = ParseVersion(release.tag_name);
            if (version <= current) return null;
            string expectedName = "VPNDriveMapper-" + release.tag_name + ".zip";
            AssetInfo asset = (release.assets ?? new AssetInfo[0]).SingleOrDefault(a => a.name == expectedName);
            Uri uri;
            string prefix = "https://github.com/" + Repository + "/releases/download/" + release.tag_name + "/";
            if (asset == null || !Uri.TryCreate(asset.browser_download_url, UriKind.Absolute, out uri) ||
                !asset.browser_download_url.StartsWith(prefix, StringComparison.Ordinal) ||
                uri.AbsolutePath != "/" + Repository + "/releases/download/" + release.tag_name + "/" + expectedName ||
                !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || asset.size <= 0 || asset.size > 32 * 1024 * 1024 ||
                asset.digest == null || !System.Text.RegularExpressions.Regex.IsMatch(asset.digest, "^sha256:[a-fA-F0-9]{64}$"))
                throw new InvalidDataException("Release 附件地址、大小或 SHA-256 校验信息不符合要求。");
            release.Asset = asset;
            return release;
        }

        public Task<bool> CheckAndDownloadAsync()
        {
            return CheckAndDownloadAsync(CurrentVersion);
        }

        public async Task<bool> CheckAndDownloadAsync(Version current)
        {
            string json = await _client.GetStringAsync("https://api.github.com/repos/" + Repository + "/releases/latest");
            ReleaseInfo release = ParseRelease(json, current);
            if (release == null) return false;
            Version version = ParseVersion(release.tag_name);
            if (ReadyVersion != null && ReadyVersion >= version && File.Exists(ReadyExecutable)) return true;
            string staging = Path.Combine(Path.GetTempPath(), "VPNDriveMapper-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                byte[] zip;
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90)))
                using (HttpResponseMessage response = await _client.GetAsync(release.Asset.browser_download_url, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
                {
                    response.EnsureSuccessStatusCode();
                    using (Stream stream = await response.Content.ReadAsStreamAsync())
                    using (MemoryStream buffer = new MemoryStream())
                    {
                        byte[] block = new byte[8192];
                        int count;
                        while ((count = await stream.ReadAsync(block, 0, block.Length, timeout.Token)) > 0)
                        {
                            if (buffer.Length + count > release.Asset.size) throw new InvalidDataException("更新包超出声明大小。");
                            buffer.Write(block, 0, count);
                        }
                        zip = buffer.ToArray();
                    }
                }
                if (zip.LongLength != release.Asset.size) throw new InvalidDataException("更新包下载不完整。");
                string executable = ExtractVerifiedExecutable(zip, release.Asset.digest, staging);
                if (ParseVersion(FileVersionInfo.GetVersionInfo(executable).FileVersion) != version)
                    throw new InvalidDataException("更新程序版本与 Release 不一致。");
                ReadyExecutable = executable;
                ReadyVersion = version;
                return true;
            }
            catch { Directory.Delete(staging, true); throw; }
        }

        public static string ExtractVerifiedExecutable(byte[] zip, string digest, string staging)
        {
            using (SHA256 sha = SHA256.Create())
            {
                string actual = "sha256:" + BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
                if (!string.Equals(actual, digest, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("更新包 SHA-256 校验失败。");
            }
            using (ZipArchive archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                // Only the named application is installed; ZIP paths never reach the filesystem.
                ZipArchiveEntry entry = archive.Entries.SingleOrDefault(e => e.FullName == "VPNDriveMapper.exe");
                if (entry == null || entry.Length <= 0 || entry.Length > 64 * 1024 * 1024)
                    throw new InvalidDataException("更新包缺少主程序或主程序大小无效。");
                string path = Path.Combine(staging, "VPNDriveMapper.exe");
                using (Stream source = entry.Open())
                using (FileStream target = new FileStream(path, FileMode.CreateNew)) source.CopyTo(target);
                return path;
            }
        }

        public void BeginInstall()
        {
            if (ReadyExecutable == null || !File.Exists(ReadyExecutable)) throw new InvalidOperationException("请先下载更新。");
            Process.Start(new ProcessStartInfo(ReadyExecutable,
                "--apply-update \"" + Assembly.GetExecutingAssembly().Location + "\" " + Process.GetCurrentProcess().Id)
            { UseShellExecute = true });
        }

        public static void ApplyUpdate(string target, int parentId)
        {
            string source = Assembly.GetExecutingAssembly().Location;
            target = Path.GetFullPath(target);
            if (Path.GetFileName(target) != "VPNDriveMapper.exe" || string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新目标无效。");
            try
            {
                using (Process parent = Process.GetProcessById(parentId))
                {
                    if (!string.Equals(parent.MainModule.FileName, target, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("更新进程与目标不匹配。");
                    if (!parent.WaitForExit(30000)) throw new IOException("旧程序未退出，请稍后重试。");
                }
            }
            catch (ArgumentException) { /* Parent already exited. */ }
            string next = target + ".new";
            string backup = target + ".previous";
            try
            {
                File.Copy(source, next, true);
                ReplaceAndRestart(next, target, backup, path => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));
            }
            finally { if (File.Exists(next)) File.Delete(next); }
        }

        public static void ReplaceAndRestart(string next, string target, string backup, Action<string> start)
        {
            File.Replace(next, target, backup, true);
            try { start(target); }
            catch
            {
                File.Replace(backup, target, null);
                throw;
            }
        }

        public void Dispose() { _client.Dispose(); }

        public class ReleaseInfo
        {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public AssetInfo[] assets { get; set; }
            [ScriptIgnore] public AssetInfo Asset { get; set; }
        }
        public class AssetInfo
        {
            public string name { get; set; }
            public string browser_download_url { get; set; }
            public string digest { get; set; }
            public long size { get; set; }
        }
    }
}
