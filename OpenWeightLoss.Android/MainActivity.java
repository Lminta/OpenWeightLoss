package org.openweightloss.app;

import android.app.Activity;
import android.os.Bundle;
import android.webkit.*;
import android.view.View;
import android.widget.FrameLayout;
import java.io.IOException;

/** Run the bundled Blazor client over a private HTTPS origin, including on first launch offline. */
public final class MainActivity extends Activity {
    private static final String HOST = "appassets.androidplatform.net";
    private WebView web;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        web = new WebView(this);
        // Pad the parent. WebView draws its document over its own padding.
        FrameLayout frame = new FrameLayout(this);
        frame.setBackgroundColor(0xffffffff);
        frame.addView(web);
        frame.setOnApplyWindowInsetsListener((v, insets) -> {
            v.setPadding(insets.getSystemWindowInsetLeft(), insets.getSystemWindowInsetTop(),
                insets.getSystemWindowInsetRight(), insets.getSystemWindowInsetBottom());
            return insets;
        });
        web.setSystemUiVisibility(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR | View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        WebSettings settings = web.getSettings();
        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(true);
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        CookieManager.getInstance().setAcceptThirdPartyCookies(web, true);
        web.setWebChromeClient(new WebChromeClient());
        web.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                return !HOST.equals(request.getUrl().getHost());
            }
            @Override public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
                if (!HOST.equals(request.getUrl().getHost())) return null;
                String path = request.getUrl().getPath();
                if (path == null || path.contains("..")) return missing();
                String file = path.equals("/") ? "index.html" : path.substring(1);
                try {
                    return new WebResourceResponse(mime(file), null, 200, "OK",
                        java.util.Collections.singletonMap("Cache-Control", "no-cache"), getAssets().open(file));
                } catch (IOException ex) { return missing(); }
            }
        });
        setContentView(frame);
        web.loadUrl("https://" + HOST + "/");
    }

    private static WebResourceResponse missing() {
        return new WebResourceResponse("text/plain","UTF-8",404,"Not Found",null,null);
    }
    private static String mime(String file) {
        if (file.endsWith(".wasm")) return "application/wasm";
        if (file.endsWith(".js") || file.endsWith(".mjs")) return "text/javascript";
        if (file.endsWith(".css")) return "text/css";
        if (file.endsWith(".json") || file.endsWith(".webmanifest")) return "application/json";
        if (file.endsWith(".html")) return "text/html";
        if (file.endsWith(".woff2")) return "font/woff2";
        if (file.endsWith(".svg")) return "image/svg+xml";
        if (file.endsWith(".png")) return "image/png";
        return "application/octet-stream";
    }
    @Override protected void onPause() {
        CookieManager.getInstance().flush();
        super.onPause();
    }
    @Override protected void onDestroy() {
        web.destroy();
        super.onDestroy();
    }
}
