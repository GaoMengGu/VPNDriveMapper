using System;

namespace VPNDriveMapper.Services
{
    public sealed class VpnStatusStabilizer
    {
        private readonly TimeSpan _disconnectGracePeriod;
        private readonly TimeSpan _connectGracePeriod;
        private readonly Func<DateTime> _utcNowProvider;
        private bool _hasStableStatus;
        private bool _hasPendingDisconnect;
        private bool _hasPendingConnect;
        private DateTime _pendingDisconnectSince;
        private DateTime _pendingConnectSince;

        public bool IsConnected { get; private set; }

        public VpnStatusStabilizer(TimeSpan disconnectGracePeriod, TimeSpan connectGracePeriod)
            : this(disconnectGracePeriod, connectGracePeriod, null)
        {
        }

        public VpnStatusStabilizer(TimeSpan disconnectGracePeriod, TimeSpan connectGracePeriod, Func<DateTime> utcNowProvider)
        {
            _disconnectGracePeriod = disconnectGracePeriod < TimeSpan.Zero ? TimeSpan.Zero : disconnectGracePeriod;
            _connectGracePeriod = connectGracePeriod < TimeSpan.Zero ? TimeSpan.Zero : connectGracePeriod;
            _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
            IsConnected = false;
            _hasStableStatus = false;
        }

        public void Reset(bool isConnected)
        {
            IsConnected = isConnected;
            _hasStableStatus = true;
            _hasPendingDisconnect = false;
            _hasPendingConnect = false;
        }

        public bool ProcessRawStatus(bool isConnected)
        {
            DateTime now = _utcNowProvider();

            if (!_hasStableStatus)
            {
                _hasStableStatus = true;
                if (isConnected)
                {
                    IsConnected = true;
                    return true;
                }

                IsConnected = false;
                return false;
            }

            if (IsConnected)
            {
                _hasPendingConnect = false;

                if (isConnected)
                {
                    _hasPendingDisconnect = false;
                    return false;
                }

                if (!_hasPendingDisconnect)
                {
                    _hasPendingDisconnect = true;
                    _pendingDisconnectSince = now;
                    return false;
                }

                if (now - _pendingDisconnectSince < _disconnectGracePeriod)
                {
                    return false;
                }

                _hasPendingDisconnect = false;
                IsConnected = false;
                return true;
            }

            _hasPendingDisconnect = false;

            if (!isConnected)
            {
                _hasPendingConnect = false;
                return false;
            }

            if (!_hasPendingConnect)
            {
                _hasPendingConnect = true;
                _pendingConnectSince = now;
                return false;
            }

            if (now - _pendingConnectSince < _connectGracePeriod)
            {
                return false;
            }

            _hasPendingConnect = false;
            IsConnected = true;
            return true;
        }
    }
}
