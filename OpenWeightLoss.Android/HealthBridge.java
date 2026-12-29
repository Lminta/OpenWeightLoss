package org.openweightloss.app;

import android.app.Activity;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.health.connect.*;
import android.health.connect.datatypes.*;
import android.health.connect.datatypes.Record;
import android.health.connect.datatypes.units.*;
import android.os.OutcomeReceiver;
import android.webkit.JavascriptInterface;
import android.webkit.WebView;
import org.json.*;
import java.nio.charset.StandardCharsets;
import java.time.*;
import java.util.*;
import java.util.concurrent.*;
import static android.health.connect.HealthPermissions.*;

/** Android 14+. Only the packaged, offline WebView receives this interface. */
public final class HealthBridge {
    private final Activity activity;
    private final WebView web;
    private final HealthConnectManager manager;
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final SharedPreferences exports;
    private final Map<String,String[]> permissions = new LinkedHashMap<>();
    private String pending;
    static final int REQUEST = 41;
    // Filter fine-grained calorie streams on the worker before crossing the WebView bridge.
    private final Map<String,List<long[]>> workouts = new HashMap<>();

    HealthBridge(Activity activity, WebView web) {
        this.activity = activity;
        this.web = web;
        manager = activity.getSystemService(HealthConnectManager.class);
        exports = activity.getSharedPreferences("health-exports",0);
        permissions.put("Weight",new String[]{READ_WEIGHT});
        permissions.put("Meal",new String[]{READ_NUTRITION});
        permissions.put("Workout",new String[]{READ_EXERCISE,READ_TOTAL_CALORIES_BURNED,READ_ACTIVE_CALORIES_BURNED});
        permissions.put("SendWeight",new String[]{WRITE_WEIGHT});
        permissions.put("SendMeal",new String[]{WRITE_NUTRITION});
        if (manager != null) web.addJavascriptInterface(this,"OwlHealth");
    }
    void close() { worker.shutdownNow(); }
    private boolean granted(String permission) {
        return activity.checkSelfPermission(permission)==PackageManager.PERMISSION_GRANTED;
    }
    @JavascriptInterface public void manage() {
        activity.runOnUiThread(() -> {
            Intent intent = new Intent(HealthConnectManager.ACTION_MANAGE_HEALTH_PERMISSIONS)
                .putExtra(Intent.EXTRA_PACKAGE_NAME,activity.getPackageName());
            try { activity.startActivity(intent); }
            catch (android.content.ActivityNotFoundException | SecurityException unavailable) {
                android.widget.Toast.makeText(activity,"Open Health Connect in Android Settings",1).show();
            }
        });
    }
    @JavascriptInterface public void sync(String request,boolean ask) {
        activity.runOnUiThread(() -> {
            if (pending != null) return;
            try {
                JSONObject options = new JSONObject(request).getJSONObject("options");
                List<String> missing = new ArrayList<>();
                for (String type : permissions.keySet()) if (options.optBoolean(type))
                    for (String name : permissions.get(type)) if (!granted(name)) missing.add(name);
                if (ask && !missing.isEmpty()) {
                    pending = request;
                    activity.requestPermissions(missing.toArray(new String[0]),REQUEST);
                } else run(request);
            } catch (Exception ex) { pending = null; finish(null); }
        });
    }
    void permissionsResult() {
        if (pending == null) return;
        String request = pending;
        pending = null;
        run(request);
    }
    private void run(String request) {
        worker.execute(() -> {
            try { finish(exchange(new JSONObject(request))); }
            catch (Exception ex) { finish(null); }
            finally { workouts.clear(); }
        });
    }
    private void finish(JSONObject data) {
        String json = data == null ? "null" : JSONObject.quote(data.toString());
        web.post(() -> web.evaluateJavascript("window.owlHealthResult?.("+json+")",null));
    }
    // Await platform callbacks on a worker only. Never commit an incomplete page set.
    private static final class Result<T> extends CompletableFuture<T> implements OutcomeReceiver<T,HealthConnectException> {
        @Override public void onResult(T value) { complete(value); }
        @Override public void onError(HealthConnectException e) { completeExceptionally(e); }
        T await() throws Exception { return get(30,TimeUnit.SECONDS); }
    }
    private JSONObject exchange(JSONObject request) throws Exception {
        workouts.clear();
        JSONObject options = request.getJSONObject("options");
        LocalDate from = LocalDate.now().minusDays(29);
        LocalDate start = LocalDate.parse(request.getString("start"));
        if (start.isAfter(from)) from = start;
        Instant now = Instant.now();
        TimeInstantRangeFilter window = new TimeInstantRangeFilter.Builder()
            .setStartTime(from.atStartOfDay(ZoneId.systemDefault()).toInstant()).setEndTime(now).build();
        JSONArray samples = new JSONArray(), read = new JSONArray();
        boolean denied = false;
        for (String type : permissions.keySet()) {
            if (!options.optBoolean(type)) continue;
            for (String name : permissions.get(type)) if (!granted(name)) denied = true;
            if (!granted(permissions.get(type)[0])) continue;
            switch (type) {
                case "Weight": read(WeightRecord.class,type,window,samples); read.put(type); break;
                case "Meal": read(NutritionRecord.class,type,window,samples); read.put(type); break;
                case "Workout":
                    if (!granted(READ_TOTAL_CALORIES_BURNED) && !granted(READ_ACTIVE_CALORIES_BURNED)) break;
                    read(ExerciseSessionRecord.class,type,window,samples);
                    if (workouts.isEmpty()) { read.put(type); break; }
                    if (granted(READ_TOTAL_CALORIES_BURNED)) read(TotalCaloriesBurnedRecord.class,"Total",window,samples);
                    if (granted(READ_ACTIVE_CALORIES_BURNED)) read(ActiveCaloriesBurnedRecord.class,"Active",window,samples);
                    read.put(type);
                    break;
            }
        }
        int sent = 0;
        if (options.optBoolean("SendWeight") && granted(WRITE_WEIGHT))
            sent += write(request,true,now,from);
        if (options.optBoolean("SendMeal") && granted(WRITE_NUTRITION))
            sent += write(request,false,now,from);
        return new JSONObject().put("From",from.toString()).put("Read",read).put("Samples",samples)
            .put("Denied",denied).put("Sent",sent);
    }

    private <T extends Record> void read(Class<T> type,String kind,TimeInstantRangeFilter range,JSONArray samples) throws Exception {
        long token = -1;
        do {
            ReadRecordsRequestUsingFilters.Builder<T> b = new ReadRecordsRequestUsingFilters.Builder<>(type);
            b.setTimeRangeFilter(range).setPageSize(500);
            if (token != -1) b.setPageToken(token);
            Result<ReadRecordsResponse<T>> result = new Result<>();
            manager.readRecords(b.build(),Runnable::run,result);
            ReadRecordsResponse<T> page = result.await();
            token = page.getNextPageToken();
            for (T record : page.getRecords()) {
                Metadata meta = record.getMetadata();
                String source = meta.getDataOrigin().getPackageName();
                if (source.equals(activity.getPackageName())) continue;
                Instant begin, end;
                double value = 0;
                String label = null;
                if (record instanceof WeightRecord) {
                    WeightRecord weight = (WeightRecord)record;
                    begin = end = weight.getTime();
                    value = weight.getWeight().getInGrams()/1000;
                } else {
                    IntervalRecord span = (IntervalRecord)record;
                    begin = span.getStartTime();
                    end = span.getEndTime();
                    if (record instanceof NutritionRecord) {
                        NutritionRecord meal = (NutritionRecord)record;
                        if (meal.getEnergy()==null) continue;
                        value = meal.getEnergy().getInCalories()/1000;
                        label = meal.getMealName();
                    } else if (record instanceof ExerciseSessionRecord) {
                        if (end.isAfter(Instant.now())) continue;
                        workouts.computeIfAbsent(source,k -> new ArrayList<>())
                            .add(new long[]{begin.toEpochMilli(),end.toEpochMilli()});
                        CharSequence title = ((ExerciseSessionRecord)record).getTitle();
                        if (title != null) label = title.toString();
                    } else if (record instanceof ActiveCaloriesBurnedRecord)
                        value = ((ActiveCaloriesBurnedRecord)record).getEnergy().getInCalories()/1000;
                    else value = ((TotalCaloriesBurnedRecord)record).getEnergy().getInCalories()/1000;
                }
                if (kind.equals("Active") || kind.equals("Total")) {
                    List<long[]> sessions = workouts.get(source);
                    if (sessions == null) continue;
                    boolean inside = false;
                    for (long[] span : sessions) {
                        if (begin.toEpochMilli() >= span[0] && end.toEpochMilli() <= span[1]) {
                            inside = true;
                            break;
                        }
                    }
                    if (!inside) continue;
                }
                LocalDateTime local = LocalDateTime.ofInstant(begin,ZoneId.systemDefault());
                UUID id = UUID.nameUUIDFromBytes((source+":"+kind+":"+meta.getId()).getBytes(StandardCharsets.UTF_8));
                samples.put(new JSONObject().put("Id",id.toString()).put("Source",source).put("Kind",kind)
                    .put("Start",begin.toEpochMilli()).put("End",end.toEpochMilli())
                    .put("Date",local.toLocalDate().toString()).put("Time",local.toLocalTime().withNano(0).format(java.time.format.DateTimeFormatter.ISO_LOCAL_TIME))
                    .put("Value",value).put("Label",label));
            }
        } while (token != -1);
    }

    private int write(JSONObject request,boolean weight,Instant now,LocalDate from) throws Exception {
        List<Record> inserts = new ArrayList<>();
        List<RecordIdFilter> deletes = new ArrayList<>();
        SharedPreferences.Editor changes = exports.edit();
        String prefix = weight ? "weight-" : "meal-";
        Class<? extends Record> type = weight ? WeightRecord.class : NutritionRecord.class;
        JSONArray entries = request.getJSONArray("entries");
        for (int i=0;i<entries.length();i++) {
            JSONObject row = entries.getJSONObject(i);
            String key = prefix+row.getString("Id");
            String field = weight ? "Weight" : "Calories";
            if (row.isNull(field)) {
                if (exports.contains(key)) {
                    deletes.add(RecordIdFilter.fromClientRecordId(type,key));
                    changes.remove(key);
                }
                continue;
            }
            LocalDate date = LocalDate.parse(row.getString("Date"));
            if (date.isBefore(from)) continue;
            Instant time = date.atTime(LocalTime.parse(row.getString("Time"))).atZone(ZoneId.systemDefault()).toInstant();
            if (time.isAfter(now)) continue;
            double amount = row.getDouble(field);
            String fingerprint = time.toEpochMilli()+":"+amount;
            if (fingerprint.equals(exports.getString(key,null))) continue;
            Metadata meta = new Metadata.Builder().setClientRecordId(key).setClientRecordVersion(now.toEpochMilli())
                .setDevice(new Device.Builder().setType(Device.DEVICE_TYPE_PHONE).build())
                .setRecordingMethod(Metadata.RECORDING_METHOD_MANUAL_ENTRY).build();
            if (weight) inserts.add(new WeightRecord.Builder(meta,time,Mass.fromGrams(amount*1000)).build());
            else inserts.add(new NutritionRecord.Builder(meta,time,time.plusSeconds(1))
                .setEnergy(Energy.fromCalories(amount*1000)).build());
            changes.putString(key,fingerprint);
        }
        JSONArray removed = request.getJSONArray("deleted");
        for (int i=0;i<removed.length();i++) {
            String key = prefix+removed.getString(i);
            if (!exports.contains(key)) continue;
            deletes.add(RecordIdFilter.fromClientRecordId(type,key));
            changes.remove(key);
        }
        for (int i=0;i<inserts.size();i+=100) {
            Result<InsertRecordsResponse> result = new Result<>();
            manager.insertRecords(new ArrayList<>(inserts.subList(i,Math.min(inserts.size(),i+100))),Runnable::run,result);
            result.await();
        }
        for (int i=0;i<deletes.size();i+=100) {
            Result<Void> result = new Result<>();
            manager.deleteRecords(new ArrayList<>(deletes.subList(i,Math.min(deletes.size(),i+100))),Runnable::run,result);
            result.await();
        }
        changes.apply();
        return inserts.size()+deletes.size();
    }
}
