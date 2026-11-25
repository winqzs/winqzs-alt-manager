using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Winqz.Models;

namespace Winqz.Services;

public sealed record RobloxUser(long Id, string Name, string DisplayName);

/// <summary>Type: 0 offline, 1 online (website/app), 2 in game, 3 in Studio.</summary>
public sealed record RobloxPresence(int Type, string? Location, long? PlaceId, string? JobId);

/// <summary>Thin client for the public Roblox web APIs the app needs.</summary>
public sealed partial class RobloxApi
{
    private static readonly HttpClient Http = CreateClient();
    private readonly ConcurrentDictionary<long, string> _placeNames = new();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(new HttpClientHandler { UseCookies = false, AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) WinqzAltManager/0.1");
        return http;
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string? cookie = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (cookie != null) req.Headers.Add("Cookie", ".ROBLOSECURITY=" + cookie);
        return req;
    }

    /// <summary>Returns the user the cookie belongs to, or null if the cookie is not valid.</summary>
    public async Task<RobloxUser?> GetAuthenticatedUserAsync(string cookie, CancellationToken ct = default)
    {
        using var res = await Http.SendAsync(Request(HttpMethod.Get, "https://users.roblox.com/v1/users/authenticated", cookie), ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized) return null;
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var r = doc.RootElement;
        return new RobloxUser(r.GetProperty("id").GetInt64(), r.GetProperty("name").GetString() ?? "", r.GetProperty("displayName").GetString() ?? "");
    }

    /// <summary>One-time ticket that lets the Roblox client sign in as this account.</summary>
    public async Task<string> GetAuthTicketAsync(string cookie, CancellationToken ct = default)
    {
        string? csrf = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var req = Request(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket", cookie);
            req.Headers.Referrer = new Uri("https://www.roblox.com/");
            req.Headers.Add("Origin", "https://www.roblox.com");
            if (csrf != null) req.Headers.Add("x-csrf-token", csrf);
            req.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");

            using var res = await Http.SendAsync(req, ct);
            if (res.Headers.TryGetValues("rbx-authentication-ticket", out var tickets))
                return tickets.First();
            if (res.StatusCode == HttpStatusCode.Forbidden && res.Headers.TryGetValues("x-csrf-token", out var tokens))
            {
                csrf = tokens.First();
                continue;
            }
            if (res.StatusCode == HttpStatusCode.Unauthorized)
                throw new InvalidOperationException("Login expired — add the account again.");
            throw new InvalidOperationException($"Roblox refused the sign-in ticket ({(int)res.StatusCode}).");
        }
        throw new InvalidOperationException("Roblox did not return a sign-in ticket.");
    }

    public async Task<Dictionary<long, string>> GetHeadshotsAsync(IEnumerable<long> userIds, CancellationToken ct = default)
    {
        var result = new Dictionary<long, string>();
        var ids = userIds.Distinct().ToList();
        for (var i = 0; i < ids.Count; i += 100)
        {
            var batch = string.Join(",", ids.Skip(i).Take(100));
            using var res = await Http.SendAsync(Request(HttpMethod.Get,
                $"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={batch}&size=48x48&format=Png&isCircular=false"), ct);
            if (!res.IsSuccessStatusCode) continue;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                var url = item.TryGetProperty("imageUrl", out var u) ? u.GetString() : null;
                if (!string.IsNullOrEmpty(url)) result[item.GetProperty("targetId").GetInt64()] = url;
            }
        }
        return result;
    }

    /// <summary>Game name for a place ID (cached). Falls back to "Place 123".</summary>
    public async Task<string> GetPlaceNameAsync(long placeId, CancellationToken ct = default)
    {
        if (_placeNames.TryGetValue(placeId, out var cached)) return cached;
        var name = $"Place {placeId}";
        try
        {
            using var uRes = await Http.SendAsync(Request(HttpMethod.Get, $"https://apis.roblox.com/universes/v1/places/{placeId}/universe"), ct);
            if (uRes.IsSuccessStatusCode)
            {
                using var uDoc = JsonDocument.Parse(await uRes.Content.ReadAsStringAsync(ct));
                if (uDoc.RootElement.TryGetProperty("universeId", out var uid) && uid.ValueKind == JsonValueKind.Number)
                {
                    using var gRes = await Http.SendAsync(Request(HttpMethod.Get, $"https://games.roblox.com/v1/games?universeIds={uid.GetInt64()}"), ct);
                    if (gRes.IsSuccessStatusCode)
                    {
                        using var gDoc = JsonDocument.Parse(await gRes.Content.ReadAsStringAsync(ct));
                        var data = gDoc.RootElement.GetProperty("data");
                        if (data.GetArrayLength() > 0) name = data[0].GetProperty("name").GetString() ?? name;
                    }
                }
            }
        }
        catch { /* keep fallback name */ }
        _placeNames[placeId] = name;
        return name;
    }

    /// <summary>Where this user is right now, as seen by the user themself (so the server ID is visible).</summary>
    public async Task<RobloxPresence?> GetOwnPresenceAsync(string cookie, long userId, CancellationToken ct = default)
    {
        using var req = Request(HttpMethod.Post, "https://presence.roblox.com/v1/presence/users", cookie);
        req.Content = new StringContent($"{{\"userIds\":[{userId}]}}", System.Text.Encoding.UTF8, "application/json");
        using var res = await Http.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized) return null;
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var list = doc.RootElement.GetProperty("userPresences");
        if (list.GetArrayLength() == 0) return null;
        var p = list[0];
        static long? L(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
        static string? S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new RobloxPresence((int)(L(p, "userPresenceType") ?? 0), S(p, "lastLocation"), L(p, "placeId"), S(p, "gameId"));
    }

    private readonly ConcurrentDictionary<long, RobloxUser?> _users = new();

    /// <summary>Public profile for any user ID (cached).</summary>
    public async Task<RobloxUser?> GetUserAsync(long userId, CancellationToken ct = default)
    {
        if (_users.TryGetValue(userId, out var cached)) return cached;
        RobloxUser? user = null;
        try
        {
            using var res = await Http.SendAsync(Request(HttpMethod.Get, $"https://users.roblox.com/v1/users/{userId}"), ct);
            if (res.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                var r = doc.RootElement;
                user = new RobloxUser(userId, r.GetProperty("name").GetString() ?? "", r.GetProperty("displayName").GetString() ?? "");
            }
        }
        catch { }
        _users[userId] = user;
        return user;
    }

    private readonly ConcurrentDictionary<long, string?> _placeIcons = new();

    /// <summary>Square game icon URL for a place (cached), or null.</summary>
    public async Task<string?> GetPlaceIconAsync(long placeId, CancellationToken ct = default)
    {
        if (_placeIcons.TryGetValue(placeId, out var cached)) return cached;
        string? url = null;
        try
        {
            using var res = await Http.SendAsync(Request(HttpMethod.Get,
                $"https://thumbnails.roblox.com/v1/places/gameicons?placeIds={placeId}&returnPolicy=PlaceHolder&size=50x50&format=Png&isCircular=false"), ct);
            if (res.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                var data = doc.RootElement.GetProperty("data");
                if (data.GetArrayLength() > 0 && data[0].TryGetProperty("imageUrl", out var u)) url = u.GetString();
            }
        }
        catch { /* icon is optional */ }
        _placeIcons[placeId] = url;
        return url;
    }

    /// <summary>
    /// Understands a plain place ID, a roblox.com/games/ID link, and old-style private server links
    /// (…/games/ID?privateServerLinkCode=CODE).
    /// </summary>
    public static (long PlaceId, string? LinkCode)? ParseDestination(string input)
    {
        input = input.Trim();
        if (long.TryParse(input, out var direct) && direct > 0) return (direct, null);

        var game = GamesLink().Match(input);
        if (!game.Success) return null;
        var placeId = long.Parse(game.Groups[1].Value);
        var code = LinkCode().Match(input);
        return (placeId, code.Success ? code.Groups[1].Value : null);
    }

    /// <summary>The roblox-player: URI the installed Roblox client understands.</summary>
    public static string BuildLaunchUri(string ticket, PlaceTarget target)
    {
        var tracker = Random.Shared.NextInt64(100_000_000_000, 999_999_999_999);
        var join = Guid.NewGuid();
        var launcher = target switch
        {
            { LinkCode: { } code } =>
                $"https://www.roblox.com/Game/PlaceLauncher.ashx?request=RequestPrivateGame&browserTrackerId={tracker}&placeId={target.PlaceId}&linkCode={code}&joinAttemptId={join}&joinAttemptOrigin=PlayButton",
            { JobId: { } job } =>
                $"https://www.roblox.com/Game/PlaceLauncher.ashx?request=RequestGameJob&browserTrackerId={tracker}&placeId={target.PlaceId}&gameId={job}&isPlayTogetherGame=false&joinAttemptId={join}&joinAttemptOrigin=PlayButton",
            _ =>
                $"https://www.roblox.com/Game/PlaceLauncher.ashx?request=RequestGame&browserTrackerId={tracker}&placeId={target.PlaceId}&isPlayTogetherGame=false&joinAttemptId={join}&joinAttemptOrigin=PlayButton",
        };
        var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return $"roblox-player:1+launchmode:play+gameinfo:{ticket}+launchtime:{time}+placelauncherurl:{Uri.EscapeDataString(launcher)}" +
               $"+browsertrackerid:{tracker}+robloxLocale:en_us+gameLocale:en_us+channel:+LaunchExp:InApp";
    }

    [GeneratedRegex(@"roblox\.com/games/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex GamesLink();

    [GeneratedRegex(@"privateServerLinkCode=([\w-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex LinkCode();
}
