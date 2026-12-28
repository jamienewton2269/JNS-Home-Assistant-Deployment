package uk.co.jnsystems.nhsbooker;

import java.time.*;
import java.util.*;

/** Ranking engine only. NHS live appointment discovery is not implemented. */
public final class SlotSearch {
    public enum Priority { SOONEST_ALL_FOUR, PREFERRED_CLINIC }
    public enum Source { TEST_ONLY, OBSERVED_FROM_PROVIDER }
    public static final class Slot {
        public final String clinicCode, id;
        public final AppointmentPlanner.Interval time;
        public final Instant observedAt;
        public final Source source;
        public Slot(String clinicCode,String id,AppointmentPlanner.Interval time,Instant observedAt,Source source){
            this.clinicCode=clinicCode;this.id=id;this.time=time;this.observedAt=observedAt;this.source=source;
        }
    }
    public static final class Recommendation {
        public final String clinicCode;
        public final List<Slot> slots;
        public final boolean diaryClash, providerObserved;
        public Recommendation(String clinicCode,List<Slot> slots,boolean diaryClash){
            this.clinicCode=clinicCode;
            this.slots=Collections.unmodifiableList(new ArrayList<>(slots));
            this.diaryClash=diaryClash;
            this.providerObserved=slots.stream().allMatch(s->s.source==Source.OBSERVED_FROM_PROVIDER);
        }
    }
    public static List<Recommendation> rank(List<Slot> input,Priority priority,String preferredCode,
            AppointmentPlanner.Who person,Map<AppointmentPlanner.Who,List<AppointmentPlanner.Interval>> busy,
            int beforeMinutes,int afterMinutes,int maxGapMinutes,Instant now){
        return rank(input,priority,preferredCode,person,busy,beforeMinutes,afterMinutes,maxGapMinutes,
            now,ClinicRouting.DEFAULT_REGION);
    }
    public static List<Recommendation> rank(List<Slot> input,Priority priority,String preferredCode,
            AppointmentPlanner.Who person,Map<AppointmentPlanner.Who,List<AppointmentPlanner.Interval>> busy,
            int beforeMinutes,int afterMinutes,int maxGapMinutes,Instant now,String regionCode){
        if(input==null||priority==null||person==null||now==null)throw new IllegalArgumentException("Missing search parameters");
        if(beforeMinutes<0||afterMinutes<0||maxGapMinutes<0||beforeMinutes>240||afterMinutes>240||maxGapMinutes>30)
            throw new IllegalArgumentException("Invalid gap or buffers");
        ClinicRouting.region(regionCode);
        if(priority==Priority.PREFERRED_CLINIC)ClinicRouting.get(regionCode,preferredCode);
        List<AppointmentPlanner.Who> people=person==AppointmentPlanner.Who.BOTH?
                Arrays.asList(AppointmentPlanner.Who.ME,AppointmentPlanner.Who.JANE):Collections.singletonList(person);
        for(AppointmentPlanner.Who w:people)if(busy==null||!busy.containsKey(w)||busy.get(w)==null)
            throw new IllegalStateException("Calendar unavailable");
        Set<String> ids=new HashSet<>();
        List<Slot> slots=new ArrayList<>();
        for(Slot slot:input){
            if(slot==null||slot.id==null||slot.id.isEmpty()||slot.time==null||slot.observedAt==null||slot.source==null)
                throw new IllegalArgumentException("Malformed provider slot");
            ClinicRouting.get(regionCode,slot.clinicCode);
            if(slot.observedAt.isAfter(now.plusSeconds(60))||slot.observedAt.isBefore(now.minusSeconds(600)))
                throw new IllegalStateException("Availability stale");
            if(!ids.add(slot.clinicCode+":"+slot.id))throw new IllegalArgumentException("Duplicate slot");
            if(slot.time.end.isBefore(now)||slot.time.start.equals(now))continue;
            if(Duration.between(slot.time.start,slot.time.end).toMinutes()>120)
                throw new IllegalArgumentException("Invalid slot duration");
            if(priority==Priority.PREFERRED_CLINIC&&!slot.clinicCode.equals(preferredCode))continue;
            slots.add(slot);
        }
        slots.sort(Comparator.comparing(s->s.time.start));
        List<Recommendation> result=new ArrayList<>();
        for(int i=0;i<slots.size();i++){
            Slot a=slots.get(i);
            if(person!=AppointmentPlanner.Who.BOTH){
                result.add(make(a,null,people,busy,beforeMinutes,afterMinutes));
                continue;
            }
            for(int j=i+1;j<slots.size();j++){
                Slot b=slots.get(j);
                if(!a.clinicCode.equals(b.clinicCode)||!a.time.end.isAfter(a.time.start))continue;
                if(!a.time.start.atZone(AppointmentPlanner.LONDON).toLocalDate()
                     .equals(b.time.start.atZone(AppointmentPlanner.LONDON).toLocalDate()))continue;
                long seconds=Duration.between(a.time.end,b.time.start).getSeconds();
                if(seconds<0||seconds>maxGapMinutes*60L)continue;
                result.add(make(a,b,people,busy,beforeMinutes,afterMinutes));
            }
        }
        if(priority==Priority.SOONEST_ALL_FOUR)result.sort(
            Comparator.comparing((Recommendation r)->r.slots.get(0).time.start).thenComparing(r->r.clinicCode));
        else result.sort(Comparator.comparing((Recommendation r)->r.diaryClash)
            .thenComparing(r->r.slots.get(0).time.start).thenComparing(r->r.clinicCode));
        return result;
    }
    private static Recommendation make(Slot a,Slot b,List<AppointmentPlanner.Who> people,
            Map<AppointmentPlanner.Who,List<AppointmentPlanner.Interval>> busy,int before,int after){
        List<Slot> slots=b==null?Collections.singletonList(a):Arrays.asList(a,b);
        AppointmentPlanner.Interval journey=new AppointmentPlanner.Interval(
            a.time.start.minus(Duration.ofMinutes(before)),
            slots.get(slots.size()-1).time.end.plus(Duration.ofMinutes(after)));
        boolean clash=false;
        for(AppointmentPlanner.Who w:people)for(AppointmentPlanner.Interval ev:busy.get(w)){
            if(ev==null||journey.intersects(ev))clash=true;
        }
        return new Recommendation(a.clinicCode,slots,clash);
    }
    private SlotSearch(){}
}
