package cn.mujianyi.mobile;
import android.app.*;
import android.graphics.*;
import java.util.concurrent.TimeUnit;
import android.content.*;
import android.content.pm.*;
import android.os.*;
import android.view.*;
import android.view.accessibility.AccessibilityEvent;
import android.widget.*;
import android.accessibilityservice.*;
import org.junit.*;
import org.junit.runner.RunWith;
import static org.junit.Assert.*;
import org.robolectric.*;
import org.robolectric.annotation.*;
import org.robolectric.android.controller.*;
import org.robolectric.shadows.ShadowAlertDialog;
import org.robolectric.util.ReflectionHelpers;
import static org.robolectric.Shadows.shadowOf;
import static cn.mujianyi.mobile.AndroidChecks.*;
import static android.view.accessibility.AccessibilityEvent.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk=35,qualifiers="w420dp-h906dp-xxhdpi")
public class BubbleChecks {
    ServiceController<SelectionService> controller;
    SelectionService service;
    @Before public void init(){
        controller=Robolectric.buildService(SelectionService.class).create();
        service=controller.get();
        service.getSharedPreferences("floating",0).edit().putBoolean("smart",false).apply();
        service.onServiceConnected();
    }
    @After public void stop(){controller.destroy();}
    private Button bubble(){return ReflectionHelpers.getField(service,"bubble");}
    private static AccessibilityEvent select(String s,int left,int right){
        AccessibilityEvent e=AccessibilityEvent.obtain(TYPE_VIEW_TEXT_SELECTION_CHANGED);
        e.setPackageName("other.reader");
        e.setFromIndex(left);
        e.setToIndex(right);
        e.setItemCount(s.length());
        e.getText().add(s);
        return e;
    }
    @Test public void disabledByDefaultAndSettingsRequireClick(){
        service.onUnbind(new Intent());
        try(ActivityController<MainActivity> c=Robolectric.buildActivity(MainActivity.class).setup()){
            MainActivity a=c.get();
            assertNull(shadowOf(a).getNextStartedActivity());
            section(a,"划词悬浮窗");
            label(a,"开启选词翻译浮钮").performClick();
            assertNull(shadowOf(a).getNextStartedActivity());
            AlertDialog explanation=ShadowAlertDialog.getLatestAlertDialog();
            assertNotNull(explanation);
            explanation.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            shadowOf(Looper.getMainLooper()).idle();
            assertEquals("android.settings.ACCESSIBILITY_SETTINGS",shadowOf(a).getNextStartedActivity().getAction());
        }
    }
    @Test public void systemBoundWithSelectionLocationAndNoGestures() throws Exception {
        PackageManager pm=service.getPackageManager();
        ServiceInfo info=pm.getServiceInfo(new ComponentName(service,SelectionService.class),PackageManager.GET_META_DATA);
        assertEquals("android.permission.BIND_ACCESSIBILITY_SERVICE",info.permission);
        android.content.res.XmlResourceParser xml=info.loadXmlMetaData(pm,AccessibilityService.SERVICE_META_DATA);
        assertNotNull(xml);
        while (xml.next()!=org.xmlpull.v1.XmlPullParser.START_TAG) {}
        String ns="http://schemas.android.com/apk/res/android";
        assertTrue(xml.getAttributeBooleanValue(ns,"canRetrieveWindowContent",false));
        assertFalse(xml.getAttributeBooleanValue(ns,"canPerformGestures",true));
        assertEquals(TYPE_VIEW_TEXT_SELECTION_CHANGED|TYPE_WINDOW_STATE_CHANGED|TYPE_VIEW_CLICKED|TYPE_VIEW_SCROLLED|TYPE_VIEW_LONG_CLICKED,
            xml.getAttributeIntValue(ns,"accessibilityEventTypes",-1));
        xml.close();
    }
    @Test public void rejectSensitiveAndUnknownRanges(){
        AccessibilityEvent e=select("private field",0,7);
        e.setPassword(true);
        assertNull(SelectionService.extract(e));
        e.setPassword(false);
        e.setAccessibilityDataSensitive(true);
        assertNull(SelectionService.extract(e));
        assertNull(SelectionService.extract(select("test",0,0)));
        assertNull(SelectionService.extract(select("test",5,9)));
        assertNull(SelectionService.extract(select("test",0,30)));
        assertNull(SelectionService.extract(select("test",-1,2)));
        assertNull(SelectionService.extract(select("a".repeat(8001),0,8001)));
        assertEquals("today",SelectionService.extract(select("here today end",10,5)));
        AccessibilityEvent partial=select("today",5,10);
        partial.setItemCount(14);
        assertEquals("today",SelectionService.extract(partial));
    }
    @Test public void overlayTapOnlyOpensReviewOfLatestSelection(){
        service.onAccessibilityEvent(select("old text",0,3));
        Button b=bubble();
        assertNotNull(b);
        assertEquals("翻译",b.getText().toString());
        assertEquals(WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,((WindowManager.LayoutParams)b.getLayoutParams()).type);
        service.onAccessibilityEvent(select("before hello after",7,12));
        assertSame(b,bubble());
        assertNull(shadowOf(service).getNextStartedActivity());
        b.performClick();
        assertSame(b,bubble());
        assertNull(ReflectionHelpers.getField(service,"selection"));
        Intent i=shadowOf(service).getNextStartedActivity();
        assertNotNull(i);
        assertEquals(Intent.ACTION_SEND,i.getAction());
        assertEquals("hello",i.getStringExtra(Intent.EXTRA_TEXT));
        assertEquals(TranslateActivity.class.getName(),i.getComponent().getClassName());
        try(ActivityController<TranslateActivity> c=Robolectric.buildActivity(TranslateActivity.class,i).setup()){
            label(c.get(),"hello");
            label(c.get(),"核对文字后，点「翻译」发送给 DeepSeek。");
            assertTrue(label(c.get(),"翻译").isEnabled());
            assertFalse(label(c.get(),"复制译文").isEnabled());
        }
    }
    @Test public void expiryAndAppChangeDiscard(){
        service.onAccessibilityEvent(select("before hello after",7,12));
        assertNotNull(bubble());
        shadowOf(Looper.getMainLooper()).idleFor(8100,java.util.concurrent.TimeUnit.MILLISECONDS);
        assertNotNull(bubble());
        assertNull(ReflectionHelpers.getField(service,"selection"));
        service.onAccessibilityEvent(select("phrase",0,6));
        AccessibilityEvent e=AccessibilityEvent.obtain(TYPE_WINDOW_STATE_CHANGED);
        e.setPackageName("other.app");
        service.onAccessibilityEvent(e);
        assertNotNull(bubble());
        assertNull(ReflectionHelpers.getField(service,"selection"));
        service.onAccessibilityEvent(select("phrase",0,6));
        service.onAccessibilityEvent(select("phrase",3,3));
        assertNotNull(bubble());
        assertNull(ReflectionHelpers.getField(service,"selection"));
    }
    @Test public void skipOwnPackageAndLockscreen(){
        AccessibilityEvent local=select("abc",0,3);
        local.setPackageName(service.getPackageName());
        service.onAccessibilityEvent(local);
        assertNotNull(bubble());assertNull(ReflectionHelpers.getField(service,"selection"));
        shadowOf(service.getSystemService(KeyguardManager.class)).setKeyguardLocked(true);
        service.onAccessibilityEvent(select("test",0,4));
        assertNull(bubble());
    }
    @Test public void connectionShowsButtonEvenWhenHostNeverSendsSelection(){
        assertNotNull(bubble());
        assertEquals("翻译",bubble().getText().toString());
        shadowOf(Looper.getMainLooper()).idleFor(60,java.util.concurrent.TimeUnit.SECONDS);
        assertNotNull(bubble());
        assertTrue(service.added());
        assertNull(shadowOf(service).getNextStartedActivity());
        assertNull(ReflectionHelpers.getField(service,"selection"));
    }
    @Test public void emptyTapRequiresExplicitPasteAndConfirmation(){
        service.getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("test","private example"));
        bubble().performClick();
        Intent i=shadowOf(service).getNextStartedActivity();
        assertNotNull(i);
        assertFalse(i.hasExtra(Intent.EXTRA_TEXT));
        assertEquals(ClipboardTranslateActivity.class.getName(),i.getComponent().getClassName());
        try (ActivityController<ClipboardTranslateActivity> c=Robolectric.buildActivity(ClipboardTranslateActivity.class,i).setup()) {
            c.windowFocusChanged(true);
            shadowOf(Looper.getMainLooper()).idle();
            ClipboardTranslateActivity a=c.get();
            assertNull(find(a.getWindow().getDecorView(),"private example"));
            label(a,"粘贴").performClick();
            label(a,"private example");
            label(a,"核对文字后，点「翻译」发送给 DeepSeek。");
            assertTrue(label(a,"翻译").isEnabled());
        }
    }
    @Test public void longPressHidesAndTestRestores(){
        Button b=bubble();
        assertTrue(b.performLongClick());
        assertNull(bubble());
        service.onAccessibilityEvent(select("hello",0,5));
        assertNull(bubble());
        assertNull(ReflectionHelpers.getField(service,"selection"));
        service.test();
        assertNotNull(bubble());
        assertFalse(service.isHidden());
        assertNotSame(b,bubble());
    }
    @Test public void lockScreenAndUnlockResetSelection(){
        service.onAccessibilityEvent(select("hello",0,5));
        service.sendBroadcast(new Intent(Intent.ACTION_SCREEN_OFF));
        shadowOf(Looper.getMainLooper()).idle();
        assertNull(bubble());
        assertNull(ReflectionHelpers.getField(service,"selection"));
        service.sendBroadcast(new Intent(Intent.ACTION_USER_PRESENT));
        shadowOf(Looper.getMainLooper()).idle();
        assertNotNull(bubble());
        assertNull(ReflectionHelpers.getField(service,"selection"));
    }
    @Test public void compatRequiresUserGrantAndCanRevert(){
        org.robolectric.shadows.ShadowSettings.setCanDrawOverlays(false);
        service.switchMode(true);
        assertFalse(service.compatibility());
        org.robolectric.shadows.ShadowSettings.setCanDrawOverlays(true);
        service.switchMode(true);
        assertTrue(service.compatibility());
        assertNotNull(bubble());
        assertEquals(WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,((WindowManager.LayoutParams)bubble().getLayoutParams()).type);
        service.switchMode(false);
        assertFalse(service.compatibility());
        assertEquals(WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,((WindowManager.LayoutParams)bubble().getLayoutParams()).type);
    }
    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE) public void controlsOnHomeWhenConnected() throws Exception {
        try(ActivityController<MainActivity> c=Robolectric.buildActivity(MainActivity.class).setup()){
            MainActivity a=c.get();
            shadowOf(Looper.getMainLooper()).idle();
            section(a,"划词悬浮窗");
            label(a,"测试悬浮窗").performClick();
            assertNotNull(bubble());
            label(a,"隐藏悬浮窗").performClick();
            assertNull(bubble());
            label(a,"显示悬浮窗").performClick();
            assertNotNull(bubble());
            shadowOf(Looper.getMainLooper()).idle();
            render(a,"connected");
            label(a,"兼容模式").performClick();
            AlertDialog dialog=ShadowAlertDialog.getLatestAlertDialog();
            assertNotNull(dialog);
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            shadowOf(Looper.getMainLooper()).idle();
            assertEquals(android.provider.Settings.ACTION_MANAGE_OVERLAY_PERMISSION,shadowOf(a).getNextStartedActivity().getAction());
        }
    }
    @Test public void switchingAppsDropsOldTextAndKeepsTheButton(){
        service.onAccessibilityEvent(select("abcde",1,4));
        Button b=bubble();
        AccessibilityEvent window=AccessibilityEvent.obtain(TYPE_WINDOW_STATE_CHANGED);
        window.setPackageName("other.window");
        service.onAccessibilityEvent(window);
        assertSame(b,bubble());
        b.performClick();
        assertFalse(shadowOf(service).getNextStartedActivity().hasExtra(Intent.EXTRA_TEXT));
    }    @Test public void previewHidesAndRestoresShortcut(){
        assertNotNull(bubble());
        Intent i=new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT,"private test");
        try(ActivityController<TranslateActivity> c=Robolectric.buildActivity(TranslateActivity.class,i).setup()){
            assertNull(bubble());
            assertTrue(label(c.get(),"翻译").isEnabled());
        }
        assertNotNull(bubble());
        assertEquals("翻译",bubble().getText().toString());
    }
    private void smartDefault(){
        service.getSharedPreferences("floating",0).edit().clear().apply();
        service.onServiceConnected();
        assertTrue(service.isSmart());
        assertNull(bubble());
    }

    private void waitForSelection(){
        shadowOf(Looper.getMainLooper()).idleFor(220,TimeUnit.MILLISECONDS);
    }

    @Test public void smartWaitsForStableSelectionAndOpensOnlyLatestPreview(){
        smartDefault();
        service.onAccessibilityEvent(select("abc",0,2));
        shadowOf(Looper.getMainLooper()).idleFor(100,TimeUnit.MILLISECONDS);
        assertNull(bubble());
        service.onAccessibilityEvent(select("foo other test",9,4));
        waitForSelection();
        Button old=bubble();
        assertEquals("aha翻译",old.getText().toString());
        assertNull(shadowOf(service).getNextStartedActivity());
        service.onAccessibilityEvent(select("new choice",4,10));
        assertNull(bubble());
        waitForSelection();
        old.performClick();
        assertNull(shadowOf(service).getNextStartedActivity());
        bubble().performClick();
        assertNull(bubble());
        Intent preview=shadowOf(service).getNextStartedActivity();
        assertEquals(Intent.ACTION_SEND,preview.getAction());
        assertEquals("choice",preview.getStringExtra(Intent.EXTRA_TEXT));
    }

    @Test public void smartCancelsOnScrollTapAppSwitchTimeoutAndDismiss(){
        smartDefault();
        for (int type:new int[]{TYPE_VIEW_SCROLLED,TYPE_VIEW_CLICKED,TYPE_WINDOW_STATE_CHANGED}) {
            service.onAccessibilityEvent(select("hello",0,5));
            waitForSelection();
            assertNotNull(bubble());
            AccessibilityEvent e=AccessibilityEvent.obtain(type);
            e.setPackageName(type==TYPE_WINDOW_STATE_CHANGED ? "other.window" : "other.reader");
            service.onAccessibilityEvent(e);
            assertNull(bubble());
        }
        service.onAccessibilityEvent(select("hello",0,5));
        waitForSelection();
        bubble().performLongClick();
        assertFalse(service.isHidden());
        assertNull(bubble());
        service.onAccessibilityEvent(select("hello",0,5));
        waitForSelection();
        assertNotNull(bubble());
        shadowOf(Looper.getMainLooper()).idleFor(8,TimeUnit.SECONDS);
        assertNull(bubble());
        assertNull(ReflectionHelpers.getField(service,"selection"));
    }

    @Test public void smartRejectsCursorsPasswordsAndStaleWork(){
        smartDefault();
        service.onAccessibilityEvent(select("hello",0,5));
        service.onAccessibilityEvent(select("hello",2,2));
        waitForSelection();
        assertNull(bubble());
        AccessibilityEvent password=select("hello",0,5);
        password.setPassword(true);
        service.onAccessibilityEvent(password);
        waitForSelection();
        assertNull(bubble());
        service.configure(true,true);
        service.onAccessibilityEvent(select("hello",0,5));
        service.onInterrupt();
        waitForSelection();
        assertNull(bubble());
        service.onAccessibilityEvent(select("hello",0,5));
        service.setHidden(true);
        service.setHidden(false);
        waitForSelection();
        assertNull(bubble());
    }

    @Test public void missingSourceStillShowsAtEdgeAndLateResultCannotRevive() throws Exception {
        smartDefault();
        service.configure(true,true);
        for (boolean cancel:new boolean[]{true,false}) {
            AccessibilityEvent event=select("hello",0,5);
            service.onAccessibilityEvent(event);
            assertEquals("hello",event.getText().get(0));
            assertTrue(((AccessibilityEvent)ReflectionHelpers.getField(service,"pending")).getText().isEmpty());
            shadowOf(Looper.getMainLooper()).idleFor(160,TimeUnit.MILLISECONDS);
            if (cancel) service.onInterrupt();
            java.util.concurrent.CountDownLatch done=new java.util.concurrent.CountDownLatch(1);
            AsyncTask.SERIAL_EXECUTOR.execute(done::countDown);
            assertTrue(done.await(5,TimeUnit.SECONDS));
            shadowOf(Looper.getMainLooper()).idle();
            if (cancel) assertNull(bubble());
            else assertEquals("aha翻译",bubble().getText().toString());
        }
    }

    @Test public void smartTestShowsARealWindowAndExpires(){
        smartDefault();
        try(ActivityController<MainActivity> c=Robolectric.buildActivity(MainActivity.class).setup()){
            section(c.get(),"划词悬浮窗");
            label(c.get(),"试显浮钮 8 秒").performClick();
            shadowOf(Looper.getMainLooper()).idle();
            assertTrue(service.added());
            assertEquals("aha翻译",bubble().getText().toString());
            assertNull(ReflectionHelpers.getField(service,"selection"));
            shadowOf(Looper.getMainLooper()).idleFor(8,TimeUnit.SECONDS);
            assertNull(bubble());
            service.setHidden(true);
            label(c.get(),"智能划词").performClick();
            shadowOf(Looper.getMainLooper()).idle();
            assertTrue(service.added());
            assertFalse(service.isHidden());
            assertFalse(service.isSmart());
        }
    }

    @Test public void rangeWithoutTextAllowsManualPasteWithoutGuessing(){
        smartDefault();
        AccessibilityEvent e=select("other text",0,5);
        e.getText().clear();
        service.onAccessibilityEvent(e);
        waitForSelection();
        assertNotNull(bubble());
        bubble().performClick();
        Intent i=shadowOf(service).getNextStartedActivity();
        assertEquals(ClipboardTranslateActivity.class.getName(),i.getComponent().getClassName());
        assertTrue(i.getBooleanExtra("manualPaste",false));
        assertFalse(i.hasExtra(Intent.EXTRA_TEXT));
        e.setPassword(true);
        service.onAccessibilityEvent(e);
        waitForSelection();
        assertNull(bubble());
    }

    @Test public void copyOnlyMenuShowsManualButtonWithConsentAndNoClipboardRead(){
        smartDefault();
        AccessibilityEvent click=AccessibilityEvent.obtain(TYPE_VIEW_CLICKED);
        click.setPackageName("other.chat");
        click.getText().add("复制");
        service.onAccessibilityEvent(click);
        waitForSelection();
        assertNull(bubble());
        service.getSharedPreferences("floating",0).edit().putBoolean("assist",true).apply();
        service.configure(true,false);
        click.setPassword(true);
        service.onAccessibilityEvent(click);
        waitForSelection();
        assertNull(bubble());
        click.setPassword(false);
        click.getText().clear();
        click.getText().add("复制链接");
        service.onAccessibilityEvent(click);
        waitForSelection();
        assertNull(bubble());
        click.getText().clear();
        click.setContentDescription("Copy");
        service.onAccessibilityEvent(select("old",0,3));
        service.onAccessibilityEvent(click);
        AccessibilityEvent cursor=select("abc",0,0);
        cursor.setPackageName("other.chat");
        service.onAccessibilityEvent(cursor);
        waitForSelection();
        assertNotNull(bubble());
        assertNull(ReflectionHelpers.getField(service,"selection"));
        assertNull(shadowOf(service).getNextStartedActivity());
        bubble().performClick();
        Intent i=shadowOf(service).getNextStartedActivity();
        assertTrue(i.getBooleanExtra("manualPaste",false));
        assertFalse(i.hasExtra(Intent.EXTRA_TEXT));
        click.getText().add("复制");
        service.onAccessibilityEvent(click);
        waitForSelection();
        assertNotNull(bubble());
        shadowOf(Looper.getMainLooper()).idleFor(8,TimeUnit.SECONDS);
        assertNull(bubble());
    }

    @Test public void toolbarIsNotAppSwitch(){
        smartDefault();
        service.onAccessibilityEvent(select("hello",0,5));
        AccessibilityEvent popup=AccessibilityEvent.obtain(TYPE_WINDOW_STATE_CHANGED);
        popup.setPackageName("android");
        popup.setClassName("android.widget.PopupWindow");
        service.onAccessibilityEvent(popup);
        waitForSelection();
        assertNotNull(bubble());
    }

    @Test public void assistInitiallyOffThenRecoversOnlyLiveSelectedSubstring() throws Exception {
        smartDefault();
        AccessibilityEvent e=AccessibilityEvent.obtain(TYPE_VIEW_LONG_CLICKED);
        e.setPackageName("other.reader");
        service.onAccessibilityEvent(e);
        assertNull(ReflectionHelpers.getField(service,"pending"));
        try(ActivityController<MainActivity> c=Robolectric.buildActivity(MainActivity.class).setup()){
            section(c.get(),"划词悬浮窗");
            Switch assist=(Switch)label(c.get(),"兼容取词");
            assist.performClick();
            assertFalse(service.getSharedPreferences("floating",0).getBoolean("assist",false));
            ShadowAlertDialog.getLatestAlertDialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            shadowOf(Looper.getMainLooper()).idle();
            assertTrue(service.getSharedPreferences("floating",0).getBoolean("assist",false));
            assertTrue(label(c.get(),"智能 · 兼容").isShown());
        }
        for(int mode=0;mode<5;mode++){
            if (mode==4) {
                e=select("before phrase after",7,13);
                e.getText().clear();
            }
            service.onAccessibilityEvent(e);
            AccessibilityEvent pending=ReflectionHelpers.getField(service,"pending");
            assertNotNull(pending);
            android.view.accessibility.AccessibilityNodeInfo node=android.view.accessibility.AccessibilityNodeInfo.obtain();
            node.setPackageName("other.reader");
            node.setText("before phrase after");
            node.setTextSelection(7,mode==0 ? 7 : 13);
            node.setPassword(mode==1);
            node.setAccessibilityDataSensitive(mode==2);
            shadowOf((android.view.accessibility.AccessibilityRecord)pending).setSourceNode(node);
            shadowOf(Looper.getMainLooper()).idleFor(300,TimeUnit.MILLISECONDS);
            java.util.concurrent.CountDownLatch done=new java.util.concurrent.CountDownLatch(1);
            AsyncTask.SERIAL_EXECUTOR.execute(done::countDown);
            assertTrue(done.await(5,TimeUnit.SECONDS));
            shadowOf(Looper.getMainLooper()).idle();
            if (mode<3) { assertNull(bubble()); continue; }
            assertNotNull(bubble());
            bubble().performClick();
            Intent preview=shadowOf(service).getNextStartedActivity();
            assertEquals("phrase",preview.getStringExtra(Intent.EXTRA_TEXT));
        }
    }

    @Test public void smartGeometryProtectsMenuAndUsesEdgeWhenMissing(){
        Rect field=new Rect(8,32,412,822);
        Rect text=SmartPlacement.union(new Parcelable[]{new RectF(20,90,120,110),new RectF(20,110,90,130)},2,field);
        assertEquals(new Rect(20,90,120,130),text);
        assertEquals(field,SmartPlacement.union(new Parcelable[]{null},1,field));
        Point p=SmartPlacement.choose(field,text,94,46,24,96);
        assertTrue(p.y>=text.bottom+96);
        text.offset(160,610);
        p=SmartPlacement.choose(field,text,94,46,24,96);
        assertTrue(p.y+46<=text.top-96);
        p=SmartPlacement.choose(field,null,94,46,24,96);
        assertEquals(field.right-94,p.x);
        for (Rect frame:new Rect[]{field,new Rect(10,40,890,330),new Rect(10,40,310,395)}) {
            for (int y=frame.top;y<frame.bottom-25;y+=11) {
                Rect line=new Rect(16,y,frame.right-20,y+25);
                Point pos=SmartPlacement.choose(frame,line,94,46,24,96);
                Rect button=new Rect(pos.x,pos.y,pos.x+94,pos.y+46);
                assertTrue(frame.contains(button));
                assertFalse(Rect.intersects(button,line));
            }
        }
    }

    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE) public void smartPreferencesRequireExplicitPositionConsent() throws Exception {
        smartDefault();
        try(ActivityController<MainActivity> c=Robolectric.buildActivity(MainActivity.class).setup()){
            MainActivity a=c.get();
            shadowOf(Looper.getMainLooper()).idle();
            section(a,"划词悬浮窗");
            assertTrue(label(a,"智能").isShown());
            Switch mode=(Switch)label(a,"智能划词");
            Switch position=(Switch)label(a,"按选区位置避让");
            assertTrue(mode.isChecked());
            assertFalse(position.isChecked());
            position.performClick();
            ShadowAlertDialog.getLatestAlertDialog().getButton(AlertDialog.BUTTON_NEGATIVE).performClick();
            shadowOf(Looper.getMainLooper()).idle();
            assertFalse(position.isChecked());
            position.performClick();
            ShadowAlertDialog.getLatestAlertDialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            shadowOf(Looper.getMainLooper()).idle();
            assertTrue(service.getSharedPreferences("floating",0).getBoolean("position",false));
            shadowOf(Looper.getMainLooper()).idle();
            render(a,"smart");
            mode.performClick();
            assertNotNull(bubble());
            assertTrue(label(a,"常驻").isShown());
            assertEquals(View.GONE,position.getVisibility());
            mode.performClick();
            assertNull(bubble());
        }
    }

    @Test public void onlySelectedTextActionIsRenamed(){
        try(ActivityController<MainActivity> c=Robolectric.buildActivity(MainActivity.class).setup()){
            MainActivity a=c.get();
            assertEquals("幕间译",a.getApplicationInfo().loadLabel(a.getPackageManager()).toString());
            assertNotNull(label(a,"翻译"));
            assertNull(find(a.getWindow().getDecorView(),"aha翻译"));
            section(a,"使用帮助");
            TextView example=label(a,"Please verify your email address.");
            Menu actions=new PopupMenu(a,example).getMenu();
            example.getCustomSelectionActionModeCallback().onCreateActionMode(null,actions);
            assertEquals(1,actions.size());
            assertEquals("aha翻译",actions.getItem(0).getTitle().toString());
            assertEquals("翻译",bubble().getText().toString());
        }
    }}