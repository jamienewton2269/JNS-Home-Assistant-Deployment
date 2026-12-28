namespace JnsNhsDesktop;

/// <summary>
/// Source-verified NHS public clinic directory snapshot. Names and page URLs come
/// from the Mersey Care regional booking pages (checked 2026-12-27).
/// This is NOT a live website extractor and contains NO appointment times.
/// </summary>
public sealed record ClinicRoute(string Code, string Name, string BookingEntryUrl, string Area,
                                 string RegionCode = "SOUTHPORT_FORMBY");
public sealed record RegionRoute(string Code, string Name, string OfficialPage, DateOnly VerifiedOn,
                                 string BookingWidgetHost);

public static class ClinicRouting
{
    public const string BookingPage = "https://www.merseycare.nhs.uk/bloodtestsouthportformby";
    public const string SouthSeftonBookingPage = "https://www.merseycare.nhs.uk/bloodtestsouthsefton";
    public const string DefaultRegion = "SOUTHPORT_FORMBY";
    public const string SouthSeftonRegion = "SOUTH_SEFTON";

    public static readonly IReadOnlyList<RegionRoute> Regions = new[]
    {
        new RegionRoute(DefaultRegion, "Southport and Formby", BookingPage, new DateOnly(2026, 12, 27), "southportandformby.simplybook.cc"),
        new RegionRoute(SouthSeftonRegion, "South Sefton", SouthSeftonBookingPage, new DateOnly(2026, 12, 27), "southsefton.simplybook.cc")
    };

    public static readonly IReadOnlyList<ClinicRoute> All = new[]
    {
        new ClinicRoute("FORMBY", "Formby Clinic", BookingPage, "Formby"),
        new ClinicRoute("AINSDALE", "Ainsdale Centre for Health and Wellbeing", BookingPage, "Ainsdale"),
        new ClinicRoute("CHURCHTOWN", "Churchtown Clinic", BookingPage, "Southport"),
        new ClinicRoute("SOUTHPORT", "Southport Centre for Health and Wellbeing", BookingPage, "Southport")
    };

    public static readonly IReadOnlyList<ClinicRoute> SouthSeftonClinics = new[]
    {
        new ClinicRoute("BOOTLE", "Bootle Health Centre", SouthSeftonBookingPage, "Bootle", SouthSeftonRegion),
        new ClinicRoute("MAGHULL", "Maghull Health Centre", SouthSeftonBookingPage, "Maghull", SouthSeftonRegion),
        new ClinicRoute("NETHERTON", "Netherton Health Centre", SouthSeftonBookingPage, "Netherton", SouthSeftonRegion),
        new ClinicRoute("PRINCE_STREET", "Prince Street Family Health Centre", SouthSeftonBookingPage, "Waterloo", SouthSeftonRegion),
        new ClinicRoute("SEFTON_ROAD", "Sefton Road Family Health Clinic", SouthSeftonBookingPage, "Litherland", SouthSeftonRegion)
    };

    public static RegionRoute GetRegion(string code) =>
        Regions.SingleOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Unrecognised NHS service area.", nameof(code));

    public static IReadOnlyList<ClinicRoute> ForRegion(string regionCode) =>
        GetRegion(regionCode).Code switch
        {
            DefaultRegion => All,
            SouthSeftonRegion => SouthSeftonClinics,
            _ => throw new InvalidOperationException("No verified clinic directory for this area.")
        };

    public static ClinicRoute Get(string code) =>
        All.Concat(SouthSeftonClinics)
           .SingleOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Unrecognised NHS clinic.", nameof(code));

    public static ClinicRoute Get(string regionCode, string clinicCode)
    {
        var location = Get(clinicCode);
        if (location.RegionCode != GetRegion(regionCode).Code)
            throw new InvalidOperationException("Selected clinic does not belong to this service area.");
        return location;
    }

    public static Uri VerifiedBookingEntry(string code)
    {
        var clinic = Get(code);
        var region = GetRegion(clinic.RegionCode);
        if (clinic.BookingEntryUrl != region.OfficialPage)
            throw new InvalidOperationException("Clinic source does not match its NHS region.");
        var entry = new Uri(clinic.BookingEntryUrl);
        if (entry.Scheme != Uri.UriSchemeHttps ||
            !entry.Host.Equals("www.merseycare.nhs.uk", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Untrusted NHS booking entry.");
        return entry;
    }
}
