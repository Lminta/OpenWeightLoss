package org.openweightloss.app;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.*;

/** Two fixed endpoints. No filesystem access, cookies, arbitrary routes or persistent connections. */
final class LocalListener implements Closeable {
    interface Handler { String exchange(String packet) throws Exception; }
    private final ServerSocket server;
    private final ThreadPoolExecutor workers = new ThreadPoolExecutor(0, 4, 10, TimeUnit.SECONDS,
        new SynchronousQueue<Runnable>());
    private final String origin, bridge;
    private final Handler handler;

    LocalListener(InetAddress address, String origin, String html, Handler handler) throws IOException {
        if (!origin.matches("https://[A-Za-z0-9.-]+(:[0-9]+)?|http://(localhost|127\\.0\\.0\\.1)(:[0-9]+)?"))
            throw new IOException("Invalid browser origin");
        this.origin = origin;
        this.bridge = html.replace("ORIGIN_PLACEHOLDER", origin);
        this.handler = handler;
        server = new ServerSocket(42761, 4, address);
        new Thread(this::listen, "owl-accept").start();
    }
    private void listen() {
        while (!server.isClosed()) {
            try {
                Socket client = server.accept();
                try { workers.execute(() -> serve(client)); }
                catch (RejectedExecutionException full) { client.close(); }
            } catch (IOException stopped) { break; }
        }
    }
    private void serve(Socket client) {
        try (Socket socket = client) {
            socket.setSoTimeout(6000);
            BufferedInputStream in = new BufferedInputStream(socket.getInputStream());
            StringBuilder head = new StringBuilder();
            int suffix = 0;
            while (suffix != 0x0d0a0d0a) {
                int next = in.read();
                if (next < 0 || head.length() >= 8192) return;
                suffix = suffix << 8 | next;
                head.append((char)next);
            }
            String[] lines = head.toString().split("\\r\\n");
            boolean page = lines[0].equals("GET /bridge HTTP/1.1");
            boolean options = lines[0].equals("OPTIONS /exchange HTTP/1.1");
            if (!page && !options && !lines[0].equals("POST /exchange HTTP/1.1")) return;
            int length = -1;
            String from = "", host = "";
            for (String line : lines) {
                int pos = line.indexOf(':');
                if (pos < 0) continue;
                String name = line.substring(0,pos), value = line.substring(pos+1).trim();
                if (name.equalsIgnoreCase("Content-Length")) length = Integer.parseInt(value);
                if (name.equalsIgnoreCase("Origin")) from = value;
                if (name.equalsIgnoreCase("Host")) host = value;
                if (name.equalsIgnoreCase("Transfer-Encoding")) return;
            }
            String result;
            if (page) result = bridge;
            else {
                if (!from.equals(origin) && !from.equals("http://" + host)) return;
                if (options) result = "";
                else {
                    if (length < 0 || length > 8*1024*1024) return;
                    byte[] body = new byte[length];
                    new DataInputStream(in).readFully(body);
                    result = handler.exchange(new String(body, StandardCharsets.US_ASCII));
                    if (result == null) return;
                }
            }
            byte[] bytes = result.getBytes(StandardCharsets.UTF_8);
            String headers = "HTTP/1.1 200 OK\r\nCache-Control: no-store\r\nConnection: close\r\n" +
                "Access-Control-Allow-Origin: " + origin + "\r\nAccess-Control-Allow-Methods: POST\r\n" +
                "Access-Control-Allow-Headers: content-type\r\nAccess-Control-Allow-Private-Network: true\r\n" +
                "X-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nContent-Type: " +
                (page ? "text/html" : "text/plain") + "; charset=utf-8\r\nContent-Length: " + bytes.length + "\r\n\r\n";
            socket.getOutputStream().write(headers.getBytes(StandardCharsets.US_ASCII));
            socket.getOutputStream().write(bytes);
        } catch (Exception ignored) { /* Drop invalid or interrupted requests without logging user data. */ }
    }
    public void close() {
        try { server.close(); } catch (IOException ignored) {}
        workers.shutdownNow();
    }
}
