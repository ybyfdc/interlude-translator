package cn.mujianyi.mobile;

import android.app.*;
import android.content.*;
import android.content.pm.*;
import android.graphics.*;
import android.hardware.display.*;
import org.robolectric.shadow.api.Shadow;
import android.media.projection.*;
import android.os.*;
import android.view.*;
import android.widget.*;
import java.nio.*;
import java.time.Duration;
import org.junit.Test;
import org.junit.runner.RunWith;
import static org.junit.Assert.*;
import org.robolectric.*;
import org.robolectric.annotation.*;
import org.robolectric.android.controller.*;
import org.robolectric.util.ReflectionHelpers;
import static org.robolectric.Shadows.shadowOf;
import static cn.mujianyi.mobile.AndroidChecks.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk=35,qualifiers="w420dp-h906dp-xxhdpi",shadows=CaptureChecks.Consent.class)
public class CaptureChecks {
    @Implements(MediaProjectionManager.class)
    public static class Consent {
        @Implementation protected Intent createScreenCaptureIntent(MediaProjectionConfig config) {
            return new Intent("test.capture.consent");
        }
        @Implementation protected MediaProjection getMediaProjection(int code,Intent result) {
            return result.hasExtra("simulate") ? Shadow.newInstanceOf(MediaProjection.class) : null;
        }
    }
    @Implements(MediaProjection.class)
    public static class Projection {
        static MediaProjection.Callback callback;
        static boolean stopped;
        @Implementation protected void registerCallback(MediaProjection.Callback cb,Handler h) {callback=cb;}
        @Implementation protected void unregisterCallback(MediaProjection.Callback cb) {assertSame(callback,cb); callback=null;}
        @Implementation protected VirtualDisplay createVirtualDisplay(String name,int w,int h,int dpi,int flags,Surface s,VirtualDisplay.Callback cb, Handler handler) {
            assertNotNull(callback);
            assertNotNull(s);
            assertTrue(w>0 && h>0 && (long)w*h<=4000000L);
            return Shadow.newInstanceOf(VirtualDisplay.class);
        }
        @Implementation protected void stop() {stopped=true;}
    }
    @Implements(VirtualDisplay.class)
    public static class Screen {
        static boolean released;
        @Implementation protected void release(){released=true;}
    }
    @Test @Config(shadows={Consent.class,Projection.class,Screen.class})
    public void projectionTimesOutAndReleasesAllResources() {
        try(ActivityController<CaptureActivity> ctrl=Robolectric.buildActivity(CaptureActivity.class).setup()){
            CaptureActivity a=ctrl.get();
            ctrl.windowFocusChanged(true);
            a.onActivityResult(81,Activity.RESULT_OK,new Intent().putExtra("simulate",true));
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(500));
            Intent request=shadowOf(a).getNextStartedService();
            ServiceController<ScreenCaptureService> service=Robolectric.buildService(ScreenCaptureService.class).create();
            ScreenCaptureService running=service.get();
            running.onStartCommand(request,0,1);
            assertNotNull(Projection.callback);
            assertFalse(a.isFinishing());
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(5));
            assertTrue(Projection.stopped);
            assertTrue(Screen.released);
            assertNull(Projection.callback);
            assertNull(ReflectionHelpers.getField(running,"reader"));
            assertTrue(a.isFinishing());
            service.destroy();
        }
    }
    @Test @Config(qualifiers="w720dp-h340dp-land-mdpi")
    public void landscapeCanRedrawAndCancel() {
        try(ActivityController<CaptureActivity> ctrl=Robolectric.buildActivity(CaptureActivity.class).setup()){
            CaptureActivity a=ctrl.get();
            a.edit(Bitmap.createBitmap(1440,680,Bitmap.Config.ARGB_8888));
            shadowOf(Looper.getMainLooper()).idle();
            TextView send=label(a,"翻译选区");
            CropView view=(CropView)((LinearLayout)send.getParent().getParent()).getChildAt(1);
            int w=view.getWidth(),h=view.getHeight();
            assertTrue(h>100);
            touch(view,0,w*.4f,h*.2f); touch(view,1,w*.6f,h*.9f);
            assertTrue(send.isEnabled());
            touch(view,0,w*.5f,h*.2f); touch(view,1,w*.5f,h*.2f);
            assertFalse(send.isEnabled());
            assertNull(view.selected());
            label(a,"取消").performClick();
            assertTrue(a.isFinishing());
            assertNull(ReflectionHelpers.getField(a,"region"));
        }
    }
    @Test public void privateComponentsAndTile() throws Exception {
        Context c=RuntimeEnvironment.getApplication();
        PackageManager pm=c.getPackageManager();
        Intent i=CaptureActivity.intent(c);
        assertFalse(pm.getActivityInfo(i.getComponent(),0).exported);
        ServiceInfo service=pm.getServiceInfo(new ComponentName(c,ScreenCaptureService.class),0);
        assertFalse(service.exported);
        assertEquals(ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION,service.getForegroundServiceType());
        ServiceInfo tile=pm.getServiceInfo(new ComponentName(c,CaptureTileService.class),0);
        assertEquals("android.permission.BIND_QUICK_SETTINGS_TILE",tile.permission);
        assertEquals("框选翻译",tile.loadLabel(pm));
        assertTrue((i.getFlags()&Intent.FLAG_ACTIVITY_NEW_TASK)!=0);
        assertFalse((i.getFlags()&Intent.FLAG_ACTIVITY_NO_HISTORY)!=0);
    }
    @Test public void bubbleToScreen() {
        try(ActivityController<ClipboardTranslateActivity> ctrl = Robolectric.buildActivity(
                ClipboardTranslateActivity.class,new Intent().putExtra("manualPaste",true)).setup()){
            Activity a=ctrl.get();
            label(a,"框选屏幕").performClick();
            Intent i=shadowOf(a).getNextStartedActivity();
            assertEquals(CaptureActivity.class.getName(),i.getComponent().getClassName());
            assertNull(i.getExtras());
            assertTrue(a.isFinishing());
        }
    }
    @Test public void denyConsent() {
        try(ActivityController<CaptureActivity> ctrl=Robolectric.buildActivity(CaptureActivity.class).setup()){
            CaptureActivity a=ctrl.get();
            assertEquals("test.capture.consent",shadowOf(a).getNextStartedActivity().getAction());
            a.onActivityResult(81,Activity.RESULT_CANCELED,null);
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(1));
            assertNull(shadowOf(a).getNextStartedService());
            assertTrue(a.isFinishing());
        }
    }
    @Test public void leavingCancelsPendingCapture() {
        try(ActivityController<CaptureActivity> ctrl=Robolectric.buildActivity(CaptureActivity.class).setup()){
            CaptureActivity a=ctrl.get();
            ctrl.windowFocusChanged(true);
            a.onActivityResult(81,Activity.RESULT_OK,new Intent());
            ctrl.pause();
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(1));
            assertNull(shadowOf(a).getNextStartedService());
            assertTrue(a.isFinishing());
        }
    }
    @Test public void consentStartsOnceAndInvalidTokenStopsService() {
        try(ActivityController<CaptureActivity> ctrl=Robolectric.buildActivity(CaptureActivity.class).setup()){
            CaptureActivity a=ctrl.get();
            ctrl.windowFocusChanged(true);
            a.onActivityResult(81,Activity.RESULT_OK,new Intent());
            assertNull(shadowOf(a).getNextStartedService());
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(500));
            Intent request=shadowOf(a).getNextStartedService();
            assertNotNull(request);
            assertEquals(ScreenCaptureService.class.getName(),request.getComponent().getClassName());
            long session=request.getLongExtra("session",0);
            assertSame(a,CaptureActivity.owner(session));
            assertNull(CaptureActivity.owner(session+1));
            ServiceController<ScreenCaptureService> service=Robolectric.buildService(ScreenCaptureService.class).create();
            assertEquals(Service.START_NOT_STICKY,service.get().onStartCommand(request,0,1));
            assertTrue(a.isFinishing());
            assertNull(CaptureActivity.owner(session));
            service.destroy();
        }
    }
    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE) public void paddedFrameAndBlankDetection() {
        ByteBuffer raw=ByteBuffer.allocate(20);
        raw.putInt(0xff0000ff).putInt(0x00ff00ff).putInt(0).putInt(0x0000ffff).putInt(0xffffffff);
        raw.rewind();
        Bitmap b=ScreenCaptureService.unpack(raw,2,2,4,12);
        assertEquals(Color.RED,b.getPixel(0,0));
        assertEquals(Color.GREEN,b.getPixel(1,0));
        assertEquals(Color.BLUE,b.getPixel(0,1));
        assertEquals(Color.WHITE,b.getPixel(1,1));
        assertFalse(ScreenCaptureService.black(b));
        b=ScreenCaptureService.unpack(ByteBuffer.allocate(16),2,2,4,8);
        assertTrue(ScreenCaptureService.black(b));
        raw.limit(19);
        try { ScreenCaptureService.unpack(raw,2,2,4,12);fail(); } catch(IllegalArgumentException expected){}
    }
    @Implements(value=KeyVault.class,isInAndroidSdk=false)
    public static class FakeVault {
        @Implementation protected static String load(Context c) { return "local-test"; }
    }
    @Implements(value=DeepSeek.class,isInAndroidSdk=false)
    public static class FakeTranslation {
        @RealObject DeepSeek request;
        static volatile String image;
        static volatile Profile last;
        @Implementation protected String translate(String key,String text,String jpeg,java.util.function.Consumer<String> preview) {
            image=jpeg;
            last=ReflectionHelpers.getField(request,"profile");
            return last.to==Profile.Language.JA ? "図書館へようこそ" : "欢迎来到图书馆";
        }
    }
    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE)
    @Config(instrumentedPackages={"cn.mujianyi.mobile"},shadows={Consent.class,FakeVault.class,FakeTranslation.class})
    public void confirmTranslatesOnlyCropAndCanCopy() throws Exception {
        try(ActivityController<CaptureActivity> ctrl=Robolectric.buildActivity(CaptureActivity.class).setup()){
            CaptureActivity a=ctrl.get();
            Bitmap image=Bitmap.createBitmap(1260,2720,Bitmap.Config.ARGB_8888);
            image.eraseColor(Color.WHITE);
            Canvas canvas=new Canvas(image);
            Paint p=new Paint(Paint.ANTI_ALIAS_FLAG);
            p.setTextSize(72); p.setColor(Color.BLACK);
            canvas.drawText("Welcome to the library",100,650,p);
            canvas.drawText("Today's recommendations",100,1500,p);
            a.edit(image);
            shadowOf(Looper.getMainLooper()).idle();
            TextView send=label(a,"翻译选区");
            CropView view=(CropView)((LinearLayout)send.getParent().getParent()).getChildAt(1);
            int w=view.getWidth(),h=view.getHeight();
            touch(view,0,w*.09f,h*.19f);
            touch(view,1,w*.85f,h*.29f);
            assertTrue(send.isEnabled());
            assertNull(FakeTranslation.image);
            Rect r=view.selected();
            send.performClick();
            idleUntil(a,"欢迎来到图书馆");
            byte[] data=android.util.Base64.decode(FakeTranslation.image,0);
            Bitmap decoded=BitmapFactory.decodeByteArray(data,0,data.length);
            assertEquals(r.width(),decoded.getWidth());
            assertEquals(r.height(),decoded.getHeight());
            assertTrue(label(a,"复制译文").isEnabled());
            label(a,"复制译文").performClick();
            assertEquals("欢迎来到图书馆",a.getSystemService(ClipboardManager.class).getPrimaryClip().getItemAt(0).getText());
            render(a,"screen-translated");
            assertEquals(Profile.Language.ZH,FakeTranslation.last.to);
            label(a,"换语言/场景").performClick();
            AlertDialog dialog=latest();
            choose(dialog,"简体中文 ▾",Profile.Language.JA.ordinal()-1);
            choose(dialog,"通用 ▾",Profile.Domain.GAME.ordinal());
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            idleUntil(a,"図書館へようこそ");
            label(a,"屏幕选区  ·  日语");
            assertEquals(Profile.Language.JA,FakeTranslation.last.to);
            assertEquals(Profile.Domain.GAME,FakeTranslation.last.domain);
            assertArrayEquals(data,android.util.Base64.decode(FakeTranslation.image,0));
            assertNull(find(a.getWindow().getDecorView(),"欢迎来到图书馆"));
        }
    }
    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE) public void frozenScreenToMovablePanel() throws Exception {
        try(ActivityController<CaptureActivity> ctrl=Robolectric.buildActivity(CaptureActivity.class).setup()){
            CaptureActivity a=ctrl.get();
            Bitmap image=Bitmap.createBitmap(1260,2720,Bitmap.Config.ARGB_8888);
            image.eraseColor(Color.WHITE);
            Canvas canvas=new Canvas(image);
            Paint p=new Paint(Paint.ANTI_ALIAS_FLAG);
            p.setTextSize(72); p.setColor(Color.BLACK);
            canvas.drawText("Welcome to the library",100,650,p);
            canvas.drawText("Today's recommendations",100,1500,p);
            a.edit(image);
            shadowOf(Looper.getMainLooper()).idle();
            TextView send=label(a,"翻译选区");
            assertFalse(send.isEnabled());
            LinearLayout page=(LinearLayout)send.getParent().getParent();
            CropView view=(CropView)page.getChildAt(1);
            int w=view.getWidth(),h=view.getHeight();
            assertTrue(w>0 && h>0);
            touch(view,0,w*.85f,h*.29f);
            touch(view,1,w*.09f,h*.19f);
            assertTrue(send.isEnabled());
            assertNull(find(page,"正在翻译选区…"));
            Rect r=view.selected();
            render(a,"screen-crop");
            send.performClick();
            idleUntil(a,"请在幕间译「翻译设置」中保存 DeepSeek API Key。");
            label(a,"屏幕选区  ·  简体中文");
            Bitmap region=ReflectionHelpers.getField(a,"region");
            assertEquals(r.width(),region.getWidth());
            assertEquals(r.height(),region.getHeight());
            assertNotSame(image,region);
            assertTrue(label(a,"重试").isEnabled());
            assertFalse(label(a,"复制译文").isEnabled());
            assertTrue(a.getWindow().getAttributes().y>h/2);
            render(a,"screen-result");
            label(a,"上下移").performClick();
            assertTrue(a.getWindow().getAttributes().y<h/2);
            label(a,"收起").performClick();
            label(a,"展开").performClick();
            label(a,"关闭").performClick();
            assertTrue(a.isFinishing());
        }
    }
}