using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Xml.Serialization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using VPNDriveMapper.Models;
using VPNDriveMapper.Services;

namespace VPNDriveMapper.Tests
{
    internal static class Program
    {
        private static int Main()
        {
            try
            {
                ShouldIgnoreBriefDisconnectBurst();
                ShouldRecoverAfterStableReconnect();
                ShouldValidateGithubRelease();
                ShouldRejectTamperedAndUnexpectedPackages();
                ShouldPreserveOldConfigurationDefaults();
                ShouldRollBackIfRestartFails();
                ShouldDownloadAndVerifyRelease().GetAwaiter().GetResult();
                Console.WriteLine("All tests passed.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        private static void ShouldValidateGithubRelease()
        {
            var release = new UpdateManager.ReleaseInfo
            {
                tag_name = "v0.2.9.1",
                assets = new[] { new UpdateManager.AssetInfo {
                    name = "VPNDriveMapper-v0.2.9.1.zip", size = 100,
                    browser_download_url = "https://github.com/GaoMengGu/VPNDriveMapper/releases/download/v0.2.9.1/VPNDriveMapper-v0.2.9.1.zip",
                    digest = "sha256:" + new string('a', 64)
                } }
            };
            var serializer = new JavaScriptSerializer();
            AssertTrue(UpdateManager.ParseRelease(serializer.Serialize(release), new Version(0, 2, 0, 0)) != null, "新版应被识别。");
            AssertTrue(UpdateManager.ParseRelease(serializer.Serialize(release), new Version(0, 2, 9, 1)) == null, "相同版本不应更新。");
            release.assets[0].browser_download_url = "https://github.com/other/project/releases/download/v0.2.9.1/app.zip";
            AssertThrows(() => UpdateManager.ParseRelease(serializer.Serialize(release), new Version(0, 2, 0, 0)), "其他仓库附件必须拒绝。");
            AssertTrue(UpdateManager.ParseVersion("v1.2.3") == new Version(1, 2, 3, 0), "三段版本应规范化。");
        }

        private static void ShouldRejectTamperedAndUnexpectedPackages()
        {
            string staging = Path.Combine(Path.GetTempPath(), "VPNDriveMapper-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                byte[] zip;
                using (var stream = new MemoryStream())
                {
                    using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
                    {
                        using (var writer = new StreamWriter(archive.CreateEntry("VPNDriveMapper.exe").Open())) writer.Write("test executable");
                        using (var writer = new StreamWriter(archive.CreateEntry("../outside.txt").Open())) writer.Write("must never extract");
                    }
                    zip = stream.ToArray();
                }
                AssertThrows(() => UpdateManager.ExtractVerifiedExecutable(zip, "sha256:" + new string('0', 64), staging), "篡改更新包必须被拒绝。");
                string digest;
                using (SHA256 sha = SHA256.Create()) digest = "sha256:" + BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
                string extracted = UpdateManager.ExtractVerifiedExecutable(zip, digest, staging);
                AssertTrue(File.ReadAllText(extracted) == "test executable" && Directory.GetFiles(staging).Length == 1, "只允许解压主程序。");
            }
            finally { Directory.Delete(staging, true); }
        }

        private static void ShouldPreserveOldConfigurationDefaults()
        {
            using (var reader = new StringReader("<AppConfig><VpnSettings><TargetIp>192.0.2.1</TargetIp></VpnSettings></AppConfig>"))
            {
                var config = (AppConfig)new XmlSerializer(typeof(AppConfig)).Deserialize(reader);
                AssertTrue(config.AutoUpdateEnabled && config.AtrustGuardEnabled, "旧配置缺失新字段时应保留默认值。");
                AssertTrue(config.VpnSettings.TargetIp == "192.0.2.1", "升级不得清空已有配置。");
            }
        }

        private static void AssertThrows(Action action, string message)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException(message);
        }

        private static void ShouldRollBackIfRestartFails()
        {
            string dir = Path.Combine(Path.GetTempPath(), "VPNDriveMapper-replace-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string target = Path.Combine(dir, "VPNDriveMapper.exe"), next = target + ".new", backup = target + ".previous";
                File.WriteAllText(target, "old"); File.WriteAllText(next, "new");
                try { UpdateManager.ReplaceAndRestart(next, target, backup, path => { throw new IOException("restart failed"); }); }
                catch (IOException) { }
                AssertTrue(File.ReadAllText(target) == "old", "启动失败必须恢复原程序。");
                File.WriteAllText(next, "new");
                bool started = false;
                UpdateManager.ReplaceAndRestart(next, target, backup, path => started = File.ReadAllText(path) == "new");
                AssertTrue(started && File.ReadAllText(backup) == "old", "替换成功必须启动新版并保留旧版备份。");
            }
            finally { Directory.Delete(dir, true); }
        }

        private static async Task ShouldDownloadAndVerifyRelease()
        {
            byte[] zip;
            using (var stream = new MemoryStream())
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
                using (var target = archive.CreateEntry("VPNDriveMapper.exe").Open())
                using (var source = File.OpenRead(typeof(UpdateManager).Assembly.Location)) source.CopyTo(target);
                zip = stream.ToArray();
            }
            string digest;
            using (SHA256 sha = SHA256.Create()) digest = "sha256:" + BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
            string version = "v" + UpdateManager.CurrentVersion;
            string url = "https://github.com/" + UpdateManager.Repository + "/releases/download/" + version + "/VPNDriveMapper-" + version + ".zip";
            string json = new JavaScriptSerializer().Serialize(new UpdateManager.ReleaseInfo {
                tag_name = version, assets = new[] { new UpdateManager.AssetInfo { name = "VPNDriveMapper-" + version + ".zip", browser_download_url = url, size = zip.Length, digest = digest } }
            });
            using (var updater = new UpdateManager(new HttpClient(new ReleaseHandler(json, zip))))
            {
                try
                {
                    AssertTrue(await updater.CheckAndDownloadAsync(new Version(0, 0, 0, 0)), "应能完整下载并校验新版。");
                    AssertTrue(updater.ReadyVersion == UpdateManager.CurrentVersion && File.Exists(updater.ReadyExecutable), "更新包版本必须与 EXE 一致。");
                }
                finally { if (updater.ReadyExecutable != null) Directory.Delete(Path.GetDirectoryName(updater.ReadyExecutable), true); }
            }
        }

        private sealed class ReleaseHandler : HttpMessageHandler
        {
            private readonly string _json;
            private readonly byte[] _zip;
            public ReleaseHandler(string json, byte[] zip) { _json = json; _zip = zip; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                HttpContent content = request.RequestUri.Host == "api.github.com" ? (HttpContent)new StringContent(_json) : new ByteArrayContent(_zip);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }
        }

        private static void ShouldIgnoreBriefDisconnectBurst()
        {
            MutableClock clock = new MutableClock();
            VpnStatusStabilizer stabilizer = new VpnStatusStabilizer(
                TimeSpan.FromMilliseconds(300),
                TimeSpan.FromMilliseconds(200),
                () => clock.UtcNow);

            AssertTrue(stabilizer.ProcessRawStatus(true), "首次连接应发布状态变化。");
            AssertTrue(stabilizer.IsConnected, "首次连接后稳定状态应为已连接。");

            AssertFalse(stabilizer.ProcessRawStatus(false), "第一次失败不应立即发布断开。");
            AssertTrue(stabilizer.IsConnected, "第一次失败后稳定状态仍应保持已连接。");

            clock.Advance(120);
            AssertFalse(stabilizer.ProcessRawStatus(false), "短暂失败不应立即发布断开。");
            AssertTrue(stabilizer.IsConnected, "短暂失败后稳定状态仍应保持已连接。");

            clock.Advance(120);
            AssertFalse(stabilizer.ProcessRawStatus(false), "失败时长未超过阈值前不应发布断开。");
            AssertTrue(stabilizer.IsConnected, "失败时长未超过阈值前稳定状态仍应保持已连接。");

            clock.Advance(120);
            AssertTrue(stabilizer.ProcessRawStatus(false), "持续失败超过阈值后应发布断开。");
            AssertFalse(stabilizer.IsConnected, "持续失败超过阈值后稳定状态应为未连接。");
        }

        private static void ShouldRecoverAfterStableReconnect()
        {
            MutableClock clock = new MutableClock();
            VpnStatusStabilizer stabilizer = new VpnStatusStabilizer(
                TimeSpan.FromMilliseconds(300),
                TimeSpan.FromMilliseconds(200),
                () => clock.UtcNow);

            stabilizer.ProcessRawStatus(true);
            stabilizer.ProcessRawStatus(false);
            clock.Advance(400);
            stabilizer.ProcessRawStatus(false);
            AssertFalse(stabilizer.IsConnected, "断开后应保持未连接。");

            AssertFalse(stabilizer.ProcessRawStatus(true), "恢复连接时的短暂成功不应立即发布连接。");
            clock.Advance(120);
            AssertFalse(stabilizer.ProcessRawStatus(true), "稳定成功前不应发布连接。");
            clock.Advance(120);
            AssertTrue(stabilizer.ProcessRawStatus(true), "持续成功超过阈值后应发布连接。");
            AssertTrue(stabilizer.IsConnected, "连接成功后稳定状态应为已连接。");
        }

        private sealed class MutableClock
        {
            private DateTime _utcNow = DateTime.UtcNow;

            public DateTime UtcNow
            {
                get { return _utcNow; }
            }

            public void Advance(int milliseconds)
            {
                _utcNow = _utcNow.AddMilliseconds(milliseconds);
            }
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static void AssertFalse(bool condition, string message)
        {
            if (condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
