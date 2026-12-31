using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WidgetsV3
{
    public partial class SystemMonitorWindow : DesktopWidgetWindow
    {
        private sealed class MetricCardElements
        {
            public Border Container { get; init; } = null!;
            public TextBlock NameText { get; init; } = null!;
            public TextBlock ValueText { get; init; } = null!;
            public Border BarTrack { get; init; } = null!;
            public Border BarFill { get; init; } = null!;
        }

        private readonly SystemMonitorService _service = new SystemMonitorService();
        private readonly DispatcherTimer _timer;
        private readonly Dictionary<string, MetricCardElements> _cards = new Dictionary<string, MetricCardElements>();
        private Dictionary<string, MetricReading> _latest = new Dictionary<string, MetricReading>
        {
            ["cpu"] = new MetricReading { Key = "cpu", Label = "CPU", Value = "--%", Percent = 0 },
            ["gpu"] = new MetricReading { Key = "gpu", Label = "GPU", Value = "--%", Percent = 0 },
            ["ram"] = new MetricReading { Key = "ram", Label = "RAM", Value = "--%", Percent = 0 },
            ["wifi"] = new MetricReading { Key = "wifi", Label = "WiFi", Value = "-- KB/s", Percent = 0 },
            ["disk"] = new MetricReading { Key = "disk", Label = "Disk", Value = "-- KB/s", Percent = 0 }
        };

        private List<string> _order;
        private int _visibleCount = 2;
        private bool _isSampling;
        private ThemeBrushes _currentTheme = ConfigService.GetThemeBrushes();
        private Point _dragStartPoint;
        private string? _dragKey;

        private static readonly LinearGradientBrush BarGradient = CreateBarGradient();

        private static LinearGradientBrush CreateBarGradient()
        {
            var brush = new LinearGradientBrush(
                Color.FromRgb(56, 189, 248),
                Color.FromRgb(129, 140, 248),
                new Point(0, 0.5),
                new Point(1, 0.5));
            brush.Freeze();
            return brush;
        }

        public SystemMonitorWindow() : base("sysmon", 660, 60)
        {
            _order = new List<string>(ConfigService.Current.SysMonOrder);

            InitializeComponent();
            // Restore saved size + position after XAML sets default Width/Height
            RestorePosition();
            Width = Math.Clamp(Width, MinWidth, MaxWidth);
            Height = Math.Clamp(Height, MinHeight, MaxHeight);

            ApplyTheme(ConfigService.GetThemeBrushes());
            CalcVisibleCount();
            RebuildCards();

            SizeChanged += (_, _) =>
            {
                int prev = _visibleCount;
                CalcVisibleCount();
                if (_visibleCount != prev)
                    RebuildCards();
                else
                    UpdateBarWidths(animate: false);
            };

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += async (_, _) => await PollStatsAsync();
            _timer.Start();

            Closed += (_, _) =>
            {
                _timer.Stop();
                _service.Dispose();
            };

            _ = PollStatsAsync();
        }

        private void CalcVisibleCount()
        {
            double h = double.IsNaN(ActualHeight) || ActualHeight <= 0 ? Height : ActualHeight;
            _visibleCount = Math.Clamp((int)Math.Floor((h - 54.0) / 56.0), 1, 5);
        }

        private async Task PollStatsAsync()
        {
            if (_isSampling) return;
            _isSampling = true;
            try
            {
                var readings = await Task.Run(() => _service.Sample());
                if (!IsLoaded && !IsVisible) return;

                _latest = readings;
                UpdateCardValues();
            }
            catch { }
            finally
            {
                _isSampling = false;
            }
        }

        private void RebuildCards()
        {
            MetricsPanel.Children.Clear();
            _cards.Clear();

            int count = Math.Min(_visibleCount, _order.Count);
            for (int i = 0; i < count; i++)
            {
                string key = _order[i];
                if (!_latest.TryGetValue(key, out var item)) continue;

                var normalBorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
                var dropHighlightBrush = new SolidColorBrush(Color.FromArgb(190, 56, 189, 248));
                string keyCopy = key;

                var cardBorder = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                    BorderBrush = normalBorderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = i < count - 1 ? new Thickness(0, 0, 0, 8) : new Thickness(0),
                    AllowDrop = true,
                    Cursor = Cursors.Hand,
                    ToolTip = "Drag to reorder"
                };

                cardBorder.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    _dragStartPoint = e.GetPosition(null);
                    _dragKey = keyCopy;
                };

                cardBorder.PreviewMouseMove += (_, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed || _dragKey != keyCopy) return;
                    Point pos = e.GetPosition(null);
                    if (Math.Abs(pos.Y - _dragStartPoint.Y) > 5 || Math.Abs(pos.X - _dragStartPoint.X) > 5)
                    {
                        _dragKey = null;
                        cardBorder.Opacity = 0.45;
                        try
                        {
                            DragDrop.DoDragDrop(cardBorder, new DataObject("SysMonMetricKey", keyCopy), DragDropEffects.Move);
                        }
                        finally
                        {
                            cardBorder.Opacity = 1.0;
                        }
                    }
                };

                cardBorder.DragOver += (_, e) =>
                {
                    if (e.Data.GetDataPresent("SysMonMetricKey"))
                    {
                        e.Effects = DragDropEffects.Move;
                        cardBorder.BorderBrush = dropHighlightBrush;
                    }
                    else
                    {
                        e.Effects = DragDropEffects.None;
                    }
                    e.Handled = true;
                };

                cardBorder.DragLeave += (_, _) =>
                {
                    cardBorder.BorderBrush = normalBorderBrush;
                };

                cardBorder.Drop += (_, e) =>
                {
                    cardBorder.BorderBrush = normalBorderBrush;
                    if (e.Data.GetDataPresent("SysMonMetricKey") &&
                        e.Data.GetData("SysMonMetricKey") is string sourceKey &&
                        !string.IsNullOrEmpty(sourceKey) &&
                        sourceKey != keyCopy)
                    {
                        MoveMetricToTarget(sourceKey, keyCopy);
                    }
                    e.Handled = true;
                };

                var stack = new StackPanel { Orientation = Orientation.Vertical };

                var topRow = new Grid { Margin = new Thickness(0, 0, 0, 5) };
                topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var nameText = new TextBlock
                {
                    Text = item.Label,
                    Foreground = _currentTheme.PrimaryText,
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var valText = new TextBlock
                {
                    Text = item.Value,
                    Foreground = _currentTheme.PrimaryText,
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(valText, 1);

                topRow.Children.Add(nameText);
                topRow.Children.Add(valText);

                var barTrack = new Border
                {
                    Height = 5,
                    CornerRadius = new CornerRadius(3),
                    Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                    ClipToBounds = true
                };

                var barFill = new Border
                {
                    Height = 5,
                    CornerRadius = new CornerRadius(3),
                    Background = BarGradient,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = 0
                };
                barTrack.Child = barFill;

                stack.Children.Add(topRow);
                stack.Children.Add(barTrack);
                cardBorder.Child = stack;

                MetricsPanel.Children.Add(cardBorder);
                _cards[key] = new MetricCardElements
                {
                    Container = cardBorder,
                    NameText = nameText,
                    ValueText = valText,
                    BarTrack = barTrack,
                    BarFill = barFill
                };
            }

            Dispatcher.BeginInvoke(new Action(() => UpdateBarWidths(animate: false)), DispatcherPriority.Loaded);
        }

        private void UpdateCardValues()
        {
            foreach (var kv in _cards)
            {
                if (_latest.TryGetValue(kv.Key, out var item))
                    kv.Value.ValueText.Text = item.Value;
            }
            UpdateBarWidths(animate: true);
        }

        private void UpdateBarWidths(bool animate)
        {
            foreach (var kv in _cards)
            {
                if (!_latest.TryGetValue(kv.Key, out var item)) continue;
                double trackWidth = kv.Value.BarTrack.ActualWidth;
                if (trackWidth <= 0)
                    trackWidth = Math.Max(40, (ActualWidth > 0 ? ActualWidth : Width) - 52);

                double targetWidth = trackWidth * (Math.Clamp(item.Percent, 0, 100) / 100.0);

                if (animate)
                {
                    var anim = new DoubleAnimation(targetWidth, TimeSpan.FromMilliseconds(320))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    kv.Value.BarFill.BeginAnimation(WidthProperty, anim);
                }
                else
                {
                    kv.Value.BarFill.BeginAnimation(WidthProperty, null);
                    kv.Value.BarFill.Width = targetWidth;
                }
            }
        }

        private void MoveMetricToTarget(string sourceKey, string targetKey)
        {
            int targetIndex = _order.IndexOf(targetKey);
            if (targetIndex < 0) return;
            _order.Remove(sourceKey);
            int insertIndex = Math.Clamp(targetIndex, 0, _order.Count);
            _order.Insert(insertIndex, sourceKey);
            ConfigService.Current.SysMonOrder = new List<string>(_order);
            ConfigService.Save();
            RebuildCards();
        }

        protected override void ApplyTheme(ThemeBrushes theme)
        {
            _currentTheme = theme;
            CardBorder.Background = theme.CardBackground;
            CardBorder.BorderBrush = theme.CardBorder;
            CardBorder.CornerRadius = new CornerRadius(theme.CornerRadius);
            TitleText.Foreground = theme.PrimaryText;

            foreach (var card in _cards.Values)
            {
                card.NameText.Foreground = theme.PrimaryText;
                card.ValueText.Foreground = theme.PrimaryText;
            }
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            DragWidget(e);
        }

        private void RightThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            Width = Math.Clamp(Width + e.HorizontalChange, MinWidth, MaxWidth);
        }

        private void BottomThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            Height = Math.Clamp(Height + e.VerticalChange, MinHeight, MaxHeight);
        }

        private void CornerThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            Width = Math.Clamp(Width + e.HorizontalChange, MinWidth, MaxWidth);
            Height = Math.Clamp(Height + e.VerticalChange, MinHeight, MaxHeight);
        }

        private void Thumb_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            SaveBounds();
        }
    }
}
