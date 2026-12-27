using System.Collections.ObjectModel;

namespace JnsNhsDesktop;

public enum PatientSelection { Me, Jane, Both }
public enum Patient { Me, Jane }

public readonly record struct TimeWindow
{
    public DateTimeOffset Start { get; }
    public DateTimeOffset End { get; }
    public TimeWindow(DateTimeOffset start, DateTimeOffset end)
    {
        if (end <= start) throw new ArgumentException("The end must be later than the start.");
        Start = start;
        End = end;
    }
    public bool Overlaps(TimeWindow other) => Start < other.End && other.Start < End;
}

public sealed record Appointment(Patient Patient, TimeWindow Window);
public sealed record Plan(string Clinic, IReadOnlyList<Appointment> Appointments, TimeWindow TravelWindow);

public static class AppointmentPlanner
{
    public static TimeZoneInfo LondonZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/London"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time"); }
    }

    public static DateTimeOffset ResolveLondon(DateTime local)
    {
        var tz = LondonZone();
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (tz.IsInvalidTime(local) || tz.IsAmbiguousTime(local))
            throw new ArgumentException("The UK clock time is missing or ambiguous because of daylight saving.");
        return new DateTimeOffset(local, tz.GetUtcOffset(local));
    }

    public static Plan Check(
        PatientSelection selection, Patient firstWhenBoth, string clinic,
        DateTimeOffset firstStart, int minutesEach, int gap, int minutesBefore, int minutesAfter,
        IReadOnlyDictionary<Patient, IReadOnlyList<TimeWindow>> calendars)
    {
        if (string.IsNullOrWhiteSpace(clinic)) throw new ArgumentException("Select a clinic.");
        if (minutesEach is < 1 or > 120 || gap is < 0 or > 30 ||
            minutesBefore is < 0 or > 240 || minutesAfter is < 0 or > 240)
            throw new ArgumentOutOfRangeException(nameof(minutesEach), "Appointment duration, gap or travel buffers are out of range.");
        if (firstStart <= DateTimeOffset.UtcNow)
            throw new ArgumentException("The proposed time must be in the future.");

        var first = new TimeWindow(firstStart, firstStart.AddMinutes(minutesEach));
        var appointments = new List<Appointment>();
        var firstPatient = selection switch
        {
            PatientSelection.Me => Patient.Me,
            PatientSelection.Jane => Patient.Jane,
            PatientSelection.Both => firstWhenBoth,
            _ => throw new ArgumentException("Invalid patient selection.")
        };
        appointments.Add(new Appointment(firstPatient, first));
        var finish = first.End;
        if (selection == PatientSelection.Both)
        {
            var secondPatient = firstWhenBoth == Patient.Me ? Patient.Jane : Patient.Me;
            var second = new TimeWindow(first.End.AddMinutes(gap), first.End.AddMinutes(gap + minutesEach));
            appointments.Add(new Appointment(secondPatient, second));
            finish = second.End;
        }

        var trip = new TimeWindow(first.Start.AddMinutes(-minutesBefore), finish.AddMinutes(minutesAfter));
        foreach (var attendee in appointments.Select(x => x.Patient).Distinct())
        {
            if (!calendars.TryGetValue(attendee, out var events) || events is null)
                throw new InvalidOperationException($"Calendar unavailable for {attendee}; booking plan blocked.");
            if (events.Any(x => trip.Overlaps(x)))
                throw new InvalidOperationException($"Diary collision for {attendee}; booking plan blocked.");
        }
        return new Plan(clinic, new ReadOnlyCollection<Appointment>(appointments), trip);
    }
}
