using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace WidgetsV3
{
    public sealed class MetricReading
    {
        public string Key { get; init; } = "";
        public string Label { get; init; } = "";
        public string Value { get; init; } = "--";
        public double Percent { get; init; }
    }

    public sealed class SystemMonitorService : IDisposable
    {
        private const uint PDH_FMT_DOUBLE = 0x00000200;
        private const uint PDH_MORE_DATA = 0x800007D2;

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint LowDateTime;
            public uint HighDateTime;
            public ulong ToUInt64() => ((ulong)HighDateTime << 32) | LowDateTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PDH_FMT_COUNTERVALUE
        {
            public uint CStatus;
            public double DoubleValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PDH_FMT_COUNTERVALUE_ITEM
        {
            public IntPtr SzName;
            public PDH_FMT_COUNTERVALUE FmtValue;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQuery(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr hQuery);

        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterValue(IntPtr hCounter, uint dwFormat, out uint lpdwType, out PDH_FMT_COUNTERVALUE pValue);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhGetFormattedCounterArrayW(IntPtr hCounter, uint dwFormat, ref uint lpdwBufferSize, ref uint lpdwItemCount, IntPtr itemBuffer);

        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr hQuery);

        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private bool _hasCpuBaseline;

        private long _prevNetBytes;
        private readonly Stopwatch _netWatch = new Stopwatch();
        private bool _hasNetBaseline;

        private IntPtr _pdhQuery;
        private IntPtr _diskCounter;
        private IntPtr _gpuCounter;
        private bool _pdhPrimed;
        private bool _disposed;

        public SystemMonitorService()
        {
            InitBaselines();
            InitPdh();
        }

        private void InitBaselines()
        {
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                _prevIdle = idle.ToUInt64();
                _prevKernel = kernel.ToUInt64();
                _prevUser = user.ToUInt64();
                _hasCpuBaseline = true;
            }

            _prevNetBytes = ReadTotalNetworkBytes();
            _netWatch.Start();
            _hasNetBaseline = true;
        }

        private void InitPdh()
        {
            try
            {
                if (PdhOpenQuery(null, IntPtr.Zero, out _pdhQuery) != 0)
                {
                    _pdhQuery = IntPtr.Zero;
                    return;
                }

                if (PdhAddEnglishCounterW(_pdhQuery, @"\PhysicalDisk(_Total)\Disk Bytes/sec", IntPtr.Zero, out _diskCounter) != 0)
                    _diskCounter = IntPtr.Zero;

                if (PdhAddEnglishCounterW(_pdhQuery, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _gpuCounter) != 0)
                    _gpuCounter = IntPtr.Zero;

                if (PdhCollectQueryData(_pdhQuery) == 0)
                    _pdhPrimed = true;
            }
            catch
            {
                _pdhQuery = IntPtr.Zero;
            }
        }

        public Dictionary<string, MetricReading> Sample()
        {
            if (_pdhQuery != IntPtr.Zero)
            {
                try
                {
                    if (PdhCollectQueryData(_pdhQuery) == 0)
                        _pdhPrimed = true;
                }
                catch { }
            }

            return new Dictionary<string, MetricReading>
            {
                ["cpu"] = SampleCpu(),
                ["gpu"] = SampleGpu(),
                ["ram"] = SampleRam(),
                ["wifi"] = SampleNetwork(),
                ["disk"] = SampleDisk()
            };
        }

        private MetricReading SampleCpu()
        {
            double pct = 0;
            if (GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            {
                ulong idle = idleFt.ToUInt64();
                ulong kernel = kernelFt.ToUInt64();
                ulong user = userFt.ToUInt64();

                if (_hasCpuBaseline)
                {
                    ulong idleDelta = idle - _prevIdle;
                    ulong totalDelta = (kernel - _prevKernel) + (user - _prevUser);
                    if (totalDelta > 0)
                    {
                        pct = Math.Clamp((1.0 - (double)idleDelta / totalDelta) * 100.0, 0, 100);
                    }
                }

                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;
                _hasCpuBaseline = true;
            }

            int rounded = (int)Math.Round(pct);
            return new MetricReading { Key = "cpu", Label = "CPU", Value = $"{rounded}%", Percent = pct };
        }

        private MetricReading SampleGpu()
        {
            double totalGpu = 0;
            if (_pdhPrimed && _gpuCounter != IntPtr.Zero)
            {
                try
                {
                    uint bufferSize = 0;
                    uint itemCount = 0;
                    uint status = PdhGetFormattedCounterArrayW(_gpuCounter, PDH_FMT_DOUBLE, ref bufferSize, ref itemCount, IntPtr.Zero);
                    if (status == PDH_MORE_DATA && bufferSize > 0 && itemCount > 0)
                    {
                        IntPtr buffer = Marshal.AllocHGlobal((int)bufferSize);
                        try
                        {
                            if (PdhGetFormattedCounterArrayW(_gpuCounter, PDH_FMT_DOUBLE, ref bufferSize, ref itemCount, buffer) == 0)
                            {
                                int itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
                                for (int i = 0; i < itemCount; i++)
                                {
                                    var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(IntPtr.Add(buffer, i * itemSize));
                                    if (item.FmtValue.CStatus == 0 && !double.IsNaN(item.FmtValue.DoubleValue))
                                    {
                                        totalGpu += Math.Max(0, item.FmtValue.DoubleValue);
                                    }
                                }
                            }
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(buffer);
                        }
                    }
                }
                catch { }
            }

            double clamped = Math.Clamp(totalGpu, 0, 100);
            int rounded = (int)Math.Round(clamped);
            return new MetricReading { Key = "gpu", Label = "GPU", Value = $"{rounded}%", Percent = clamped };
        }

        private MetricReading SampleRam()
        {
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
            {
                double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
                double pct = Math.Clamp((usedGb / totalGb) * 100.0, 0, 100);
                return new MetricReading
                {
                    Key = "ram",
                    Label = "RAM",
                    Value = $"{usedGb:0.0}/{totalGb:0.0} GB ({Math.Round(pct)}%)",
                    Percent = pct
                };
            }

            return new MetricReading { Key = "ram", Label = "RAM", Value = "--%", Percent = 0 };
        }

        private MetricReading SampleNetwork()
        {
            double bytesPerSec = 0;
            long currentBytes = ReadTotalNetworkBytes();
            double elapsedSec = _netWatch.Elapsed.TotalSeconds;

            if (_hasNetBaseline && elapsedSec > 0.1)
            {
                long delta = Math.Max(0, currentBytes - _prevNetBytes);
                bytesPerSec = delta / elapsedSec;
            }

            _prevNetBytes = currentBytes;
            _netWatch.Restart();
            _hasNetBaseline = true;

            // Scale bar smoothly up to 10 MB/s
            double pct = Math.Clamp((bytesPerSec / (10.0 * 1024.0 * 1024.0)) * 100.0, 0, 100);
            return new MetricReading
            {
                Key = "wifi",
                Label = "WiFi",
                Value = FormatThroughput(bytesPerSec),
                Percent = pct
            };
        }

        private MetricReading SampleDisk()
        {
            double bytesPerSec = 0;
            if (_pdhPrimed && _diskCounter != IntPtr.Zero)
            {
                try
                {
                    if (PdhGetFormattedCounterValue(_diskCounter, PDH_FMT_DOUBLE, out _, out var val) == 0 &&
                        val.CStatus == 0 && !double.IsNaN(val.DoubleValue))
                    {
                        bytesPerSec = Math.Max(0, val.DoubleValue);
                    }
                }
                catch { }
            }

            // Scale bar smoothly up to 100 MB/s
            double pct = Math.Clamp((bytesPerSec / (100.0 * 1024.0 * 1024.0)) * 100.0, 0, 100);
            return new MetricReading
            {
                Key = "disk",
                Label = "Disk",
                Value = FormatThroughput(bytesPerSec),
                Percent = pct
            };
        }

        private static long ReadTotalNetworkBytes()
        {
            long total = 0;
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    var stats = nic.GetIPStatistics();
                    total += stats.BytesReceived + stats.BytesSent;
                }
            }
            catch { }
            return total;
        }

        private static string FormatThroughput(double bytesPerSec)
        {
            double kb = bytesPerSec / 1024.0;
            if (kb >= 1024.0)
                return $"{kb / 1024.0:0.1} MB/s";
            return $"{Math.Round(kb)} KB/s";
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_pdhQuery != IntPtr.Zero)
            {
                try { PdhCloseQuery(_pdhQuery); } catch { }
                _pdhQuery = IntPtr.Zero;
            }
        }
    }
}
