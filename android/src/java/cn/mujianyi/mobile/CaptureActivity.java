package cn.mujianyi.mobile;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.media.projection.*;
import android.os.*;
import android.view.*;
import android.widget.*;
import java.lang.ref.WeakReference;
import static cn.mujianyi.mobile.Ui.*;

/** The same transparent window hosts consent, the frozen frame, then the movable result.
 * Never transfer pixels via Binder, a file, saved state or a public Intent. */
public final class CaptureActivity extends TranslateActivity {
    private static final int REQUEST = 81;
    private static final String TIP = "拖动框选文字，松手后可重画。仅发送框内图片给 DeepSeek，请避开隐私。";
    private static WeakReference<CaptureActivity> active = new WeakReference<>(null);
    private static long nextId;
    private long id;
    private Intent grant;
    private final Handler main = new Handler(Looper.getMainLooper());
    private boolean waiting, editing, resumed;

    static Intent intent(Context context) {
        return new Intent(context,CaptureActivity.class)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TASK |
                Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS | Intent.FLAG_ACTIVITY_NO_ANIMATION);
    }

    @Override protected void begin(Bundle state) {
        if (state != null) { finish(); return; }
        setFinishOnTouchOutside(false);
        getWindow().setLayout(-1,-1);
        try {
            MediaProjectionManager manager = getSystemService(MediaProjectionManager.class);
            Intent consent = Build.VERSION.SDK_INT >= 34
                ? manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())
                : manager.createScreenCaptureIntent();
            startActivityForResult(consent,REQUEST);
        } catch (RuntimeException ex) { fail("系统无法请求截屏，请从相册分享截图给幕间译。"); }
    }

    @Override protected void onActivityResult(int request, int code, Intent data) {
        super.onActivityResult(request,code,data);
        if (request != REQUEST) return;
        if (code != RESULT_OK || data == null) { finish(); return; }
        grant = data;
        if (resumed) schedule();
    }

    @Override protected void onPostResume() {
        super.onPostResume();
        resumed = true;
        if (grant != null) schedule();
    }

    private void schedule() {
        if (waiting || isFinishing()) return;
        waiting = true;
        id = ++nextId;
        active = new WeakReference<>(this);
        // Give the system permission sheet and the control centre time to disappear.
        main.postDelayed(() -> {
            if (owner(id) != this) return;
            KeyguardManager lock = getSystemService(KeyguardManager.class);
            if (!hasWindowFocus() || (lock != null && lock.isKeyguardLocked())) {
                fail("请解锁并返回目标页面，重新框选。");
                return;
            }
            Intent request = new Intent(this,ScreenCaptureService.class)
                .putExtra("session",id).putExtra("grant",grant);
            grant = null;
            try { startForegroundService(request); }
            catch (RuntimeException ex) { fail("系统未允许截屏，请重新授权或分享截图。"); }
        },450);
        main.postDelayed(() -> {
            if (owner(id) == this) fail("未能获取画面，请重新框选或分享已有截图。");
        },6500);
    }

    static CaptureActivity owner(long id) {
        CaptureActivity a = active.get();
        return a != null && a.id == id && a.resumed && a.waiting &&
            !a.isFinishing() && !a.isDestroyed() ? a : null;
    }

    private void clearRequest() {
        main.removeCallbacksAndMessages(null);
        grant = null;
        waiting = false;
        if (active.get() == this) active.clear();
    }

    void fail(String message) {
        if (waiting && active.get() == this) stopService(new Intent(this,ScreenCaptureService.class));
        clearRequest();
        Toast.makeText(this,message,Toast.LENGTH_LONG).show();
        finish();
    }

    @Override protected void onPause() {
        resumed = false;
        if (waiting || editing || grant != null) {
            if (waiting && active.get() == this) stopService(new Intent(this,ScreenCaptureService.class));
            clearRequest();
            finish();
        }
        super.onPause();
    }

    void edit(Bitmap image) {
        clearRequest();
        editing = true;
        LinearLayout page = box(this,false,8);
        page.setBackgroundColor(PAPER);
        TextView tip = text(this,TIP,14,INK,false);
        add(page,tip,0);
        Button confirm = button(this,"翻译选区",true,null);
        confirm.setEnabled(false);
        CropView crop = new CropView(this,image,confirm::setEnabled);
        crop.setContentDescription("拖动框选屏幕上的文字，重新拖动即可改选");
        LinearLayout.LayoutParams area = new LinearLayout.LayoutParams(-1,0,1);
        area.setMargins(0,dp(this,8),0,dp(this,8));
        page.addView(crop,area);
        LinearLayout controls = box(this,true,0);
        item(controls,button(this,"取消",false,v -> finish()));
        item(controls,confirm);
        add(page,controls,0);
        confirm.setOnClickListener(v -> {
            Rect rect = crop.selected();
            if (!editing || rect == null || isFinishing()) return;
            try {
                Bitmap part = Bitmap.createBitmap(image,rect.left,rect.top,rect.width(),rect.height());
                editing = false;
                confirm.setEnabled(false);
                showPanel(part,rect.centerY() < image.getHeight()/2);
            } catch (OutOfMemoryError ex) { fail("内存不足，请缩小范围后重试。"); }
        });
        setContentView(page);
        getWindow().setLayout(-1,-1);
    }
}