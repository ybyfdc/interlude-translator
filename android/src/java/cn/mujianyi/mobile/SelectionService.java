package cn.mujianyi.mobile;

import android.accessibilityservice.AccessibilityService;
import android.app.KeyguardManager;
import android.content.*;
import android.content.res.Configuration;
import android.graphics.*;
import android.view.accessibility.AccessibilityNodeInfo;
import android.os.*;
import android.provider.Settings;
import android.view.*;
import android.view.accessibility.AccessibilityEvent;
import android.widget.Button;
import android.widget.Toast;
import static cn.mujianyi.mobile.Ui.dp;

/** Only the latest selection may open a preview. No clipboard reads or network here. */
public final class SelectionService extends AccessibilityService {
    private static final int SELECTION_MS = 8000;
    static SelectionService connected;
    static Runnable statusChanged;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Runnable timeout = this::clearSelection;
    private final Runnable settled=this::placeSelection;
    private AccessibilityEvent pending;
    private int generation;
    private Rect anchor;
    private boolean smart, position, assist, manual;
    private String lastStatus;
    private volatile int activeQuery;
    private long selectionAt;
    private boolean copyShortcut;

    private static boolean isCopyAction(AccessibilityEvent event) {
        if (event.isPassword() || (Build.VERSION.SDK_INT>=34 && event.isAccessibilityDataSensitive())) return false;
        CharSequence label=event.getText().isEmpty() ? event.getContentDescription()
            : event.getText().size()==1 ? event.getText().get(0) : null;
        if (label==null || label.length()>12) return false;
        String action=label.toString().trim();
        return action.equals("复制") || action.equals("複製") || action.equalsIgnoreCase("Copy");
    }
    private Button bubble;
    private WindowManager manager;
    private String selection, sourcePackage;
    private boolean registered, hidden, compat, sleeping;
    private static int previewWindows;

    // A result window or crop editor must not be covered by the shortcut.
    static void previewVisible(boolean visible) {
        previewWindows=Math.max(0,previewWindows+(visible ? 1 : -1));
        SelectionService service=connected;
        if (service==null) return;
        if (previewWindows>0) {
            service.clearSelection();
            service.removeButton();
        } else service.ensureButton();
    }
    private String error;
    private float downX, downY;
    private int initialX, initialY;
    private boolean dragging;
    private final BroadcastReceiver screen = new BroadcastReceiver() {
        @Override public void onReceive(Context c,Intent i) {
            if (Intent.ACTION_SCREEN_OFF.equals(i.getAction())) {
                sleeping=true;
                clearSelection();
                removeButton();
            } else {
                sleeping=false;
                ensureButton();
            }
        }
    };

    private SharedPreferences prefs() { return getSharedPreferences("floating",MODE_PRIVATE); }
    private static void updateStatus() { if (statusChanged!=null) statusChanged.run(); }

    @Override protected void onServiceConnected() {
        super.onServiceConnected();
        clearSelection();
        removeButton();
        connected=this;
        smart=prefs().getBoolean("smart",true);
        assist=prefs().getBoolean("assist",false);
        position=prefs().getBoolean("position",false);
        hidden=prefs().getBoolean("hidden",false);
        compat=prefs().getBoolean("compat",false) && Settings.canDrawOverlays(this);
        if (!registered) {
            IntentFilter filter=new IntentFilter(Intent.ACTION_SCREEN_OFF);
            filter.addAction(Intent.ACTION_USER_PRESENT);
            filter.addAction(Intent.ACTION_SCREEN_ON);
            if (Build.VERSION.SDK_INT>=33) registerReceiver(screen,filter,Context.RECEIVER_NOT_EXPORTED);
            else registerReceiver(screen,filter);
            registered=true;
        }
        ensureButton();
        updateStatus();
    }

    void configure(boolean enabled,boolean locate) {
        clearSelection();
        removeButton();
        lastStatus=null;
        assist=prefs().getBoolean("assist",false);
        smart=enabled;
        position=locate;
        error=null;
        ensureButton();
        updateStatus();
    }

    boolean isSmart() { return smart; }
    boolean isHidden() { return hidden; }
    boolean compatibility() { return compat; }
    boolean added() { return bubble!=null && bubble.isAttachedToWindow(); }

    String status() {
        if (hidden) return "服务已连接 · 悬浮窗已隐藏";
        if (error!=null) return error;
        if (smart && !locked()) return lastStatus==null
            ? "智能划词已开启 · 等待其他应用提供选区" : lastStatus;
        if (bubble==null) return "服务已连接 · 等待屏幕解锁";
        if (!added()) return "服务已连接 · 正在显示悬浮窗";
        return (compat ? "兼容模式" : "选词服务已连接") + " · 悬浮窗已创建";
    }

    void setHidden(boolean hide) {
        lastStatus=null;
        hidden=hide;
        error=null;
        prefs().edit().putBoolean("hidden",hide).apply();
        clearSelection();
        removeButton();
        if (!hide) ensureButton();
        updateStatus();
    }

    void switchMode(boolean useCompat) {
        if (useCompat && !Settings.canDrawOverlays(this)) return;
        compat=useCompat;
        prefs().edit().putBoolean("compat",compat).apply();
        setHidden(false);
    }

    void test() {
        setHidden(false);
        if (smart && !locked() && previewWindows==0) {
            manual=true;
            lastStatus="试显 8 秒 · 请看屏幕右侧，若看不到请试兼容模式";
            ensureButton();
            main.postDelayed(timeout,SELECTION_MS);
            updateStatus();
        }
        if (bubble!=null) {
            bubble.announceForAccessibility("选词翻译悬浮窗测试");
            bubble.animate().scaleX(1.12f).scaleY(1.12f).setDuration(250)
                .withEndAction(() -> {
                    if (bubble!=null) bubble.animate().scaleX(1).scaleY(1).setDuration(250).start();
                }).start();
        }
    }

    static String extract(AccessibilityEvent e) {
        if (e.getEventType()!=AccessibilityEvent.TYPE_VIEW_TEXT_SELECTION_CHANGED
            || e.isPassword() || (Build.VERSION.SDK_INT>=34 && e.isAccessibilityDataSensitive())) return null;
        int first=Math.min(e.getFromIndex(),e.getToIndex());
        int last=Math.max(e.getFromIndex(),e.getToIndex());
        if (first<0 || last<=first || last-first>8000) return null;
        // Ignore empty metadata entries. Never guess between multiple text fields.
        CharSequence line=null;
        for (CharSequence value:e.getText()) {
            if (value==null || value.length()==0) continue;
            if (line!=null) return null;
            line=value;
        }
        if (line==null) return null;
        int count=e.getItemCount();
        String chosen;
        if (line.length()==last-first && (count<=0 || last<=count)) chosen=line.toString();
        else if (last<=line.length() && (count<=0 || count==line.length()))
            chosen=line.subSequence(first,last).toString();
        else return null;
        chosen=chosen.trim();
        return chosen.isEmpty() ? null : chosen;
    }

    private boolean locked() {
        KeyguardManager lock=getSystemService(KeyguardManager.class);
        return sleeping || lock==null || lock.isKeyguardLocked();
    }

    @Override public void onAccessibilityEvent(AccessibilityEvent event) {
        if (event==null || hidden || previewWindows>0 || connected!=this) return;
        if (locked()) { clearSelection(); removeButton(); return; }
        String pkg=event.getPackageName()==null ? "" : event.getPackageName().toString();
        int type=event.getEventType();
        // Custom chat menus sometimes expose only the Copy action, with no selection.
        // This opens a manual shortcut only. Never read the clipboard from the service.
        if (type==AccessibilityEvent.TYPE_VIEW_CLICKED && smart && assist
            && !pkg.isEmpty() && !pkg.equals(getPackageName()) && isCopyAction(event)) {
            clearSelection();
            sourcePackage=pkg;
            manual=copyShortcut=true;
            selectionAt=SystemClock.uptimeMillis();
            main.postDelayed(settled,160);
            main.postDelayed(timeout,SELECTION_MS);
            return;
        }
        if (type==AccessibilityEvent.TYPE_VIEW_SCROLLED || type==AccessibilityEvent.TYPE_VIEW_CLICKED) {
            if (smart && pkg.equals(sourcePackage)) clearSelection();
            return;
        }
        if (type==AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED) {
            String name=String.valueOf(event.getClassName());
            // Opening the copy toolbar is not an application switch.
            boolean popup=name.contains("FloatingToolbar") || name.startsWith("android.widget.PopupWindow");
            if (sourcePackage!=null && !pkg.equals(sourcePackage) && !popup) clearSelection();
            if (!smart && bubble==null && error==null) ensureButton();
            return;
        }
        boolean longPress=type==AccessibilityEvent.TYPE_VIEW_LONG_CLICKED;
        if (longPress) {
            if (!smart || !assist || pkg.isEmpty() || pkg.equals(getPackageName())) return;
            // A real selection can precede the long-click notification.
            if (pkg.equals(sourcePackage) && selection!=null && SystemClock.uptimeMillis()-selectionAt<400) return;
        } else if (type!=AccessibilityEvent.TYPE_VIEW_TEXT_SELECTION_CHANGED) return;
        // Copy often collapses the cursor immediately after the menu item click.
        if (copyShortcut && pkg.equals(sourcePackage) && event.getFromIndex()==event.getToIndex()
            && SystemClock.uptimeMillis()-selectionAt<500 && !event.isPassword()
            && (Build.VERSION.SDK_INT<34 || !event.isAccessibilityDataSensitive())) return;
        clearSelection();
        if (pkg.isEmpty() || pkg.equals(getPackageName()) || event.isPassword()
            || (Build.VERSION.SDK_INT>=34 && event.isAccessibilityDataSensitive())) return;
        if (!longPress) {
            int a=event.getFromIndex(), b=event.getToIndex();
            if (a<0 || b<0 || a==b || Math.abs(a-b)>8000) return;
            selectionAt=SystemClock.uptimeMillis();
            selection=extract(event);
            if (selection==null && !smart) return;
            manual=selection==null;
        }
        sourcePackage=pkg;
        if (smart) {
            if (longPress || position || (manual && assist)) {
                pending=AccessibilityEvent.obtain(event);
                pending.getText().clear();
            }
            main.postDelayed(settled,longPress ? 260 : 160);
        } else {
            if (bubble==null && error==null) ensureButton();
            style();
        }
        main.postDelayed(timeout,SELECTION_MS);
    }

    // Only accept an explicit live selection, never the whole long-pressed label.
    static String selectedPart(AccessibilityNodeInfo node) {
        if (node==null || node.isPassword() || (Build.VERSION.SDK_INT>=34 && node.isAccessibilityDataSensitive())) return null;
        int a=node.getTextSelectionStart(), b=node.getTextSelectionEnd();
        int start=Math.min(a,b), end=Math.max(a,b);
        if (start<0 || end<=start || end-start>8000) return null;
        CharSequence text=node.getText();
        if (text==null || end>text.length()) return null;
        String part=text.subSequence(start,end).toString().trim();
        return part.isEmpty() ? null : part;
    }

    private void placeSelection() {
        if (pending==null) { ensureButton(); return; }
        AccessibilityEvent event=pending;
        pending=null;
        int token=generation;
        activeQuery=token;
        boolean readPart=assist && selection==null;
        boolean locate=position;
        boolean longPress=event.getEventType()==AccessibilityEvent.TYPE_VIEW_LONG_CLICKED;
        String pkg=sourcePackage;
        // Querying an external app may block. Discard late results after any change.
        AsyncTask.SERIAL_EXECUTOR.execute(() -> {
            AccessibilityNodeInfo node=null;
            Rect found=null;
            String recovered=null;
            boolean reject=false;
            try {
                if (activeQuery!=token) return;
                node=event.getSource();
                if (node!=null) {
                    int a=node.getTextSelectionStart(), b=node.getTextSelectionEnd();
                    int start=Math.min(event.getFromIndex(),event.getToIndex());
                    int end=Math.max(event.getFromIndex(),event.getToIndex());
                    if (longPress) { start=Math.min(a,b); end=Math.max(a,b); }
                    reject=node.isPassword() || (Build.VERSION.SDK_INT>=34 && node.isAccessibilityDataSensitive())
                        || (node.getPackageName()!=null && !pkg.contentEquals(node.getPackageName()))
                        || (a>=0 && b>=0 && (Math.min(a,b)!=start || Math.max(a,b)!=end));
                    if (!reject && readPart && activeQuery==token) recovered=selectedPart(node);
                    if (!reject && locate && start>=0 && end>start && activeQuery==token)
                        found=SmartPlacement.locate(node,start,end);
                }
            } catch (RuntimeException unavailable) {
                // Some apps provide selection events without a resolvable source.
            } finally {
                if (node!=null) node.recycle();
                event.recycle();
            }
            Rect result=found;
            String part=recovered;
            boolean missingRange=longPress && !reject && part==null;
            boolean cancel=reject || missingRange;
            main.post(() -> {
                if (generation!=token) return;
                if (cancel) {
                    if (missingRange) lastStatus="收到长按但没有选区 · 试试点「复制」";
                    clearSelection();
                    return;
                }
                if (part!=null) { selection=part; manual=false; }
                anchor=result;
                ensureButton();
            });
        });
    }

    private void clearSelection() {
        activeQuery=++generation;
        boolean wasTrial=manual && sourcePackage==null;
        manual=copyShortcut=false;
        main.removeCallbacks(settled);
        if (pending!=null) { pending.recycle(); pending=null; }
        anchor=null;
        if (smart) removeButton();
        main.removeCallbacks(timeout);
        boolean hadSelection=selection!=null;
        selection=null;
        sourcePackage=null;
        if (hadSelection) style();
        if (wasTrial) { lastStatus=null; updateStatus(); }
    }

    private void style() {
        if (bubble==null) return;
        boolean ready=selection!=null;
        bubble.setBackground(Ui.shape(this,ready ? 0xff106950 : Ui.PURPLE,22));
        bubble.setContentDescription(smart ? (manual ? "aha翻译，手动粘贴或框选" : "aha翻译，点按预览，长按收起") : ready ? "翻译，已选中文字，点按预览" : "翻译，点按后可手动粘贴，长按隐藏");
    }

    private void ensureButton() {
        if (connected!=this || hidden || previewWindows>0 || locked() || bubble!=null
            || (smart && selection==null && !manual)) return;
        if (copyShortcut) lastStatus="已检测到复制操作 · 点紫色浮钮后手动粘贴";
        else if (smart && sourcePackage!=null) lastStatus=manual
            ? (assist ? "未取得选中文字 · 请复制后粘贴或框选" : "已收到选区但缺少文字 · 可开启「兼容取词」")
            : "最近一次划词已收到文字";
        if (compat && !Settings.canDrawOverlays(this)) {
            compat=false;
            prefs().edit().putBoolean("compat",false).apply();
        }
        error=null;
        try {
            showButton();
        } catch (RuntimeException failure) {
            windowError(failure);
        }
    }

    private void windowError(RuntimeException failure) {
        removeButton();
        error="窗口未显示（"+failure.getClass().getSimpleName()+"）。请重试或切换显示模式。";
        updateStatus();
    }

    private void showButton() {
        // Use the bound service's WindowManager only for the accessibility token.
        int type=compat ? WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY
            : WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY;
        Context context=this;
        if (compat) {
            context=getApplicationContext();
            if (Build.VERSION.SDK_INT>=30) {
                android.hardware.display.DisplayManager displays=getSystemService(android.hardware.display.DisplayManager.class);
                context=context.createDisplayContext(displays.getDisplay(Display.DEFAULT_DISPLAY)).createWindowContext(type,null);
            }
        }
        manager=context.getSystemService(WindowManager.class);
        WindowManager.LayoutParams p=new WindowManager.LayoutParams(
            dp(this,smart ? 94 : 72),dp(this,46),type,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE | WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT);
        p.gravity=Gravity.TOP | Gravity.LEFT;
        p.x=Math.max(0,getResources().getDisplayMetrics().widthPixels-p.width-dp(this,10));
        p.y=Math.round(getResources().getDisplayMetrics().heightPixels*0.055f);
        if (smart) {
            android.util.DisplayMetrics m=getResources().getDisplayMetrics();
            Rect safe=new Rect(dp(this,10),dp(this,40),m.widthPixels-dp(this,10),m.heightPixels-dp(this,64));
            Point target=SmartPlacement.choose(safe,anchor,p.width,p.height,dp(this,24),dp(this,96));
            p.x=target.x;
            p.y=target.y;
        }
        String title=smart ? "aha翻译" : "翻译";
        p.setTitle(title);
        Button view=Ui.button(context,title,true,v -> { if (v==bubble) preview(); });
        bubble=view;
        view.setSingleLine();
        view.setAutoSizeTextTypeUniformWithConfiguration(11,16,1,android.util.TypedValue.COMPLEX_UNIT_SP);
        view.setFilterTouchesWhenObscured(true);
        view.setOnLongClickListener(v -> {
            if (v!=bubble) return true;
            if (smart) { clearSelection(); return true; }
            setHidden(true);
            Toast.makeText(this,"已隐藏，可在幕间译首页重新显示。",Toast.LENGTH_SHORT).show();
            return true;
        });
        style();
        int slop=ViewConfiguration.get(this).getScaledTouchSlop();
        view.setOnTouchListener((v,e) -> {
            if (v!=bubble) return false;
            switch(e.getActionMasked()){
                case MotionEvent.ACTION_DOWN:
                    downX=e.getRawX(); downY=e.getRawY(); initialX=p.x; initialY=p.y;
                    dragging=false; v.setPressed(true); return true;
                case MotionEvent.ACTION_MOVE:
                    int dx=Math.round(e.getRawX()-downX),dy=Math.round(e.getRawY()-downY);
                    if (Math.abs(dx)>slop || Math.abs(dy)>slop) dragging=true;
                    if (dragging) {
                        v.setPressed(false);
                        android.util.DisplayMetrics m=v.getResources().getDisplayMetrics();
                        p.x=Math.max(0,Math.min(m.widthPixels-p.width,initialX+dx));
                        p.y=Math.max(0,Math.min(m.heightPixels-p.height-dp(this,64),initialY+dy));
                        try { manager.updateViewLayout(v,p); } catch (RuntimeException failed) { windowError(failed); }
                    }
                    return true;
                case MotionEvent.ACTION_UP:
                    v.setPressed(false);
                    if (!dragging && Math.abs(e.getRawX()-downX)<=slop && Math.abs(e.getRawY()-downY)<=slop) {
                        if (e.getEventTime()-e.getDownTime()>=ViewConfiguration.getLongPressTimeout()) v.performLongClick();
                        else v.performClick();
                    }
                    return true;
                case MotionEvent.ACTION_CANCEL:
                    v.setPressed(false); return true;
                default: return false;
            }
        });
        if (smart) {
            // WindowManager can offset TOP|LEFT by system insets. Correct once on first layout.
            view.addOnLayoutChangeListener(new View.OnLayoutChangeListener() {
                public void onLayoutChange(View v,int l,int t,int r,int b,int ol,int ot,int or_,int ob) {
                    v.removeOnLayoutChangeListener(this);
                    if (v!=bubble || v.isPressed()) return;
                    int[] screen=new int[2];
                    v.getLocationOnScreen(screen);
                    if (screen[0]==p.x && screen[1]==p.y) return;
                    p.x=Math.max(0,2*p.x-screen[0]);
                    p.y=Math.max(0,2*p.y-screen[1]);
                    try { manager.updateViewLayout(v,p); }
                    catch (RuntimeException failed) { windowError(failed); }
                }
            });
        }
        manager.addView(view,p);
        view.post(() -> {
            if (view!=bubble) return;
            if (!view.isAttachedToWindow() || !view.isShown())
                error="系统未显示悬浮窗，请切换兼容模式。";
            updateStatus();
        });
    }

    private void preview() {
        String chosen=selection;
        boolean allowPaste=manual || !smart;
        clearSelection();
        if (locked() || hidden || connected!=this || (!allowPaste && chosen==null)) return;
        Intent intent = chosen==null
            ? new Intent(this,ClipboardTranslateActivity.class).putExtra("manualPaste",true)
            : new Intent(this,TranslateActivity.class).setAction(Intent.ACTION_SEND)
                .setType("text/plain").putExtra(Intent.EXTRA_TEXT,chosen);
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_MULTIPLE_TASK
            | Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS | Intent.FLAG_ACTIVITY_NO_HISTORY);
        try { startActivity(intent); }
        catch (RuntimeException failure) {
            Toast.makeText(this,"无法打开小窗，可复制文字后在幕间译里翻译。",Toast.LENGTH_SHORT).show();
        }
    }

    private void removeButton() {
        Button old=bubble;
        bubble=null;
        if (old!=null) {
            try { manager.removeViewImmediate(old); }
            catch (RuntimeException ignored) {}
        }
        manager=null;
    }

    private void disconnect() {
        main.removeCallbacksAndMessages(null);
        clearSelection();
        removeButton();
        if (registered) { unregisterReceiver(screen); registered=false; }
        if (connected==this) connected=null;
        updateStatus();
    }

    @Override public void onInterrupt() { clearSelection(); }
    @Override public boolean onUnbind(Intent intent) { disconnect(); return super.onUnbind(intent); }
    @Override public void onConfigurationChanged(Configuration config) {
        super.onConfigurationChanged(config); clearSelection(); removeButton(); ensureButton();
    }
    @Override public void onDestroy() { disconnect(); super.onDestroy(); }
}