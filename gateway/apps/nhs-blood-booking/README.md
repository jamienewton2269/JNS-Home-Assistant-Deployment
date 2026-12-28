## 28 December 2026 — live public NHS clinic table verification

Both Android and Windows now download and parse the **public NHS clinic table** for the selected service area directly from the two pinned `merseycare.nhs.uk` pages. The parser validates the matching SimplyBook provider host, clinic names, and region, rejecting unknown changes and retaining the verified bundled list if the refresh fails. Both apps provide a manual refresh and also refresh after a region change. GitHub Windows CI verifies the actual current NHS pages without patient details.

Provider domains observed in NHS page scripts: `southportandformby.simplybook.cc` and `southsefton.simplybook.cc`.

**Still not implemented:** real appointment-slot extraction, medical form submission, unattended booking, or confirmation retrieval. The test search preview remains simulated. Clinic presence on a public NHS page must not be presented as live availability.

---

# NHS service-area selection (updated December 2026)

The Windows and Android companion apps now offer **Southport and Formby** (4 clinics) or **South Sefton** (5 clinics), with clinic choices and official NHS entry URLs changing to match the chosen region. The source listings were checked against Mersey Care's two public booking pages on **27 December 2026**.

The clinic lists are source-verified **bundled snapshots** for offline reliability. Automatic re-parsing of the NHS website and actual real-time slot extraction are **not yet commissioned**. No search preview may claim NHS availability without actual provider-observed slots. Region-specific clinic isolation, earliest-first ranking and preferred-clinic diary-aware ranking are tested separately. Both apps remain non-submitting.

South Sefton page: https://www.merseycare.nhs.uk/bloodtestsouthsefton
Southport/Formby page: https://www.merseycare.nhs.uk/bloodtestsouthportformby

---

# Windows diagnostic desktop build

The project now includes a [native Windows .NET 8 desktop companion](windows-desktop/README.md), alongside the [Android app](mobile-android/README.md). The Windows tool offers Google Calendar FreeBusy checks, a paired booking planner and a privacy-redacted diagnostic panel. GitHub Actions produces an installable-test ZIP with a self-contained win-x64 executable. **Neither client submits NHS bookings; official website confirmation remains mandatory.**

---

# JNS NHS blood test booking — Android-first direction (2026-10-24)

**Primary client is now the [native Android mobile application](mobile-android/README.md).** It selects me/Jane/both, checks synced phone Google Calendar events, and opens the official NHS booking page. It does NOT yet automatically reserve or submit NHS appointments. An Android-only test APK workflow is staged at `.github/workflows/jns-nhs-mobile-debug.yml` and is not an approved production release.

**The Python/Playwright service below is historical experimental backend code, not a deployed application.** Its Google OAuth configuration is not required for the Android phone app. It may later be commissioned via the established signed JNS gateway only after site-specific validation and explicit authorisation; do not install it on Proxmox solely for the Android prototype.

---

# JNS NHS Blood Test Booking — staged v0.2 (Google Calendar)

A **non-submitting** browser discovery and Google-calendar-aware appointment planner for the Mersey Care Southport and Formby NHS blood test service.

Official entry: https://www.merseycare.nhs.uk/bloodtestsouthportformby

## Implemented in source

- Choose **me**, **Jane**, or **both** on every interactive booking request (or supply `--who` for a scripted request).
- When **both** is selected: propose immediately consecutive slots, same clinic, same day, either patient ordering.
- Check **all configured Google calendars** for each selected patient, with a shared travel interval and optional before/after buffers. DST-aware Europe/London calculations.
- Use Google's FreeBusy endpoint and narrow `https://www.googleapis.com/auth/calendar.events.freebusy` permission. **No diary event titles, descriptions or attendees are requested**.
- If any relevant calendar is inaccessible, any response is partial, or a slot source is stale, **stop without booking**.
- Public NHS page Playwright discovery is isolated from any patient details; no NHS booking form is submitted.
- Patient medical details, booking credentials and token files must never be stored in GitHub.

## Not yet commissioned

This does **NOT** submit or confirm any NHS appointment. Still pending: verified NHS/SimplyBook widget inspection, a supported real-time availability adapter, a patient-data vault and separate consent, appointment approval UI, submission/confirmation logic, duplicate/partial-booking handling, Google event write-back after NHS confirmation, and the guarded JNS host deployment. There is **no** live deployment workflow or approved production container in this commit.

## Google setup (read-only)

1. Use a dedicated Google Cloud project with Google Calendar API enabled and an OAuth **Desktop** client, with an explicitly authorised user. Set the OAuth consent screen appropriately; in **External / Testing** mode Google refresh tokens normally expire after **7 days** for calendar scopes.
2. On a trusted administration workstation with a browser, prepare a **private** 0700 directory outside any Git checkout. Store the downloaded Desktop OAuth client JSON there.
3. Run once for **your** account and obtain the free/busy token, for example:

   ```sh
   mkdir -m 700 -p "$HOME/.config/jns-nhs-booking"
   python google_authorize.py --person me --client /private/oauth-client.json --output "$HOME/.config/jns-nhs-booking/me.json"
   ```

4. Jane must separately authorise her account before the service checks her private calendar. Run `--person jane` while signed in to Jane's account, writing `jane.json` to a new filename. **Alternatively**, Jane can explicitly share the necessary calendar's free/busy access with an already-authorised Google account; in that case use the same token file path but her **actual shared calendar ID**, not `primary`.
5. Transfer credential files by the **existing approved private JNS path**, NOT by GitHub or chat; keep them outside the repository, owned by the service identity and mode 0600. Never publish a credential in environment variables. Token file paths and calendar IDs may be configured in a local root-managed environment file:

   ```ini
   JNS_NHS_GOOGLE_TOKEN_ME_FILE=/run/credentials/jns-nhs/me.json
   JNS_NHS_GOOGLE_CALENDAR_IDS_ME=primary
   JNS_NHS_GOOGLE_TOKEN_JANE_FILE=/run/credentials/jns-nhs/jane.json
   JNS_NHS_GOOGLE_CALENDAR_IDS_JANE=primary
   ```

   For a person with several diaries, use a comma-separated list of all calendars holding busy commitments, e.g. `primary,shared-diary-id`. Google FreeBusy respects the calendars the authorised account can see; missing sharing permissions block the request. Configure both profiles only after consent; a booking for **me** does not require Jane's token.
6. Run discovery and unit tests in an **isolated unprivileged JNS service** with bounded resource use and browser storage. Don't install Chromium or Google credentials on HA-Primary VM902 or HA-General VM905.

   ```sh
   python -m venv .venv
   . .venv/bin/activate
   pip install -r requirements.txt
   python -m playwright install chromium
   PYTHONPATH=. python -m unittest discover -s tests -v
   python nhs_booking.py inspect
   python nhs_booking.py propose --slots /secure/verified-provider-slots.json
   ```

`propose` asks whether to search for you, Jane or both, then calculates candidate intervals against Google FreeBusy. Unattended CLI requests must specify `--who`. No Google write scopes are requested: **calendar-event creation is future work and must occur only after verified NHS confirmation, with separate authorisation**.

## Slots data contract (for future verified NHS adapter)

The `--slots` input is a short-lived internal handoff generated by a yet-to-be-built *verified* NHS provider adapter, not a file to fabricate or edit as if it were current availability:

```json
{
  "provider": "merseycare-southport-formby",
  "observed_at": "2026-11-03T09:00:00Z",
  "slots": [
    {"id":"EXAMPLE-ONLY-1","clinic":"Churchtown Clinic","start":"2026-11-05T09:00:00+00:00","end":"2026-11-05T09:10:00+00:00"},
    {"id":"EXAMPLE-ONLY-2","clinic":"Churchtown Clinic","start":"2026-11-05T09:10:00+00:00","end":"2026-11-05T09:20:00+00:00"}
  ]
}
```

This JSON is illustrative only; `observed_at` must be no more than 10 minutes old when planning. Available times must be obtained from the real NHS provider with permission and revalidated before future booking submission.

## Guarded deployment

The existing JNS GitHub repository's **signed/guarded** pathway remains authoritative. Identify the actual destination node after the low-power consolidation plan, target container, signed package schema and narrow root-owned deployment wrapper first. Apply SHA256 pinning, no-argument deployment, dry-run, backup, rollback and independent verification before enabling any service. Do not add new SSH routes or deploy directly from this feature branch.

For paired bookings, the NHS might demand two independent submissions. These cannot be atomic: when one booking succeeds and another fails, preserve the first confirmation, report the partial result and seek human approval for further action. Never cancel or rebook implicitly. Preserve separate patient permissions and avoid using screenshots or logs containing medical data.
