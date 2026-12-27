package uk.co.jnsystems.nhsbooker;

import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/** Official Mersey Care Southport and Formby clinic registry, checked Dec 2026. */
public final class ClinicRouting {
    public static final String NHS_BOOKING_PAGE = "https://www.merseycare.nhs.uk/bloodtestsouthportformby";
    public static final class Clinic {
        public final String code;
        public final String name;
        public Clinic(String code,String name){this.code=code;this.name=name;}
    }
    public static final List<Clinic> ALL=Collections.unmodifiableList(Arrays.asList(
        new Clinic("FORMBY","Formby Clinic"),
        new Clinic("AINSDALE","Ainsdale Centre for Health and Wellbeing"),
        new Clinic("CHURCHTOWN","Churchtown Clinic"),
        new Clinic("SOUTHPORT","Southport Centre for Health and Wellbeing")
    ));
    public static Clinic get(String code){
        for(Clinic c:ALL)if(c.code.equals(code))return c;
        throw new IllegalArgumentException("Unknown NHS clinic: "+code);
    }
    private ClinicRouting(){}
}
