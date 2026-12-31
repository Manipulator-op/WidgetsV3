using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;
using Win32 = Microsoft.Win32;

namespace WidgetsV3
{
    public partial class ControlCenterWindow : Window
    {
        private static readonly HttpClient FeedbackHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        private const string GoogleFormSubmitUrl = "https://docs.google.com/forms/d/e/1FAIpQLSeiDWIOOGhgXi6Qcu06bxwMxxS5eBG5Swonbklr470it7D2gQ/formResponse";
        private const string GoogleFormTopicEntry = "entry.589262658";
        private const string GoogleFormRatingEntry = "entry.1187604627";
        private const string GoogleFormSenderEntry = "entry.906814189";
        private const string GoogleFormMessageEntry = "entry.56359532";

        private bool _isLoading = true;
        private string _activeTab = "widgets";
        private int _feedbackRating = 5;
        private string _feedbackCategory = "Feature Idea";

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public ControlCenterWindow()
        {
            InitializeComponent();
            var brandIcon = App.CreateBrandWindowIcon();
            if (brandIcon != null) Icon = brandIcon;
            SourceInitialized += (_, _) => EnableDarkTitleBar();
            Loaded += (_, _) => AnimateNavIndicator(_activeTab, animate: false);
            ConfigService.WeatherCitiesChanged += OnWeatherCitiesChanged;
            GoogleAuthService.AuthChanged += OnGoogleAuthChanged;
            ScreenTimeService.Updated += OnScreenTimeUpdated;
            Closed += (_, _) =>
            {
                ConfigService.WeatherCitiesChanged -= OnWeatherCitiesChanged;
                GoogleAuthService.AuthChanged -= OnGoogleAuthChanged;
                ScreenTimeService.Updated -= OnScreenTimeUpdated;
            };
            SyncFromConfig();
            SelectTab("widgets");
        }

        private void OnWeatherCitiesChanged()
        {
            Dispatcher.BeginInvoke(new Action(RenderCityChips));
        }

        private void OnGoogleAuthChanged()
        {
            Dispatcher.BeginInvoke(new Action(SyncGoogleAuthUI));
        }

        private void OnScreenTimeUpdated()
        {
            if (_activeTab == "screentime" && IsVisible)
                Dispatcher.BeginInvoke(new Action(SyncScreenTimeUI));
        }

        private void EnableDarkTitleBar()
        {
            bool micaActive = UiCraft.TryEnableMicaBackdrop(this);
            if (micaActive)
            {
                SidebarBorder.Background = new SolidColorBrush(Color.FromArgb(166, 10, 14, 23));
                ContentHost.Background = new SolidColorBrush(Color.FromArgb(192, 7, 10, 16));
            }
        }

        public void SyncFromConfig()
        {
            _isLoading = true;

            var cfg = ConfigService.Current;

            ClockToggle.IsChecked = IsWidgetEnabled(cfg, "clock");
            SmartNotchToggle.IsChecked = IsWidgetEnabled(cfg, "smartnotch");
            WeatherToggle.IsChecked = IsWidgetEnabled(cfg, "weather");
            PhotosToggle.IsChecked = IsWidgetEnabled(cfg, "photos");
            SysMonToggle.IsChecked = IsWidgetEnabled(cfg, "sysmon");
            MusicToggle.IsChecked = IsWidgetEnabled(cfg, "music");
            CalendarToggle.IsChecked = IsWidgetEnabled(cfg, "calendar");
            TasksToggle.IsChecked = IsWidgetEnabled(cfg, "tasks");
            NotesToggle.IsChecked = IsWidgetEnabled(cfg, "notes");
            ScreenTimeToggle.IsChecked = IsWidgetEnabled(cfg, "screentime");

            StartupToggle.IsChecked = cfg.LaunchOnStartup;

            HueSlider.Value = cfg.Hue;
            SatSlider.Value = cfg.Saturation;
            BrightSlider.Value = cfg.Brightness;
            BgOpacitySlider.Value = Math.Round(cfg.BackgroundOpacity * 100);
            BorderOpacitySlider.Value = Math.Round(cfg.BorderOpacity * 100);
            RadiusSlider.Value = Math.Round(cfg.CornerRadius);

            UpdateLabels();
            HighlightActivePreset(cfg.ThemePreset);
            HighlightSwatches(BorderSwatchPanel, cfg.BorderHex);
            HighlightSwatches(TextSwatchPanel, cfg.TextHex);
            RenderCityChips();

            NotchVolumeToggle.IsChecked = cfg.NotchShowVolume;
            NotchBrightToggle.IsChecked = cfg.NotchShowBrightness;
            NotchBatteryToggle.IsChecked = cfg.NotchShowBattery;
            NotchWifiBtToggle.IsChecked = cfg.NotchShowWifiBt;
            NotchCalWeatherToggle.IsChecked = cfg.NotchShowCalWeather;
            NotchSmartDockToggle.IsChecked = cfg.NotchSmartDock;

            int autoHideSec = Math.Max(0, cfg.NotchAutoHideSeconds);
            NotchAutoHideInput.Text = autoHideSec.ToString();
            HighlightDelayPreset(autoHideSec);
            HighlightDockEdge(cfg.NotchDockEdge);

            SyncPhotosUI();
            SyncMusicUI();
            SyncGoogleAuthUI();
            HighlightRatingStars(_feedbackRating);
            HighlightFeedbackCategory(_feedbackCategory);

            _isLoading = false;
        }

        private static bool IsWidgetEnabled(AppConfig cfg, string key) =>
            cfg.EnabledWidgets.TryGetValue(key, out bool val) && val;

        private void Nav_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tab)
                SelectTab(tab);
        }

        public void SelectTab(string tab)
        {
            bool changed = _activeTab != tab;
            _activeTab = tab;

            var topNavButtons = new[] { NavWidgets, NavTheme, NavNotch, NavScreenTime, NavPhotos, NavMusic, NavGoogle };
            var activeFg = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var normalFg = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            var feedbackActiveBg = new SolidColorBrush(Color.FromArgb(36, 56, 189, 248));

            foreach (var b in topNavButtons)
            {
                bool isSelected = (b.Tag as string) == tab;
                b.Background = Brushes.Transparent;
                b.Foreground = isSelected ? activeFg : normalFg;
                b.FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Medium;
            }

            bool isFeedback = tab == "feedback";
            NavFeedback.Background = isFeedback ? feedbackActiveBg : Brushes.Transparent;
            NavFeedback.Foreground = isFeedback ? activeFg : normalFg;
            NavFeedback.FontWeight = isFeedback ? FontWeights.SemiBold : FontWeights.Medium;

            AnimateNavIndicator(tab, animate: IsLoaded && changed);

            WidgetsPage.Visibility = tab == "widgets" ? Visibility.Visible : Visibility.Collapsed;
            ThemePage.Visibility = tab == "theme" ? Visibility.Visible : Visibility.Collapsed;
            SmartNotchPage.Visibility = tab == "smartnotch" ? Visibility.Visible : Visibility.Collapsed;
            ScreenTimePage.Visibility = tab == "screentime" ? Visibility.Visible : Visibility.Collapsed;
            PhotosPage.Visibility = tab == "photos" ? Visibility.Visible : Visibility.Collapsed;
            MusicPage.Visibility = tab == "music" ? Visibility.Visible : Visibility.Collapsed;
            GooglePage.Visibility = tab == "google" ? Visibility.Visible : Visibility.Collapsed;
            FeedbackPage.Visibility = tab == "feedback" ? Visibility.Visible : Visibility.Collapsed;

            if (IsLoaded && changed)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                PageHostGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1.0, TimeSpan.FromMilliseconds(145)) { EasingFunction = ease });
                PageSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
            }

            if (tab == "google") SyncGoogleAuthUI();
            if (tab == "photos") SyncPhotosUI();
            if (tab == "music") SyncMusicUI();
            if (tab == "screentime") SyncScreenTimeUI();
        }

        private void AnimateNavIndicator(string tab, bool animate)
        {
            Button? target = tab switch
            {
                "widgets" => NavWidgets,
                "theme" => NavTheme,
                "smartnotch" => NavNotch,
                "screentime" => NavScreenTime,
                "photos" => NavPhotos,
                "music" => NavMusic,
                "google" => NavGoogle,
                _ => null
            };

            if (target == null)
            {
                NavActivePill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(animate ? 120 : 0)));
                return;
            }

            NavActivePill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(animate ? 120 : 0)));

            try
            {
                Point pt = target.TransformToAncestor(NavTopGrid).Transform(new Point(0, 0));
                double targetY = pt.Y;
                if (target.ActualHeight > 10)
                    NavActivePill.Height = target.ActualHeight;

                if (animate)
                {
                    var anim = new DoubleAnimation(targetY, TimeSpan.FromMilliseconds(230))
                    {
                        EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 }
                    };
                    NavPillTransform.BeginAnimation(TranslateTransform.YProperty, anim);
                }
                else
                {
                    NavPillTransform.BeginAnimation(TranslateTransform.YProperty, null);
                    NavPillTransform.Y = targetY;
                }
            }
            catch { }
        }

        private void WidgetToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            if (sender is CheckBox cb && cb.Tag is string widgetId)
                App.Instance?.SetWidgetEnabled(widgetId, cb.IsChecked == true);
        }

        private void StartupToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            ConfigService.Current.LaunchOnStartup = StartupToggle.IsChecked == true;
            ConfigService.ApplyStartupRegistry(ConfigService.Current.LaunchOnStartup);
            ConfigService.Save();
        }

        private void ResetPositions_Click(object sender, RoutedEventArgs e)
        {
            App.Instance?.ResetAllPositions();
        }

        private void Preset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string preset)
            {
                ConfigService.ApplyPreset(preset);
                SyncFromConfig();
            }
        }

        private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isLoading) return;

            var cfg = ConfigService.Current;
            cfg.ThemePreset = "Custom";
            cfg.Hue = Math.Round(HueSlider.Value);
            cfg.Saturation = Math.Round(SatSlider.Value);
            cfg.Brightness = Math.Round(BrightSlider.Value);
            cfg.BackgroundOpacity = BgOpacitySlider.Value / 100.0;
            cfg.BorderOpacity = BorderOpacitySlider.Value / 100.0;
            cfg.CornerRadius = Math.Round(RadiusSlider.Value);

            UpdateLabels();
            HighlightActivePreset("Custom");
            ConfigService.NotifyThemeChanged();
        }

        private void BorderSwatch_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string hex)
            {
                ConfigService.Current.BorderHex = hex;
                if (BorderOpacitySlider.Value < 10) BorderOpacitySlider.Value = 25;
                HighlightSwatches(BorderSwatchPanel, hex);
                ConfigService.NotifyThemeChanged();
            }
        }

        private void TextSwatch_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string hex)
            {
                ConfigService.Current.TextHex = hex;
                HighlightSwatches(TextSwatchPanel, hex);
                ConfigService.NotifyThemeChanged();
            }
        }

        private void UpdateLabels()
        {
            HueLabel.Text = $"{Math.Round(HueSlider.Value)}°";
            SatLabel.Text = $"{Math.Round(SatSlider.Value)}%";
            BrightLabel.Text = $"{Math.Round(BrightSlider.Value)}%";
            BgOpacityLabel.Text = $"{Math.Round(BgOpacitySlider.Value)}%";
            BorderOpacityLabel.Text = $"{Math.Round(BorderOpacitySlider.Value)}%";
            RadiusLabel.Text = $"{Math.Round(RadiusSlider.Value)} px";
        }

        private void HighlightActivePreset(string preset)
        {
            var activeBg = new SolidColorBrush(Color.FromRgb(22, 50, 74));
            var activeBorder = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var normalBg = new SolidColorBrush(Color.FromRgb(32, 37, 48));
            var normalBorder = new SolidColorBrush(Color.FromArgb(51, 255, 255, 255));

            void StyleBtn(Button b, bool active)
            {
                b.Background = active ? activeBg : normalBg;
                b.BorderBrush = active ? activeBorder : normalBorder;
            }

            StyleBtn(GlassPresetBtn, preset == "Glass");
            StyleBtn(AmoledPresetBtn, preset == "AMOLED");
            StyleBtn(InvisiblePresetBtn, preset == "Invisible");
        }

        private void MatchWallpaper_Click(object sender, RoutedEventArgs e)
        {
            var res = WallpaperAccentService.SampleCurrentWallpaper();
            if (res.Ok)
            {
                var cfg = ConfigService.Current;
                cfg.ThemePreset = "Custom";
                cfg.Hue = res.Hue;
                cfg.Saturation = res.Saturation;
                cfg.Brightness = res.Brightness;
                cfg.BackgroundOpacity = 0.62;
                cfg.BorderOpacity = 0.28;
                cfg.BorderHex = res.BorderHex;
                cfg.TextHex = "#FFFFFF";
                ConfigService.NotifyThemeChanged();
                SyncFromConfig();
            }

            WallpaperMatchStatus.Text = res.Message;
            WallpaperMatchStatus.Foreground = res.Ok
                ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                : new SolidColorBrush(Color.FromRgb(248, 113, 113));
            WallpaperMatchStatus.Visibility = Visibility.Visible;
        }

        private string _pickerTarget = "border"; // "border" or "text"
        private double _pickerH = 200;
        private double _pickerS = 0.77;
        private double _pickerV = 0.97;
        private bool _isDraggingSV;
        private bool _isDraggingHue;
        private bool _suppressHexEvent;

        private void OpenCustomColorPicker_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn) return;
            _pickerTarget = (btn.Tag as string) == "text" ? "text" : "border";
            PickerTitleText.Text = _pickerTarget == "text" ? "Custom Text Color" : "Custom Border Color";

            string currentHex = _pickerTarget == "text" ? ConfigService.Current.TextHex : ConfigService.Current.BorderHex;
            Color cur = ConfigService.ParseHex(currentHex, Colors.White);
            ColorToHsv(cur, out _pickerH, out _pickerS, out _pickerV);

            ColorPickerPopup.PlacementTarget = btn;
            ColorPickerPopup.IsOpen = true;
            UpdatePickerVisuals(applyToConfig: false);
        }

        private void PickerSV_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _isDraggingSV = true;
            PickerSVArea.CaptureMouse();
            UpdateSVFromPoint(e.GetPosition(PickerSVArea));
        }

        private void PickerSV_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isDraggingSV && e.LeftButton == MouseButtonState.Pressed)
                UpdateSVFromPoint(e.GetPosition(PickerSVArea));
        }

        private void PickerSV_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDraggingSV) return;
            _isDraggingSV = false;
            PickerSVArea.ReleaseMouseCapture();
        }

        private void UpdateSVFromPoint(Point pt)
        {
            double w = PickerSVArea.ActualWidth > 0 ? PickerSVArea.ActualWidth : 220;
            double h = PickerSVArea.ActualHeight > 0 ? PickerSVArea.ActualHeight : 132;
            _pickerS = Math.Clamp(pt.X / w, 0, 1);
            _pickerV = Math.Clamp(1.0 - (pt.Y / h), 0, 1);
            UpdatePickerVisuals(applyToConfig: true);
        }

        private void PickerHue_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _isDraggingHue = true;
            PickerHueArea.CaptureMouse();
            UpdateHueFromPoint(e.GetPosition(PickerHueArea));
        }

        private void PickerHue_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isDraggingHue && e.LeftButton == MouseButtonState.Pressed)
                UpdateHueFromPoint(e.GetPosition(PickerHueArea));
        }

        private void PickerHue_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDraggingHue) return;
            _isDraggingHue = false;
            PickerHueArea.ReleaseMouseCapture();
        }

        private void UpdateHueFromPoint(Point pt)
        {
            double w = PickerHueArea.ActualWidth > 0 ? PickerHueArea.ActualWidth : 220;
            _pickerH = Math.Clamp(pt.X / w, 0, 1) * 359.9;
            UpdatePickerVisuals(applyToConfig: true);
        }

        private void PickerHexBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressHexEvent || PickerHexBox == null) return;
            string raw = PickerHexBox.Text.Trim();
            if (!raw.StartsWith("#")) raw = "#" + raw;
            if (raw.Length != 7) return;

            try
            {
                if (ColorConverter.ConvertFromString(raw) is Color parsed)
                {
                    ColorToHsv(parsed, out _pickerH, out _pickerS, out _pickerV);
                    UpdatePickerVisuals(applyToConfig: true, updateHexBox: false);
                }
            }
            catch { }
        }

        private void PickerDone_Click(object sender, RoutedEventArgs e)
        {
            ColorPickerPopup.IsOpen = false;
        }

        private void UpdatePickerVisuals(bool applyToConfig, bool updateHexBox = true)
        {
            Color pureHue = HsvToColor(_pickerH, 1.0, 1.0);
            Color selected = HsvToColor(_pickerH, _pickerS, _pickerV);
            string hex = $"#{selected.R:X2}{selected.G:X2}{selected.B:X2}";

            PickerHueBase.Background = new SolidColorBrush(pureHue);
            PickerPreviewSwatch.Background = new SolidColorBrush(selected);

            double svW = PickerSVArea.ActualWidth > 0 ? PickerSVArea.ActualWidth : 220;
            double svH = PickerSVArea.ActualHeight > 0 ? PickerSVArea.ActualHeight : 132;
            Canvas.SetLeft(PickerReticle, _pickerS * svW - 6.5);
            Canvas.SetTop(PickerReticle, (1.0 - _pickerV) * svH - 6.5);

            double hueW = PickerHueArea.ActualWidth > 0 ? PickerHueArea.ActualWidth : 220;
            Canvas.SetLeft(PickerHueThumb, (_pickerH / 360.0) * hueW - 3);

            if (updateHexBox)
            {
                _suppressHexEvent = true;
                PickerHexBox.Text = hex;
                _suppressHexEvent = false;
            }

            if (applyToConfig)
            {
                if (_pickerTarget == "text")
                {
                    ConfigService.Current.TextHex = hex;
                    HighlightSwatches(TextSwatchPanel, hex);
                }
                else
                {
                    ConfigService.Current.BorderHex = hex;
                    if (BorderOpacitySlider.Value < 10) BorderOpacitySlider.Value = 25;
                    HighlightSwatches(BorderSwatchPanel, hex);
                }
                ConfigService.NotifyThemeChanged();
            }
        }

        private static Color HsvToColor(double h, double s, double v)
        {
            double c = v * s;
            double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
            double m = v - c;
            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }

            return Color.FromRgb(
                (byte)Math.Clamp(Math.Round((r + m) * 255), 0, 255),
                (byte)Math.Clamp(Math.Round((g + m) * 255), 0, 255),
                (byte)Math.Clamp(Math.Round((b + m) * 255), 0, 255));
        }

        private static void ColorToHsv(Color color, out double h, out double s, out double v)
        {
            double r = color.R / 255.0;
            double g = color.G / 255.0;
            double b = color.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double delta = max - min;

            v = max;
            s = max <= 0 ? 0 : delta / max;

            if (delta <= 0.0001) h = 0;
            else if (max == r) h = 60.0 * (((g - b) / delta) % 6);
            else if (max == g) h = 60.0 * (((b - r) / delta) + 2);
            else h = 60.0 * (((r - g) / delta) + 4);

            if (h < 0) h += 360.0;
        }

        private static void HighlightSwatches(WrapPanel panel, string activeHex)
        {
            var selectedRing = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var normalRing = new SolidColorBrush(Color.FromArgb(68, 255, 255, 255));
            bool matchedPreset = false;
            Button? customBtn = null;

            foreach (var child in panel.Children)
            {
                if (child is Button b && b.Tag is string tag)
                {
                    if (tag == "border" || tag == "text")
                    {
                        customBtn = b;
                        continue;
                    }
                    bool active = tag.Equals(activeHex, StringComparison.OrdinalIgnoreCase);
                    if (active) matchedPreset = true;
                    b.BorderBrush = active ? selectedRing : normalRing;
                    b.BorderThickness = active ? new Thickness(2.2) : new Thickness(1.5);
                }
            }

            if (customBtn != null)
            {
                customBtn.Background = matchedPreset
                    ? new SolidColorBrush(Color.FromRgb(30, 36, 48))
                    : new SolidColorBrush(ConfigService.ParseHex(activeHex, Color.FromRgb(30, 36, 48)));
            }
        }

        private void CityInputBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            CityPlaceholder.Visibility = string.IsNullOrEmpty(CityInputBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void CityInputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) AddCityFromInput();
        }

        private void AddCity_Click(object sender, RoutedEventArgs e) => AddCityFromInput();

        private void AddCityFromInput()
        {
            string city = CityInputBox.Text.Trim();
            if (string.IsNullOrEmpty(city)) return;

            if (!ConfigService.Current.WeatherCities.Exists(c => c.Equals(city, StringComparison.OrdinalIgnoreCase)))
            {
                ConfigService.Current.WeatherCities.Add(city);
                ConfigService.Current.EnabledWidgets["weather"] = true;
                ConfigService.Save();
                _isLoading = true;
                WeatherToggle.IsChecked = true;
                _isLoading = false;
                RenderCityChips();
                App.Instance?.SyncWeatherWindows();
            }

            CityInputBox.Text = "";
        }

        private void RenderCityChips()
        {
            CityChipsPanel.Children.Clear();

            foreach (string city in ConfigService.Current.WeatherCities)
            {
                var chip = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(26, 31, 42)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(12, 5, 8, 5),
                    Margin = new Thickness(0, 0, 8, 8)
                };

                var stack = new StackPanel { Orientation = Orientation.Horizontal };
                stack.Children.Add(new TextBlock
                {
                    Text = city,
                    Foreground = Brushes.White,
                    FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                });

                var removeBtn = new Button
                {
                    Content = "×",
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113)),
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    Cursor = Cursors.Hand,
                    Padding = new Thickness(2, 0, 2, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                string cityToRemove = city;
                removeBtn.Click += (_, _) =>
                {
                    ConfigService.Current.WeatherCities.Remove(cityToRemove);
                    if (ConfigService.Current.WeatherCities.Count == 0)
                    {
                        ConfigService.Current.WeatherCities.Add("Bhopal");
                        App.Instance?.SetWidgetEnabled("weather", false);
                        _isLoading = true;
                        WeatherToggle.IsChecked = false;
                        _isLoading = false;
                    }
                    else
                    {
                        ConfigService.Save();
                        App.Instance?.SyncWeatherWindows();
                    }
                    RenderCityChips();
                };

                stack.Children.Add(removeBtn);
                chip.Child = stack;
                CityChipsPanel.Children.Add(chip);
            }
        }

        private void DockEdge_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string edge)
            {
                ConfigService.Current.NotchDockEdge = edge;
                ConfigService.Current.NotchEdgeOffset = 0;
                HighlightDockEdge(edge);
                ConfigService.NotifyNotchChanged();
            }
        }

        private void CenterNotch_Click(object sender, RoutedEventArgs e)
        {
            ConfigService.Current.NotchEdgeOffset = 0;
            ConfigService.NotifyNotchChanged();
        }

        private void HighlightDockEdge(string edge)
        {
            var activeBg = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var activeFg = new SolidColorBrush(Color.FromRgb(8, 16, 24));
            var normalBg = new SolidColorBrush(Color.FromRgb(32, 37, 48));
            var normalBorder = new SolidColorBrush(Color.FromArgb(51, 255, 255, 255));

            void StyleBtn(Button b, bool active)
            {
                b.Background = active ? activeBg : normalBg;
                b.Foreground = active ? activeFg : Brushes.White;
                b.BorderBrush = active ? activeBg : normalBorder;
                b.FontWeight = active ? FontWeights.Bold : FontWeights.Medium;
            }

            StyleBtn(DockTopBtn, edge == "Top");
            StyleBtn(DockLeftBtn, edge == "Left");
            StyleBtn(DockRightBtn, edge == "Right");
        }

        private void AutoHidePreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int sec))
            {
                ApplyAutoHideSeconds(sec);
            }
        }

        private void NotchAutoHideInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) ApplyAutoHideFromInput();
        }

        private void NotchAutoHideApply_Click(object sender, RoutedEventArgs e) => ApplyAutoHideFromInput();

        private void ApplyAutoHideFromInput()
        {
            if (int.TryParse(NotchAutoHideInput.Text.Trim(), out int sec))
            {
                ApplyAutoHideSeconds(Math.Clamp(sec, 0, 3600));
            }
            else
            {
                NotchAutoHideInput.Text = ConfigService.Current.NotchAutoHideSeconds.ToString();
            }
        }

        private void ApplyAutoHideSeconds(int sec)
        {
            ConfigService.Current.NotchAutoHideSeconds = sec;
            if (sec > 0) ConfigService.Current.NotchLastAutoHideSeconds = sec;
            NotchAutoHideInput.Text = sec.ToString();
            HighlightDelayPreset(sec);
            ConfigService.NotifyNotchChanged();
        }

        private void HighlightDelayPreset(int sec)
        {
            var activeBg = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var activeFg = new SolidColorBrush(Color.FromRgb(8, 16, 24));
            var normalBg = new SolidColorBrush(Color.FromRgb(32, 37, 48));
            var normalBorder = new SolidColorBrush(Color.FromArgb(51, 255, 255, 255));

            void StyleBtn(Button b, bool active)
            {
                b.Background = active ? activeBg : normalBg;
                b.Foreground = active ? activeFg : Brushes.White;
                b.BorderBrush = active ? activeBg : normalBorder;
                b.FontWeight = active ? FontWeights.Bold : FontWeights.Medium;
            }

            StyleBtn(Delay5Btn, sec == 5);
            StyleBtn(Delay10Btn, sec == 10);
            StyleBtn(Delay15Btn, sec == 15);
        }

        private void NotchToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            ConfigService.Current.NotchShowVolume = NotchVolumeToggle.IsChecked == true;
            ConfigService.Current.NotchShowBrightness = NotchBrightToggle.IsChecked == true;
            ConfigService.Current.NotchShowBattery = NotchBatteryToggle.IsChecked == true;
            ConfigService.Current.NotchShowWifiBt = NotchWifiBtToggle.IsChecked == true;
            ConfigService.Current.NotchShowCalWeather = NotchCalWeatherToggle.IsChecked == true;
            ConfigService.Current.NotchSmartDock = NotchSmartDockToggle.IsChecked == true;
            ConfigService.NotifyNotchChanged();
        }

        // --- PHOTOS TAB ---
        private void SyncPhotosUI()
        {
            var cfg = ConfigService.Current;
            int count = PhotosWindow.ResolveCurrentPhotoFiles().Count;

            if (cfg.PhotoMode == "single" && !string.IsNullOrWhiteSpace(cfg.SinglePhotoPath))
                PhotosSourceStatus.Text = $"Single Image: {Path.GetFileName(cfg.SinglePhotoPath)}";
            else if (cfg.PhotoMode == "google")
                PhotosSourceStatus.Text = count > 0 ? $"Google Photos ({count} cached photos)" : "Google Photos (no photos cached yet)";
            else if (!string.IsNullOrWhiteSpace(cfg.PhotoFolder))
                PhotosSourceStatus.Text = $"Folder: {cfg.PhotoFolder} ({count} photos)";
            else
                PhotosSourceStatus.Text = "No photos selected";

            int sec = Math.Max(1, cfg.PhotoIntervalSeconds);
            PhotoIntervalInput.Text = sec.ToString();
            HighlightPhotoIntervalPreset(sec);
        }

        private void PickSinglePhoto_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Win32.OpenFileDialog
            {
                Title = "Select a Photo",
                Filter = "Image Files|*.jpg;*.jpeg;*.png;*.webp;*.gif;*.bmp|All Files|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                ConfigService.Current.PhotoMode = "single";
                ConfigService.Current.SinglePhotoPath = dlg.FileName;
                ConfigService.NotifyPhotosChanged();
                EnsureWidgetEnabled("photos", PhotosToggle);
                SyncPhotosUI();
            }
        }

        private void PickPhotoFolder_Click(object sender, RoutedEventArgs e)
        {
            using var dlg = new Forms.FolderBrowserDialog { Description = "Choose a folder containing photos" };
            if (dlg.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
            {
                ConfigService.Current.PhotoMode = "folder";
                ConfigService.Current.PhotoFolder = dlg.SelectedPath;
                ConfigService.NotifyPhotosChanged();
                EnsureWidgetEnabled("photos", PhotosToggle);
                SyncPhotosUI();
            }
        }

        private async void PickGooglePhotos_Click(object sender, RoutedEventArgs e)
        {
            PickGooglePhotosBtn.IsEnabled = false;
            GooglePhotosFeedback.Text = "Opening Google Photos Picker in your browser...";
            GooglePhotosFeedback.Visibility = Visibility.Visible;

            var res = await GoogleAuthService.PickGooglePhotosAsync();
            PickGooglePhotosBtn.IsEnabled = true;

            if (res.Ok)
            {
                ConfigService.Current.PhotoMode = "google";
                ConfigService.NotifyPhotosChanged();
                EnsureWidgetEnabled("photos", PhotosToggle);
                GooglePhotosFeedback.Text = $"Loaded {res.Count} photo(s) from Google Photos.";
                SyncPhotosUI();
            }
            else
            {
                GooglePhotosFeedback.Text = res.Error;
            }
        }

        private void PhotoIntervalPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int sec))
                ApplyPhotoIntervalSeconds(sec);
        }

        private void PhotoIntervalInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) ApplyPhotoIntervalFromInput();
        }

        private void PhotoIntervalApply_Click(object sender, RoutedEventArgs e) => ApplyPhotoIntervalFromInput();

        private void ApplyPhotoIntervalFromInput()
        {
            if (int.TryParse(PhotoIntervalInput.Text.Trim(), out int sec))
                ApplyPhotoIntervalSeconds(Math.Clamp(sec, 1, 3600));
            else
                PhotoIntervalInput.Text = ConfigService.Current.PhotoIntervalSeconds.ToString();
        }

        private void ApplyPhotoIntervalSeconds(int sec)
        {
            ConfigService.Current.PhotoIntervalSeconds = sec;
            PhotoIntervalInput.Text = sec.ToString();
            HighlightPhotoIntervalPreset(sec);
            ConfigService.NotifyPhotosChanged();
        }

        private void HighlightPhotoIntervalPreset(int sec)
        {
            var activeBg = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var activeFg = new SolidColorBrush(Color.FromRgb(8, 16, 24));
            var normalBg = new SolidColorBrush(Color.FromRgb(32, 37, 48));
            var normalBorder = new SolidColorBrush(Color.FromArgb(51, 255, 255, 255));

            void StyleBtn(Button b, bool active)
            {
                b.Background = active ? activeBg : normalBg;
                b.Foreground = active ? activeFg : Brushes.White;
                b.BorderBrush = active ? activeBg : normalBorder;
                b.FontWeight = active ? FontWeights.Bold : FontWeights.Medium;
            }

            StyleBtn(PhotoDelay5Btn, sec == 5);
            StyleBtn(PhotoDelay10Btn, sec == 10);
            StyleBtn(PhotoDelay15Btn, sec == 15);
            StyleBtn(PhotoDelay30Btn, sec == 30);
        }

        // --- MUSIC TAB ---
        private void SyncMusicUI()
        {
            string folder = ConfigService.Current.MusicFolder;
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                int count = MusicWindow.GetLocalTrackFiles().Count;
                MusicFolderStatus.Text = $"{folder} ({count} track{(count == 1 ? "" : "s")})";
            }
            else
            {
                MusicFolderStatus.Text = "No folder selected (live Spotify / YouTube / Windows media works automatically)";
            }
        }

        private void PickMusicFolder_Click(object sender, RoutedEventArgs e)
        {
            using var dlg = new Forms.FolderBrowserDialog { Description = "Choose a folder with MP3, WAV, or M4A tracks" };
            if (dlg.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
            {
                ConfigService.Current.MusicFolder = dlg.SelectedPath;
                ConfigService.NotifyMusicChanged();
                EnsureWidgetEnabled("music", MusicToggle);
                SyncMusicUI();
            }
        }

        private void ClearMusicFolder_Click(object sender, RoutedEventArgs e)
        {
            ConfigService.Current.MusicFolder = "";
            ConfigService.NotifyMusicChanged();
            SyncMusicUI();
        }

        // --- GOOGLE (CALENDAR & TASKS) TAB ---
        private void SyncGoogleAuthUI()
        {
            string status = GoogleAuthService.GetAuthStatus();
            bool connected = status == "connected";
            bool noCreds = status == "no-credentials";

            string label = connected ? "Connected" : noCreds ? "Missing credentials" : "Not signed in";
            var statusColor = connected
                ? new SolidColorBrush(Color.FromRgb(74, 222, 128))
                : noCreds
                    ? new SolidColorBrush(Color.FromRgb(248, 113, 113))
                    : new SolidColorBrush(Color.FromRgb(148, 163, 184));

            GoogleStatusDot.Fill = statusColor;
            GoogleStatusText.Text = label;
            GoogleStatusText.Foreground = statusColor;
            GoogleSignInBtn.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
            GoogleSignOutBtn.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void GoogleSignIn_Click(object sender, RoutedEventArgs e)
        {
            GoogleSignInBtn.IsEnabled = false;
            var (ok, message) = await GoogleAuthService.SignInAsync();
            GoogleSignInBtn.IsEnabled = true;
            SyncGoogleAuthUI();
            if (!ok)
                GoogleAuthHint.Text = message;
        }

        private void GoogleSignOut_Click(object sender, RoutedEventArgs e)
        {
            GoogleAuthService.SignOut();
            SyncGoogleAuthUI();
        }

        // --- FEEDBACK TAB (Web3Forms) ---
        private void FeedbackCategory_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string cat)
            {
                _feedbackCategory = cat;
                HighlightFeedbackCategory(cat);
            }
        }

        private void HighlightFeedbackCategory(string selected)
        {
            var activeBg = new SolidColorBrush(Color.FromRgb(22, 50, 74));
            var activeBorder = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var activeFg = new SolidColorBrush(Color.FromRgb(125, 211, 252));
            var normalBg = new SolidColorBrush(Color.FromRgb(26, 32, 44));
            var normalBorder = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            var normalFg = new SolidColorBrush(Color.FromRgb(203, 213, 225));

            foreach (var child in FeedbackCategoryPanel.Children)
            {
                if (child is Button b)
                {
                    bool on = string.Equals(b.Tag as string, selected, StringComparison.OrdinalIgnoreCase);
                    b.Background = on ? activeBg : normalBg;
                    b.BorderBrush = on ? activeBorder : normalBorder;
                    b.Foreground = on ? activeFg : normalFg;
                }
            }
        }

        private void FeedbackMessageInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            FeedbackPlaceholder.Visibility = string.IsNullOrEmpty(FeedbackMessageInput.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void StarRating_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int stars))
            {
                _feedbackRating = Math.Clamp(stars, 1, 5);
                HighlightRatingStars(_feedbackRating);
            }
        }

        private void HighlightRatingStars(int stars)
        {
            var gold = new SolidColorBrush(Color.FromRgb(250, 204, 21));
            var muted = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            foreach (var child in RatingStarsPanel.Children)
            {
                if (child is Button b && int.TryParse(b.Tag?.ToString(), out int idx))
                    b.Foreground = idx <= stars ? gold : muted;
            }

            RatingLabelText.Text = stars switch
            {
                1 => "Needs work",
                2 => "Could be better",
                3 => "It's okay",
                4 => "Really nice",
                _ => "Loving it!"
            };
        }

        private string BuildFeedbackReport()
        {
            string name = string.IsNullOrWhiteSpace(FeedbackNameInput.Text) ? "Anonymous" : FeedbackNameInput.Text.Trim();
            string email = FeedbackEmailInput.Text.Trim();
            string msg = FeedbackMessageInput.Text.Trim();
            return $"WidgetsV3 Feedback [{_feedbackCategory}]\nRating: {_feedbackRating}/5\nName: {name}" +
                   (string.IsNullOrEmpty(email) ? "" : $"\nEmail: {email}") +
                   $"\nMessage: {msg}\nTime: {DateTime.Now:yyyy-MM-dd HH:mm}";
        }

        private void ShowFeedbackStatus(string message, bool isError = false)
        {
            FeedbackStatusText.Text = message;
            FeedbackStatusText.Foreground = isError
                ? new SolidColorBrush(Color.FromRgb(248, 113, 113))
                : new SolidColorBrush(Color.FromRgb(74, 222, 128));
            FeedbackStatusText.Visibility = Visibility.Visible;
        }

        private async void SendFeedback_Click(object sender, RoutedEventArgs e)
        {
            string msg = FeedbackMessageInput.Text.Trim();
            if (string.IsNullOrWhiteSpace(msg))
            {
                ShowFeedbackStatus("Please enter a message first.", isError: true);
                return;
            }

            SendFeedbackBtn.IsEnabled = false;
            SendFeedbackBtn.Content = "Sending...";
            FeedbackStatusText.Visibility = Visibility.Collapsed;

            try
            {
                string name = FeedbackNameInput.Text.Trim();
                string email = FeedbackEmailInput.Text.Trim();
                string senderInfo = string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(email)
                    ? "Anonymous"
                    : string.IsNullOrWhiteSpace(email)
                        ? name
                        : string.IsNullOrWhiteSpace(name)
                            ? email
                            : $"{name} ({email})";

                var formFields = new System.Collections.Generic.Dictionary<string, string>
                {
                    [GoogleFormTopicEntry] = _feedbackCategory,
                    [GoogleFormRatingEntry] = _feedbackRating.ToString(),
                    [GoogleFormSenderEntry] = senderInfo,
                    [GoogleFormMessageEntry] = msg,
                    ["fvv"] = "1",
                    ["submit"] = "Submit"
                };

                using var req = new HttpRequestMessage(HttpMethod.Post, GoogleFormSubmitUrl);
                req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                req.Content = new FormUrlEncodedContent(formFields);

                using var resp = await FeedbackHttp.SendAsync(req);
                string finalHost = resp.RequestMessage?.RequestUri?.Host ?? "";

                if (finalHost.Contains("accounts.google.com", StringComparison.OrdinalIgnoreCase))
                {
                    ShowFeedbackStatus("Form requires Google sign-in — turn off sign-in restriction in Form Settings.", isError: true);
                }
                else if (resp.IsSuccessStatusCode)
                {
                    FeedbackMessageInput.Text = "";
                    ShowFeedbackStatus("Thanks! Your feedback was sent.");
                }
                else if ((int)resp.StatusCode == 400)
                {
                    ShowFeedbackStatus("Error 400 — make sure all 4 Form fields are Short Answer (not Multiple Choice).", isError: true);
                }
                else
                {
                    ShowFeedbackStatus($"Error {(int)resp.StatusCode} — try Copy instead.", isError: true);
                }
            }
            catch
            {
                ShowFeedbackStatus("No internet connection. Click Copy to save it.", isError: true);
            }
            finally
            {
                SendFeedbackBtn.IsEnabled = true;
                SendFeedbackBtn.Content = "Send Feedback";
            }
        }

        private void CopyFeedback_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(FeedbackMessageInput.Text))
            {
                ShowFeedbackStatus("Please enter a message first.", isError: true);
                return;
            }
            Clipboard.SetText(BuildFeedbackReport());
            ShowFeedbackStatus("Copied to clipboard!");
        }

        // --- SCREEN TIME ANALYTICS TAB ---
        private void ResetScreenTime_Click(object sender, RoutedEventArgs e)
        {
            ScreenTimeService.ResetToday();
            SyncScreenTimeUI();
        }

        private void SyncScreenTimeUI()
        {
            var (totalSec, allApps) = ScreenTimeService.GetTodaySummary(100);
            var (avgSec, trackedDays, pctDiff) = ScreenTimeService.GetDailyAverageStats();
            var (peakLabel, peakSec) = ScreenTimeService.GetPeakSlotToday();

            // KPI Cards
            StTodayTotalText.Text = ScreenTimeService.FormatDuration(totalSec);
            if (pctDiff.HasValue)
            {
                int absPct = Math.Abs(pctDiff.Value);
                if (pctDiff.Value < 0)
                {
                    StTodayDeltaText.Text = $"{absPct}% below your daily average";
                    StTodayDeltaText.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                }
                else if (pctDiff.Value > 0)
                {
                    StTodayDeltaText.Text = $"{absPct}% above your daily average";
                    StTodayDeltaText.Foreground = new SolidColorBrush(Color.FromRgb(251, 146, 60));
                }
                else
                {
                    StTodayDeltaText.Text = "Right on your daily average";
                    StTodayDeltaText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
                }
            }
            else
            {
                StTodayDeltaText.Text = totalSec > 0 ? "First day tracked" : "No activity yet today";
                StTodayDeltaText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            }

            StDailyAvgText.Text = ScreenTimeService.FormatDuration(avgSec);
            StDailyAvgSubText.Text = trackedDays > 0
                ? $"Across {trackedDays} tracked day{(trackedDays == 1 ? "" : "s")}"
                : "No history yet";

            StPeakWindowText.Text = peakLabel;
            StPeakWindowSubText.Text = peakSec > 0
                ? $"{ScreenTimeService.FormatDuration(peakSec)} active"
                : "No activity yet";

            RenderControlCenterHourlyChart();
            RenderControlCenterWeeklyChart();

            // Category Breakdown
            var (prodSec, browSec, entSec, otherSec) = ScreenTimeService.GetTodayCategoryTotals();
            int catTotal = prodSec + browSec + entSec + otherSec;
            if (catTotal > 0)
            {
                StCatBlueCol.Width = new GridLength(prodSec, GridUnitType.Star);
                StCatTealCol.Width = new GridLength(browSec, GridUnitType.Star);
                StCatOrangeCol.Width = new GridLength(entSec, GridUnitType.Star);
                StCatGrayCol.Width = new GridLength(otherSec, GridUnitType.Star);
                StCatEmptyCol.Width = new GridLength(0, GridUnitType.Star);
            }
            else
            {
                StCatBlueCol.Width = new GridLength(0, GridUnitType.Star);
                StCatTealCol.Width = new GridLength(0, GridUnitType.Star);
                StCatOrangeCol.Width = new GridLength(0, GridUnitType.Star);
                StCatGrayCol.Width = new GridLength(0, GridUnitType.Star);
                StCatEmptyCol.Width = new GridLength(1, GridUnitType.Star);
            }

            string CatFmt(int sec) => catTotal > 0 && sec > 0
                ? $"{ScreenTimeService.FormatDuration(sec)} ({Math.Round(100.0 * sec / catTotal)}%)"
                : "0m";
            StCatProdText.Text = CatFmt(prodSec);
            StCatBrowsingText.Text = CatFmt(browSec);
            StCatEntText.Text = CatFmt(entSec);
            StCatOtherText.Text = CatFmt(otherSec);

            // Excluded Apps & Websites Chips
            RenderExcludedChips();

            // Full Tracked Apps List
            StAppCountText.Text = $"{allApps.Count} app{(allApps.Count == 1 ? "" : "s")}";
            StAllAppsPanel.Children.Clear();

            if (allApps.Count == 0)
            {
                StAllAppsPanel.Children.Add(new TextBlock
                {
                    Text = "No apps tracked yet today. Turn on the Screen Time widget or keep using your PC to collect stats.",
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            int topSec = Math.Max(1, allApps[0].Seconds);
            var barBlue = new SolidColorBrush(Color.FromRgb(59, 130, 246));
            var trackBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
            var subBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            var pillBg = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));

            for (int i = 0; i < allApps.Count; i++)
            {
                var app = allApps[i];
                var row = new Grid
                {
                    Margin = i < allApps.Count - 1 ? new Thickness(0, 0, 0, 12) : new Thickness(0)
                };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var badge = ScreenTimeWindow.CreateAppBadge(app, 30);
                badge.Margin = new Thickness(0, 0, 12, 0);
                Grid.SetColumn(badge, 0);
                row.Children.Add(badge);

                var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

                var topLine = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
                int sharePct = totalSec > 0 ? (int)Math.Round(100.0 * app.Seconds / totalSec) : 0;
                string capturedAppName = app.Name;

                var rightMeta = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                rightMeta.Children.Add(new TextBlock
                {
                    Text = $"{ScreenTimeService.FormatDuration(app.Seconds)}  ·  {sharePct}%",
                    Foreground = subBrush,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var hideBtn = new Button
                {
                    Content = "Opt Out",
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(7, 2, 7, 2),
                    Margin = new Thickness(10, 0, 0, 0),
                    Cursor = Cursors.Hand,
                    ToolTip = $"Hide & stop tracking {capturedAppName}"
                };
                hideBtn.Click += (_, _) =>
                {
                    ScreenTimeService.AddExcludedItem(capturedAppName);
                    SyncScreenTimeUI();
                };
                rightMeta.Children.Add(hideBtn);
                DockPanel.SetDock(rightMeta, Dock.Right);
                topLine.Children.Add(rightMeta);

                var leftTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                leftTitle.Children.Add(new TextBlock
                {
                    Text = app.Name,
                    Foreground = Brushes.White,
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                });
                leftTitle.Children.Add(new Border
                {
                    Background = pillBg,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(6, 1.5, 6, 1.5),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = app.Category,
                        Foreground = subBrush,
                        FontSize = 10.5
                    }
                });
                topLine.Children.Add(leftTitle);
                right.Children.Add(topLine);

                double ratio = Math.Clamp((double)app.Seconds / topSec, 0.03, 1.0);
                var track = new Border
                {
                    Height = 5,
                    CornerRadius = new CornerRadius(2.5),
                    Background = trackBrush,
                    ClipToBounds = true
                };
                var barGrid = new Grid();
                barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
                barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1.0 - ratio), GridUnitType.Star) });
                var fill = new Border { Background = barBlue, CornerRadius = new CornerRadius(2.5) };
                Grid.SetColumn(fill, 0);
                barGrid.Children.Add(fill);
                track.Child = barGrid;
                right.Children.Add(track);

                Grid.SetColumn(right, 1);
                row.Children.Add(right);
                StAllAppsPanel.Children.Add(row);
            }
        }

        private void StExcludeInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            StExcludePlaceholder.Visibility = string.IsNullOrEmpty(StExcludeInput.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void StExcludeInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                AddExcludedFromInput();
                e.Handled = true;
            }
        }

        private void AddStExclude_Click(object sender, RoutedEventArgs e) => AddExcludedFromInput();

        private void AddExcludedFromInput()
        {
            string raw = StExcludeInput.Text.Trim();
            if (string.IsNullOrWhiteSpace(raw)) return;
            ScreenTimeService.AddExcludedItem(raw);
            StExcludeInput.Text = "";
            SyncScreenTimeUI();
        }

        private void RenderExcludedChips()
        {
            StExcludedChipsPanel.Children.Clear();
            var items = ScreenTimeService.GetExcludedItems();
            StNoExcludedHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (string item in items)
            {
                string captured = item;
                var chip = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(22, 30, 44)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(10, 5, 6, 5),
                    Margin = new Thickness(0, 0, 8, 8)
                };

                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock
                {
                    Text = captured,
                    Foreground = Brushes.White,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var removeBtn = new Button
                {
                    Content = "✕",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Margin = new Thickness(7, 0, 0, 0),
                    Cursor = Cursors.Hand,
                    ToolTip = $"Resume tracking {captured}"
                };
                removeBtn.Click += (_, _) =>
                {
                    ScreenTimeService.RemoveExcludedItem(captured);
                    SyncScreenTimeUI();
                };
                sp.Children.Add(removeBtn);

                chip.Child = sp;
                StExcludedChipsPanel.Children.Add(chip);
            }
        }

        private void RenderControlCenterHourlyChart()
        {
            StHourlyBarsGrid.Children.Clear();
            var slots = ScreenTimeService.GetToday12Slots();
            int maxSlotSec = slots.Max(s => s.TotalSeconds);
            int scaleTopSec = maxSlotSec <= 3600 ? 3600 : 7200;
            StYAxisTopLabel.Text = scaleTopSec == 3600 ? "60m" : "2h";
            StYAxisMidLabel.Text = scaleTopSec == 3600 ? "30m" : "1h";

            double maxH = 92;
            var blueBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246));
            var tealBrush = new SolidColorBrush(Color.FromRgb(13, 148, 136));
            var orangeBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6));
            var grayBrush = new SolidColorBrush(Color.FromRgb(75, 85, 99));

            foreach (var slot in slots)
            {
                var col = new Grid
                {
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Background = Brushes.Transparent
                };

                if (slot.TotalSeconds > 0)
                {
                    double totalBarH = Math.Clamp((double)slot.TotalSeconds / scaleTopSec * maxH, 6, maxH);
                    var segments = new List<(int Sec, Brush Brush)>();
                    if (slot.GraySeconds > 0) segments.Add((slot.GraySeconds, grayBrush));
                    if (slot.OrangeSeconds > 0) segments.Add((slot.OrangeSeconds, orangeBrush));
                    if (slot.TealSeconds > 0) segments.Add((slot.TealSeconds, tealBrush));
                    if (slot.BlueSeconds > 0) segments.Add((slot.BlueSeconds, blueBrush));

                    var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center };
                    for (int i = 0; i < segments.Count; i++)
                    {
                        double segH = Math.Max(3.5, totalBarH * ((double)segments[i].Sec / slot.TotalSeconds));
                        stack.Children.Add(new Border
                        {
                            Width = 9,
                            Height = segH,
                            Background = segments[i].Brush,
                            CornerRadius = i == 0 ? new CornerRadius(4.5, 4.5, 0, 0) : new CornerRadius(0),
                            Margin = i > 0 ? new Thickness(0, 1.2, 0, 0) : new Thickness(0)
                        });
                    }
                    col.Children.Add(stack);
                    col.ToolTip = $"{ScreenTimeService.FormatSlotRange(slot.SlotIndex)}\n{ScreenTimeService.FormatDuration(slot.TotalSeconds)}";
                }
                else
                {
                    col.Children.Add(new Border { Width = 9, Height = 2, Background = Brushes.Transparent });
                }

                StHourlyBarsGrid.Children.Add(col);
            }
        }

        private void RenderControlCenterWeeklyChart()
        {
            StWeeklyBarsGrid.Children.Clear();
            var days = ScreenTimeService.GetLast7DaysTotals();
            int peakSec = Math.Max(1800, days.Max(d => d.TotalSeconds));
            double maxH = 104;

            var todayBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var pastBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246));
            var emptyBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
            var subBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));

            foreach (var d in days)
            {
                var col = new Grid { Margin = new Thickness(2, 0, 2, 0) };
                col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                double h = d.TotalSeconds > 0
                    ? Math.Clamp((double)d.TotalSeconds / peakSec * maxH, 8, maxH)
                    : 4;
                var bar = new Border
                {
                    Width = 14,
                    Height = h,
                    CornerRadius = new CornerRadius(5, 5, 2, 2),
                    Background = d.TotalSeconds <= 0 ? emptyBrush : (d.IsToday ? todayBrush : pastBrush),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    ToolTip = $"{d.Date:ddd, MMM d}\n{ScreenTimeService.FormatDuration(d.TotalSeconds)}"
                };
                Grid.SetRow(bar, 0);
                col.Children.Add(bar);

                var lbl = new TextBlock
                {
                    Text = d.IsToday ? "Today" : d.DayLabel,
                    FontSize = 10,
                    Foreground = d.IsToday ? Brushes.White : subBrush,
                    FontWeight = d.IsToday ? FontWeights.SemiBold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 8, 0, 0)
                };
                Grid.SetRow(lbl, 1);
                col.Children.Add(lbl);

                StWeeklyBarsGrid.Children.Add(col);
            }
        }

        private void EnsureWidgetEnabled(string widgetId, CheckBox toggle)
        {
            if (toggle.IsChecked != true)
            {
                _isLoading = true;
                toggle.IsChecked = true;
                _isLoading = false;
                App.Instance?.SetWidgetEnabled(widgetId, true);
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!App.IsExiting)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnClosing(e);
        }
    }
}