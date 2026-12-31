using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WidgetsV3
{
    public partial class ClockWindow : DesktopWidgetWindow
    {
        private readonly DispatcherTimer _timer;

        public ClockWindow() : base("clock", 60, 60)
        {
            InitializeComponent();
            AppendClockStyleContextMenu();
            ApplyTheme(ConfigService.GetThemeBrushes());
            ApplyClockStyle();

            ConfigService.ClockSettingsChanged += OnClockSettingsChanged;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, _) => UpdateClock();
            UpdateClock();
            _timer.Start();

            Closed += (_, _) =>
            {
                _timer.Stop();
                ConfigService.ClockSettingsChanged -= OnClockSettingsChanged;
            };
        }

        private void AppendClockStyleContextMenu()
        {
            if (ContextMenu == null) return;

            var styleMenu = new MenuItem { Header = "Clock Style" };
            foreach (string styleName in new[] { "Bold", "Minimal", "Flip", "Analog" })
            {
                string captured = styleName;
                var item = new MenuItem { Header = styleName };
                item.Click += (_, _) =>
                {
                    ConfigService.Current.ClockStyle = captured;
                    ConfigService.NotifyClockChanged();
                };
                styleMenu.Items.Add(item);
            }

            var worldMenu = new MenuItem { Header = "World Clock" };
            var presets = new (string Label, string TzId)[]
            {
                ("Off", ""),
                ("UTC", "UTC"),
                ("London (UK)", "GMT Standard Time"),
                ("New York (EST)", "Eastern Standard Time"),
                ("Tokyo (JST)", "Tokyo Standard Time"),
                ("Dubai (GST)", "Arabian Standard Time"),
                ("Singapore (SGT)", "Singapore Standard Time")
            };
            foreach (var (label, tzId) in presets)
            {
                string cLabel = label;
                string cTz = tzId;
                var item = new MenuItem { Header = label };
                item.Click += (_, _) =>
                {
                    ConfigService.Current.WorldClockTimeZoneId = cTz;
                    ConfigService.Current.WorldClockLabel = string.IsNullOrEmpty(cTz) ? "" : cLabel.Split(' ')[0];
                    ConfigService.NotifyClockChanged();
                };
                worldMenu.Items.Add(item);
            }

            var formatMenu = new MenuItem { Header = "Time Format" };
            var fmt12 = new MenuItem { Header = "12-Hour (AM/PM)" };
            fmt12.Click += (_, _) =>
            {
                ConfigService.Current.Use24HourClock = false;
                ConfigService.NotifyClockChanged();
            };
            var fmt24 = new MenuItem { Header = "24-Hour" };
            fmt24.Click += (_, _) =>
            {
                ConfigService.Current.Use24HourClock = true;
                ConfigService.NotifyClockChanged();
            };
            formatMenu.Items.Add(fmt12);
            formatMenu.Items.Add(fmt24);

            ContextMenu.Items.Insert(0, styleMenu);
            ContextMenu.Items.Insert(1, formatMenu);
            ContextMenu.Items.Insert(2, worldMenu);
        }

        private void OnClockSettingsChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyClockStyle();
                UpdateClock();
            }));
        }

        private void ApplyClockStyle()
        {
            string style = ConfigService.Current.ClockStyle ?? "Bold";
            DigitalView.Visibility = (style == "Bold" || style == "Minimal") ? Visibility.Visible : Visibility.Collapsed;
            FlipView.Visibility = style == "Flip" ? Visibility.Visible : Visibility.Collapsed;
            AnalogView.Visibility = style == "Analog" ? Visibility.Visible : Visibility.Collapsed;

            if (style == "Minimal")
            {
                TimeText.FontWeight = FontWeights.Light;
                TimeText.FontSize = 38;
            }
            else
            {
                TimeText.FontWeight = FontWeights.SemiBold;
                TimeText.FontSize = 36;
            }
        }

        private void UpdateClock()
        {
            DateTime now = DateTime.Now;
            bool is24 = ConfigService.Current.Use24HourClock;

            TimeText.Text = is24 ? now.ToString("HH:mm") : now.ToString("hh:mm tt");
            DateText.Text = now.ToString("dddd, MMM d");

            FlipHourText.Text = is24 ? now.ToString("HH") : now.ToString("hh");
            FlipMinText.Text = now.ToString("mm");
            FlipAmPmText.Text = is24 ? "" : now.ToString("tt");
            FlipAmPmText.Visibility = is24 ? Visibility.Collapsed : Visibility.Visible;
            FlipDateText.Text = now.ToString("dddd, MMM d");

            AnalogHourRotate.Angle = (now.Hour % 12) * 30.0 + now.Minute * 0.5;
            AnalogMinRotate.Angle = now.Minute * 6.0 + now.Second * 0.1;
            AnalogSecRotate.Angle = now.Second * 6.0;
            AnalogDayText.Text = now.ToString("dddd");
            AnalogDateText.Text = now.ToString("MMM d, yyyy");

            string tzId = ConfigService.Current.WorldClockTimeZoneId;
            if (!string.IsNullOrWhiteSpace(tzId))
            {
                try
                {
                    var tz = TimeZoneInfo.FindSystemTimeZoneById(tzId);
                    DateTime worldNow = TimeZoneInfo.ConvertTime(DateTime.UtcNow, tz);
                    string label = string.IsNullOrWhiteSpace(ConfigService.Current.WorldClockLabel) ? tz.StandardName : ConfigService.Current.WorldClockLabel;
                    string worldTime = is24 ? worldNow.ToString("HH:mm") : worldNow.ToString("hh:mm tt");
                    string worldStr = $"{label} · {worldTime}";

                    WorldClockText.Text = worldStr;
                    WorldClockText.Visibility = Visibility.Visible;
                    FlipWorldText.Text = worldStr;
                    FlipWorldText.Visibility = Visibility.Visible;
                    AnalogWorldText.Text = worldStr;
                    AnalogWorldText.Visibility = Visibility.Visible;
                    return;
                }
                catch { }
            }

            WorldClockText.Visibility = Visibility.Collapsed;
            FlipWorldText.Visibility = Visibility.Collapsed;
            AnalogWorldText.Visibility = Visibility.Collapsed;
        }

        protected override void ApplyTheme(ThemeBrushes theme)
        {
            CardBorder.Background = theme.CardBackground;
            CardBorder.BorderBrush = theme.CardBorder;
            CardBorder.CornerRadius = new CornerRadius(theme.CornerRadius);
            TimeText.Foreground = theme.PrimaryText;
            DateText.Foreground = theme.SecondaryText;
            FlipHourText.Foreground = theme.PrimaryText;
            FlipMinText.Foreground = theme.PrimaryText;
            FlipDateText.Foreground = theme.SecondaryText;
            AnalogDayText.Foreground = theme.PrimaryText;
            AnalogDateText.Foreground = theme.SecondaryText;
            AnalogHourHand.Stroke = theme.PrimaryText;
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            DragWidget(e);
        }
    }
}
