package org.openweightloss.app;

import com.google.zxing.*;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;
import java.io.*;
import java.net.*;
import java.nio.file.*;
import javax.imageio.ImageIO;

// A real loopback listener with stdin/stdout replacing WebView.evaluateJavascript.
public class LocalPeer {
    public static void main(String[] args) throws Exception {
        if (args.length == 0) {
            var img = ImageIO.read(System.in);
            int w = img.getWidth(), h = img.getHeight();
            var pixels = new RGBLuminanceSource(w,h,img.getRGB(0,0,w,h,null,0,w));
            System.out.print(new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(pixels))).getText());
            return;
        }
        var input = new BufferedReader(new InputStreamReader(System.in));
        new LocalListener(InetAddress.getByName("127.0.0.1"),args[0],
            Files.readString(Path.of("OpenWeightLoss.Android/bridge.html")),packet -> {
                synchronized (input) {
                    System.out.println(packet);
                    return input.readLine();
                }
            });
        System.out.println("ready");
    }
}
