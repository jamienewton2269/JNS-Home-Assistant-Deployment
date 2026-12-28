package uk.co.jnsystems.nhsbooker;

import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/** Clinic listings verified on the two Mersey Care official pages on 2026-12-27.
 * Source snapshot, not a live NHS clinic-page or appointment feed.
 */
public final class ClinicRouting {
    public static final String NHS_BOOKING_PAGE = "https://www.merseycare.nhs.uk/bloodtestsouthportformby";
    public static final String SOUTH_SEFTON_BOOKING_PAGE = "https://www.merseycare.nhs.uk/bloodtestsouthsefton";
    public static final String DEFAULT_REGION = "SOUTHPORT_FORMBY";
    public static final String SOUTH_SEFTON = "SOUTH_SEFTON";
    public static final class Region {
        public final String code,name,bookingUrl,widgetHost;
        public Region(String code,String name,String url,String widget){
            this.code=code;this.name=name;this.bookingUrl=url;this.widgetHost=widget;
        }
    }
    public static final List<Region> REGIONS=Collections.unmodifiableList(Arrays.asList(
        new Region(DEFAULT_REGION,"Southport and Formby",NHS_BOOKING_PAGE,"southportandformby.simplybook.cc"),
        new Region(SOUTH_SEFTON,"South Sefton",SOUTH_SEFTON_BOOKING_PAGE,"southsefton.simplybook.cc")
    ));
    public static final class Clinic {
        public final String code,name,region;
        public Clinic(String code,String name,String region){
            this.code=code;this.name=name;this.region=region;
        }
    }
    public static final List<Clinic> ALL=Collections.unmodifiableList(Arrays.asList(
        new Clinic("FORMBY","Formby Clinic",DEFAULT_REGION),
        new Clinic("AINSDALE","Ainsdale Centre for Health and Wellbeing",DEFAULT_REGION),
        new Clinic("CHURCHTOWN","Churchtown Clinic",DEFAULT_REGION),
        new Clinic("SOUTHPORT","Southport Centre for Health and Wellbeing",DEFAULT_REGION)
    ));
    public static final List<Clinic> SEFTON_CLINICS=Collections.unmodifiableList(Arrays.asList(
        new Clinic("BOOTLE","Bootle Health Centre",SOUTH_SEFTON),
        new Clinic("MAGHULL","Maghull Health Centre",SOUTH_SEFTON),
        new Clinic("NETHERTON","Netherton Health Centre",SOUTH_SEFTON),
        new Clinic("PRINCE_STREET","Prince Street Family Health Centre",SOUTH_SEFTON),
        new Clinic("SEFTON_ROAD","Sefton Road Family Health Clinic",SOUTH_SEFTON)
    ));
    public static Region region(String code){
        for(Region r:REGIONS)if(r.code.equals(code))return r;
        throw new IllegalArgumentException("Unknown NHS area");
    }
    public static List<Clinic> forRegion(String code){
        Region r=region(code);
        return r.code.equals(SOUTH_SEFTON)?SEFTON_CLINICS:ALL;
    }
    public static Clinic get(String code){
        for(Clinic c:ALL)if(c.code.equals(code))return c;
        for(Clinic c:SEFTON_CLINICS)if(c.code.equals(code))return c;
        throw new IllegalArgumentException("Unknown NHS clinic: "+code);
    }
    public static Clinic get(String regionCode,String code){
        Clinic c=get(code);
        if(!c.region.equals(region(regionCode).code))throw new IllegalArgumentException("Clinic not in selected region");
        return c;
    }
    private ClinicRouting(){}
}
