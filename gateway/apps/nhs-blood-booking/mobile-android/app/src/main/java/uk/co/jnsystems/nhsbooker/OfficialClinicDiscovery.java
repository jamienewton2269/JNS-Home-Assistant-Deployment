package uk.co.jnsystems.nhsbooker;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.time.Instant;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import javax.net.ssl.HttpsURLConnection;

/** Read-only public NHS clinic discovery. Never sends patient or calendar details. */
public final class OfficialClinicDiscovery {
    private static final int MAX_BYTES=800000;
    private static final int FLAGS=Pattern.CASE_INSENSITIVE|Pattern.DOTALL;
    public static final class Result {
        public final String regionCode, widgetHost;
        public final List<ClinicRouting.Clinic> clinics;
        public final Instant fetchedAt;
        Result(String regionCode,String widgetHost,List<ClinicRouting.Clinic> clinics,Instant fetchedAt) {
            this.regionCode=regionCode;this.widgetHost=widgetHost;
            this.clinics=Collections.unmodifiableList(new ArrayList<>(clinics));
            this.fetchedAt=fetchedAt;
        }
    }
    private static String expectedWidget(String region) {
        if(region.equals(ClinicRouting.DEFAULT_REGION))return "southportandformby.simplybook.cc";
        if(region.equals(ClinicRouting.SOUTH_SEFTON))return "southsefton.simplybook.cc";
        throw new IllegalArgumentException("Unknown NHS region");
    }
    private static String expectedHeading(String region) {
        if(region.equals(ClinicRouting.DEFAULT_REGION))return "Southport and Formby blood test sites";
        if(region.equals(ClinicRouting.SOUTH_SEFTON))return "Sefton blood test sites";
        throw new IllegalArgumentException("Unknown NHS region");
    }
    private static String decode(String str) {
        return str.replace("&nbsp;"," ").replace("&#160;"," ")
            .replace("&amp;","&").replace("&quot;","\"")
            .replace("&#39;","'").replace("&apos;","'")
            .replace("&lt;","<").replace("&gt;",">");
    }
    private static String plain(String html) {
        return decode(html.replaceAll("(?s)<[^>]*>"," ")).replaceAll("\\s+"," ").trim();
    }
    private static String key(String text) {
        String normalized=plain(text).replace("&"," and ").toLowerCase(Locale.ROOT);
        return normalized.replaceAll("[^\\p{L}\\p{N}]+"," ").trim();
    }
    public static Result parse(String html,String regionCode,Instant observed) {
        ClinicRouting.region(regionCode);
        if(html==null||observed==null||html.getBytes(StandardCharsets.UTF_8).length>MAX_BYTES)
            throw new IllegalArgumentException("NHS page too large or missing");
        String widget=expectedWidget(regionCode);
        if(!html.toLowerCase(Locale.ROOT).contains(widget))
            throw new IllegalStateException("The matching SimplyBook widget source is missing");
        Matcher h=Pattern.compile("<h3\\b[^>]*>(.*?)</h3>",FLAGS).matcher(html);
        int after=-1;
        while(h.find()){
            if(plain(h.group(1)).equalsIgnoreCase(expectedHeading(regionCode))){
                after=h.end();break;
            }
        }
        if(after<0)throw new IllegalStateException("The NHS clinic section is missing");
        String remainder=html.substring(after,Math.min(html.length(),after+20000));
        Matcher table=Pattern.compile("<table\\b[^>]*>(.*?)</table>",FLAGS).matcher(remainder);
        if(!table.find())throw new IllegalStateException("NHS clinic table missing");
        Map<String,ClinicRouting.Clinic> known=new HashMap<>();
        for(ClinicRouting.Clinic c:ClinicRouting.forRegion(regionCode))known.put(key(c.name),c);
        Matcher cells=Pattern.compile("<td\\b[^>]*>(.*?)</td>",FLAGS).matcher(table.group(1));
        List<ClinicRouting.Clinic> found=new ArrayList<>();
        Set<String> seen=new HashSet<>();
        while(cells.find()){
            Matcher strong=Pattern.compile("<p\\b[^>]*>\\s*<strong\\b[^>]*>(.*?)</strong>",FLAGS).matcher(cells.group(1));
            if(!strong.find())continue;
            String name=plain(strong.group(1));
            if(name.length()<3||name.length()>120)throw new IllegalStateException("Invalid clinic name");
            String normalized=key(name);
            if(!seen.add(normalized))throw new IllegalStateException("Duplicate NHS clinic");
            ClinicRouting.Clinic c=known.get(normalized);
            if(c==null)throw new IllegalStateException("Unverified NHS site clinic: operator review required");
            found.add(c);
        }
        if(found.isEmpty())throw new IllegalStateException("No clinics found");
        return new Result(regionCode,widget,found,observed);
    }
    public static Result fetch(String regionCode) throws IOException {
        // Exact fixed URL supplied by the local NHS service directory, not user input.
        String url=ClinicRouting.region(regionCode).bookingUrl;
        URL endpoint=new URL(url);
        if(!endpoint.getProtocol().equals("https")||!endpoint.getHost().equals("www.merseycare.nhs.uk")
             ||endpoint.getQuery()!=null)throw new IOException("Untrusted NHS source URL");
        HttpsURLConnection conn=(HttpsURLConnection)endpoint.openConnection();
        conn.setInstanceFollowRedirects(false);
        conn.setConnectTimeout(10000);
        conn.setReadTimeout(15000);
        conn.setRequestMethod("GET");
        conn.setRequestProperty("Accept","text/html");
        conn.setRequestProperty("User-Agent","JNS-NHS-BloodTests/0.4 (public clinic directory only)");
        try{
            if(conn.getResponseCode()!=HttpURLConnection.HTTP_OK)
                throw new IOException("Official NHS server did not return HTTP 200");
            String type=conn.getContentType();
            if(type==null||!type.toLowerCase(Locale.ROOT).startsWith("text/html"))
                throw new IOException("Unexpected NHS source format");
            if(conn.getContentLengthLong()>MAX_BYTES)
                throw new IOException("NHS clinic page exceeds size limit");
            ByteArrayOutputStream bytes=new ByteArrayOutputStream();
            try(InputStream stream=conn.getInputStream()){
                byte[] buffer=new byte[8192];int n;
                while((n=stream.read(buffer))!=-1){
                    if(bytes.size()+n>MAX_BYTES)throw new IOException("NHS clinic page exceeds size limit");
                    bytes.write(buffer,0,n);
                }
            }
            return parse(new String(bytes.toByteArray(),StandardCharsets.UTF_8),regionCode,Instant.now());
        }finally{conn.disconnect();}
    }
    private OfficialClinicDiscovery(){}
}
