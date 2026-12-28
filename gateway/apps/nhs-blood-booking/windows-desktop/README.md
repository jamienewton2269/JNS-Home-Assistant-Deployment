## NHS website-driven regional clinic selection (28 December 2026)

Select the **NHS service area** before selecting a clinic or searching for appointments. Both Windows and Android now repopulate clinic choices and the official NHS booking entry based on the selected area.

| Southport and Formby | South Sefton |
|---|---|
| Formby Clinic | Bootle Health Centre |
| Ainsdale Centre for Health and Wellbeing | Maghull Health Centre |
| Churchtown Clinic | Netherton Health Centre |
| Southport Centre for Health and Wellbeing | Prince Street Family Health Centre |
| | Sefton Road Family Health Clinic |

Official source pages: https://www.merseycare.nhs.uk/bloodtestsouthportformby and https://www.merseycare.nhs.uk/bloodtestsouthsefton . Both apps now **refresh the public clinic table directly over HTTPS** when an area is selected or the refresh control is used. The verified 2026-12-27 snapshots are retained as the offline fallback; a new/unknown clinic name or unexpected SimplyBook host requires operator review and is not silently trusted. A new region must have an independently verified source and directory parser before it can automatically update clinics. Do not infer booking slots from a clinic listing.

When a region changes, **soonest available** considers all clinics in that region, whereas **preferred clinic** restricts results to one named clinic and ranks non-colliding dates first. Region mixing is rejected by the core planner. Neither Android nor Windows currently has an authenticated NHS real-time availability feed or an automated NHS submission flow; all search previews remain visibly simulated.

---

## Southport/Formby four-clinic search rules (December 2026)

Mersey Care's officially published blood-test locations for this area are **Formby Clinic, Ainsdale Centre for Health and Wellbeing, Churchtown Clinic, and Southport Centre for Health and Wellbeing**. **Birkdale is not one of the four**, and Maghull belongs to a different Sefton booking route. These four clinics currently share the official entry page: https://www.merseycare.nhs.uk/bloodtestsouthportformby .

The application now exposes two priorities:

- **Soonest available (all four)**: rank provider-observed slots chronologically; keep the earliest slot visible even if it overlaps a Google Calendar event, clearly marking it as a clash.
- **Preferred clinic**: filter by the selected clinic, ranking calendar-clear slots first and then showing blocked slots for comparison. The chosen clinic is not silently substituted.
- **Me / Jane / both**: include only the selected patient calendar(s); two-person candidates require actual separate back-to-back slots at the same clinic, and both calendars must be free over the combined trip plus travel buffers.

The ranking algorithms and synthetic diagnostic preview are implemented. **A provider-approved live NHS slot discovery adapter is not yet connected.** A simulated result is NOT an available NHS appointment; no bookings are submitted. The only verified URL is the official NHS page entry, not a direct clinic time-slot API.

---

# JNS NHS Blood Tests — Windows Desktop v0.2 (diagnostic build)

Native .NET 8 WinForms desktop testing companion for the Android-first Southport & Formby NHS project. This does **not** reserve, submit, amend or cancel appointments.

## Features implemented

- Windows x64 portable self-contained executable (no local .NET install required), compiled and regression-tested in GitHub Actions.
- Patient selection: **me / Jane / both**, with choice of who goes first for paired appointments.
- Calendar collision checking via the official **Google Calendar FreeBusy API** using separate patient-authorised Google OAuth connections, optional multiple calendar IDs per patient, and a full shared-trip interval with journey buffers.
- Google OAuth tokens encrypted locally with **Windows DPAPI, CurrentUser** under `%LocalAppData%\JNS\NhsBloodTests\Tokens`. No patient IDs, Google refresh tokens, event titles, descriptions or calendar details go into the diagnostic report.
- Visual diagnostics: NHS HTTPS status/latency, OS and runtime, encrypted-token store count, DPAPI self-test, offline planner regression, Google permission and FreeBusy failures, explicit feature status.
- Sanitised diagnostic export, permission clearing, and links to the **official NHS booking page** in a separate browser.
- UK daylight-saving safety, with ambiguous and nonexistent times rejected.

## Exclusions and safety

The user **must read live NHS times from the real website and enter them into the planner**. Those times are not validated against real-time NHS availability. The NHS booking form must be filled and submitted on the actual NHS website by the user. Each appointment requires a separate confirmation; two adjacent proposals are not an atomic reservation. The diagnostics operate without accessing any NHS personal data.

Do not include an NHS number, date of birth, clinical details, browser cookies, or Google OAuth JSON in diagnostics. This prototype does not store patient data or write into calendars. Only Google busy periods are fetched.

## Google Calendar authorisation (on the Windows computer)

1. In a Google Cloud project, enable the Calendar API and configure an OAuth **Desktop** application. Download client JSON privately to the Windows device; **do not place it in GitHub, chat, or the application ZIP**.
2. In **Google Calendar setup**, select the downloaded OAuth desktop client JSON.
3. Click **Authorise my account**. Sign in via Google's browser consent flow. The requested scope is limited to `calendar.events.freebusy`.
4. For Jane, obtain her consent, tick the permission acknowledgement, click **Authorise Jane's account**, and complete her Google sign-in. Each patient keeps a separate encrypted token.
5. By default, the app queries the `primary` Google calendar of each account. List other relevant shared or secondary calendar IDs as comma-separated strings to check additional commitments. The relevant account must have permission to query those calendars. Any missing calendar or API errors cause the plan to fail closed.
6. If Google's consent screen is in **External / Testing** state, authorisation refresh tokens for calendar scopes may expire after seven days; adjust the Google Cloud application publication status where appropriate. No background OAuth service is required.

## Build

Source location: `gateway/apps/nhs-blood-booking/windows-desktop/`

Use .NET 8 SDK on a Windows computer:

```powershell
dotnet run --project PlannerTests/PlannerTests.csproj --configuration Release
dotnet publish JnsNhsDesktop/JnsNhsDesktop.csproj --configuration Release --runtime win-x64 --self-contained true --output published -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:PublishTrimmed=false
```

The GitHub Actions workflow `.github/workflows/jns-nhs-windows-desktop.yml` creates a ZIP containing `JnsNhsBloodTests.exe` and matching source archive. This is a developer-test executable and **not signed for Windows SmartScreen**. It is not installed on any user's PC by the workflow.

## Diagnostic acceptance checklist

- [ ] Compiler/PE checks pass in Windows GitHub runner.
- [ ] Offline tests cover single, paired, buffers, collisions and UK DST.
- [ ] Launch GUI on a real Windows PC; verify controls, DPI, and HTTPS probe.
- [ ] Authorise both Google accounts; confirm only FreeBusy is requested.
- [ ] Inject a test event in either person's diary and verify pairing is blocked.
- [ ] Check overlapping and touching bookings, missing permissions, and revoked credentials.
- [ ] Verify exported report contains no event titles, Google OAuth tokens, patient identifiers or calendar IDs.
- [ ] Only after NHS live form validation, consider implementing safe slot discovery or booking with explicit confirmation.

Android remains independent: `../mobile-android/`. The earlier JNS Python Playwright prototype remains undeployed and is not required to run this Windows app.
