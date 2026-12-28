package uk.co.jnsystems.nhsbooker;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.app.DatePickerDialog;
import android.app.TimePickerDialog;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.os.Bundle;
import android.provider.CalendarContract;
import android.net.Uri;
import android.view.View;
import android.widget.*;
import java.time.*;
import java.time.format.DateTimeFormatter;
import java.util.*;

/** JNS mobile companion: checks local Google calendars; bookings remain on the real NHS website. */
public class MainActivity extends Activity {
    private static final String NHS = ClinicRouting.NHS_BOOKING_PAGE;
    private static final String[] CLINICS =
        ClinicRouting.ALL.stream().map(c->c.name).toArray(String[]::new);
    private static final int PERMISSION = 401;
    private final int COLOR = Color.rgb(106, 225, 212);
    private SharedPreferences saved;
    private AppointmentPlanner.Who pending;
    private Spinner who, first, clinic, searchMode, region;
    private List<ClinicRouting.Clinic> activeClinics = ClinicRouting.ALL;
    private TextView clinicSource;
    private int clinicRefreshGeneration = 0;
    private EditText duration, gap, before, after;
    private CheckBox confirmMe, confirmJane;
    private TextView result, myCalendars, janeCalendars;
    private Button dateButton, timeButton;
    private LocalDate date = LocalDate.now(AppointmentPlanner.LONDON).plusDays(1);
    private LocalTime time = LocalTime.of(9,0);
    private AppointmentPlanner.Plan checked;
    private int generation = 0;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        saved = getSharedPreferences("calendar-selection", MODE_PRIVATE);
        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(Color.rgb(10,22,38));
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(1);
        root.setPadding(25,30,25,40);
        scroll.addView(root); setContentView(scroll);
        text(root,"JNS / HEALTH",16, COLOR);
        text(root,"NHS blood test booking",26,Color.WHITE);
        text(root,"Mersey Care regional NHS booking · NHS confirmation required",14,Color.LTGRAY);

        text(root,"1. Who needs an appointment?",19,Color.WHITE);
        who = spinner(root,new String[]{"Just me","Just Jane","Both · consecutive appointments"});
        first = spinner(root,new String[]{"Me first","Jane first"});
        text(root,"2. Which Google calendars count as busy?",19,Color.WHITE);
        button(root,"Select my Google calendars", ()->pick(AppointmentPlanner.Who.ME));
        myCalendars=text(root,"My calendars: none selected",13,Color.LTGRAY);
        button(root,"Select Jane's authorised Google calendars",()->pick(AppointmentPlanner.Who.JANE));
        janeCalendars=text(root,"Jane's calendars: none selected",13,Color.LTGRAY);

        text(root,"3. Choose NHS region, search priority and location",19,Color.WHITE);
        region = spinner(root,ClinicRouting.REGIONS.stream().map(r->r.name).toArray(String[]::new));
        searchMode = spinner(root,new String[]{
            "Soonest available — all clinics in selected region",
            "Preferred clinic — non-clashing times first"
        });
        clinic = spinner(root, CLINICS);
        clinicSource = text(root,"Using verified bundled clinic list; NHS web refresh pending.",13,Color.LTGRAY);
        button(root,"Refresh clinics from official NHS website",this::refreshClinicList);
        text(root,"Only clinic names are downloaded, never patient or calendar data. Live NHS appointment times remain unavailable.",13,Color.LTGRAY);
        text(root,"Real NHS availability is not yet connected. The search preview uses simulated test data.",13,Color.LTGRAY);
        button(root,"Preview regional ranking (SIMULATED)",this::previewRanking);
        text(root,"4. Enter actual times shown on the NHS booking page",19,Color.WHITE);
        dateButton=button(root,"Date", ()->new DatePickerDialog(this,(v,y,m,d)->{
            date=LocalDate.of(y,m+1,d); dates(); invalidate();
        },date.getYear(),date.getMonthValue()-1,date.getDayOfMonth()).show());
        timeButton=button(root,"Time", ()->new TimePickerDialog(this,(v,h,m)->{
            time=LocalTime.of(h,m); dates(); invalidate();
        },time.getHour(),time.getMinute(),true).show());
        dates();
        duration=num(root,"Appointment length (minutes)",10);
        gap=num(root,"Minutes between appointments (0 for consecutive)",0);
        before=num(root,"Travel/preparation before (minutes)",20);
        after=num(root,"Travel afterwards (minutes)",20);
        button(root,"Open official NHS booking website",()->{
            try { startActivity(new Intent(Intent.ACTION_VIEW,
                Uri.parse(ClinicRouting.REGIONS.get(region.getSelectedItemPosition()).bookingUrl))); }
            catch(ActivityNotFoundException e) { alert("A browser is required"); }
        });

        text(root,"5. Check diary conflicts",19,Color.WHITE);
        button(root,"Check these proposed times",this::check);
        result=text(root,"NHS slot availability has not been checked.",15,Color.LTGRAY);
        text(root,"A clear calendar does not mean NHS slots are available. Check both NHS slots and confirmations yourself.",13,Color.LTGRAY);

        text(root,"6. Add an appointment only after NHS confirmation",19,Color.WHITE);
        confirmMe=new CheckBox(this); confirmMe.setText("I received my NHS confirmation");
        root.addView(confirmMe);
        confirmJane=new CheckBox(this); confirmJane.setText("Jane received NHS confirmation");
        root.addView(confirmJane);
        button(root,"Add my confirmed appointment",()->add(AppointmentPlanner.Who.ME));
        button(root,"Add Jane's confirmed appointment",()->add(AppointmentPlanner.Who.JANE));
        text(root,"This opens a calendar draft, which you must review and save in the correct Google calendar.",13,Color.LTGRAY);
        updateSelection();
        who.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener(){
            public void onNothingSelected(AdapterView<?> p) {}
            public void onItemSelected(AdapterView<?> p, View v,int i,long id){invalidate();}
        });
        region.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener(){
            public void onNothingSelected(AdapterView<?> p) {}
            public void onItemSelected(AdapterView<?> p,View v,int i,long id){
                String code=ClinicRouting.REGIONS.get(i).code;
                List<ClinicRouting.Clinic> allowed=ClinicRouting.forRegion(code);
                showClinicChoices(allowed);
                clinicSource.setText("Using bundled clinic list; checking official NHS website…");
                invalidate();
                refreshClinicList();
            }
        });
        for(Spinner spinner : new Spinner[]{first,clinic,searchMode}) {
            spinner.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener(){
                public void onNothingSelected(AdapterView<?> p) {}
                public void onItemSelected(AdapterView<?> p,View v,int i,long id){invalidate();}
            });
        }
    }
    private TextView text(LinearLayout parent,String value,int size,int color){
        TextView v=new TextView(this);v.setText(value);v.setTextSize(size);v.setTextColor(color);
        v.setPadding(0,12,0,13);parent.addView(v);return v;
    }
    private Button button(LinearLayout parent,String value,Runnable cb){
        Button b=new Button(this);b.setAllCaps(false);b.setText(value);parent.addView(b);
        b.setOnClickListener(v->cb.run());return b;
    }
    private Spinner spinner(LinearLayout parent,String[] options){
        Spinner s=new Spinner(this);
        s.setAdapter(new ArrayAdapter<String>(this,android.R.layout.simple_spinner_dropdown_item,options));
        parent.addView(s);return s;
    }
    private EditText num(LinearLayout parent,String label,int initial){
        text(parent,label,13,Color.LTGRAY);
        EditText e=new EditText(this);
        e.setInputType(android.text.InputType.TYPE_CLASS_NUMBER);
        e.setSingleLine(true);e.setText(String.valueOf(initial));parent.addView(e);
        e.addTextChangedListener(new android.text.TextWatcher(){
            public void beforeTextChanged(CharSequence s,int st,int c,int a){}
            public void onTextChanged(CharSequence s,int st,int b,int c){invalidate();}
            public void afterTextChanged(android.text.Editable e){}
        });
        return e;
    }
    private void dates(){
        dateButton.setText("Appointment date: "+date);
        timeButton.setText("First NHS slot: "+time.format(DateTimeFormatter.ofPattern("HH:mm")));
    }
    private AppointmentPlanner.Who patient(){
        int i=who.getSelectedItemPosition();
        return i==0?AppointmentPlanner.Who.ME:i==1?AppointmentPlanner.Who.JANE:AppointmentPlanner.Who.BOTH;
    }
    private void invalidate(){
        checked=null;generation++;
        if(result!=null)result.setText("Not checked — repeat the calendar check before proceeding.");
        if(confirmMe!=null)confirmMe.setChecked(false);
        if(confirmJane!=null)confirmJane.setChecked(false);
        updateSelection();
    }
    private void updateSelection(){
        if(myCalendars!=null) myCalendars.setText("My calendars selected: "+selected(AppointmentPlanner.Who.ME).size());
        if(janeCalendars!=null) janeCalendars.setText("Jane's calendars selected: "+selected(AppointmentPlanner.Who.JANE).size());
    }
    private Set<Long> selected(AppointmentPlanner.Who w){
        Set<Long> ids=new HashSet<>();
        for(String x:saved.getStringSet("calendars."+w.name(),Collections.emptySet())){
            try{ids.add(Long.parseLong(x));}catch(NumberFormatException ignored){}
        }
        return ids;
    }
    private void pick(AppointmentPlanner.Who w){
        if(checkSelfPermission(Manifest.permission.READ_CALENDAR)!=PackageManager.PERMISSION_GRANTED){
            pending=w;requestPermissions(new String[]{Manifest.permission.READ_CALENDAR},PERMISSION);return;
        }
        try{
            List<PhoneCalendars.GoogleCalendar> all=PhoneCalendars.available(this);
            if(all.isEmpty()){alert("No visible, synced Google calendars found. Enable Google Calendar sync.");return;}
            String[] titles=new String[all.size()];boolean[] checked=new boolean[all.size()];
            Set<Long> old=selected(w);
            for(int i=0;i<all.size();i++){titles[i]=all.get(i).display;checked[i]=old.contains(all.get(i).id);}
            new AlertDialog.Builder(this).setTitle(w==AppointmentPlanner.Who.ME?"My calendars":"Jane's authorised calendars")
                .setMultiChoiceItems(titles,checked,(dlg,index,state)->checked[index]=state)
                .setNegativeButton("Cancel",null).setPositiveButton("Save",(dlg,which)->{
                    Set<String> ids=new HashSet<>();
                    for(int i=0;i<all.size();i++)if(checked[i])ids.add(Long.toString(all.get(i).id));
                    saved.edit().putStringSet("calendars."+w.name(),ids).apply();invalidate();
                }).show();
        }catch(Exception e){alert("Google Calendar access unavailable.");}
    }
    @Override public void onRequestPermissionsResult(int request,String[] permissions,int[] grantResults){
        super.onRequestPermissionsResult(request,permissions,grantResults);
        if(request==PERMISSION){
            if(grantResults.length>0&&grantResults[0]==PackageManager.PERMISSION_GRANTED&&pending!=null)pick(pending);
            else alert("Calendar permission is required for collision checks.");
            pending=null;
        }
    }
    private int number(EditText e,int max){
        try {int n=Integer.parseInt(e.getText().toString().trim());if(n>=0&&n<=max)return n;}
        catch(NumberFormatException ignored){}
        throw new IllegalArgumentException("A timing field must be between 0 and "+max+" minutes.");
    }
    private void check(){
        try{
            if(checkSelfPermission(Manifest.permission.READ_CALENDAR)!=PackageManager.PERMISSION_GRANTED)
                throw new IllegalStateException("Allow calendar access and choose Google calendars first");
            AppointmentPlanner.Who w=patient();
            int dur=number(duration,120),g=number(gap,30),bef=number(before,240),aft=number(after,240);
            if(dur==0)throw new IllegalArgumentException("Appointment duration must be positive");
            Instant start=AppointmentPlanner.resolveLocalTime(LocalDateTime.of(date,time));
            if(!start.isAfter(Instant.now()))throw new IllegalArgumentException("Choose a future time");
            Set<Long> myIds=selected(AppointmentPlanner.Who.ME),janeIds=selected(AppointmentPlanner.Who.JANE);
            if(w!=AppointmentPlanner.Who.JANE&&myIds.isEmpty())throw new IllegalStateException("Select my calendar first");
            if(w!=AppointmentPlanner.Who.ME&&janeIds.isEmpty())throw new IllegalStateException("Select Jane's calendar first");
            if(clinic.getSelectedItemPosition()<0||clinic.getSelectedItemPosition()>=activeClinics.size())
                throw new IllegalStateException("No verified NHS clinic is selected");
            String site=activeClinics.get(clinic.getSelectedItemPosition()).name;
            AppointmentPlanner.Who firstPerson=first.getSelectedItemPosition()==0?AppointmentPlanner.Who.ME:AppointmentPlanner.Who.JANE;
            long id=++generation;result.setText("Checking Google calendars…");
            new Thread(()->{
                try{
                    int count=w==AppointmentPlanner.Who.BOTH?2:1;
                    Instant end=start.plus(Duration.ofMinutes(dur*count+(count==2?g:0)));
                    AppointmentPlanner.Interval trip=new AppointmentPlanner.Interval(start.minus(Duration.ofMinutes(bef)),end.plus(Duration.ofMinutes(aft)));
                    Map<AppointmentPlanner.Who,List<AppointmentPlanner.Interval>> busy=new HashMap<>();
                    if(w!=AppointmentPlanner.Who.JANE)busy.put(AppointmentPlanner.Who.ME,PhoneCalendars.busy(this,myIds,trip));
                    if(w!=AppointmentPlanner.Who.ME)busy.put(AppointmentPlanner.Who.JANE,PhoneCalendars.busy(this,janeIds,trip));
                    AppointmentPlanner.Plan plan=AppointmentPlanner.makePlan(w,firstPerson,site,start,dur,g,bef,aft,busy);
                    runOnUiThread(()->{
                        if(id!=generation)return;
                        checked=plan;StringBuilder msg=new StringBuilder("No diary collisions in selected synced calendars:\n");
                        for(AppointmentPlanner.Assignment a:plan.appointments)
                            msg.append(a.patient==AppointmentPlanner.Who.ME?"You":"Jane").append("  ")
                               .append(a.time.start.atZone(AppointmentPlanner.LONDON).toLocalTime())
                               .append("–").append(a.time.end.atZone(AppointmentPlanner.LONDON).toLocalTime()).append("\n");
                        msg.append("These are NOT confirmed NHS slots.");
                        result.setText(msg.toString());result.setTextColor(COLOR);
                    });
                }catch(Exception e){runOnUiThread(()->{
                    if(id!=generation)return;
                    checked=null;result.setText("Blocked: diary conflict, inaccessible calendar or invalid slot. Select another time.");
                    result.setTextColor(Color.rgb(255,180,135));
                });}
            },"jns-google-calendar-check").start();
        }catch(IllegalArgumentException|IllegalStateException e){alert(e.getMessage());}
    }
    private void showClinicChoices(List<ClinicRouting.Clinic> choices){
        String previous=clinic.getSelectedItemPosition()>=0&&clinic.getSelectedItemPosition()<activeClinics.size()?
            activeClinics.get(clinic.getSelectedItemPosition()).code:null;
        activeClinics=choices;
        String[] names=choices.stream().map(c->c.name).toArray(String[]::new);
        clinic.setAdapter(new ArrayAdapter<String>(this,
            android.R.layout.simple_spinner_dropdown_item,names));
        int index=0;
        if(previous!=null){
            for(int i=0;i<choices.size();i++)if(choices.get(i).code.equals(previous))index=i;
        }
        if(names.length>0)clinic.setSelection(index);
        invalidate();
    }
    private void refreshClinicList(){
        final int request=++clinicRefreshGeneration;
        final String code=ClinicRouting.REGIONS.get(region.getSelectedItemPosition()).code;
        clinicSource.setText("Reading NHS clinic locations over HTTPS…");
        new Thread(()->{
            try{
                OfficialClinicDiscovery.Result verified=OfficialClinicDiscovery.fetch(code);
                runOnUiThread(()->{
                    if(request!=clinicRefreshGeneration||isFinishing()||isDestroyed())return;
                    if(!ClinicRouting.REGIONS.get(region.getSelectedItemPosition()).code.equals(code))return;
                    showClinicChoices(verified.clinics);
                    clinicSource.setText("Clinic list checked directly against official NHS webpage: "+
                        verified.clinics.size()+" verified site(s)."+
                        " No live appointment availability loaded.");
                });
            }catch(Exception e){
                runOnUiThread(()->{
                    if(request!=clinicRefreshGeneration||isFinishing()||isDestroyed())return;
                    if(!ClinicRouting.REGIONS.get(region.getSelectedItemPosition()).code.equals(code))return;
                    clinicSource.setText("NHS page could not be verified. Using bundled NHS clinic list;"+
                        " any new clinic needs review.");
                });
            }
        },"jns-public-nhs-clinic-refresh").start();
    }

    private void previewRanking(){
        try{
            Instant now=Instant.now();
            // Fixed synthetic example only: never represented as NHS appointment availability.
            Instant day=now.plus(Duration.ofDays(3));
            List<SlotSearch.Slot> slots=new ArrayList<>();
            int[] offsets={30,10,20,40,50};
            String regionCode=ClinicRouting.REGIONS.get(region.getSelectedItemPosition()).code;
            List<ClinicRouting.Clinic> allowed=activeClinics;
            for(int i=0;i<allowed.size();i++){
                ClinicRouting.Clinic c=allowed.get(i);
                Instant start=day.plus(Duration.ofMinutes(offsets[i]));
                slots.add(new SlotSearch.Slot(c.code,"TEST-"+i+"A",
                    new AppointmentPlanner.Interval(start,start.plus(Duration.ofMinutes(10))),
                    now,SlotSearch.Source.TEST_ONLY));
                if(patient()==AppointmentPlanner.Who.BOTH)
                    slots.add(new SlotSearch.Slot(c.code,"TEST-"+i+"B",
                        new AppointmentPlanner.Interval(start.plus(Duration.ofMinutes(10)),
                            start.plus(Duration.ofMinutes(20))),now,SlotSearch.Source.TEST_ONLY));
            }
            Map<AppointmentPlanner.Who,List<AppointmentPlanner.Interval>> sample=new HashMap<>();
            sample.put(AppointmentPlanner.Who.ME,Arrays.asList(
                new AppointmentPlanner.Interval(day.plus(Duration.ofMinutes(10)),day.plus(Duration.ofMinutes(15)))));
            sample.put(AppointmentPlanner.Who.JANE,Collections.emptyList());
            SlotSearch.Priority priority=searchMode.getSelectedItemPosition()==0?
                SlotSearch.Priority.SOONEST_ALL_FOUR:SlotSearch.Priority.PREFERRED_CLINIC;
            String code=allowed.get(clinic.getSelectedItemPosition()).code;
            List<SlotSearch.Recommendation> output=SlotSearch.rank(slots,priority,code,patient(),
                sample,0,0,0,now,regionCode);
            StringBuilder message=new StringBuilder("SIMULATED TIMES ONLY — NOT NHS BOOKINGS\\n\\n");
            for(int i=0;i<Math.min(output.size(),5);i++){
                SlotSearch.Recommendation r=output.get(i);
                message.append(r.diaryClash?"CLASH: ":"CLEAR: ")
                    .append(ClinicRouting.get(r.clinicCode).name).append(" — ")
                    .append(r.slots.get(0).time.start.atZone(AppointmentPlanner.LONDON))
                    .append(r.slots.size()==2?" (two consecutive)":"").append("\\n");
            }
            message.append("\\nLive NHS appointment availability has not been checked.");
            alert(message.toString());
        }catch(Exception e){alert("Unable to run search simulation.");}
    }

    private void add(AppointmentPlanner.Who person){
        if(checked==null){alert("Check the proposed appointment against your diary first.");return;}
        boolean attested=(person==AppointmentPlanner.Who.ME?confirmMe:confirmJane).isChecked();
        if(!attested){alert("Only proceed after receiving this person's NHS booking confirmation.");return;}
        AppointmentPlanner.Assignment target=null;
        for(AppointmentPlanner.Assignment a:checked.appointments)if(a.patient==person)target=a;
        if(target==null){alert("This patient was not selected.");return;}
        try{
            Intent intent=new Intent(Intent.ACTION_INSERT).setData(CalendarContract.Events.CONTENT_URI)
                .putExtra(CalendarContract.Events.TITLE,"NHS blood test (confirmed)")
                .putExtra(CalendarContract.Events.EVENT_LOCATION,checked.clinic)
                .putExtra(CalendarContract.EXTRA_EVENT_BEGIN_TIME,target.time.start.toEpochMilli())
                .putExtra(CalendarContract.EXTRA_EVENT_END_TIME,target.time.end.toEpochMilli());
            startActivity(intent);
        }catch(ActivityNotFoundException e){alert("Install or enable a calendar app first.");}
    }
    private void alert(String message){
        new AlertDialog.Builder(this).setTitle("Action required").setMessage(message)
            .setPositiveButton("OK",null).show();
    }
}
