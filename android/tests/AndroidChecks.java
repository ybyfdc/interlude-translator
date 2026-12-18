package cn.mujianyi.mobile;
import android.app.*;
import android.content.*;
import android.content.pm.*;
import android.graphics.*;
import android.net.Uri;
import android.os.*;
import android.view.*;
import android.widget.*;
import java.io.*;
import java.util.*;
import org.junit.Test;
import org.junit.runner.RunWith;
import static org.junit.Assert.*;
import org.robolectric.*;
import org.robolectric.annotation.*;
import org.robolectric.android.controller.ActivityController;
import static org.robolectric.Shadows.shadowOf;

@RunWith(RobolectricTestRunner.class)
@Config(sdk=35,qualifiers="w390dp-h844dp-xxhdpi")
public class AndroidChecks {
    static TextView find(View v,String text) {
        if (v instanceof TextView && text.contentEquals(((TextView)v).getText())) return (TextView)v;
        if (v instanceof ViewGroup) for (int i=0;i<((ViewGroup)v).getChildCount();i++) {
            TextView t=find(((ViewGroup)v).getChildAt(i),text);
            if (t!=null) return t;
        }
        return null;
    }
    static TextView label(Activity activity,String s) {
        TextView t=find(activity.getWindow().getDecorView(),s);
        assertNotNull(s,t);
        return t;
    }
    static AlertDialog latest() {
        shadowOf(Looper.getMainLooper()).idle();
        return org.robolectric.shadows.ShadowAlertDialog.getLatestAlertDialog();
    }
    static void choose(AlertDialog parent,String caption,int position) {
        TextView b=find(parent.getWindow().getDecorView(),caption);
        assertNotNull(caption,b);
        b.performClick();
        AlertDialog list=latest();
        assertNotSame(parent,list);
        ListView items=list.getListView();
        items.performItemClick(items.getAdapter().getView(position,null,items),position,position);
        shadowOf(Looper.getMainLooper()).idle();
    }
    @Test public void switchSwapAndRejectSameLanguage() {
        try(ActivityController<MainActivity> ctrl=Robolectric.buildActivity(MainActivity.class).setup()) {
            MainActivity a=ctrl.get();
            label(a,Profile.DEFAULT.label()).performClick();
            AlertDialog dialog=latest();
            View v=dialog.getWindow().getDecorView();
            assertFalse(find(v,"⇄").isEnabled());
            choose(dialog,"自动识别 ▾",Profile.Language.EN.ordinal());
            find(v,"⇄").performClick();
            choose(dialog,"英语 ▾",Profile.Language.ZH.ordinal()-1);
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            assertTrue(dialog.isShowing());
            assertEquals(Profile.DEFAULT.label(),LanguagePicker.load(a).label());
            choose(dialog,"简体中文 ▾",Profile.Language.EN.ordinal());
            choose(dialog,"通用 ▾",Profile.Domain.DEV.ordinal());
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            assertEquals(Profile.Language.EN,LanguagePicker.load(a).from);
            assertEquals(Profile.Language.ZH,LanguagePicker.load(a).to);
            label(a,"英语 → 简体中文  ·  软件开发  ▾");
        }
    }
    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE) public void changeDomainAndRetranslateWithoutKey() throws Exception {
        Intent i=new Intent(Intent.ACTION_PROCESS_TEXT).setType("text/plain").putExtra(Intent.EXTRA_PROCESS_TEXT,"Race condition");
        try(ActivityController<TranslateActivity> ctrl=Robolectric.buildActivity(TranslateActivity.class,i).setup()) {
            TranslateActivity a=ctrl.get();
            idleUntil(a,"请先在幕间译首页保存 DeepSeek API Key。");
            label(a,Profile.DEFAULT.label()).performClick();
            AlertDialog dialog=latest();
            choose(dialog,"通用 ▾",Profile.Domain.DEV.ordinal());
            assertEquals("保存并重译",dialog.getButton(AlertDialog.BUTTON_POSITIVE).getText());
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            idleUntil(a,"竞态条件");
            assertTrue(label(a,"复制译文").isEnabled());
            label(a,"Race condition  ·  本地词表");
            render(a,"local-term");
            label(a,"换语言/场景").performClick();
            AlertDialog modify=latest();
            choose(modify,"简体中文 ▾",Profile.Language.JA.ordinal()-1);
            modify.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            idleUntil(a,"请先在幕间译首页保存 DeepSeek API Key。");
            assertFalse(label(a,"复制译文").isEnabled());
            assertNull(find(a.getWindow().getDecorView(),"竞态条件"));
            assertEquals(Profile.Language.JA,LanguagePicker.load(a).to);
        }
    }
    @Test public void previewLanguageChangeDoesNotSubmit() {
        Intent i=new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT,"debug");
        try(ActivityController<TranslateActivity> ctrl=Robolectric.buildActivity(TranslateActivity.class,i).setup()){
            TranslateActivity a=ctrl.get();
            label(a,Profile.DEFAULT.label()).performClick();
            AlertDialog dialog=latest();
            choose(dialog,"通用 ▾",Profile.Domain.DEV.ordinal());
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            label(a,"已匹配本地词表，点「翻译」查看，无需联网。");
            assertFalse(label(a,"复制译文").isEnabled());
            label(a,"翻译").performClick();
            label(a,"调试");
        }
    }
    @Test public void resolvesSystemMenu() {
        Context app=RuntimeEnvironment.getApplication();
        PackageManager pm=app.getPackageManager();
        Intent intent=new Intent(Intent.ACTION_PROCESS_TEXT).setType("text/plain").addCategory(Intent.CATEGORY_DEFAULT);
        List<ResolveInfo> entries=pm.queryIntentActivities(intent,0);
        assertEquals(1,entries.size());
        ResolveInfo item=entries.get(0);
        assertEquals("aha翻译",item.loadLabel(pm).toString());
        assertEquals("cn.mujianyi.mobile.TranslateActivity",item.activityInfo.name);
        assertTrue(item.activityInfo.exported);
        assertEquals(1,pm.queryIntentActivities(new Intent(Intent.ACTION_SEND).setType("image/png"),0).size());
        List<ResolveInfo> textShares=pm.queryIntentActivities(new Intent(Intent.ACTION_SEND).setType("text/plain"),0); assertEquals(1,textShares.size()); assertEquals("幕间译",textShares.get(0).loadLabel(pm).toString());
    }
    static void render(Activity a,String name) throws Exception {
        View v=a.getWindow().getDecorView();
        Bitmap b=Bitmap.createBitmap(v.getWidth(),v.getHeight(),Bitmap.Config.ARGB_8888);
        v.draw(new Canvas(b));
        try(FileOutputStream file=new FileOutputStream("work/"+name+".png")){
            Bitmap small=Bitmap.createScaledBitmap(b,b.getWidth()/2,b.getHeight()/2,true);
            small.compress(Bitmap.CompressFormat.PNG,100,file);
        }
    }
    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE) public void homepageAndFilePicker() throws Exception {
        try (ActivityController<MainActivity> ctrl = Robolectric.buildActivity(MainActivity.class).setup()) {
            MainActivity a=ctrl.get(); shadowOf(Looper.getMainLooper()).idle(); render(a,"home");
            assertTrue(label(a,"Please verify your email address.").isTextSelectable());
            label(a,"选择截图或图片").performClick();
            Intent chooser=shadowOf(a).getNextStartedActivity();
            assertEquals(Intent.ACTION_OPEN_DOCUMENT,chooser.getAction());
            assertEquals("image/*",chooser.getType());
            label(a,"翻译").performClick();
            assertNull(shadowOf(a).getNextStartedActivity());
        }
    }
    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE) public void selectedTextGoesStraightToTranslation() throws Exception {
        Intent intent=new Intent(Intent.ACTION_PROCESS_TEXT).setType("text/plain").putExtra(Intent.EXTRA_PROCESS_TEXT,"marketplace");
        try (ActivityController<TranslateActivity> ctrl = Robolectric.buildActivity(TranslateActivity.class,intent).setup()) {
            TranslateActivity a=ctrl.get();
            label(a,"marketplace");
            idleUntil(a,"请先在幕间译首页保存 DeepSeek API Key。");
            assertFalse(label(a,"复制译文").isEnabled());
            label(a,"收起").performClick();
            assertFalse(label(a,"marketplace").isShown());
            label(a,"展开").performClick();
            assertTrue(label(a,"marketplace").isShown());
            render(a,"selection");
            View grip=label(a,"⠿  幕间译");
            int y=a.getWindow().getAttributes().y;
            touch(grip,0,10,10);
            touch(grip,2,10,90);
            touch(grip,1,10,90);
            assertTrue("drag did not move dialog",a.getWindow().getAttributes().y>y);
            label(a,"上下移").performClick();
            label(a,"关闭").performClick();
            assertTrue(a.isFinishing());
        }
    }
    static void idleUntil(Activity a,String text) throws Exception {
        for(int n=0;n<120;n++){
            shadowOf(Looper.getMainLooper()).idle();
            if (find(a.getWindow().getDecorView(),text)!=null) return;
            Thread.sleep(15);
        }
        label(a,text);
    }
    @Test @Config(qualifiers="w640dp-h320dp-land-mdpi")
    public void landscapeKeepsActions() {
        Intent i=new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT,"Long words\n".repeat(300));
        try (ActivityController<TranslateActivity> ctrl = Robolectric.buildActivity(TranslateActivity.class,i).setup()) {
            TranslateActivity a=ctrl.get();
            shadowOf(Looper.getMainLooper()).idle();
            Button close=(Button)label(a,"关闭");
            android.graphics.Rect visible=new android.graphics.Rect();
            assertTrue(close.getGlobalVisibleRect(visible));
            assertTrue("button clipped: "+visible,visible.height()>=40);
            assertTrue(label(a,"翻译").isEnabled());
        }
    }
    @Test public void clipboardRequiresConfirmation() {
        Context app=RuntimeEnvironment.getApplication();
        app.getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("test","Do not automatically send"));
        try (ActivityController<ClipboardTranslateActivity> ctrl=Robolectric.buildActivity(ClipboardTranslateActivity.class).setup()){
            ClipboardTranslateActivity a=ctrl.get();
            ctrl.windowFocusChanged(true);
            shadowOf(Looper.getMainLooper()).idle();
            label(a,"Do not automatically send");
            assertTrue(label(a,"翻译").isEnabled());
            assertFalse(label(a,"复制译文").isEnabled());
        }
    }
    static void touch(View v,int action,float x,float y){
        MotionEvent event=MotionEvent.obtain(0,100,action,x,y,0);
        v.dispatchTouchEvent(event);event.recycle();
    }
    @Test public void dragAcrossLetterboxAndRescale() {
        Context c=RuntimeEnvironment.getApplication();
        Bitmap b=Bitmap.createBitmap(400,200,Bitmap.Config.ARGB_8888);
        boolean[] valid={false};
        CropView v=new CropView(c,b,ok -> valid[0]=ok);
        v.layout(0,0,200,300);
        assertNull(v.selected());
        touch(v,0,150,175);
        touch(v,2,50,125);
        touch(v,1,50,125);
        assertTrue(valid[0]);
        assertEquals(new Rect(100,50,300,150),v.selected());
        v.layout(0,0,300,200);
        assertEquals(new Rect(100,50,300,150),v.selected());
        touch(v,0,90,95);
        touch(v,1,91,95);
        assertFalse(valid[0]);
        assertNull(v.selected());
        v.selectAll();
        assertEquals(new Rect(0,0,400,200),v.selected());
    }
    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE) public void cropEncodingIsBounded() throws Exception {
        Bitmap b=Bitmap.createBitmap(320,240,Bitmap.Config.ARGB_8888);
        b.eraseColor(Color.RED);
        Canvas c=new Canvas(b);
        Paint p=new Paint();
        p.setColor(Color.BLUE);
        Rect inner=new Rect(20,40,120,120);
        c.drawRect(inner,p);
        byte[] jpeg=android.util.Base64.decode(ImageActivity.jpeg(b,inner),0);
        Bitmap stage=BitmapFactory.decodeByteArray(jpeg,0,jpeg.length);
        assertEquals(100,stage.getWidth());assertEquals(80,stage.getHeight());
        assertTrue(Color.blue(stage.getPixel(50,40))>210);
        assertTrue(Color.red(stage.getPixel(0,0))<30);
    }
    @Test public void rejectFileAndRemoteInputs() {
        for(String path:new String[]{"file:///private","https://example.invalid/x","data:,some"}){
            Intent intent=new Intent(Intent.ACTION_SEND).setType("image/jpeg").putExtra(Intent.EXTRA_STREAM,Uri.parse(path));
            assertNull(ImageActivity.sharedImage(intent));
        }
        Intent i=new Intent(Intent.ACTION_SEND).setType("image/png");
        i.setClipData(ClipData.newRawUri("image",Uri.parse("content://example.test/demo")));
        assertEquals(Uri.parse("content://example.test/demo"),ImageActivity.sharedImage(i));
    }
    @Test @GraphicsMode(GraphicsMode.Mode.NATIVE) public void imagePreviewOnlySendsAfterTap() throws Exception {
        Context app=RuntimeEnvironment.getApplication();
        Uri uri=Uri.parse("content://example.test/local.png");
        ByteArrayOutputStream os=new ByteArrayOutputStream();
        Bitmap b=Bitmap.createBitmap(420,600,Bitmap.Config.ARGB_8888);
        b.eraseColor(Color.BLUE);
        b.compress(Bitmap.CompressFormat.PNG,100,os);
        shadowOf(app.getContentResolver()).registerInputStreamSupplier(uri,() -> new ByteArrayInputStream(os.toByteArray()));
        assertNotNull(ImageActivity.decode(app.getContentResolver(),uri)); Intent i=new Intent(Intent.ACTION_SEND).setType("image/png").putExtra(Intent.EXTRA_STREAM,uri);
        try(ActivityController<ImageActivity> ctrl=Robolectric.buildActivity(ImageActivity.class,i).setup()) {
            ImageActivity a=ctrl.get();
            idleUntil(a,"在图上拖动框选文字，或点「整图」。确认后才会把选区发送给 DeepSeek。");
            assertFalse(label(a,"翻译选区").isEnabled());
            label(a,"整图").performClick();
            assertTrue(label(a,"翻译选区").isEnabled());
            label(a,"翻译选区").performClick();
            idleUntil(a,"请先在幕间译首页保存 DeepSeek API Key。");
            label(a,"重新框选").performClick();
            assertTrue(label(a,"翻译选区").isEnabled());
        }
    }
}