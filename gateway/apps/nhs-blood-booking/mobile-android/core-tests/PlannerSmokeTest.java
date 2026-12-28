import java.time.*;
import java.util.*;
import uk.co.jnsystems.nhsbooker.AppointmentPlanner;
import uk.co.jnsystems.nhsbooker.ClinicRouting;
import uk.co.jnsystems.nhsbooker.SlotSearch;
import uk.co.jnsystems.nhsbooker.OfficialClinicDiscovery;
import static uk.co.jnsystems.nhsbooker.AppointmentPlanner.*;

public final class PlannerSmokeTest {
    static int assertions = 0;
    static void yes(boolean condition) { assertions++; if (!condition) throw new AssertionError("Test " + assertions + " failed"); }
    static void fails(Runnable f) {
        assertions++;
        try { f.run(); } catch (IllegalArgumentException | IllegalStateException expected) { return; }
        throw new AssertionError("Expected rejection test " + assertions);
    }
    private static String fixture(String region, String... names){
        String host=region.equals(ClinicRouting.DEFAULT_REGION)?
            "southportandformby.simplybook.cc":"southsefton.simplybook.cc";
        String heading=region.equals(ClinicRouting.DEFAULT_REGION)?
            "Southport and Formby blood test sites":"Sefton blood test sites";
        StringBuilder html=new StringBuilder("<html><script src='https://"+host+
            "/v2/widget/widget.js'></script><h3><strong>"+heading+"&nbsp;</strong></h3>"+
            "<div><table><tbody>");
        for(String name:names){
            html.append("<tr><td><p><strong>").append(name)
                .append("</strong><br/>Street<br/>PR9 0PY</p></td></tr>");
        }
        return html.append("</tbody></table></div></html>").toString();
    }
    public static void main(String[] args) {
        Instant t = Instant.parse("2026-11-03T09:00:00Z");
        Map<Who,List<Interval>> clear = Map.of(Who.ME, List.of(), Who.JANE, List.of());
        Plan me = makePlan(Who.ME, Who.ME, "Churchtown", t, 10, 0, 20, 20, clear);
        yes(me.appointments.size() == 1);
        yes(me.travelWindow.start.equals(t.minus(Duration.ofMinutes(20))));
        Plan both = makePlan(Who.BOTH, Who.JANE, "Churchtown", t, 10, 0, 20, 20, clear);
        yes(both.appointments.size() == 2);
        yes(both.appointments.get(0).patient == Who.JANE);
        yes(both.appointments.get(1).time.start.equals(t.plus(Duration.ofMinutes(10))));
        yes(both.travelWindow.end.equals(t.plus(Duration.ofMinutes(40))));
        Map<Who,List<Interval>> janeBusy = Map.of(Who.ME, List.of(), Who.JANE,
                List.of(new Interval(t.plusSeconds(1), t.plusSeconds(2))));
        fails(() -> makePlan(Who.BOTH, Who.ME, "Churchtown", t, 10, 0, 20, 20, janeBusy));
        fails(() -> makePlan(Who.BOTH, Who.ME, "Churchtown", t, 10, 0, 20, 20,
                Map.of(Who.ME, List.of())));
        Map<Who,List<Interval>> justBefore = Map.of(Who.ME,
                List.of(new Interval(t.minus(Duration.ofMinutes(45)), t.minus(Duration.ofMinutes(20)))));
        yes(makePlan(Who.ME, Who.ME, "Churchtown", t, 10, 0, 20, 20, justBefore).appointments.size() == 1);
        fails(() -> makePlan(Who.ME, Who.ME, "Churchtown", t, 10, 0, 20, 20,
                Map.of(Who.ME, List.of(new Interval(t.minus(Duration.ofMinutes(25)), t.minus(Duration.ofMinutes(19)))))));
        fails(() -> makePlan(Who.BOTH, Who.BOTH, "Churchtown", t, 10, 0, 20, 20, clear));
        fails(() -> makePlan(Who.ME, Who.ME, "Churchtown", t, 0, 0, 20, 20, clear));
        fails(() -> resolveLocalTime(LocalDateTime.of(2026, 3, 29, 1, 30)));
        fails(() -> resolveLocalTime(LocalDateTime.of(2026, 10, 25, 1, 30)));
        yes(resolveLocalTime(LocalDateTime.of(2026, 11, 3, 9, 0)).equals(t));
        yes(ClinicRouting.ALL.size()==4);
        fails(()->ClinicRouting.get("BIRKDALE"));
        fails(()->ClinicRouting.get(ClinicRouting.DEFAULT_REGION,"MAGHULL"));
        java.time.Instant observed=java.time.Instant.now();
        java.time.Instant anchor=observed.plus(java.time.Duration.ofDays(4));
        java.util.List<SlotSearch.Slot> candidates=new java.util.ArrayList<>();
        int[] offsets={30,10,20,40};
        for(int i=0;i<ClinicRouting.ALL.size();i++){
            String id=ClinicRouting.ALL.get(i).code;
            java.time.Instant firstTime=anchor.plus(java.time.Duration.ofMinutes(offsets[i]));
            candidates.add(new SlotSearch.Slot(id,id+"-a",
                new Interval(firstTime,firstTime.plus(java.time.Duration.ofMinutes(10))),
                observed,SlotSearch.Source.TEST_ONLY));
        }
        java.util.Map<Who,java.util.List<Interval>> twoDiaries=java.util.Map.of(Who.ME,java.util.List.of(),
            Who.JANE,java.util.List.of());
        var early=SlotSearch.rank(candidates,SlotSearch.Priority.SOONEST_ALL_FOUR,null,Who.ME,twoDiaries,0,0,0,observed);
        yes(early.size()==4);
        yes(early.get(0).clinicCode.equals("AINSDALE"));
        yes(!early.get(0).providerObserved);
        var preferred=SlotSearch.rank(candidates,SlotSearch.Priority.PREFERRED_CLINIC,"FORMBY",Who.ME,twoDiaries,0,0,0,observed);
        yes(preferred.size()==1&&preferred.get(0).clinicCode.equals("FORMBY"));
        java.util.Map<Who,java.util.List<Interval>> conflicting=java.util.Map.of(
            Who.ME,java.util.List.of(new Interval(anchor.plus(java.time.Duration.ofMinutes(10)),
                anchor.plus(java.time.Duration.ofMinutes(15)))));
        var withClash=SlotSearch.rank(candidates,SlotSearch.Priority.SOONEST_ALL_FOUR,null,Who.ME,conflicting,0,0,0,observed);
        yes(withClash.get(0).diaryClash);
        java.util.List<SlotSearch.Slot> pairedCandidates=new java.util.ArrayList<>();
        for(SlotSearch.Slot item:candidates){
            pairedCandidates.add(item);
            pairedCandidates.add(new SlotSearch.Slot(item.clinicCode,item.id+"-2",
                new Interval(item.time.end,item.time.end.plus(java.time.Duration.ofMinutes(10))),
                observed,SlotSearch.Source.TEST_ONLY));
        }
        var pairs=SlotSearch.rank(pairedCandidates,SlotSearch.Priority.SOONEST_ALL_FOUR,null,
            Who.BOTH,twoDiaries,0,0,0,observed);
        yes(pairs.size()==4);
        yes(pairs.get(0).slots.size()==2);
        fails(()->SlotSearch.rank(candidates,SlotSearch.Priority.SOONEST_ALL_FOUR,null,
            Who.BOTH,conflicting,0,0,0,observed));
        fails(()->SlotSearch.rank(java.util.List.of(new SlotSearch.Slot("FORMBY","old",
            new Interval(anchor,anchor.plus(java.time.Duration.ofMinutes(10))),
            observed.minus(java.time.Duration.ofMinutes(20)),SlotSearch.Source.OBSERVED_FROM_PROVIDER)),
            SlotSearch.Priority.SOONEST_ALL_FOUR,null,Who.ME,twoDiaries,0,0,0,observed));
        yes(ClinicRouting.REGIONS.size()==2);
        yes(ClinicRouting.SEFTON_CLINICS.size()==5);
        yes(ClinicRouting.forRegion(ClinicRouting.SOUTH_SEFTON).size()==5);
        fails(()->ClinicRouting.get(ClinicRouting.SOUTH_SEFTON,"FORMBY"));
        fails(()->ClinicRouting.get(ClinicRouting.DEFAULT_REGION,"MAGHULL"));
        yes(ClinicRouting.region(ClinicRouting.SOUTH_SEFTON).bookingUrl.equals(
            "https://www.merseycare.nhs.uk/bloodtestsouthsefton"));
        java.util.List<SlotSearch.Slot> seftonSlots=new java.util.ArrayList<>();
        int[] offsetsSefton={30,10,20,40,50};
        for(int i=0;i<ClinicRouting.SEFTON_CLINICS.size();i++){
            String code=ClinicRouting.SEFTON_CLINICS.get(i).code;
            java.time.Instant time=anchor.plus(java.time.Duration.ofMinutes(offsetsSefton[i]));
            seftonSlots.add(new SlotSearch.Slot(code,code+"-test",
                new Interval(time,time.plus(java.time.Duration.ofMinutes(10))),
                observed,SlotSearch.Source.TEST_ONLY));
        }
        var south=SlotSearch.rank(seftonSlots,SlotSearch.Priority.SOONEST_ALL_FOUR,
            null,Who.ME,twoDiaries,0,0,0,observed,ClinicRouting.SOUTH_SEFTON);
        yes(south.size()==5);
        yes(south.get(0).clinicCode.equals("MAGHULL"));
        var southPreferred=SlotSearch.rank(seftonSlots,SlotSearch.Priority.PREFERRED_CLINIC,
            "BOOTLE",Who.ME,twoDiaries,0,0,0,observed,ClinicRouting.SOUTH_SEFTON);
        yes(southPreferred.size()==1&&southPreferred.get(0).clinicCode.equals("BOOTLE"));
        fails(()->SlotSearch.rank(seftonSlots,SlotSearch.Priority.SOONEST_ALL_FOUR,
            null,Who.ME,twoDiaries,0,0,0,observed,ClinicRouting.DEFAULT_REGION));
        
        String southportFixture=fixture(ClinicRouting.DEFAULT_REGION,
            "Ainsdale Centre for Health and Wellbeing", "Churchtown Clinic",
            "Formby Clinic", "Southport Centre for Health &amp; Wellbeing");
        String seftonFixture=fixture(ClinicRouting.SOUTH_SEFTON,
            "Bootle Health Centre", "Maghull Health Centre", "Netherton Health Centre",
            "Prince Street Family Health Centre", "Sefton Road Family Health Clinic");
        var parsedA=OfficialClinicDiscovery.parse(southportFixture,ClinicRouting.DEFAULT_REGION,observed);
        yes(parsedA.clinics.size()==4);
        yes(parsedA.clinics.get(3).code.equals("SOUTHPORT"));
        var parsedB=OfficialClinicDiscovery.parse(seftonFixture,ClinicRouting.SOUTH_SEFTON,observed);
        yes(parsedB.clinics.size()==5);
        yes(parsedB.widgetHost.equals("southsefton.simplybook.cc"));
        var reduced=OfficialClinicDiscovery.parse(fixture(ClinicRouting.DEFAULT_REGION,"Formby Clinic"),
            ClinicRouting.DEFAULT_REGION,observed);
        yes(reduced.clinics.size()==1);
        fails(()->OfficialClinicDiscovery.parse(southportFixture.replace(
            "southportandformby.simplybook.cc","bad.simplybook.cc"),ClinicRouting.DEFAULT_REGION,observed));
        fails(()->OfficialClinicDiscovery.parse(southportFixture.replace("<table>","<div>")
            .replace("</table>","</div>"),ClinicRouting.DEFAULT_REGION,observed));
        fails(()->OfficialClinicDiscovery.parse(fixture(ClinicRouting.SOUTH_SEFTON,
            "Bootle Health Centre","Unknown Blood Clinic"),ClinicRouting.SOUTH_SEFTON,observed));
        fails(()->OfficialClinicDiscovery.parse(seftonFixture,ClinicRouting.DEFAULT_REGION,observed));
        System.out.println("PASS: " + assertions + " appointment planning, NHS public clinic parser and region safety checks");
    }
}
