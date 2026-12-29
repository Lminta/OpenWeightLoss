package org.openweightloss.app;

import android.app.Activity;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.*;
import android.net.wifi.WifiManager;
import android.webkit.JavascriptInterface;
import android.webkit.WebView;
import org.json.JSONObject;
import javax.jmdns.JmDNS;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicInteger;

final class PhoneBridge {
    private final Activity activity;
    private final WebView web;
    private final ConnectivityManager networks;
    private final WifiManager.MulticastLock multicast;
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final AtomicInteger sequence = new AtomicInteger();
    private final ConcurrentMap<Integer,CompletableFuture<String>> requests = new ConcurrentHashMap<>();
    private volatile String address = "", alias, origin;
    private volatile boolean active;
    private volatile LocalListener server;
    private JmDNS mdns;
    private String export;
    private static final int CAMERA = 1, READ = 2, WRITE = 3;
    private final ConnectivityManager.NetworkCallback callback = new ConnectivityManager.NetworkCallback() {
        @Override public void onLinkPropertiesChanged(Network network, LinkProperties links) { refresh(); }
        @Override public void onLost(Network network) { refresh(); }
    };

    PhoneBridge(Activity activity, WebView web) {
        this.activity = activity;
        this.web = web;
        networks = activity.getSystemService(ConnectivityManager.class);
        multicast = activity.getApplicationContext().getSystemService(WifiManager.class).createMulticastLock("owl-sync");
        multicast.setReferenceCounted(false);
    }
    private void call(String name, String data) {
        web.post(() -> web.evaluateJavascript("window."+name+"?.("+JSONObject.quote(data)+")",null));
    }
    private String exchange(String body) throws Exception {
        if (!active || alias == null) return null;
        int id = sequence.incrementAndGet();
        CompletableFuture<String> result = new CompletableFuture<>();
        requests.put(id,result);
        try {
            web.post(() -> web.evaluateJavascript("window.owlReceive?.("+id+","+JSONObject.quote(body)+")",null));
            return result.get(9,TimeUnit.SECONDS);
        } finally { requests.remove(id); }
    }
    @JavascriptInterface public void reply(int id, String body) {
        CompletableFuture<String> req = requests.get(id);
        if (req != null) req.complete(body.isEmpty() ? null : body);
    }
    @JavascriptInterface public String address() { return address.isEmpty() ? "Waiting for Wi-Fi" : address; }
    @JavascriptInterface public void start(String name,String site) {
        if (!name.matches("owl-[0-9a-f]{16}")) return;
        origin = site;
        alias = name;
        refresh();
    }
    @JavascriptInterface public void stop() { alias = null; shutdownListener(); refresh(); }
    void resume() {
        active = true;
        networks.registerNetworkCallback(new NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI).build(),callback);
        refresh();
    }
    void pause() {
        active = false;
        networks.unregisterNetworkCallback(callback);
        shutdownListener();
        refresh();
    }
    void destroy() { worker.shutdown(); }
    private void shutdownListener() {
        LocalListener old = server;
        server = null;
        if (old != null) old.close();
        address = "";
    }
    private InetAddress wifi() {
        for (Network n : networks.getAllNetworks()) {
            NetworkCapabilities cap = networks.getNetworkCapabilities(n);
            LinkProperties links = networks.getLinkProperties(n);
            if (cap != null && links != null && cap.hasTransport(NetworkCapabilities.TRANSPORT_WIFI))
                for (LinkAddress link : links.getLinkAddresses())
                    if (link.getAddress() instanceof Inet4Address && link.getAddress().isSiteLocalAddress())
                        return link.getAddress();
        }
        return null;
    }
    private void refresh() {
        if (worker.isShutdown()) return;
        worker.execute(() -> {
            InetAddress ip = active && alias != null ? wifi() : null;
            if (server != null && ip != null && ip.getHostAddress().equals(address)) return;
            shutdownListener();
            if (mdns != null) {
                try { mdns.close(); } catch (IOException ignored) {}
                mdns = null;
            }
            if (multicast.isHeld()) multicast.release();
            call("owlAddress","");
            if (ip == null || !active || alias == null) return;
            try {
                String html = read(activity.getAssets().open("bridge.html"));
                server = new LocalListener(ip,origin,html,this::exchange);
                if (!active || alias == null) { shutdownListener(); return; }
                address = ip.getHostAddress();
                call("owlAddress","");
                multicast.acquire();
                mdns = JmDNS.create(ip,alias);
            } catch (Exception | LinkageError ex) {
                if (multicast.isHeld()) multicast.release();
                call("owlError",server == null ? "Cannot start local sync. Check Wi-Fi permissions." :
                    "Automatic discovery unavailable. Enter the phone address on your computer.");
            }
        });
    }

    @JavascriptInterface public void scan() {
        activity.runOnUiThread(() -> {
            if (activity.checkSelfPermission(android.Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED)
                activity.requestPermissions(new String[]{android.Manifest.permission.CAMERA},CAMERA);
            else activity.startActivityForResult(new Intent(activity,ScannerActivity.class),CAMERA);
        });
    }
    void permissions(int[] result) {
        if (result.length > 0 && result[0] == PackageManager.PERMISSION_GRANTED) scan();
        else call("owlError","Allow camera access to scan the computer code.");
    }
    @JavascriptInterface public void saveFile(String data) {
        activity.runOnUiThread(() -> {
            export = data;
            activity.startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                .setType("application/json").putExtra(Intent.EXTRA_TITLE,"OpenWeightLoss.json"),WRITE);
        });
    }
    @JavascriptInterface public void openFile() {
        activity.runOnUiThread(() -> activity.startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT)
            .addCategory(Intent.CATEGORY_OPENABLE).setType("application/json"),READ));
    }
    private static String read(InputStream stream) throws IOException {
        try (InputStream input = stream) {
            ByteArrayOutputStream output = new ByteArrayOutputStream();
            byte[] bytes = new byte[8192];
            int length;
            while ((length = input.read(bytes)) != -1) {
                if (output.size()+length > 4194304) throw new IOException();
                output.write(bytes,0,length);
            }
            return output.toString("UTF-8");
        }
    }
    void result(int request, Intent data) {
        String file = export;
        export = null;
        if (data == null) return;
        if (request == CAMERA) { call("owlScan",data.getStringExtra("code")); return; }
        worker.execute(() -> {
            try {
                if (request == READ) call("owlImport",read(activity.getContentResolver().openInputStream(data.getData())));
                if (request == WRITE && file != null) {
                    try (OutputStream out = activity.getContentResolver().openOutputStream(data.getData(),"wt")) {
                        out.write(file.getBytes(StandardCharsets.UTF_8));
                    }
                }
            } catch (Exception failure) { call("owlError","Cannot open backup. Check file permissions and the 4 MB size limit."); }
        });
    }
}
