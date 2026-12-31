using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Media.Control;
using Windows.Networking.Connectivity;
using Forms = System.Windows.Forms;

namespace WidgetsV3
{
    public class MediaSnapshot
    {
        public bool HasSession { get; set; }
        public string Title { get; set; } = "Nothing Playing";
        public string Artist { get; set; } = "Play music in Spotify or browser";
        public bool IsPlaying { get; set; }
        public TimeSpan Position { get; set; }
        public TimeSpan Duration { get; set; }
        public BitmapImage? Thumbnail { get; set; }
    }

    public class WeatherSnapshot
    {
        public string City { get; set; } = "Bhopal";
        public string TempText { get; set; } = "--°";
        public string Condition { get; set; } = "Loading...";
    }

    public static class SmartNotchServices
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        private static GlobalSystemMediaTransportControlsSessionManager? _smtcManager;
        private static string _lastThumbKey = "";
        private static BitmapImage? _cachedThumb;
        private static IAudioMeterInformation? _cachedMeter;

        public static async Task<MediaSnapshot> GetMediaAsync(bool includeLocal = true)
        {
            var snap = new MediaSnapshot();
            try
            {
                _smtcManager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                var session = _smtcManager?.GetCurrentSession();
                if (session != null)
                {
                    var props = await session.TryGetMediaPropertiesAsync();
                    var playback = session.GetPlaybackInfo();
                    var timeline = session.GetTimelineProperties();

                    snap.HasSession = true;
                    snap.Title = string.IsNullOrWhiteSpace(props.Title) ? "Unknown Track" : props.Title;
                    snap.Artist = string.IsNullOrWhiteSpace(props.Artist) ? "Unknown Artist" : props.Artist;
                    snap.IsPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

                    snap.Duration = timeline.EndTime > TimeSpan.Zero ? timeline.EndTime : TimeSpan.Zero;
                    TimeSpan pos = timeline.Position;
                    if (snap.IsPlaying && timeline.LastUpdatedTime != DateTimeOffset.MinValue)
                    {
                        pos += DateTimeOffset.Now - timeline.LastUpdatedTime;
                        if (snap.Duration > TimeSpan.Zero && pos > snap.Duration)
                            pos = snap.Duration;
                    }
                    snap.Position = pos < TimeSpan.Zero ? TimeSpan.Zero : pos;

                    string thumbKey = $"{snap.Title}|{snap.Artist}";
                    if (thumbKey != _lastThumbKey)
                    {
                        _lastThumbKey = thumbKey;
                        _cachedThumb = null;
                        if (props.Thumbnail != null)
                        {
                            using var winStream = await props.Thumbnail.OpenReadAsync();
                            using var netStream = winStream.AsStreamForRead();
                            using var ms = new MemoryStream();
                            await netStream.CopyToAsync(ms);
                            ms.Position = 0;

                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = 200;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                            _cachedThumb = bmp;
                        }
                    }
                    snap.Thumbnail = _cachedThumb;
                }
            }
            catch { }

            // If no external media is playing and local Music Folder player is active, show local music in Smart Notch
            if (includeLocal && (!snap.HasSession || !snap.IsPlaying) && MusicWindow.TryGetLocalMediaSnapshot(out var localSnap))
            {
                if (!snap.HasSession || localSnap.IsPlaying)
                    return localSnap;
            }

            return snap;
        }

        public static async Task MediaPlayPauseAsync()
        {
            if (MusicWindow.IsLocalPlaybackActive())
            {
                MusicWindow.ControlLocal("playpause");
                return;
            }
            try
            {
                _smtcManager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                var s = _smtcManager?.GetCurrentSession();
                if (s != null) await s.TryTogglePlayPauseAsync();
            }
            catch { }
        }

        public static async Task MediaNextAsync()
        {
            if (MusicWindow.IsLocalPlaybackActive())
            {
                MusicWindow.ControlLocal("next");
                return;
            }
            try
            {
                _smtcManager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                var s = _smtcManager?.GetCurrentSession();
                if (s != null) await s.TrySkipNextAsync();
            }
            catch { }
        }

        public static async Task MediaPrevAsync()
        {
            if (MusicWindow.IsLocalPlaybackActive())
            {
                MusicWindow.ControlLocal("prev");
                return;
            }
            try
            {
                _smtcManager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                var s = _smtcManager?.GetCurrentSession();
                if (s != null) await s.TrySkipPreviousAsync();
            }
            catch { }
        }

        public static async Task MediaSeekAsync(TimeSpan position)
        {
            if (MusicWindow.IsLocalPlaybackActive())
            {
                MusicWindow.ControlLocal("seek", position);
                return;
            }
            try
            {
                _smtcManager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                var s = _smtcManager?.GetCurrentSession();
                if (s != null) await s.TryChangePlaybackPositionAsync(position.Ticks);
            }
            catch { }
        }

        public static (int percent, bool charging) GetBattery()
        {
            var ps = Forms.SystemInformation.PowerStatus;
            int pct = (int)Math.Clamp(Math.Round(ps.BatteryLifePercent * 100), 0, 100);
            bool charging = ps.PowerLineStatus == Forms.PowerLineStatus.Online;
            return (pct, charging);
        }

        public static Task<(bool connected, string ssid)> GetWifiStatusAsync()
        {
            return Task.Run(() =>
            {
                // 1. Prefer WinRT NetworkInformation (works reliably on Windows 11 24H2+)
                try
                {
                    var internetProfile = NetworkInformation.GetInternetConnectionProfile();
                    if (internetProfile != null && internetProfile.IsWlanConnectionProfile)
                    {
                        string? ssid = internetProfile.WlanConnectionProfileDetails?.GetConnectedSsid();
                        if (!string.IsNullOrWhiteSpace(ssid))
                            return (true, ssid.Trim());
                        if (!string.IsNullOrWhiteSpace(internetProfile.ProfileName))
                            return (true, internetProfile.ProfileName.Trim());
                        return (true, "Connected");
                    }

                    foreach (var profile in NetworkInformation.GetConnectionProfiles())
                    {
                        if (profile.IsWlanConnectionProfile &&
                            profile.GetNetworkConnectivityLevel() >= NetworkConnectivityLevel.LocalAccess)
                        {
                            string? ssid = profile.WlanConnectionProfileDetails?.GetConnectedSsid();
                            if (!string.IsNullOrWhiteSpace(ssid))
                                return (true, ssid.Trim());
                            if (!string.IsNullOrWhiteSpace(profile.ProfileName))
                                return (true, profile.ProfileName.Trim());
                            return (true, "Connected");
                        }
                    }
                }
                catch { }

                // 2. Fallback to netsh wlan show interfaces
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "netsh.exe",
                        Arguments = "wlan show interfaces",
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        RedirectStandardOutput = true
                    };
                    using var proc = Process.Start(psi);
                    if (proc == null) return (false, "Disconnected");
                    string output = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(1800);

                    bool isConnected = false;
                    string ssid = "";
                    string profileName = "";
                    foreach (string rawLine in output.Split('\n'))
                    {
                        string line = rawLine.Trim();
                        if (line.StartsWith("State", StringComparison.OrdinalIgnoreCase))
                        {
                            int idx = line.IndexOf(':');
                            if (idx > 0 && line[(idx + 1)..].Trim().Equals("connected", StringComparison.OrdinalIgnoreCase))
                                isConnected = true;
                        }
                        else if (line.StartsWith("SSID", StringComparison.OrdinalIgnoreCase) &&
                                 !line.StartsWith("BSSID", StringComparison.OrdinalIgnoreCase))
                        {
                            int idx = line.IndexOf(':');
                            if (idx > 0)
                                ssid = line[(idx + 1)..].Trim();
                        }
                        else if (line.StartsWith("Profile", StringComparison.OrdinalIgnoreCase))
                        {
                            int idx = line.IndexOf(':');
                            if (idx > 0)
                                profileName = line[(idx + 1)..].Trim();
                        }
                    }

                    if (isConnected)
                    {
                        if (!string.IsNullOrWhiteSpace(ssid)) return (true, ssid);
                        if (!string.IsNullOrWhiteSpace(profileName)) return (true, profileName);
                        return (true, "Connected");
                    }
                }
                catch { }
                return (false, "Disconnected");
            });
        }

        public static async Task<(bool isOn, string label)> GetBluetoothStatusAsync()
        {
            try
            {
                bool btOn = false;
                var radios = await Radio.GetRadiosAsync();
                foreach (var radio in radios)
                {
                    if (radio.Kind == RadioKind.Bluetooth)
                    {
                        btOn = radio.State == RadioState.On;
                        break;
                    }
                }

                if (!btOn) return (false, "Off");

                // 1. Connected Bluetooth Classic devices (headphones, speakers, mice, etc.)
                try
                {
                    string classicSelector = BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
                    var classicDevices = await DeviceInformation.FindAllAsync(classicSelector);
                    foreach (var dev in classicDevices)
                    {
                        if (!string.IsNullOrWhiteSpace(dev.Name))
                            return (true, dev.Name.Trim());
                    }
                }
                catch { }

                // 2. Connected Bluetooth LE devices
                try
                {
                    string bleSelector = BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
                    var bleDevices = await DeviceInformation.FindAllAsync(bleSelector);
                    foreach (var dev in bleDevices)
                    {
                        if (!string.IsNullOrWhiteSpace(dev.Name))
                            return (true, dev.Name.Trim());
                    }
                }
                catch { }

                // 3. Fallback AEP connected query
                try
                {
                    string aqs = "System.Devices.Aep.IsConnected:=System.StructuredQueryType.Boolean#True AND " +
                                 "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR " +
                                 "System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\")";
                    var devices = await DeviceInformation.FindAllAsync(aqs);
                    foreach (var dev in devices)
                    {
                        if (!string.IsNullOrWhiteSpace(dev.Name))
                            return (true, dev.Name.Trim());
                    }
                }
                catch { }

                return (true, "On");
            }
            catch
            {
                return (false, "Settings");
            }
        }

        public static async Task<WeatherSnapshot> GetWeatherAsync(string city)
        {
            var res = new WeatherSnapshot { City = string.IsNullOrWhiteSpace(city) ? "Bhopal" : city.Trim() };
            try
            {
                string geoUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(res.City)}&count=1&language=en&format=json";
                using var geoDoc = JsonDocument.Parse(await Http.GetStringAsync(geoUrl));
                if (!geoDoc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
                {
                    res.Condition = "City not found";
                    return res;
                }

                var first = results[0];
                double lat = first.GetProperty("latitude").GetDouble();
                double lon = first.GetProperty("longitude").GetDouble();
                if (first.TryGetProperty("name", out var nameEl))
                    res.City = nameEl.GetString() ?? res.City;

                string wUrl = $"https://api.open-meteo.com/v1/forecast?latitude={lat.ToString(System.Globalization.CultureInfo.InvariantCulture)}&longitude={lon.ToString(System.Globalization.CultureInfo.InvariantCulture)}&current_weather=true";
                using var wDoc = JsonDocument.Parse(await Http.GetStringAsync(wUrl));
                var cw = wDoc.RootElement.GetProperty("current_weather");
                double temp = cw.GetProperty("temperature").GetDouble();
                int code = cw.GetProperty("weathercode").GetInt32();

                res.TempText = $"{Math.Round(temp)}°C";
                res.Condition = WeatherCodeToText(code);
            }
            catch
            {
                res.Condition = "Offline";
            }
            return res;
        }

        private static string WeatherCodeToText(int code) => code switch
        {
            0 => "Clear Sky",
            1 or 2 => "Partly Cloudy",
            3 => "Overcast",
            45 or 48 => "Foggy",
            51 or 53 or 55 => "Drizzle",
            61 or 63 or 65 => "Rain",
            71 or 73 or 75 => "Snow",
            80 or 81 or 82 => "Showers",
            95 or 96 or 99 => "Thunderstorm",
            _ => "Cloudy"
        };

        #region Fast Persistent Brightness Control (Zero Per-Tick Process Spawn)

        private static Process? _brightWorker;
        private static readonly System.Threading.SemaphoreSlim _brightLock = new(1, 1);
        private static int _pendingBrightness = -1;
        private static int _brightnessWriterRunning;
        private static DateTime _lastLocalBrightnessWrite = DateTime.MinValue;

        private static bool EnsureBrightnessWorker()
        {
            try
            {
                if (_brightWorker != null && !_brightWorker.HasExited)
                    return true;

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoLogo -NoProfile -WindowStyle Hidden -Command -",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                _brightWorker = Process.Start(psi);
                return _brightWorker != null;
            }
            catch
            {
                _brightWorker = null;
                return false;
            }
        }

        public static void ShutdownBrightnessWorker()
        {
            try
            {
                if (_brightWorker != null && !_brightWorker.HasExited)
                    _brightWorker.Kill();
            }
            catch { }
            _brightWorker = null;
        }

        public enum BrightnessReadStatus { Ok, Skipped, Unsupported }

        public static async Task<(BrightnessReadStatus Status, int Level)> GetBrightnessAsync()
        {
            // Skip polling right after a local slider drag so the slider never snaps backward or shows N/A
            if ((DateTime.UtcNow - _lastLocalBrightnessWrite).TotalMilliseconds < 600)
                return (BrightnessReadStatus.Skipped, 0);

            if (!await _brightLock.WaitAsync(150))
                return (BrightnessReadStatus.Skipped, 0);

            try
            {
                return await Task.Run<(BrightnessReadStatus, int)>(() =>
                {
                    if (!EnsureBrightnessWorker() || _brightWorker == null)
                        return (BrightnessReadStatus.Skipped, 0);
                    try
                    {
                        _brightWorker.StandardInput.WriteLine(
                            "try { $b = (Get-WmiObject -Namespace root/WMI -Class WmiMonitorBrightness -ErrorAction Stop).CurrentBrightness; " +
                            "if ($null -ne $b) { [Console]::WriteLine('B:' + $b) } else { [Console]::WriteLine('B:UNSUP') } } catch { [Console]::WriteLine('B:UNSUP') }");
                        _brightWorker.StandardInput.Flush();

                        while (true)
                        {
                            string? line = _brightWorker.StandardOutput.ReadLine();
                            if (line == null) break;
                            line = line.Trim();
                            if (line.StartsWith("B:", StringComparison.Ordinal))
                            {
                                string valStr = line[2..];
                                if (int.TryParse(valStr, out int val))
                                    return (BrightnessReadStatus.Ok, Math.Clamp(val, 0, 100));
                                return (BrightnessReadStatus.Unsupported, 0);
                            }
                        }
                    }
                    catch
                    {
                        ShutdownBrightnessWorker();
                    }
                    return (BrightnessReadStatus.Skipped, 0);
                });
            }
            finally
            {
                _brightLock.Release();
            }
        }

        public static void SetBrightnessAsync(int percent)
        {
            int level = Math.Clamp(percent, 5, 100);
            _lastLocalBrightnessWrite = DateTime.UtcNow;
            System.Threading.Interlocked.Exchange(ref _pendingBrightness, level);

            if (System.Threading.Interlocked.CompareExchange(ref _brightnessWriterRunning, 1, 0) != 0)
                return;

            Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        int next = System.Threading.Interlocked.Exchange(ref _pendingBrightness, -1);
                        if (next < 0) break;

                        await _brightLock.WaitAsync();
                        try
                        {
                            if (EnsureBrightnessWorker() && _brightWorker != null)
                            {
                                _brightWorker.StandardInput.WriteLine(
                                    $"try {{ if ($null -eq $script:bm) {{ $script:bm = Get-WmiObject -Namespace root/WMI -Class WmiMonitorBrightnessMethods -ErrorAction Stop }}; $script:bm.WmiSetBrightness(0,{next}) | Out-Null; [Console]::WriteLine('OK') }} catch {{ $script:bm = $null; [Console]::WriteLine('ERR') }}");
                                _brightWorker.StandardInput.Flush();

                                while (true)
                                {
                                    string? line = _brightWorker.StandardOutput.ReadLine();
                                    if (line == null) break;
                                    string trimmed = line.Trim();
                                    if (trimmed == "OK" || trimmed == "ERR") break;
                                }
                            }
                            _lastLocalBrightnessWrite = DateTime.UtcNow;
                        }
                        catch
                        {
                            ShutdownBrightnessWorker();
                        }
                        finally
                        {
                            _brightLock.Release();
                        }
                    }
                }
                finally
                {
                    System.Threading.Interlocked.Exchange(ref _brightnessWriterRunning, 0);
                    if (System.Threading.Volatile.Read(ref _pendingBrightness) >= 0)
                        SetBrightnessAsync(System.Threading.Volatile.Read(ref _pendingBrightness));
                }
            });
        }

        #endregion

        #region Native CoreAudio Master Volume + Real-Time Sync + Live Audio Peak Meter (Zero NuGet)

        private static int _zeroPeakTicks;
        private static IAudioEndpointVolume? _monitoredVolumeEndpoint;
        private static VolumeCallbackImpl? _volumeCallback;
        public static event Action<int>? MasterVolumeChanged;

        public static void StartVolumeMonitoring()
        {
            if (_monitoredVolumeEndpoint != null) return;
            try
            {
                _monitoredVolumeEndpoint = GetEndpointVolume();
                if (_monitoredVolumeEndpoint != null)
                {
                    _volumeCallback = new VolumeCallbackImpl();
                    _monitoredVolumeEndpoint.RegisterControlChangeNotify(_volumeCallback);
                }
            }
            catch
            {
                _monitoredVolumeEndpoint = null;
                _volumeCallback = null;
            }
        }

        public static void StopVolumeMonitoring()
        {
            try
            {
                if (_monitoredVolumeEndpoint != null && _volumeCallback != null)
                    _monitoredVolumeEndpoint.UnregisterControlChangeNotify(_volumeCallback);
                if (_monitoredVolumeEndpoint != null)
                    Marshal.ReleaseComObject(_monitoredVolumeEndpoint);
            }
            catch { }
            _monitoredVolumeEndpoint = null;
            _volumeCallback = null;
        }

        private sealed class VolumeCallbackImpl : IAudioEndpointVolumeCallback
        {
            public int OnNotify(IntPtr pNotify)
            {
                try
                {
                    if (pNotify != IntPtr.Zero)
                    {
                        var data = Marshal.PtrToStructure<AUDIO_VOLUME_NOTIFICATION_DATA>(pNotify);
                        int pct = (int)Math.Clamp(Math.Round(data.fMasterVolume * 100f), 0, 100);
                        MasterVolumeChanged?.Invoke(pct);
                    }
                }
                catch { }
                return 0;
            }
        }

        public static float GetAudioPeakLevel()
        {
            try
            {
                _cachedMeter ??= GetAudioMeter();
                if (_cachedMeter == null) return 0f;
                int hr = _cachedMeter.GetPeakValue(out float peak);
                if (hr != 0)
                {
                    try { Marshal.ReleaseComObject(_cachedMeter); } catch { }
                    _cachedMeter = null;
                    _zeroPeakTicks = 0;
                    return 0f;
                }

                // If the user switched audio output (e.g., Bluetooth headphones), re-acquire default endpoint meter
                if (peak < 0.001f)
                {
                    _zeroPeakTicks++;
                    if (_zeroPeakTicks >= 30)
                    {
                        _zeroPeakTicks = 0;
                        try { Marshal.ReleaseComObject(_cachedMeter); } catch { }
                        _cachedMeter = null;
                    }
                }
                else
                {
                    _zeroPeakTicks = 0;
                }

                return Math.Clamp(peak, 0f, 1f);
            }
            catch
            {
                _cachedMeter = null;
                _zeroPeakTicks = 0;
                return 0f;
            }
        }

        public static int GetMasterVolume()
        {
            try
            {
                var ep = GetEndpointVolume();
                if (ep == null) return 50;
                ep.GetMasterVolumeLevelScalar(out float level);
                Marshal.ReleaseComObject(ep);
                return (int)Math.Clamp(Math.Round(level * 100), 0, 100);
            }
            catch { return 50; }
        }

        public static void SetMasterVolume(int percent)
        {
            try
            {
                var ep = GetEndpointVolume();
                if (ep == null) return;
                ep.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, Guid.Empty);
                Marshal.ReleaseComObject(ep);
            }
            catch { }
        }

        public static void ToggleMute()
        {
            try
            {
                var ep = GetEndpointVolume();
                if (ep == null) return;
                ep.GetMute(out bool muted);
                ep.SetMute(!muted, Guid.Empty);
                Marshal.ReleaseComObject(ep);
            }
            catch { }
        }

        private static IAudioEndpointVolume? GetEndpointVolume()
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            enumerator.GetDefaultAudioEndpoint(0, 1, out var device);
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, 23, IntPtr.Zero, out object obj);
            Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
            return obj as IAudioEndpointVolume;
        }

        private static IAudioMeterInformation? GetAudioMeter()
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            enumerator.GetDefaultAudioEndpoint(0, 1, out var device);
            Guid iid = typeof(IAudioMeterInformation).GUID;
            device.Activate(ref iid, 23, IntPtr.Zero, out object obj);
            Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
            return obj as IAudioMeterInformation;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AUDIO_VOLUME_NOTIFICATION_DATA
        {
            public Guid guidEventContext;
            public int bMuted;
            public float fMasterVolume;
            public uint nChannels;
            public float afChannelVolumes;
        }

        [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolumeCallback
        {
            [PreserveSig] int OnNotify(IntPtr pNotify);
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int NotImpl1();
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
            [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
            [PreserveSig] int NotImpl3();
            [PreserveSig] int NotImpl4();
            [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, Guid pguidEventContext);
            [PreserveSig] int NotImpl5();
            [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
            [PreserveSig] int NotImpl6();
            [PreserveSig] int NotImpl7();
            [PreserveSig] int NotImpl8();
            [PreserveSig] int NotImpl9();
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, Guid pguidEventContext);
            [PreserveSig] int GetMute(out bool pbMute);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float pfPeak);
        }

        #endregion
    }
}
