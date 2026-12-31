using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WidgetsV3
{
    public partial class MusicWindow : DesktopWidgetWindow
    {
        private static readonly HashSet<string> AudioExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".wav", ".m4a", ".wma", ".aac"
        };

        private readonly DispatcherTimer _pollTimer;
        private readonly MediaPlayer _localPlayer = new MediaPlayer();
        private readonly List<string> _localTracks = new List<string>();
        private int _localIndex;
        private bool _localPlaying;
        private bool _localLoaded;
        private bool _externalActive;
        private bool _isPolling;
        private static MusicWindow? _activeInstance;

        private bool _isSeeking;
        private TimeSpan _trackDuration = TimeSpan.Zero;
        private Storyboard? _vinylStoryboard;
        private bool _vinylStarted;
        private bool _vinylSpinning;
        private bool _shuffleOn;
        private bool _repeatOn;
        private readonly Random _rng = new Random();
        private string _cachedArtPath = "";
        private System.Windows.Media.Imaging.BitmapImage? _cachedLocalArt;

        public MusicWindow() : base("music", 360, 360)
        {
            InitializeComponent();
            _activeInstance = this;
            ApplyTheme(ConfigService.GetThemeBrushes());

            MouseEnter += (_, _) => ExtraControlsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)));
            MouseLeave += (_, _) => ExtraControlsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(220)));

            _localPlayer.MediaEnded += (_, _) =>
            {
                if (_repeatOn) OpenLocalTrack(_localIndex, autoPlay: true);
                else NextLocalTrack(autoPlay: true);
            };
            ConfigService.MusicSettingsChanged += OnMusicSettingsChanged;

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0) };
            _pollTimer.Tick += async (_, _) => await PollExternalMediaAsync();
            _pollTimer.Start();

            Closed += (_, _) =>
            {
                if (_activeInstance == this) _activeInstance = null;
                _pollTimer.Stop();
                ConfigService.MusicSettingsChanged -= OnMusicSettingsChanged;
                try
                {
                    _localPlayer.Stop();
                    _localPlayer.Close();
                }
                catch { }
            };

            ReloadLocalTracks();
            _ = PollExternalMediaAsync();
        }

        public static List<string> GetLocalTrackFiles()
        {
            var result = new List<string>();
            string folder = ConfigService.Current.MusicFolder;
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                try
                {
                    foreach (string file in Directory.GetFiles(folder))
                    {
                        if (AudioExtensions.Contains(Path.GetExtension(file)))
                            result.Add(file);
                    }
                }
                catch { }
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public static bool IsLocalPlaybackActive()
        {
            var inst = _activeInstance;
            return inst != null && inst._localTracks.Count > 0 && (inst._localPlaying || !inst._externalActive);
        }

        public static bool TryGetLocalMediaSnapshot(out MediaSnapshot snap)
        {
            snap = new MediaSnapshot();
            var inst = _activeInstance;
            if (inst == null || inst._localTracks.Count == 0) return false;
            if (inst._externalActive && !inst._localPlaying) return false;

            try
            {
                MediaSnapshot? built = null;
                inst.Dispatcher.Invoke(() =>
                {
                    if (inst._localTracks.Count == 0) return;
                    string trackName = Path.GetFileNameWithoutExtension(inst._localTracks[inst._localIndex]);
                    TimeSpan dur = inst._localPlayer.NaturalDuration.HasTimeSpan
                        ? inst._localPlayer.NaturalDuration.TimeSpan
                        : TimeSpan.Zero;
                    TimeSpan pos = inst._localLoaded ? inst._localPlayer.Position : TimeSpan.Zero;

                    built = new MediaSnapshot
                    {
                        HasSession = true,
                        Title = trackName,
                        Artist = $"Local Music · {inst._localIndex + 1} / {inst._localTracks.Count}",
                        IsPlaying = inst._localPlaying,
                        Position = pos < TimeSpan.Zero ? TimeSpan.Zero : pos,
                        Duration = dur < TimeSpan.Zero ? TimeSpan.Zero : dur,
                        Thumbnail = inst.GetLocalTrackArt(inst._localTracks[inst._localIndex])
                    };
                });
                if (built != null)
                {
                    snap = built;
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static void ControlLocal(string action, TimeSpan? seekPos = null)
        {
            var inst = _activeInstance;
            if (inst == null) return;
            inst.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (inst._localTracks.Count == 0) return;
                switch (action)
                {
                    case "playpause":
                        inst.PlayPause_Click(inst, new RoutedEventArgs());
                        break;
                    case "next":
                        inst.OpenLocalTrack(inst._localIndex + 1, autoPlay: true);
                        break;
                    case "prev":
                        inst.OpenLocalTrack(inst._localIndex - 1, autoPlay: true);
                        break;
                    case "seek":
                        if (seekPos.HasValue && inst._localLoaded)
                        {
                            try { inst._localPlayer.Position = seekPos.Value; } catch { }
                            inst.RenderLocalState();
                        }
                        break;
                }
            }));
        }

        private void OnMusicSettingsChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ReloadLocalTracks();
                if (!_externalActive) RenderLocalState();
            }));
        }

        private void ReloadLocalTracks()
        {
            _localTracks.Clear();
            _localTracks.AddRange(GetLocalTrackFiles());
            _localIndex = 0;
            _localLoaded = false;
            if (_localPlaying)
            {
                _localPlaying = false;
                try { _localPlayer.Stop(); } catch { }
            }
        }

        private async Task PollExternalMediaAsync()
        {
            if (_isPolling) return;
            _isPolling = true;
            try
            {
                MediaSnapshot snap = await SmartNotchServices.GetMediaAsync(includeLocal: false);
                if (!IsLoaded && !IsVisible) return;

                if (snap.HasSession)
                {
                    _externalActive = true;
                    if (snap.IsPlaying && _localPlaying)
                    {
                        _localPlaying = false;
                        try { _localPlayer.Pause(); } catch { }
                    }

                    SongTitleText.Text = snap.Title;
                    ArtistText.Text = snap.Artist;
                    SetPlayIcon(snap.IsPlaying);
                    UpdateSeekBar(snap.Position, snap.Duration);

                    if (snap.Thumbnail != null)
                    {
                        AlbumArtImage.Source = snap.Thumbnail;
                        AlbumArtImage.Visibility = Visibility.Visible;
                        ArtFallback.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        AlbumArtImage.Visibility = Visibility.Collapsed;
                        ArtFallback.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    _externalActive = false;
                    RenderLocalState();
                }
            }
            catch { }
            finally
            {
                _isPolling = false;
            }
        }

        private void SetPlayIcon(bool isPlaying)
        {
            PlayPauseIcon.Data = Geometry.Parse(isPlaying
                ? "M6,19H10V5H6V19M14,5V19H18V5H14Z"
                : "M8,5.14V19.14L19,12.14L8,5.14Z");
            SetVinylSpinning(isPlaying);
        }

        private void SetVinylSpinning(bool spinning)
        {
            if (_vinylSpinning == spinning) return;
            _vinylSpinning = spinning;

            // Smoothly swing turntable needle onto or off the vinyl record
            var armAnim = new DoubleAnimation(spinning ? 18.0 : 0.0, TimeSpan.FromMilliseconds(360))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            TonearmRotate.BeginAnimation(RotateTransform.AngleProperty, armAnim);

            _vinylStoryboard ??= TryFindResource("VinylSpinStoryboard") as Storyboard;
            if (_vinylStoryboard == null) return;

            if (spinning)
            {
                if (!_vinylStarted)
                {
                    _vinylStoryboard.Begin(this, isControllable: true);
                    _vinylStarted = true;
                }
                else
                {
                    _vinylStoryboard.Resume(this);
                }
            }
            else if (_vinylStarted)
            {
                _vinylStoryboard.Pause(this);
            }
        }

        private System.Windows.Media.Imaging.BitmapImage? GetLocalTrackArt(string path)
        {
            if (string.Equals(_cachedArtPath, path, StringComparison.OrdinalIgnoreCase))
                return _cachedLocalArt;

            _cachedArtPath = path;
            _cachedLocalArt = Id3ArtReader.TryReadEmbeddedArt(path);
            return _cachedLocalArt;
        }

        private void RenderLocalState()
        {
            if (_localTracks.Count > 0)
            {
                string trackPath = _localTracks[_localIndex];
                string trackName = Path.GetFileNameWithoutExtension(trackPath);
                SongTitleText.Text = trackName;
                ArtistText.Text = $"Track {_localIndex + 1} of {_localTracks.Count}";

                var art = GetLocalTrackArt(trackPath);
                if (art != null)
                {
                    AlbumArtImage.Source = art;
                    AlbumArtImage.Visibility = Visibility.Visible;
                    ArtFallback.Visibility = Visibility.Collapsed;
                }
                else
                {
                    AlbumArtImage.Visibility = Visibility.Collapsed;
                    ArtFallback.Visibility = Visibility.Visible;
                }

                SetPlayIcon(_localPlaying);
                TimeSpan dur = _localPlayer.NaturalDuration.HasTimeSpan ? _localPlayer.NaturalDuration.TimeSpan : TimeSpan.Zero;
                UpdateSeekBar(_localLoaded ? _localPlayer.Position : TimeSpan.Zero, dur);
            }
            else
            {
                AlbumArtImage.Visibility = Visibility.Collapsed;
                ArtFallback.Visibility = Visibility.Visible;
                SongTitleText.Text = "Nothing Playing";
                ArtistText.Text = "Play media or pick a Music Folder";
                SetPlayIcon(false);
                UpdateSeekBar(TimeSpan.Zero, TimeSpan.Zero);
            }
        }

        private void OpenLocalTrack(int index, bool autoPlay)
        {
            if (_localTracks.Count == 0) return;
            _localIndex = ((index % _localTracks.Count) + _localTracks.Count) % _localTracks.Count;
            try
            {
                _localPlayer.Open(new Uri(_localTracks[_localIndex], UriKind.Absolute));
                _localLoaded = true;
                if (autoPlay)
                {
                    _localPlayer.Play();
                    _localPlaying = true;
                }
            }
            catch
            {
                _localPlaying = false;
            }
            RenderLocalState();
        }

        private void NextLocalTrack(bool autoPlay)
        {
            if (_localTracks.Count <= 1)
            {
                OpenLocalTrack(0, autoPlay);
                return;
            }

            int nextIdx = _shuffleOn ? _rng.Next(_localTracks.Count) : _localIndex + 1;
            if (_shuffleOn && nextIdx == _localIndex) nextIdx = (_localIndex + 1) % _localTracks.Count;
            OpenLocalTrack(nextIdx, autoPlay);
        }

        private void Shuffle_Click(object sender, RoutedEventArgs e)
        {
            _shuffleOn = !_shuffleOn;
            ShuffleIcon.Fill = new SolidColorBrush(_shuffleOn ? Color.FromRgb(56, 189, 248) : Color.FromRgb(148, 163, 184));
        }

        private void Repeat_Click(object sender, RoutedEventArgs e)
        {
            _repeatOn = !_repeatOn;
            RepeatIcon.Fill = new SolidColorBrush(_repeatOn ? Color.FromRgb(56, 189, 248) : Color.FromRgb(148, 163, 184));
        }

        private async void Prev_Click(object sender, RoutedEventArgs e)
        {
            if (_externalActive)
            {
                await SmartNotchServices.MediaPrevAsync();
                await Task.Delay(250);
                await PollExternalMediaAsync();
            }
            else if (_localTracks.Count > 0)
            {
                OpenLocalTrack(_localIndex - 1, autoPlay: true);
            }
        }

        private async void PlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (_externalActive)
            {
                await SmartNotchServices.MediaPlayPauseAsync();
                await Task.Delay(250);
                await PollExternalMediaAsync();
            }
            else if (_localTracks.Count > 0)
            {
                if (!_localLoaded)
                {
                    OpenLocalTrack(_localIndex, autoPlay: true);
                }
                else if (_localPlaying)
                {
                    _localPlayer.Pause();
                    _localPlaying = false;
                    RenderLocalState();
                }
                else
                {
                    _localPlayer.Play();
                    _localPlaying = true;
                    RenderLocalState();
                }
            }
        }

        private async void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_externalActive)
            {
                await SmartNotchServices.MediaNextAsync();
                await Task.Delay(250);
                await PollExternalMediaAsync();
            }
            else if (_localTracks.Count > 0)
            {
                OpenLocalTrack(_localIndex + 1, autoPlay: true);
            }
        }

        private void UpdateSeekBar(TimeSpan position, TimeSpan duration)
        {
            _trackDuration = duration;
            if (_isSeeking) return;

            ElapsedText.Text = FormatTime(position);
            DurationText.Text = FormatTime(duration);
            MusicSeekSlider.Value = duration.TotalSeconds > 0
                ? Math.Clamp((position.TotalSeconds / duration.TotalSeconds) * 100.0, 0, 100)
                : 0;
        }

        private void SeekSlider_DragStart(object sender, MouseButtonEventArgs e)
        {
            _isSeeking = true;
        }

        private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isSeeking && _trackDuration.TotalSeconds > 0)
            {
                TimeSpan preview = TimeSpan.FromSeconds(_trackDuration.TotalSeconds * (MusicSeekSlider.Value / 100.0));
                ElapsedText.Text = FormatTime(preview);
            }
        }

        private async void SeekSlider_DragEnd(object sender, MouseButtonEventArgs e)
        {
            _isSeeking = false;
            if (_trackDuration.TotalSeconds <= 0) return;

            TimeSpan target = TimeSpan.FromSeconds(_trackDuration.TotalSeconds * (MusicSeekSlider.Value / 100.0));
            ElapsedText.Text = FormatTime(target);

            if (_externalActive)
            {
                await SmartNotchServices.MediaSeekAsync(target);
            }
            else if (_localLoaded)
            {
                try { _localPlayer.Position = target; } catch { }
            }
        }

        private static string FormatTime(TimeSpan ts)
        {
            if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
            return ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
                : $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}";
        }

        protected override void ApplyTheme(ThemeBrushes theme)
        {
            CardBorder.Background = theme.CardBackground;
            CardBorder.BorderBrush = theme.CardBorder;
            CardBorder.CornerRadius = new CornerRadius(theme.CornerRadius);
            SongTitleText.Foreground = theme.PrimaryText;
            ArtistText.Foreground = theme.SecondaryText;
            ElapsedText.Foreground = theme.SecondaryText;
            DurationText.Foreground = theme.SecondaryText;
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (MusicSeekSlider.IsMouseOver) return;
            DragWidget(e);
        }
    }
}
