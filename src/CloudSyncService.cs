using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DesktopMemo
{
    public class CloudLoginResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public string Token { get; set; }
        public string Email { get; set; }
        public string Nickname { get; set; }
    }

    public class CloudConfigPayload
    {
        public string AiProviderPreset { get; set; }
        public string AiBaseUrl { get; set; }
        public string AiApiKey { get; set; }
        public string AiModel { get; set; }
        public string AiCustomInstruction { get; set; }
        public bool MisEnabled { get; set; }
        public string MisUrl { get; set; }
        public bool ShowTodayCoursesInQuadrants { get; set; }
        public string SortBy { get; set; }
        public string VoiceTriggerMode { get; set; }
        public bool VoiceAutoCommit { get; set; }
        public bool ReminderSoundEnabled { get; set; }
        public string PanelTheme { get; set; }
    }

    public class CloudConfigResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public int ConfigVersion { get; set; }
        public CloudConfigPayload Config { get; set; }
    }

    public class CloudMergeResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public long SyncVersion { get; set; }
        public string UpdatedAtIso { get; set; }
        public AppData Data { get; set; }
    }

    public class ParcelExtractResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public string Reply { get; set; }
        public List<ParcelItem> Parcels { get; set; }

        public ParcelExtractResult()
        {
            Reply = "";
            Parcels = new List<ParcelItem>();
        }
    }

    public class UpdateCheckResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public bool HasUpdate { get; set; }
        public bool IsNewer { get; set; }
        public string LatestVersion { get; set; }
        public string Changelog { get; set; }
        public string FileName { get; set; }
        public string DownloadUrl { get; set; }
        public string Sha256 { get; set; }
        public long FileSize { get; set; }
        public bool IsMandatory { get; set; }
    }

    public class WeChatQrCreateResult
    {
        public bool Success { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }
        public string Ticket { get; set; }
        public string Scene { get; set; }
        public string Purpose { get; set; }
        public int ExpiresInSeconds { get; set; }
        public byte[] QrPngBytes { get; set; }
    }

    public class WeChatQrPollResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public string Status { get; set; }
        public string Purpose { get; set; }
        public string Ticket { get; set; }
        public string WxNickname { get; set; }
        public string Token { get; set; }
        public string Email { get; set; }
        public string Nickname { get; set; }
        public bool WeChatBound { get; set; }
        public string WeChatNickname { get; set; }
    }

    public class WeChatBindingInfo
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public bool Bound { get; set; }
        public string Nickname { get; set; }
        public string BoundAt { get; set; }
    }

    public static class CloudSyncService
    {
        private static readonly HttpClient SharedClient = CreateHttpClient();
        private static readonly Regex VersionRegex = new Regex(
            @"^\s*[vV]?(\d+(?:\.\d+)*)(?:[._-]?(alpha|beta|rc)[._-]?(\d*))?(?:[\s._-]+([A-Za-z0-9._-]+))?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static HttpClient CreateHttpClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;
            }
            catch { }
            return new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        }

        public static string NormalizeBaseUrl(string url)
        {
            string s = (url ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(s)) return "";
            if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                s = "https://" + s;
            }
            return s;
        }

        private static void ParseVersionParts(string raw, out int[] nums, out int preRank, out int preNum, out int extraRank, out string extraToken)
        {
            nums = new int[] { 0, 0, 0 };
            preRank = 3; // stable
            preNum = 0;
            extraRank = 0;
            extraToken = "";

            string s = (raw ?? "").Trim();
            if (string.IsNullOrEmpty(s)) return;
            Match m = VersionRegex.Match(s);
            if (!m.Success) return;

            string[] segs = m.Groups[1].Value.Split('.');
            nums = new int[Math.Max(3, segs.Length)];
            for (int i = 0; i < segs.Length; i++)
            {
                int val;
                if (int.TryParse(segs[i], out val)) nums[i] = val;
            }

            if (m.Groups[2].Success && !string.IsNullOrEmpty(m.Groups[2].Value))
            {
                string kind = m.Groups[2].Value.ToLowerInvariant();
                if (kind == "alpha") preRank = 0;
                else if (kind == "beta") preRank = 1;
                else if (kind == "rc") preRank = 2;

                int pn;
                if (m.Groups[3].Success && int.TryParse(m.Groups[3].Value, out pn))
                {
                    preNum = pn;
                }
            }

            if (m.Groups[4].Success && !string.IsNullOrEmpty(m.Groups[4].Value))
            {
                extraToken = m.Groups[4].Value.Trim().ToLowerInvariant();
                if (extraToken == "fix" || extraToken == "fixed" || extraToken == "hotfix" || extraToken == "patch")
                {
                    extraRank = 1;
                }
                else
                {
                    extraRank = 2;
                }
            }
        }

        public static string NormalizeVersion(string raw)
        {
            int[] nums;
            int preRank;
            int preNum;
            int extraRank;
            string extraToken;
            ParseVersionParts(raw, out nums, out preRank, out preNum, out extraRank, out extraToken);
            string baseVer = string.Join(".", nums);
            string pre = preRank == 0 ? "-alpha." + preNum : (preRank == 1 ? "-beta." + preNum : (preRank == 2 ? "-rc." + preNum : ""));
            return string.IsNullOrEmpty(extraToken) ? (baseVer + pre) : (baseVer + pre + "+" + extraToken);
        }

        public static int CompareVersions(string a, string b)
        {
            int[] na, nb;
            int ra, rb, pa, pb, ea, eb;
            string ta, tb;
            ParseVersionParts(a, out na, out ra, out pa, out ea, out ta);
            ParseVersionParts(b, out nb, out rb, out pb, out eb, out tb);

            int len = Math.Max(na.Length, nb.Length);
            for (int i = 0; i < len; i++)
            {
                int va = i < na.Length ? na[i] : 0;
                int vb = i < nb.Length ? nb[i] : 0;
                if (va > vb) return 1;
                if (va < vb) return -1;
            }
            if (ra > rb) return 1;
            if (ra < rb) return -1;
            if (pa > pb) return 1;
            if (pa < pb) return -1;
            if (ea > eb) return 1;
            if (ea < eb) return -1;
            return string.Compare(ta, tb, StringComparison.OrdinalIgnoreCase);
        }

        public static bool HasVersionDifference(string serverVersion, string currentVersion)
        {
            if (string.IsNullOrWhiteSpace(serverVersion) || string.IsNullOrWhiteSpace(currentVersion)) return false;
            return !string.Equals(NormalizeVersion(serverVersion), NormalizeVersion(currentVersion), StringComparison.OrdinalIgnoreCase);
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
        }

        private static string GetString(Dictionary<string, object> dict, string key, string fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            return Convert.ToString(dict[key]) ?? fallback;
        }

        private static bool GetBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            bool b;
            if (dict[key] is bool) return (bool)dict[key];
            if (bool.TryParse(Convert.ToString(dict[key]), out b)) return b;
            return fallback;
        }

        private static int GetInt(Dictionary<string, object> dict, string key, int fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            int n;
            if (int.TryParse(Convert.ToString(dict[key]), out n)) return n;
            return fallback;
        }

        private static long GetLong(Dictionary<string, object> dict, string key, long fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            long n;
            if (long.TryParse(Convert.ToString(dict[key]), out n)) return n;
            return fallback;
        }

        public static async Task<CloudLoginResult> LoginAsync(string serverUrl, string email, string password)
        {
            var res = new CloudLoginResult();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl))
            {
                res.ErrorMessage = "请先填写云端官网/服务器地址";
                return res;
            }
            try
            {
                var ser = CreateSerializer();
                string payload = ser.Serialize(new Dictionary<string, object>
                {
                    { "email", (email ?? "").Trim() },
                    { "password", password ?? "" }
                });
                using (var content = new StringContent(payload, Encoding.UTF8, "application/json"))
                using (HttpResponseMessage resp = await SharedClient.PostAsync(baseUrl + "/api/auth/login", content))
                {
                    string body = await resp.Content.ReadAsStringAsync();
                    var dict = ser.Deserialize<Dictionary<string, object>>(body);
                    if (!resp.IsSuccessStatusCode)
                    {
                        res.ErrorMessage = GetString(dict, "message", "HTTP " + (int)resp.StatusCode);
                        return res;
                    }
                    res.Success = true;
                    res.Token = GetString(dict, "token", "");
                    var userDict = dict != null && dict.ContainsKey("user") ? dict["user"] as Dictionary<string, object> : null;
                    res.Email = GetString(userDict, "email", (email ?? "").Trim());
                    res.Nickname = GetString(userDict, "nickname", res.Email);
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }

        public static async Task<CloudConfigResult> PullCloudConfigAsync(string serverUrl, string token)
        {
            var res = new CloudConfigResult();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(token))
            {
                res.ErrorMessage = "未登录或服务器地址为空";
                return res;
            }
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/api/sync/config"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using (HttpResponseMessage resp = await SharedClient.SendAsync(req))
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        var ser = CreateSerializer();
                        if (!resp.IsSuccessStatusCode)
                        {
                            var errDict = ser.Deserialize<Dictionary<string, object>>(body);
                            res.ErrorMessage = GetString(errDict, "message", "HTTP " + (int)resp.StatusCode);
                            return res;
                        }
                        var dict = ser.Deserialize<Dictionary<string, object>>(body);
                        res.Success = true;
                        res.ConfigVersion = GetInt(dict, "configVersion", 0);
                        if (dict != null && dict.ContainsKey("config") && dict["config"] != null)
                        {
                            string cfgJson = ser.Serialize(dict["config"]);
                            res.Config = ser.Deserialize<CloudConfigPayload>(cfgJson);
                        }
                        return res;
                    }
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }

        public static void ApplyCloudConfigToLocal(CloudConfigPayload remote, AppConfig local)
        {
            if (remote == null || local == null) return;
            if (!string.IsNullOrWhiteSpace(remote.AiProviderPreset)) local.AiProviderPreset = remote.AiProviderPreset;
            if (!string.IsNullOrWhiteSpace(remote.AiBaseUrl)) local.AiBaseUrl = remote.AiBaseUrl;
            if (!string.IsNullOrWhiteSpace(remote.AiApiKey) && remote.AiApiKey != "__KEEP_EXISTING__")
            {
                local.AiApiKey = remote.AiApiKey;
            }
            if (!string.IsNullOrWhiteSpace(remote.AiModel)) local.AiModel = remote.AiModel;
            if (remote.AiCustomInstruction != null) local.AiCustomInstruction = remote.AiCustomInstruction;
            local.MisEnabled = remote.MisEnabled;
            if (remote.MisUrl != null) local.MisUrl = remote.MisUrl;
            local.ShowTodayCoursesInQuadrants = remote.ShowTodayCoursesInQuadrants;
            if (!string.IsNullOrWhiteSpace(remote.SortBy)) local.SortBy = remote.SortBy;
            if (!string.IsNullOrWhiteSpace(remote.VoiceTriggerMode)) local.VoiceTriggerMode = remote.VoiceTriggerMode;
            local.VoiceAutoCommit = remote.VoiceAutoCommit;
            local.ReminderSoundEnabled = remote.ReminderSoundEnabled;
            if (!string.IsNullOrWhiteSpace(remote.PanelTheme)) local.PanelTheme = remote.PanelTheme;
        }

        public static async Task<string> PushCloudConfigAsync(string serverUrl, string token, AppConfig local)
        {
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(token) || local == null)
            {
                return "⚠ 未登录云端账号";
            }
            try
            {
                var ser = CreateSerializer();
                var payloadObj = new Dictionary<string, object>
                {
                    { "AiProviderPreset", local.AiProviderPreset ?? "deepseek_flash" },
                    { "AiBaseUrl", local.AiBaseUrl ?? "https://api.deepseek.com/v1" },
                    { "AiApiKey", string.IsNullOrEmpty(local.AiApiKey) ? "__KEEP_EXISTING__" : local.AiApiKey },
                    { "AiModel", local.AiModel ?? "deepseek-flash" },
                    { "AiCustomInstruction", local.AiCustomInstruction ?? "" },
                    { "MisEnabled", local.MisEnabled },
                    { "MisUrl", local.MisUrl ?? "" },
                    { "ShowTodayCoursesInQuadrants", local.ShowTodayCoursesInQuadrants },
                    { "SortBy", local.SortBy ?? "ai" },
                    { "VoiceTriggerMode", local.VoiceTriggerMode ?? "toggle" },
                    { "VoiceAutoCommit", local.VoiceAutoCommit },
                    { "ReminderSoundEnabled", local.ReminderSoundEnabled },
                    { "PanelTheme", local.PanelTheme ?? "claude_warm" }
                };
                using (var req = new HttpRequestMessage(HttpMethod.Put, baseUrl + "/api/sync/config"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    req.Content = new StringContent(ser.Serialize(payloadObj), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await SharedClient.SendAsync(req))
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        var dict = ser.Deserialize<Dictionary<string, object>>(body);
                        if (!resp.IsSuccessStatusCode)
                        {
                            return "⚠ 配置上传失败：" + GetString(dict, "message", "HTTP " + (int)resp.StatusCode);
                        }
                        return "✓ 云端 AI 与偏好配置已加密保存";
                    }
                }
            }
            catch (Exception ex)
            {
                return "⚠ 配置上传失败：" + ex.Message;
            }
        }

        public static async Task<CloudMergeResult> MergeDataAsync(
            string serverUrl,
            string token,
            AppData localData,
            long baseSyncVersion,
            Dictionary<string, object> deletedIds,
            Dictionary<string, object> revivedIds = null)
        {
            var res = new CloudMergeResult();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(token))
            {
                res.ErrorMessage = "未登录云端账号";
                return res;
            }
            try
            {
                var ser = CreateSerializer();
                var payload = new Dictionary<string, object>
                {
                    { "baseSyncVersion", baseSyncVersion },
                    { "data", localData ?? new AppData() },
                    { "deletedIds", deletedIds ?? new Dictionary<string, object>() }
                };
                if (revivedIds != null && revivedIds.Count > 0)
                {
                    payload["revivedIds"] = revivedIds;
                }
                using (var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/sync/merge"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    req.Content = new StringContent(ser.Serialize(payload), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await SharedClient.SendAsync(req))
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        var dict = ser.Deserialize<Dictionary<string, object>>(body);
                        if (!resp.IsSuccessStatusCode)
                        {
                            res.ErrorMessage = GetString(dict, "message", "HTTP " + (int)resp.StatusCode);
                            return res;
                        }
                        res.Success = true;
                        res.SyncVersion = GetLong(dict, "syncVersion", baseSyncVersion + 1);
                        res.UpdatedAtIso = GetString(dict, "updatedAtIso", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                        if (dict != null && dict.ContainsKey("data") && dict["data"] != null)
                        {
                            string dataJson = ser.Serialize(dict["data"]);
                            res.Data = ser.Deserialize<AppData>(dataJson);
                            if (res.Data != null && res.Data.Parcels == null)
                            {
                                res.Data.Parcels = new List<ParcelItem>();
                            }
                        }
                        return res;
                    }
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }

        public static async Task<ParcelExtractResult> ExtractParcelsViaCloudAsync(string serverUrl, string token, string text)
        {
            var res = new ParcelExtractResult();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(token))
            {
                res.ErrorMessage = "请先登录云端账号后再使用 AI 识别";
                return res;
            }
            try
            {
                var ser = CreateSerializer();
                var payload = new Dictionary<string, object>
                {
                    { "text", text ?? "" }
                };
                using (var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/ai/extract-parcels"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    req.Content = new StringContent(ser.Serialize(payload), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await SharedClient.SendAsync(req))
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        var dict = ser.Deserialize<Dictionary<string, object>>(body);
                        if (!resp.IsSuccessStatusCode)
                        {
                            res.ErrorMessage = GetString(dict, "error", GetString(dict, "message", "HTTP " + (int)resp.StatusCode));
                            return res;
                        }
                        res.Success = true;
                        res.Reply = GetString(dict, "reply", "");
                        if (dict != null && dict.ContainsKey("parcels") && dict["parcels"] is ArrayList)
                        {
                            var arr = (ArrayList)dict["parcels"];
                            for (int i = 0; i < arr.Count; i++)
                            {
                                var item = arr[i] as Dictionary<string, object>;
                                if (item == null) continue;
                                string code = GetString(item, "code", "").Trim();
                                if (string.IsNullOrEmpty(code)) continue;
                                res.Parcels.Add(new ParcelItem
                                {
                                    Code = code,
                                    Station = GetString(item, "station", "待确认驿站"),
                                    Courier = GetString(item, "courier", "快递"),
                                    Note = GetString(item, "note", "")
                                });
                            }
                        }
                        return res;
                    }
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }

        public static async Task<UpdateCheckResult> CheckForUpdateAsync(string serverUrl, string currentVersion)
        {
            var res = new UpdateCheckResult();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl))
            {
                res.ErrorMessage = "请先填写云端官网/服务器地址";
                return res;
            }
            try
            {
                string endpoint = string.Format(
                    "{0}/api/releases/latest?platform=windows_setup&currentVersion={1}",
                    baseUrl,
                    Uri.EscapeDataString(currentVersion ?? AppMeta.VersionTag));
                using (HttpResponseMessage resp = await SharedClient.GetAsync(endpoint))
                {
                    string body = await resp.Content.ReadAsStringAsync();
                    var ser = CreateSerializer();
                    var dict = ser.Deserialize<Dictionary<string, object>>(body);
                    if (!resp.IsSuccessStatusCode || dict == null)
                    {
                        res.ErrorMessage = GetString(dict, "message", "HTTP " + (int)resp.StatusCode);
                        return res;
                    }

                    var info = dict.ContainsKey("updateInfo") ? dict["updateInfo"] as Dictionary<string, object> : null;
                    string serverVer = info != null
                        ? GetString(info, "version", GetString(dict, "latestVersion", ""))
                        : GetString(dict, "latestVersion", "");
                    string changelog = info != null
                        ? GetString(info, "changelog", GetString(dict, "releaseNotes", ""))
                        : GetString(dict, "releaseNotes", "");
                    if (string.IsNullOrWhiteSpace(changelog))
                    {
                        changelog = GetString(dict, "releaseNotes", "暂无更新说明");
                    }

                    string dlUrl = info != null ? GetString(info, "downloadUrl", "") : "";
                    bool available = info != null && GetBool(info, "available", !string.IsNullOrEmpty(dlUrl));

                    res.Success = true;
                    res.LatestVersion = serverVer;
                    res.Changelog = changelog;
                    res.FileName = info != null ? GetString(info, "fileName", "DesktopMemoSetup.exe") : "DesktopMemoSetup.exe";
                    res.DownloadUrl = dlUrl;
                    res.Sha256 = info != null ? GetString(info, "sha256", "") : "";
                    res.FileSize = info != null ? GetLong(info, "fileSize", 0) : 0;
                    res.IsMandatory = info != null && GetBool(info, "isMandatory", false);
                    res.HasUpdate = available && !string.IsNullOrEmpty(dlUrl) && HasVersionDifference(serverVer, currentVersion);
                    res.IsNewer = CompareVersions(serverVer, currentVersion) > 0;
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }

        public static async Task<string> DownloadInstallerAsync(
            string downloadUrl,
            string fileName,
            string expectedSha256,
            Action<int> onPercent)
        {
            string safeName = Path.GetFileName((fileName ?? "DesktopMemoSetup.exe").Trim());
            if (string.IsNullOrEmpty(safeName)) safeName = "DesktopMemoSetup.exe";
            string tempDir = Path.Combine(Path.GetTempPath(), "DesktopMemoUpdate");
            Directory.CreateDirectory(tempDir);
            string destPath = Path.Combine(tempDir, safeName);

            using (var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            using (HttpResponseMessage resp = await dlClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength.HasValue ? resp.Content.Headers.ContentLength.Value : -1L;

                using (Stream input = await resp.Content.ReadAsStreamAsync())
                using (var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                using (var sha = SHA256.Create())
                {
                    byte[] buffer = new byte[81920];
                    long readSoFar = 0;
                    int lastPercent = -1;
                    while (true)
                    {
                        int n = await input.ReadAsync(buffer, 0, buffer.Length);
                        if (n <= 0) break;
                        sha.TransformBlock(buffer, 0, n, buffer, 0);
                        await output.WriteAsync(buffer, 0, n);
                        readSoFar += n;
                        if (total > 0 && onPercent != null)
                        {
                            int pct = (int)Math.Min(100, (readSoFar * 100L) / total);
                            if (pct != lastPercent)
                            {
                                lastPercent = pct;
                                onPercent(pct);
                            }
                        }
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    if (!string.IsNullOrWhiteSpace(expectedSha256))
                    {
                        string actualHex = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                        if (!string.Equals(actualHex, expectedSha256.Trim().ToLowerInvariant(), StringComparison.Ordinal))
                        {
                            throw new Exception("安装包 SHA-256 校验不匹配，已终止安装");
                        }
                    }
                }
            }
            return destPath;
        }

        private static byte[] DecodeDataUrlBytes(string dataUrl)
        {
            if (string.IsNullOrWhiteSpace(dataUrl)) return null;
            int comma = dataUrl.IndexOf(',');
            string b64 = comma >= 0 ? dataUrl.Substring(comma + 1) : dataUrl;
            try
            {
                return Convert.FromBase64String(b64.Trim());
            }
            catch
            {
                return null;
            }
        }

        public static async System.Threading.Tasks.Task<bool> FetchWeChatLoginEnabledAsync(string serverUrl)
        {
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl)) return false;
            try
            {
                using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(4)))
                using (HttpResponseMessage resp = await SharedClient.GetAsync(baseUrl + "/api/auth/wechat/status", cts.Token))
                {
                    if (!resp.IsSuccessStatusCode) return false;
                    string body = await resp.Content.ReadAsStringAsync();
                    var ser = CreateSerializer();
                    var dict = ser.Deserialize<Dictionary<string, object>>(body);
                    return dict != null && GetBool(dict, "enabled", false);
                }
            }
            catch
            {
                return false;
            }
        }

        public static async Task<WeChatQrCreateResult> CreateWeChatQrAsync(string serverUrl, string purpose, string authToken)
        {
            var res = new WeChatQrCreateResult();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl))
            {
                res.ErrorMessage = "未配置云端服务器地址";
                return res;
            }
            try
            {
                var ser = CreateSerializer();
                string payload = ser.Serialize(new Dictionary<string, object>
                {
                    { "purpose", purpose == "bind" ? "bind" : "login" },
                    { "clientType", "desktop" }
                });
                using (var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/auth/wechat/qr/create"))
                {
                    if (!string.IsNullOrWhiteSpace(authToken))
                    {
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken);
                    }
                    req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await SharedClient.SendAsync(req))
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        var dict = ser.Deserialize<Dictionary<string, object>>(body);
                        if (!resp.IsSuccessStatusCode)
                        {
                            res.ErrorCode = GetString(dict, "error", "");
                            res.ErrorMessage = GetString(dict, "message", "HTTP " + (int)resp.StatusCode);
                            return res;
                        }
                        res.Success = true;
                        res.Ticket = GetString(dict, "ticket", "");
                        res.Scene = GetString(dict, "scene", "");
                        res.Purpose = GetString(dict, "purpose", "login");
                        res.ExpiresInSeconds = GetInt(dict, "expiresInSeconds", 300);
                        res.QrPngBytes = DecodeDataUrlBytes(GetString(dict, "qrImageDataUrl", ""));
                        return res;
                    }
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }

        public static async Task<WeChatQrPollResult> PollWeChatQrAsync(string serverUrl, string ticket)
        {
            var res = new WeChatQrPollResult();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrWhiteSpace(ticket))
            {
                res.ErrorMessage = "缺少票据或服务器地址";
                return res;
            }
            try
            {
                var ser = CreateSerializer();
                string endpoint = baseUrl + "/api/auth/wechat/qr/poll?ticket=" + Uri.EscapeDataString(ticket.Trim());
                using (HttpResponseMessage resp = await SharedClient.GetAsync(endpoint))
                {
                    string body = await resp.Content.ReadAsStringAsync();
                    var dict = ser.Deserialize<Dictionary<string, object>>(body);
                    if (!resp.IsSuccessStatusCode || dict == null)
                    {
                        res.ErrorMessage = GetString(dict, "message", "HTTP " + (int)resp.StatusCode);
                        return res;
                    }
                    res.Success = true;
                    res.Status = GetString(dict, "status", "pending");
                    res.Purpose = GetString(dict, "purpose", "login");
                    res.Ticket = GetString(dict, "ticket", ticket);
                    res.WxNickname = GetString(dict, "wxNickname", "");
                    res.Token = GetString(dict, "token", "");
                    var userObj = dict.ContainsKey("user") ? dict["user"] as Dictionary<string, object> : null;
                    if (userObj != null)
                    {
                        res.Email = GetString(userObj, "email", "");
                        res.Nickname = GetString(userObj, "nickname", "");
                    }
                    var wxObj = dict.ContainsKey("wechatBinding") ? dict["wechatBinding"] as Dictionary<string, object> : null;
                    if (wxObj != null)
                    {
                        res.WeChatBound = GetBool(wxObj, "bound", false);
                        res.WeChatNickname = GetString(wxObj, "nickname", "");
                    }
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }

        public static async Task<WeChatQrPollResult> CompleteWeChatBindAsync(
            string serverUrl,
            string ticket,
            string mode,
            string email,
            string password,
            string nickname)
        {
            var res = new WeChatQrPollResult();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrWhiteSpace(ticket))
            {
                res.ErrorMessage = "缺少票据或服务器地址";
                return res;
            }
            try
            {
                var ser = CreateSerializer();
                var payloadObj = new Dictionary<string, object>
                {
                    { "ticket", ticket.Trim() },
                    { "mode", mode == "create" ? "create" : "existing" },
                    { "email", (email ?? "").Trim() },
                    { "password", password ?? "" },
                    { "nickname", (nickname ?? "").Trim() }
                };
                using (var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/auth/wechat/complete-bind"))
                {
                    req.Content = new StringContent(ser.Serialize(payloadObj), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await SharedClient.SendAsync(req))
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        var dict = ser.Deserialize<Dictionary<string, object>>(body);
                        if (!resp.IsSuccessStatusCode || dict == null)
                        {
                            res.ErrorMessage = GetString(dict, "message", "HTTP " + (int)resp.StatusCode);
                            return res;
                        }
                        res.Success = true;
                        res.Status = "confirmed";
                        res.Token = GetString(dict, "token", "");
                        var userObj = dict.ContainsKey("user") ? dict["user"] as Dictionary<string, object> : null;
                        if (userObj != null)
                        {
                            res.Email = GetString(userObj, "email", "");
                            res.Nickname = GetString(userObj, "nickname", "");
                        }
                        var wxObj = dict.ContainsKey("wechatBinding") ? dict["wechatBinding"] as Dictionary<string, object> : null;
                        if (wxObj != null)
                        {
                            res.WeChatBound = GetBool(wxObj, "bound", true);
                            res.WeChatNickname = GetString(wxObj, "nickname", "");
                        }
                        return res;
                    }
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }

        public static async Task<WeChatBindingInfo> FetchAccountInfoAsync(string serverUrl, string authToken)
        {
            var res = new WeChatBindingInfo();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrWhiteSpace(authToken))
            {
                res.ErrorMessage = "未登录";
                return res;
            }
            try
            {
                var ser = CreateSerializer();
                using (var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/api/auth/me"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken);
                    using (HttpResponseMessage resp = await SharedClient.SendAsync(req))
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        var dict = ser.Deserialize<Dictionary<string, object>>(body);
                        if (!resp.IsSuccessStatusCode || dict == null)
                        {
                            res.ErrorMessage = GetString(dict, "message", "HTTP " + (int)resp.StatusCode);
                            return res;
                        }
                        res.Success = true;
                        var wxObj = dict.ContainsKey("wechatBinding") ? dict["wechatBinding"] as Dictionary<string, object> : null;
                        if (wxObj != null)
                        {
                            res.Bound = GetBool(wxObj, "bound", false);
                            res.Nickname = GetString(wxObj, "nickname", "");
                            res.BoundAt = GetString(wxObj, "boundAt", "");
                        }
                        return res;
                    }
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }

        public static async Task<WeChatBindingInfo> UnbindWeChatAsync(string serverUrl, string authToken)
        {
            var res = new WeChatBindingInfo();
            string baseUrl = NormalizeBaseUrl(serverUrl);
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrWhiteSpace(authToken))
            {
                res.ErrorMessage = "未登录";
                return res;
            }
            try
            {
                var ser = CreateSerializer();
                using (var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/auth/wechat/unbind"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken);
                    req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                    using (HttpResponseMessage resp = await SharedClient.SendAsync(req))
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        var dict = ser.Deserialize<Dictionary<string, object>>(body);
                        if (!resp.IsSuccessStatusCode)
                        {
                            res.ErrorMessage = GetString(dict, "message", "HTTP " + (int)resp.StatusCode);
                            return res;
                        }
                        res.Success = true;
                        res.Bound = false;
                        return res;
                    }
                }
            }
            catch (Exception ex)
            {
                res.ErrorMessage = ex.Message;
                return res;
            }
        }
    }
}
