using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;

namespace WidgetsV3
{
    public sealed class ScreenTimeAppEntry
    {
        public string Name { get; init; } = "";
        public int Seconds { get; init; }
        public string Category { get; init; } = "Other";
        public string ColorHex { get; init; } = "#3B82F6";
        public string BadgeHex { get; init; } = "#3B82F6";
        public string Monogram { get; init; } = "A";
        public ImageSource? Icon { get; init; }
    }

    public sealed class ScreenTimeSlotSummary
    {
        public int SlotIndex { get; init; } // 0..11 (each slot = 2 hours: 0=12a-2a, ..., 11=10p-12a)
        public int BlueSeconds { get; init; }
        public int TealSeconds { get; init; }
        public int OrangeSeconds { get; init; }
        public int GraySeconds { get; init; }
        public int TotalSeconds => BlueSeconds + TealSeconds + OrangeSeconds + GraySeconds;
    }

    public sealed class ScreenTimeDayTotal
    {
        public DateTime Date { get; init; }
        public string DayLabel { get; init; } = "";
        public int TotalSeconds { get; init; }
        public bool IsToday { get; init; }
    }

    public sealed class ScreenTimeData
    {
        // Key = "yyyy-MM-dd", Value = Dictionary<AppName, Seconds>
        public Dictionary<string, Dictionary<string, int>> Days { get; set; } = new();

        // Key = "yyyy-MM-dd", Value = Dictionary<Slot0To11, Dictionary<Category, Seconds>>
        public Dictionary<string, Dictionary<int, Dictionary<string, int>>> HourlyBuckets { get; set; } = new();

        // Key = AppDisplayName, Value = Executable Path (for extracting real Windows app icons)
        public Dictionary<string, string> AppPaths { get; set; } = new();

        // User-defined opt-out list (app names or website keywords never tracked or shown)
        public List<string> ExcludedItems { get; set; } = new();
    }

    public static class ScreenTimeService
    {
        private static readonly string StorePath = Path.Combine(ConfigService.AppDataDir, "screentime.json");
        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

        private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "chrome", "msedge", "brave", "firefox", "opera", "opera_gx", "vivaldi", "arc", "waterfox", "librewolf"
        };

        private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "WidgetsV3", "LockApp", "SearchHost", "ShellExperienceHost", "StartMenuExperienceHost",
            "ApplicationFrameHost", "Idle", "System", "dwm", "ScreenClippingHost", "SnippingTool",
            "tor", "firefox-tor"
        };

        private static readonly string[] PrivateTitleMarkers =
        {
            "incognito", "inprivate", "private browsing", "private window", "(private)", "tor browser"
        };

        private static readonly Dictionary<string, string> FriendlyProcessNames = new(StringComparer.OrdinalIgnoreCase)
        {
            ["chrome"] = "Chrome",
            ["msedge"] = "Edge",
            ["brave"] = "Brave",
            ["firefox"] = "Firefox",
            ["opera"] = "Opera",
            ["opera_gx"] = "Opera GX",
            ["vivaldi"] = "Vivaldi",
            ["arc"] = "Arc",
            ["Code"] = "Visual Studio Code",
            ["devenv"] = "Visual Studio",
            ["Resolve"] = "DaVinci Resolve",
            ["Discord"] = "Discord",
            ["Spotify"] = "Spotify",
            ["WhatsApp"] = "WhatsApp",
            ["Telegram"] = "Telegram",
            ["Slack"] = "Slack",
            ["ms-teams"] = "Teams",
            ["WINWORD"] = "Word",
            ["EXCEL"] = "Excel",
            ["POWERPNT"] = "PowerPoint",
            ["WindowsTerminal"] = "Terminal",
            ["powershell"] = "PowerShell",
            ["pwsh"] = "PowerShell",
            ["cmd"] = "Command Prompt",
            ["notepad"] = "Notepad",
            ["Notion"] = "Notion",
            ["Obsidian"] = "Obsidian",
            ["Figma"] = "Figma",
            ["Photoshop"] = "Photoshop",
            ["AfterFX"] = "After Effects",
            ["Premiere Pro"] = "Premiere Pro",
            ["blender"] = "Blender",
            ["obs64"] = "OBS Studio",
            ["steam"] = "Steam",
            ["steamwebhelper"] = "Steam",
            ["vlc"] = "VLC",
            ["GitHubDesktop"] = "GitHub Desktop",
            ["Postman"] = "Postman"
        };

        private static readonly (string Keyword, string Label)[] BrowserSiteRules =
        {
            ("youtube", "YouTube"),
            ("netflix", "Netflix"),
            ("instagram", "Instagram"),
            ("github", "GitHub"),
            ("reddit", "Reddit"),
            ("chatgpt", "ChatGPT"),
            ("gemini", "Gemini"),
            ("twitch", "Twitch"),
            ("linkedin", "LinkedIn"),
            ("prime video", "Prime Video"),
            ("hotstar", "Hotstar"),
            ("whatsapp", "WhatsApp"),
            ("gmail", "Gmail"),
            ("google docs", "Google Docs"),
            ("google sheets", "Google Sheets"),
            ("stackoverflow", "Stack Overflow"),
            ("stack overflow", "Stack Overflow")
        };

        private static readonly HashSet<string> WebSiteLabels = new(
            BrowserSiteRules.Select(r => r.Label),
            StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, (string Hex, string Monogram)> BrandBadges = new(StringComparer.OrdinalIgnoreCase)
        {
            ["YouTube"] = ("#DC2626", "▶"),
            ["Netflix"] = ("#E50914", "N"),
            ["WhatsApp"] = ("#22C55E", "W"),
            ["Instagram"] = ("#E1306C", "IG"),
            ["Spotify"] = ("#1DB954", "♪"),
            ["Discord"] = ("#5865F2", "D"),
            ["Visual Studio Code"] = ("#007ACC", "{ }"),
            ["VS Code"] = ("#007ACC", "{ }"),
            ["Visual Studio"] = ("#8B5CF6", "VS"),
            ["GitHub"] = ("#334155", "GH"),
            ["GitHub Desktop"] = ("#475569", "GH"),
            ["Reddit"] = ("#FF4500", "R"),
            ["ChatGPT"] = ("#10A37F", "G"),
            ["Gemini"] = ("#3B82F6", "✦"),
            ["Twitch"] = ("#9146FF", "Tw"),
            ["LinkedIn"] = ("#0A66C2", "in"),
            ["Prime Video"] = ("#00A8E1", "P"),
            ["Hotstar"] = ("#1D4ED8", "H"),
            ["Gmail"] = ("#EA4335", "M"),
            ["Google Docs"] = ("#2563EB", "D"),
            ["Google Sheets"] = ("#16A34A", "S"),
            ["Stack Overflow"] = ("#F48024", "SO"),
            ["Chrome"] = ("#2563EB", "C"),
            ["Edge"] = ("#0284C7", "E"),
            ["Brave"] = ("#FB542B", "B"),
            ["Firefox"] = ("#EA580C", "F"),
            ["Telegram"] = ("#229ED9", "T"),
            ["Slack"] = ("#7C3AED", "#"),
            ["Teams"] = ("#4F46E5", "T"),
            ["Notion"] = ("#334155", "N"),
            ["Obsidian"] = ("#7C3AED", "O"),
            ["Figma"] = ("#EC4899", "F"),
            ["Steam"] = ("#1E3A8A", "S"),
            ["VLC"] = ("#EA580C", "V"),
            ["Terminal"] = ("#334155", ">_"),
            ["PowerShell"] = ("#2563EB", "PS")
        };

        private static readonly HashSet<string> ProductivityLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            "VS Code", "Visual Studio Code", "Visual Studio", "DaVinci Resolve", "GitHub", "GitHub Desktop",
            "Word", "Excel", "PowerPoint", "Terminal", "PowerShell", "Command Prompt", "Notion", "Obsidian",
            "Figma", "Photoshop", "After Effects", "Premiere Pro", "Blender", "OBS Studio", "Postman",
            "ChatGPT", "Gemini", "Google Docs", "Google Sheets", "Stack Overflow", "Notepad"
        };

        private static readonly HashSet<string> BrowsingSocialLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            "Chrome", "Edge", "Brave", "Firefox", "Opera", "Opera GX", "Vivaldi", "Arc",
            "Discord", "WhatsApp", "Telegram", "Slack", "Teams", "Gmail", "LinkedIn", "Reddit"
        };

        private static readonly HashSet<string> EntertainmentLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            "YouTube", "Netflix", "Instagram", "Spotify", "Twitch", "Prime Video", "Hotstar", "Steam", "VLC"
        };

        private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

        private static ScreenTimeData _data = new();
        private static DispatcherTimer? _timer;
        private static int _ticksSinceSave;
        private static bool _loaded;

        public static event Action? Updated;

        public static void EnsureStarted()
        {
            if (!_loaded) Load();
            if (_timer != null) return;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += (_, _) => SampleTick();
            _timer.Start();
        }

        public static void StopIfUnused()
        {
            if (_timer != null)
            {
                _timer.Stop();
                _timer = null;
            }
            Flush();
        }

        public static void Flush()
        {
            if (!_loaded) return;
            try
            {
                Directory.CreateDirectory(ConfigService.AppDataDir);
                PruneOldDays();
                File.WriteAllText(StorePath, JsonSerializer.Serialize(_data, JsonOpts));
            }
            catch { }
        }

        public static void ResetToday()
        {
            if (!_loaded) Load();
            string key = TodayKey();
            _data.Days[key] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            _data.HourlyBuckets[key] = new Dictionary<int, Dictionary<string, int>>();
            Flush();
            Updated?.Invoke();
        }

        public static List<string> GetExcludedItems()
        {
            if (!_loaded) Load();
            _data.ExcludedItems ??= new();
            return _data.ExcludedItems.ToList();
        }

        public static bool AddExcludedItem(string rawName)
        {
            if (!_loaded) Load();
            string name = (rawName ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name)) return false;

            _data.ExcludedItems ??= new();
            if (_data.ExcludedItems.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return false;

            _data.ExcludedItems.Add(name);
            Flush();
            Updated?.Invoke();
            return true;
        }

        public static void RemoveExcludedItem(string name)
        {
            if (!_loaded) Load();
            if (_data.ExcludedItems == null || string.IsNullOrWhiteSpace(name)) return;

            int removed = _data.ExcludedItems.RemoveAll(x => x.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                Flush();
                Updated?.Invoke();
            }
        }

        public static bool IsExcluded(string label, string? windowTitle = null, string? procName = null)
        {
            if (_data.ExcludedItems == null || _data.ExcludedItems.Count == 0) return false;
            string lLabel = (label ?? "").ToLowerInvariant();
            string lTitle = (windowTitle ?? "").ToLowerInvariant();
            string lProc = (procName ?? "").ToLowerInvariant();

            foreach (string raw in _data.ExcludedItems)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string ex = raw.Trim().ToLowerInvariant();
                if (lLabel.Equals(ex, StringComparison.Ordinal) || lLabel.Contains(ex, StringComparison.Ordinal))
                    return true;
                if (!string.IsNullOrEmpty(lTitle) && lTitle.Contains(ex, StringComparison.Ordinal))
                    return true;
                if (!string.IsNullOrEmpty(lProc) && (lProc.Equals(ex, StringComparison.Ordinal) || lProc.Contains(ex, StringComparison.Ordinal)))
                    return true;
            }
            return false;
        }

        public static (int TotalSeconds, List<ScreenTimeAppEntry> TopApps) GetTodaySummary(int maxApps = 3)
        {
            if (!_loaded) Load();
            string key = TodayKey();
            if (!_data.Days.TryGetValue(key, out var map) || map.Count == 0)
                return (0, new List<ScreenTimeAppEntry>());

            var visible = map.Where(kv => kv.Value > 0 && !IsExcluded(kv.Key)).ToList();
            int total = 0;
            foreach (var kv in visible) total += kv.Value;

            var ordered = visible
                .OrderByDescending(kv => kv.Value)
                .Take(maxApps)
                .Select(kv =>
                {
                    string catKey = GetCategory(kv.Key);
                    var (badgeHex, mono) = GetBrandBadge(kv.Key, catKey);
                    return new ScreenTimeAppEntry
                    {
                        Name = kv.Key,
                        Seconds = kv.Value,
                        Category = GetCategoryDisplayName(catKey),
                        ColorHex = GetCategoryColorHex(catKey),
                        BadgeHex = badgeHex,
                        Monogram = mono,
                        Icon = GetAppIcon(kv.Key)
                    };
                })
                .ToList();

            return (total, ordered);
        }

        public static List<ScreenTimeSlotSummary> GetToday12Slots()
        {
            if (!_loaded) Load();
            string key = TodayKey();
            _data.HourlyBuckets ??= new();
            _data.HourlyBuckets.TryGetValue(key, out var dayBuckets);

            var result = new List<ScreenTimeSlotSummary>(12);
            for (int slot = 0; slot < 12; slot++)
            {
                int blue = 0, teal = 0, orange = 0, gray = 0;
                if (dayBuckets != null && dayBuckets.TryGetValue(slot, out var cats))
                {
                    cats.TryGetValue("blue", out blue);
                    cats.TryGetValue("teal", out teal);
                    cats.TryGetValue("orange", out orange);
                    cats.TryGetValue("gray", out gray);
                }
                result.Add(new ScreenTimeSlotSummary
                {
                    SlotIndex = slot,
                    BlueSeconds = blue,
                    TealSeconds = teal,
                    OrangeSeconds = orange,
                    GraySeconds = gray
                });
            }
            return result;
        }

        public static (int ProductivitySec, int BrowsingSec, int EntertainmentSec, int OtherSec) GetTodayCategoryTotals()
        {
            if (!_loaded) Load();
            string key = TodayKey();
            if (!_data.Days.TryGetValue(key, out var map) || map.Count == 0)
                return (0, 0, 0, 0);

            int prod = 0, brow = 0, ent = 0, other = 0;
            foreach (var kv in map)
            {
                if (kv.Value <= 0 || IsExcluded(kv.Key)) continue;
                switch (GetCategory(kv.Key))
                {
                    case "blue": prod += kv.Value; break;
                    case "teal": brow += kv.Value; break;
                    case "orange": ent += kv.Value; break;
                    default: other += kv.Value; break;
                }
            }
            return (prod, brow, ent, other);
        }

        public static List<ScreenTimeDayTotal> GetLast7DaysTotals()
        {
            if (!_loaded) Load();
            var list = new List<ScreenTimeDayTotal>(7);
            DateTime today = DateTime.Today;
            for (int offset = 6; offset >= 0; offset--)
            {
                DateTime d = today.AddDays(-offset);
                string key = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                int total = 0;
                if (_data.Days.TryGetValue(key, out var map))
                {
                    foreach (var kv in map)
                    {
                        if (kv.Value > 0 && !IsExcluded(kv.Key))
                            total += kv.Value;
                    }
                }
                list.Add(new ScreenTimeDayTotal
                {
                    Date = d,
                    DayLabel = d.ToString("ddd", CultureInfo.InvariantCulture),
                    TotalSeconds = total,
                    IsToday = offset == 0
                });
            }
            return list;
        }

        public static (int AverageSeconds, int TrackedDays, int? PercentDiffToday) GetDailyAverageStats()
        {
            var days = GetLast7DaysTotals();
            var pastActive = days.Where(d => !d.IsToday && d.TotalSeconds > 0).ToList();
            int todaySec = days.LastOrDefault()?.TotalSeconds ?? 0;

            if (pastActive.Count == 0)
            {
                int activeCount = todaySec > 0 ? 1 : 0;
                return (todaySec, activeCount, null);
            }

            int avgAll = (int)Math.Round(days.Where(d => d.TotalSeconds > 0).Average(d => d.TotalSeconds));
            double pastAvg = pastActive.Average(d => d.TotalSeconds);
            int? pctDiff = pastAvg > 0
                ? (int)Math.Round(((todaySec - pastAvg) / pastAvg) * 100.0)
                : null;

            return (avgAll, days.Count(d => d.TotalSeconds > 0), pctDiff);
        }

        public static (string WindowLabel, int Seconds) GetPeakSlotToday()
        {
            var slots = GetToday12Slots();
            var best = slots.OrderByDescending(s => s.TotalSeconds).FirstOrDefault();
            if (best == null || best.TotalSeconds <= 0)
                return ("—", 0);
            return (FormatSlotRange(best.SlotIndex), best.TotalSeconds);
        }

        public static string FormatSlotRange(int slotIndex)
        {
            int startHr = slotIndex * 2;
            int endHr = (startHr + 2) % 24;
            string Fmt(int h) => h == 0 ? "12 AM" : h < 12 ? $"{h} AM" : h == 12 ? "12 PM" : $"{h - 12} PM";
            return $"{Fmt(startHr)} – {Fmt(endHr)}";
        }

        public static string FormatDuration(int totalSeconds)
        {
            if (totalSeconds < 60) return $"{totalSeconds}s";
            int mins = totalSeconds / 60;
            int hrs = mins / 60;
            int remMins = mins % 60;
            return hrs > 0 ? $"{hrs}h {remMins}m" : $"{mins}m";
        }

        public static ImageSource? GetAppIcon(string appName)
        {
            if (string.IsNullOrWhiteSpace(appName)) return null;
            // Web sites (YouTube, Netflix, etc.) look cleaner with their brand badge than a generic browser icon
            if (WebSiteLabels.Contains(appName)) return null;

            if (IconCache.TryGetValue(appName, out var cached))
                return cached;

            ImageSource? loaded = null;
            try
            {
                if (_data.AppPaths != null &&
                    _data.AppPaths.TryGetValue(appName, out string? path) &&
                    !string.IsNullOrWhiteSpace(path) &&
                    File.Exists(path))
                {
                    using Drawing.Icon? ico = Drawing.Icon.ExtractAssociatedIcon(path);
                    if (ico != null)
                    {
                        var bmp = Imaging.CreateBitmapSourceFromHIcon(
                            ico.Handle,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromWidthAndHeight(32, 32));
                        bmp.Freeze();
                        loaded = bmp;
                    }
                }
            }
            catch
            {
                loaded = null;
            }

            IconCache[appName] = loaded;
            return loaded;
        }

        private static (string Hex, string Monogram) GetBrandBadge(string label, string catKey)
        {
            if (BrandBadges.TryGetValue(label, out var b))
                return b;

            string mono = label.Length >= 1 ? label.Substring(0, 1).ToUpperInvariant() : "?";
            return (GetCategoryColorHex(catKey), mono);
        }

        private static string GetCategory(string label)
        {
            if (ProductivityLabels.Contains(label)) return "blue";
            if (BrowsingSocialLabels.Contains(label)) return "teal";
            if (EntertainmentLabels.Contains(label)) return "orange";
            return "gray";
        }

        private static string GetCategoryDisplayName(string cat) => cat switch
        {
            "blue" => "Productivity",
            "teal" => "Browsing & Social",
            "orange" => "Entertainment",
            _ => "Other"
        };

        private static string GetCategoryColorHex(string cat) => cat switch
        {
            "blue" => "#3B82F6",
            "teal" => "#14B8A6",
            "orange" => "#EA580C",
            _ => "#52525B"
        };

        private static void SampleTick()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;

            double idleSec = GetIdleSeconds();
            if (idleSec >= 120.0 && !IsFullscreenWindow(hwnd))
                return;

            string title = GetWindowTitle(hwnd);

            // STRICT PRIVACY GUARD: Never track, count, or store private/incognito browsing under any circumstances
            if (IsPrivateTitle(title))
                return;

            var (procName, exePath) = GetProcessInfo(hwnd);
            if (string.IsNullOrWhiteSpace(procName)) return;
            if (IgnoredProcesses.Contains(procName)) return;

            if (procName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(title) || title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase)))
                return;

            string label = ResolveDisplayName(procName, title);
            if (string.IsNullOrWhiteSpace(label)) return;

            // USER OPT-OUT GUARD: Never track opted-out apps or websites (even inside browser tabs)
            if (IsExcluded(label, title, procName))
                return;

            // Remember executable path for real Windows app icon extraction (skip website labels)
            if (!string.IsNullOrWhiteSpace(exePath) && !WebSiteLabels.Contains(label))
            {
                _data.AppPaths ??= new(StringComparer.OrdinalIgnoreCase);
                if (!_data.AppPaths.ContainsKey(label))
                {
                    _data.AppPaths[label] = exePath;
                    IconCache.Remove(label);
                }
            }

            string key = TodayKey();
            if (!_data.Days.TryGetValue(key, out var map))
            {
                map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                _data.Days[key] = map;
            }
            map[label] = map.TryGetValue(label, out int cur) ? cur + 2 : 2;

            // Record into 2-hour stacked bar bucket
            _data.HourlyBuckets ??= new();
            if (!_data.HourlyBuckets.TryGetValue(key, out var dayBuckets))
            {
                dayBuckets = new Dictionary<int, Dictionary<string, int>>();
                _data.HourlyBuckets[key] = dayBuckets;
            }
            int slot = Math.Clamp(DateTime.Now.Hour / 2, 0, 11);
            if (!dayBuckets.TryGetValue(slot, out var slotCats))
            {
                slotCats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                dayBuckets[slot] = slotCats;
            }
            string cat = GetCategory(label);
            slotCats[cat] = slotCats.TryGetValue(cat, out int catSec) ? catSec + 2 : 2;

            _ticksSinceSave++;
            if (_ticksSinceSave >= 15)
            {
                _ticksSinceSave = 0;
                Flush();
            }

            Updated?.Invoke();
        }

        private static bool IsPrivateTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return false;
            string lower = title.ToLowerInvariant();
            foreach (string marker in PrivateTitleMarkers)
            {
                if (lower.Contains(marker, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static string ResolveDisplayName(string procName, string title)
        {
            if (BrowserProcesses.Contains(procName) && !string.IsNullOrWhiteSpace(title))
            {
                string lower = title.ToLowerInvariant();
                foreach (var (kw, siteLabel) in BrowserSiteRules)
                {
                    if (lower.Contains(kw, StringComparison.Ordinal))
                        return siteLabel;
                }
            }

            if (FriendlyProcessNames.TryGetValue(procName, out string? friendly))
                return friendly;

            if (procName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
                return "File Explorer";

            return procName.Length > 1
                ? char.ToUpperInvariant(procName[0]) + procName.Substring(1)
                : procName.ToUpperInvariant();
        }

        private static void Load()
        {
            _loaded = true;
            try
            {
                if (File.Exists(StorePath))
                {
                    var loaded = JsonSerializer.Deserialize<ScreenTimeData>(File.ReadAllText(StorePath));
                    if (loaded?.Days != null)
                        _data = loaded;
                    _data.HourlyBuckets ??= new();
                    _data.AppPaths ??= new(StringComparer.OrdinalIgnoreCase);
                    _data.ExcludedItems ??= new();
                }
            }
            catch
            {
                _data = new ScreenTimeData();
            }
        }

        private static void PruneOldDays()
        {
            DateTime cutoff = DateTime.Today.AddDays(-14);
            var oldKeys = _data.Days.Keys
                .Where(k => DateTime.TryParseExact(k, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d < cutoff)
                .ToList();
            foreach (string k in oldKeys)
            {
                _data.Days.Remove(k);
                _data.HourlyBuckets?.Remove(k);
            }
        }

        private static string TodayKey() => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string GetWindowTitle(IntPtr hwnd)
        {
            try
            {
                var sb = new StringBuilder(256);
                int len = GetWindowText(hwnd, sb, sb.Capacity);
                return len > 0 ? sb.ToString() : "";
            }
            catch { return ""; }
        }

        private static (string? ProcName, string? ExePath) GetProcessInfo(IntPtr hwnd)
        {
            try
            {
                GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == 0) return (null, null);
                using var proc = Process.GetProcessById((int)pid);
                string name = proc.ProcessName;
                string? path = null;
                try { path = proc.MainModule?.FileName; } catch { }
                return (name, path);
            }
            catch { return (null, null); }
        }

        private static double GetIdleSeconds()
        {
            try
            {
                var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
                if (!GetLastInputInfo(ref info)) return 0;
                uint idleMs = unchecked((uint)Environment.TickCount - info.dwTime);
                return idleMs / 1000.0;
            }
            catch { return 0; }
        }

        private static bool IsFullscreenWindow(IntPtr hwnd)
        {
            try
            {
                if (!GetWindowRect(hwnd, out RECT rect)) return false;
                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                int sw = (int)SystemParameters.PrimaryScreenWidth;
                int sh = (int)SystemParameters.PrimaryScreenHeight;
                return w >= sw - 8 && h >= sh - 8;
            }
            catch { return false; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    }
}
