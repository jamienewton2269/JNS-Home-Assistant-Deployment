"""Passive public NHS booking-widget inspection; no personal data, clicks or submissions."""
from __future__ import annotations
from collections import Counter
from urllib.parse import urlsplit
from playwright.sync_api import sync_playwright

PUBLIC = (
    ("Southport and Formby","https://www.merseycare.nhs.uk/bloodtestsouthportformby",
     "southportandformby.simplybook.cc"),
    ("South Sefton","https://www.merseycare.nhs.uk/bloodtestsouthsefton",
     "southsefton.simplybook.cc")
)

with sync_playwright() as playwright:
    browser = playwright.chromium.launch(headless=True)
    try:
        for name,url,expected in PUBLIC:
            context = browser.new_context(ignore_https_errors=False,
                accept_downloads=False, service_workers="block")
            page = context.new_page()
            calls = Counter()
            def capture(request):
                if request.method != "GET": return
                parsed=urlsplit(request.url)
                if parsed.hostname and parsed.hostname.endswith(".simplybook.cc"):
                    # URL query, tokens, form values, headers and response bodies never logged.
                    calls[(parsed.hostname,parsed.path[:90])]+=1
            page.on("request",capture)
            print("PUBLIC_REGION",name)
            try:
                page.goto(url,wait_until="domcontentloaded",timeout=35000)
                page.wait_for_timeout(7500)
                print("PUBLIC_PAGE_TITLE",page.title()[:100])
                for frame in page.frames:
                    parsed=urlsplit(frame.url)
                    if not (parsed.hostname and parsed.hostname.endswith(".simplybook.cc")):
                        continue
                    print("BOOKING_IFRAME",parsed.hostname,parsed.path[:90])
                    try:
                        controls=frame.locator("select, button, input").count()
                        print("BOOKING_PUBLIC_CONTROL_COUNT",controls)
                        text=frame.locator("body").inner_text(timeout=2000)
                        print("BOOKING_PUBLIC_VISIBLE_TEXT", " ".join(text.split())[:800])
                        print("BOOKING_PUBLIC_SELECT_COUNT",frame.locator("select").count())
                    except Exception:
                        print("BOOKING_FRAME_NOT_READABLE")
                print("PUBLIC_GET_ENDPOINT_PATHS",str(sorted(calls.items()))[:2300])
                if not any(urlsplit(f.url).hostname==expected for f in page.frames):
                    print("EXPECTED_PROVIDER_FRAME_MISSING",expected)
            except Exception as e:
                print("PASSIVE_WIDGET_VIEW_ERROR",name,type(e).__name__)
            finally:
                context.close()
    finally:
        browser.close()
