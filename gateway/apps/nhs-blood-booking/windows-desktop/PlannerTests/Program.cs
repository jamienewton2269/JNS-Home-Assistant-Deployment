using JnsNhsDesktop;

var count = 0;
void Assert(bool condition, string name)
{
    count++;
    if (!condition) throw new Exception("FAILED: " + name);
}
void Reject(Action action, string name)
{
    count++;
    try { action(); } catch (ArgumentException) { return; } catch (InvalidOperationException) { return; }
    throw new Exception("FAILED: expected rejection, " + name);
}
var start = DateTimeOffset.UtcNow.AddDays(10).AddMinutes(5);
var free = new Dictionary<Patient, IReadOnlyList<TimeWindow>>
{
    [Patient.Me] = Array.Empty<TimeWindow>(),
    [Patient.Jane] = Array.Empty<TimeWindow>()
};
var one = AppointmentPlanner.Check(PatientSelection.Me, Patient.Me, "Churchtown", start, 10, 0, 20, 20, free);
Assert(one.Appointments.Count == 1, "single slot");
Assert(one.Appointments[0].Patient == Patient.Me, "correct single patient");
Assert(one.TravelWindow.Start == start.AddMinutes(-20), "travel buffer before");
Assert(one.TravelWindow.End == start.AddMinutes(30), "travel buffer after");

var two = AppointmentPlanner.Check(PatientSelection.Both, Patient.Jane, "Formby", start, 10, 0, 20, 20, free);
Assert(two.Appointments.Count == 2, "paired count");
Assert(two.Appointments[0].Patient == Patient.Jane, "Jane first");
Assert(two.Appointments[1].Patient == Patient.Me, "me second");
Assert(two.Appointments[0].Window.End == two.Appointments[1].Window.Start, "directly consecutive");
Assert(two.TravelWindow.End == start.AddMinutes(40), "pair shared trip");
var withGap = AppointmentPlanner.Check(PatientSelection.Both, Patient.Me, "Formby", start, 10, 5, 0, 0, free);
Assert(withGap.Appointments[1].Window.Start == start.AddMinutes(15), "configurable gap");

var blockJane = new Dictionary<Patient, IReadOnlyList<TimeWindow>>(free)
{
    [Patient.Jane] = new[] { new TimeWindow(start.AddMinutes(12), start.AddMinutes(13)) }
};
Reject(() => AppointmentPlanner.Check(PatientSelection.Both, Patient.Me, "Formby", start, 10, 0, 20, 20, blockJane), "Jane clash");
var blockMe = new Dictionary<Patient, IReadOnlyList<TimeWindow>>(free)
{
    [Patient.Me] = new[] { new TimeWindow(start.AddMinutes(-3), start.AddMinutes(-1)) }
};
Reject(() => AppointmentPlanner.Check(PatientSelection.Both, Patient.Jane, "Formby", start, 10, 0, 20, 20, blockMe), "me clash in travel buffer");
Reject(() => AppointmentPlanner.Check(PatientSelection.Me, Patient.Me, "Formby", start, 10, 0, 20, 20,
    new Dictionary<Patient, IReadOnlyList<TimeWindow>>()), "missing diary");
Reject(() => AppointmentPlanner.Check(PatientSelection.Both, Patient.Me, "Formby", start, 0, 0, 20, 20, free), "zero duration");
Reject(() => AppointmentPlanner.Check(PatientSelection.Both, Patient.Me, "Formby", start, 10, 31, 20, 20, free), "excessive gap");
Reject(() => AppointmentPlanner.Check(PatientSelection.Me, Patient.Me, "Formby", DateTimeOffset.UtcNow.AddDays(-1), 10, 0, 0, 0, free), "past time");
Reject(() => new TimeWindow(start.AddMinutes(1), start), "inverted interval");
Assert(!new TimeWindow(start, start.AddMinutes(10)).Overlaps(new TimeWindow(start.AddMinutes(10), start.AddMinutes(20))), "touching intervals clear");
Assert(new TimeWindow(start, start.AddMinutes(11)).Overlaps(new TimeWindow(start.AddMinutes(10), start.AddMinutes(20))), "overlap detected");
// UK 2027 transitions: 28 Mar forward at 01:00 and 31 Oct backward at 01:00.
Reject(() => AppointmentPlanner.ResolveLondon(new DateTime(2027, 3, 28, 1, 30, 0)), "nonexistent UK DST time");
Reject(() => AppointmentPlanner.ResolveLondon(new DateTime(2027, 10, 31, 1, 30, 0)), "ambiguous UK DST time");
Assert(AppointmentPlanner.ResolveLondon(new DateTime(2027, 11, 3, 9, 0, 0)).Offset == TimeSpan.Zero, "winter UK offset");
Assert(AppointmentPlanner.ResolveLondon(new DateTime(2027, 7, 3, 9, 0, 0)).Offset == TimeSpan.FromHours(1), "summer UK offset");

// Four clinics only: Formby, Ainsdale, Churchtown and Southport. No Birkdale or Maghull.
Assert(ClinicRouting.All.Count == 4, "exactly four official clinics");
Assert(ClinicRouting.All.All(c => c.BookingEntryUrl == ClinicRouting.BookingPage), "single verified NHS booking entry");
Reject(() => ClinicRouting.Get("BIRKDALE"), "no unverified Birkdale");
Reject(() => ClinicRouting.Get(ClinicRouting.DefaultRegion, "MAGHULL"), "no Maghull in Southport/Formby service");
Assert(ClinicRouting.VerifiedBookingEntry("CHURCHTOWN").Host == "www.merseycare.nhs.uk", "allowlisted NHS host");
var observed = DateTimeOffset.UtcNow;
var baseTime = observed.AddDays(3);
ObservedSlot Test(string clinicCode, int offset, string id, int length = 10) =>
    new(clinicCode, id, new TimeWindow(baseTime.AddMinutes(offset), baseTime.AddMinutes(offset + length)),
        observed, SlotEvidence.TestFixture);
var testSlots = new[]
{
    Test("FORMBY", 30, "f-1"), Test("AINSDALE", 10, "a-1"),
    Test("CHURCHTOWN", 20, "c-1"), Test("SOUTHPORT", 40, "s-1")
};
var soonest = SlotSearch.Rank(testSlots, SearchPriority.SoonestAnyClinic, null,
    PatientSelection.Me, free, currentTime: observed);
Assert(soonest.Count == 4, "all four clinics included in soonest search");
Assert(soonest[0].ClinicCode == "AINSDALE", "earliest chronological slot first");
Assert(soonest.All(x => !x.ProviderObserved), "test slots not represented as live NHS evidence");
var eventAtEarly = new Dictionary<Patient, IReadOnlyList<TimeWindow>>(free)
{
    [Patient.Me] = new[] { new TimeWindow(baseTime, baseTime.AddMinutes(11)) }
};
var flagged = SlotSearch.Rank(testSlots, SearchPriority.SoonestAnyClinic, null,
    PatientSelection.Me, eventAtEarly, beforeMinutes: 0, afterMinutes: 0, currentTime: observed);
Assert(flagged[0].ClinicCode == "AINSDALE" && flagged[0].DiaryConflict,
    "earliest conflicting slot remains visible and clearly marked");
var preferred = SlotSearch.Rank(testSlots, SearchPriority.PreferredClinic, "FORMBY",
    PatientSelection.Me, free, currentTime: observed);
Assert(preferred.Count == 1 && preferred[0].ClinicCode == "FORMBY", "preferred-only clinic filter");
var twoFormby = new[] { Test("FORMBY", 30, "f-1"), Test("FORMBY", 40, "f-2"),
                        Test("AINSDALE", 35, "a-1"), Test("CHURCHTOWN", 20, "c-1") };
var paired = SlotSearch.Rank(twoFormby, SearchPriority.SoonestAnyClinic, null,
    PatientSelection.Both, free, beforeMinutes: 0, afterMinutes: 0, currentTime: observed);
Assert(paired.Count == 1 && paired[0].Slots.Count == 2, "same-clinic adjacent pair");
Assert(paired[0].ClinicCode == "FORMBY", "no cross-clinic paired appointment");
var janeBusy = new Dictionary<Patient, IReadOnlyList<TimeWindow>>(free)
{
    [Patient.Jane] = new[] { new TimeWindow(baseTime.AddMinutes(32), baseTime.AddMinutes(35)) }
};
var clashPair = SlotSearch.Rank(twoFormby, SearchPriority.SoonestAnyClinic, null,
    PatientSelection.Both, janeBusy, beforeMinutes: 0, afterMinutes: 0, currentTime: observed);
Assert(clashPair[0].DiaryConflict, "both diaries checked across entire consecutive pair");
var twoPreferred = new[] { Test("FORMBY", 0, "f-clashing"), Test("FORMBY", 40, "f-clear") };
var ownClash = new Dictionary<Patient, IReadOnlyList<TimeWindow>>(free)
{
    [Patient.Me] = new[] { new TimeWindow(baseTime, baseTime.AddMinutes(5)) }
};
var avoidClash = SlotSearch.Rank(twoPreferred, SearchPriority.PreferredClinic, "FORMBY",
    PatientSelection.Me, ownClash, beforeMinutes: 0, afterMinutes: 0, currentTime: observed);
Assert(avoidClash[0].Slots[0].ProviderSlotId == "f-clear" && !avoidClash[0].DiaryConflict,
    "preferred clinic prioritises earliest non-conflicting time");
Reject(() => SlotSearch.Rank(new[] { Test("FORMBY", 30, "a"), Test("FORMBY", 40, "a") },
    SearchPriority.SoonestAnyClinic, null, PatientSelection.Me, free, currentTime: observed),
    "duplicate provider ID rejected");
Reject(() => SlotSearch.Rank(new[] { new ObservedSlot("FORMBY", "old",
    new TimeWindow(baseTime, baseTime.AddMinutes(10)), observed.AddMinutes(-30), SlotEvidence.ProviderObserved) },
    SearchPriority.SoonestAnyClinic, null, PatientSelection.Me, free, currentTime: observed),
    "stale availability rejected");
Reject(() => SlotSearch.Rank(testSlots, SearchPriority.SoonestAnyClinic, null,
    PatientSelection.Both, new Dictionary<Patient, IReadOnlyList<TimeWindow>>(), currentTime: observed),
    "missing paired diary blocks search");

// South Sefton source page directory snapshot: five clinics, distinct booking link.
Assert(ClinicRouting.Regions.Count == 2, "two NHS regions registered");
var south = ClinicRouting.ForRegion(ClinicRouting.SouthSeftonRegion);
Assert(south.Count == 5, "five South Sefton clinics");
Assert(south.Select(c => c.Code).OrderBy(x => x).SequenceEqual(
    new[] { "BOOTLE", "MAGHULL", "NETHERTON", "PRINCE_STREET", "SEFTON_ROAD" }),
    "South Sefton clinic list matches NHS page");
Assert(south.All(x => x.BookingEntryUrl == ClinicRouting.SouthSeftonBookingPage),
    "South Sefton official NHS booking page");
Assert(ClinicRouting.VerifiedBookingEntry("MAGHULL").AbsolutePath == "/bloodtestsouthsefton",
    "South Sefton regional routing");
Reject(() => ClinicRouting.Get("SOUTH_SEFTON", "FORMBY"), "regional clinic isolation");
Reject(() => ClinicRouting.Get("SOUTHPORT_FORMBY", "MAGHULL"), "no cross-region selection");
var seftonObserved = new[]
{
    Test("BOOTLE", 30, "bootle"),
    Test("MAGHULL", 10, "maghull"),
    Test("NETHERTON", 40, "netherton"),
    Test("PRINCE_STREET", 20, "prince"),
    Test("SEFTON_ROAD", 50, "sefton")
};
var seftonSoonest = SlotSearch.Rank(seftonObserved, SearchPriority.SoonestAnyClinic, null,
    PatientSelection.Me, free, currentTime: observed, regionCode: ClinicRouting.SouthSeftonRegion);
Assert(seftonSoonest.Count == 5, "all five clinics considered for South Sefton");
Assert(seftonSoonest[0].ClinicCode == "MAGHULL", "South Sefton earliest sorted correctly");
var seftonPreferred = SlotSearch.Rank(seftonObserved, SearchPriority.PreferredClinic, "BOOTLE",
    PatientSelection.Me, free, currentTime: observed, regionCode: ClinicRouting.SouthSeftonRegion);
Assert(seftonPreferred.Count == 1 && seftonPreferred[0].ClinicCode == "BOOTLE",
    "preferred South Sefton clinic search");
Reject(() => SlotSearch.Rank(seftonObserved, SearchPriority.SoonestAnyClinic, null,
    PatientSelection.Me, free, currentTime: observed, regionCode: ClinicRouting.DefaultRegion),
    "prevent cross-region candidate injection");


string Fixture(string region, params string[] names)
{
    var heading = region == ClinicRouting.DefaultRegion
        ? "Southport and Formby blood test sites"
        : "Sefton blood test sites";
    var widget = region == ClinicRouting.DefaultRegion
        ? "southportandformby.simplybook.cc" : "southsefton.simplybook.cc";
    return "<html><script src=\"https://" + widget + "/v2/widget/widget.js\"></script>" +
           "<h3><strong>" + heading + "&nbsp;</strong></h3><div><table><tbody>" +
           string.Concat(names.Select(n =>
               "<tr><td><p><strong>" + n + "</strong><br/>Street<br/>Town<br/>L37 4AY</p>" +
               "<p><a>View access guide</a></p></td></tr>")) +
           "</tbody></table></div></html>";
}

void RejectClinicPage(Action test, string name)
{
    count++;
    try { test(); }
    catch (InvalidDataException) { return; }
    throw new Exception("FAILED: invalid NHS public page accepted: " + name);
}
var fixtureN = Fixture(ClinicRouting.DefaultRegion, 
    "Ainsdale Centre for Health and Wellbeing", "Churchtown Clinic",
    "Formby Clinic", "Southport Centre for Health &amp; Wellbeing");
var fixtureS = Fixture(ClinicRouting.SouthSeftonRegion,
    "Bootle Health Centre", "Maghull Health Centre", "Netherton Health Centre",
    "Prince Street Family Health Centre", "Sefton Road Family Health Clinic");
var decodedN = OfficialClinicDiscovery.Parse(fixtureN, ClinicRouting.DefaultRegion, observed);
Assert(decodedN.ConfirmedClinics.Count == 4, "NHS public page parser: four North Sefton sites");
Assert(decodedN.ConfirmedClinics[0].Code == "AINSDALE", "NHS public page order preserved");
Assert(decodedN.ConfirmedClinics[3].Code == "SOUTHPORT", "HTML-encoded ampersand normalized");
var decodedS = OfficialClinicDiscovery.Parse(fixtureS, ClinicRouting.SouthSeftonRegion, observed);
Assert(decodedS.ConfirmedClinics.Count == 5, "South Sefton clinic parser five sites");
Assert(decodedS.ConfirmedWidgetHost == "southsefton.simplybook.cc", "South Sefton provider source verified");
var fewer = OfficialClinicDiscovery.Parse(Fixture(ClinicRouting.DefaultRegion, "Formby Clinic"),
    ClinicRouting.DefaultRegion, observed);
Assert(fewer.ConfirmedClinics.Count == 1, "removed clinics no longer offered after site refresh");
RejectClinicPage(() => OfficialClinicDiscovery.Parse(fixtureN.Replace("southportandformby.simplybook.cc",
    "untrusted.simplybook.cc"), ClinicRouting.DefaultRegion, observed), "provider mismatch");
RejectClinicPage(() => OfficialClinicDiscovery.Parse(fixtureN.Replace("<table>", "<div>")
    .Replace("</table>", "</div>"), ClinicRouting.DefaultRegion, observed), "missing listing table");
RejectClinicPage(() => OfficialClinicDiscovery.Parse(Fixture(ClinicRouting.SouthSeftonRegion,
    "Bootle Health Centre", "Unexpected New Clinic"), ClinicRouting.SouthSeftonRegion, observed),
    "unknown new clinic must require operator review");
RejectClinicPage(() => OfficialClinicDiscovery.Parse(fixtureS, ClinicRouting.DefaultRegion, observed),
    "wrong-region source rejected");

// CI can perform two read-only live NHS page checks; no patient data or booking calls.
if (args.Contains("--probe-live", StringComparer.Ordinal))
{
    foreach (var region in ClinicRouting.Regions)
    {
        var live = await OfficialClinicDiscovery.FetchAsync(region.Code);
        Console.WriteLine($"PASS: live {region.Name} provider clinic listing: " +
            $"{live.ConfirmedClinics.Count} clinic(s), provider {live.ConfirmedWidgetHost}");
    }
}

Console.WriteLine($"PASS: {count} planner, clinical directory parsing and regional tests");
