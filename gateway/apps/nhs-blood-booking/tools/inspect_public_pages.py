"""One-off public NHS provider-page inspection; no patient inputs or cookies."""
from __future__ import annotations
from html.parser import HTMLParser
from urllib.request import Request, build_opener, HTTPRedirectHandler
from urllib.parse import urlsplit
import re

SITES = {
    "Southport/Formby": ("https://www.merseycare.nhs.uk/bloodtestsouthportformby",
        ["Formby Clinic", "Ainsdale Centre for Health and Wellbeing",
         "Churchtown Clinic", "Southport Centre for Health"]),
    "South Sefton": ("https://www.merseycare.nhs.uk/bloodtestsouthsefton",
        ["Bootle Health Centre", "Maghull Health Centre", "Netherton Health Centre",
         "Prince Street Family Health Centre", "Sefton Road Family Health Clinic"]),
}
class NoRedirects(HTTPRedirectHandler):
    def redirect_request(self, *a, **kw):
        return None

class Structure(HTMLParser):
    def __init__(self):
        super().__init__()
        self.text=[]
        self.frames=[]
        self.links=[]
        self.context=[]
        self._stack=[]
    def handle_starttag(self, tag, attrs):
        self._stack.append(tag)
        d=dict(attrs)
        if tag in ("iframe","script") and d.get("src"):
            u=urlsplit(d["src"])
            self.frames.append((tag,u.hostname, u.path[:80]))
        if tag=="a" and d.get("href") and any(
            x in d["href"].lower() for x in ("simplybook","mybloodtest","book","phlebotomy")):
            u=urlsplit(d["href"])
            self.links.append((u.hostname,u.path[:80]))
    def handle_endtag(self, tag):
        if tag in self._stack:
            while self._stack:
                last=self._stack.pop()
                if last==tag: break
    def handle_data(self,data):
        s=" ".join(data.split())
        if s:
            self.text.append(s)
            if any(x in s.lower() for x in ("clinic","blood test sites","iframe","booking")):
                self.context.append(("/".join(self._stack[-3:]),s[:100]))

def inspect():
    client=build_opener(NoRedirects)
    for name,(url,names) in SITES.items():
        print("\nSERVICE",name, "PAGE",urlsplit(url).path)
        req=Request(url,headers={"User-Agent":"JNS-NHS-Diagnostics/0.1 (+read-only public pages)",
                                 "Accept":"text/html"})
        with client.open(req,timeout=20) as response:
            raw=response.read(800_001)
            if len(raw)>800_000:
                raise ValueError("Oversized provider page")
            if urlsplit(response.geturl()).hostname!="www.merseycare.nhs.uk":
                raise ValueError("Unexpected hostname")
            if "html" not in response.headers.get("Content-Type",""):
                raise ValueError("Unexpected content type")
        h=Structure()
        h.feed(raw.decode("utf-8",errors="replace"))
        text=" ".join(h.text)
        print("HTTP_BYTES",len(raw),"PUBLIC_NAMES_VISIBLE",
              [(n, n.lower() in text.lower()) for n in names])
        print("EMBED_SOURCE_DOMAINS",sorted(set(map(str,h.frames)))[:25])
        print("BOOKING_LINK_DOMAINS",sorted(set(map(str,h.links)))[:20])
        print("LOCATION_CONTEXT",h.context[-35:])
        # Print only the already-public section after the distinctive section heading.
        m=re.search(r'(?:Southport and Formby blood test sites|Sefton blood test sites)',text,re.I)
        if m:
            print("CLINIC_SECTION",text[m.start():m.start()+850])
        else:
            print("SECTION_HEADING_NOT_FOUND")
        # Diagnostic HTML contains only a public page excerpt, not patient data.
        raw_text=raw.decode("utf-8",errors="replace")
        for clinic_name in names[:1]:
            snippets=[m.start() for m in re.finditer(re.escape(clinic_name),raw_text,re.I)]
            print("CLINIC_HTML_MATCHES",clinic_name,len(snippets))
            if snippets:
                print("CLINIC_HTML_NEAR_END",raw_text[max(0,snippets[-1]-400):snippets[-1]+550].replace("\\n"," ")[:950])
        pos=raw_text.lower().find('blood test sites')
        if pos>=0:
            print("SITE_SECTION_HTML",raw_text[max(0,pos-100):pos+2500].replace("\\n"," ")[:2550])
    # One public, anonymous GET per verified SimplyBook host. No patient records,
    # authentication, clicks, POSTs or appointment API calls.
    for region, host in (("Southport/Formby","southportandformby.simplybook.cc"),
                         ("South Sefton","southsefton.simplybook.cc")):
        url="https://"+host+"/v2/"
        req=Request(url,headers={"User-Agent":"JNS-NHS-Diagnostics/0.1",
                                 "Accept":"text/html"})
        try:
            with client.open(req,timeout=18) as response:
                raw=response.read(400001)
                if len(raw)>400000:
                    print("BOOKING_PROVIDER",region,host,"response exceeded 400kB")
                    continue
                html=raw.decode("utf-8",errors="replace")
                title=re.search(r'<title[^>]*>(.*?)</title>',html,re.I|re.S)
                title_text=re.sub("<[^>]*>"," ",title.group(1))[:80] if title else "(none)"
                print("BOOKING_PROVIDER",region,host,"HTTP",response.status,
                      "FINAL_HOST",urlsplit(response.geturl()).hostname,"BYTES",len(raw),
                      "TITLE",title_text)
                if len(raw)<500:
                    print("BOOKING_ENTRY_PUBLIC_HTML",host,html.replace("\\n"," ").replace("\\r"," ")[:500])
                for keyword in ("service", "provider", "calendar", "iframe", "booking", "available"):
                    print("BOOKING_HTML_MARKER",host,keyword,keyword in html.lower())
        except Exception as e:
            print("BOOKING_PROVIDER_UNAVAILABLE",region,host,type(e).__name__)
if __name__=="__main__":
    inspect()
