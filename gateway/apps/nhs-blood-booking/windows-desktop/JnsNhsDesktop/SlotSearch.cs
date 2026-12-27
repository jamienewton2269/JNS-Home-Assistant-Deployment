namespace JnsNhsDesktop;

/// <summary>
/// Provider data enters here only after a separate adapter has observed real
/// appointment slots. TestFixture slots can exercise the engine but are NEVER
/// presented as NHS availability. No network calls or submissions take place here.
/// </summary>
public enum SearchPriority { SoonestAnyClinic, PreferredClinic }
public enum SlotEvidence { TestFixture, ProviderObserved }
public sealed record ObservedSlot(
    string ClinicCode, string ProviderSlotId, TimeWindow Window,
    DateTimeOffset ObservedAt, SlotEvidence Evidence);
public sealed record SlotRecommendation(
    string ClinicCode, IReadOnlyList<ObservedSlot> Slots, bool DiaryConflict,
    TimeWindow Journey, bool ProviderObserved)
{
    public DateTimeOffset Starts => Slots[0].Window.Start;
}

public static class SlotSearch
{
    public static IReadOnlyList<SlotRecommendation> Rank(
        IEnumerable<ObservedSlot> input, SearchPriority priority, string? preferredClinic,
        PatientSelection who,
        IReadOnlyDictionary<Patient, IReadOnlyList<TimeWindow>> calendars,
        int beforeMinutes = 20, int afterMinutes = 20, int maximumGapMinutes = 0,
        DateTimeOffset? currentTime = null, string regionCode = ClinicRouting.DefaultRegion)
    {
        if (beforeMinutes is < 0 or > 240 || afterMinutes is < 0 or > 240 ||
            maximumGapMinutes is < 0 or > 30) throw new ArgumentOutOfRangeException(nameof(beforeMinutes));
        var region = ClinicRouting.GetRegion(regionCode);
        var regionCodes = ClinicRouting.ForRegion(region.Code).Select(x => x.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (priority == SearchPriority.PreferredClinic && preferredClinic != null)
            _ = ClinicRouting.Get(regionCode, preferredClinic);
        if (priority == SearchPriority.PreferredClinic && string.IsNullOrWhiteSpace(preferredClinic))
            throw new ArgumentException("Select a preferred location.");

        var patients = who switch
        {
            PatientSelection.Me => new[] { Patient.Me },
            PatientSelection.Jane => new[] { Patient.Jane },
            PatientSelection.Both => new[] { Patient.Me, Patient.Jane },
            _ => throw new ArgumentException("Invalid patient selection.")
        };
        foreach (var person in patients)
            if (calendars is null || !calendars.TryGetValue(person, out var periods) || periods is null)
                throw new InvalidOperationException("Unable to verify a selected patient's calendar.");

        var now = currentTime ?? DateTimeOffset.UtcNow;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var slots = new List<ObservedSlot>();
        foreach (var item in input)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.ProviderSlotId))
                throw new ArgumentException("Malformed slot or missing provider ID.");
            _ = ClinicRouting.Get(regionCode, item.ClinicCode);
            if (item.ObservedAt > now.AddMinutes(1) ||
                item.ObservedAt < now.AddMinutes(-10))
                throw new InvalidOperationException("Stale availability observation: refresh before recommending.");
            if (item.Window.End - item.Window.Start > TimeSpan.FromMinutes(120))
                throw new ArgumentException("Slot length exceeds 120 minutes.");
            var key = item.ClinicCode + ":" + item.ProviderSlotId;
            if (!seen.Add(key)) throw new ArgumentException("Duplicate provider slot identifier.");
            if (item.Window.Start <= now) continue;
            if (priority == SearchPriority.PreferredClinic &&
                !string.Equals(item.ClinicCode, preferredClinic, StringComparison.OrdinalIgnoreCase)) continue;
            slots.Add(item);
        }
        slots.Sort((a, b) => a.Window.Start.CompareTo(b.Window.Start));
        var results = new List<SlotRecommendation>();
        void Add(ObservedSlot first, ObservedSlot? second)
        {
            var times = second is null ? new[] { first } : new[] { first, second! };
            var end = times[^1].Window.End;
            var journey = new TimeWindow(first.Window.Start.AddMinutes(-beforeMinutes),
                end.AddMinutes(afterMinutes));
            var clash = patients.Any(p => calendars[p].Any(ev => ev.Overlaps(journey)));
            results.Add(new SlotRecommendation(first.ClinicCode, times, clash,
                journey, times.All(x => x.Evidence == SlotEvidence.ProviderObserved)));
        }

        if (who != PatientSelection.Both)
        {
            foreach (var slot in slots) Add(slot, null);
        }
        else
        {
            for (var i = 0; i < slots.Count; ++i)
                for (var j = i + 1; j < slots.Count; ++j)
                {
                    var first = slots[i]; var next = slots[j];
                    if (!first.ClinicCode.Equals(next.ClinicCode, StringComparison.OrdinalIgnoreCase)) continue;
                    if (TimeZoneInfo.ConvertTime(first.Window.Start, AppointmentPlanner.LondonZone()).Date !=
                        TimeZoneInfo.ConvertTime(next.Window.Start, AppointmentPlanner.LondonZone()).Date) continue;
                    var gap = next.Window.Start - first.Window.End;
                    if (gap < TimeSpan.Zero || gap > TimeSpan.FromMinutes(maximumGapMinutes)) continue;
                    Add(first, next);
                }
        }
        return priority == SearchPriority.SoonestAnyClinic
            ? results.OrderBy(x => x.Starts).ThenBy(x => x.ClinicCode, StringComparer.Ordinal).ToArray()
            : results.OrderBy(x => x.DiaryConflict).ThenBy(x => x.Starts)
                     .ThenBy(x => x.ClinicCode, StringComparer.Ordinal).ToArray();
    }
}
