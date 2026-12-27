namespace JnsNhsDesktop;

/// <summary>
/// Official NHS Southport and Formby clinic list, verified against Mersey Care's
/// published blood-test booking page on 27 December 2026.
/// This registry contains page ENTRY URLs, not secret booking endpoints or live slots.
/// </summary>
public sealed record ClinicRoute(string Code, string Name, string BookingEntryUrl, string Area);

public static class ClinicRouting
{
    public const string BookingPage = "https://www.merseycare.nhs.uk/bloodtestsouthportformby";

    public static readonly IReadOnlyList<ClinicRoute> All = new[]
    {
        new ClinicRoute("FORMBY", "Formby Clinic", BookingPage, "Formby"),
        new ClinicRoute("AINSDALE", "Ainsdale Centre for Health and Wellbeing", BookingPage, "Ainsdale"),
        new ClinicRoute("CHURCHTOWN", "Churchtown Clinic", BookingPage, "Southport"),
        new ClinicRoute("SOUTHPORT", "Southport Centre for Health and Wellbeing", BookingPage, "Southport")
    };

    public static ClinicRoute Get(string code) =>
        All.SingleOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Unrecognised Southport and Formby clinic.", nameof(code));

    public static Uri VerifiedBookingEntry(string code)
    {
        var entry = new Uri(Get(code).BookingEntryUrl);
        if (entry.Scheme != Uri.UriSchemeHttps ||
            !entry.Host.Equals("www.merseycare.nhs.uk", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Untrusted NHS booking entry.");
        return entry;
    }
}
