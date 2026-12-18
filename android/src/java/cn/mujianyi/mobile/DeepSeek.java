package cn.mujianyi.mobile;

import org.json.JSONArray;
import org.json.JSONObject;
import java.io.*;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.function.Consumer;

/** One cancellable request. No content, credentials or history are logged. */
final class DeepSeek {
    private volatile HttpURLConnection connection;
    private volatile boolean cancelled;

    private final Profile profile;
    private final boolean study;
    DeepSeek() { this(Profile.DEFAULT); }
    DeepSeek(Profile profile) { this(profile,false); }
    DeepSeek(Profile profile,boolean study) { this.profile=profile; this.study=study; }

    static JSONObject payload(String text,String jpeg) throws Exception {
        return payload(text,jpeg,Profile.DEFAULT);
    }
    static JSONObject payload(String text,String jpeg,Profile profile) throws Exception {
        boolean image = jpeg != null;
        Object content = image ? new JSONArray()
            .put(new JSONObject().put("type","text").put("text","Translate the text in this selection."))
            .put(new JSONObject().put("type","image_url").put("image_url",
                new JSONObject().put("url","data:image/jpeg;base64," + jpeg).put("detail","high"))) : text;
        return new JSONObject()
            .put("model", "deepseek-flash")
            .put("thinking", new JSONObject().put("type","disabled"))
            .put("stream",true).put("temperature",0.1)
            .put("max_tokens", image ? 8192 : Math.max(1024, Math.min(16384, 2 * text.length() + 256)))
            .put("messages", new JSONArray()
                .put(new JSONObject().put("role","system").put("content",profile.instructions(image)))
                .put(new JSONObject().put("role","user").put("content",content)));
    }

    static JSONObject lessonPayload(String text,Profile profile) throws Exception {
        if (!Lesson.supports(profile,text)) throw new IllegalArgumentException("Unsupported selection");
        JSONObject body=payload(text,null,profile);
        body.getJSONArray("messages").getJSONObject(0).put("content",Lesson.instructions(profile));
        return body.put("response_format",new JSONObject().put("type","json_object")).put("max_tokens",2048);
    }

    void cancel() {
        cancelled = true;
        HttpURLConnection running = connection;
        if (running != null) running.disconnect();
    }

    String translate(String key, String text, String jpeg, Consumer<String> preview) throws Exception {
        JSONObject body=study ? lessonPayload(text,profile) : payload(text,jpeg,profile);
        byte[] bytes = body.toString().getBytes(StandardCharsets.UTF_8);
        HttpURLConnection http = (HttpURLConnection) new URL(
            "https://api.deepseek.com/chat/completions").openConnection();
        connection = http;
        try {
            if (cancelled) throw new InterruptedIOException();
            http.setConnectTimeout(10000);
            http.setReadTimeout(30000);
            http.setInstanceFollowRedirects(false);
            http.setRequestMethod("POST");
            http.setRequestProperty("Authorization","Bearer " + key);
            http.setRequestProperty("Content-Type","application/json");
            http.setRequestProperty("Accept","text/event-stream");
            http.setDoOutput(true);
            http.setFixedLengthStreamingMode(bytes.length);
            try (OutputStream out = http.getOutputStream()) {
                if (cancelled) throw new InterruptedIOException();
                out.write(bytes);
            }
            int status = http.getResponseCode();
            if (status != 200) throw new HttpError(status);
            try (InputStream in = http.getInputStream()) { return read(in, preview); }
        } finally { connection = null; http.disconnect(); }
    }

    String read(InputStream in, Consumer<String> preview) throws Exception {
        BufferedReader reader = new BufferedReader(new InputStreamReader(in,StandardCharsets.UTF_8));
        StringBuilder result = new StringBuilder();
        String line;
        long last = 0;
        boolean complete = false;
        while ((line = reader.readLine()) != null) {
            if (cancelled || Thread.currentThread().isInterrupted()) throw new InterruptedIOException();
            if (!line.startsWith("data:")) continue;
            String data = line.substring(5).trim();
            if (data.isEmpty()) continue;
            if ("[DONE]".equals(data)) break;
            JSONObject chunk = new JSONObject(data);
            if (chunk.has("error")) throw new IOException("stream failed");
            JSONArray choices = chunk.getJSONArray("choices");
            if (choices.length() == 0) continue;
            JSONObject part = choices.getJSONObject(0);
            JSONObject delta = part.optJSONObject("delta");
            if (delta != null && !delta.isNull("content")) {
                String fragment = delta.getString("content");
                result.append(fragment);
                if (result.length() > 65536) throw new Incomplete();
                long now = System.nanoTime();
                if (result.length() > 0 && (last == 0 || now - last >= 90000000L)) {
                    last = now;
                    preview.accept(result.toString());
                }
            }
            if (!part.isNull("finish_reason")) {
                if (!"stop".equals(part.getString("finish_reason"))) throw new Incomplete();
                complete = true;
            }
        }
        if (!complete || result.toString().trim().isEmpty()) throw new Incomplete();
        return result.toString().trim();
    }
    static final class Incomplete extends IOException { }
    static final class HttpError extends IOException {
        final int status;
        HttpError(int status) { this.status = status; }
    }
}