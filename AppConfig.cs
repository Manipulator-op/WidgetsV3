using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace WidgetsV3
{
    public class LocalCalendarEvent
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; } = "";
        public string Time { get; set; } = "";
        public string ColorHex { get; set; } = "#38BDF8"; // #38BDF8 Cyan, #FBBF24 Amber, #FB7185 Rose
        public string ReminderFiredDate { get; set; } = "";
    }

    public class StickyNoteItem
    {
        public string Text { get; set; } = "";
        public bool Done { get; set; }
    }

    public class WidgetPosition
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double? Width { get; set; }
        public double? Height { get; set; }
    }

    public class AppConfig
    {
        public string ThemePreset { get; set; } = "Glass"; // Glass, AMOLED, Invisible, Frost Glass, Obsidian, Nord, Sunset, Custom
        public double Hue { get; set; } = 224;             // 0 - 360
        public double Saturation { get; set; } = 31;       // 0 - 100
        public double Brightness { get; set; } = 10;       // 0 - 100
        public double BackgroundOpacity { get; set; } = 0.55;
        public double BorderOpacity { get; set; } = 0.22;
        public string BorderHex { get; set; } = "#FFFFFF";
        public string TextHex { get; set; } = "#FFFFFF";
        public double CornerRadius { get; set; } = 22;
        public bool LaunchOnStartup { get; set; } = true;
        public string NotchDockEdge { get; set; } = "Top"; // Top, Left, Right
        public double NotchEdgeOffset { get; set; } = 0;   // Slide offset along docked edge (0 = centered)
        public bool NotchShowVolume { get; set; } = true;
        public bool NotchShowBrightness { get; set; } = true;
        public bool NotchShowBattery { get; set; } = true;
        public bool NotchShowWifiBt { get; set; } = true;
        public bool NotchShowCalWeather { get; set; } = true;
        public int NotchAutoHideSeconds { get; set; } = 5; // 0 = Off (always visible)
        public int NotchLastAutoHideSeconds { get; set; } = 5;
        public bool NotchSmartDock { get; set; } = false;

        // Clock widget settings
        public string ClockStyle { get; set; } = "Bold"; // Bold, Minimal, Flip, Analog
        public bool Use24HourClock { get; set; } = false;
        public string WorldClockTimeZoneId { get; set; } = ""; // e.g. "GMT Standard Time", "Tokyo Standard Time"
        public string WorldClockLabel { get; set; } = "";

        // Sticky Notes widget settings
        public string StickyNotesText { get; set; } = "";
        public bool StickyNotesChecklistMode { get; set; } = false;
        public List<StickyNoteItem> StickyNotesChecklist { get; set; } = new List<StickyNoteItem>();

        public List<string> WeatherCities { get; set; } = new List<string> { "Bhopal" };
        public List<string> SysMonOrder { get; set; } = new List<string> { "cpu", "gpu", "ram", "wifi", "disk" };
        public string PhotoMode { get; set; } = "folder"; // single, folder, google
        public string SinglePhotoPath { get; set; } = "";
        public string PhotoFolder { get; set; } = "";
        public int PhotoIntervalSeconds { get; set; } = 10;
        public string MusicFolder { get; set; } = "";

        public Dictionary<string, bool> EnabledWidgets { get; set; } = new Dictionary<string, bool>
        {
            ["clock"] = true,
            ["smartnotch"] = true,
            ["weather"] = true,
            ["photos"] = false,
            ["sysmon"] = false,
            ["music"] = true,
            ["calendar"] = false,
            ["tasks"] = false,
            ["notes"] = false,
            ["screentime"] = false
        };

        public Dictionary<string, WidgetPosition> Positions { get; set; } = new Dictionary<string, WidgetPosition>();

        public Dictionary<string, List<LocalCalendarEvent>> LocalCalendarEvents { get; set; } = new Dictionary<string, List<LocalCalendarEvent>>();
    }

    public class ThemeBrushes
    {
        public Brush CardBackground { get; set; } = Brushes.Transparent;
        public Brush CardBorder { get; set; } = Brushes.Transparent;
        public Brush PrimaryText { get; set; } = Brushes.White;
        public Brush SecondaryText { get; set; } = Brushes.LightGray;
        public double CornerRadius { get; set; } = 22;
    }

    public static class ConfigService
    {
        private const string StartupRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StartupAppName = "WidgetsV3";

        private static readonly string ConfigDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WidgetsV3");

        public static string AppDataDir => ConfigDir;

        private static readonly string ConfigPath = Path.Combine(ConfigDir, "config.json");

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        public static AppConfig Current { get; private set; } = new AppConfig();

        public static event Action<ThemeBrushes>? ThemeChanged;
        public static event Action? NotchSettingsChanged;
        public static event Action? WeatherCitiesChanged;
        public static event Action? PhotosSettingsChanged;
        public static event Action? MusicSettingsChanged;
        public static event Action? ClockSettingsChanged;
        public static event Action? CalendarEventsChanged;

        public static void NotifyNotchChanged()
        {
            Save();
            NotchSettingsChanged?.Invoke();
        }

        public static void NotifyWeatherCitiesChanged()
        {
            Save();
            WeatherCitiesChanged?.Invoke();
        }

        public static void NotifyPhotosChanged()
        {
            Save();
            PhotosSettingsChanged?.Invoke();
        }

        public static void NotifyMusicChanged()
        {
            Save();
            MusicSettingsChanged?.Invoke();
        }

        public static void NotifyClockChanged()
        {
            Save();
            ClockSettingsChanged?.Invoke();
        }

        public static void NotifyCalendarEventsChanged()
        {
            Save();
            CalendarEventsChanged?.Invoke();
        }

        public static void Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath);
                    var loaded = JsonSerializer.Deserialize<AppConfig>(json);
                    if (loaded != null)
                        Current = loaded;
                }
                else
                {
                    Current = new AppConfig();
                    Save();
                }
            }
            catch
            {
                Current = new AppConfig();
            }

            Current.EnabledWidgets ??= new Dictionary<string, bool>();
            Current.Positions ??= new Dictionary<string, WidgetPosition>();
            Current.WeatherCities ??= new List<string> { "Bhopal" };
            Current.LocalCalendarEvents ??= new Dictionary<string, List<LocalCalendarEvent>>();
            Current.StickyNotesChecklist ??= new List<StickyNoteItem>();

            var defaultSysMon = new[] { "cpu", "gpu", "ram", "wifi", "disk" };
            if (Current.SysMonOrder == null || Current.SysMonOrder.Count != 5)
            {
                Current.SysMonOrder = new List<string>(defaultSysMon);
            }
            else
            {
                var valid = new HashSet<string>(defaultSysMon);
                var cleaned = new List<string>();
                foreach (var k in Current.SysMonOrder)
                    if (valid.Contains(k) && !cleaned.Contains(k)) cleaned.Add(k);
                foreach (var k in defaultSysMon)
                    if (!cleaned.Contains(k)) cleaned.Add(k);
                Current.SysMonOrder = cleaned;
            }

            if (!Current.EnabledWidgets.ContainsKey("clock"))
                Current.EnabledWidgets["clock"] = true;

            ApplyStartupRegistry(Current.LaunchOnStartup);
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                string json = JsonSerializer.Serialize(Current, JsonOptions);
                File.WriteAllText(ConfigPath, json);
            }
            catch { }
        }

        public static void NotifyThemeChanged()
        {
            Save();
            ThemeChanged?.Invoke(GetThemeBrushes());
        }

        public static void ApplyPreset(string preset)
        {
            Current.ThemePreset = preset;

            switch (preset)
            {
                case "Glass":
                    Current.Hue = 224;
                    Current.Saturation = 31;
                    Current.Brightness = 10;
                    Current.BackgroundOpacity = 0.55;
                    Current.BorderOpacity = 0.22;
                    Current.BorderHex = "#FFFFFF";
                    Current.TextHex = "#FFFFFF";
                    break;
                case "AMOLED":
                    Current.Hue = 0;
                    Current.Saturation = 0;
                    Current.Brightness = 0;
                    Current.BackgroundOpacity = 0.96;
                    Current.BorderOpacity = 0.14;
                    Current.BorderHex = "#FFFFFF";
                    Current.TextHex = "#FFFFFF";
                    break;
                case "Invisible":
                    Current.BackgroundOpacity = 0.0;
                    Current.BorderOpacity = 0.0;
                    Current.TextHex = "#FFFFFF";
                    break;
            }

            NotifyThemeChanged();
        }

        public static ThemeBrushes GetThemeBrushes()
        {
            Color bgBase = HslToColor(Current.Hue, Current.Saturation, Current.Brightness);
            Color borderBase = ParseHex(Current.BorderHex, Colors.White);
            Color textBase = ParseHex(Current.TextHex, Colors.White);

            byte bgAlpha = (byte)Math.Clamp(Math.Round(Current.BackgroundOpacity * 255), 0, 255);
            byte borderAlpha = (byte)Math.Clamp(Math.Round(Current.BorderOpacity * 255), 0, 255);

            // Keep alpha >= 1 in Invisible mode so you can still click & drag the widget
            bool isInvisible = Current.ThemePreset == "Invisible" || bgAlpha == 0;
            if (isInvisible)
                bgAlpha = 1;

            Brush bgBrush;
            if (isInvisible)
            {
                bgBrush = new SolidColorBrush(Color.FromArgb(1, bgBase.R, bgBase.G, bgBase.B));
            }
            else
            {
                // Subtle top-lit surface depth (slightly brighter top edge fading into base color)
                byte topR = (byte)Math.Min(255, bgBase.R + 14);
                byte topG = (byte)Math.Min(255, bgBase.G + 16);
                byte topB = (byte)Math.Min(255, bgBase.B + 22);
                bgBrush = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(bgAlpha, topR, topG, topB), 0.0),
                        new GradientStop(Color.FromArgb(bgAlpha, bgBase.R, bgBase.G, bgBase.B), 0.45),
                        new GradientStop(Color.FromArgb(bgAlpha, bgBase.R, bgBase.G, bgBase.B), 1.0)
                    },
                    new Point(0.5, 0), new Point(0.5, 1));
            }

            // Directional top-edge specular rim (catches light along the top curve, softens toward the base)
            Brush borderBrush;
            if (borderAlpha == 0)
            {
                borderBrush = Brushes.Transparent;
            }
            else
            {
                byte topRimA = (byte)Math.Clamp((int)Math.Round(borderAlpha * 1.45), 0, 255);
                byte midRimA = (byte)Math.Clamp((int)Math.Round(borderAlpha * 0.72), 0, 255);
                byte botRimA = (byte)Math.Clamp((int)Math.Round(borderAlpha * 0.36), 0, 255);
                borderBrush = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(topRimA, borderBase.R, borderBase.G, borderBase.B), 0.0),
                        new GradientStop(Color.FromArgb(midRimA, borderBase.R, borderBase.G, borderBase.B), 0.38),
                        new GradientStop(Color.FromArgb(botRimA, borderBase.R, borderBase.G, borderBase.B), 1.0)
                    },
                    new Point(0.5, 0), new Point(0.5, 1));
            }

            var primaryText = new SolidColorBrush(Color.FromArgb(255, textBase.R, textBase.G, textBase.B));
            var secondaryText = new SolidColorBrush(Color.FromArgb(185, textBase.R, textBase.G, textBase.B));

            bgBrush.Freeze();
            borderBrush.Freeze();
            primaryText.Freeze();
            secondaryText.Freeze();

            return new ThemeBrushes
            {
                CardBackground = bgBrush,
                CardBorder = borderBrush,
                PrimaryText = primaryText,
                SecondaryText = secondaryText,
                CornerRadius = Current.CornerRadius
            };
        }

        public static Color HslToColor(double hue, double satPercent, double lightPercent)
        {
            double h = ((hue % 360) + 360) % 360;
            double s = Math.Clamp(satPercent, 0, 100) / 100.0;
            double l = Math.Clamp(lightPercent, 0, 100) / 100.0;

            double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = l - c / 2.0;

            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }

            return Color.FromRgb(
                (byte)Math.Round((r + m) * 255),
                (byte)Math.Round((g + m) * 255),
                (byte)Math.Round((b + m) * 255));
        }

        public static void ApplyStartupRegistry(bool enabled)
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartupRunKey, writable: true);
                if (key == null) return;

                if (enabled)
                {
                    string? exePath = Environment.ProcessPath;
                    if (!string.IsNullOrWhiteSpace(exePath) && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        key.SetValue(StartupAppName, $"\"{exePath}\" --startup");
                }
                else
                {
                    key.DeleteValue(StartupAppName, throwOnMissingValue: false);
                }
            }
            catch { }
        }

        public static Color ParseHex(string? hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            try
            {
                string clean = hex.Trim();
                if (!clean.StartsWith("#")) clean = "#" + clean;
                if (ColorConverter.ConvertFromString(clean) is Color c)
                    return c;
            }
            catch { }
            return fallback;
        }
    }
}
