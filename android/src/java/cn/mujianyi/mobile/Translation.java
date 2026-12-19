package cn.mujianyi.mobile;

import android.app.Activity;
import java.util.concurrent.*;

/** Only the currently visible request can update the result or enable copying. */
final class Translation {
    interface View {
        void render(String text, boolean busy, boolean canCopy);
    }
    private final Activity owner;
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final View view;
    private DeepSeek current;
    private boolean closed;
    Lesson lesson;
    String localLabel;

    Translation(Activity owner, View view) { this.owner = owner; this.view = view; }

    void start(Profile profile, String text, Callable<String> jpeg) {
        start(profile,text,jpeg,false);
    }

    void start(Profile profile,String text,Callable<String> jpeg,boolean study) {
        if (closed || current != null) return;
        lesson=null;
        localLabel=null;
        String term=null;
        if (jpeg==null && !study) {
            term=new Glossary(owner,profile).get(text);
            if (term!=null) localLabel="个人术语";
            else {
                term=profile.localTerm(text);
                if (term!=null) localLabel="本地词表";
            }
        }
        if (term != null) {
            view.render(term,false,true);
            return;
        }
        DeepSeek request = new DeepSeek(profile,study);
        current = request;
        view.render(study ? "正在生成英语学习卡…" : jpeg == null ? "正在翻译…" : "正在翻译选区…", true, false);
        worker.execute(() -> {
            String key;
            try { key = KeyVault.load(owner); }
            catch (Exception ex) { post(request,"密钥无法读取，请在「翻译设置」中重新保存。",false,false); return; }
            if (key == null || key.trim().isEmpty()) {
                post(request,"请在幕间译「翻译设置」中保存 DeepSeek API Key。",false,false);
                return;
            }
            try {
                String encoded = jpeg == null ? null : jpeg.call();
                String result = request.translate(key.trim(),text,encoded,
                    part -> { if (!study) post(request,part,true,false); });
                if (study) {
                    Lesson card=Lesson.parse(result,profile.to==Profile.Language.TW);
                    post(request,card.translation,false,true,card);
                } else post(request,result,false,true);
            } catch (DeepSeek.HttpError ex) {
                int code = ex.status;
                String tip = code == 401 || code == 403 ? "密钥无效或没有权限，请在「翻译设置」中检查密钥。"
                    : code == 402 ? "DeepSeek 账户余额不足。"
                    : code == 429 ? "请求过于频繁，请稍后重试。"
                    : code == 413 || code == 400 && jpeg != null ? "图片未被接受，请缩小选区后重试。"
                    : "服务暂不可用，请稍后重试（" + code + "）。";
                post(request,tip,false,false);
            } catch (DeepSeek.Incomplete ex) {
                post(request,study ? "学习卡内容不完整，请重试或切回普通翻译。" : "未收到完整译文，请重试或缩短原文。",false,false);
            } catch (java.net.SocketTimeoutException ex) {
                post(request,"连接超时，请检查网络后重试。",false,false);
            } catch (OutOfMemoryError | IllegalArgumentException ex) {
                post(request,"内容过大，请缩小范围后重试。",false,false);
            } catch (Exception ex) {
                post(request,"翻译中断，请检查网络后重试。",false,false);
            }
        });
    }

    private void post(DeepSeek request, String value, boolean busy, boolean copy) {
        post(request,value,busy,copy,null);
    }

    private void post(DeepSeek request,String value,boolean busy,boolean copy,Lesson card) {
        owner.runOnUiThread(() -> {
            if (closed || request != current || owner.isFinishing() || owner.isDestroyed()) return;
            if (!busy) current = null;
            lesson=card;
            view.render(value,busy,copy);
        });
    }

    void close() {
        closed = true;
        if (current != null) current.cancel();
        current = null;
        worker.shutdownNow();
    }
}