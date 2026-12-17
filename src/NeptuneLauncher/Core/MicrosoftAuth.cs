using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Neptune;

/// <summary>Microsoft device code flow: the user enters a short code on a web page, no password touches the app.</summary>
public static class MicrosoftAuth
{
    /// <summary>
    /// Client ID of this launcher's own Azure app. A client ID is public, not a secret: it only names the app
    /// on the Microsoft consent page. Paste the ID of the registered app here so players never set one.
    /// Empty until that app exists; Settings can still override it, which keeps forks working.
    /// </summary>
    public const string DefaultClientId = "60c9588d-3a8a-463a-a0f6-78cf8a037b79";

    private const string Scope = "XboxLive.signin offline_access";
    private const string Tenant = "consumers";
    private const string TokenUrl = $"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/token";
    private const string DeviceCodeUrl = $"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/devicecode";
    private const string DeviceLoginUrl = "https://microsoft.com/devicelogin";
    private const string XboxLiveUrl = "https://user.auth.xboxlive.com/user/authenticate";
    private const string XstsUrl = "https://xsts.auth.xboxlive.com/xsts/authorize";
    private const string MinecraftLoginUrl = "https://api.minecraftservices.com/authentication/login_with_xbox";
    private const string MinecraftProfileUrl = "https://api.minecraftservices.com/minecraft/profile";

    /// <summary>Auth POSTs never follow redirects automatically: a 301/302/303 can turn a POST into a GET.</summary>
    private static readonly HttpClient OAuthHttp = CreateOAuthClient();

    public static event Action<string, bool>? LogLine;

    private static HttpClient CreateOAuthClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NeptuneLauncher/0.1");
        return client;
    }

    private static void Log(string message, bool error = false) => LogLine?.Invoke(message, error);

    /// <summary>The built-in client ID, unless Settings overrides it for a fork or a test app.</summary>
    public static string ClientIdOf(Settings settings)
    {
        var configured = settings.MicrosoftClientId.Trim();
        return configured.Length > 0 ? configured : DefaultClientId;
    }

    public static async Task<DeviceCodeInfo> RequestDeviceCodeAsync(string clientId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidOperationException(
                "This build has no Microsoft client ID. Put one in Settings; the README explains the Azure app and the Mojang approval.");
        }

        Log($"Microsoft OAuth: POST {Endpoint(DeviceCodeUrl)} (application/x-www-form-urlencoded) to request a device code.");

        var result = await PostFormAsync(DeviceCodeUrl, new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scope"] = Scope
        }, ct).ConfigureAwait(false);

        if (IsRedirect(result.Status))
        {
            throw RedirectWouldBecomeGet(result, "device code");
        }

        using var document = TryParse(result.Body);
        if (document is null)
        {
            Log($"Microsoft OAuth: device code endpoint returned HTTP {result.Status} with an unreadable body.", true);
            throw new InvalidOperationException($"Microsoft sign-in returned HTTP {result.Status}. Try again.");
        }

        var root = document.RootElement;
        if (!root.TryGetProperty("device_code", out var deviceCode))
        {
            throw OAuthFailure("device code", result, root);
        }

        var verificationUri = root.TryGetProperty("verification_uri", out var uriElement) ? uriElement.GetString() : null;
        var info = new DeviceCodeInfo
        {
            DeviceCode = deviceCode.GetString() ?? "",
            UserCode = root.TryGetProperty("user_code", out var code) ? code.GetString() ?? "" : "",
            VerificationUri = SafeVerificationUri(verificationUri),
            ExpiresIn = root.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 900,
            Interval = root.TryGetProperty("interval", out var interval) ? interval.GetInt32() : 5,
            Message = root.TryGetProperty("message", out var text) ? text.GetString() ?? "" : ""
        };

        Log($"Microsoft OAuth: device code received. Open {info.VerificationUri} and enter the code shown in the launcher.");
        return info;
    }

    public static async Task<Account> WaitForAccountAsync(
        string clientId,
        DeviceCodeInfo device,
        Func<bool> cancelled,
        CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(device.ExpiresIn, 60));
        var wait = TimeSpan.FromSeconds(Math.Max(device.Interval, 5));

        Log($"Microsoft OAuth: polling {Endpoint(TokenUrl)} with POST every {wait.TotalSeconds:0} s.");

        while (DateTime.UtcNow < deadline)
        {
            if (cancelled()) throw new InvalidOperationException("Login cancelled.");
            await Task.Delay(wait, ct).ConfigureAwait(false);
            if (cancelled()) throw new InvalidOperationException("Login cancelled.");

            var result = await PostFormAsync(TokenUrl, new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["client_id"] = clientId,
                ["device_code"] = device.DeviceCode
            }, ct).ConfigureAwait(false);

            if (IsRedirect(result.Status))
            {
                throw RedirectWouldBecomeGet(result, "token");
            }

            using var document = TryParse(result.Body);
            if (document is null)
            {
                Log($"Microsoft OAuth: token endpoint returned HTTP {result.Status} with an unreadable body.", true);
                throw new InvalidOperationException($"Microsoft sign-in returned HTTP {result.Status}. Try again.");
            }

            var root = document.RootElement;
            if (root.TryGetProperty("access_token", out var accessToken))
            {
                var refresh = root.TryGetProperty("refresh_token", out var refreshToken) ? refreshToken.GetString() : null;
                var expiresIn = root.TryGetProperty("expires_in", out var seconds) ? seconds.GetInt32() : 3600;
                Log("Microsoft OAuth: token received. Signing in to Xbox Live.");
                return await BuildAccountAsync(accessToken.GetString() ?? "", refresh ?? "", expiresIn, ct).ConfigureAwait(false);
            }

            var error = root.TryGetProperty("error", out var value) ? value.GetString() : null;
            switch (error)
            {
                case "authorization_pending":
                    continue;
                case "slow_down":
                    wait += TimeSpan.FromSeconds(5);
                    continue;
                case "expired_token":
                    Log("Microsoft OAuth: the device code expired.", true);
                    throw new InvalidOperationException("The login code expired. Try again.");
                case "authorization_declined":
                    Log("Microsoft OAuth: the user declined the sign-in.", true);
                    throw new InvalidOperationException("The login was declined.");
                case "bad_verification_code":
                    Log("Microsoft OAuth: the device code was not recognized.", true);
                    throw new InvalidOperationException("The login code was not recognized. Click Sign in with Microsoft again.");
                default:
                    throw OAuthFailure("token", result, root);
            }
        }

        Log("Microsoft OAuth: the sign-in timed out.", true);
        throw new InvalidOperationException("The login timed out. Try again.");
    }

    public static async Task<Account> RefreshAsync(string clientId, Account account, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(account.RefreshToken))
        {
            throw new InvalidOperationException("This Microsoft account must sign in again.");
        }

        Log($"Microsoft OAuth: POST {Endpoint(TokenUrl)} to refresh the session.");

        var result = await PostFormAsync(TokenUrl, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = clientId,
            ["refresh_token"] = account.RefreshToken,
            ["scope"] = Scope
        }, ct).ConfigureAwait(false);

        if (IsRedirect(result.Status))
        {
            throw RedirectWouldBecomeGet(result, "token refresh");
        }

        using var document = TryParse(result.Body);
        if (document is null)
        {
            Log($"Microsoft OAuth: token refresh returned HTTP {result.Status} with an unreadable body.", true);
            throw new InvalidOperationException($"Microsoft sign-in returned HTTP {result.Status}. Sign in again.");
        }

        var root = document.RootElement;
        if (!root.TryGetProperty("access_token", out var accessToken))
        {
            var error = root.TryGetProperty("error", out var value) ? value.GetString() : null;
            if (error is "invalid_grant" or "interaction_required" or "consent_required" or "login_required")
            {
                Log($"Microsoft OAuth: refresh refused ({error}).", true);
                throw new InvalidOperationException("The Microsoft session expired. Sign in again.");
            }

            throw OAuthFailure("token refresh", result, root);
        }

        var refresh = root.TryGetProperty("refresh_token", out var refreshToken)
            ? refreshToken.GetString() ?? account.RefreshToken
            : account.RefreshToken;
        var expiresIn = root.TryGetProperty("expires_in", out var seconds) ? seconds.GetInt32() : 3600;
        Log("Microsoft OAuth: session refreshed. Signing in to Xbox Live.");

        var refreshed = await BuildAccountAsync(accessToken.GetString() ?? "", refresh ?? "", expiresIn, ct).ConfigureAwait(false);
        refreshed.Id = account.Id;
        return refreshed;
    }

    private static async Task<Account> BuildAccountAsync(string msToken, string refreshToken, int expiresIn, CancellationToken ct)
    {
        var xbox = await XboxLiveAsync(msToken, ct).ConfigureAwait(false);
        Log("Xbox Live: token received. Requesting XSTS authorization.");

        var xsts = await XstsAsync(xbox.Token, ct).ConfigureAwait(false);
        Log("XSTS: authorization received. Requesting a Minecraft access token.");

        var minecraft = await MinecraftTokenAsync(xsts.Token, xsts.UserHash, ct).ConfigureAwait(false);
        Log("Minecraft services: access token received. Loading the Minecraft profile.");

        var profile = await ProfileAsync(minecraft, ct).ConfigureAwait(false);
        Log($"Minecraft profile: signed in as {profile.Name}.");

        return new Account
        {
            Type = AccountType.Microsoft,
            Name = profile.Name,
            Uuid = FormatUuid(profile.Id),
            AccessToken = minecraft,
            RefreshToken = refreshToken,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn).ToUnixTimeMilliseconds(),
            Xuid = xsts.UserHash
        };
    }

    private static async Task<(string Token, string UserHash)> XboxLiveAsync(string msToken, CancellationToken ct)
    {
        var payload = new
        {
            Properties = new
            {
                AuthMethod = "RPS",
                SiteName = "user.auth.xboxlive.com",
                RpsTicket = $"d={msToken}"
            },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT"
        };

        Log("Xbox Live: POST user.auth.xboxlive.com/user/authenticate (application/json).");
        var response = await PostJsonAsync(XboxLiveUrl, payload, ct).ConfigureAwait(false);
        if (response.Status is < 200 or >= 300)
        {
            var xerr = ReadXErr(response.Body);
            Log($"Xbox Live: authentication failed with HTTP {response.Status}" + (xerr.Length > 0 ? $", XErr {xerr}" : "") + ".", true);
            throw new InvalidOperationException("Xbox Live sign-in failed (HTTP " + response.Status + "). Try again in a moment.");
        }

        using var document = JsonDocument.Parse(response.Body);
        var result = document.RootElement;
        return (result.GetProperty("Token").GetString() ?? "", ReadUserHash(result));
    }

    private static async Task<(string Token, string UserHash)> XstsAsync(string xblToken, CancellationToken ct)
    {
        var payload = new
        {
            Properties = new { SandboxId = "RETAIL", UserTokens = new[] { xblToken } },
            RelyingParty = "rp://api.minecraftservices.com/",
            TokenType = "JWT"
        };

        Log("XSTS: POST xsts.auth.xboxlive.com/xsts/authorize (application/json).");
        var response = await PostJsonAsync(XstsUrl, payload, ct).ConfigureAwait(false);
        if (response.Status is < 200 or >= 300)
        {
            var xerr = ReadXErr(response.Body);
            Log($"XSTS: authorization failed with HTTP {response.Status}" + (xerr.Length > 0 ? $", XErr {xerr}" : "") + ".", true);
            throw new InvalidOperationException(XstsMessage(xerr, response.Status));
        }

        using var document = JsonDocument.Parse(response.Body);
        var root = document.RootElement;
        return (root.GetProperty("Token").GetString() ?? "", ReadUserHash(root));
    }

    private static string XstsMessage(string xerr, int status) => xerr switch
    {
        "2148916233" => "This Microsoft account has no Xbox profile. Create one at xbox.com, then try again.",
        "2148916238" => "This is a child account. A Microsoft family organizer must approve it before it can play online (Xbox family settings).",
        "2148916235" => "Xbox Live is not available in this account's country or region. Xbox Live is not supported there.",
        "2148916236" or "2148916237" => "This account must pass adult verification (age check) before online play. Complete it at account.xbox.com, then try again.",
        "2148916227" => "Xbox Live has suspended this account. Check enforcement.xbox.com for details.",
        _ => xerr.Length > 0
            ? $"Xbox security token (XSTS) was refused (HTTP {status}, code {xerr}). This account may be restricted or its country may not be supported."
            : $"Xbox security token (XSTS) was refused (HTTP {status}). This account may be restricted or its country may not be supported."
    };

    private static async Task<string> MinecraftTokenAsync(string xstsToken, string userHash, CancellationToken ct)
    {
        var payload = new { identityToken = $"XBL3.0 x={userHash};{xstsToken}" };
        Log("Minecraft services: POST api.minecraftservices.com/authentication/login_with_xbox (application/json).");
        var response = await PostJsonAsync(MinecraftLoginUrl, payload, ct).ConfigureAwait(false);

        if (response.Status is < 200 or >= 300)
        {
            Log($"Minecraft services: login failed with HTTP {response.Status}.", true);
            if (response.Status == (int)HttpStatusCode.Forbidden &&
                response.Body.Contains("Invalid app registration", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Mojang has not approved this launcher's client ID yet (HTTP 403). The app must be allow-listed at aka.ms/mce-reviewappid.");
            }

            if (response.Status is 401 or 403)
            {
                throw new InvalidOperationException(
                    "Minecraft refused the login (HTTP " + response.Status + "). Make sure this Microsoft account owns Minecraft: Java Edition.");
            }

            throw new InvalidOperationException($"Minecraft authentication failed (HTTP {response.Status}). Try again in a moment.");
        }

        using var document = JsonDocument.Parse(response.Body);
        if (!document.RootElement.TryGetProperty("access_token", out var token))
        {
            Log("Minecraft services: login response has no access token.", true);
            throw new InvalidOperationException("Minecraft authentication returned no token. Try again.");
        }

        return token.GetString() ?? "";
    }

    private static async Task<(string Id, string Name)> ProfileAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, MinecraftProfileUrl);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

        Log("Minecraft services: GET api.minecraftservices.com/minecraft/profile.");
        using var response = await OAuthHttp.SendAsync(request, ct).ConfigureAwait(false);
        var status = (int)response.StatusCode;
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (status is 301 or 302 or 303 or 307 or 308)
        {
            Log($"Minecraft profile: unexpected HTTP {status} redirect.", true);
            throw new InvalidOperationException("Minecraft profile request was redirected. Check your network or proxy, then try again.");
        }

        if (status == (int)HttpStatusCode.NotFound)
        {
            Log("Minecraft profile: HTTP 404, the account has no Minecraft profile.", true);
            throw new InvalidOperationException("This Microsoft account does not own Minecraft: Java Edition (no Minecraft profile).");
        }

        if (status is 401 or 403)
        {
            Log($"Minecraft profile: HTTP {status}, the session was refused.", true);
            throw new InvalidOperationException("Minecraft refused the profile request. Sign in with Microsoft again.");
        }

        if (status is < 200 or >= 300)
        {
            Log($"Minecraft profile: HTTP {status}.", true);
            throw new InvalidOperationException($"Could not read the Minecraft profile (HTTP {status}). Try again.");
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var id = root.TryGetProperty("id", out var idElement) ? idElement.GetString() ?? "" : "";
        var name = root.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? "" : "";
        if (id.Length == 0 || name.Length == 0)
        {
            Log("Minecraft profile: response has no id or name.", true);
            throw new InvalidOperationException("This Microsoft account does not own Minecraft: Java Edition (no Minecraft profile).");
        }

        return (id, name);
    }

    private static async Task<(int Status, string Body)> PostJsonAsync(string url, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload);
        var uri = new Uri(url);

        for (var hop = 0; hop <= 4; hop++)
        {
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
            using var response = await OAuthHttp.SendAsync(request, ct).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var location = response.Headers.Location;

            if (status is 307 or 308 && location is not null)
            {
                uri = new Uri(uri, location);
                Log($"Auth API: POST {Endpoint(uri)} answered HTTP {status}; repeating the POST on the new address.");
                continue;
            }

            if (status is 301 or 302 or 303)
            {
                Log($"Auth API: POST {Endpoint(uri)} answered HTTP {status}" +
                    (location is not null ? $" to {Endpoint(new Uri(uri, location))}" : "") +
                    ". Redirect not followed because it would turn POST into GET.", true);
                throw new InvalidOperationException(
                    $"The sign-in service redirected the request (HTTP {status}) in a way that would turn POST into GET. Check your proxy or firewall, then try again.");
            }

            if (hop > 0) Log($"Auth API: POST {Endpoint(uri)} completed with HTTP {status}.");
            return (status, body);
        }

        throw new InvalidOperationException("The sign-in service redirected too many times.");
    }

    private static async Task<OAuthResult> PostFormAsync(string url, Dictionary<string, string> fields, CancellationToken ct)
    {
        var uri = new Uri(url);
        for (var hop = 0; hop <= 4; hop++)
        {
            using var content = new FormUrlEncodedContent(fields);
            using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
            using var response = await OAuthHttp.SendAsync(request, ct).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var location = response.Headers.Location;

            if (status is 307 or 308 && location is not null)
            {
                var next = new Uri(uri, location);
                Log($"Microsoft OAuth: POST {Endpoint(uri)} answered HTTP {status}; repeating the POST (same form body) on {Endpoint(next)}.");
                uri = next;
                continue;
            }

            if (status is 301 or 302 or 303)
            {
                var target = location is not null ? Endpoint(new Uri(uri, location)) : "";
                Log($"Microsoft OAuth: POST {Endpoint(uri)} answered HTTP {status}" + (target.Length > 0 ? $" to {target}" : "") +
                    ". Redirect not followed because it would turn POST into GET.", true);
                return new OAuthResult(status, body, target, uri.AbsoluteUri);
            }

            return new OAuthResult(status, body, "", uri.AbsoluteUri);
        }

        throw new InvalidOperationException("Microsoft sign-in redirected too many times.");
    }

    private static bool IsRedirect(int status) => status is 301 or 302 or 303 or 307 or 308;

    private static InvalidOperationException RedirectWouldBecomeGet(OAuthResult result, string stage)
    {
        if (result.Status is 307 or 308)
        {
            return new InvalidOperationException("Microsoft sign-in kept redirecting (too many hops). Check your network, then try again.");
        }

        Log($"Microsoft OAuth: {stage} POST received HTTP {result.Status}" + (result.Location.Length > 0 ? $" to {result.Location}" : "") +
            ". The request was stopped so that POST is not turned into GET (AADSTS900561).", true);
        return new InvalidOperationException(
            "Microsoft redirected the sign-in request (HTTP " + result.Status + ") in a way that would turn POST into GET. " +
            "Check your proxy, VPN or firewall, then try again. If it repeats, open " + DeviceLoginUrl + " manually.");
    }

    private static InvalidOperationException OAuthFailure(string stage, OAuthResult result, JsonElement root)
    {
        var error = root.TryGetProperty("error", out var errorElement) ? errorElement.GetString() ?? "" : "";
        var description = root.TryGetProperty("error_description", out var descriptionElement) ? descriptionElement.GetString() ?? "" : "";
        var codes = "";
        if (root.TryGetProperty("error_codes", out var codesElement) && codesElement.ValueKind == JsonValueKind.Array)
        {
            codes = string.Join(",", codesElement.EnumerateArray().Select(code => code.ToString()));
        }

        Log($"Microsoft OAuth: {stage} failed (HTTP {result.Status}, error={error}, codes={codes}): {description}", true);

        if (description.Contains("AADSTS900561", StringComparison.Ordinal) || codes.Contains("900561", StringComparison.Ordinal))
        {
            return new InvalidOperationException(
                "Microsoft received a GET on an endpoint that only accepts POST (AADSTS900561). " +
                "Close the old sign-in tab and click Sign in with Microsoft again; do not open the token or device-code URL in a browser.");
        }

        if (description.Contains("AADSTS700016", StringComparison.Ordinal) || codes.Contains("700016", StringComparison.Ordinal))
        {
            return new InvalidOperationException("Microsoft does not know this client ID. Check that the Azure app exists and allows public client flows.");
        }

        if (description.Contains("AADSTS65001", StringComparison.Ordinal) || codes.Contains("65001", StringComparison.Ordinal))
        {
            return new InvalidOperationException("The Microsoft sign-in was not consented. Click Sign in with Microsoft and accept the permissions.");
        }

        var firstLine = description.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
        if (firstLine.Length > 0) return new InvalidOperationException(firstLine);

        return new InvalidOperationException(error.Length > 0
            ? $"Microsoft sign-in failed ({error})."
            : $"Microsoft sign-in failed (HTTP {result.Status}). Try again.");
    }

    /// <summary>Only an https Microsoft page is opened; the token and device-code endpoints are rejected.</summary>
    public static string SafeVerificationUri(string? uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.Scheme == Uri.UriSchemeHttps)
        {
            var host = parsed.Host.ToLowerInvariant();
            var allowed = host == "microsoft.com" || host.EndsWith(".microsoft.com", StringComparison.Ordinal) ||
                          host == "microsoftonline.com" || host.EndsWith(".microsoftonline.com", StringComparison.Ordinal) ||
                          host == "live.com" || host.EndsWith(".live.com", StringComparison.Ordinal);
            var path = parsed.AbsolutePath;
            var postOnly = path.EndsWith("/token", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith("/devicecode", StringComparison.OrdinalIgnoreCase);
            if (allowed && !postOnly) return parsed.ToString();
        }

        return DeviceLoginUrl;
    }

    private static JsonDocument? TryParse(string body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Endpoint(string url) => Endpoint(new Uri(url));

    private static string Endpoint(Uri uri) => $"{uri.Host}{uri.AbsolutePath}";

    private static string ReadXErr(string body)
    {
        using var document = TryParse(body);
        if (document is null) return "";
        return document.RootElement.TryGetProperty("XErr", out var xerr) && xerr.TryGetInt64(out var code)
            ? code.ToString()
            : "";
    }

    private static string ReadUserHash(JsonElement root) =>
        root.GetProperty("DisplayClaims").GetProperty("xui")[0].GetProperty("uhs").GetString() ?? "";

    private static string FormatUuid(string raw)
    {
        var hex = raw.Replace("-", "");
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    private sealed record OAuthResult(int Status, string Body, string Location, string FinalUrl);
}
