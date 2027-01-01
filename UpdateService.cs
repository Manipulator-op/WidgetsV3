using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WidgetsV3
{
    public static class UpdateService
    {
        private const string RepoOwner = "Manipulator-op";
        private const string RepoName = "WidgetsV3";

        private static readonly HttpClient Http = CreateHttpClient();
        private static int _checkingFlag;
        private static Window? _activeDialog;

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SnapIsle", CurrentVersionString));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return client;
        }

        public static Version CurrentVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v == null) return new Version(2, 0, 0);
                return new Version(
                    Math.Max(v.Major, 0),
                    Math.Max(v.Minor, 0),
                    Math.Max(v.Build, 0));
            }
        }

        public static string CurrentVersionString =>
            $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

        public sealed class ReleaseInfo
        {
            public Version Version { get; init; } = new Version(0, 0, 0);
            public string TagName { get; init; } = "";
            public string Title { get; init; } = "";
            public string Notes { get; init; } = "";
            public string ReleasePageUrl { get; init; } = "";
            public string? ZipDownloadUrl { get; init; }
            public string? ZipFileName { get; init; }
        }

        public static async Task CheckForUpdatesAsync(bool manual)
        {
            if (Interlocked.CompareExchange(ref _checkingFlag, 1, 0) != 0)
                return;

            try
            {
                var release = await FetchLatestReleaseAsync().ConfigureAwait(false);
                if (release == null)
                {
                    if (manual)
                        ShowInfoOnUi("Couldn't check for updates right now. Please check your internet connection and try again.");
                    return;
                }

                if (release.Version <= CurrentVersion)
                {
                    if (manual)
                        ShowInfoOnUi($"You're on the latest version of SnapIsle (v{CurrentVersionString}).");
                    return;
                }

                Application.Current?.Dispatcher.BeginInvoke(new Action(() => ShowUpdateDialog(release)));
            }
            catch
            {
                if (manual)
                    ShowInfoOnUi("Couldn't check for updates right now. Please try again later.");
            }
            finally
            {
                Interlocked.Exchange(ref _checkingFlag, 0);
            }
        }

        private static void ShowInfoOnUi(string message)
        {
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                MessageBox.Show(message, "SnapIsle Updates", MessageBoxButton.OK, MessageBoxImage.Information);
            }));
        }

        private static async Task<ReleaseInfo?> FetchLatestReleaseAsync()
        {
            var apiUri = new UriBuilder("https", "api.github.com", -1, $"/repos/{RepoOwner}/{RepoName}/releases/latest").Uri;
            using var resp = await Http.GetAsync(apiUri).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return null;

            string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagProp) ? (tagProp.GetString() ?? "") : "";
            if (!TryParseSemVer(tag, out var latestVersion))
                return null;

            string title = root.TryGetProperty("name", out var nameProp) && !string.IsNullOrWhiteSpace(nameProp.GetString())
                ? nameProp.GetString()!
                : $"SnapIsle {tag}";

            string body = root.TryGetProperty("body", out var bodyProp) ? (bodyProp.GetString() ?? "").Trim() : "";
            string htmlUrl = root.TryGetProperty("html_url", out var htmlProp) ? (htmlProp.GetString() ?? "") : "";

            string? zipUrl = null;
            string? zipName = null;
            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    string aName = asset.TryGetProperty("name", out var an) ? (an.GetString() ?? "") : "";
                    string aUrl = asset.TryGetProperty("browser_download_url", out var au) ? (au.GetString() ?? "") : "";
                    if (aName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(aUrl))
                    {
                        zipName = aName;
                        zipUrl = aUrl;
                        break;
                    }
                }
            }

            return new ReleaseInfo
            {
                Version = latestVersion,
                TagName = tag,
                Title = title,
                Notes = body,
                ReleasePageUrl = htmlUrl,
                ZipDownloadUrl = zipUrl,
                ZipFileName = zipName
            };
        }

        private static bool TryParseSemVer(string raw, out Version version)
        {
            version = new Version(0, 0, 0);
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string clean = raw.Trim().TrimStart('v', 'V');
            int dashIdx = clean.IndexOf('-');
            if (dashIdx >= 0) clean = clean[..dashIdx];

            string[] parts = clean.Split('.');
            if (parts.Length == 2 &&
                int.TryParse(parts[0], out int maj2) &&
                int.TryParse(parts[1], out int min2))
            {
                version = new Version(maj2, min2, 0);
                return true;
            }

            if (parts.Length >= 3 &&
                int.TryParse(parts[0], out int maj3) &&
                int.TryParse(parts[1], out int min3) &&
                int.TryParse(parts[2], out int pat3))
            {
                version = new Version(maj3, min3, pat3);
                return true;
            }

            return false;
        }

        private static void ShowUpdateDialog(ReleaseInfo release)
        {
            if (_activeDialog != null)
            {
                _activeDialog.Activate();
                return;
            }

            var bgCard = new SolidColorBrush(Color.FromRgb(16, 20, 30));
            var borderBrush = new SolidColorBrush(Color.FromArgb(60, 148, 163, 184));
            var textPrimary = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            var textMuted = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            var accentCyan = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            var accentDark = new SolidColorBrush(Color.FromRgb(12, 20, 34));
            var surfacePanel = new SolidColorBrush(Color.FromArgb(140, 26, 33, 49));

            var win = new Window
            {
                Title = "SnapIsle Update Available",
                Width = 440,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                Topmost = true,
                ShowInTaskbar = true,
                Icon = App.CreateBrandWindowIcon()
            };

            _activeDialog = win;
            win.Closed += (_, _) => _activeDialog = null;

            var rootBorder = new Border
            {
                Background = bgCard,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(22),
                Margin = new Thickness(10)
            };
            rootBorder.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 6,
                Opacity = 0.55,
                Color = Colors.Black
            };

            var stack = new StackPanel();

            // Header row (draggable)
            var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 14), Background = Brushes.Transparent };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.MouseLeftButtonDown += (_, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    try { win.DragMove(); } catch { }
                }
            };

            var iconSource = App.CreateBrandWindowIcon();
            if (iconSource != null)
            {
                var logo = new Image
                {
                    Source = iconSource,
                    Width = 38,
                    Height = 38,
                    Margin = new Thickness(0, 0, 12, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(logo, 0);
                headerGrid.Children.Add(logo);
            }

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = "New SnapIsle Update Available",
                Foreground = textPrimary,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = $"v{CurrentVersionString}  →  v{release.Version.Major}.{release.Version.Minor}.{release.Version.Build}",
                Foreground = accentCyan,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(titleStack, 1);
            headerGrid.Children.Add(titleStack);
            stack.Children.Add(headerGrid);

            // Release notes box
            string displayNotes = string.IsNullOrWhiteSpace(release.Notes)
                ? $"SnapIsle {release.TagName} is ready to download and install. Your settings and widgets will be preserved."
                : release.Notes;

            var notesBorder = new Border
            {
                Background = surfacePanel,
                BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 14),
                MaxHeight = 150
            };
            notesBorder.Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new TextBlock
                {
                    Text = displayNotes,
                    Foreground = textMuted,
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 18
                }
            };
            stack.Children.Add(notesBorder);

            // Progress area (hidden until user clicks Update Now)
            var statusText = new TextBlock
            {
                Text = "",
                Foreground = textMuted,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 6),
                Visibility = Visibility.Collapsed
            };
            var progressBar = new ProgressBar
            {
                Height = 6,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Foreground = accentCyan,
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 0, 14),
                Visibility = Visibility.Collapsed
            };
            stack.Children.Add(statusText);
            stack.Children.Add(progressBar);

            // Buttons row
            var btnGrid = new Grid();
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var laterBtn = new Button
            {
                Content = "Not Now",
                Height = 36,
                Foreground = textPrimary,
                Background = new SolidColorBrush(Color.FromArgb(45, 148, 163, 184)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(55, 148, 163, 184)),
                BorderThickness = new Thickness(1),
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                Cursor = Cursors.Hand
            };
            laterBtn.Click += (_, _) => win.Close();
            Grid.SetColumn(laterBtn, 0);
            btnGrid.Children.Add(laterBtn);

            var updateBtn = new Button
            {
                Content = "Update Now",
                Height = 36,
                Foreground = accentDark,
                Background = accentCyan,
                BorderThickness = new Thickness(0),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand
            };
            Grid.SetColumn(updateBtn, 2);
            btnGrid.Children.Add(updateBtn);

            bool openPageFallback = false;
            updateBtn.Click += async (_, _) =>
            {
                if (openPageFallback || string.IsNullOrWhiteSpace(release.ZipDownloadUrl))
                {
                    OpenReleasePage(release.ReleasePageUrl);
                    win.Close();
                    return;
                }

                updateBtn.IsEnabled = false;
                laterBtn.IsEnabled = false;
                updateBtn.Content = "Updating...";
                statusText.Visibility = Visibility.Visible;
                progressBar.Visibility = Visibility.Visible;
                statusText.Text = "Downloading update...";

                try
                {
                    var progress = new Progress<(string Status, double? Percent)>(p =>
                    {
                        statusText.Text = p.Status;
                        if (p.Percent.HasValue)
                        {
                            progressBar.IsIndeterminate = false;
                            progressBar.Value = p.Percent.Value;
                        }
                        else
                        {
                            progressBar.IsIndeterminate = true;
                        }
                    });

                    await DownloadAndApplyUpdateAsync(release.ZipDownloadUrl, progress);
                }
                catch (Exception ex)
                {
                    openPageFallback = true;
                    statusText.Text = $"Update failed: {ex.Message}";
                    progressBar.IsIndeterminate = false;
                    updateBtn.Content = "Open Download Page";
                    updateBtn.IsEnabled = true;
                    laterBtn.IsEnabled = true;
                }
            };

            stack.Children.Add(btnGrid);
            rootBorder.Child = stack;
            win.Content = rootBorder;
            win.Show();
            win.Activate();
        }

        private static async Task DownloadAndApplyUpdateAsync(
            string zipUrl,
            IProgress<(string Status, double? Percent)> progress)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "SnapIsleUpdate");
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, true);
            Directory.CreateDirectory(tempRoot);

            string zipFile = Path.Combine(tempRoot, "update.zip");
            string extractDir = Path.Combine(tempRoot, "extracted");

            using (var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
            {
                dlClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SnapIsle", CurrentVersionString));
                using var response = await dlClient.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                long? totalBytes = response.Content.Headers.ContentLength;
                await using var netStream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var fileStream = new FileStream(zipFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                byte[] buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer.AsMemory(0, buffer.Length)).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                    downloaded += read;
                    if (totalBytes.HasValue && totalBytes.Value > 0)
                    {
                        double pct = downloaded * 100.0 / totalBytes.Value;
                        progress.Report(($"Downloading update... {pct:0}%", pct));
                    }
                    else
                    {
                        progress.Report(($"Downloading update... ({downloaded / (1024.0 * 1024.0):0.0} MB)", null));
                    }
                }
            }

            progress.Report(("Extracting update...", null));
            await Task.Run(() => ZipFile.ExtractToDirectory(zipFile, extractDir, overwriteFiles: true)).ConfigureAwait(false);

            // Handle both flat ZIPs and single-nested-folder ZIPs
            string sourceDir = extractDir;
            if (!File.Exists(Path.Combine(sourceDir, "WidgetsV3.exe")))
            {
                var subDirs = Directory.GetDirectories(extractDir);
                if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "WidgetsV3.exe")))
                    sourceDir = subDirs[0];
            }

            string installDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
            string exePath = Environment.ProcessPath ?? Path.Combine(installDir, "WidgetsV3.exe");
            int currentPid = Environment.ProcessId;

            string scriptPath = Path.Combine(tempRoot, "apply-update.ps1");
            string EscapePs(string s) => s.Replace("'", "''");

            var ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
            ps.AppendLine($"$pidToWait = {currentPid}");
            ps.AppendLine("for ($i = 0; $i -lt 30; $i++) {");
            ps.AppendLine("    if (-not (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue)) { break }");
            ps.AppendLine("    Start-Sleep -Milliseconds 500");
            ps.AppendLine("}");
            ps.AppendLine($"$src = '{EscapePs(sourceDir)}'");
            ps.AppendLine($"$dst = '{EscapePs(installDir)}'");
            ps.AppendLine("Copy-Item -Path (Join-Path $src '*') -Destination $dst -Recurse -Force");
            ps.AppendLine($"Start-Process -FilePath '{EscapePs(exePath)}' -WorkingDirectory $dst");
            ps.AppendLine("Start-Sleep -Seconds 2");
            ps.AppendLine($"Remove-Item -Path '{EscapePs(tempRoot)}' -Recurse -Force");

            await File.WriteAllTextAsync(scriptPath, ps.ToString(), Encoding.UTF8).ConfigureAwait(false);

            progress.Report(("Restarting SnapIsle...", 100));

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            Application.Current?.Dispatcher.BeginInvoke(new Action(() => App.Instance?.QuitApp()));
        }

        private static void OpenReleasePage(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }
    }
}
