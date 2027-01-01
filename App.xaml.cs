using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace WidgetsV3
{
    public partial class App : Application
    {
        public static App? Instance { get; private set; }
        public static bool IsExiting { get; private set; }

        private Mutex? _mutex;
        private Forms.NotifyIcon? _trayIcon;
        private Forms.ToolStripMenuItem? _trayNotchItem;
        private Drawing.Icon? _customTrayIcon;
        private ControlCenterWindow? _controlCenter;
        private SmartNotchWindow? _smartNotch;
        private readonly Dictionary<string, DesktopWidgetWindow> _widgets = new Dictionary<string, DesktopWidgetWindow>();
        private readonly List<WeatherWindow> _weatherWidgets = new List<WeatherWindow>();

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Instance = this;

            _mutex = new Mutex(true, "WidgetsV3_SingleInstance", out bool createdNew);
            if (!createdNew)
            {
                Shutdown();
                return;
            }

            ConfigService.Load();

            // Launch enabled widgets
            foreach (string id in new[] { "clock", "smartnotch", "weather", "sysmon", "photos", "music", "calendar", "tasks", "notes", "screentime" })
            {
                if (ConfigService.Current.EnabledWidgets.TryGetValue(id, out bool isOn) && isOn)
                    SetWidgetEnabled(id, true, save: false);
            }

            SetupTrayIcon();
            RegisterGlobalHotkeys();

            bool isStartupLaunch = Array.Exists(e.Args, a => a.Equals("--startup", StringComparison.OrdinalIgnoreCase));
            if (!isStartupLaunch)
                ShowControlCenter();

            // Quietly check GitHub Releases a few seconds after startup
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                await UpdateService.CheckForUpdatesAsync(manual: false);
            });
        }

        public void SetWidgetEnabled(string widgetId, bool enabled, bool save = true)
        {
            if (save)
            {
                ConfigService.Current.EnabledWidgets[widgetId] = enabled;
                ConfigService.Save();
            }

            if (widgetId == "smartnotch")
            {
                if (enabled)
                {
                    if (_smartNotch == null)
                    {
                        _smartNotch = new SmartNotchWindow();
                        _smartNotch.Show();
                    }
                }
                else if (_smartNotch != null)
                {
                    _smartNotch.AllowClose = true;
                    _smartNotch.Close();
                    _smartNotch = null;
                }
                SyncControlCenterIfOpen();
                return;
            }

            if (widgetId == "weather")
            {
                if (enabled)
                {
                    if (ConfigService.Current.WeatherCities.Count == 0)
                    {
                        ConfigService.Current.WeatherCities.Add("Bhopal");
                        ConfigService.Save();
                    }
                    SyncWeatherWindows();
                }
                else
                {
                    CloseAllWeatherWindows();
                }
                SyncControlCenterIfOpen();
                return;
            }

            if (enabled)
            {
                if (_widgets.ContainsKey(widgetId)) return;

                DesktopWidgetWindow? widget = widgetId switch
                {
                    "clock" => new ClockWindow(),
                    "sysmon" => new SystemMonitorWindow(),
                    "photos" => new PhotosWindow(),
                    "music" => new MusicWindow(),
                    "calendar" => new CalendarWindow(),
                    "tasks" => new TasksWindow(),
                    "notes" => new NotesWindow(),
                    "screentime" => new ScreenTimeWindow(),
                    _ => null
                };

                if (widget != null)
                {
                    _widgets[widgetId] = widget;
                    widget.Show();
                }
            }
            else
            {
                if (_widgets.TryGetValue(widgetId, out var widget))
                {
                    _widgets.Remove(widgetId);
                    widget.AllowClose = true;
                    widget.Close();
                }
            }

            SyncControlCenterIfOpen();
        }

        private void SyncControlCenterIfOpen()
        {
            if (_controlCenter != null && _controlCenter.IsVisible)
                _controlCenter.SyncFromConfig();
        }

        public void SyncWeatherWindows()
        {
            bool weatherOn = ConfigService.Current.EnabledWidgets.TryGetValue("weather", out bool en) && en;
            if (!weatherOn)
            {
                CloseAllWeatherWindows();
                return;
            }

            var cities = ConfigService.Current.WeatherCities;
            if (cities.Count == 0)
            {
                CloseAllWeatherWindows();
                return;
            }

            while (_weatherWidgets.Count > cities.Count)
            {
                int last = _weatherWidgets.Count - 1;
                var w = _weatherWidgets[last];
                _weatherWidgets.RemoveAt(last);
                w.AllowClose = true;
                w.Close();
            }

            for (int i = 0; i < _weatherWidgets.Count; i++)
            {
                if (!_weatherWidgets[i].CityName.Equals(cities[i], StringComparison.OrdinalIgnoreCase))
                    _ = _weatherWidgets[i].LoadWeatherAsync(cities[i]);
            }

            for (int i = _weatherWidgets.Count; i < cities.Count; i++)
            {
                var w = new WeatherWindow(i, cities[i]);
                _weatherWidgets.Add(w);
                w.Show();
            }
        }

        private void CloseAllWeatherWindows()
        {
            foreach (var w in _weatherWidgets)
            {
                w.AllowClose = true;
                w.Close();
            }
            _weatherWidgets.Clear();
        }

        public void ResetAllPositions()
        {
            foreach (var widget in _widgets.Values)
                widget.ResetPosition();

            foreach (var w in _weatherWidgets)
                w.ResetPosition();
        }

        public void ShowControlCenter(string? tab = null)
        {
            if (_controlCenter == null)
                _controlCenter = new ControlCenterWindow();

            _controlCenter.SyncFromConfig();
            if (!string.IsNullOrWhiteSpace(tab))
                _controlCenter.SelectTab(tab);
            _controlCenter.Show();
            _controlCenter.WindowState = WindowState.Normal;
            _controlCenter.Activate();
        }

        private void SetupTrayIcon()
        {
            var menu = new Forms.ContextMenuStrip
            {
                Renderer = new DarkTrayRenderer(),
                ShowImageMargin = false,
                Font = new Drawing.Font("Segoe UI", 9.5f, Drawing.FontStyle.Regular),
                BackColor = Drawing.Color.FromArgb(17, 21, 31),
                ForeColor = Drawing.Color.FromArgb(241, 245, 249),
                Padding = new Forms.Padding(4)
            };

            AddTrayItem(menu, "Open Control Center", (_, _) => ShowControlCenter());
            _trayNotchItem = AddTrayItem(menu, GetNotchTrayLabel(), (_, _) =>
            {
                bool isOn = _smartNotch != null;
                SetWidgetEnabled("smartnotch", !isOn);
            });
            AddTrayItem(menu, "Check for Updates", (_, _) => _ = UpdateService.CheckForUpdatesAsync(manual: true));
            menu.Items.Add(new Forms.ToolStripSeparator());
            AddTrayItem(menu, "Quit", (_, _) => QuitApp());

            menu.Opening += (_, _) =>
            {
                if (_trayNotchItem != null)
                    _trayNotchItem.Text = GetNotchTrayLabel();
            };

            _customTrayIcon = CreateBrandTrayIcon();
            _trayIcon = new Forms.NotifyIcon
            {
                Icon = _customTrayIcon ?? Drawing.SystemIcons.Application,
                Text = "SnapIsle",
                Visible = true,
                ContextMenuStrip = menu
            };
            _trayIcon.DoubleClick += (_, _) => ShowControlCenter();
        }

        private string GetNotchTrayLabel() => _smartNotch != null ? "Turn Off Smart Notch" : "Turn On Smart Notch";

        private static Forms.ToolStripMenuItem AddTrayItem(Forms.ContextMenuStrip menu, string text, EventHandler onClick)
        {
            var item = new Forms.ToolStripMenuItem(text)
            {
                ForeColor = Drawing.Color.FromArgb(241, 245, 249),
                Padding = new Forms.Padding(10, 5, 16, 5)
            };
            item.Click += onClick;
            menu.Items.Add(item);
            return item;
        }

        private static Drawing.Bitmap RenderBrandBitmap(int size)
        {
            var bmp = new Drawing.Bitmap(size, size);
            using var g = Drawing.Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);

            float s = size / 32f;

            // Rounded dark obsidian badge
            using var bgPath = CreateRoundedRect(new Drawing.RectangleF(2 * s, 2 * s, 28 * s, 28 * s), 8 * s);
            using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 13, 17, 25));
            using var borderPen = new Drawing.Pen(Drawing.Color.FromArgb(130, 56, 189, 248), 1.4f * s);
            g.FillPath(bgBrush, bgPath);
            g.DrawPath(borderPen, bgPath);

            // Signature 4-point cyan sparkle star
            var star = new[]
            {
                new Drawing.PointF(16f * s, 6.2f * s),
                new Drawing.PointF(18.7f * s, 13.3f * s),
                new Drawing.PointF(25.8f * s, 16f * s),
                new Drawing.PointF(18.7f * s, 18.7f * s),
                new Drawing.PointF(16f * s, 25.8f * s),
                new Drawing.PointF(13.3f * s, 18.7f * s),
                new Drawing.PointF(6.2f * s, 16f * s),
                new Drawing.PointF(13.3f * s, 13.3f * s)
            };
            using var starBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 56, 189, 248));
            g.FillPolygon(starBrush, star);
            return bmp;
        }

        public static ImageSource? CreateBrandWindowIcon()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Assets/SnapIsle.png", UriKind.Absolute);
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = uri;
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch
            {
                try
                {
                    using var bmp = RenderBrandBitmap(64);
                    using var ms = new MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    ms.Position = 0;
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.StreamSource = ms;
                    img.EndInit();
                    img.Freeze();
                    return img;
                }
                catch { return null; }
            }
        }

        private static Drawing.Icon? CreateBrandTrayIcon()
        {
            try
            {
                var sri = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/SnapIsle.ico", UriKind.Absolute));
                if (sri?.Stream != null)
                {
                    using var stream = sri.Stream;
                    return new Drawing.Icon(stream, 32, 32);
                }
            }
            catch { }

            try
            {
                using var bmp = RenderBrandBitmap(32);
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using var temp = Drawing.Icon.FromHandle(hIcon);
                    return (Drawing.Icon)temp.Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
            catch
            {
                return null;
            }
        }

        private static GraphicsPath CreateRoundedRect(Drawing.RectangleF rect, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int HOTKEY_NOTES_ID = 9001;
        private const uint MOD_ALT = 0x0001;
        private const uint VK_N = 0x4E;
        private const int WM_HOTKEY = 0x0312;
        private System.Windows.Interop.HwndSource? _hotkeySource;

        private void RegisterGlobalHotkeys()
        {
            try
            {
                var p = new System.Windows.Interop.HwndSourceParameters("WidgetsV3HotkeyHost")
                {
                    Width = 0,
                    Height = 0,
                    WindowStyle = 0
                };
                _hotkeySource = new System.Windows.Interop.HwndSource(p);
                _hotkeySource.AddHook(HotkeyWndProc);
                RegisterHotKey(_hotkeySource.Handle, HOTKEY_NOTES_ID, MOD_ALT, VK_N);
            }
            catch { }
        }

        private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_NOTES_ID)
            {
                handled = true;
                OpenOrFocusQuickNotes();
            }
            return IntPtr.Zero;
        }

        public void OpenOrFocusQuickNotes()
        {
            if (!_widgets.TryGetValue("notes", out var w))
            {
                SetWidgetEnabled("notes", true);
                _widgets.TryGetValue("notes", out w);
            }

            if (w is NotesWindow notes)
                notes.FocusQuickInput();
        }

        public void ShowToastNotification(string title, string body)
        {
            try
            {
                _trayIcon?.ShowBalloonTip(4500, title, body, Forms.ToolTipIcon.Info);
            }
            catch { }
        }

        public void QuitApp()
        {
            IsExiting = true;
            ScreenTimeService.Flush();
            DesktopPinHelper.Shutdown();

            if (_hotkeySource != null)
            {
                try { UnregisterHotKey(_hotkeySource.Handle, HOTKEY_NOTES_ID); } catch { }
                try { _hotkeySource.Dispose(); } catch { }
                _hotkeySource = null;
            }

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            _customTrayIcon?.Dispose();

            foreach (var widget in _widgets.Values)
            {
                widget.AllowClose = true;
                widget.Close();
            }
            _widgets.Clear();

            CloseAllWeatherWindows();

            if (_smartNotch != null)
            {
                _smartNotch.AllowClose = true;
                _smartNotch.Close();
                _smartNotch = null;
            }

            _controlCenter?.Close();
            _mutex?.ReleaseMutex();
            _mutex?.Dispose();
            Shutdown();
        }

        private sealed class DarkTrayRenderer : Forms.ToolStripProfessionalRenderer
        {
            public DarkTrayRenderer() : base(new DarkTrayColors()) { }

            protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
            {
                var rect = new Drawing.Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
                if (e.Item.Selected)
                {
                    using var path = CreateRoundedRect(rect, 5);
                    using var brush = new Drawing.SolidBrush(Drawing.Color.FromArgb(46, 56, 189, 248));
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.FillPath(brush, path);
                }
            }

            protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using var pen = new Drawing.Pen(Drawing.Color.FromArgb(36, 255, 255, 255));
                e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }

            protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
            {
                using var pen = new Drawing.Pen(Drawing.Color.FromArgb(46, 255, 255, 255));
                e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            }
        }

        private sealed class DarkTrayColors : Forms.ProfessionalColorTable
        {
            public override Drawing.Color ToolStripDropDownBackground => Drawing.Color.FromArgb(17, 21, 31);
            public override Drawing.Color MenuBorder => Drawing.Color.FromArgb(46, 255, 255, 255);
            public override Drawing.Color MenuItemBorder => Drawing.Color.Transparent;
            public override Drawing.Color MenuItemSelected => Drawing.Color.FromArgb(46, 56, 189, 248);
            public override Drawing.Color ImageMarginGradientBegin => Drawing.Color.FromArgb(17, 21, 31);
            public override Drawing.Color ImageMarginGradientMiddle => Drawing.Color.FromArgb(17, 21, 31);
            public override Drawing.Color ImageMarginGradientEnd => Drawing.Color.FromArgb(17, 21, 31);
        }
    }
}
