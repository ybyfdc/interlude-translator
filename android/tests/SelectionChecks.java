package cn.mujianyi.mobile;
import android.app.*;
import android.content.*;
import android.content.pm.*;
import android.text.Selection;
import android.text.Spannable;
import android.view.*;
import android.widget.*;
import java.util.*;
import org.junit.Test;
import org.junit.runner.RunWith;
import static org.junit.Assert.*;
import org.robolectric.*;
import org.robolectric.annotation.*;
import org.robolectric.android.controller.ActivityController;
import static org.robolectric.Shadows.shadowOf;
import static cn.mujianyi.mobile.AndroidChecks.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk=35,qualifiers="w420dp-h906dp-xxhdpi")
public class SelectionChecks {
    static final String EXAMPLE="Please verify your email address.";
    private static void allowed(Activity a) {
        assertEquals(0,a.getWindow().getAttributes().flags & WindowManager.LayoutParams.FLAG_SECURE);
    }
    @Test public void screenshotsAllowedEverywhere(){
        try(ActivityController<MainActivity> m=Robolectric.buildActivity(MainActivity.class).setup();
            ActivityController<TranslateActivity> t=Robolectric.buildActivity(TranslateActivity.class).setup();
            ActivityController<ClipboardTranslateActivity> p=Robolectric.buildActivity(ClipboardTranslateActivity.class).setup();
            ActivityController<ImageActivity> i=Robolectric.buildActivity(ImageActivity.class).setup()){
            allowed(m.get());allowed(t.get());allowed(p.get());allowed(i.get());
        }
    }
    static EditText byHint(View view,String hint){
        if (view instanceof EditText && hint.contentEquals(((EditText)view).getHint())) return (EditText)view;
        if (view instanceof ViewGroup) for(int i=0;i<((ViewGroup)view).getChildCount();i++){
            EditText field=byHint(((ViewGroup)view).getChildAt(i),hint);
            if(field!=null) return field;
        }
        return null;
    }
    @Test public void passwordMaskedIncludingNewestCharacter(){
        try(ActivityController<MainActivity> ctrl=Robolectric.buildActivity(MainActivity.class).setup()){
            MainActivity a=ctrl.get();
            section(a,"翻译设置");
            EditText key=byHint(a.getWindow().getDecorView(),"DeepSeek API Key");
            key.requestFocus();
            key.setText("abcd");
            key.append("z");
            assertEquals("•••••",key.getTransformationMethod().getTransformation(key.getText(),key).toString());
            assertEquals("abcdz",key.getText().toString());
            assertNull(key.getCustomSelectionActionModeCallback());
        }
    }
    @Test public void standardTranslateActionWithAndWithoutMime() throws Exception {
        Context app=RuntimeEnvironment.getApplication();
        for(String type:new String[]{null,"text/plain"}){
            Intent i=new Intent(Intent.ACTION_TRANSLATE).setType(type).putExtra(Intent.EXTRA_TEXT,"selected phrase");
            List<ResolveInfo> items=app.getPackageManager().queryIntentActivities(i,PackageManager.MATCH_DEFAULT_ONLY);
            assertEquals(1,items.size());
            assertEquals("aha翻译",items.get(0).loadLabel(app.getPackageManager()).toString());
            try(ActivityController<TranslateActivity> c=Robolectric.buildActivity(TranslateActivity.class,i).setup()){
                label(c.get(),"selected phrase");
                idleUntil(c.get(),"请在幕间译「翻译设置」中保存 DeepSeek API Key。");
            }
        }
    }
    private void verifySent(Activity a,String expected){
        Intent sent=shadowOf(a).getNextStartedActivity();
        assertNotNull(sent);
        assertEquals(expected,sent.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT));
        assertTrue(sent.getBooleanExtra(Intent.EXTRA_PROCESS_TEXT_READONLY,false));
        assertEquals(TranslateActivity.class.getName(),sent.getComponent().getClassName());
        assertNull(shadowOf(a).getNextStartedActivity());
    }
    @Test public void inAppSelectionActionWithoutAnySystemProviders(){
        try(ActivityController<MainActivity> ctrl=Robolectric.buildActivity(MainActivity.class).setup()){
            MainActivity a=ctrl.get();
            section(a,"使用帮助");
            TextView example=label(a,EXAMPLE);
            example.requestFocus();
            Selection.setSelection((Spannable)example.getText(),7,13);
            ActionMode.Callback callback=example.getCustomSelectionActionModeCallback();
            assertNotNull(callback);
            ActionMode mode=example.startActionMode(callback,ActionMode.TYPE_FLOATING);
            assertNotNull(mode);
            Menu menu=mode.getMenu();
            MenuItem action=null;
            for(int i=0;i<menu.size();i++) if("aha翻译".contentEquals(menu.getItem(i).getTitle())) action=menu.getItem(i);
            assertNotNull(action);
            assertTrue(action.isVisible());
            assertTrue(callback.onActionItemClicked(mode,action));
            verifySent(a,"verify");
        }
    }
    @Test public void duplicateRemovedAndOtherActionsPreserved(){
        try(ActivityController<MainActivity> ctrl=Robolectric.buildActivity(MainActivity.class).setup()){
            MainActivity a=ctrl.get();
            section(a,"使用帮助");
            TextView example=label(a,EXAMPLE);
            ActionMode.Callback callback=example.getCustomSelectionActionModeCallback();
            Menu menu=new PopupMenu(a,example).getMenu();
            MenuItem copy=menu.add("复制");
            callback.onCreateActionMode(null,menu);
            MenuItem own=menu.add("aha翻译").setIntent(new Intent(a,TranslateActivity.class).setAction(Intent.ACTION_PROCESS_TEXT));
            MenuItem other=menu.add("查词").setIntent(new Intent(Intent.ACTION_PROCESS_TEXT).setClassName("other.test","test.Dictionary"));
            callback.onPrepareActionMode(null,menu);
            assertFalse(callback.onPrepareActionMode(null,menu));
            assertFalse(own.isVisible());
            assertTrue(copy.isVisible());assertTrue(other.isVisible());
            assertFalse(callback.onActionItemClicked(null,copy));
            assertEquals(4,menu.size());
        }
    }
    @Test public void fallbackNeverSendsUnselectedExample(){
        try(ActivityController<MainActivity> ctrl=Robolectric.buildActivity(MainActivity.class).setup()){
            MainActivity a=ctrl.get();
            section(a,"使用帮助");
            label(a,"翻译选中文字").performClick();
            assertNull(shadowOf(a).getNextStartedActivity());
            TextView example=label(a,EXAMPLE);
            Selection.setSelection((Spannable)example.getText(),24,19);
            label(a,"翻译选中文字").performClick();
            verifySent(a,"email");
        }
    }
    @Test public void draftSelectionBeforeFullText(){
        try(ActivityController<MainActivity> ctrl=Robolectric.buildActivity(MainActivity.class).setup()){
            MainActivity a=ctrl.get();
            EditText field=byHint(a.getWindow().getDecorView(),"输入或粘贴要翻译的内容");
            assertNotNull(field.getCustomSelectionActionModeCallback());
            field.setText("before Hello after");
            field.setSelection(7,12);
            label(a,"翻译").performClick();
            verifySent(a,"Hello");
            field.setSelection(0);
            label(a,"翻译").performClick();
            verifySent(a,"before Hello after");
        }
    }
}