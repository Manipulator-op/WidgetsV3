using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace WidgetsV3
{
    public partial class CalendarWindow : DesktopWidgetWindow
    {
        private sealed class DisplayEvent
        {
            public string? LocalId { get; init; }
            public string Title { get; init; } = "";
            public string Time { get; init; } = "";
            public string ColorHex { get; init; } = "#38BDF8";
            public bool IsGoogle { get; init; }
        }

        private readonly DispatcherTimer _refreshTimer;
        private readonly DispatcherTimer _reminderTimer;
        private readonly Dictionary<string, List<DisplayEvent>> _googleEventsByDate = new();
        private ThemeBrushes _currentTheme = ConfigService.GetThemeBrushes();
        private DateTime _displayedMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        private DateTime _selectedPopupDate = DateTime.Today;
        private string _selectedColorHex = "#38BDF8";
        private bool _isLoading;

        public CalendarWindow() : base("calendar", 60, 360)
        {
            InitializeComponent();
            RestorePosition();
            Width = Math.Clamp(Width, MinWidth, MaxWidth);
            Height = Math.Clamp(Height, MinHeight, MaxHeight);

            ApplyTheme(ConfigService.GetThemeBrushes());
            RenderCalendar();

            GoogleAuthService.AuthChanged += OnAuthChanged;

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _refreshTimer.Tick += async (_, _) => await LoadGoogleEventsAsync();
            _refreshTimer.Start();

            _reminderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _reminderTimer.Tick += (_, _) => CheckDueReminders();
            _reminderTimer.Start();

            Closed += (_, _) =>
            {
                _refreshTimer.Stop();
                _reminderTimer.Stop();
                GoogleAuthService.AuthChanged -= OnAuthChanged;
            };

            _ = LoadGoogleEventsAsync();
        }

        private void CheckDueReminders()
        {
            string todayKey = DateKey(DateTime.Today);
            if (ConfigService.Current.LocalCalendarEvents == null ||
                !ConfigService.Current.LocalCalendarEvents.TryGetValue(todayKey, out var list))
                return;

            DateTime now = DateTime.Now;
            bool changed = false;

            foreach (var ev in list)
            {
                if (string.IsNullOrWhiteSpace(ev.Time)) continue;
                if (ev.ReminderFiredDate == todayKey) continue;

                if (DateTime.TryParse(ev.Time, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out DateTime parsed) ||
                    DateTime.TryParse(ev.Time, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out parsed))
                {
                    DateTime due = DateTime.Today.Add(parsed.TimeOfDay);
                    double diffMin = (now - due).TotalMinutes;
                    if (diffMin >= 0 && diffMin <= 2.0)
                    {
                        ev.ReminderFiredDate = todayKey;
                        changed = true;
                        App.Instance?.ShowToastNotification("Calendar Reminder", $"{ev.Title} ({ev.Time})");
                    }
                }
            }

            if (changed) ConfigService.Save();
        }

        private void OnAuthChanged()
        {
            Dispatcher.BeginInvoke(new Action(() => _ = LoadGoogleEventsAsync()));
        }

        public async Task LoadGoogleEventsAsync()
        {
            if (_isLoading) return;
            _isLoading = true;
            try
            {
                DateTime monthStart = new DateTime(_displayedMonth.Year, _displayedMonth.Month, 1);
                DateTime gridStart = monthStart.AddDays(-(int)monthStart.DayOfWeek);
                DateTime gridEnd = gridStart.AddDays(42);

                GoogleCalendarResult res = await GoogleAuthService.GetCalendarEventsAsync(gridStart, gridEnd);
                if (!IsLoaded && !IsVisible) return;

                _googleEventsByDate.Clear();
                if (res.Status == "ok")
                {
                    foreach (var item in res.Items)
                    {
                        if (TryParseGoogleEventDate(item.Start, out DateTime localDate, out string formattedTime))
                        {
                            string key = DateKey(localDate);
                            if (!_googleEventsByDate.TryGetValue(key, out var list))
                            {
                                list = new List<DisplayEvent>();
                                _googleEventsByDate[key] = list;
                            }
                            list.Add(new DisplayEvent
                            {
                                Title = item.Title,
                                Time = formattedTime,
                                ColorHex = "#A78BFA",
                                IsGoogle = true
                            });
                        }
                    }
                }

                RenderCalendar();
            }
            catch { }
            finally
            {
                _isLoading = false;
            }
        }

        private static bool TryParseGoogleEventDate(string raw, out DateTime localDate, out string formattedTime)
        {
            localDate = DateTime.Today;
            formattedTime = "";
            if (string.IsNullOrWhiteSpace(raw)) return false;

            if (!raw.Contains('T'))
            {
                if (DateTime.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                {
                    localDate = d.Date;
                    formattedTime = "All day";
                    return true;
                }
            }

            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
            {
                DateTime local = dto.ToLocalTime().DateTime;
                localDate = local.Date;
                formattedTime = local.ToString("h:mm tt");
                return true;
            }

            return false;
        }

        private static string DateKey(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private List<DisplayEvent> GetEventsForDate(DateTime date)
        {
            var result = new List<DisplayEvent>();
            string key = DateKey(date);

            if (ConfigService.Current.LocalCalendarEvents != null &&
                ConfigService.Current.LocalCalendarEvents.TryGetValue(key, out var localList))
            {
                foreach (var ev in localList)
                {
                    result.Add(new DisplayEvent
                    {
                        LocalId = ev.Id,
                        Title = ev.Title,
                        Time = ev.Time,
                        ColorHex = string.IsNullOrWhiteSpace(ev.ColorHex) ? "#38BDF8" : ev.ColorHex,
                        IsGoogle = false
                    });
                }
            }

            if (_googleEventsByDate.TryGetValue(key, out var gList))
                result.AddRange(gList);

            return result;
        }

        private void RenderCalendar()
        {
            TitleText.Text = _displayedMonth.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
            DaysGrid.Children.Clear();

            DateTime today = DateTime.Today;
            DateTime firstOfMonth = new DateTime(_displayedMonth.Year, _displayedMonth.Month, 1);
            int startOffset = (int)firstOfMonth.DayOfWeek;
            DateTime gridStart = firstOfMonth.AddDays(-startOffset);

            var todayFill = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var todayText = new SolidColorBrush(Color.FromRgb(7, 17, 26));
            var hoverFill = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));

            for (int i = 0; i < 42; i++)
            {
                DateTime cellDate = gridStart.AddDays(i);
                bool isCurrentMonth = cellDate.Month == _displayedMonth.Month;
                bool isToday = cellDate == today;
                List<DisplayEvent> events = GetEventsForDate(cellDate);
                bool hasEvents = events.Count > 0;

                Color accentCol = hasEvents
                    ? ConfigService.ParseHex(events[0].ColorHex, Color.FromRgb(56, 189, 248))
                    : Color.FromRgb(56, 189, 248);

                Brush eventFill = new SolidColorBrush(Color.FromArgb(34, accentCol.R, accentCol.G, accentCol.B));
                Brush eventBorder = new SolidColorBrush(Color.FromArgb(92, accentCol.R, accentCol.G, accentCol.B));
                Brush eventHover = new SolidColorBrush(Color.FromArgb(58, accentCol.R, accentCol.G, accentCol.B));

                Brush baseBg = isToday ? todayFill : (hasEvents ? eventFill : Brushes.Transparent);
                Brush baseBorder = !isToday && hasEvents ? eventBorder : Brushes.Transparent;

                var cellBorder = new Border
                {
                    Background = baseBg,
                    BorderBrush = baseBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Margin = new Thickness(1.5),
                    Cursor = Cursors.Hand,
                    Opacity = isCurrentMonth ? 1.0 : 0.30
                };

                var innerGrid = new Grid();
                var dayText = new TextBlock
                {
                    Text = cellDate.Day.ToString(CultureInfo.InvariantCulture),
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                    FontSize = 12,
                    FontWeight = isToday ? FontWeights.Bold : (hasEvents ? FontWeights.SemiBold : FontWeights.Normal),
                    Foreground = isToday ? todayText : _currentTheme.PrimaryText,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = hasEvents ? new Thickness(0, 0, 0, 3) : new Thickness(0)
                };
                innerGrid.Children.Add(dayText);

                if (hasEvents)
                {
                    var dotsPanel = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(0, 0, 0, 3)
                    };
                    int dotCount = Math.Min(events.Count, 3);
                    for (int d = 0; d < dotCount; d++)
                    {
                        Color dc = ConfigService.ParseHex(events[d].ColorHex, Color.FromRgb(56, 189, 248));
                        dotsPanel.Children.Add(new Ellipse
                        {
                            Width = 4,
                            Height = 4,
                            Fill = isToday ? todayText : new SolidColorBrush(dc),
                            Margin = d > 0 ? new Thickness(2, 0, 0, 0) : new Thickness(0)
                        });
                    }
                    innerGrid.Children.Add(dotsPanel);
                }

                cellBorder.Child = innerGrid;

                if (!isToday)
                {
                    cellBorder.MouseEnter += (_, _) => cellBorder.Background = hasEvents ? eventHover : hoverFill;
                    cellBorder.MouseLeave += (_, _) => cellBorder.Background = baseBg;
                }

                if (hasEvents)
                {
                    cellBorder.ToolTip = BuildEventTooltip(cellDate, events);
                    ToolTipService.SetInitialShowDelay(cellBorder, 140);
                    ToolTipService.SetShowDuration(cellBorder, 12000);
                }

                DateTime capturedDate = cellDate;
                cellBorder.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    OpenDayPopup(capturedDate, cellBorder);
                };

                DaysGrid.Children.Add(cellBorder);
            }
        }

        private static ToolTip BuildEventTooltip(DateTime date, List<DisplayEvent> events)
        {
            var stack = new StackPanel { MaxWidth = 220 };
            stack.Children.Add(new TextBlock
            {
                Text = date.ToString("ddd, MMM d", CultureInfo.CurrentCulture),
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });

            foreach (var ev in events)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1.5, 0, 1.5) };
                Color dc = ConfigService.ParseHex(ev.ColorHex, Color.FromRgb(56, 189, 248));
                row.Children.Add(new Ellipse
                {
                    Width = 5,
                    Height = 5,
                    Fill = new SolidColorBrush(dc),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                });

                string line = string.IsNullOrWhiteSpace(ev.Time) ? ev.Title : $"{ev.Time} · {ev.Title}";
                row.Children.Add(new TextBlock
                {
                    Text = line,
                    Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 195
                });
                stack.Children.Add(row);
            }

            stack.Children.Add(new TextBlock
            {
                Text = "Click to add or edit",
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                FontSize = 10,
                Margin = new Thickness(0, 5, 0, 0)
            });

            return new ToolTip
            {
                Background = new SolidColorBrush(Color.FromArgb(242, 16, 21, 32)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
                HasDropShadow = true,
                Content = stack,
                Template = CreateRoundedTooltipTemplate()
            };
        }

        private static ControlTemplate CreateRoundedTooltipTemplate()
        {
            var template = new ControlTemplate(typeof(ToolTip));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            border.AppendChild(presenter);
            template.VisualTree = border;
            return template;
        }

        private bool _useEventTime;
        private int _wheelHour = 9;
        private int _wheelMin = 0;
        private bool _wheelPm;

        private void OpenDayPopup(DateTime date, UIElement target)
        {
            _selectedPopupDate = date;
            PopupDateText.Text = date.ToString("dddd, MMM d", CultureInfo.CurrentCulture);
            EventTitleInput.Text = "";
            _useEventTime = false;
            _wheelHour = 9;
            _wheelMin = 0;
            _wheelPm = false;
            UpdateTimeWheelUI();

            RefreshPopupEventsList();

            DayEventPopup.PlacementTarget = target;
            DayEventPopup.IsOpen = true;

            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => EventTitleInput.Focus()));
        }

        private void UpdateTimeWheelUI()
        {
            TimeWheelPanel.Visibility = _useEventTime ? Visibility.Visible : Visibility.Collapsed;
            AllDayToggleBtn.Content = _useEventTime ? "Time" : "All day";
            AllDayToggleBtn.Background = new SolidColorBrush(_useEventTime ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(36, 56, 189, 248));
            AllDayToggleBtn.Foreground = new SolidColorBrush(_useEventTime ? Color.FromRgb(203, 213, 225) : Color.FromRgb(56, 189, 248));

            HourWheelText.Text = _wheelHour.ToString("D2", CultureInfo.InvariantCulture);
            MinWheelText.Text = _wheelMin.ToString("D2", CultureInfo.InvariantCulture);
            AmPmWheelText.Text = _wheelPm ? "PM" : "AM";
        }

        private void AllDayToggle_Click(object sender, RoutedEventArgs e)
        {
            _useEventTime = !_useEventTime;
            UpdateTimeWheelUI();
        }

        private void StepHour(int delta)
        {
            _wheelHour = ((_wheelHour - 1 + delta) % 12 + 12) % 12 + 1;
            UpdateTimeWheelUI();
        }

        private void StepMinute(int delta)
        {
            _wheelMin = ((_wheelMin + delta) % 60 + 60) % 60;
            UpdateTimeWheelUI();
        }

        private void HourWheel_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            StepHour(e.Delta > 0 ? 1 : -1);
        }

        private void HourWheel_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            StepHour(1);
        }

        private void MinWheel_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            StepMinute(e.Delta > 0 ? 5 : -5);
        }

        private void MinWheel_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            StepMinute(5);
        }

        private void AmPmWheel_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            _wheelPm = !_wheelPm;
            UpdateTimeWheelUI();
        }

        private void AmPmWheel_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            _wheelPm = !_wheelPm;
            UpdateTimeWheelUI();
        }

        private void EventColor_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string hex) return;
            _selectedColorHex = hex;
            UpdateColorRing(ColorCyanBtn, hex == "#38BDF8");
            UpdateColorRing(ColorAmberBtn, hex == "#FBBF24");
            UpdateColorRing(ColorRoseBtn, hex == "#FB7185");
        }

        private static void UpdateColorRing(Button btn, bool selected)
        {
            if (btn.Template?.FindName("Ring", btn) is Border ring)
                ring.BorderBrush = selected ? Brushes.White : Brushes.Transparent;
        }

        private void RefreshPopupEventsList()
        {
            PopupEventsList.Children.Clear();
            var events = GetEventsForDate(_selectedPopupDate);

            if (events.Count == 0)
            {
                PopupEventsList.Children.Add(new TextBlock
                {
                    Text = "No events yet for this day.",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 0, 0, 2)
                });
                return;
            }

            foreach (var ev in events)
            {
                Color dc = ConfigService.ParseHex(ev.ColorHex, Color.FromRgb(56, 189, 248));
                var rowBorder = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8, 5, 6, 5),
                    Margin = new Thickness(0, 0, 0, 4)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var dot = new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = new SolidColorBrush(dc),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 7, 0)
                };
                Grid.SetColumn(dot, 0);
                grid.Children.Add(dot);

                var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                textStack.Children.Add(new TextBlock
                {
                    Text = ev.Title,
                    Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                if (!string.IsNullOrWhiteSpace(ev.Time) || ev.IsGoogle)
                {
                    string sub = ev.IsGoogle
                        ? (string.IsNullOrWhiteSpace(ev.Time) ? "Google Calendar" : $"{ev.Time} · Google")
                        : ev.Time;
                    textStack.Children.Add(new TextBlock
                    {
                        Text = sub,
                        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        FontSize = 10.5
                    });
                }

                Grid.SetColumn(textStack, 1);
                grid.Children.Add(textStack);

                if (!ev.IsGoogle && !string.IsNullOrEmpty(ev.LocalId))
                {
                    string localId = ev.LocalId;
                    var delBtn = new Button
                    {
                        Content = "✕",
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        Width = 20,
                        Height = 20,
                        Cursor = Cursors.Hand,
                        ToolTip = "Delete event",
                        Style = (Style)FindResource("CalNavButton")
                    };
                    delBtn.Click += (_, _) => DeleteLocalEvent(_selectedPopupDate, localId);
                    Grid.SetColumn(delBtn, 2);
                    grid.Children.Add(delBtn);
                }

                rowBorder.Child = grid;
                PopupEventsList.Children.Add(rowBorder);
            }
        }

        private void AddEvent_Click(object sender, RoutedEventArgs e) => SaveNewEventFromPopup();

        private void EventInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SaveNewEventFromPopup();
            }
            else if (e.Key == Key.Escape)
            {
                DayEventPopup.IsOpen = false;
            }
        }

        private void SaveNewEventFromPopup()
        {
            string title = EventTitleInput.Text.Trim();
            if (string.IsNullOrEmpty(title)) return;

            string time = _useEventTime
                ? $"{_wheelHour}:{_wheelMin:D2} {(_wheelPm ? "PM" : "AM")}"
                : "";
            string key = DateKey(_selectedPopupDate);

            ConfigService.Current.LocalCalendarEvents ??= new Dictionary<string, List<LocalCalendarEvent>>();
            if (!ConfigService.Current.LocalCalendarEvents.TryGetValue(key, out var list))
            {
                list = new List<LocalCalendarEvent>();
                ConfigService.Current.LocalCalendarEvents[key] = list;
            }

            list.Add(new LocalCalendarEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = title,
                Time = time,
                ColorHex = _selectedColorHex
            });

            ConfigService.NotifyCalendarEventsChanged();
            EventTitleInput.Text = "";
            _useEventTime = false;
            UpdateTimeWheelUI();
            RefreshPopupEventsList();
            RenderCalendar();
        }

        private void DeleteLocalEvent(DateTime date, string localId)
        {
            string key = DateKey(date);
            if (ConfigService.Current.LocalCalendarEvents != null &&
                ConfigService.Current.LocalCalendarEvents.TryGetValue(key, out var list))
            {
                list.RemoveAll(x => x.Id == localId);
                if (list.Count == 0)
                    ConfigService.Current.LocalCalendarEvents.Remove(key);
                ConfigService.NotifyCalendarEventsChanged();
            }

            RefreshPopupEventsList();
            RenderCalendar();
        }

        private void ClosePopup_Click(object sender, RoutedEventArgs e) => DayEventPopup.IsOpen = false;

        private void PrevMonth_Click(object sender, RoutedEventArgs e)
        {
            DayEventPopup.IsOpen = false;
            _displayedMonth = _displayedMonth.AddMonths(-1);
            RenderCalendar();
            _ = LoadGoogleEventsAsync();
        }

        private void NextMonth_Click(object sender, RoutedEventArgs e)
        {
            DayEventPopup.IsOpen = false;
            _displayedMonth = _displayedMonth.AddMonths(1);
            RenderCalendar();
            _ = LoadGoogleEventsAsync();
        }

        private void TitleText_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            DayEventPopup.IsOpen = false;
            _displayedMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            RenderCalendar();
            _ = LoadGoogleEventsAsync();
        }

        protected override void ApplyTheme(ThemeBrushes theme)
        {
            _currentTheme = theme;
            CardBorder.Background = theme.CardBackground;
            CardBorder.BorderBrush = theme.CardBorder;
            CardBorder.CornerRadius = new CornerRadius(theme.CornerRadius);
            TitleText.Foreground = theme.PrimaryText;

            foreach (UIElement child in WeekdayHeaderGrid.Children)
            {
                if (child is TextBlock tb)
                    tb.Foreground = theme.PrimaryText;
            }

            RenderCalendar();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragWidget(e);
        private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadGoogleEventsAsync();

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
