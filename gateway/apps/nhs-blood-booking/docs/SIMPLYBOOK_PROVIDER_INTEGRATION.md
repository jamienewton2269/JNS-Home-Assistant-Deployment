# Supported SimplyBook availability integration — commissioning contract

Status: **Not commissioned; no live NHS slot API call, no booking submission.**
Verified 28 December 2026 against official Mersey Care public pages and SimplyBook developer documentation.

## Regional provider mapping

| Mersey Care public page | SimplyBook widget company host |
| --- | --- |
| `https://www.merseycare.nhs.uk/bloodtestsouthportformby` | `southportandformby.simplybook.cc` |
| `https://www.merseycare.nhs.uk/bloodtestsouthsefton` | `southsefton.simplybook.cc` |

Both public NHS pages contain clinic tables and the matching `/v2/widget/widget.js` script.
The desktop app and Android app **now refresh the public clinic lists** directly from those pages over read-only HTTPS; this is **not** provider slot availability.

Anonymous GET of each SimplyBook `/v2/` returned only a minimal page in the GitHub runner.
Headless Playwright against the Mersey Care public page reached a browser verification interstitial ("Just a moment..."), so the provider booking interface was **not** inspectable. Do not bypass challenge controls.

## Supported provider API integration path

According to https://simplybook.me/en/api/developer-api, SimplyBook supports:
- `getEventList` (service catalogue), provider/location catalogue methods
- `getStartTimeMatrix(from, to, serviceId, performerId, count)` (availability)
- `book(...)` (submission — keep disabled until separately commissioned)

The documented company-user API requires an API token obtained using the booking **company's API key** via `https://user-api.simplybook.me/login`, followed by appropriate `X-Company-Login` / `X-Token` headers. A public patient login or the company name alone **does not authorise** the API.

**Genuine missing dependency:** Mersey Care/its booking-service owner must approve this integration, enable supported API access if available and supply an appropriately limited credential for each relevant company booking instance. Do not invent keys or extract hidden tokens. Do not submit patient data to GitHub or through diagnostic logs.

## Implementation and acceptance gates

1. Written service-owner permission, domain/tenant ownership and API credential scope verified. Credentials are stored in the authorised JNS secret manager, never in mobile APKs, Windows binaries, GitHub, or chat.
2. Read-only API test gets service and clinic identifiers and reconciles their display names with the official Mersey Care clinic table, rejecting ambiguous or unexpected mappings.
3. Read-only time-slot query returns real appointment time intervals with stable provider IDs, service and clinic; reject stale, duplicated or timezone-ambiguous results. Re-check availability on approval. Existing `SlotSearch` accepts 10-minute-fresh `ProviderObserved` slots, filters by region, ranks earliest or preferred clinic, checks relevant Google calendars and finds real back-to-back pairs.
4. Limited request volume, timeouts and provider errors must fail closed; show **unavailable to check**, not **no available appointments**.
5. Booking is a distinct separately authorised phase requiring patient consent, NHS patient details, user approval, and careful confirmation parsing. Treat two-person booking as non-atomic: preserve first confirmation if second fails and never silently cancel/rebook.
6. Only after real end-to-end confirmation verification may Google calendar write-back be enabled under a separate consent.
7. Commission via the signed JNS gateway with backup, rollback, secret isolation and audit. The existing experimental Python Playwright code is not deployed or authorised for bypassing provider verification.

## What is already testable without credentials

- Both region selectors and official-page clinic refresh (4 Southport/Formby; 5 South Sefton).
- Website provider-host pinning, unknown-clinic rejection and bundled offline fallback.
- Single, dual consecutive, earliest-across-region and preferred-clinic slot-ranking algorithms using explicit *simulated* observations.
- Google Calendar read-only diagnostics and local calendar collision handling.
- Windows diagnostic export without patient details, OAuth token text or NHS numbers.

These tests do not constitute a successful NHS appointment booking.
