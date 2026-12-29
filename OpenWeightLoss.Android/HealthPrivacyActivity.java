package org.openweightloss.app;

import android.app.Activity;
import android.os.Bundle;
import android.widget.ScrollView;
import android.widget.TextView;

public final class HealthPrivacyActivity extends Activity {
    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        setTitle("Health Connect privacy");
        ScrollView scroll = new ScrollView(this);
        TextView text = new TextView(this);
        text.setTextSize(17);
        text.setPadding(60,150,60,150);
        text.setText("OpenWeightLoss and Health Connect\n\n"+
            "You choose whether to import weight, food energy and workouts with calories burned. "+
            "We use these records to build your log and estimate changes in weight. "+
            "If enabled, we write your logged weights and food calories to Health Connect, where other authorized apps can read them. "+
            "We do not export notes or workouts.\n\n"+
            "Your plan stays in this app's local storage. Health imports are included in unencrypted backups. "+
            "Sharing the plan with a paired computer requires your approval. We do not send this information to a cloud service or advertisers.\n\n"+
            "Turn off sync in Settings, then manage permissions in Android Health Connect. "+
            "Disconnecting leaves existing entries intact. Remove imported entries in the logbook and manage previously written data in Health Connect. "+
            "Clearing app storage removes local plans and recovery copies. Delete any exported files and paired copies separately.");
        scroll.addView(text);
        setContentView(scroll);
    }
}
