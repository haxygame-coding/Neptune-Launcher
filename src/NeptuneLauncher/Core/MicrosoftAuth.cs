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
    private const string TokenUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
    private const string DeviceCodeUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";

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

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scope"] = Scope
        });

        using var response = await Downloader.Http.PostAsync(DeviceCodeUrl, content, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        if (!root.TryGetProperty("device_code", out var deviceCode))
        {
            var message = root.TryGetProperty("error_description", out var description) ? description.GetString() : body;
            if (message?.Contains("AADSTS700016", StringComparison.Ordinal) == true)
            {
                message = "Microsoft does not know this client ID. Check that the Azure app exists and allows public client flows.";
            }

            throw new InvalidOperationException(message ?? "Could not start the Microsoft login.");
        }

        return new DeviceCodeInfo
        {
            DeviceCode = deviceCode.GetString() ?? "",
            UserCode = root.GetProperty("user_code").GetString() ?? "",
            VerificationUri = root.GetProperty("verification_uri").GetString() ?? "",
            ExpiresIn = root.GetProperty("expires_in").GetInt32(),
            Interval = root.TryGetProperty("interval", out var interval) ? interval.GetInt32() : 5,
            Message = root.TryGetProperty("message", out var text) ? text.GetString() ?? "" : ""
        };
    }

    public static async Task<Account> WaitForAccountAsync(
        string clientId,
        DeviceCodeInfo device,
        Func<bool> cancelled,
        CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(device.ExpiresIn, 60));
        var wait = TimeSpan.FromSeconds(Math.Max(device.Interval, 5));

        while (DateTime.UtcNow < deadline)
        {
            if (cancelled()) throw new InvalidOperationException("Login cancelled.");
            await Task.Delay(wait, ct);
            if (cancelled()) throw new InvalidOperationException("Login cancelled.");

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["client_id"] = clientId,
                ["device_code"] = device.DeviceCode
            });

            using var response = await Downloader.Http.PostAsync(TokenUrl, content, ct);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = document.RootElement;

            if (root.TryGetProperty("access_token", out var accessToken))
            {
                var refresh = root.TryGetProperty("refresh_token", out var refreshToken) ? refreshToken.GetString() : null;
                var expiresIn = root.TryGetProperty("expires_in", out var seconds) ? seconds.GetInt32() : 3600;
                return await BuildAccountAsync(accessToken.GetString() ?? "", refresh ?? "", expiresIn, ct);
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
                    throw new InvalidOperationException("The login code expired. Try again.");
                case "authorization_declined":
                    throw new InvalidOperationException("The login was declined.");
                default:
                    var description = root.TryGetProperty("error_description", out var text) ? text.GetString() : error;
                    throw new InvalidOperationException(description ?? "Microsoft login failed.");
            }
        }

        throw new InvalidOperationException("The login timed out. Try again.");
    }

    public static async Task<Account> RefreshAsync(string clientId, Account account, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(account.RefreshToken))
        {
            throw new InvalidOperationException("This Microsoft account must sign in again.");
        }

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = clientId,
            ["refresh_token"] = account.RefreshToken,
            ["scope"] = Scope
        });

        using var response = await Downloader.Http.PostAsync(TokenUrl, content, ct);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = document.RootElement;

        if (!root.TryGetProperty("access_token", out var accessToken))
        {
            throw new InvalidOperationException("The Microsoft session expired. Sign in again.");
        }

        var refresh = root.TryGetProperty("refresh_token", out var refreshToken)
            ? refreshToken.GetString() ?? account.RefreshToken
            : account.RefreshToken;
        var expiresIn = root.TryGetProperty("expires_in", out var seconds) ? seconds.GetInt32() : 3600;

        var refreshed = await BuildAccountAsync(accessToken.GetString() ?? "", refresh ?? "", expiresIn, ct);
        refreshed.Id = account.Id;
        return refreshed;
    }

    private static async Task<Account> BuildAccountAsync(string msToken, string refreshToken, int expiresIn, CancellationToken ct)
    {
        var xbox = await XboxLiveAsync(msToken, ct);
        var xsts = await XstsAsync(xbox.Token, ct);
        var minecraft = await MinecraftTokenAsync(xsts.Token, xsts.UserHash, ct);
        var profile = await ProfileAsync(minecraft, ct);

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

        var result = await PostJsonAsync("https://user.auth.xboxlive.com/user/authenticate", payload, ct);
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

        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await Downloader.Http.PostAsync("https://xsts.auth.xboxlive.com/xsts/authorize", content, ct);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (body.Contains("2148916233", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("This Microsoft account has no Xbox profile. Create one at xbox.com first.");
            }

            if (body.Contains("2148916238", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("This is a child account and needs family approval.");
            }

            throw new InvalidOperationException($"Xbox security token failed ({(int)response.StatusCode}).");
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = document.RootElement;
        return (root.GetProperty("Token").GetString() ?? "", ReadUserHash(root));
    }

    private static async Task<string> MinecraftTokenAsync(string xstsToken, string userHash, CancellationToken ct)
    {
        var payload = new { identityToken = $"XBL3.0 x={userHash};{xstsToken}" };
        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await Downloader.Http.PostAsync("https://api.minecraftservices.com/authentication/login_with_xbox", content, ct);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == HttpStatusCode.Forbidden &&
                body.Contains("Invalid app registration", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Mojang has not approved this launcher's client ID yet (HTTP 403). The app must be allow-listed at aka.ms/mce-reviewappid.");
            }

            throw new InvalidOperationException($"Minecraft authentication failed ({(int)response.StatusCode}). Does this account own the game?");
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return document.RootElement.GetProperty("access_token").GetString() ?? "";
    }

    private static async Task<(string Id, string Name)> ProfileAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await Downloader.Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Could not read the Minecraft profile ({(int)response.StatusCode}).");
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = document.RootElement;
        return (root.GetProperty("id").GetString() ?? "", root.GetProperty("name").GetString() ?? "");
    }

    private static async Task<JsonElement> PostJsonAsync(string url, object payload, CancellationToken ct)
    {
        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await Downloader.Http.PostAsync(url, content, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Xbox Live refused the request ({(int)response.StatusCode}).");
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return document.RootElement.Clone();
    }

    private static string ReadUserHash(JsonElement root) =>
        root.GetProperty("DisplayClaims").GetProperty("xui")[0].GetProperty("uhs").GetString() ?? "";

    private static string FormatUuid(string raw)
    {
        var hex = raw.Replace("-", "");
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }
}
