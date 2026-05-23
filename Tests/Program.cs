using System;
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
                Console.WriteLine("All tests passed.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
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
