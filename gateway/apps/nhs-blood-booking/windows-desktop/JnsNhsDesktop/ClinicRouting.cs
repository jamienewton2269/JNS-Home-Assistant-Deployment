namespace JnsNhsDesktop;

/// <summary>
/// Verified Mersey Care NHS entry pages; never guess deep booking links or providers.
/// Birkdale remains a desired location but is not a listed bookable NHS phlebotomy clinic.
/// Checked from official pages on 2026-12-27.
/// </summary>
public sealed record ClinicRoute(string Code, string Name, string? BookingEntryUrl,
                                 string Region, bool IncludeInNorthSeftonSearch, bool ConfirmedOnline);

public static class ClinicRouting
{
    public static readonly IReadOnlyList<ClinicRoute> All = new[]
    {
        new ClinicRoute("MAGHULL", "Maghull Health Centre", 
            "https://www.merseycare.nhs.uk/bloodtestsouthsefton", "South Sefton", true, true),
        new ClinicRoute("AINSDALE", "Ainsdale Centre for Health and Wellbeing",
            "https://www.merseycare.nhs.uk/bloodtestsouthportformby", "Southport and Formby", true, true),
        new ClinicRoute("BIRKDALE", "Birkdale (booking route not verified)",
            null, "Unknown", true, false),
        new ClinicRoute("CHURCHTOWN", "Churchtown Clinic",
            "https://www.merseycare.nhs.uk/bloodtestsouthportformby", "Southport and Formby", false, true),
        new ClinicRoute("FORMBY", "Formby Clinic",
            "https://www.merseycare.nhs.uk/bloodtestsouthportformby", "Southport and Formby", false, true),
        new ClinicRoute("SOUTHPORT", "Southport Centre for Health and Wellbeing",
            "https://www.merseycare.nhs.uk/bloodtestsouthportformby", "Southport and Formby", false, true)
    };
    public static ClinicRoute Get(string code) =>
        All.SingleOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Unrecognised clinic. Use a registered NHS site.", nameof(code));

    public static Uri VerifiedBookingEntry(string code)
    {
        var clinic = Get(code);
        if (!clinic.ConfirmedOnline || string.IsNullOrEmpty(clinic.BookingEntryUrl))
            throw new InvalidOperationException("No verified online booking entry is available for this location.");
        var uri = new Uri(clinic.BookingEntryUrl);
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.Host.Equals("www.merseycare.nhs.uk", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Untrusted NHS provider entry.");
        return uri;
    }
}
