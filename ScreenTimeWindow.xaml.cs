using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WidgetsV3
{
    public partial class ScreenTimeWindow : DesktopWidgetWindow
    {
        private ThemeBrushes _currentTheme = ConfigService.GetThemeBrushes();

        public ScreenTimeWindow() : base("screentime", 680, 60)
        {
            InitializeComponent();
            RestorePosition();
            Width = Math.Clamp(Width, MinWidth, MaxWidth);
            Height = Math.Clamp(Height, MinHeight, MaxHeight);

            AppendContextMenuItems();
            ApplyTheme(ConfigService.GetThemeBrushes());

            ScreenTimeService.EnsureStarted();
            ScreenTimeService.Updated += OnScreenTimeUpdated;

            SizeChanged += (_, _) => RenderData();
            RenderData();

            Closed += (_, _) =>
            {
                ScreenTimeService.Updated -= OnScreenTimeUpdated;
                ScreenTimeService.StopIfUnused();
            };
        }

        private void AppendContextMenuItems()
        {
            if (ContextMenu == null) return;
            var viewDetails = new MenuItem { Header = "View Full Screen Time" };
            viewDetails.Click += (_, _) => App.Instance?.ShowControlCenter("screentime");

            var resetToday = new MenuItem { Header = "Reset Today's Stats" };
            resetToday.Click += (_, _) => ScreenTimeService.ResetToday();

            ContextMenu.Items.Insert(0, viewDetails);
            ContextMenu.Items.Insert(1, resetToday);
        }

        private void OnScreenTimeUpdated()
        {
            Dispatcher.BeginInvoke(new Action(RenderData));
        }

        private void RenderData()
        {
            var (totalSec, topApps) = ScreenTimeService.GetTodaySummary(3);
            TotalTimeText.Text = ScreenTimeService.FormatDuration(totalSec);

            RenderHourlyChart();
            RenderTopApps(topApps);
        }

        private void RenderHourlyChart()
        {
            HourlyBarsGrid.Children.Clear();
            List<ScreenTimeSlotSummary> slots = ScreenTimeService.GetToday12Slots();

            int maxSlotSec = slots.Max(s => s.TotalSeconds);
            int scaleTopSec = maxSlotSec <= 3600 ? 3600 : 7200; // 60m default like screenshot, expands to 2h if needed
            YAxisTopLabel.Text = scaleTopSec == 3600 ? "60m" : "2h";
            YAxisMidLabel.Text = scaleTopSec == 3600 ? "30m" : "1h";

            double maxChartHeight = Math.Max(56, (ActualHeight > 0 ? ActualHeight : Height) - 245);

            var blueBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246));   // Productivity / Coding
            var tealBrush = new SolidColorBrush(Color.FromRgb(13, 148, 136));   // Browsing / Social
            var orangeBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6));  // Entertainment / Media
            var grayBrush = new SolidColorBrush(Color.FromRgb(75, 85, 99));     // Other

            foreach (var slot in slots)
            {
                var colContainer = new Grid
                {
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(1, 0, 1, 0),
                    Background = Brushes.Transparent
                };

                if (slot.TotalSeconds > 0)
                {
                    double totalBarH = Math.Clamp((double)slot.TotalSeconds / scaleTopSec * maxChartHeight, 6, maxChartHeight);

                    var segments = new List<(int Sec, Brush Brush)>();
                    if (slot.GraySeconds > 0) segments.Add((slot.GraySeconds, grayBrush));
                    if (slot.OrangeSeconds > 0) segments.Add((slot.OrangeSeconds, orangeBrush));
                    if (slot.TealSeconds > 0) segments.Add((slot.TealSeconds, tealBrush));
                    if (slot.BlueSeconds > 0) segments.Add((slot.BlueSeconds, blueBrush));

                    var stack = new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Bottom,
                        HorizontalAlignment = HorizontalAlignment.Center
                    };

                    for (int i = 0; i < segments.Count; i++)
                    {
                        double segH = Math.Max(3.5, totalBarH * ((double)segments[i].Sec / slot.TotalSeconds));
                        bool isTop = i == 0;
                        stack.Children.Add(new Border
                        {
                            Width = 8,
                            Height = segH,
                            Background = segments[i].Brush,
                            CornerRadius = isTop ? new CornerRadius(4, 4, 0, 0) : new CornerRadius(0),
                            Margin = i > 0 ? new Thickness(0, 1.2, 0, 0) : new Thickness(0)
                        });
                    }

                    colContainer.Children.Add(stack);
                    colContainer.ToolTip = $"{ScreenTimeService.FormatSlotRange(slot.SlotIndex)}\n{ScreenTimeService.FormatDuration(slot.TotalSeconds)}";
                }
                else
                {
                    colContainer.Children.Add(new Border { Width = 8, Height = 2, Background = Brushes.Transparent });
                }

                HourlyBarsGrid.Children.Add(colContainer);
            }
        }

        private void RenderTopApps(List<ScreenTimeAppEntry> topApps)
        {
            TopAppsPanel.Children.Clear();

            if (topApps.Count == 0)
            {
                TopAppsPanel.Children.Add(new TextBlock
                {
                    Text = "Active apps will appear here as you work",
                    Foreground = _currentTheme.SecondaryText,
                    FontSize = 12,
                    Margin = new Thickness(0, 6, 0, 4)
                });
                return;
            }

            int maxSec = Math.Max(1, topApps[0].Seconds);
            var barBlue = new SolidColorBrush(Color.FromRgb(59, 130, 246));
            var trackBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));

            for (int i = 0; i < topApps.Count; i++)
            {
                var app = topApps[i];
                var row = new Grid
                {
                    Margin = i < topApps.Count - 1 ? new Thickness(0, 0, 0, 12) : new Thickness(0)
                };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                // App Icon or Crisp Brand Badge
                var iconTile = CreateAppBadge(app, 28);
                iconTile.Margin = new Thickness(0, 0, 11, 0);
                Grid.SetColumn(iconTile, 0);
                row.Children.Add(iconTile);

                // Name + Time + Blue Usage Progress Bar
                var rightStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

                var topLine = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
                var timeTxt = new TextBlock
                {
                    Text = ScreenTimeService.FormatDuration(app.Seconds),
                    Foreground = _currentTheme.SecondaryText,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(timeTxt, Dock.Right);
                topLine.Children.Add(timeTxt);

                var nameTxt = new TextBlock
                {
                    Text = app.Name,
                    Foreground = _currentTheme.PrimaryText,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                topLine.Children.Add(nameTxt);
                rightStack.Children.Add(topLine);

                double ratio = Math.Clamp((double)app.Seconds / maxSec, 0.05, 1.0);
                var track = new Border
                {
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    Background = trackBrush,
                    ClipToBounds = true
                };
                var barGrid = new Grid();
                barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
                barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1.0 - ratio), GridUnitType.Star) });
                var fill = new Border
                {
                    Background = barBlue,
                    CornerRadius = new CornerRadius(2)
                };
                Grid.SetColumn(fill, 0);
                barGrid.Children.Add(fill);
                track.Child = barGrid;

                rightStack.Children.Add(track);
                Grid.SetColumn(rightStack, 1);
                row.Children.Add(rightStack);

                TopAppsPanel.Children.Add(row);
            }
        }

        internal static Border CreateAppBadge(ScreenTimeAppEntry app, double size)
        {
            var tile = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(Math.Round(size * 0.26)),
                VerticalAlignment = VerticalAlignment.Center
            };

            if (app.Icon != null)
            {
                tile.Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
                tile.Padding = new Thickness(4);
                tile.Child = new Image
                {
                    Source = app.Icon,
                    Stretch = Stretch.Uniform
                };
            }
            else
            {
                Color c;
                try { c = (Color)ColorConverter.ConvertFromString(app.BadgeHex); }
                catch { c = Color.FromRgb(59, 130, 246); }

                tile.Background = new SolidColorBrush(c);
                tile.Child = new TextBlock
                {
                    Text = app.Monogram,
                    Foreground = Brushes.White,
                    FontSize = app.Monogram.Length > 2 ? size * 0.34 : app.Monogram.Length == 2 ? size * 0.38 : size * 0.46,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            return tile;
        }

        protected override void ApplyTheme(ThemeBrushes theme)
        {
            _currentTheme = theme;
            CardBorder.Background = theme.CardBackground;
            CardBorder.BorderBrush = theme.CardBorder;
            CardBorder.CornerRadius = new CornerRadius(theme.CornerRadius);
            TitleText.Foreground = theme.SecondaryText;
            TotalTimeText.Foreground = theme.PrimaryText;
            RenderData();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragWidget(e);

        private void RightThumb_DragDelta(object sender, DragDeltaEventArgs e) =>
            Width = Math.Clamp(Width + e.HorizontalChange, MinWidth, MaxWidth);

        private void BottomThumb_DragDelta(object sender, DragDeltaEventArgs e) =>
            Height = Math.Clamp(Height + e.VerticalChange, MinHeight, MaxHeight);

        private void CornerThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            Width = Math.Clamp(Width + e.HorizontalChange, MinWidth, MaxWidth);
            Height = Math.Clamp(Height + e.VerticalChange, MinHeight, MaxHeight);
        }

        private void Thumb_DragCompleted(object sender, DragCompletedEventArgs e) => SaveBounds();
    }
}
