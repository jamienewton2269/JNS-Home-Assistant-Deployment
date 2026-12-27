namespace JnsNhsDesktop;

/// <summary>
/// Clinic registry for Mersey Care Southport & Formby patient booking.
/// Sources: https://www.merseycare.nhs.uk/bloodtestsouthportformby
/// The clinic registry is NOT a live appointment availability feed.
/// Birkdale remains a requested location without a verified NHS booking site.
/// </summary>
public sealed record ClinicRoute(string Code, string Name, string? BookingEntryUrl,
                                 string Region, bool IncludeInPreferredSearch, bool ConfirmedOnline);

public static class ClinicRouting
{
    private const string Entry = "https://www.merseycare.nhs.uk/bloodtestsouthportformby";

    public static readonly IReadOnlyList<ClinicRoute> All = new[]
    {
        new ClinicRoute("FORMBY", "Formby Clinic", Entry, "Southport and Formby", true, true),
        new ClinicRoute("AINSDALE", "Ainsdale Centre for Health and Wellbeing", Entry,
                        "Southport and Formby", true, true),
        new ClinicRoute("BIRKDALE", "Birkdale (NHS clinic not verified)", null,
                        "Unverified", true, false),
        new ClinicRoute("CHURCHTOWN", "Churchtown Clinic", Entry,
                        "Southport and Formby", false, true),
        new ClinicRoute("SOUTHPORT", "Southport Centre for Health and Wellbeing", Entry,
                        "Southport and Formby", false, true)
    };
    public static ClinicRoute Get(string code) =>
        All.SingleOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Unrecognised clinic.", nameof(code));

    public static IReadOnlyList<ClinicRoute> RequestedLocations =>
        All.Where(c => c.IncludeInPreferredSearch).ToArray();

    public static Uri VerifiedBookingEntry(string code)
    {
        var clinic = Get(code);
        if (!clinic.ConfirmedOnline || clinic.BookingEntryUrl is null)
            throw new InvalidOperationException("No verified NHS booking entry is available for this location.");
        var uri = new Uri(clinic.BookingEntryUrl);
        if (uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals("www.merseycare.nhs.uk", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Untrusted NHS booking entry.");
        return uri;
    }
}
