package org.openweightloss.app;

import android.app.Activity;
import android.content.Intent;
import android.graphics.SurfaceTexture;
import android.hardware.Camera;
import android.os.Bundle;
import android.view.TextureView;
import android.widget.Toast;
import com.google.zxing.*;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;

// Decode the luminance plane locally. No photos, external scanner or Play Services.
@SuppressWarnings("deprecation")
public final class ScannerActivity extends Activity implements TextureView.SurfaceTextureListener {
    private TextureView view;
    private Camera camera;
    private final QRCodeReader reader = new QRCodeReader();
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        view = new TextureView(this);
        view.setSurfaceTextureListener(this);
        setContentView(view);
        Toast.makeText(this,"Scan the QR code on your computer",Toast.LENGTH_SHORT).show();
    }
    @Override public void onSurfaceTextureAvailable(SurfaceTexture surface,int w,int h) {
        if (camera != null) return;
        try {
            camera = Camera.open();
            Camera.Parameters p = camera.getParameters();
            if (p.getSupportedFocusModes().contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE))
                p.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE);
            camera.setParameters(p);
            Camera.CameraInfo info = new Camera.CameraInfo();
            Camera.getCameraInfo(0,info);
            camera.setDisplayOrientation((info.orientation - getWindowManager().getDefaultDisplay().getRotation()*90 + 360)%360);
            camera.setPreviewTexture(surface);
            Camera.Size size = camera.getParameters().getPreviewSize();
            camera.setPreviewCallback((bytes, source) -> {
                if (camera == null || bytes == null) return;
                try {
                    LuminanceSource image = new PlanarYUVLuminanceSource(bytes,size.width,size.height,0,0,size.width,size.height,false);
                    String code = reader.decode(new BinaryBitmap(new HybridBinarizer(image))).getText();
                    source.setPreviewCallback(null);
                    setResult(RESULT_OK,new Intent().putExtra("code",code));
                    finish();
                } catch (ReaderException ignored) {} finally { reader.reset(); }
            });
            camera.startPreview();
        } catch (Exception ex) {
            Toast.makeText(this,"Could not open camera",Toast.LENGTH_LONG).show();
            finish();
        }
    }
    private void release() {
        if (camera == null) return;
        camera.setPreviewCallback(null);
        camera.release();
        camera = null;
    }
    @Override public void onSurfaceTextureSizeChanged(SurfaceTexture s,int w,int h) {}
    @Override public boolean onSurfaceTextureDestroyed(SurfaceTexture s) { release(); return true; }
    @Override public void onSurfaceTextureUpdated(SurfaceTexture s) {}
    @Override protected void onPause() { release(); super.onPause(); }
    @Override protected void onResume() {
        super.onResume();
        if (view.isAvailable()) onSurfaceTextureAvailable(view.getSurfaceTexture(),view.getWidth(),view.getHeight());
    }
}
