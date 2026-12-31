using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace WidgetsV3
{
    public sealed class GoogleCalendarItem
    {
        public string Title { get; init; } = "(No title)";
        public string Start { get; init; } = "";
    }

    public sealed class GoogleCalendarResult
    {
        public string Status { get; init; } = "signed-out"; // ok, signed-out, no-credentials
        public List<GoogleCalendarItem> Items { get; init; } = new List<GoogleCalendarItem>();
    }

    public sealed class GoogleTaskListInfo
    {
        public string Id { get; init; } = "";
        public string Title { get; init; } = "Tasks";
    }

    public sealed class GoogleTaskItem
    {
        public string Id { get; init; } = "";
        public string ListId { get; init; } = "";
        public string Title { get; init; } = "(Untitled)";
    }

    public sealed class GoogleTasksResult
    {
        public string Status { get; init; } = "signed-out";
        public List<GoogleTaskListInfo> Lists { get; init; } = new List<GoogleTaskListInfo>();
        public string ActiveListId { get; init; } = "@default";
        public List<GoogleTaskItem> Items { get; init; } = new List<GoogleTaskItem>();
    }

    public sealed class GooglePhotosPickResult
    {
        public bool Ok { get; init; }
        public int Count { get; init; }
        public string Error { get; init; } = "";
    }

    public static class GoogleAuthService
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        public static event Action? AuthChanged;

        public static string GooglePhotosCacheDir =>
            Path.Combine(ConfigService.AppDataDir, "google-photos-cache");

        private static string TokenPath =>
            Path.Combine(ConfigService.AppDataDir, "google-token.json");

        public static string? FindConfigFile(string fileName)
        {
            string local = Path.Combine(AppContext.BaseDirectory, fileName);
            if (File.Exists(local)) return local;

            string appData = Path.Combine(ConfigService.AppDataDir, fileName);
            if (File.Exists(appData)) return appData;

            return null;
        }

        public static string? FindCredentialsPath() => FindConfigFile("google-credentials.json");

        public static string GetAuthStatus()
        {
            if (FindCredentialsPath() == null) return "no-credentials";
            return File.Exists(TokenPath) ? "connected" : "signed-out";
        }

        public static void SignOut()
        {
            try
            {
                if (File.Exists(TokenPath))
                    File.Delete(TokenPath);
            }
            catch { }

            try
            {
                if (Directory.Exists(GooglePhotosCacheDir))
                    Directory.Delete(GooglePhotosCacheDir, recursive: true);
            }
            catch { }

            AuthChanged?.Invoke();
            ConfigService.NotifyPhotosChanged();
        }

        private sealed class ClientCredentials
        {
            public string ClientId { get; init; } = "";
            public string ClientSecret { get; init; } = "";
            public string AuthUri { get; init; } = "";
            public string TokenUri { get; init; } = "";
        }

        private sealed class ApiEndpoints
        {
            public string redirect_uri { get; set; } = "";
            public string scopes { get; set; } = "";
            public string calendar_events_url { get; set; } = "";
            public string task_lists_url { get; set; } = "";
            public string tasks_base_url { get; set; } = "";
            public string photos_sessions_url { get; set; } = "";
            public string photos_media_items_url { get; set; } = "";
        }

        private sealed class StoredTokens
        {
            public string access_token { get; set; } = "";
            public string refresh_token { get; set; } = "";
            public long expires_at_unix { get; set; }
        }

        private static ClientCredentials? LoadCredentials()
        {
            string? path = FindCredentialsPath();
            if (path == null) return null;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                JsonElement root = doc.RootElement;
                JsonElement creds = root.TryGetProperty("installed", out var inst) ? inst
                                  : root.TryGetProperty("web", out var web) ? web
                                  : root;

                string clientId = creds.GetProperty("client_id").GetString() ?? "";
                string clientSecret = creds.TryGetProperty("client_secret", out var sec) ? (sec.GetString() ?? "") : "";
                string authUri = creds.TryGetProperty("auth_uri", out var aUri) ? (aUri.GetString() ?? "") : "";
                string tokenUri = creds.TryGetProperty("token_uri", out var tUri) ? (tUri.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(authUri) || string.IsNullOrWhiteSpace(tokenUri))
                    return null;

                return new ClientCredentials
                {
                    ClientId = clientId,
                    ClientSecret = clientSecret,
                    AuthUri = authUri,
                    TokenUri = tokenUri
                };
            }
            catch
            {
                return null;
            }
        }

        private static ApiEndpoints? LoadEndpoints()
        {
            string? path = FindConfigFile("google-endpoints.json");
            if (path == null) return null;
            try
            {
                return JsonSerializer.Deserialize<ApiEndpoints>(File.ReadAllText(path));
            }
            catch
            {
                return null;
            }
        }

        private static StoredTokens? LoadTokens()
        {
            try
            {
                if (!File.Exists(TokenPath)) return null;
                return JsonSerializer.Deserialize<StoredTokens>(File.ReadAllText(TokenPath));
            }
            catch
            {
                return null;
            }
        }

        private static void SaveTokens(StoredTokens tokens)
        {
            try
            {
                Directory.CreateDirectory(ConfigService.AppDataDir);
                File.WriteAllText(TokenPath, JsonSerializer.Serialize(tokens, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        public static async Task<(bool Ok, string Message)> SignInAsync()
        {
            ClientCredentials? creds = LoadCredentials();
            if (creds == null)
                return (false, "Place google-credentials.json in the app folder or %AppData%\\WidgetsV3 first.");

            ApiEndpoints? ep = LoadEndpoints();
            if (ep == null || string.IsNullOrWhiteSpace(ep.redirect_uri) || string.IsNullOrWhiteSpace(ep.scopes))
                return (false, "Place google-endpoints.json next to google-credentials.json first.");

            string redirectPrefix = new Uri(ep.redirect_uri).GetLeftPart(UriPartial.Authority) + "/";
            using var listener = new HttpListener();
            listener.Prefixes.Add(redirectPrefix);
            try
            {
                listener.Start();
            }
            catch (Exception ex)
            {
                return (false, $"Could not start local callback server: {ex.Message}");
            }

            string authUrl =
                creds.AuthUri +
                "?client_id=" + Uri.EscapeDataString(creds.ClientId) +
                "&redirect_uri=" + Uri.EscapeDataString(ep.redirect_uri) +
                "&response_type=code" +
                "&scope=" + Uri.EscapeDataString(ep.scopes) +
                "&access_type=offline" +
                "&prompt=consent";

            try
            {
                Process.Start(new ProcessStartInfo(authUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                listener.Stop();
                return (false, $"Could not open browser: {ex.Message}");
            }

            try
            {
                var contextTask = listener.GetContextAsync();
                var completed = await Task.WhenAny(contextTask, Task.Delay(TimeSpan.FromMinutes(3)));
                if (completed != contextTask)
                {
                    listener.Stop();
                    return (false, "Sign-in timed out.");
                }

                HttpListenerContext ctx = await contextTask;
                string? code = ctx.Request.QueryString["code"];
                string? error = ctx.Request.QueryString["error"];

                if (!string.IsNullOrWhiteSpace(error) || string.IsNullOrWhiteSpace(code))
                {
                    await WriteHtmlResponseAsync(ctx.Response, 400, "<h2>Sign-in cancelled or failed. You can close this tab.</h2>");
                    return (false, string.IsNullOrWhiteSpace(error) ? "No authorization code received." : error);
                }

                var form = new Dictionary<string, string>
                {
                    ["code"] = code,
                    ["client_id"] = creds.ClientId,
                    ["client_secret"] = creds.ClientSecret,
                    ["redirect_uri"] = ep.redirect_uri,
                    ["grant_type"] = "authorization_code"
                };

                using var res = await Http.PostAsync(creds.TokenUri, new FormUrlEncodedContent(form));
                string body = await res.Content.ReadAsStringAsync();

                if (!res.IsSuccessStatusCode)
                {
                    await WriteHtmlResponseAsync(ctx.Response, 500, "<h2>Token exchange failed. Please try again.</h2>");
                    return (false, "Google token exchange failed.");
                }

                using JsonDocument doc = JsonDocument.Parse(body);
                string access = doc.RootElement.GetProperty("access_token").GetString() ?? "";
                string refresh = doc.RootElement.TryGetProperty("refresh_token", out var rEl) ? (rEl.GetString() ?? "") : "";
                int expiresIn = doc.RootElement.TryGetProperty("expires_in", out var eEl) ? eEl.GetInt32() : 3500;

                var existing = LoadTokens();
                if (string.IsNullOrWhiteSpace(refresh) && existing != null)
                    refresh = existing.refresh_token;

                SaveTokens(new StoredTokens
                {
                    access_token = access,
                    refresh_token = refresh,
                    expires_at_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + Math.Max(60, expiresIn - 60)
                });

                await WriteHtmlResponseAsync(ctx.Response, 200,
                    "<h2 style='font-family:Segoe UI,sans-serif;text-align:center;margin-top:60px;'>Connected! You can close this tab and return to your widgets.</h2>");

                AuthChanged?.Invoke();
                return (true, "Connected");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
            finally
            {
                try { listener.Stop(); } catch { }
            }
        }

        private static async Task WriteHtmlResponseAsync(HttpListenerResponse response, int statusCode, string html)
        {
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(html);
                response.StatusCode = statusCode;
                response.ContentType = "text/html; charset=utf-8";
                response.ContentLength64 = bytes.Length;
                await response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
                response.OutputStream.Close();
            }
            catch { }
        }

        private static async Task<string?> GetValidAccessTokenAsync()
        {
            ClientCredentials? creds = LoadCredentials();
            StoredTokens? tokens = LoadTokens();
            if (creds == null || tokens == null) return null;

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!string.IsNullOrWhiteSpace(tokens.access_token) && tokens.expires_at_unix > now)
                return tokens.access_token;

            if (string.IsNullOrWhiteSpace(tokens.refresh_token))
            {
                SignOut();
                return null;
            }

            try
            {
                var form = new Dictionary<string, string>
                {
                    ["client_id"] = creds.ClientId,
                    ["client_secret"] = creds.ClientSecret,
                    ["refresh_token"] = tokens.refresh_token,
                    ["grant_type"] = "refresh_token"
                };

                using var res = await Http.PostAsync(creds.TokenUri, new FormUrlEncodedContent(form));
                string body = await res.Content.ReadAsStringAsync();

                if (!res.IsSuccessStatusCode)
                {
                    if (body.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase))
                        SignOut();
                    return null;
                }

                using JsonDocument doc = JsonDocument.Parse(body);
                tokens.access_token = doc.RootElement.GetProperty("access_token").GetString() ?? "";
                int expiresIn = doc.RootElement.TryGetProperty("expires_in", out var eEl) ? eEl.GetInt32() : 3500;
                tokens.expires_at_unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + Math.Max(60, expiresIn - 60);
                SaveTokens(tokens);
                return tokens.access_token;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<(bool Ok, bool Expired, string Body)> GoogleSendAsync(HttpMethod method, string url, string? jsonBody = null)
        {
            string? token = await GetValidAccessTokenAsync();
            if (string.IsNullOrWhiteSpace(token))
                return (false, true, "");

            try
            {
                using var req = new HttpRequestMessage(method, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (jsonBody != null)
                    req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                using var res = await Http.SendAsync(req);
                string body = await res.Content.ReadAsStringAsync();
                if (res.StatusCode == HttpStatusCode.Unauthorized)
                {
                    SignOut();
                    return (false, true, "");
                }

                return (res.IsSuccessStatusCode, false, body);
            }
            catch
            {
                return (false, false, "");
            }
        }

        public static async Task<GoogleCalendarResult> GetCalendarEventsAsync(DateTime? rangeStart = null, DateTime? rangeEnd = null)
        {
            string status = GetAuthStatus();
            if (status != "connected")
                return new GoogleCalendarResult { Status = status };

            ApiEndpoints? ep = LoadEndpoints();
            if (ep == null || string.IsNullOrWhiteSpace(ep.calendar_events_url))
                return new GoogleCalendarResult { Status = "no-credentials" };

            DateTimeOffset minTime = rangeStart.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(rangeStart.Value, DateTimeKind.Local)).ToUniversalTime()
                : DateTimeOffset.UtcNow;
            DateTimeOffset maxTime = rangeEnd.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(rangeEnd.Value, DateTimeKind.Local)).ToUniversalTime()
                : minTime.AddDays(7);
            int maxResults = rangeStart.HasValue ? 60 : 10;

            string url =
                ep.calendar_events_url +
                "?timeMin=" + Uri.EscapeDataString(minTime.ToString("O")) +
                "&timeMax=" + Uri.EscapeDataString(maxTime.ToString("O")) +
                $"&maxResults={maxResults}&singleEvents=true&orderBy=startTime";

            var (ok, expired, body) = await GoogleSendAsync(HttpMethod.Get, url);
            if (expired) return new GoogleCalendarResult { Status = "signed-out" };
            if (!ok) return new GoogleCalendarResult { Status = "ok" };

            var items = new List<GoogleCalendarItem>();
            try
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var ev in arr.EnumerateArray())
                    {
                        string title = ev.TryGetProperty("summary", out var s) && !string.IsNullOrWhiteSpace(s.GetString())
                            ? s.GetString()!
                            : "(No title)";

                        string start = "";
                        if (ev.TryGetProperty("start", out var st))
                        {
                            if (st.TryGetProperty("dateTime", out var dt)) start = dt.GetString() ?? "";
                            else if (st.TryGetProperty("date", out var d)) start = d.GetString() ?? "";
                        }

                        items.Add(new GoogleCalendarItem { Title = title, Start = start });
                    }
                }
            }
            catch { }

            return new GoogleCalendarResult { Status = "ok", Items = items };
        }

        public static async Task<GoogleTasksResult> GetTasksAsync(string? requestedListId = null)
        {
            string status = GetAuthStatus();
            if (status != "connected")
                return new GoogleTasksResult { Status = status };

            ApiEndpoints? ep = LoadEndpoints();
            if (ep == null || string.IsNullOrWhiteSpace(ep.task_lists_url) || string.IsNullOrWhiteSpace(ep.tasks_base_url))
                return new GoogleTasksResult { Status = "no-credentials" };

            var (listsOk, listsExpired, listsBody) = await GoogleSendAsync(HttpMethod.Get, ep.task_lists_url);
            if (listsExpired) return new GoogleTasksResult { Status = "signed-out" };

            var lists = new List<GoogleTaskListInfo>();
            if (listsOk)
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(listsBody);
                    if (doc.RootElement.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var l in arr.EnumerateArray())
                        {
                            lists.Add(new GoogleTaskListInfo
                            {
                                Id = l.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "",
                                Title = l.TryGetProperty("title", out var tEl) ? (tEl.GetString() ?? "Tasks") : "Tasks"
                            });
                        }
                    }
                }
                catch { }
            }

            string activeListId =
                (!string.IsNullOrWhiteSpace(requestedListId) && lists.Exists(l => l.Id == requestedListId))
                    ? requestedListId
                    : (lists.Count > 0 ? lists[0].Id : "@default");

            string tasksUrl = ep.tasks_base_url.TrimEnd('/') + "/" + Uri.EscapeDataString(activeListId) + "/tasks?showCompleted=false&maxResults=20";
            var (tasksOk, tasksExpired, tasksBody) = await GoogleSendAsync(HttpMethod.Get, tasksUrl);
            if (tasksExpired) return new GoogleTasksResult { Status = "signed-out" };

            var items = new List<GoogleTaskItem>();
            if (tasksOk)
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(tasksBody);
                    if (doc.RootElement.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var t in arr.EnumerateArray())
                        {
                            string title = t.TryGetProperty("title", out var tEl) ? (tEl.GetString() ?? "") : "";
                            if (string.IsNullOrWhiteSpace(title)) continue;
                            items.Add(new GoogleTaskItem
                            {
                                Id = t.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "",
                                ListId = activeListId,
                                Title = title
                            });
                        }
                    }
                }
                catch { }
            }

            return new GoogleTasksResult
            {
                Status = "ok",
                Lists = lists,
                ActiveListId = activeListId,
                Items = items
            };
        }

        public static async Task<GoogleTasksResult> CompleteTaskAsync(string listId, string taskId)
        {
            ApiEndpoints? ep = LoadEndpoints();
            if (ep == null || string.IsNullOrWhiteSpace(ep.tasks_base_url))
                return new GoogleTasksResult { Status = "no-credentials" };

            string url = ep.tasks_base_url.TrimEnd('/') + "/" + Uri.EscapeDataString(listId) + "/tasks/" + Uri.EscapeDataString(taskId);
            await GoogleSendAsync(HttpMethod.Patch, url, "{\"status\":\"completed\"}");
            return await GetTasksAsync(listId);
        }

        public static async Task<GoogleTasksResult> AddTaskAsync(string listId, string title)
        {
            ApiEndpoints? ep = LoadEndpoints();
            if (ep == null || string.IsNullOrWhiteSpace(ep.tasks_base_url))
                return new GoogleTasksResult { Status = "no-credentials" };

            string targetList = string.IsNullOrWhiteSpace(listId) ? "@default" : listId;
            string url = ep.tasks_base_url.TrimEnd('/') + "/" + Uri.EscapeDataString(targetList) + "/tasks";
            string payload = JsonSerializer.Serialize(new { title });
            await GoogleSendAsync(HttpMethod.Post, url, payload);
            return await GetTasksAsync(targetList);
        }

        public static async Task<GooglePhotosPickResult> PickGooglePhotosAsync()
        {
            if (GetAuthStatus() != "connected")
                return new GooglePhotosPickResult { Ok = false, Error = "Sign in with Google first (in Google Calendar or Tasks tab)." };

            ApiEndpoints? ep = LoadEndpoints();
            if (ep == null || string.IsNullOrWhiteSpace(ep.photos_sessions_url) || string.IsNullOrWhiteSpace(ep.photos_media_items_url))
                return new GooglePhotosPickResult { Ok = false, Error = "Place google-endpoints.json next to google-credentials.json first." };

            string? token = await GetValidAccessTokenAsync();
            if (string.IsNullOrWhiteSpace(token))
                return new GooglePhotosPickResult { Ok = false, Error = "Google session expired. Please Sign In again." };

            string sessionId = "";
            string pickerUri = "";
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, ep.photos_sessions_url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Content = new StringContent("{}", Encoding.UTF8, "application/json");

                using var res = await Http.SendAsync(req);
                if (!res.IsSuccessStatusCode)
                {
                    if (res.StatusCode == HttpStatusCode.Forbidden)
                        return new GooglePhotosPickResult { Ok = false, Error = "Enable \"Google Photos Picker API\" in Google Cloud Console, then Sign Out & Sign In again." };
                    return new GooglePhotosPickResult { Ok = false, Error = $"Could not open Google Photos ({(int)res.StatusCode})." };
                }

                using JsonDocument doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                sessionId = doc.RootElement.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                pickerUri = doc.RootElement.TryGetProperty("pickerUri", out var uEl) ? (uEl.GetString() ?? "") : "";
            }
            catch (Exception ex)
            {
                return new GooglePhotosPickResult { Ok = false, Error = ex.Message };
            }

            if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(pickerUri))
                return new GooglePhotosPickResult { Ok = false, Error = "Invalid picker session." };

            try
            {
                Process.Start(new ProcessStartInfo(pickerUri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                return new GooglePhotosPickResult { Ok = false, Error = ex.Message };
            }

            bool ready = false;
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(3000);
                try
                {
                    string checkUrl = ep.photos_sessions_url.TrimEnd('/') + "/" + Uri.EscapeDataString(sessionId);
                    using var checkReq = new HttpRequestMessage(HttpMethod.Get, checkUrl);
                    checkReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using var checkRes = await Http.SendAsync(checkReq);
                    if (checkRes.IsSuccessStatusCode)
                    {
                        using JsonDocument stateDoc = JsonDocument.Parse(await checkRes.Content.ReadAsStringAsync());
                        if (stateDoc.RootElement.TryGetProperty("mediaItemsSet", out var setEl) && setEl.GetBoolean())
                        {
                            ready = true;
                            break;
                        }
                    }
                }
                catch { }
            }

            if (!ready)
                return new GooglePhotosPickResult { Ok = false, Error = "Timed out waiting for photo selection." };

            var baseUrls = new List<string>();
            try
            {
                string itemsUrl = ep.photos_media_items_url + "?sessionId=" + Uri.EscapeDataString(sessionId) + "&pageSize=50";
                using var itemsReq = new HttpRequestMessage(HttpMethod.Get, itemsUrl);
                itemsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var itemsRes = await Http.SendAsync(itemsReq);
                if (!itemsRes.IsSuccessStatusCode)
                    return new GooglePhotosPickResult { Ok = false, Error = "Failed to load selected photos." };

                using JsonDocument itemsDoc = JsonDocument.Parse(await itemsRes.Content.ReadAsStringAsync());
                if (itemsDoc.RootElement.TryGetProperty("mediaItems", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in arr.EnumerateArray())
                    {
                        string type = m.TryGetProperty("type", out var tEl) ? (tEl.GetString() ?? "") : "";
                        if (!m.TryGetProperty("mediaFile", out var mf)) continue;
                        string mime = mf.TryGetProperty("mimeType", out var mEl) ? (mEl.GetString() ?? "") : "";
                        string baseUrl = mf.TryGetProperty("baseUrl", out var bEl) ? (bEl.GetString() ?? "") : "";
                        if ((type == "PHOTO" || mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) && !string.IsNullOrWhiteSpace(baseUrl))
                            baseUrls.Add(baseUrl);
                    }
                }
            }
            catch (Exception ex)
            {
                return new GooglePhotosPickResult { Ok = false, Error = ex.Message };
            }

            if (baseUrls.Count == 0)
                return new GooglePhotosPickResult { Ok = false, Error = "No photos selected." };

            Directory.CreateDirectory(GooglePhotosCacheDir);
            foreach (string oldFile in Directory.GetFiles(GooglePhotosCacheDir))
            {
                try { File.Delete(oldFile); } catch { }
            }

            int count = 0;
            for (int i = 0; i < baseUrls.Count; i++)
            {
                try
                {
                    using var imgReq = new HttpRequestMessage(HttpMethod.Get, baseUrls[i] + "=w1600-h1600");
                    imgReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using var imgRes = await Http.SendAsync(imgReq);
                    if (imgRes.IsSuccessStatusCode)
                    {
                        byte[] bytes = await imgRes.Content.ReadAsByteArrayAsync();
                        await File.WriteAllBytesAsync(Path.Combine(GooglePhotosCacheDir, $"gphoto_{i}.jpg"), bytes);
                        count++;
                    }
                }
                catch { }
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    string delUrl = ep.photos_sessions_url.TrimEnd('/') + "/" + Uri.EscapeDataString(sessionId);
                    using var delReq = new HttpRequestMessage(HttpMethod.Delete, delUrl);
                    delReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    await Http.SendAsync(delReq);
                }
                catch { }
            });

            return new GooglePhotosPickResult { Ok = count > 0, Count = count, Error = count > 0 ? "" : "Could not download photos." };
        }
    }
}
