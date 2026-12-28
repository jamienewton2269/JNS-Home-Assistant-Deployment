using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace JnsNhsDesktop;

public sealed class MainForm : Form
{
    private const string NhsUrl = ClinicRouting.BookingPage;
    private static readonly string[] Clinics = ClinicRouting.All.Select(c => c.Name).ToArray();
    private readonly GoogleFreeBusy google = new();
    private readonly ComboBox patientMode = DropDown("Just me", "Just Jane", "Both (consecutive)");
    private readonly ComboBox firstPerson = DropDown("Me first", "Jane first");
    private readonly ComboBox clinic = DropDown(Clinics);
    private readonly ComboBox region = DropDown(ClinicRouting.Regions.Select(x => x.Name).ToArray());
    private IReadOnlyList<ClinicRoute> currentClinics = ClinicRouting.All;
    private readonly Label clinicSourceStatus = new()
    {
        AutoSize = true, MaximumSize = new Size(850, 0),
        ForeColor = Color.FromArgb(58, 91, 114),
        Text = "Official NHS clinic catalogue not yet refreshed on this Windows computer."
    };
    private readonly ComboBox searchPriority = DropDown(
        "Soonest available — all clinics in selected area",
        "Preferred clinic — non-clashing appointments first");
    private readonly DateTimePicker firstSlot = new()
    {
        Format = DateTimePickerFormat.Custom, CustomFormat = "ddd dd MMM yyyy HH:mm",
        Width = 320, ShowUpDown = true, Value = DateTime.Today.AddDays(1).AddHours(9)
    };
    private readonly NumericUpDown minutes = Numeric(10, 1, 120);
    private readonly NumericUpDown gap = Numeric(0, 0, 30);
    private readonly NumericUpDown before = Numeric(20, 0, 240);
    private readonly NumericUpDown after = Numeric(20, 0, 240);
    private readonly TextBox meIds = new() { Width = 400, Text = "primary" };
    private readonly TextBox janeIds = new() { Width = 400, Text = "primary" };
    private readonly TextBox clientFile = new() { Width = 610, ReadOnly = true };
    private readonly CheckBox janeConsent = new()
    {
        AutoSize = true,
        Text = "Jane has agreed to this calendar check and will authorise her Google account"
    };
    private readonly Label result = new()
    {
        AutoSize = false, Width = 865, Height = 142,
        Text = "No appointments booked. Enter times shown by the official NHS service, then check calendars.",
        ForeColor = Color.FromArgb(40, 90, 104), Font = new Font("Segoe UI", 11f)
    };
    private readonly RichTextBox diagnostics = new()
    {
        ReadOnly = true, WordWrap = true, Dock = DockStyle.Fill,
        Font = new Font("Consolas", 10f), BackColor = Color.FromArgb(18, 29, 45),
        ForeColor = Color.Gainsboro, BorderStyle = BorderStyle.None
    };
    private readonly List<string> safeLog = new();
    private readonly object logLock = new();
    private readonly Label status = new()
    {
        Dock = DockStyle.Bottom, Height = 30, Text = "TEST MODE — NHS submission is disabled",
        ForeColor = Color.White, BackColor = Color.FromArgb(30, 54, 70),
        Padding = new Padding(12, 6, 0, 0)
    };

    public MainForm()
    {
        Text = "JNS NHS Blood Tests — Windows Test & Diagnostics v0.4";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(970, 720);
        Size = new Size(1050, 820);
        Font = new Font("Segoe UI", 10f);
        BackColor = Color.FromArgb(241, 247, 249);

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11f) };
        var book = new TabPage("Appointment planner");
        var setup = new TabPage("Google Calendar setup");
        var diag = new TabPage("Diagnostics");
        tabs.TabPages.AddRange(new[] { book, setup, diag });
        Controls.Add(tabs);
        Controls.Add(status);
        BuildPlanner(book);
        region.SelectedIndexChanged += (_, _) => RefreshClinics();
        BuildGoogleSetup(setup);
        BuildDiagnostics(diag);
        _ = RefreshClinicsAsync();
        Log("INFO", "Windows application started; no NHS submissions enabled.");
        Log("INFO", "All appointment times are proposals, not verified NHS availability.");
    }

    private static ComboBox DropDown(params string[] items)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 305 };
        box.Items.AddRange(items);
        box.SelectedIndex = 0;
        return box;
    }

    private static NumericUpDown Numeric(int value, int minimum, int maximum) =>
        new() { Width = 95, Minimum = minimum, Maximum = maximum, Value = value };

    private static FlowLayoutPanel Flow() => new()
    {
        Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false,
        FlowDirection = FlowDirection.TopDown, Padding = new Padding(26, 22, 14, 22)
    };

    private static Label Heading(string text) => new()
    {
        AutoSize = true, Text = text, Font = new Font("Segoe UI Semibold", 16f),
        Margin = new Padding(1, 10, 1, 14)
    };

    private static Label Help(string text) => new()
    {
        AutoSize = true, Text = text, ForeColor = Color.FromArgb(79, 97, 107),
        Margin = new Padding(1, 4, 1, 10), MaximumSize = new Size(865, 0)
    };

    private static Panel Line(string caption, Control control)
    {
        var panel = new Panel { Height = 46, Width = 875 };
        var label = new Label
        {
            AutoSize = false, Width = 290, Height = 35, Text = caption,
            Location = new Point(0, 9)
        };
        control.Location = new Point(300, 4);
        panel.Controls.Add(label);
        panel.Controls.Add(control);
        return panel;
    }

    private static Button Btn(string text, EventHandler onClick, int width = 260)
    {
        var b = new Button
        {
            Text = text, AutoSize = false, Width = width, Height = 38,
            Margin = new Padding(2, 9, 12, 5),
            BackColor = Color.FromArgb(205, 228, 233), FlatStyle = FlatStyle.Flat
        };
        b.Click += onClick;
        return b;
    }

    private void BuildPlanner(TabPage page)
    {
        var panel = Flow(); page.Controls.Add(panel);
        panel.Controls.Add(Heading("Choose patients and check diary conflicts"));
        panel.Controls.Add(Help("Use actual appointment times shown on the NHS website. This test app cannot read live NHS slot availability or submit bookings."));
        panel.Controls.Add(Line("NHS service area", region));
        panel.Controls.Add(Help("Clinic names refresh from the official NHS clinic table. An unrecognised or unreachable source falls back to the bundled list; this is not a live appointment search."));
        panel.Controls.Add(clinicSourceStatus);
        panel.Controls.Add(Btn("Refresh clinic list from official NHS website", async (_, _) => await RefreshClinicsAsync(), 380));
        panel.Controls.Add(Line("Who needs a blood test?", patientMode));
        panel.Controls.Add(Line("For two people, who goes first?", firstPerson));
        panel.Controls.Add(Line("Search priority", searchPriority));
        panel.Controls.Add(Line("Preferred clinic", clinic));
        panel.Controls.Add(Help("Soonest ranks all clinics in the selected area; preferred clinic keeps the chosen site. Live NHS slot discovery is not yet available."));

        panel.Controls.Add(Line("First proposed appointment", firstSlot));
        panel.Controls.Add(Line("Minutes per appointment", minutes));
        panel.Controls.Add(Line("Gap between two slots (minutes)", gap));
        panel.Controls.Add(Line("Journey buffer before (minutes)", before));
        panel.Controls.Add(Line("Journey buffer after (minutes)", after));
        var buttons = new FlowLayoutPanel { Width = 875, Height = 60, WrapContents = false };
        buttons.Controls.Add(Btn("Check Google Calendar", async (_, _) => await CheckTimesAsync(), 246));
        buttons.Controls.Add(Btn("Open official NHS booking site", (_, _) => OpenNhs(), 287));
        buttons.Controls.Add(Btn("Run diagnostics", async (_, _) => await RunDiagnosticsAsync(), 210));
        panel.Controls.Add(buttons);
        panel.Controls.Add(Btn("Preview 4-clinic search logic (SIMULATED)", (_, _) => PreviewRanking(), 380));
        panel.Controls.Add(result);
        panel.Controls.Add(Help("A clear diary does NOT confirm NHS availability. Book separately on the NHS site; two appointments may require two separate confirmations."));
    }

    private void BuildGoogleSetup(TabPage page)
    {
        var panel = Flow(); page.Controls.Add(panel);
        panel.Controls.Add(Heading("Google Calendar (free/busy only)"));
        panel.Controls.Add(Help("Use a Google Cloud OAuth Desktop client JSON from a project with Google Calendar API enabled. Token files are encrypted with Windows DPAPI under your user profile. The app never asks for Google account passwords."));
        var clientRow = new FlowLayoutPanel { Width = 875, Height = 60 };
        clientRow.Controls.Add(clientFile);
        clientRow.Controls.Add(Btn("Select OAuth JSON", (_, _) =>
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "Google OAuth JSON (*.json)|*.json", CheckFileExists = true,
                Title = "Select the Google OAuth Desktop client JSON"
            };
            if (dialog.ShowDialog(this) == DialogResult.OK) clientFile.Text = dialog.FileName;
        }, 220));
        panel.Controls.Add(clientRow);
        panel.Controls.Add(Line("My calendar IDs (comma-separated)", meIds));
        panel.Controls.Add(Line("Jane's calendar IDs", janeIds));
        panel.Controls.Add(janeConsent);
        var buttons = new FlowLayoutPanel { Width = 875, Height = 60 };
        buttons.Controls.Add(Btn("Authorise my account", async (_, _) => await AuthorizeAsync(Patient.Me), 240));
        buttons.Controls.Add(Btn("Authorise Jane's account", async (_, _) => await AuthorizeAsync(Patient.Jane), 252));
        panel.Controls.Add(buttons);
        panel.Controls.Add(Help("Each patient authorises their account separately. Default 'primary' covers only the main calendar. Add IDs for other calendars containing busy events. If Jane shares a calendar instead, her authorisation or the correct shared-calendar configuration must still be verified."));
        panel.Controls.Add(Btn("Forget saved Google permissions", async (_, _) =>
        {
            if (MessageBox.Show(this, "Delete both patients' locally encrypted OAuth tokens?",
                "Revoke local access", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            await google.ForgetAuthorizationsAsync();
            Log("PASS", "Local Google tokens deleted. Google account permissions can also be revoked in Google settings.");
            MessageBox.Show(this, "Local Google authorisation cleared.", "JNS");
        }, 332));
    }

    private void BuildDiagnostics(TabPage page)
    {
        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 116, WrapContents = true, Padding = new Padding(10, 8, 10, 5)
        };
        top.Controls.Add(Btn("Run connection diagnostics", async (_, _) => await RunDiagnosticsAsync(), 275));
        top.Controls.Add(Btn("Test planner (offline)", (_, _) => RunPlannerSelfTest(), 220));
        top.Controls.Add(Btn("Test Google calendars", async (_, _) => await TestGoogleCalendarsAsync(), 250));
        top.Controls.Add(Btn("Export redacted report", (_, _) => ExportReport(), 225));
        top.Controls.Add(Btn("Clear panel", (_, _) =>
        {
            lock (logLock) safeLog.Clear();
            diagnostics.Clear();
        }, 130));
        page.Controls.Add(diagnostics);
        page.Controls.Add(top);
    }

    private async Task AuthorizeAsync(Patient person)
    {
        if (person == Patient.Jane && !janeConsent.Checked)
        {
            MessageBox.Show(this, "Jane's permission is required before accessing her calendar.", "Consent required");
            return;
        }
        try
        {
            SetStatus("Opening Google authorisation in your browser…");
            await google.AuthorizeAsync(person, clientFile.Text, CancellationToken.None);
            Log("PASS", "Google OAuth authorisation completed for an authorised account. No tokens logged.");
            SetStatus("Calendar consent saved securely for current Windows user.");
        }
        catch (Exception)
        {
            Log("FAIL", "Google authorisation failed for an account. Check OAuth consent and Desktop client setup.");
            MessageBox.Show(this, "Google authorisation unsuccessful. Check the OAuth client and account consent.", "Calendar setup");
            SetStatus("Google authorisation incomplete.");
        }
    }

    private async Task CheckTimesAsync()
    {
        result.ForeColor = Color.FromArgb(70, 96, 117);
        result.Text = "Checking Google Calendar busy times…";
        try
        {
            var selection = (PatientSelection)patientMode.SelectedIndex;
            if (selection != PatientSelection.Me && !janeConsent.Checked)
                throw new InvalidOperationException("Jane's permission is required before checking her diary.");
            var firstPersonChoice = firstPerson.SelectedIndex == 0 ? Patient.Me : Patient.Jane;
            var start = AppointmentPlanner.ResolveLondon(firstSlot.Value);
            var totalMinutes = (int)minutes.Value * (selection == PatientSelection.Both ? 2 : 1)
                            + (selection == PatientSelection.Both ? (int)gap.Value : 0);
            var trip = new TimeWindow(start.AddMinutes(-(int)before.Value),
                                      start.AddMinutes(totalMinutes + (int)after.Value));
            var busy = new Dictionary<Patient, IReadOnlyList<TimeWindow>>();
            if (selection != PatientSelection.Jane)
                busy[Patient.Me] = await google.ReadAsync(Patient.Me, meIds.Text, trip, CancellationToken.None);
            if (selection != PatientSelection.Me)
                busy[Patient.Jane] = await google.ReadAsync(Patient.Jane, janeIds.Text, trip, CancellationToken.None);

            var plan = AppointmentPlanner.Check(selection, firstPersonChoice,
                clinic.SelectedItem?.ToString() ?? "", start, (int)minutes.Value, (int)gap.Value,
                (int)before.Value, (int)after.Value, busy);
            var tz = AppointmentPlanner.LondonZone();
            var lines = plan.Appointments.Select(a =>
            {
                var from = TimeZoneInfo.ConvertTime(a.Window.Start, tz);
                var to = TimeZoneInfo.ConvertTime(a.Window.End, tz);
                return $"{a.Patient}: {from:ddd dd MMM HH:mm}–{to:HH:mm}";
            });
            result.ForeColor = Color.FromArgb(19, 111, 86);
            result.Text = "DIARY CLEAR — Proposed times, NOT NHS availability:\r\n" +
                          string.Join("\r\n", lines) +
                          "\r\nOpen the NHS site to book and obtain separate confirmation for each person.";
            Log("PASS", "FreeBusy query completed with no collisions; NHS booking was not attempted.");
            SetStatus("Calendar clear; NHS availability has NOT been verified.");
        }
        catch (Exception e)
        {
            result.ForeColor = Color.DarkRed;
            result.Text = "BLOCKED: calendar was unavailable, a conflict was found or a time was invalid. " +
                "No appointment has been booked. Check your calendar setup and the diagnostics tab.";
            // Only known, non-sensitive error types are logged; provider messages and credentials are withheld.
            var kind = e is ArgumentException ? "invalid proposed time" :
                       e is InvalidOperationException ? "calendar unavailable or conflict" :
                       "calendar query failure";
            Log("FAIL", "Booking proposal blocked: " + kind + ".");
            SetStatus("Booking proposal blocked — no NHS submission.");
        }
    }

    private void OpenNhs()
    {
        if (clinic.SelectedIndex < 0 || clinic.SelectedIndex >= currentClinics.Count)
            throw new InvalidOperationException("No NHS clinic is selected.");
        var selected = currentClinics[clinic.SelectedIndex];
        var url = ClinicRouting.VerifiedBookingEntry(selected.Code).ToString();
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private string SelectedRegionCode => ClinicRouting.Regions[region.SelectedIndex].Code;

    private void ApplyClinics(IReadOnlyList<ClinicRoute> choices)
    {
        var priorCode = clinic.SelectedIndex >= 0 && clinic.SelectedIndex < currentClinics.Count
            ? currentClinics[clinic.SelectedIndex].Code : null;
        currentClinics = choices;
        clinic.Items.Clear();
        clinic.Items.AddRange(choices.Select(x => x.Name).ToArray());
        var index = priorCode is null ? -1 : choices.ToList().FindIndex(
            x => string.Equals(x.Code, priorCode, StringComparison.OrdinalIgnoreCase));
        clinic.SelectedIndex = index >= 0 ? index : choices.Count > 0 ? 0 : -1;
    }

    private void RefreshClinics()
    {
        var regionCode = SelectedRegionCode;
        currentClinics = ClinicRouting.ForRegion(regionCode);
        ApplyClinics(currentClinics);
        clinicSourceStatus.Text = "Using bundled NHS clinic list; checking official NHS page…";
        result.Text = "NHS region changed. Recheck diary availability; NHS slots are not yet known.";
        Log("INFO", "NHS region selected. Checking official public clinic table.");
        _ = RefreshClinicsAsync();
    }

    private async Task RefreshClinicsAsync()
    {
        var selectedRegion = SelectedRegionCode;
        clinicSourceStatus.Text = "Checking official NHS clinic table using HTTPS (no patient details)…";
        try
        {
            var latest = await OfficialClinicDiscovery.FetchAsync(selectedRegion);
            if (IsDisposed || SelectedRegionCode != selectedRegion) return;
            ApplyClinics(latest.ConfirmedClinics);
            clinicSourceStatus.Text =
                $"Verified NHS clinic table online: {latest.ConfirmedClinics.Count} clinic(s), " +
                $"checked {latest.FetchedAt.ToLocalTime():dd MMM yyyy HH:mm}. Booking widget host confirmed. " +
                "Live appointment slots are NOT available yet.";
            Log("PASS", "Region-specific NHS clinic table and SimplyBook widget source verified.");
        }
        catch (Exception)
        {
            if (IsDisposed || SelectedRegionCode != selectedRegion) return;
            clinicSourceStatus.Text =
                "Official NHS clinic table could not be verified. " +
                "Using the bundled list; new or changed clinic names require review.";
            Log("WARN", "Official NHS clinic-page refresh unavailable or rejected. Bundled list retained.");
        }
    }

    private void PreviewRanking()
    {
        // Artificial times for diagnostic verification only. Never use the result to book.
        // Replacing these with real NHS data requires commissioning an approved provider adapter.
        try
        {
            var now = DateTimeOffset.UtcNow;
            var baseTime = now.Date.AddDays(4).AddHours(10);
            var anchor = new DateTimeOffset(baseTime, TimeSpan.Zero);
            var observations = new List<ObservedSlot>();
            var offsets = new[] { 40, 20, 30, 10, 50 };
            var chosenClinics = currentClinics;
            for (int i = 0; i < chosenClinics.Count; i++)
            {
                var route = chosenClinics[i];
                var start = anchor.AddMinutes(offsets[i]);
                observations.Add(new ObservedSlot(route.Code, $"SIM-{i}-A",
                    new TimeWindow(start, start.AddMinutes((int)minutes.Value)), now,
                    SlotEvidence.TestFixture));
                if ((PatientSelection)patientMode.SelectedIndex == PatientSelection.Both)
                    observations.Add(new ObservedSlot(route.Code, $"SIM-{i}-B",
                        new TimeWindow(start.AddMinutes((int)minutes.Value), start.AddMinutes((int)minutes.Value*2)), now,
                        SlotEvidence.TestFixture));
            }
            // Intentionally create a clash against the first clinic to demonstrate warnings.
            var busy = new Dictionary<Patient, IReadOnlyList<TimeWindow>>
            {
                [Patient.Me] = new[] { new TimeWindow(anchor.AddMinutes(10), anchor.AddMinutes(15)) },
                [Patient.Jane] = Array.Empty<TimeWindow>()
            };
            var priority = searchPriority.SelectedIndex == 0
                ? SearchPriority.SoonestAnyClinic : SearchPriority.PreferredClinic;
            var selectedCode = chosenClinics[clinic.SelectedIndex].Code;
            var proposals = SlotSearch.Rank(observations, priority, selectedCode,
                (PatientSelection)patientMode.SelectedIndex, busy,
                (int)before.Value, (int)after.Value, 0, now, SelectedRegionCode);
            var zone = AppointmentPlanner.LondonZone();
            var lines = proposals.Take(5).Select(s =>
                (s.DiaryConflict ? "CLASH" : "CLEAR") + " — " +
                ClinicRouting.Get(s.ClinicCode).Name + " — " +
                TimeZoneInfo.ConvertTime(s.Starts, zone).ToString("dd MMM HH:mm") +
                (s.Slots.Count == 2 ? " (two consecutive)" : ""));
            result.ForeColor = Color.DarkOrange;
            result.Text = "SIMULATION ONLY — not live NHS appointments!\r\n" +
                string.Join("\r\n", lines) + "\r\nReal NHS availability has NOT been checked.";
            Log("PASS", "Regional clinic ranking simulation completed; no live NHS slot query.");
        }
        catch (Exception)
        {
            Log("FAIL", "Four-clinic ranking simulation failed (no NHS transaction).");
        }
    }

    private async Task RunDiagnosticsAsync()
    {
        Log("INFO", "Beginning safe desktop diagnostics (no medical data or browser form submission).");
        Log("INFO", "Windows version: " + Environment.OSVersion.VersionString);
        Log("INFO", ".NET runtime: " + Environment.Version);
        Log("INFO", "Google tokens encrypted in DPAPI store: " + google.TokenFileCount + " file(s).");
        try
        {
            var sample = RandomNumberGenerator.GetBytes(32);
            var encrypted = ProtectedData.Protect(sample, null, DataProtectionScope.CurrentUser);
            var decoded = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            Log(sample.SequenceEqual(decoded) ? "PASS" : "FAIL", "Current-user DPAPI encryption roundtrip.");
            CryptographicOperations.ZeroMemory(sample);
            CryptographicOperations.ZeroMemory(decoded);
        }
        catch (Exception) { Log("FAIL", "Current-user DPAPI protection unavailable."); }
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(12)
        };
        try
        {
            var timer = Stopwatch.StartNew();
            using var response = await client.GetAsync(
                ClinicRouting.GetRegion(SelectedRegionCode).OfficialPage,
                HttpCompletionOption.ResponseHeadersRead, CancellationToken.None);
            timer.Stop();
            var code = (int)response.StatusCode;
            var ok = response.IsSuccessStatusCode;
            var redirect = code is >= 300 and < 400;
            var label = ok ? "PASS" : redirect ? "INFO" : "FAIL";
            Log(label, $"Selected region official NHS website HTTPS responded HTTP {code} in {timer.ElapsedMilliseconds}ms" +
                (redirect ? " (redirect; final booking page still requires browser verification)." : "."));
        }
        catch (Exception) { Log("FAIL", "Official NHS website HTTPS connection failed."); }
        try
        {
            var regionCatalog = await OfficialClinicDiscovery.FetchAsync(SelectedRegionCode);
            Log("PASS", "Live NHS clinic page and region widget match: " +
                regionCatalog.ConfirmedClinics.Count + " recognised clinics.");
        }
        catch (Exception) { Log("WARN", "Official NHS clinic-page check failed; bundled locations only."); }
        Log("INFO", "Google FreeBusy: use the setup tab to authorise each person and planner to test live calendar access.");
        Log("INFO", "NHS live slot extraction: NOT IMPLEMENTED.");
        Log("INFO", "SimplyBook provider domains are verified from the NHS website; automated browsing in CI met a verification challenge.");
        Log("INFO", "Supported SimplyBook availability APIs require a service-provider-authorised API key, which has not been supplied.");
        Log("INFO", "NHS submit / cancellation / calendar write-back: DISABLED.");
        SetStatus("Diagnostics completed; see results in Diagnostics tab.");
    }

    private async Task TestGoogleCalendarsAsync()
    {
        var window = new TimeWindow(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(7));
        var who = (PatientSelection)patientMode.SelectedIndex;
        if (who != PatientSelection.Jane)
        {
            try
            {
                var events = await google.ReadAsync(Patient.Me, meIds.Text, window, CancellationToken.None);
                Log("PASS", "Google FreeBusy query for account A completed (" + events.Count + " busy intervals).");
            }
            catch (Exception) { Log("FAIL", "Google FreeBusy query for account A failed; review consent and calendar access."); }
        }
        if (who != PatientSelection.Me)
        {
            if (!janeConsent.Checked)
            {
                Log("FAIL", "Google FreeBusy query for account B blocked: account permission not acknowledged.");
                return;
            }
            try
            {
                var events = await google.ReadAsync(Patient.Jane, janeIds.Text, window, CancellationToken.None);
                Log("PASS", "Google FreeBusy query for account B completed (" + events.Count + " busy intervals).");
            }
            catch (Exception) { Log("FAIL", "Google FreeBusy query for account B failed; review consent and calendar access."); }
        }
    }

    private void RunPlannerSelfTest()
    {
        var t = DateTimeOffset.UtcNow.AddDays(7);
        var empty = new Dictionary<Patient, IReadOnlyList<TimeWindow>>
        {
            [Patient.Me] = Array.Empty<TimeWindow>(),
            [Patient.Jane] = Array.Empty<TimeWindow>()
        };
        try
        {
            var pair = AppointmentPlanner.Check(PatientSelection.Both, Patient.Jane,
                "TEST CLINIC", t, 10, 0, 20, 20, empty);
            if (pair.Appointments.Count != 2 ||
                pair.Appointments[1].Window.Start != pair.Appointments[0].Window.End)
                throw new InvalidOperationException("Pairing failed.");
            var overlapping = new Dictionary<Patient, IReadOnlyList<TimeWindow>>(empty)
            {
                [Patient.Jane] = new[] { new TimeWindow(t, t.AddMinutes(2)) }
            };
            try
            {
                AppointmentPlanner.Check(PatientSelection.Both, Patient.Jane,
                    "TEST CLINIC", t, 10, 0, 20, 20, overlapping);
                throw new InvalidOperationException("Conflict was not rejected.");
            }
            catch (InvalidOperationException e) when (e.Message.StartsWith("Diary collision")) { }
            Log("PASS", "Offline planner: consecutive pairing and conflict blocking.");
        }
        catch (Exception) { Log("FAIL", "Offline planner regression test failed."); }
    }

    private void ExportReport()
    {
        using var dialog = new SaveFileDialog
        {
            FileName = "JNS-NHS-diagnostics.txt", Filter = "Text report (*.txt)|*.txt",
            Title = "Export sanitised technical diagnostic report"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        List<string> lines;
        lock (logLock) lines = safeLog.ToList();
        File.WriteAllLines(dialog.FileName, new[]
        {
            "JNS NHS Blood Tests — diagnostic report (no patient names, clinical records or credentials)",
            "App version: 0.4.0",
            "This application did not submit, cancel or confirm any NHS appointment.",
            ""
        }.Concat(lines), Encoding.UTF8);
        SetStatus("Sanitised diagnostics saved.");
    }

    private void Log(string statusCode, string summary)
    {
        // Never pass OAuth provider error text, calendar IDs, event details or appointment times here.
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} [{statusCode}] {summary}";
        lock (logLock) safeLog.Add(line);
        if (!IsDisposed) diagnostics.AppendText(line + Environment.NewLine);
    }

    private void SetStatus(string message) => status.Text = message;
}
