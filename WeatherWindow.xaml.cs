using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace WidgetsV3
{
    public partial class WeatherWindow : DesktopWidgetWindow
    {
        private readonly int _cityIndex;
        private string _cityName;
        private bool _isEditing;
        private readonly DispatcherTimer _refreshTimer;

        public string CityName => _cityName;

        public WeatherWindow(int cityIndex, string cityName)
            : base($"weather_{cityIndex}", 60 + cityIndex * 28, 196 + cityIndex * 28)
        {
            _cityIndex = cityIndex;
            _cityName = string.IsNullOrWhiteSpace(cityName) ? "Bhopal" : cityName.Trim();

            InitializeComponent();
            ApplyTheme(ConfigService.GetThemeBrushes());

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
            _refreshTimer.Tick += async (_, _) => await LoadWeatherAsync(_cityName);
            _refreshTimer.Start();

            Closed += (_, _) => _refreshTimer.Stop();

            _ = LoadWeatherAsync(_cityName);
        }

        public async Task LoadWeatherAsync(string cityName)
        {
            _cityName = cityName.Trim();
            CityBtn.Content = _cityName;

            WeatherCardData snap = await WeatherService.FetchAsync(_cityName);
            if (!IsLoaded && !IsVisible) return;

            if (!snap.Success)
            {
                if (!string.IsNullOrWhiteSpace(snap.ResolvedCity))
                    CityBtn.Content = snap.ResolvedCity;
                DescText.Text = snap.ErrorMessage;
                return;
            }

            CityBtn.Content = snap.ResolvedCity;
            TempText.Text = $"{snap.TempC}°C";
            DescText.Text = snap.Condition;
            WeatherIconText.Text = snap.Icon;
            MetaText.Text = $"Feels like {snap.FeelsLikeC}° · Wind {snap.WindKmh} km/h";
        }

        protected override void ApplyTheme(ThemeBrushes theme)
        {
            CardBorder.Background = theme.CardBackground;
            CardBorder.BorderBrush = theme.CardBorder;
            CardBorder.CornerRadius = new CornerRadius(theme.CornerRadius);
            CityBtn.Foreground = theme.PrimaryText;
            TempText.Foreground = theme.PrimaryText;
            DescText.Foreground = theme.SecondaryText;
            MetaText.Foreground = theme.SecondaryText;
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_isEditing) return;
            DragWidget(e);
        }

        private void CityBtn_Click(object sender, RoutedEventArgs e)
        {
            _isEditing = true;
            CityBtn.Visibility = Visibility.Collapsed;
            CityInputBorder.Visibility = Visibility.Visible;
            CityInput.Text = CityBtn.Content?.ToString() ?? _cityName;
            CityInput.Focus();
            CityInput.SelectAll();
        }

        private async void CityInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await CommitCityEditAsync();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CancelCityEdit();
            }
        }

        private async void CityInput_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isEditing)
                await CommitCityEditAsync();
        }

        private void CancelCityEdit()
        {
            _isEditing = false;
            CityInputBorder.Visibility = Visibility.Collapsed;
            CityBtn.Visibility = Visibility.Visible;
        }

        private async Task CommitCityEditAsync()
        {
            if (!_isEditing) return;
            _isEditing = false;

            string nextCity = CityInput.Text.Trim();
            CityInputBorder.Visibility = Visibility.Collapsed;
            CityBtn.Visibility = Visibility.Visible;

            if (!string.IsNullOrWhiteSpace(nextCity) &&
                !nextCity.Equals(_cityName, StringComparison.OrdinalIgnoreCase))
            {
                var cities = ConfigService.Current.WeatherCities;
                if (_cityIndex >= 0 && _cityIndex < cities.Count)
                {
                    cities[_cityIndex] = nextCity;
                    ConfigService.NotifyWeatherCitiesChanged();
                }

                await LoadWeatherAsync(nextCity);
            }
        }
    }
}
