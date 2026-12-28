using Google.Apis.Auth.OAuth2;
using Google.Apis.Util.Store;
using Newtonsoft.Json;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace JnsNhsDesktop;

/// <summary>Current-user DPAPI-protected local OAuth tokens. Never log token values.</summary>
internal sealed class ProtectedTokenStore : IDataStore
{
    private readonly string directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "JNS", "NhsBloodTests", "Tokens");

    public ProtectedTokenStore() => Directory.CreateDirectory(directory);

    private string PathFor<T>(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Invalid token key.");
        var hash = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(typeof(T).FullName + ":" + key)));
        return Path.Combine(directory, hash + ".token");
    }

    public Task StoreAsync<T>(string key, T value)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value));
        try
        {
            var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            var path = PathFor<T>(key);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, encrypted);
                File.Move(temporary, path, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            Array.Clear(encrypted);
        }
        finally { Array.Clear(bytes); }
        return Task.CompletedTask;
    }

    public Task<T> GetAsync<T>(string key)
    {
        var path = PathFor<T>(key);
        if (!File.Exists(path)) return Task.FromResult(default(T)!);
        var protectedBytes = File.ReadAllBytes(path);
        byte[]? clear = null;
        try
        {
            clear = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
            return Task.FromResult(JsonConvert.DeserializeObject<T>(Encoding.UTF8.GetString(clear))!);
        }
        finally
        {
            Array.Clear(protectedBytes);
            if (clear is not null) Array.Clear(clear);
        }
    }

    public Task DeleteAsync<T>(string key)
    {
        File.Delete(PathFor<T>(key));
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        foreach (var path in Directory.EnumerateFiles(directory, "*.token")) File.Delete(path);
        return Task.CompletedTask;
    }

    public int StoredCount => Directory.EnumerateFiles(directory, "*.token").Count();
}

internal sealed class GoogleFreeBusy
{
    private const string Scope = "https://www.googleapis.com/auth/calendar.events.freebusy";
    private const string Endpoint = "https://www.googleapis.com/calendar/v3/freeBusy";
    private readonly ProtectedTokenStore tokens = new();
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(15) };
    private readonly Dictionary<Patient, UserCredential> credentials = new();

    public int TokenFileCount => tokens.StoredCount;

    public async Task AuthorizeAsync(Patient person, string clientPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(clientPath)) throw new InvalidOperationException("Choose a valid Google OAuth desktop client JSON file.");
        using var stream = File.OpenRead(clientPath);
        var client = GoogleClientSecrets.FromStream(stream).Secrets;
        var result = await GoogleWebAuthorizationBroker.AuthorizeAsync(
            client, new[] { Scope }, person.ToString().ToLowerInvariant(), cancellationToken, tokens);
        if (result is null || string.IsNullOrWhiteSpace(result.Token?.RefreshToken))
            throw new InvalidOperationException("Google did not grant persistent free/busy authorisation.");
        credentials[person] = result;
    }

    public bool Authorized(Patient person) => credentials.ContainsKey(person);

    public async Task<IReadOnlyList<TimeWindow>> ReadAsync(
        Patient person, string csvCalendarIds, TimeWindow range, CancellationToken cancellationToken)
    {
        if (!credentials.TryGetValue(person, out var credential))
            throw new InvalidOperationException($"Google authorisation missing for {person}.");

        var ids = csvCalendarIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Length is > 0 and <= 250 && !x.Any(char.IsControl)).Distinct().ToArray();
        if (ids.Length is < 1 or > 20)
            throw new InvalidOperationException("Specify 1 to 20 unique authorised calendar IDs.");

        var token = await credential.GetAccessTokenForRequestAsync(cancellationToken: cancellationToken);
        if (string.IsNullOrEmpty(token)) throw new InvalidOperationException("Google access token unavailable.");
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            timeMin = range.Start.ToUniversalTime().ToString("o"),
            timeMax = range.End.ToUniversalTime().ToString("o"),
            timeZone = "Europe/London",
            items = ids.Select(id => new { id }).ToArray()
        });
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(
            "Google Calendar FreeBusy returned an unsuccessful status. Recheck authorisation and sharing.");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
        if (!document.RootElement.TryGetProperty("calendars", out var calendars) ||
            calendars.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Google FreeBusy response had no calendars.");

        var busy = new List<TimeWindow>();
        foreach (var id in ids)
        {
            if (!calendars.TryGetProperty(id, out var calendar) || calendar.ValueKind != JsonValueKind.Object ||
                (calendar.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array &&
                 errors.GetArrayLength() > 0) ||
                !calendar.TryGetProperty("busy", out var events) || events.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("A Google calendar is inaccessible or returned partial results.");
            foreach (var entry in events.EnumerateArray())
            {
                if (!entry.TryGetProperty("start", out var s) || !entry.TryGetProperty("end", out var e) ||
                    !DateTimeOffset.TryParse(s.GetString(), out var start) ||
                    !DateTimeOffset.TryParse(e.GetString(), out var end))
                    throw new InvalidOperationException("Malformed Google busy interval.");
                busy.Add(new TimeWindow(start, end));
            }
        }
        return busy;
    }

    public Task ForgetAuthorizationsAsync()
    {
        credentials.Clear();
        return tokens.ClearAsync();
    }
}
