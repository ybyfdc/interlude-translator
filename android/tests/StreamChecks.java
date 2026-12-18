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
    @Test public void languagePairsInTextAndImages() throws Exception {
        int count=0;
        for (Profile.Language to:Profile.Language.values()) {
            if (to==Profile.Language.AUTO) continue;
            for (Profile.Language from:Profile.Language.values()) {
                if (from==to) continue;
                Profile p=new Profile(from,to,Profile.Domain.GENERAL);
                for (boolean image:new boolean[]{false,true}) {
                    JSONObject request=DeepSeek.payload(image?null:"銀行",image?"QUJD":null,p);
                    String task=request.getJSONArray("messages").getJSONObject(0).getString("content");
                    assertTrue(task.startsWith("Translate into "+to.name+"."));
                    assertTrue(task.contains(from==Profile.Language.AUTO?"Detect the source":"source language is "+from.name+"."));
                    if (image) {
                        assertTrue(task.contains("unrelated labels"));
                        assertEquals("high",request.getJSONArray("messages").getJSONObject(1)
                            .getJSONArray("content").getJSONObject(1).getJSONObject("image_url").getString("detail"));
                    } else assertTrue(task.contains("isolated ambiguous"));
                }
                count++;
            }
        }
        assertEquals(1024,count);
    }
    @Test public void exactTermsRequireLanguageAndDomain() {
        Profile dev=new Profile(Profile.Language.AUTO,Profile.Language.ZH,Profile.Domain.DEV);
        assertEquals("竞态条件",dev.localTerm(" Race   Condition "));
        assertEquals("查看更新日志",dev.localTerm("View changelog"));
        assertEquals("拉取请求",dev.localTerm("Pull Requests"));
        assertNull(dev.localTerm("A race condition occurred"));
        assertNull(dev.localTerm("Stack Overflow"));
        assertNull(dev.localTerm("cooldown"));
        assertNull(Profile.DEFAULT.localTerm("debug"));
        assertNull(new Profile(Profile.Language.JA,Profile.Language.ZH,Profile.Domain.DEV).localTerm("debug"));
        assertNull(new Profile(Profile.Language.EN,Profile.Language.TW,Profile.Domain.DEV).localTerm("debug"));
        assertEquals("暴击率",new Profile(Profile.Language.EN,Profile.Language.ZH,Profile.Domain.GAME).localTerm("Crit Rate"));
        assertEquals("资产负债表",new Profile(Profile.Language.EN,Profile.Language.ZH,Profile.Domain.FINANCE).localTerm("balance sheet"));
        assertEquals("置信区间",new Profile(Profile.Language.EN,Profile.Language.ZH,Profile.Domain.SCIENCE).localTerm("confidence interval"));
    }
    @Test public void constrainedDirectionsAndContext() {
        assertThrows(IllegalArgumentException.class,()->new Profile(Profile.Language.EN,Profile.Language.EN,Profile.Domain.GAME));
        assertThrows(IllegalArgumentException.class,()->new Profile(Profile.Language.EN,Profile.Language.AUTO,Profile.Domain.GAME));
        for (Profile.Domain d:Profile.Domain.values()) {
            Profile p=new Profile(Profile.Language.EN,Profile.Language.JA,d);
            assertTrue(p.instructions(true).contains(d.hint));
            assertTrue(p.instructions(false).contains(d.hint));
            assertTrue(p.instructions(false).contains("negation"));
        }
    }
    @Test public void studyDirectionsAndLimits() {
        assertTrue(Lesson.supports(Profile.DEFAULT,"taking"));
        assertTrue(Lesson.supports(Profile.DEFAULT,"get along with"));
        assertTrue(Lesson.supports(Profile.DEFAULT,"don't"));
        assertTrue(Lesson.supports(Profile.DEFAULT,"state-of-the-art"));
        assertFalse(Lesson.supports(Profile.DEFAULT,"https://example.com"));
        assertFalse(Lesson.supports(Profile.DEFAULT,"hello\nthere"));
        assertFalse(Lesson.supports(Profile.DEFAULT,"one two three four five six"));
        assertFalse(Lesson.supports(Profile.DEFAULT,"欢迎"));
        assertFalse(Lesson.supports(Profile.DEFAULT,null));
        assertFalse(Lesson.supports(new Profile(Profile.Language.DE,Profile.Language.ZH,Profile.Domain.GAME),"Gift"));
        assertFalse(Lesson.supports(new Profile(Profile.Language.EN,Profile.Language.JA,Profile.Domain.DEV),"debug"));
    }
    @Test public void lessonJsonIsSeparatedFromOrdinaryTranslation() throws Exception {
        JSONObject q=DeepSeek.lessonPayload("taking",Profile.DEFAULT);
        assertEquals("json_object",q.getJSONObject("response_format").getString("type"));
        assertEquals("taking",q.getJSONArray("messages").getJSONObject(1).getString("content"));
        assertTrue(q.getJSONArray("messages").getJSONObject(0).getString("content").contains("exampleTranslation"));
        assertFalse(DeepSeek.payload("taking",null).has("response_format"));
        assertThrows(IllegalArgumentException.class,()->DeepSeek.lessonPayload(null,Profile.DEFAULT));
        Lesson partial=Lesson.parse("{\"translation\":\"取\",\"lemma\":\"take\",\"ipa\":null}",false);
        assertEquals("取",partial.translation);
        assertEquals("原型  take",partial.detail);
        assertEquals("",Lesson.parse("{\"translation\":\"巴黎\"}",false).detail);
        assertTrue(Lesson.parse("{\"translation\":\"取\",\"pos\":\"動詞\"}",true).detail.contains("詞性"));
        assertThrows(DeepSeek.Incomplete.class,()->Lesson.parse("{}",false));
        assertThrows(DeepSeek.Incomplete.class,()->Lesson.parse("{\"translation\":",false));
    }
    @Test public void longTextHasRoom() throws Exception {
        String s="a".repeat(8000);
        assertTrue(DeepSeek.payload(s,null).getInt("max_tokens")>=8000);
        String part="data: {\"choices\":[{\"delta\":{\"content\":\"长句\"}}]}\n\n";
        String result=new DeepSeek().read(data(part.repeat(4000)+END),p -> {});
        assertEquals(8000+"邮箱地址。".length(),result.length());
    }
}