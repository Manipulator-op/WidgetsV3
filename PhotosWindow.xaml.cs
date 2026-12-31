using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WidgetsV3
{
    public partial class PhotosWindow : DesktopWidgetWindow
    {
        private static readonly HashSet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"
        };

        private readonly List<string> _photos = new List<string>();
        private int _index;
        private double _clipRadius = 21;
        private readonly DispatcherTimer _slideTimer = new DispatcherTimer();

        public PhotosWindow() : base("photos", 360, 60)
        {
            InitializeComponent();
            RestorePosition();
            Width = Math.Clamp(Width, MinWidth, MaxWidth);
            Height = Math.Clamp(Height, MinHeight, MaxHeight);

            ApplyTheme(ConfigService.GetThemeBrushes());

            _slideTimer.Tick += (_, _) => ShowPhoto(_index + 1, animate: true);
            ConfigService.PhotosSettingsChanged += OnPhotosSettingsChanged;
            Closed += (_, _) =>
            {
                _slideTimer.Stop();
                ConfigService.PhotosSettingsChanged -= OnPhotosSettingsChanged;
            };

            ReloadPhotos();
        }

        private void OnPhotosSettingsChanged()
        {
            Dispatcher.BeginInvoke(new Action(ReloadPhotos));
        }

        public static List<string> ResolveCurrentPhotoFiles()
        {
            var cfg = ConfigService.Current;
            var result = new List<string>();

            try
            {
                if (cfg.PhotoMode == "single")
                {
                    if (!string.IsNullOrWhiteSpace(cfg.SinglePhotoPath) && File.Exists(cfg.SinglePhotoPath))
                        result.Add(cfg.SinglePhotoPath);
                }
                else if (cfg.PhotoMode == "google")
                {
                    string cacheDir = Path.Combine(ConfigService.AppDataDir, "google-photos-cache");
                    if (Directory.Exists(cacheDir))
                    {
                        foreach (string file in Directory.GetFiles(cacheDir))
                        {
                            if (ImageExtensions.Contains(Path.GetExtension(file)))
                                result.Add(file);
                        }
                    }
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(cfg.PhotoFolder) && Directory.Exists(cfg.PhotoFolder))
                    {
                        foreach (string file in Directory.GetFiles(cfg.PhotoFolder))
                        {
                            if (ImageExtensions.Contains(Path.GetExtension(file)))
                                result.Add(file);
                        }
                    }
                }
            }
            catch { }

            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public void ReloadPhotos()
        {
            _slideTimer.Stop();
            _photos.Clear();
            _photos.AddRange(ResolveCurrentPhotoFiles());
            _index = 0;

            if (_photos.Count == 0)
            {
                PhotoImage.Source = null;
                PhotoBackdropImage.Source = null;
                PhotoImage.Visibility = Visibility.Collapsed;
                PhotoBackdropImage.Visibility = Visibility.Collapsed;
                EdgeNavOverlay.Visibility = Visibility.Collapsed;
                EmptyState.Visibility = Visibility.Visible;
                return;
            }

            EmptyState.Visibility = Visibility.Collapsed;
            PhotoImage.Visibility = Visibility.Visible;
            PhotoBackdropImage.Visibility = Visibility.Visible;
            EdgeNavOverlay.Visibility = _photos.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

            ShowPhoto(0, animate: false);

            if (_photos.Count > 1)
            {
                int sec = Math.Max(1, ConfigService.Current.PhotoIntervalSeconds);
                _slideTimer.Interval = TimeSpan.FromSeconds(sec);
                _slideTimer.Start();
            }
        }

        private void ShowPhoto(int nextIndex, bool animate)
        {
            if (_photos.Count == 0) return;
            _index = ((nextIndex % _photos.Count) + _photos.Count) % _photos.Count;
            string filePath = _photos[_index];

            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 1000;
                bmp.UriSource = new Uri(filePath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();

                if (animate)
                {
                    var fadeOut = new DoubleAnimation(1.0, 0.2, TimeSpan.FromMilliseconds(140));
                    fadeOut.Completed += (_, _) =>
                    {
                        PhotoImage.Source = bmp;
                        PhotoBackdropImage.Source = bmp;
                        var fadeIn = new DoubleAnimation(0.2, 1.0, TimeSpan.FromMilliseconds(220))
                        {
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                        };
                        PhotoImage.BeginAnimation(OpacityProperty, fadeIn);
                    };
                    PhotoImage.BeginAnimation(OpacityProperty, fadeOut);
                }
                else
                {
                    PhotoImage.BeginAnimation(OpacityProperty, null);
                    PhotoImage.Opacity = 1.0;
                    PhotoImage.Source = bmp;
                    PhotoBackdropImage.Source = bmp;
                }
            }
            catch { }
        }

        private void UpdateRoundedClip()
        {
            double w = PhotoClipContainer.ActualWidth;
            double h = PhotoClipContainer.ActualHeight;
            if (w <= 0 || h <= 0) return;
            double r = Math.Max(0, _clipRadius);
            PhotoClipContainer.Clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
        }

        private void PhotoClipContainer_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateRoundedClip();

        protected override void ApplyTheme(ThemeBrushes theme)
        {
            CardBorder.Background = theme.CardBackground;
            CardBorder.BorderBrush = theme.CardBorder;
            CardBorder.CornerRadius = new CornerRadius(theme.CornerRadius);
            _clipRadius = Math.Max(0, theme.CornerRadius - 1);
            UpdateRoundedClip();
            EmptyTitleText.Foreground = theme.PrimaryText;
            EmptyHintText.Foreground = theme.SecondaryText;
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragWidget(e);

        private void Card_MouseEnter(object sender, MouseEventArgs e) { }

        private void Card_MouseLeave(object sender, MouseEventArgs e)
        {
            LeftNavVisual.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160)));
            RightNavVisual.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160)));
        }

        private void LeftNavZone_MouseEnter(object sender, MouseEventArgs e)
        {
            if (_photos.Count > 1)
                LeftNavVisual.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));
        }

        private void LeftNavZone_MouseLeave(object sender, MouseEventArgs e)
        {
            LeftNavVisual.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160)));
        }

        private void RightNavZone_MouseEnter(object sender, MouseEventArgs e)
        {
            if (_photos.Count > 1)
                RightNavVisual.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));
        }

        private void RightNavZone_MouseLeave(object sender, MouseEventArgs e)
        {
            RightNavVisual.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160)));
        }

        private void LeftNavZone_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            RestartSlideTimer();
            ShowPhoto(_index - 1, animate: true);
        }

        private void RightNavZone_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            RestartSlideTimer();
            ShowPhoto(_index + 1, animate: true);
        }

        private void RestartSlideTimer()
        {
            if (_photos.Count > 1)
            {
                _slideTimer.Stop();
                _slideTimer.Start();
            }
        }

        private void OpenControlCenter_Click(object sender, RoutedEventArgs e) => App.Instance?.ShowControlCenter();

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
