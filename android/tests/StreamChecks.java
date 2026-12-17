package cn.mujianyi.mobile;
import org.json.JSONObject;
import org.junit.*;
import static org.junit.Assert.*;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.*;

public class StreamChecks {
    private static String sample;
    private static int status;
    private static Fake last;
    private static class Fake extends HttpURLConnection {
        final ByteArrayOutputStream request = new ByteArrayOutputStream();
        boolean released;
        Fake(URL url){super(url);}
        @Override public void disconnect(){released=true;}
        @Override public boolean usingProxy(){return false;}
        @Override public void connect(){}
        @Override public int getResponseCode(){return status;}
        @Override public OutputStream getOutputStream(){return request;}
        @Override public InputStream getInputStream(){return data(sample);}
        JSONObject body() throws Exception {return new JSONObject(request.toString("UTF-8"));}
    }
    @BeforeClass public static void offline() {
        URL.setURLStreamHandlerFactory(protocol -> "https".equals(protocol) ? new URLStreamHandler() {
            @Override protected URLConnection openConnection(URL url) {
                assertEquals("https://api.deepseek.com/chat/completions",url.toString());
                return last = new Fake(url);
            }
        } : null);
    }
    static InputStream data(String s){return new ByteArrayInputStream(s.getBytes(StandardCharsets.UTF_8));}
    private static final String FIRST = ": keep-alive\n\ndata: {\"choices\":[{\"delta\":{\"role\":\"assistant\",\"content\":null},\"finish_reason\":null}]}\n\n"
        + "data: {\"choices\":[{\"delta\":{\"content\":\"请验证\"}}]}\r\n\r\n";
    private static final String END = "data: {\"choices\":[{\"delta\":{\"content\":\"邮箱地址。\"},\"finish_reason\":\"stop\"}]}\n\ndata: {\"choices\":[]}\n\ndata: [DONE]\n\n";
    @Before public void reset() { sample=FIRST+END;status=200;last=null; }
    @Test public void textStreamReturnsFirstFragmentBeforeCompletion() throws Exception {
        ArrayList<String> progress=new ArrayList<>();
        String text="Please verify your email address.";
        assertEquals("请验证邮箱地址。",new DeepSeek().translate("test-only",text,null,progress::add));
        assertEquals("请验证",progress.get(0));
        assertTrue(last.released);
        assertFalse(last.getInstanceFollowRedirects());
        assertEquals("POST",last.getRequestMethod());
        assertTrue(last.body().getBoolean("stream"));
        assertEquals(text,last.body().getJSONArray("messages").getJSONObject(1).getString("content"));
        assertFalse(last.body().toString().contains("test-only"));
    }
    @Test public void inlineImageOnly() throws Exception {
        new DeepSeek().translate("test-only",null,"QUJD",p -> {});
        assertEquals("data:image/jpeg;base64,QUJD",last.body().getJSONArray("messages").getJSONObject(1)
            .getJSONArray("content").getJSONObject(1).getJSONObject("image_url").getString("url"));
        assertTrue(last.released);
    }
    @Test public void insufficientCreditNoBodyLeak() {
        status=402;
        DeepSeek.HttpError ex=assertThrows(DeepSeek.HttpError.class,() -> new DeepSeek().translate("test-only","abc",null,p -> {}));
        assertEquals(402,ex.status);
        assertTrue(last.released);
    }
    @Test public void truncationAndDropAreNotSuccess() {
        for(String response: new String[]{FIRST, FIRST+"data: [DONE]\n",FIRST+END.replace("stop","length"),
            FIRST+END.replace("stop","content_filter"),"data: [DONE]\n\n"}) {
            assertThrows(DeepSeek.Incomplete.class,() -> new DeepSeek().read(data(response),p -> {}));
        }
    }
    @Test public void cancelStopsNextFragment() throws Exception {
        DeepSeek d=new DeepSeek();
        assertThrows(InterruptedIOException.class,() -> d.translate("test-only","abc",null,p -> d.cancel()));
        assertTrue(last.released);
    }
    @Test public void longTextHasRoom() throws Exception {
        String s="a".repeat(8000);
        assertTrue(DeepSeek.payload(s,null).getInt("max_tokens")>=8000);
        String part="data: {\"choices\":[{\"delta\":{\"content\":\"长句\"}}]}\n\n";
        String result=new DeepSeek().read(data(part.repeat(4000)+END),p -> {});
        assertEquals(8000+"邮箱地址。".length(),result.length());
    }
}