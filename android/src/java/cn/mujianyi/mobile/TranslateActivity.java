package cn.mujianyi.mobile;

import android.app.Activity;
import android.content.*;
import android.content.res.Configuration;
import android.os.Bundle;
import android.os.Build;
import android.graphics.Point;
import android.view.*;
import android.widget.*;
import static cn.mujianyi.mobile.Ui.*;

public class TranslateActivity extends Activity {
    private TextView original, result;
    private ScrollView body;
    private LinearLayout actions;
    private Button retry, copy, fold;
    private String source;
    private android.graphics.Bitmap region;
    private boolean startAtBottom;
    private Translation translation;
    private Profile profile;
    private Button languages;
    private boolean submitted, studying;
    private Button remember, study;
    private TextView detail;
    private LinearLayout wordActions;
    private float downX, downY;
    private int initialX, initialY;
    private boolean moved, clipboardLoaded, collapsed, busy;

    protected boolean isClipboardEntry() { return false; }

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().clearFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND);
        begin(state);
    }

    protected void begin(Bundle state) { showPanel(null,false); }

    protected final void showPanel(android.graphics.Bitmap selectedImage, boolean below) {
        region = selectedImage;
        startAtBottom = below;
        getWindow().setGravity(Gravity.TOP | Gravity.LEFT);
        setFinishOnTouchOutside(true);
        LinearLayout page = new LinearLayout(this) {
            @Override protected void onMeasure(int widthSpec, int heightSpec) {
                int h = screenSize().y;
                int limit = Math.min(Math.max(dp(164),Math.round(h * (detail!=null && detail.getVisibility()==View.VISIBLE ? .61f : .52f))),Math.max(dp(130),h - dp(32)));
                if (MeasureSpec.getMode(heightSpec) != MeasureSpec.UNSPECIFIED)
                    limit = Math.min(limit,MeasureSpec.getSize(heightSpec));
                super.onMeasure(widthSpec, MeasureSpec.makeMeasureSpec(limit,MeasureSpec.AT_MOST));
            }
        };
        page.setOrientation(LinearLayout.VERTICAL);
        page.setPadding(dp(12),dp(8),dp(12),dp(10));
        android.graphics.drawable.GradientDrawable shape = shape(this,WHITE,20);
        shape.setStroke(dp(1),0xffd8cced);
        page.setBackground(shape);

        LinearLayout head = box(this,true,0);
        head.setGravity(Gravity.CENTER_VERTICAL);
        TextView grip = text(this,"⠿  幕间译",17,PURPLE,true);
        grip.setMinHeight(dp(46));
        grip.setGravity(Gravity.CENTER_VERTICAL);
        grip.setContentDescription("拖动译文小窗，点按切换上下位置");
        grip.setOnTouchListener(this::dragWindow);
        grip.setOnClickListener(v -> switchEdge());
        head.addView(grip,new LinearLayout.LayoutParams(0,-2,1));
        Button edge = button(this,"上下移",false,v -> switchEdge());
        edge.setContentDescription("在屏幕上方和下方切换");
        head.addView(edge,new LinearLayout.LayoutParams(dp(66),-2));
        fold = button(this,"收起",false,v -> collapse());
        LinearLayout.LayoutParams fp = new LinearLayout.LayoutParams(dp(60),-2);
        fp.setMarginStart(dp(6));
        head.addView(fold,fp);
        add(page,head,0);
        body = new ScrollView(this);
        LinearLayout content = box(this,false,4);
        if (region == null && (isClipboardEntry() || Intent.ACTION_SEND.equals(getIntent().getAction()))) {
            add(content,button(this,"框选屏幕",false,v -> {
                try {
                    startActivity(CaptureActivity.intent(this));
                    finish();
                } catch (RuntimeException ex) {
                    Toast.makeText(this,"无法打开框选，请截屏后分享给幕间译。",Toast.LENGTH_LONG).show();
                }
            }),0);
        }
        profile=LanguagePicker.load(this);
        languages=button(this,profile.label(),false,v -> {
            if (busy) return;
            new LanguagePicker(this,profile,submitted,p -> {
                profile=p;
                languages.setText(p.label());
                if (region!=null) original.setText("屏幕选区  ·  "+p.to.label);
                if (submitted) translate();
                else if (source!=null && !source.isEmpty() && source.length()<=8000) previewHint();
            });
        });
        languages.setTextSize(14);
        add(content,languages,4);
        original = text(this,"",14,MUTED,false);
        original.setTextIsSelectable(true);
        SelectionMenu.attach(original);
        original.setMaxLines(3);
        original.setEllipsize(android.text.TextUtils.TruncateAt.END);
        add(content,original,2);
        result = text(this,"",19,INK,false);
        result.setTextIsSelectable(true);
        SelectionMenu.attach(result);
        result.setPadding(0,dp(6),0,dp(8));
        add(content,result,0);
        wordActions=box(this,true,0);
        remember=button(this,"记住译法",false,v -> {
            if (busy || !Glossary.valid(source)) return;
            String suggestion=copy.isEnabled() && result.length()<=300 ? result.getText().toString() : "";
            new Glossary(this,profile).edit(this,source,suggestion,()->translateText(false));
        });
        study=button(this,"学英语",false,v -> toggleLesson());
        item(wordActions,remember);
        item(wordActions,study);
        wordActions.setVisibility(View.GONE);
        add(content,wordActions,2);
        detail=text(this,"",16,INK,false);
        detail.setLineSpacing(dp(5),1);
        detail.setBackground(shape(this,PAPER,12));
        detail.setPadding(dp(12),dp(10),dp(12),dp(10));
        detail.setTextIsSelectable(true);
        SelectionMenu.attach(detail);
        detail.setVisibility(View.GONE);
        add(content,detail,8);
        body.addView(content);
        page.addView(body,new LinearLayout.LayoutParams(-1,-2,1));

        actions = box(this,true,0);
        retry = button(this,"翻译",true,v -> {
            if (copy.isEnabled()) { languages.performClick(); return; }
            if (isClipboardEntry() && !clipboardLoaded) readClipboard();
            else if (submitted && region==null) translateText(studying);
            else translate();
        });
        retry.setEnabled(false);
        item(actions,retry);
        copy = button(this,"复制译文",false,v -> Ui.copy(this,result.getText()));
        copy.setEnabled(false);
        item(actions,copy);
        item(actions,button(this,"关闭",false,v -> finish()));
        add(page,actions,4);
        translation = new Translation(this,(message,working,ready) -> {
            busy = working;
            languages.setEnabled(!working);
            retry.setText(working ? "翻译中" : ready ? "换语言/场景" : "重试");
            retry.setTextSize(ready ? 13 : 15);
            retry.setEnabled(!working);
            copy.setEnabled(ready);
            result.setText(message);
            if (region==null && !working) {
                if (translation.localLabel!=null) original.setText(source+"  ·  "+translation.localLabel);
                String explanation=translation.lesson==null ? "" : translation.lesson.detail;
                detail.setText(formatLesson(explanation));
                detail.setVisibility(explanation.isEmpty()?View.GONE:View.VISIBLE);
                remember.setText("个人术语".equals(translation.localLabel)?"编辑译法":"记住译法");
                boolean eligible=Lesson.supports(profile,source);
                study.setVisibility(eligible?View.VISIBLE:View.GONE);
                study.setText(studying?"普通翻译":"学英语");
                wordActions.setVisibility(Glossary.valid(source)?View.VISIBLE:View.GONE);
            }
        });
        setContentView(page);
        resize();
        page.addOnLayoutChangeListener((v,l,t,r,b,ol,ot,or,ob) -> {
            if (!moved && (r-l != or-ol || b-t != ob-ot)) v.post(this::restoreWindowPosition);
        });
        if (region != null) {
            original.setText("屏幕选区  ·  "+profile.to.label);
            translate();
            return;
        }
        if (isClipboardEntry()) {
            if (manualPaste()) {
                original.setText("未收到选中文字");
                result.setText("选不中？点「框选屏幕」。也可以先复制文字，再点「粘贴」预览。");
                retry.setText("粘贴");
                retry.setEnabled(true);
            } else original.setText("正在读取剪贴板…");
            return;
        }
        Intent intent = getIntent();
        boolean selected = Intent.ACTION_PROCESS_TEXT.equals(intent.getAction());
        boolean translateAction = Intent.ACTION_TRANSLATE.equals(intent.getAction());
        CharSequence incoming = null;
        try {
            if (selected) incoming = intent.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT);
            if (incoming == null && (selected || translateAction || Intent.ACTION_SEND.equals(intent.getAction())))
                incoming = intent.getCharSequenceExtra(Intent.EXTRA_TEXT);
            if (translateAction && incoming == null) incoming = intent.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT);
        } catch (RuntimeException ignored) {}
        showSource(incoming,!(selected || translateAction));
    }

    private CharSequence formatLesson(String value) {
        android.text.SpannableString styled=new android.text.SpannableString(value);
        int start=0;
        for (String line:value.split("\\n")) {
            int end=line.indexOf("  ");
            if (end>0 && end<=4) {
                styled.setSpan(new android.text.style.ForegroundColorSpan(PURPLE),start,start+end,android.text.Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
                styled.setSpan(new android.text.style.StyleSpan(android.graphics.Typeface.BOLD),start,start+end,android.text.Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
            }
            start+=line.length()+1;
        }
        return styled;
    }

    private void switchEdge() {
        moveToEdge(getWindow().getAttributes().y + getWindow().getDecorView().getHeight()/2 < screenSize().y/2);
    }

    private void collapse() {
        collapsed = !collapsed;
        fold.setText(collapsed ? "展开" : "收起");
        body.setVisibility(collapsed ? View.GONE : View.VISIBLE);
        actions.setVisibility(collapsed ? View.GONE : View.VISIBLE);
    }

    private void resize() {
        getWindow().setLayout(Math.max(1,Math.min(dp(380),screenSize().x - dp(20))),WindowManager.LayoutParams.WRAP_CONTENT);
        getWindow().getDecorView().post(this::restoreWindowPosition);
    }

    @Override public void onConfigurationChanged(Configuration config) {
        super.onConfigurationChanged(config);
        if (body != null) resize();
    }

    @Override public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        if (hasFocus && isClipboardEntry() && !manualPaste() && !clipboardLoaded) {
            getWindow().getDecorView().post(() -> {
                if (!hasWindowFocus() || clipboardLoaded || isFinishing() || isDestroyed()) return;
                readClipboard();
            });
        }
    }

    private boolean manualPaste() {
        return isClipboardEntry() && getIntent().getBooleanExtra("manualPaste",false);
    }

    private void readClipboard() {
        CharSequence text = null;
        try {
            ClipboardManager clipboard = getSystemService(ClipboardManager.class);
            ClipData clip = clipboard == null ? null : clipboard.getPrimaryClip();
            if (clip != null && clip.getItemCount() != 0) text = clip.getItemAt(0).getText();
        } catch (RuntimeException ignored) {}
        clipboardLoaded = true;
        retry.setText("翻译");
        showSource(text,true);
        if (source.isEmpty() || source.length()>8000) {
            clipboardLoaded = !manualPaste();
            if (manualPaste()) { retry.setText("粘贴"); retry.setEnabled(true); }
        }
    }
    private void showSource(CharSequence incoming, boolean preview) {
        source = incoming == null ? "" : incoming.toString().trim();
        boolean valid = !source.isEmpty() && source.length() <= 8000;
        retry.setEnabled(valid);
        original.setText(source.length() > 8000 ? source.substring(0,120) + "…" : source);
        if (preview && valid) original.setMaxLines(Integer.MAX_VALUE);
        if (source.isEmpty()) {
            result.setText(isClipboardEntry() ? "未读到文字，请先复制，或打开幕间译手动粘贴。" : "请先选中文字再点「aha翻译」。");
        } else if (!valid) {
            result.setText("文字过长，请分段翻译，每次最多 8000 字。");
        } else if (preview) {
            previewHint();
        } else translate();
    }

    private void previewHint() {
        if (new Glossary(this,profile).get(source)!=null) {
            result.setText("已匹配个人术语，点「翻译」查看，无需联网。");
            return;
        }
        result.setText(profile.localTerm(source)==null ? "核对文字后，点「翻译」发送给 DeepSeek。"
            : "已匹配本地词表，点「翻译」查看，无需联网。");
    }

    private void translate() {
        if (region != null && !busy) {
            android.graphics.Bitmap current = region;
            body.scrollTo(0,0);
            submitted=true;
            translation.start(profile,null,() -> ImageActivity.jpeg(current,
                new android.graphics.Rect(0,0,current.getWidth(),current.getHeight())));
            return;
        }
        if (busy || source == null || source.isEmpty() || source.length() > 8000) return;
        boolean autoLesson=getSharedPreferences("learning",MODE_PRIVATE).getBoolean("enabled",false)
            && Lesson.supports(profile,source) && new Glossary(this,profile).get(source)==null
            && profile.localTerm(source)==null;
        translateText(autoLesson);
    }

    private void toggleLesson() {
        if (busy || !Lesson.supports(profile,source)) return;
        if (studying) { translateText(false); return; }
        if (translation.localLabel!=null) {
            new android.app.AlertDialog.Builder(this).setTitle("联网生成学习卡？")
                .setMessage("将本次选中的原文发送给 DeepSeek，可能产生费用。你的自定义译法不会发送。")
                .setNegativeButton("取消",null)
                .setPositiveButton("联网学习",(d,i)->translateText(true)).show();
        } else translateText(true);
    }

    private void translateText(boolean lesson) {
        if (busy || source==null || source.isEmpty() || source.length()>8000) return;
        studying=lesson;
        original.setMaxLines(3);
        body.scrollTo(0,0);
        submitted=true;
        original.setText(source);
        wordActions.setVisibility(View.GONE);
        detail.setText("");
        detail.setVisibility(View.GONE);
        translation.start(profile,source,null,lesson);
    }

    @Override protected void onStart() {
        super.onStart();
        SelectionService.previewVisible(true);
    }

    @Override protected void onStop() {
        SelectionService.previewVisible(false);
        super.onStop();
    }

    @Override protected void onDestroy() {
        if (translation != null) translation.close();
        region = null;
        super.onDestroy();
    }

    private Point screenSize() {
        if (Build.VERSION.SDK_INT >= 30) {
            WindowMetrics metrics = getWindowManager().getCurrentWindowMetrics();
            android.graphics.Rect bounds = metrics.getBounds();
            android.graphics.Insets bars = metrics.getWindowInsets().getInsetsIgnoringVisibility(
                WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
            return new Point(bounds.width() - bars.left - bars.right,bounds.height() - bars.top - bars.bottom);
        }
        Point size = new Point();
        getWindowManager().getDefaultDisplay().getSize(size);
        return size;
    }
    private android.content.SharedPreferences positionPreferences() {
        return getSharedPreferences("TranslateActivity", MODE_PRIVATE);
    }

    private void moveWindow(int x, int y, boolean save) {
        View decor = getWindow().getDecorView();
        Point size = screenSize();
        int width = decor.getWidth(), height = decor.getHeight();
        if (width <= 0 || height <= 0 || size.x <= 0 || size.y <= 0) return;
        int maxX = Math.max(0, size.x - width);
        int top = Math.min(dp(16), Math.max(0, size.y - height));
        int maxY = Math.max(top, size.y - height - dp(16));
        WindowManager.LayoutParams params = getWindow().getAttributes();
        params.gravity = Gravity.TOP | Gravity.LEFT;
        params.x = Math.max(0, Math.min(maxX, x));
        params.y = Math.max(top, Math.min(maxY, y));
        getWindow().setAttributes(params);
        if (save && region != null) {
            startAtBottom = params.y > size.y / 2 - height / 2;
            return;
        }
        if (save) positionPreferences().edit()
            .putFloat("horizontal", maxX == 0 ? 0f : (float) params.x / maxX)
            .putFloat("vertical", maxY == top ? 0f : (float) (params.y - top) / (maxY - top))
            .apply();
    }

    private void restoreWindowPosition() {
        if (isFinishing() || isDestroyed() || moved) return;
        View decor = getWindow().getDecorView();
        Point size = screenSize();
        int maxX = Math.max(0, size.x - decor.getWidth());
        int top = Math.min(dp(16), Math.max(0, size.y - decor.getHeight()));
        int maxY = Math.max(top, size.y - decor.getHeight() - dp(16));
        android.content.SharedPreferences prefs = positionPreferences();
        float x = Math.max(0f, Math.min(1f, prefs.getFloat("horizontal", .5f)));
        float y = Math.max(0f, Math.min(1f, prefs.getFloat("vertical", 0f)));
        if (region != null) y = startAtBottom ? 1f : 0f;
        moveWindow(Math.round(x * maxX), top + Math.round(y * (maxY - top)), false);
    }

    private void moveToEdge(boolean bottom) {
        WindowManager.LayoutParams params = getWindow().getAttributes();
        Point size = screenSize();
        startAtBottom = bottom;
        moveWindow(params.x, bottom ? size.y : 0, region == null);
    }

    private boolean dragWindow(View view, MotionEvent event) {
        switch (event.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                downX = event.getRawX();
                downY = event.getRawY();
                WindowManager.LayoutParams params = getWindow().getAttributes();
                initialX = params.x;
                initialY = params.y;
                moved = false;
                return true;
            case MotionEvent.ACTION_MOVE:
                int deltaX = Math.round(event.getRawX() - downX);
                int deltaY = Math.round(event.getRawY() - downY);
                if (Math.abs(deltaX) > dp(3) || Math.abs(deltaY) > dp(3)) moved = true;
                if (moved) moveWindow(initialX + deltaX, initialY + deltaY, false);
                return true;
            case MotionEvent.ACTION_UP:
                if (moved) moveWindow(initialX + Math.round(event.getRawX() - downX),
                    initialY + Math.round(event.getRawY() - downY), true);
                else view.performClick();
                moved = false;
                return true;
            case MotionEvent.ACTION_CANCEL: moved = false;
                return true;
            default:
                return false;
        }
    }

    private int dp(int n) { return Math.round(n * getResources().getDisplayMetrics().density); }
}