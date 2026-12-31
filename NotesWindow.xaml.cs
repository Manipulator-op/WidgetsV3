using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WidgetsV3
{
    public partial class NotesWindow : DesktopWidgetWindow
    {
        private readonly DispatcherTimer _saveDebounce;
        private ThemeBrushes _currentTheme = ConfigService.GetThemeBrushes();
        private bool _isLoading = true;

        public NotesWindow() : base("notes", 380, 60)
        {
            InitializeComponent();
            RestorePosition();
            Width = Math.Clamp(Width, MinWidth, MaxWidth);
            Height = Math.Clamp(Height, MinHeight, MaxHeight);

            _saveDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _saveDebounce.Tick += (_, _) =>
            {
                _saveDebounce.Stop();
                ConfigService.Current.StickyNotesText = NotesBox.Text;
                ConfigService.Save();
            };

            NotesBox.Text = ConfigService.Current.StickyNotesText ?? "";
            ApplyTheme(ConfigService.GetThemeBrushes());
            ApplyMode(ConfigService.Current.StickyNotesChecklistMode);
            _isLoading = false;

            Closed += (_, _) =>
            {
                if (_saveDebounce.IsEnabled)
                {
                    _saveDebounce.Stop();
                    ConfigService.Current.StickyNotesText = NotesBox.Text;
                    ConfigService.Save();
                }
            };
        }

        public void FocusQuickInput()
        {
            Activate();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (ConfigService.Current.StickyNotesChecklistMode)
                    NewItemInput.Focus();
                else
                {
                    NotesBox.Focus();
                    NotesBox.CaretIndex = NotesBox.Text.Length;
                }
            }));
        }

        private void ApplyMode(bool checklistMode)
        {
            NoteModeGrid.Visibility = checklistMode ? Visibility.Collapsed : Visibility.Visible;
            ChecklistModeGrid.Visibility = checklistMode ? Visibility.Visible : Visibility.Collapsed;
            ModeToggleBtn.Content = checklistMode ? "Notes" : "Checklist";
            if (checklistMode) RenderChecklist();
        }

        private void ModeToggle_Click(object sender, RoutedEventArgs e)
        {
            bool next = !ConfigService.Current.StickyNotesChecklistMode;
            ConfigService.Current.StickyNotesChecklistMode = next;
            ConfigService.Save();
            ApplyMode(next);
        }

        private void NotesBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isLoading) return;
            _saveDebounce.Stop();
            _saveDebounce.Start();
        }

        private void RenderChecklist()
        {
            ChecklistPanel.Children.Clear();
            var items = ConfigService.Current.StickyNotesChecklist ??= new List<StickyNoteItem>();

            if (items.Count == 0)
            {
                ChecklistPanel.Children.Add(new TextBlock
                {
                    Text = "Add your first checklist item below.",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 12,
                    Margin = new Thickness(2, 6, 0, 0)
                });
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var cb = new CheckBox
                {
                    IsChecked = item.Done,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0),
                    Cursor = Cursors.Hand
                };
                cb.Click += (_, _) =>
                {
                    item.Done = cb.IsChecked == true;
                    ConfigService.Save();
                    RenderChecklist();
                };

                var tb = new TextBlock
                {
                    Text = item.Text,
                    Foreground = item.Done ? new SolidColorBrush(Color.FromRgb(100, 116, 139)) : _currentTheme.PrimaryText,
                    FontSize = 12.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    TextDecorations = item.Done ? TextDecorations.Strikethrough : null
                };

                var del = new Button
                {
                    Content = "✕",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Width = 20,
                    Height = 20,
                    Cursor = Cursors.Hand
                };
                int idx = i;
                del.Click += (_, _) =>
                {
                    if (idx >= 0 && idx < items.Count)
                    {
                        items.RemoveAt(idx);
                        ConfigService.Save();
                        RenderChecklist();
                    }
                };

                Grid.SetColumn(cb, 0);
                Grid.SetColumn(tb, 1);
                Grid.SetColumn(del, 2);
                row.Children.Add(cb);
                row.Children.Add(tb);
                row.Children.Add(del);
                ChecklistPanel.Children.Add(row);
            }
        }

        private void AddChecklistItem_Click(object sender, RoutedEventArgs e) => AddChecklistItem();

        private void NewItemInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                AddChecklistItem();
            }
        }

        private void AddChecklistItem()
        {
            string text = NewItemInput.Text.Trim();
            if (string.IsNullOrEmpty(text)) return;

            ConfigService.Current.StickyNotesChecklist ??= new List<StickyNoteItem>();
            ConfigService.Current.StickyNotesChecklist.Add(new StickyNoteItem { Text = text, Done = false });
            ConfigService.Save();

            NewItemInput.Text = "";
            RenderChecklist();
        }

        protected override void ApplyTheme(ThemeBrushes theme)
        {
            _currentTheme = theme;
            CardBorder.Background = theme.CardBackground;
            CardBorder.BorderBrush = theme.CardBorder;
            CardBorder.CornerRadius = new CornerRadius(theme.CornerRadius);
            TitleText.Foreground = theme.PrimaryText;
            NotesBox.Foreground = theme.PrimaryText;
            if (ConfigService.Current.StickyNotesChecklistMode) RenderChecklist();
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
