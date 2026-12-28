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

# JNS NHS Blood Tests — Android mobile companion v0.1

Native Java Android application with **zero backend required** for the initial patient selection and calendar-checking workflow.

## Feature status

* **Me / Jane / both** selector, plus first-person order for two appointments.
* Select the visible, synced Google calendar(s) relevant to each patient on the phone using runtime `READ_CALENDAR` permission; Jane must authorise sharing her diary or sync her Google account on the device.
* Enter actual NHS-offered time(s), per-slot duration, consecutive gap, and before/after travel buffers.
* Query only selected calendars' **local busy instances** (including recurring events), not descriptions or attendees; reject a missing or inaccessible calendar, overlap, invalid time or UK daylight-saving ambiguity.
* Open the **official NHS booking website** in the device browser for manual patient data entry and submission.
* For each appointment, after NHS confirmation is received, tick the confirmation attestation to open a **draft** Google Calendar event which the user then saves themselves.
* No NHS number/date-of-birth storage, Internet access used only to retrieve public NHS clinic names; no patient or diary data uploaded, and no Google OAuth refresh tokens.

## Current limitations — this is not an unattended auto-booker

The current app does **not** scrape NHS slots or submit appointments. A date/time entered in the app must be independently verified as bookable on the official NHS website. The only proof of booking is the provider's confirmation email/text. For two people, each booking is separate and may partly succeed. The app doesn't silently create, cancel or modify NHS appointments.

The app reads Google calendars already synced to the phone; a local calendar sync delay may mean recently created events are not yet visible. Before booking, ensure Google Calendar sync has completed and select **all** calendars containing relevant busy events for each person. Multiple events and invisible calendars are not inferred as free.

## Build / debug APK

Android Studio: open this folder as a project and install Android SDK 35 when prompted. The project uses AGP 8.9.2, Gradle 8.11.1 and Java 17.

Build:
```
gradle :app:assembleDebug
```

The debug APK is `app/build/outputs/apk/debug/app-debug.apk`. The GitHub Actions workflow `.github/workflows/jns-nhs-mobile-debug.yml` can build an **unsigned-for-release, developer-test-only** APK; this must not be presented as a verified production app or deployed silently to any phone.

The Gradle wrapper properties are provided; use Android Studio's Gradle integration or an installed Gradle 8.11.1, as the Gradle wrapper JAR is not committed.

Test the pure Java planner with JDK 17+:
```
mkdir -p /tmp/jns-classes
javac -d /tmp/jns-classes app/src/main/java/uk/co/jnsystems/nhsbooker/AppointmentPlanner.java core-tests/PlannerSmokeTest.java
java -cp /tmp/jns-classes PlannerSmokeTest
```

## Safe evolution

The previous Python Playwright implementation remains **undeployed**; it could become an optional JNS-secured service for provider slot discovery or automated submissions **after** live NHS site inspection, site access approval, a proper consent UI, confirmation parsing, and transactional handling of half-completed paired bookings. It is not required to use the Android companion app.

Official Mersey Care entry: https://www.merseycare.nhs.uk/bloodtestsouthportformby. Mersey Care requires NHS booking confirmation and the blood-test request form at the appointment.
