using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;

namespace JnsNhsDesktop;

/// <summary>
/// Read-only, bounded clinic-list discovery from the public, official NHS page.
/// This does NOT retrieve live slots, access medical records, or submit a booking.
/// </summary>
public sealed record ClinicDirectoryResult(
    string RegionCode,
    IReadOnlyList<ClinicRoute> ConfirmedClinics,
    IReadOnlyList<string> UnrecognisedSiteNames,
    DateTimeOffset FetchedAt,
    string ConfirmedWidgetHost);

public static class OfficialClinicDiscovery
{
    private const int MaxResponseBytes = 800_000;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    }) { Timeout = TimeSpan.FromSeconds(16) };

    private static string ExpectedWidget(string regionCode) => regionCode switch
    {
        ClinicRouting.DefaultRegion => "southportandformby.simplybook.cc",
        ClinicRouting.SouthSeftonRegion => "southsefton.simplybook.cc",
        _ => throw new ArgumentException("Unknown NHS booking region.")
    };

    private static string ExpectedHeading(string regionCode) => regionCode switch
    {
        ClinicRouting.DefaultRegion => "Southport and Formby blood test sites",
        ClinicRouting.SouthSeftonRegion => "Sefton blood test sites",
        _ => throw new ArgumentException("Unknown NHS booking region.")
    };

    private static Match Find(string input, string pattern) =>
        Regex.Match(input, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline, RegexTimeout);

    private static string ExtractText(string html)
    {
        var plain = Regex.Replace(html, @"<[^>]*>", " ", RegexOptions.Singleline, RegexTimeout);
        return Regex.Replace(WebUtility.HtmlDecode(plain), @"\s+", " ", RegexOptions.None, RegexTimeout).Trim();
    }

    private static string Key(string name)
    {
        name = ExtractText(name).Replace("&", " and ", StringComparison.Ordinal);
        return Regex.Replace(name.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ", RegexOptions.None, RegexTimeout).Trim();
    }

    public static ClinicDirectoryResult Parse(string html, string regionCode, DateTimeOffset fetchedAt)
    {
        var region = ClinicRouting.GetRegion(regionCode);
        if (string.IsNullOrWhiteSpace(html) || Encoding.UTF8.GetByteCount(html) > MaxResponseBytes)
            throw new InvalidDataException("Missing or excessively large NHS clinic page.");
        var widgetHost = ExpectedWidget(regionCode);
        if (!html.Contains(widgetHost, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The expected region-specific NHS booking widget was not found.");

        var heading = ExpectedHeading(regionCode);
        Match headingMatch = Match.Empty;
        foreach (Match match in Regex.Matches(html, @"<h3\b[^>]*>(.*?)</h3>",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline, RegexTimeout))
        {
            if (ExtractText(match.Groups[1].Value)
                .Equals(heading, StringComparison.OrdinalIgnoreCase))
            {
                headingMatch = match;
                break;
            }
        }
        if (!headingMatch.Success)
            throw new InvalidDataException("The official region-specific NHS clinic section is missing.");

        var start = headingMatch.Index + headingMatch.Length;
        var next = html.Substring(start, Math.Min(20_000, html.Length - start));
        var table = Find(next, @"<table\b[^>]*>(.*?)</table>");
        if (!table.Success)
            throw new InvalidDataException("The NHS clinic listing table is missing.");

        var known = ClinicRouting.ForRegion(region.Code)
            .ToDictionary(c => Key(c.Name), c => c, StringComparer.Ordinal);
        var result = new List<ClinicRoute>();
        var unknown = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match cell in Regex.Matches(table.Groups[1].Value,
                     @"<td\b[^>]*>(.*?)</td>",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline, RegexTimeout))
        {
            var label = Find(cell.Groups[1].Value, @"<p\b[^>]*>\s*<strong\b[^>]*>(.*?)</strong>");
            if (!label.Success) continue;
            var name = ExtractText(label.Groups[1].Value);
            if (name.Length is < 3 or > 120) throw new InvalidDataException("Invalid NHS clinic name.");
            var key = Key(name);
            if (!seen.Add(key)) throw new InvalidDataException("Duplicate NHS clinic listing.");
            if (known.TryGetValue(key, out var clinic))
                result.Add(clinic);
            else
                unknown.Add(name);
        }
        if (result.Count == 0 && unknown.Count == 0)
            throw new InvalidDataException("No clinic names could be extracted from the public NHS page.");
        if (unknown.Count > 0)
            throw new InvalidDataException("The NHS page lists unrecognised clinics; human verification is required.");
        return new ClinicDirectoryResult(region.Code, result, unknown, fetchedAt, widgetHost);
    }

    public static async Task<ClinicDirectoryResult> FetchAsync(string regionCode, CancellationToken cancel = default)
    {
        var region = ClinicRouting.GetRegion(regionCode);
        var uri = new Uri(region.OfficialPage);
        if (uri.Scheme != Uri.UriSchemeHttps ||
            uri.Host != "www.merseycare.nhs.uk" || uri.Query.Length != 0)
            throw new InvalidOperationException("Untrusted NHS region source.");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        request.Headers.UserAgent.ParseAdd("JNS-NHS-BloodTests/0.3 (public clinic directory only)");
        using var reply = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (reply.StatusCode != HttpStatusCode.OK ||
            reply.Content.Headers.ContentType?.MediaType != "text/html")
            throw new InvalidOperationException("The official NHS clinic page was not returned successfully.");
        if (reply.Content.Headers.ContentLength > MaxResponseBytes)
            throw new InvalidDataException("The NHS clinic page is too large.");
        await using var stream = await reply.Content.ReadAsStreamAsync(cancel);
        using var data = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancel)) > 0)
        {
            if (data.Length + read > MaxResponseBytes)
                throw new InvalidDataException("The NHS clinic page exceeded its size limit.");
            data.Write(buffer, 0, read);
        }
        return Parse(Encoding.UTF8.GetString(data.ToArray()), regionCode, DateTimeOffset.UtcNow);
    }
}
