using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WidgetsV3
{
    public class DesktopWidgetWindow : Window
    {
        protected string WidgetId { get; }
        protected double DefaultLeft { get; }
        protected double DefaultTop { get; }
        public bool AllowClose { get; set; }

        private bool _isDragging;
        private bool _dragMoved;
        private Point _dragStartCursorDip;
        private double _dragStartLeft;
        private double _dragStartTop;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        public DesktopWidgetWindow(string widgetId, double defaultLeft, double defaultTop)
        {
            WidgetId = widgetId;
            DefaultLeft = defaultLeft;
            DefaultTop = defaultTop;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Topmost = false;

            RestorePosition();
            AttachContextMenu();

            SourceInitialized += (_, _) => DesktopPinHelper.Attach(this);
            Loaded += (_, _) =>
            {
                if (FindName("CardBorder") is Border card)
                    UiCraft.SetSquircleEnabled(card, true);
            };
            ConfigService.ThemeChanged += OnThemeChanged;
            Closed += (_, _) => ConfigService.ThemeChanged -= OnThemeChanged;
        }

        private void AttachContextMenu()
        {
            var menu = new ContextMenu();

            var openCc = new MenuItem { Header = "Open Control Center" };
            openCc.Click += (_, _) => App.Instance?.ShowControlCenter();

            var resetPos = new MenuItem { Header = "Reset Position" };
            resetPos.Click += (_, _) => ResetPosition();

            var sep = new Separator();
            if (Application.Current?.TryFindResource("DarkMenuSeparator") is Style sepStyle)
                sep.Style = sepStyle;

            var hideWidget = new MenuItem { Header = "Hide Widget" };
            hideWidget.Click += (_, _) =>
            {
                string toggleId = WidgetId.StartsWith("weather_", StringComparison.OrdinalIgnoreCase)
                    ? "weather"
                    : WidgetId;
                App.Instance?.SetWidgetEnabled(toggleId, false);
            };

            menu.Items.Add(openCc);
            menu.Items.Add(resetPos);
            menu.Items.Add(sep);
            menu.Items.Add(hideWidget);

            ContextMenu = menu;
        }

        public void RestorePosition()
        {
            if (ConfigService.Current.Positions.TryGetValue(WidgetId, out var pos))
            {
                if (pos.Width.HasValue && pos.Width.Value >= 120) Width = pos.Width.Value;
                if (pos.Height.HasValue && pos.Height.Value >= 80) Height = pos.Height.Value;
                SetClampedPosition(pos.Left, pos.Top);
            }
            else
            {
                SetClampedPosition(DefaultLeft, DefaultTop);
            }
        }

        public void ResetPosition()
        {
            SetClampedPosition(DefaultLeft, DefaultTop);
            SavePosition();
        }

        private Point GetCursorPositionDip()
        {
            if (!GetCursorPos(out var pt))
                return new Point(Left, Top);

            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget != null)
            {
                var m = source.CompositionTarget.TransformFromDevice;
                return m.Transform(new Point(pt.X, pt.Y));
            }
            return new Point(pt.X, pt.Y);
        }

        protected void DragWidget(MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            _isDragging = true;
            _dragMoved = false;
            _dragStartCursorDip = GetCursorPositionDip();
            _dragStartLeft = Left;
            _dragStartTop = Top;
            Mouse.Capture(this);
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_isDragging) return;

            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndDrag();
                return;
            }

            var cur = GetCursorPositionDip();
            double dx = cur.X - _dragStartCursorDip.X;
            double dy = cur.Y - _dragStartCursorDip.Y;

            if (!_dragMoved && (Math.Abs(dx) > 1.5 || Math.Abs(dy) > 1.5))
                _dragMoved = true;

            if (_dragMoved)
            {
                Left = _dragStartLeft + dx;
                Top = _dragStartTop + dy;
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_isDragging)
            {
                EndDrag();
                e.Handled = true;
            }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (_isDragging)
                EndDrag();
        }

        private void EndDrag()
        {
            if (!_isDragging) return;
            _isDragging = false;
            if (Mouse.Captured == this)
                Mouse.Capture(null);

            if (_dragMoved)
            {
                ApplySnapAlignment();
                SavePosition();
            }
        }

        private void ApplySnapAlignment()
        {
            double w = ActualWidth > 0 ? ActualWidth : (double.IsNaN(Width) ? 120 : Width);
            double h = ActualHeight > 0 ? ActualHeight : (double.IsNaN(Height) ? 80 : Height);

            double left = Left;
            double top = Top;

            // Hold Shift to snap cleanly to an 8px layout grid
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            {
                left = Math.Round(left / 8.0) * 8.0;
                top = Math.Round(top / 8.0) * 8.0;
            }

            // Gentle magnetic snap to primary screen edges (with 16px breathing margin)
            const double margin = 16;
            const double snapDist = 14;
            const double widgetGap = 12;
            double screenRight = SystemParameters.PrimaryScreenWidth - w - margin;
            double screenBottom = SystemParameters.WorkArea.Height - h - margin;

            bool snappedX = false;
            bool snappedY = false;

            if (Math.Abs(left - margin) <= snapDist) { left = margin; snappedX = true; }
            else if (Math.Abs(left - screenRight) <= snapDist) { left = screenRight; snappedX = true; }

            if (Math.Abs(top - margin) <= snapDist) { top = margin; snappedY = true; }
            else if (Math.Abs(top - screenBottom) <= snapDist) { top = screenBottom; snappedY = true; }

            // Magnetic alignment against other open desktop widgets (same edge or tidy 12px gap)
            if (Application.Current != null)
            {
                foreach (Window win in Application.Current.Windows)
                {
                    if (win == this || win is not DesktopWidgetWindow || !win.IsVisible) continue;
                    double ow = win.ActualWidth > 0 ? win.ActualWidth : win.Width;
                    double oh = win.ActualHeight > 0 ? win.ActualHeight : win.Height;
                    if (double.IsNaN(ow) || double.IsNaN(oh)) continue;

                    double oLeft = win.Left;
                    double oRight = win.Left + ow;
                    double oTop = win.Top;
                    double oBottom = win.Top + oh;

                    if (!snappedX)
                    {
                        if (Math.Abs(left - oLeft) <= 10) { left = oLeft; snappedX = true; }
                        else if (Math.Abs((left + w) - oRight) <= 10) { left = oRight - w; snappedX = true; }
                        else if (Math.Abs(left - (oRight + widgetGap)) <= 10) { left = oRight + widgetGap; snappedX = true; }
                        else if (Math.Abs((left + w) - (oLeft - widgetGap)) <= 10) { left = oLeft - widgetGap - w; snappedX = true; }
                    }

                    if (!snappedY)
                    {
                        if (Math.Abs(top - oTop) <= 10) { top = oTop; snappedY = true; }
                        else if (Math.Abs((top + h) - oBottom) <= 10) { top = oBottom - h; snappedY = true; }
                        else if (Math.Abs(top - (oBottom + widgetGap)) <= 10) { top = oBottom + widgetGap; snappedY = true; }
                        else if (Math.Abs((top + h) - (oTop - widgetGap)) <= 10) { top = oTop - widgetGap - h; snappedY = true; }
                    }
                }
            }

            SetClampedPosition(left, top);
        }

        protected void SaveBounds() => SavePosition();

        private void SetClampedPosition(double left, double top)
        {
            double minX = SystemParameters.VirtualScreenLeft;
            double minY = SystemParameters.VirtualScreenTop;
            double maxX = minX + SystemParameters.VirtualScreenWidth - Math.Max(double.IsNaN(Width) ? 120 : Width, 120);
            double maxY = minY + SystemParameters.VirtualScreenHeight - Math.Max(double.IsNaN(Height) ? 80 : Height, 80);

            Left = Math.Clamp(left, minX, Math.Max(minX, maxX));
            Top = Math.Clamp(top, minY, Math.Max(minY, maxY));
        }

        private void SavePosition()
        {
            ConfigService.Current.Positions[WidgetId] = new WidgetPosition
            {
                Left = Left,
                Top = Top,
                Width = double.IsNaN(Width) ? null : Width,
                Height = double.IsNaN(Height) ? null : Height
            };
            ConfigService.Save();
        }

        private void OnThemeChanged(ThemeBrushes theme)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyTheme(theme);
                if (FindName("CardBorder") is Border card)
                    UiCraft.SyncBorderSquircle(card);
            }));
        }

        protected virtual void ApplyTheme(ThemeBrushes theme) { }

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
    }
}
