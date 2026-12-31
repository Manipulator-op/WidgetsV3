using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;

namespace WidgetsV3
{
    /// <summary>
    /// High-craft UI primitives: Apple-style C2 continuous squircle geometry,
    /// directional specular rim adorner, and native Windows 11 Mica backdrop.
    /// </summary>
    public static class UiCraft
    {
        public static readonly DependencyProperty SquircleEnabledProperty =
            DependencyProperty.RegisterAttached(
                "SquircleEnabled",
                typeof(bool),
                typeof(UiCraft),
                new PropertyMetadata(false, OnSquircleEnabledChanged));

        private static readonly DependencyProperty PaddingAdjustedProperty =
            DependencyProperty.RegisterAttached(
                "PaddingAdjusted",
                typeof(bool),
                typeof(UiCraft),
                new PropertyMetadata(false));

        private static readonly DependencyProperty RimAdornerProperty =
            DependencyProperty.RegisterAttached(
                "RimAdorner",
                typeof(SquircleRimAdorner),
                typeof(UiCraft),
                new PropertyMetadata(null));

        public static bool GetSquircleEnabled(DependencyObject obj) => (bool)obj.GetValue(SquircleEnabledProperty);
        public static void SetSquircleEnabled(DependencyObject obj, bool value) => obj.SetValue(SquircleEnabledProperty, value);

        private static void OnSquircleEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Border border) return;
            if ((bool)e.NewValue)
            {
                border.Loaded -= Border_SyncHandler;
                border.SizeChanged -= Border_SyncHandler;
                border.MouseEnter -= Border_RedrawRimHandler;
                border.MouseLeave -= Border_RedrawRimHandler;
                border.IsVisibleChanged -= Border_VisibilityChanged;
                border.Loaded += Border_SyncHandler;
                border.SizeChanged += Border_SyncHandler;
                border.MouseEnter += Border_RedrawRimHandler;
                border.MouseLeave += Border_RedrawRimHandler;
                border.IsVisibleChanged += Border_VisibilityChanged;

                if (border.IsLoaded)
                    SyncBorderSquircle(border);
            }
            else
            {
                border.Loaded -= Border_SyncHandler;
                border.SizeChanged -= Border_SyncHandler;
                border.MouseEnter -= Border_RedrawRimHandler;
                border.MouseLeave -= Border_RedrawRimHandler;
                border.IsVisibleChanged -= Border_VisibilityChanged;
                border.Clip = null;
                RemoveRimAdorner(border);
            }
        }

        private static void Border_RedrawRimHandler(object sender, RoutedEventArgs e)
        {
            if (sender is Border border && border.GetValue(RimAdornerProperty) is SquircleRimAdorner adorner)
                adorner.InvalidateVisual();
        }

        private static void Border_VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is Border border && border.GetValue(RimAdornerProperty) is SquircleRimAdorner adorner)
                adorner.InvalidateVisual();
        }

        private static void Border_SyncHandler(object sender, RoutedEventArgs e)
        {
            if (sender is Border border)
                SyncBorderSquircle(border);
        }

        public static void SyncBorderSquircle(Border border)
        {
            if (border == null) return;
            double w = border.ActualWidth;
            double h = border.ActualHeight;
            if (w <= 2 || h <= 2) return;

            // Preserve layout spacing once when handing stroke rendering to the C2 squircle rim adorner
            if (!(bool)border.GetValue(PaddingAdjustedProperty) && border.BorderThickness.Left > 0)
            {
                var bt = border.BorderThickness;
                var p = border.Padding;
                border.Padding = new Thickness(p.Left + bt.Left, p.Top + bt.Top, p.Right + bt.Right, p.Bottom + bt.Bottom);
                border.BorderThickness = new Thickness(0);
                border.SetValue(PaddingAdjustedProperty, true);
            }

            CornerRadius cr = border.CornerRadius;
            var clipGeo = CreateSquircleGeometry(w, h, cr, 0);
            border.Clip = clipGeo;

            var layer = AdornerLayer.GetAdornerLayer(border);
            if (layer == null) return;

            var existing = (SquircleRimAdorner?)border.GetValue(RimAdornerProperty);
            if (existing == null)
            {
                existing = new SquircleRimAdorner(border);
                border.SetValue(RimAdornerProperty, existing);
                layer.Add(existing);
            }

            existing.UpdateGeometry(CreateSquircleGeometry(w, h, cr, 0.5));
        }

        private static void RemoveRimAdorner(Border border)
        {
            var existing = (SquircleRimAdorner?)border.GetValue(RimAdornerProperty);
            if (existing != null)
            {
                var layer = AdornerLayer.GetAdornerLayer(border);
                layer?.Remove(existing);
                border.SetValue(RimAdornerProperty, null);
            }
        }

        /// <summary>
        /// Generates a frozen C2-continuous squircle StreamGeometry using symmetric dual-cubic
        /// corner smoothing (eliminates the curvature discontinuity kink of circular CornerRadius).
        /// </summary>
        public static StreamGeometry CreateSquircleGeometry(double width, double height, CornerRadius cr, double inset = 0)
        {
            double x0 = inset;
            double y0 = inset;
            double w = Math.Max(1, width - inset * 2);
            double h = Math.Max(1, height - inset * 2);
            double x1 = x0 + w;
            double y1 = y0 + h;

            double maxP = Math.Min(w, h) * 0.49;

            static (double p, double m, double t) CornerParams(double r, double maxSpan)
            {
                if (r <= 0.5) return (0, 0, 0);
                double p = Math.Min(r * 1.45, maxSpan);
                double rEff = p / 1.45;
                double m = rEff * 0.275;
                double t = rEff * 0.220;
                return (p, m, t);
            }

            var tl = CornerParams(cr.TopLeft, maxP);
            var tr = CornerParams(cr.TopRight, maxP);
            var br = CornerParams(cr.BottomRight, maxP);
            var bl = CornerParams(cr.BottomLeft, maxP);

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                // Start on top edge after top-left corner
                ctx.BeginFigure(new Point(x0 + tl.p, y0), isFilled: true, isClosed: true);

                // Top edge -> Top-Right corner
                ctx.LineTo(new Point(x1 - tr.p, y0), true, true);
                if (tr.p > 0)
                {
                    ctx.BezierTo(
                        new Point(x1 - tr.p * 0.56, y0),
                        new Point(x1 - tr.m - tr.t, y0 + tr.m - tr.t),
                        new Point(x1 - tr.m, y0 + tr.m), true, true);
                    ctx.BezierTo(
                        new Point(x1 - tr.m + tr.t, y0 + tr.m + tr.t),
                        new Point(x1, y0 + tr.p * 0.56),
                        new Point(x1, y0 + tr.p), true, true);
                }

                // Right edge -> Bottom-Right corner
                ctx.LineTo(new Point(x1, y1 - br.p), true, true);
                if (br.p > 0)
                {
                    ctx.BezierTo(
                        new Point(x1, y1 - br.p * 0.56),
                        new Point(x1 - br.m + br.t, y1 - br.m - br.t),
                        new Point(x1 - br.m, y1 - br.m), true, true);
                    ctx.BezierTo(
                        new Point(x1 - br.m - br.t, y1 - br.m + br.t),
                        new Point(x1 - br.p * 0.56, y1),
                        new Point(x1 - br.p, y1), true, true);
                }

                // Bottom edge -> Bottom-Left corner
                ctx.LineTo(new Point(x0 + bl.p, y1), true, true);
                if (bl.p > 0)
                {
                    ctx.BezierTo(
                        new Point(x0 + bl.p * 0.56, y1),
                        new Point(x0 + bl.m + bl.t, y1 - bl.m + bl.t),
                        new Point(x0 + bl.m, y1 - bl.m), true, true);
                    ctx.BezierTo(
                        new Point(x0 + bl.m - bl.t, y1 - bl.m - bl.t),
                        new Point(x0, y1 - bl.p * 0.56),
                        new Point(x0, y1 - bl.p), true, true);
                }

                // Left edge -> Top-Left corner
                ctx.LineTo(new Point(x0, y0 + tl.p), true, true);
                if (tl.p > 0)
                {
                    ctx.BezierTo(
                        new Point(x0, y0 + tl.p * 0.56),
                        new Point(x0 + tl.m - tl.t, y0 + tl.m + tl.t),
                        new Point(x0 + tl.m, y0 + tl.m), true, true);
                    ctx.BezierTo(
                        new Point(x0 + tl.m + tl.t, y0 + tl.m - tl.t),
                        new Point(x0 + tl.p * 0.56, y0),
                        new Point(x0 + tl.p, y0), true, true);
                }
            }

            geo.Freeze();
            return geo;
        }

        private sealed class SquircleRimAdorner : Adorner
        {
            private readonly Border _border;
            private Geometry? _geometry;

            public SquircleRimAdorner(Border border) : base(border)
            {
                _border = border;
                IsHitTestVisible = false;
                SnapsToDevicePixels = false;
            }

            public void UpdateGeometry(Geometry geometry)
            {
                _geometry = geometry;
                InvalidateVisual();
            }

            protected override void OnRender(DrawingContext dc)
            {
                if (!_border.IsVisible || _geometry == null || _border.BorderBrush == null) return;
                var pen = new Pen(_border.BorderBrush, 1.0);
                pen.Freeze();
                dc.DrawGeometry(null, pen, _geometry);
            }
        }

        #region Native Windows 11 Mica Backdrop

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        /// <summary>
        /// Enables dark title bar, rounded window corners, and Windows 11 Mica Alt backdrop.
        /// Returns true if native Mica backdrop was applied so the window can use translucent surfaces.
        /// </summary>
        public static bool TryEnableMicaBackdrop(Window window)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return false;

                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE

                int cornerPref = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE

                int backdropType = 4; // DWMSBT_TABBEDWINDOW (Mica Alt — rich dark depth)
                int hr = DwmSetWindowAttribute(hwnd, 38, ref backdropType, sizeof(int)); // DWMWA_SYSTEMBACKDROP_TYPE
                if (hr != 0)
                {
                    backdropType = 2; // Fallback to DWMSBT_MAINWINDOW (Standard Mica)
                    hr = DwmSetWindowAttribute(hwnd, 38, ref backdropType, sizeof(int));
                }

                if (hr == 0)
                {
                    var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                    DwmExtendFrameIntoClientArea(hwnd, ref margins);

                    var hwndSource = HwndSource.FromHwnd(hwnd);
                    if (hwndSource?.CompositionTarget != null)
                        hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;

                    window.Background = Brushes.Transparent;
                    return true;
                }
            }
            catch { }

            return false;
        }

        #endregion
    }
}
