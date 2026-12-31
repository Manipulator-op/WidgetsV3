using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WidgetsV3
{
    public partial class SmartNotchWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 9001;
        private const uint MOD_ALT = 0x0001;
        private const uint VK_SPACE = 0x20;

        private const double ExpandedW = 396;
        private const double ExpandedH = 238;
        private const double SideCollapsedW = 40;
        private const double SideCollapsedH = 148;
        private const double TopCollapsedW = 256;
        private const double TopCollapsedH = 28;
        private const double PageHeight = 188;

        // Exact 12x12 concave bezel ear geometries for Left & Right edges
        private static readonly Geometry LeftDockTopEar = Geometry.Parse("M 0,0 L 0,12 L 12,12 A 12,12 0 0 1 0,0 Z");
        private static readonly Geometry LeftDockBottomEar = Geometry.Parse("M 0,0 L 12,0 A 12,12 0 0 0 0,12 Z");
        private static readonly Geometry RightDockTopEar = Geometry.Parse("M 12,12 L 12,0 A 12,12 0 0 1 0,12 Z");
        private static readonly Geometry RightDockBottomEar = Geometry.Parse("M 0,0 L 12,0 L 12,12 A 12,12 0 0 0 0,0 Z");

        private static readonly Brush ActiveTileBg = new SolidColorBrush(Color.FromRgb(232, 237, 245));
        private static readonly Brush ActiveTileFg = new SolidColorBrush(Color.FromRgb(11, 15, 23));
        private static readonly Brush InactiveTileBg = new SolidColorBrush(Color.FromRgb(22, 26, 35));
        private static readonly Brush InactiveTileFg = Brushes.White;

        public bool AllowClose { get; set; }

        private bool _isExpanded;
        private bool _isHidden;
        private bool _isMusicPlaying;
        private bool _isSeeking;
        private bool _suppressSliders;
        private bool _isDraggingEdge;
        private bool _dragMoved;
        private Point _dragStartScreen;
        private double _dragStartOffset;
        private UIElement? _dragCaptureElement;
        private int _currentPage;
        private int _wheelDeltaAccum;
        private long _lastWheelTick;
        private long _lastPageSwitchTick;
        private TimeSpan _trackDuration = TimeSpan.Zero;

        // Audio visualizer smoothing state
        private readonly double[] _vizLevels = new double[5];
        private double _vizPhase;

        // Quick Timer state
        private int _timerSecondsRemaining;
        private bool _timerRunning;
        private bool _isEditingTimer;

        private readonly DispatcherTimer _tickTimer;
        private readonly DispatcherTimer _vizTimer;
        private readonly DispatcherTimer _hoverIntentTimer;
        private readonly DispatcherTimer _collapseTimer;
        private readonly DispatcherTimer _autoHideTimer;
        private readonly DispatcherTimer _dotsHideTimer;
        private readonly DispatcherTimer _weatherTimer;
        private readonly DispatcherTimer _netStatusTimer;
        private readonly DispatcherTimer _controlsSyncTimer;

        public SmartNotchWindow()
        {
            InitializeComponent();

            SourceInitialized += OnSourceInitialized;
            ConfigService.NotchSettingsChanged += OnNotchSettingsChanged;
            Closed += OnWindowClosed;

            // Crisp hover-intent timer (only expands automatically when Smart Dock is OFF)
            _hoverIntentTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
            _hoverIntentTimer.Tick += (_, _) =>
            {
                _hoverIntentTimer.Stop();
                if (_isDraggingEdge || ConfigService.Current.NotchSmartDock) return;
                if (NotchContainer.IsMouseOver || WakeStrip.IsMouseOver)
                {
                    if (_isHidden) SetHidden(false, animate: true);
                    if (!_isExpanded) SetExpanded(true, animate: true);
                }
            };

            // Fast, non-glitchy collapse/hide on mouse leave (110ms seam grace)
            _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
            _collapseTimer.Tick += (_, _) =>
            {
                _collapseTimer.Stop();
                if (_isDraggingEdge || _isEditingTimer || NotchContainer.IsMouseOver || WakeStrip.IsMouseOver)
                    return;

                if (_isExpanded)
                    SetExpanded(false, animate: true);

                if (ConfigService.Current.NotchSmartDock)
                    SetHidden(true, animate: true);
                else
                    ResetAutoHideTimer();
            };

            _autoHideTimer = new DispatcherTimer();
            _autoHideTimer.Tick += (_, _) =>
            {
                _autoHideTimer.Stop();
                if (_isDraggingEdge || _isExpanded || NotchContainer.IsMouseOver) return;
                if (ConfigService.Current.NotchSmartDock || ConfigService.Current.NotchAutoHideSeconds > 0)
                    SetHidden(true, animate: true);
            };

            _dotsHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _dotsHideTimer.Tick += (_, _) =>
            {
                _dotsHideTimer.Stop();
                DotsContainer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)));
            };

            // 15 FPS live rhythm visualizer timer (auto-paused whenever idle or hidden)
            _vizTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(66) };
            _vizTimer.Tick += (_, _) => TickVisualizer();

            _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _tickTimer.Tick += async (_, _) =>
            {
                TickCountdownTimer();
                await RefreshLiveAsync();
            };

            _weatherTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
            _weatherTimer.Tick += async (_, _) => await RefreshWeatherAsync();

            _netStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            _netStatusTimer.Tick += async (_, _) => await RefreshConnectivityAsync();

            _controlsSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _controlsSyncTimer.Tick += async (_, _) =>
            {
                if (_isExpanded && IsVisible)
                    await SyncBrightnessAsync();
            };

            ApplySettings();
            BuildMiniCalendar();
            SetExpanded(false, animate: false);

            ConfigService.CalendarEventsChanged += OnCalendarEventsChanged;
            ConfigService.ClockSettingsChanged += OnClockFormatChanged;
            SmartNotchServices.MasterVolumeChanged += OnSystemVolumeChanged;
            SmartNotchServices.StartVolumeMonitoring();

            if (ConfigService.Current.NotchSmartDock)
                SetHidden(true, animate: false);
            else
                ResetAutoHideTimer();

            _tickTimer.Start();
            UpdateVisualizerTimerState();
            _weatherTimer.Start();
            _netStatusTimer.Start();

            _ = RefreshLiveAsync();
            _ = RefreshWeatherAsync();
            _ = RefreshConnectivityAsync();
            _ = SyncBrightnessAsync();
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            ex = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));

            RegisterHotKey(hwnd, HOTKEY_ID, MOD_ALT, VK_SPACE);
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                _hoverIntentTimer.Stop();
                _collapseTimer.Stop();
                if (_isHidden)
                {
                    SetHidden(false, animate: true);
                    SetExpanded(true, animate: true);
                    Activate();
                }
                else
                {
                    SetExpanded(!_isExpanded, animate: true);
                    if (_isExpanded) Activate();
                    else if (ConfigService.Current.NotchSmartDock) SetHidden(true, animate: true);
                    else ResetAutoHideTimer();
                }
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void OnNotchSettingsChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplySettings();
                BuildMiniCalendar();
                SetExpanded(_isExpanded, animate: false);
                _ = RefreshWeatherAsync();
            }));
        }

        public void ApplySettings()
        {
            var cfg = ConfigService.Current;

            NotchBody.Background = Brushes.Black;
            NotchBody.BorderBrush = Brushes.Transparent;
            NotchBody.BorderThickness = new Thickness(0);
            LeftEar.Fill = Brushes.Black;
            RightEar.Fill = Brushes.Black;
            SideTopEar.Fill = Brushes.Black;
            SideBottomEar.Fill = Brushes.Black;

            VolumeRow.Visibility = cfg.NotchShowVolume ? Visibility.Visible : Visibility.Collapsed;
            BrightnessRow.Visibility = cfg.NotchShowBrightness ? Visibility.Visible : Visibility.Collapsed;
            WifiTileBtn.Visibility = cfg.NotchShowWifiBt ? Visibility.Visible : Visibility.Collapsed;
            BtTileBtn.Visibility = cfg.NotchShowWifiBt ? Visibility.Visible : Visibility.Collapsed;
            ExpandedBatText.Visibility = cfg.NotchShowBattery ? Visibility.Visible : Visibility.Collapsed;
            ExpandedWeatherBadge.Visibility = cfg.NotchShowCalWeather ? Visibility.Visible : Visibility.Collapsed;
            PageCalWeather.Visibility = cfg.NotchShowCalWeather ? Visibility.Visible : Visibility.Collapsed;
            Dot1.Visibility = cfg.NotchShowCalWeather ? Visibility.Visible : Visibility.Collapsed;

            UpdateModeTilesVisual();
            UpdateCollapsedSlots();

            if (_currentPage >= GetVisiblePageCount())
                _currentPage = 0;

            GoToPage(_currentPage, animate: false, showDots: false);
            PositionOnDockEdge();

            if (cfg.NotchSmartDock)
            {
                if (!_isExpanded && !NotchContainer.IsMouseOver)
                    SetHidden(true, animate: true);
            }
            else if (cfg.NotchAutoHideSeconds <= 0)
            {
                _autoHideTimer.Stop();
                if (_isHidden) SetHidden(false, animate: true);
            }
            else if (!_isExpanded && !_isHidden)
            {
                ResetAutoHideTimer();
            }
        }

        private void UpdateModeTilesVisual()
        {
            var cfg = ConfigService.Current;

            bool autoHideOn = cfg.NotchAutoHideSeconds > 0;
            StyleTile(AutoHideTileBtn, AutoHideTileIcon, AutoHideTileTitle, AutoHideStatusText,
                autoHideOn, autoHideOn ? $"{cfg.NotchAutoHideSeconds}s" : "Off");

            bool smartDockOn = cfg.NotchSmartDock;
            StyleTile(SmartDockTileBtn, SmartDockTileIcon, SmartDockTileTitle, SmartDockStatusText,
                smartDockOn, smartDockOn ? "Click to open" : "Off");
        }

        private static void StyleTile(Button btn, System.Windows.Shapes.Path icon, TextBlock title, TextBlock status, bool isActive, string statusText)
        {
            btn.Background = isActive ? ActiveTileBg : InactiveTileBg;
            btn.BorderBrush = isActive ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            Brush fg = isActive ? ActiveTileFg : InactiveTileFg;
            icon.Fill = fg;
            title.Foreground = fg;
            status.Foreground = fg;
            status.Text = statusText;
        }

        private void UpdateCollapsedSlots()
        {
            var cfg = ConfigService.Current;
            bool smartDockPeek = cfg.NotchSmartDock && !_isExpanded;

            if (smartDockPeek)
            {
                // Smart Dock peek: ONLY show time!
                PillWeatherPanel.Visibility = Visibility.Collapsed;
                PillVizPanel.Visibility = Visibility.Collapsed;
                PillBatteryPanel.Visibility = Visibility.Collapsed;

                SideWeatherPanel.Visibility = Visibility.Collapsed;
                SideVizPanel.Visibility = Visibility.Collapsed;
                SideBatteryPanel.Visibility = Visibility.Collapsed;
                return;
            }

            // Battery visibility
            var batVis = cfg.NotchShowBattery ? Visibility.Visible : Visibility.Collapsed;
            PillBatteryPanel.Visibility = batVis;
            SideBatteryPanel.Visibility = batVis;

            // Music playing swaps Weather -> Live Audio Visualizer
            if (_isMusicPlaying)
            {
                PillWeatherPanel.Visibility = Visibility.Collapsed;
                PillVizPanel.Visibility = Visibility.Visible;
                SideWeatherPanel.Visibility = Visibility.Collapsed;
                SideVizPanel.Visibility = Visibility.Visible;
            }
            else
            {
                var weatherVis = cfg.NotchShowCalWeather ? Visibility.Visible : Visibility.Collapsed;
                PillVizPanel.Visibility = Visibility.Collapsed;
                PillWeatherPanel.Visibility = weatherVis;
                SideVizPanel.Visibility = Visibility.Collapsed;
                SideWeatherPanel.Visibility = weatherVis;
            }
        }

        private int GetVisiblePageCount() => ConfigService.Current.NotchShowCalWeather ? 4 : 3;

        private void PositionOnDockEdge()
        {
            double sw = SystemParameters.PrimaryScreenWidth;
            double sh = SystemParameters.PrimaryScreenHeight;
            string edge = ConfigService.Current.NotchDockEdge;
            double offset = ConfigService.Current.NotchEdgeOffset;

            if (edge == "Left")
            {
                LeftEar.Visibility = Visibility.Collapsed;
                RightEar.Visibility = Visibility.Collapsed;
                SideTopEar.Visibility = Visibility.Visible;
                SideBottomEar.Visibility = Visibility.Visible;
                SideTopEar.HorizontalAlignment = HorizontalAlignment.Left;
                SideBottomEar.HorizontalAlignment = HorizontalAlignment.Left;
                SideTopEar.Data = LeftDockTopEar;
                SideBottomEar.Data = LeftDockBottomEar;

                NotchContainer.HorizontalAlignment = HorizontalAlignment.Left;
                NotchContainer.VerticalAlignment = VerticalAlignment.Center;
                NotchBody.CornerRadius = new CornerRadius(0, 16, 16, 0);
                WakeStrip.Width = 6;
                WakeStrip.Height = SideCollapsedH;
                WakeStrip.HorizontalAlignment = HorizontalAlignment.Left;
                WakeStrip.VerticalAlignment = VerticalAlignment.Center;
                Left = 0;
                Top = Math.Clamp(Math.Round((sh - Height) / 2.0 + offset), 0, Math.Max(0, sh - Height));
            }
            else if (edge == "Right")
            {
                LeftEar.Visibility = Visibility.Collapsed;
                RightEar.Visibility = Visibility.Collapsed;
                SideTopEar.Visibility = Visibility.Visible;
                SideBottomEar.Visibility = Visibility.Visible;
                SideTopEar.HorizontalAlignment = HorizontalAlignment.Right;
                SideBottomEar.HorizontalAlignment = HorizontalAlignment.Right;
                SideTopEar.Data = RightDockTopEar;
                SideBottomEar.Data = RightDockBottomEar;

                NotchContainer.HorizontalAlignment = HorizontalAlignment.Right;
                NotchContainer.VerticalAlignment = VerticalAlignment.Center;
                NotchBody.CornerRadius = new CornerRadius(16, 0, 0, 16);
                WakeStrip.Width = 6;
                WakeStrip.Height = SideCollapsedH;
                WakeStrip.HorizontalAlignment = HorizontalAlignment.Right;
                WakeStrip.VerticalAlignment = VerticalAlignment.Center;
                Left = sw - Width;
                Top = Math.Clamp(Math.Round((sh - Height) / 2.0 + offset), 0, Math.Max(0, sh - Height));
            }
            else // Top — flush with laptop bezel + concave ears
            {
                LeftEar.Visibility = Visibility.Visible;
                RightEar.Visibility = Visibility.Visible;
                SideTopEar.Visibility = Visibility.Collapsed;
                SideBottomEar.Visibility = Visibility.Collapsed;

                NotchContainer.HorizontalAlignment = HorizontalAlignment.Center;
                NotchContainer.VerticalAlignment = VerticalAlignment.Top;
                NotchBody.CornerRadius = new CornerRadius(0, 0, 16, 16);
                WakeStrip.Width = TopCollapsedW;
                WakeStrip.Height = 6;
                WakeStrip.HorizontalAlignment = HorizontalAlignment.Center;
                WakeStrip.VerticalAlignment = VerticalAlignment.Top;
                Left = Math.Clamp(Math.Round((sw - Width) / 2.0 + offset), 0, Math.Max(0, sw - Width));
                Top = 0;
            }

            if (_isHidden) SetHidden(true, animate: false);
        }

        private void SetExpanded(bool expanded, bool animate)
        {
            _isExpanded = expanded;
            string edge = ConfigService.Current.NotchDockEdge;

            double targetW;
            double targetH;

            if (expanded)
            {
                targetW = ExpandedW;
                targetH = ExpandedH;

                CollapsedTopView.Visibility = Visibility.Collapsed;
                CollapsedSideView.Visibility = Visibility.Collapsed;
                ExpandedView.Visibility = Visibility.Visible;

                if (edge == "Top")
                    NotchBody.CornerRadius = new CornerRadius(0, 0, 22, 22);
                else if (edge == "Left")
                    NotchBody.CornerRadius = new CornerRadius(0, 22, 22, 0);
                else
                    NotchBody.CornerRadius = new CornerRadius(22, 0, 0, 22);

                _suppressSliders = true;
                int vol = SmartNotchServices.GetMasterVolume();
                VolumeSlider.Value = vol;
                VolPctText.Text = $"{vol}%";
                _suppressSliders = false;

                _ = SyncBrightnessAsync();
                _ = RefreshConnectivityAsync();
                _controlsSyncTimer.Start();
            }
            else
            {
                _controlsSyncTimer.Stop();
                if (_isEditingTimer) CancelTimerEdit();
                UpdateCollapsedSlots();

                if (edge == "Left" || edge == "Right")
                {
                    targetW = SideCollapsedW;
                    targetH = ConfigService.Current.NotchSmartDock ? 64 : SideCollapsedH;
                    NotchBody.CornerRadius = edge == "Left"
                        ? new CornerRadius(0, 14, 14, 0)
                        : new CornerRadius(14, 0, 0, 14);
                    CollapsedTopView.Visibility = Visibility.Collapsed;
                    CollapsedSideView.Visibility = Visibility.Visible;
                }
                else
                {
                    targetW = ConfigService.Current.NotchSmartDock ? 92 : TopCollapsedW;
                    targetH = TopCollapsedH;
                    NotchBody.CornerRadius = new CornerRadius(0, 0, 16, 16);
                    CollapsedSideView.Visibility = Visibility.Collapsed;
                    CollapsedTopView.Visibility = Visibility.Visible;
                }
            }

            if (expanded)
            {
                NotchBody.BorderBrush = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(52, 255, 255, 255), 0.0),
                        new GradientStop(Color.FromArgb(20, 255, 255, 255), 0.45),
                        new GradientStop(Color.FromArgb(10, 255, 255, 255), 1.0)
                    },
                    new Point(0.5, 0), new Point(0.5, 1));
                NotchBody.BorderThickness = new Thickness(1);
            }
            else
            {
                NotchBody.BorderBrush = Brushes.Transparent;
                NotchBody.BorderThickness = new Thickness(0);
            }

            if (animate)
            {
                IEasingFunction sizeEase = expanded
                    ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 }
                    : new CubicEase { EasingMode = EasingMode.EaseOut };
                var dur = TimeSpan.FromMilliseconds(expanded ? 245 : 175);

                NotchBody.BeginAnimation(WidthProperty, new DoubleAnimation(targetW, dur) { EasingFunction = sizeEase });
                NotchBody.BeginAnimation(HeightProperty, new DoubleAnimation(targetH, dur) { EasingFunction = sizeEase });

                if (expanded)
                {
                    ExpandedView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
                    {
                        BeginTime = TimeSpan.FromMilliseconds(45),
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
                }
                else
                {
                    var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(85));
                    fadeOut.Completed += (_, _) =>
                    {
                        if (!_isExpanded) ExpandedView.Visibility = Visibility.Collapsed;
                    };
                    ExpandedView.BeginAnimation(OpacityProperty, fadeOut);
                }
            }
            else
            {
                NotchBody.BeginAnimation(WidthProperty, null);
                NotchBody.BeginAnimation(HeightProperty, null);
                NotchBody.Width = targetW;
                NotchBody.Height = targetH;
                ExpandedView.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
                ExpandedView.Opacity = expanded ? 1 : 0;
            }
            UpdateVisualizerTimerState();
        }

        private async Task SyncBrightnessAsync()
{
    var (status, level) = await SmartNotchServices.GetBrightnessAsync();
    if (!IsLoaded && !IsVisible) return;
    if (status == SmartNotchServices.BrightnessReadStatus.Skipped) return;

    _suppressSliders = true;
    if (status == SmartNotchServices.BrightnessReadStatus.Ok)
    {
        NotchBrightSlider.IsEnabled = true;
        BrightnessRow.Opacity = 1.0;
        BrightnessRow.ToolTip = null;
        NotchBrightSlider.Value = Math.Clamp(level, NotchBrightSlider.Minimum, NotchBrightSlider.Maximum);
        BrightPctText.Text = $"{level}%";
    }
    else
    {
        NotchBrightSlider.IsEnabled = false;
        BrightnessRow.Opacity = 0.45;
        BrightnessRow.ToolTip = "Brightness control is not supported on this display";
        BrightPctText.Text = "N/A";
    }
    _suppressSliders = false;
}

        private async Task RefreshConnectivityAsync()
        {
            var wifiTask = SmartNotchServices.GetWifiStatusAsync();
            var btTask = SmartNotchServices.GetBluetoothStatusAsync();
            await Task.WhenAll(wifiTask, btTask);

            if (!IsLoaded && !IsVisible) return;

            var (wifiOn, ssid) = wifiTask.Result;
            StyleTile(WifiTileBtn, WifiTileIcon, WifiTileTitle, WifiStatusText, wifiOn, ssid);

            var (btOn, btLabel) = btTask.Result;
            StyleTile(BtTileBtn, BtTileIcon, BtTileTitle, BtStatusText, btOn, btLabel);
        }

        private void ResetAutoHideTimer()
        {
            _autoHideTimer.Stop();
            if (ConfigService.Current.NotchSmartDock) return;

            int sec = ConfigService.Current.NotchAutoHideSeconds;
            if (sec > 0 && !_isExpanded && !_isHidden)
            {
                _autoHideTimer.Interval = TimeSpan.FromSeconds(sec);
                _autoHideTimer.Start();
            }
        }

        private void SetHidden(bool hidden, bool animate)
        {
            _isHidden = hidden;
            string edge = ConfigService.Current.NotchDockEdge;

            double targetX = 0;
            double targetY = 0;
            if (hidden)
            {
                if (edge == "Left") targetX = -42;
                else if (edge == "Right") targetX = 42;
                else targetY = -32;
            }

            WakeStrip.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
            NotchContainer.IsHitTestVisible = !hidden;

            if (animate)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var dur = TimeSpan.FromMilliseconds(180);
                NotchSlideTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, dur) { EasingFunction = ease });
                NotchSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, dur) { EasingFunction = ease });
                NotchContainer.BeginAnimation(OpacityProperty, new DoubleAnimation(hidden ? 0 : 1, dur) { EasingFunction = ease });
            }
            else
            {
                NotchSlideTransform.BeginAnimation(TranslateTransform.XProperty, null);
                NotchSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
                NotchContainer.BeginAnimation(OpacityProperty, null);
                NotchSlideTransform.X = targetX;
                NotchSlideTransform.Y = targetY;
                NotchContainer.Opacity = hidden ? 0 : 1;
            }
            UpdateVisualizerTimerState();
        }

        private void WakeStrip_MouseEnter(object sender, MouseEventArgs e)
        {
            _autoHideTimer.Stop();
            _collapseTimer.Stop();

            if (_isHidden)
                SetHidden(false, animate: true);

            // In Smart Dock mode, hovering only peeks the slim time pill (click to expand)
            if (!ConfigService.Current.NotchSmartDock && !_isExpanded)
                _hoverIntentTimer.Start();
        }

        private void WakeStrip_MouseLeave(object sender, MouseEventArgs e)
        {
            _hoverIntentTimer.Stop();
            if (!NotchContainer.IsMouseOver)
                _collapseTimer.Start();
        }

        private void Notch_MouseEnter(object sender, MouseEventArgs e)
        {
            _autoHideTimer.Stop();
            _collapseTimer.Stop();
            if (_isHidden) SetHidden(false, animate: true);

            if (!ConfigService.Current.NotchSmartDock && !_isExpanded)
                _hoverIntentTimer.Start();
        }

        private void Notch_MouseLeave(object sender, MouseEventArgs e)
        {
            _hoverIntentTimer.Stop();
            if (!_isDraggingEdge && !_isEditingTimer)
                _collapseTimer.Start();
        }

        private void Notch_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_isExpanded) return;
            e.Handled = true;

            long now = Environment.TickCount64;

            // Cooldown after a page switch so touchpad momentum never skips Page 2
            if (now - _lastPageSwitchTick < 450)
            {
                _wheelDeltaAccum = 0;
                return;
            }

            if (now - _lastWheelTick > 220)
                _wheelDeltaAccum = 0;

            _lastWheelTick = now;
            _wheelDeltaAccum += e.Delta;

            // 120 = 1 physical mouse-wheel click; touchpad bursts are caught by the 450ms cooldown above
            if (Math.Abs(_wheelDeltaAccum) < 120)
                return;

            int dir = _wheelDeltaAccum < 0 ? 1 : -1;
            _wheelDeltaAccum = 0;

            int count = GetVisiblePageCount();
            int next = Math.Clamp(_currentPage + dir, 0, count - 1);
            if (next != _currentPage)
            {
                _lastPageSwitchTick = now;
                GoToPage(next, animate: true, showDots: true);
            }
        }

        private void GoToPage(int index, bool animate, bool showDots)
        {
            int count = GetVisiblePageCount();
            _currentPage = Math.Clamp(index, 0, count - 1);
            double targetY = -(_currentPage * PageHeight);

            if (animate)
            {
                var anim = new DoubleAnimation
                {
                    To = targetY,
                    Duration = TimeSpan.FromMilliseconds(240),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                PagesTranslateY.BeginAnimation(TranslateTransform.YProperty, anim);
            }
            else
            {
                PagesTranslateY.BeginAnimation(TranslateTransform.YProperty, null);
                PagesTranslateY.Y = targetY;
            }

            bool hasCal = ConfigService.Current.NotchShowCalWeather;
            int activeDot = (!hasCal && _currentPage >= 1) ? _currentPage + 1 : _currentPage;
            var inactiveBrush = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            var dots = new[] { Dot0, Dot1, Dot2, Dot3 };
            for (int i = 0; i < dots.Length; i++)
            {
                bool active = i == activeDot;
                dots[i].Height = active ? 16 : 5;
                dots[i].Background = active ? Brushes.White : inactiveBrush;
            }

            if (showDots)
            {
                _dotsHideTimer.Stop();
                DotsContainer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.95, TimeSpan.FromMilliseconds(120)));
                _dotsHideTimer.Start();
            }
        }

        private void UpdateVisualizerTimerState()
        {
            bool shouldRun = _isMusicPlaying && !_isHidden && (_isExpanded || !ConfigService.Current.NotchSmartDock);
            if (shouldRun)
            {
                if (!_vizTimer.IsEnabled) _vizTimer.Start();
            }
            else
            {
                if (_vizTimer.IsEnabled) _vizTimer.Stop();
                MusicVizScale0.ScaleY = MusicVizScale1.ScaleY = MusicVizScale2.ScaleY = MusicVizScale3.ScaleY = MusicVizScale4.ScaleY = 0.2;
                PillVizScale0.ScaleY = PillVizScale1.ScaleY = PillVizScale2.ScaleY = PillVizScale3.ScaleY = PillVizScale4.ScaleY = 0.22;
                SideVizScale0.ScaleY = SideVizScale1.ScaleY = SideVizScale2.ScaleY = SideVizScale3.ScaleY = 0.24;
            }
        }

        private void TickVisualizer()
        {
            if (!_isMusicPlaying || _isHidden)
            {
                UpdateVisualizerTimerState();
                return;
            }

            double peak = SmartNotchServices.GetAudioPeakLevel();

            // Boost low-volume tracks subtly; if endpoint peak is silent/unavailable while playing locally, use a smooth rhythmic wave
            double energy = peak > 0.012
                ? Math.Clamp(Math.Pow(peak, 0.58) * 1.25, 0.18, 1.0)
                : 0.52 + 0.34 * Math.Abs(Math.Sin(_vizPhase * 0.55));
            _vizPhase += 0.52;

            double[] weights = { 0.72, 1.0, 0.94, 0.86, 0.68 };
            double[] phases = { 0.0, 1.3, 2.5, 3.7, 4.9 };

            for (int i = 0; i < 5; i++)
            {
                double wave = 0.45 + 0.55 * Math.Sin(_vizPhase * (1.0 + i * 0.19) + phases[i]);
                double target = Math.Clamp(energy * weights[i] * wave, 0.14, 1.0);
                double smooth = target > _vizLevels[i] ? 0.64 : 0.36;
                _vizLevels[i] += (target - _vizLevels[i]) * smooth;
            }

            // Pure GPU ScaleTransform updates (zero layout invalidation)
            if (_isExpanded)
            {
                MusicVizScale0.ScaleY = 0.2 + _vizLevels[0] * 0.8;
                MusicVizScale1.ScaleY = 0.2 + _vizLevels[1] * 0.8;
                MusicVizScale2.ScaleY = 0.2 + _vizLevels[2] * 0.8;
                MusicVizScale3.ScaleY = 0.2 + _vizLevels[3] * 0.8;
                MusicVizScale4.ScaleY = 0.2 + _vizLevels[4] * 0.8;
            }
            else if (!ConfigService.Current.NotchSmartDock)
            {
                PillVizScale0.ScaleY = 0.22 + _vizLevels[0] * 0.78;
                PillVizScale1.ScaleY = 0.22 + _vizLevels[1] * 0.78;
                PillVizScale2.ScaleY = 0.22 + _vizLevels[2] * 0.78;
                PillVizScale3.ScaleY = 0.22 + _vizLevels[3] * 0.78;
                PillVizScale4.ScaleY = 0.22 + _vizLevels[4] * 0.78;

                SideVizScale0.ScaleY = 0.24 + _vizLevels[0] * 0.76;
                SideVizScale1.ScaleY = 0.24 + _vizLevels[1] * 0.76;
                SideVizScale2.ScaleY = 0.24 + _vizLevels[2] * 0.76;
                SideVizScale3.ScaleY = 0.24 + _vizLevels[3] * 0.76;
            }
        }

        private void UpdateNotchClockText()
        {
            DateTime now = DateTime.Now;
            bool is24 = ConfigService.Current.Use24HourClock;
            string tStr = is24 ? now.ToString("HH:mm") : now.ToString("h:mm tt");
            PillTimeText.Text = tStr;
            ExpandedTimeText.Text = tStr;
            SideHourText.Text = is24 ? now.ToString("HH") : now.ToString("hh");
            SideMinText.Text = now.ToString("mm");
        }

        private void OnClockFormatChanged()
        {
            Dispatcher.BeginInvoke(new Action(UpdateNotchClockText));
        }

        private void OnSystemVolumeChanged(int volPct)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (VolumeSlider == null || VolPctText == null) return;
                _suppressSliders = true;
                VolumeSlider.Value = volPct;
                VolPctText.Text = $"{volPct}%";
                _suppressSliders = false;
            }));
        }

        private async Task RefreshLiveAsync()
        {
            UpdateNotchClockText();

            var (bat, charging) = SmartNotchServices.GetBattery();
            string batStr = charging ? $"⚡{bat}%" : $"{bat}%";
            PillBatteryText.Text = batStr;
            ExpandedBatText.Text = batStr;
            SideBatText.Text = $"{bat}%";
            SideBatBolt.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;

            var media = await SmartNotchServices.GetMediaAsync();
            TrackTitleText.Text = media.Title;
            TrackArtistText.Text = media.Artist;
            AlbumArtImg.Source = media.Thumbnail;
            _trackDuration = media.Duration;

            if (_isMusicPlaying != media.IsPlaying)
            {
                _isMusicPlaying = media.IsPlaying;
                UpdateCollapsedSlots();
                UpdateVisualizerTimerState();
            }

            PlayPauseIcon.Data = Geometry.Parse(media.IsPlaying
                ? "M6,19H10V5H6V19M14,5V19H18V5H14Z"
                : "M8,5.14V19.14L19,12.14L8,5.14Z");

            if (!_isSeeking)
            {
                TrackElapsedText.Text = FormatTime(media.Position);
                TrackDurationText.Text = FormatTime(media.Duration);
                SeekSlider.Value = media.Duration.TotalSeconds > 0
                    ? Math.Clamp((media.Position.TotalSeconds / media.Duration.TotalSeconds) * 100.0, 0, 100)
                    : 0;
            }
        }

        private async Task RefreshWeatherAsync()
        {
            string city = ConfigService.Current.WeatherCities.Count > 0
                ? ConfigService.Current.WeatherCities[0]
                : "Bhopal";

            var w = await SmartNotchServices.GetWeatherAsync(city);
            PillTempText.Text = w.TempText;
            SideTempText.Text = w.TempText.Replace("C", "");
            ExpandedWeatherBadge.Text = $"{w.City} • {w.TempText}";
        }

        private void BuildMiniCalendar()
        {
            CalGrid.Children.Clear();
            DateTime now = DateTime.Now;
            CalMonthLabel.Text = now.ToString("MMMM yyyy");

            string[] days = { "S", "M", "T", "W", "T", "F", "S" };
            foreach (string d in days)
            {
                CalGrid.Children.Add(new TextBlock
                {
                    Text = d,
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            DateTime first = new DateTime(now.Year, now.Month, 1);
            int offset = (int)first.DayOfWeek;
            int daysInMonth = DateTime.DaysInMonth(now.Year, now.Month);

            for (int i = 0; i < offset; i++)
                CalGrid.Children.Add(new TextBlock());

            for (int day = 1; day <= daysInMonth; day++)
            {
                bool isToday = day == now.Day;
                string dayKey = new DateTime(now.Year, now.Month, day).ToString("yyyy-MM-dd");
                bool hasLocalEvent = ConfigService.Current.LocalCalendarEvents != null &&
                                     ConfigService.Current.LocalCalendarEvents.TryGetValue(dayKey, out var dayEvents) &&
                                     dayEvents.Count > 0;

                var cell = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = isToday
                        ? Brushes.White
                        : hasLocalEvent
                            ? new SolidColorBrush(Color.FromArgb(44, 56, 189, 248))
                            : Brushes.Transparent,
                    Width = 21,
                    Height = 16,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                cell.Child = new TextBlock
                {
                    Text = day.ToString(),
                    FontSize = 10,
                    FontWeight = isToday || hasLocalEvent ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = isToday ? new SolidColorBrush(Color.FromRgb(8, 10, 15)) : Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                CalGrid.Children.Add(cell);
            }

            string todayKey = now.ToString("yyyy-MM-dd");
            if (ConfigService.Current.LocalCalendarEvents != null &&
                ConfigService.Current.LocalCalendarEvents.TryGetValue(todayKey, out var todayList) &&
                todayList.Count > 0)
            {
                var firstEv = todayList[0];
                string extra = todayList.Count > 1 ? $" (+{todayList.Count - 1})" : "";
                string timePart = string.IsNullOrWhiteSpace(firstEv.Time) ? "" : $"{firstEv.Time} · ";
                CalTodayEventsText.Text = $"Today: {timePart}{firstEv.Title}{extra}";
                CalTodayEventsText.Visibility = Visibility.Visible;
            }
            else
            {
                CalTodayEventsText.Visibility = Visibility.Collapsed;
            }
        }

        private void OnCalendarEventsChanged()
        {
            Dispatcher.BeginInvoke(new Action(BuildMiniCalendar));
        }

        #region File Drop Shelf (Page 4)

        private readonly System.Collections.Generic.List<string> _shelfFiles = new();
        private Point _shelfDragStart;

        private void Notch_PreviewDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                if (_isHidden) SetHidden(false, animate: true);
                if (!_isExpanded) SetExpanded(true, animate: true);
                GoToPage(GetVisiblePageCount() - 1, animate: true, showDots: true);
            }
        }

        private void Notch_PreviewDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Notch_PreviewDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (string f in files)
                {
                    if (!string.IsNullOrWhiteSpace(f) && !_shelfFiles.Contains(f))
                        _shelfFiles.Add(f);
                }
                RenderFileShelf();
            }
            e.Handled = true;
        }

        private void RenderFileShelf()
        {
            ShelfItemsPanel.Children.Clear();
            bool hasFiles = _shelfFiles.Count > 0;
            ShelfEmptyHint.Visibility = hasFiles ? Visibility.Collapsed : Visibility.Visible;
            ShelfScroll.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;
            ClearShelfBtn.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;

            foreach (string filePath in _shelfFiles)
            {
                string path = filePath;
                string name = System.IO.Path.GetFileName(path);
                if (string.IsNullOrEmpty(name)) name = path;

                var chip = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(26, 31, 43)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(44, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(8, 5, 5, 5),
                    Margin = new Thickness(0, 0, 6, 6),
                    Cursor = Cursors.Hand,
                    ToolTip = $"{path}\nDrag out to copy/drop into another app, or double-click to open"
                };

                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock
                {
                    Text = name,
                    Foreground = Brushes.White,
                    FontSize = 11,
                    MaxWidth = 135,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var remBtn = new Button
                {
                    Content = "✕",
                    FontSize = 9.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Margin = new Thickness(6, 0, 0, 0),
                    Cursor = Cursors.Hand
                };
                remBtn.Click += (_, ev) =>
                {
                    ev.Handled = true;
                    _shelfFiles.Remove(path);
                    RenderFileShelf();
                };
                sp.Children.Add(remBtn);

                chip.Child = sp;

                chip.MouseLeftButtonDown += (_, ev) =>
                {
                    _shelfDragStart = ev.GetPosition(chip);
                    if (ev.ClickCount == 2)
                    {
                        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
                    }
                };
                chip.MouseMove += (_, ev) =>
                {
                    if (ev.LeftButton == MouseButtonState.Pressed)
                    {
                        Point cur = ev.GetPosition(chip);
                        if (Math.Abs(cur.X - _shelfDragStart.X) > 6 || Math.Abs(cur.Y - _shelfDragStart.Y) > 6)
                        {
                            var data = new DataObject(DataFormats.FileDrop, new[] { path });
                            DragDrop.DoDragDrop(chip, data, DragDropEffects.Copy | DragDropEffects.Move);
                        }
                    }
                };

                ShelfItemsPanel.Children.Add(chip);
            }
        }

        private void ClearShelf_Click(object sender, RoutedEventArgs e)
        {
            _shelfFiles.Clear();
            RenderFileShelf();
        }

        #endregion

        #region Quick Timer + Click-to-Type Custom Duration

        private void TickCountdownTimer()
        {
            if (!_timerRunning) return;
            if (_timerSecondsRemaining > 0)
            {
                _timerSecondsRemaining--;
                UpdateTimerText();
                if (_timerSecondsRemaining == 0)
                {
                    _timerRunning = false;
                    TimerStartBtn.Content = "Start";
                    System.Media.SystemSounds.Exclamation.Play();
                    App.Instance?.ShowToastNotification("Timer Complete", "Your Smart Notch countdown has finished.");
                }
            }
        }

        private void UpdateTimerText()
        {
            int hrs = _timerSecondsRemaining / 3600;
            int mins = (_timerSecondsRemaining % 3600) / 60;
            int secs = _timerSecondsRemaining % 60;
            TimerDisplayText.Text = hrs > 0
                ? $"{hrs}:{mins:D2}:{secs:D2}"
                : $"{mins}:{secs:D2}";
        }

        private void TimerDisplay_Click(object sender, MouseButtonEventArgs e)
        {
            _isEditingTimer = true;
            _collapseTimer.Stop();
            int initSec = _timerSecondsRemaining > 0 ? _timerSecondsRemaining : 300;
            TimerHourBox.Text = (initSec / 3600).ToString("D2");
            TimerMinBox.Text = ((initSec % 3600) / 60).ToString("D2");
            TimerSecBox.Text = (initSec % 60).ToString("D2");

            TimerNormalPanel.Visibility = Visibility.Collapsed;
            TimerPickerPanel.Visibility = Visibility.Visible;
            Activate();
            TimerMinBox.Focus();
            TimerMinBox.SelectAll();
            e.Handled = true;
        }

        private void TimerBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb) tb.SelectAll();
        }

        private void TimerBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CommitTimerEdit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CancelTimerEdit();
                e.Handled = true;
            }
        }

        private void TimerBox_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            int delta = e.Delta > 0 ? 1 : -1;
            if (sender == TimerHourBox) StepTimerBox(TimerHourBox, delta, 23);
            else if (sender == TimerMinBox) StepTimerBox(TimerMinBox, delta, 59);
            else if (sender == TimerSecBox) StepTimerBox(TimerSecBox, delta, 59);
            e.Handled = true;
        }

        private void TimerStep_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tag) return;
            switch (tag)
            {
                case "H+": StepTimerBox(TimerHourBox, 1, 23); break;
                case "H-": StepTimerBox(TimerHourBox, -1, 23); break;
                case "M+": StepTimerBox(TimerMinBox, 1, 59); break;
                case "M-": StepTimerBox(TimerMinBox, -1, 59); break;
                case "S+": StepTimerBox(TimerSecBox, 1, 59); break;
                case "S-": StepTimerBox(TimerSecBox, -1, 59); break;
            }
        }

        private static void StepTimerBox(TextBox box, int delta, int max)
        {
            int.TryParse(box.Text, out int val);
            val = (val + delta + (max + 1)) % (max + 1);
            box.Text = val.ToString("D2");
        }

        private void TimerPickerApply_Click(object sender, RoutedEventArgs e) => CommitTimerEdit();
        private void TimerPickerCancel_Click(object sender, RoutedEventArgs e) => CancelTimerEdit();

        private void CancelTimerEdit()
        {
            _isEditingTimer = false;
            TimerPickerPanel.Visibility = Visibility.Collapsed;
            TimerNormalPanel.Visibility = Visibility.Visible;
        }

        private void CommitTimerEdit()
        {
            if (!_isEditingTimer) return;
            _isEditingTimer = false;
            TimerPickerPanel.Visibility = Visibility.Collapsed;
            TimerNormalPanel.Visibility = Visibility.Visible;

            int.TryParse(TimerHourBox.Text, out int h);
            int.TryParse(TimerMinBox.Text, out int m);
            int.TryParse(TimerSecBox.Text, out int s);
            h = Math.Clamp(h, 0, 23);
            m = Math.Clamp(m, 0, 59);
            s = Math.Clamp(s, 0, 59);

            int totalSec = h * 3600 + m * 60 + s;
            if (totalSec > 0)
            {
                _timerSecondsRemaining = totalSec;
                _timerRunning = true;
                TimerStartBtn.Content = "Pause";
                UpdateTimerText();
            }
        }

        private void TimerPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int mins))
            {
                _timerSecondsRemaining = mins * 60;
                _timerRunning = true;
                TimerStartBtn.Content = "Pause";
                UpdateTimerText();
            }
        }

        private void TimerStart_Click(object sender, RoutedEventArgs e)
        {
            if (_timerSecondsRemaining == 0) _timerSecondsRemaining = 5 * 60;
            _timerRunning = !_timerRunning;
            TimerStartBtn.Content = _timerRunning ? "Pause" : "Start";
            UpdateTimerText();
        }

        private void TimerReset_Click(object sender, RoutedEventArgs e)
        {
            _timerRunning = false;
            _timerSecondsRemaining = 0;
            TimerStartBtn.Content = "Start";
            UpdateTimerText();
        }

        #endregion

        private static string FormatTime(TimeSpan t) =>
            t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

        private void SeekSlider_DragStart(object sender, MouseButtonEventArgs e) => _isSeeking = true;

        private async void SeekSlider_DragEnd(object sender, MouseButtonEventArgs e)
        {
            _isSeeking = false;
            if (_trackDuration.TotalSeconds > 0)
            {
                var target = TimeSpan.FromSeconds((SeekSlider.Value / 100.0) * _trackDuration.TotalSeconds);
                await SmartNotchServices.MediaSeekAsync(target);
            }
        }

        private async void PlayPause_Click(object sender, RoutedEventArgs e) => await SmartNotchServices.MediaPlayPauseAsync();
        private async void PrevTrack_Click(object sender, RoutedEventArgs e) => await SmartNotchServices.MediaPrevAsync();
        private async void NextTrack_Click(object sender, RoutedEventArgs e) => await SmartNotchServices.MediaNextAsync();

        private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_suppressSliders || VolPctText == null) return;
            int v = (int)Math.Round(VolumeSlider.Value);
            VolPctText.Text = $"{v}%";
            SmartNotchServices.SetMasterVolume(v);
        }

        private void BrightSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_suppressSliders || BrightPctText == null) return;
            int b = (int)Math.Round(NotchBrightSlider.Value);
            BrightPctText.Text = $"{b}%";
            SmartNotchServices.SetBrightnessAsync(b);
        }

        private void DragEdge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            _isDraggingEdge = true;
            _dragMoved = false;
            _hoverIntentTimer.Stop();
            _collapseTimer.Stop();
            _autoHideTimer.Stop();
            _dragStartScreen = PointToScreen(e.GetPosition(this));
            _dragStartOffset = ConfigService.Current.NotchEdgeOffset;
            _dragCaptureElement = sender as UIElement;
            _dragCaptureElement?.CaptureMouse();
            e.Handled = true;
        }

        private void DragEdge_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDraggingEdge) return;
            Point cur = PointToScreen(e.GetPosition(this));
            if (!_dragMoved && (Math.Abs(cur.X - _dragStartScreen.X) > 4 || Math.Abs(cur.Y - _dragStartScreen.Y) > 4))
                _dragMoved = true;

            if (!_dragMoved) return;

            var dpi = VisualTreeHelper.GetDpi(this);
            string edge = ConfigService.Current.NotchDockEdge;

            double sw = SystemParameters.PrimaryScreenWidth;
            double sh = SystemParameters.PrimaryScreenHeight;
            double maxOffset = (edge == "Left" || edge == "Right")
                ? Math.Max(0, (sh - Height) / 2.0)
                : Math.Max(0, (sw - Width) / 2.0);

            double delta = (edge == "Left" || edge == "Right")
                ? (cur.Y - _dragStartScreen.Y) / dpi.DpiScaleY
                : (cur.X - _dragStartScreen.X) / dpi.DpiScaleX;

            ConfigService.Current.NotchEdgeOffset = Math.Round(Math.Clamp(_dragStartOffset + delta, -maxOffset, maxOffset));
            PositionOnDockEdge();
        }

        private void DragEdge_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDraggingEdge) return;
            _isDraggingEdge = false;
            _dragCaptureElement?.ReleaseMouseCapture();
            _dragCaptureElement = null;

            if (_dragMoved)
            {
                ConfigService.Save();
            }
            else if (!_isExpanded)
            {
                // Click on collapsed pill expands it (essential for Smart Dock mode!)
                SetExpanded(true, animate: true);
            }

            e.Handled = true;
        }

        private void BtnAutoHideTile_Click(object sender, RoutedEventArgs e)
        {
            var cfg = ConfigService.Current;
            if (cfg.NotchAutoHideSeconds > 0)
            {
                cfg.NotchLastAutoHideSeconds = cfg.NotchAutoHideSeconds;
                cfg.NotchAutoHideSeconds = 0;
            }
            else
            {
                cfg.NotchAutoHideSeconds = cfg.NotchLastAutoHideSeconds > 0 ? cfg.NotchLastAutoHideSeconds : 5;
            }
            ConfigService.NotifyNotchChanged();
        }

        private void BtnSmartDockTile_Click(object sender, RoutedEventArgs e)
        {
            ConfigService.Current.NotchSmartDock = !ConfigService.Current.NotchSmartDock;
            ConfigService.NotifyNotchChanged();
        }

        private void BtnWifi_Click(object sender, RoutedEventArgs e) => TryLaunch("ms-settings:network-wifi");
        private void BtnBluetooth_Click(object sender, RoutedEventArgs e) => TryLaunch("ms-settings:bluetooth");
        private void BtnMute_Click(object sender, RoutedEventArgs e) => SmartNotchServices.ToggleMute();
        private void BtnSnip_Click(object sender, RoutedEventArgs e) => TryLaunch("ms-screenclip:");
        private void BtnCalc_Click(object sender, RoutedEventArgs e) => TryLaunch("calc.exe");
        private void BtnTaskMgr_Click(object sender, RoutedEventArgs e) => TryLaunch("taskmgr.exe");
        private void BtnLock_Click(object sender, RoutedEventArgs e) => LockWorkStation();
        private void BtnSettings_Click(object sender, RoutedEventArgs e) => App.Instance?.ShowControlCenter();

        private static void TryLaunch(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if ((Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.W) ||
                (Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey == Key.F4))
            {
                e.Handled = true;
                return;
            }
            base.OnPreviewKeyDown(e);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!App.IsExiting && !AllowClose)
            {
                e.Cancel = true;
                return;
            }
            base.OnClosing(e);
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _tickTimer.Stop();
            _vizTimer.Stop();
            _hoverIntentTimer.Stop();
            _collapseTimer.Stop();
            _autoHideTimer.Stop();
            _dotsHideTimer.Stop();
            _weatherTimer.Stop();
            _netStatusTimer.Stop();
            _controlsSyncTimer.Stop();
            ConfigService.NotchSettingsChanged -= OnNotchSettingsChanged;
            ConfigService.CalendarEventsChanged -= OnCalendarEventsChanged;
            ConfigService.ClockSettingsChanged -= OnClockFormatChanged;
            SmartNotchServices.MasterVolumeChanged -= OnSystemVolumeChanged;
            SmartNotchServices.StopVolumeMonitoring();
            SmartNotchServices.ShutdownBrightnessWorker();

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) UnregisterHotKey(hwnd, HOTKEY_ID);
        }

        #region Win32 Imports

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] private static extern bool LockWorkStation();
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
            IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : GetWindowLong32(hWnd, nIndex);

        private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
            IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : SetWindowLong32(hWnd, nIndex, dwNewLong);

        #endregion
    }
}
