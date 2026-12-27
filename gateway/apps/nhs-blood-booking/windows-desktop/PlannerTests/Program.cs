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
Console.WriteLine($"PASS: {count} planner tests (individual, paired, calendars, buffers, UK DST)");
