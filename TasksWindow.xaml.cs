using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WidgetsV3
{
    public partial class TasksWindow : DesktopWidgetWindow
    {
        private readonly DispatcherTimer _refreshTimer;
        private ThemeBrushes _currentTheme = ConfigService.GetThemeBrushes();
        private string? _currentListId;
        private bool _isLoading;

        public TasksWindow() : base("tasks", 660, 280)
        {
            InitializeComponent();
            RestorePosition();
            Width = Math.Clamp(Width, MinWidth, MaxWidth);
            Height = Math.Clamp(Height, MinHeight, MaxHeight);

            ApplyTheme(ConfigService.GetThemeBrushes());

            GoogleAuthService.AuthChanged += OnAuthChanged;

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _refreshTimer.Tick += async (_, _) => await LoadTasksAsync(_currentListId);
            _refreshTimer.Start();

            Closed += (_, _) =>
            {
                _refreshTimer.Stop();
                GoogleAuthService.AuthChanged -= OnAuthChanged;
            };

            _ = LoadTasksAsync();
        }

        private void OnAuthChanged()
        {
            Dispatcher.BeginInvoke(new Action(() => _ = LoadTasksAsync(_currentListId)));
        }

        public async Task LoadTasksAsync(string? listId = null)
        {
            if (_isLoading) return;
            _isLoading = true;
            try
            {
                GoogleTasksResult res = await GoogleAuthService.GetTasksAsync(listId);
                if (!IsLoaded && !IsVisible) return;
                RenderResult(res);
            }
            catch
            {
                RenderEmpty("Could not load tasks. Click ↻", showConnectBtn: false);
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void RenderResult(GoogleTasksResult res)
        {
            TasksPanel.Children.Clear();

            if (res.Status != "ok")
            {
                ListSelectorBtn.Visibility = Visibility.Collapsed;
                FallbackTitlePanel.Visibility = Visibility.Visible;
                AddRow.Visibility = Visibility.Collapsed;

                string msg = res.Status == "no-credentials"
                    ? "Add google-credentials.json and sign in via Control Center → Google Tasks"
                    : "Sign in via Control Center → Google Tasks";
                RenderEmpty(msg, showConnectBtn: true);
                return;
            }

            _currentListId = res.ActiveListId;
            FallbackTitlePanel.Visibility = Visibility.Collapsed;
            ListSelectorBtn.Visibility = Visibility.Visible;
            AddRow.Visibility = Visibility.Visible;

            var activeList = res.Lists.Find(l => l.Id == _currentListId) ?? (res.Lists.Count > 0 ? res.Lists[0] : null);
            ListSelectorBtn.Content = activeList?.Title ?? "Tasks";

            ListPopupItems.Children.Clear();
            foreach (var list in res.Lists)
            {
                bool isActive = list.Id == _currentListId;
                var itemBtn = CreatePopupListButton(list.Title, isActive);
                string targetId = list.Id;
                itemBtn.Click += (_, _) =>
                {
                    ListPopup.IsOpen = false;
                    _ = LoadTasksAsync(targetId);
                };
                ListPopupItems.Children.Add(itemBtn);
            }

            if (res.Items.Count == 0)
            {
                RenderEmpty("All caught up! ✨", showConnectBtn: false);
                return;
            }

            for (int i = 0; i < res.Items.Count; i++)
            {
                var task = res.Items[i];
                var row = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = i < res.Items.Count - 1 ? new Thickness(0, 0, 0, 7) : new Thickness(0)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var checkBtn = new Button
                {
                    Width = 17,
                    Height = 17,
                    Margin = new Thickness(0, 0, 9, 0),
                    Cursor = Cursors.Hand,
                    ToolTip = "Mark complete",
                    Background = Brushes.Transparent,
                    BorderBrush = new SolidColorBrush(Color.FromArgb(153, 255, 255, 255)),
                    BorderThickness = new Thickness(1.5),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var tpl = new ControlTemplate(typeof(Button));
                var ellipse = new FrameworkElementFactory(typeof(Border));
                ellipse.Name = "Circle";
                ellipse.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
                ellipse.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                ellipse.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                ellipse.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
                tpl.VisualTree = ellipse;
                var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
                hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(102, 34, 197, 94)), "Circle"));
                hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(34, 197, 94)), "Circle"));
                tpl.Triggers.Add(hoverTrigger);
                checkBtn.Template = tpl;

                string listIdCopy = task.ListId;
                string taskIdCopy = task.Id;
                checkBtn.Click += async (_, _) =>
                {
                    var updated = await GoogleAuthService.CompleteTaskAsync(listIdCopy, taskIdCopy);
                    if (IsLoaded || IsVisible) RenderResult(updated);
                };

                var titleText = new TextBlock
                {
                    Text = task.Title,
                    Foreground = _currentTheme.PrimaryText,
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(titleText, 1);

                grid.Children.Add(checkBtn);
                grid.Children.Add(titleText);
                row.Child = grid;
                TasksPanel.Children.Add(row);
            }
        }

        private void RenderEmpty(string message, bool showConnectBtn)
        {
            TasksPanel.Children.Clear();
            var box = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(8, 24, 8, 8)
            };

            box.Children.Add(new TextBlock
            {
                Text = message,
                Foreground = _currentTheme.SecondaryText,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });

            if (showConnectBtn)
            {
                var btn = new Button
                {
                    Content = "Open Control Center",
                    Margin = new Thickness(0, 12, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                if (Application.Current?.TryFindResource("AccentPillButton") is Style pillStyle)
                    btn.Style = pillStyle;
                btn.Click += (_, _) => App.Instance?.ShowControlCenter();
                box.Children.Add(btn);
            }

            TasksPanel.Children.Add(box);
        }

        private static Button CreatePopupListButton(string title, bool isActive)
        {
            var btn = new Button
            {
                Content = title,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = isActive ? new SolidColorBrush(Color.FromArgb(56, 56, 189, 248)) : Brushes.Transparent,
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 2),
                Cursor = Cursors.Hand
            };
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "Bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)), "Bd"));
            tpl.Triggers.Add(hover);
            btn.Template = tpl;
            return btn;
        }

        private void ListSelectorBtn_Click(object sender, RoutedEventArgs e) => ListPopup.IsOpen = !ListPopup.IsOpen;

        private void NewTaskInput_TextChanged(object sender, TextChangedEventArgs e) =>
            NewTaskPlaceholder.Visibility = string.IsNullOrEmpty(NewTaskInput.Text) ? Visibility.Visible : Visibility.Collapsed;

        private async void NewTaskInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await SubmitNewTaskAsync();
            }
        }

        private async void AddTask_Click(object sender, RoutedEventArgs e) => await SubmitNewTaskAsync();

        private async Task SubmitNewTaskAsync()
        {
            string title = NewTaskInput.Text.Trim();
            if (string.IsNullOrEmpty(title)) return;
            NewTaskInput.Text = "";
            var updated = await GoogleAuthService.AddTaskAsync(_currentListId ?? "@default", title);
            if (IsLoaded || IsVisible) RenderResult(updated);
        }

        protected override void ApplyTheme(ThemeBrushes theme)
        {
            _currentTheme = theme;
            CardBorder.Background = theme.CardBackground;
            CardBorder.BorderBrush = theme.CardBorder;
            CardBorder.CornerRadius = new CornerRadius(theme.CornerRadius);
            FallbackTitleText.Foreground = theme.PrimaryText;
            ListSelectorBtn.Foreground = theme.PrimaryText;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragWidget(e);
        private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadTasksAsync(_currentListId);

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
