package cn.mujianyi.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.accessibilityservice.AccessibilityServiceInfo;
import android.view.accessibility.AccessibilityManager;
import android.provider.Settings;
import android.app.StatusBarManager;
import android.content.*;
import android.graphics.drawable.Icon;
import android.os.Build;
import android.os.Bundle;
import android.text.InputType;
import android.view.*;
import android.widget.*;
import static cn.mujianyi.mobile.Ui.*;

public final class MainActivity extends Activity {
    private static final String TILE_HELP = "下拉控制中心，点编辑，把「翻译剪贴板」拖到常用按钮。";
    private EditText keyField;
    private Button languages;
    private TextView status, serviceSummary, floatSummary;
    private ScrollView scroll;
    private LinearLayout openSection;
    private Button floatSettings, testFloat, toggleFloat, compatibility;
    private TextView floatStatus;
    private boolean awaitingPermission;
    private final Runnable refreshStatus = this::refreshFloat;
    private boolean floatEnabled;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        scroll=new ScrollView(this);
        scroll.setBackgroundColor(PAPER);
        LinearLayout page=box(this,false,18);
        scroll.addView(page);
        LinearLayout brand=box(this,true,0);
        brand.setGravity(Gravity.CENTER_VERTICAL);
        ImageView logo=new ImageView(this);
        logo.setImageResource(icon("app_icon"));
        brand.addView(logo,dp(40),dp(40));
        TextView title=text(this,"幕间译",25,INK,true);
        title.setPadding(dp(10),0,0,0);
        brand.addView(title);
        add(page,brand,2);

        LinearLayout input=box(this,false,14);
        input.setBackground(shape(this,WHITE,22));
        add(page,input,18);
        languages=button(this,LanguagePicker.load(this).label(),false,v ->
            new LanguagePicker(this,LanguagePicker.load(this),false,p -> languages.setText(p.label())));
        add(input,languages,0);
        EditText draft = new EditText(this);
        draft.setHint("输入或粘贴要翻译的内容");
        draft.setTextSize(17);
        draft.setTextColor(INK);
        draft.setHintTextColor(MUTED);
        draft.setMinLines(4);
        draft.setMaxLines(7);
        draft.setGravity(Gravity.TOP | Gravity.START);
        draft.setBackground(null);
        draft.setPadding(dp(6),dp(6),dp(6),dp(6));
        draft.setSaveEnabled(false);
        draft.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        SelectionMenu.attach(draft);
        add(input,draft,12);
        LinearLayout actions = box(this,true,0);
        Button clear=button(this,"清空",false,v -> draft.setText(""));
        clear.setBackgroundResource(android.R.drawable.list_selector_background);
        clear.setTextColor(MUTED);
        actions.addView(clear,dp(76),-2);
        item(actions,button(this,"翻译",true,v -> SelectionMenu.translate(draft,true)));
        add(input,actions,10);

        LinearLayout tools=box(this,true,0);
        item(tools,quickAction("选择截图或图片","home_photo",v -> {
            try {
                startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT)
                    .addCategory(Intent.CATEGORY_OPENABLE).setType("image/*"),71);
            } catch (ActivityNotFoundException e) {
                Toast.makeText(this,"请从相册将图片分享给幕间译。",Toast.LENGTH_LONG).show();
            }
        }));

        item(tools,quickAction("个人术语库","home_book",v ->
            new Glossary(this,LanguagePicker.load(this)).manage(this)));
        add(page,tools,12);

        LinearLayout menu=box(this,false,0);
        menu.setBackground(shape(this,WHITE,20));
        add(page,menu,18);
        floatSummary=text(this,"",14,MUTED,false);
        LinearLayout crossApp=section(menu,"划词悬浮窗",floatSummary);
        floatStatus=text(this,"正在检查服务…",14,PURPLE,true);
        add(crossApp,floatStatus,7);
        SharedPreferences floating=getSharedPreferences("floating",MODE_PRIVATE);
        Switch smart=new Switch(this), position=new Switch(this), assist=new Switch(this);
        smart.setText("智能划词");
        position.setText("按选区位置避让");
        assist.setText("兼容取词");
        for (Switch option:new Switch[]{smart,position,assist}) {
            option.setMinHeight(dp(46));
            option.setTextSize(16);
            option.setTextColor(INK);
            tint(option);
            add(crossApp,option,0);
        }
        smart.setChecked(floating.getBoolean("smart",true));
        position.setChecked(floating.getBoolean("position",false));
        assist.setChecked(floating.getBoolean("assist",false));
        TextView hint=text(this,"",14,MUTED,false);
        add(crossApp,hint,2);
        Runnable explain=() -> {
            position.setVisibility(smart.isChecked() ? View.VISIBLE : View.GONE);
            assist.setVisibility(position.getVisibility());
            hint.setText(smart.isChecked()
                ? (assist.isChecked() ? "选词或点「复制」后找 aha翻译。绿色可预览，紫色可粘贴。" : "选词后点 aha翻译。没反应可开「兼容取词」。")
                    + "关闭智能划词可恢复常驻。"
                : "点浮钮可粘贴或框选，长按可隐藏。");
        };
        explain.run();
        Runnable apply=() -> {
            floating.edit().putBoolean("smart",smart.isChecked()).putBoolean("position",position.isChecked()).putBoolean("assist",assist.isChecked()).apply();
            explain.run();
            SelectionService s=SelectionService.connected;
            if (s!=null) s.configure(smart.isChecked(),position.isChecked());
        };
        smart.setOnCheckedChangeListener((v,on)->{
            apply.run();
            if (!on) {
                floating.edit().putBoolean("hidden",false).apply();
                SelectionService s=SelectionService.connected;
                if (s!=null && s.isHidden()) s.setHidden(false);
            }
        });
        assist.setOnCheckedChangeListener((v,on)->{
            if (!on) { apply.run(); return; }
            new AlertDialog.Builder(this).setTitle("允许兼容取词？")
                .setMessage("有些应用只通知长按，或只给选区范围。开启后会查询被长按或选中的控件，可能接收到整段内容。只提取有效选区，不遍历页面。收到「复制」按钮点击事件时会显示临时浮钮，仅在你点「粘贴」后读取剪贴板。点浮钮并确认后才会联网翻译。应用未提供选区时仍需手动复制或框选。")
                .setPositiveButton("开启取词",(dialog,which)->apply.run())
                .setNegativeButton("取消",(dialog,which)->assist.setChecked(false))
                .setOnCancelListener(dialog->assist.setChecked(false)).show();
        });
        position.setOnCheckedChangeListener((v,on)->{
            if (!on) { apply.run(); return; }
            new AlertDialog.Builder(this).setTitle("允许读取选区位置？")
                .setMessage("无障碍服务具有读取窗口内容的权限。开启避让后，仅查询当前选区所在控件，可能接收到整段文字。用字符或控件位置安排浮钮，不遍历页面，不保存整段内容。浮钮预览经你确认后才会联网翻译。")
                .setPositiveButton("开启避让",(dialog,which)->apply.run())
                .setNegativeButton("靠边显示",(dialog,which)->position.setChecked(false))
                .setOnCancelListener(dialog->position.setChecked(false)).show();
        });
        LinearLayout controls=box(this,true,0);
        testFloat=button(this,"测试悬浮窗",true,v -> testWindow());
        toggleFloat=button(this,"隐藏悬浮窗",false,v -> {
            SelectionService s=SelectionService.connected;
            if (s!=null) s.setHidden(!s.isHidden());
            else openFloatSettings();
        });
        item(controls,testFloat);
        item(controls,toggleFloat);
        add(crossApp,controls,10);
        LinearLayout modes=box(this,true,0);
        floatSettings=button(this,"无障碍设置",false,v -> openFloatSettings());
        compatibility=button(this,"兼容模式",false,v -> changeMode());
        item(modes,floatSettings);
        item(modes,compatibility);
        add(crossApp,modes,8);
        serviceSummary=text(this,"",14,MUTED,false);
        LinearLayout settings=section(menu,"翻译设置",serviceSummary);
        status = text(this,"",15,PURPLE,true);
        add(settings,status,6);
        add(settings,text(this,"本地词库未命中时，文字或确认的图片选区会发给 DeepSeek，按量计费。请避开敏感内容。",14,MUTED,false),7);
        keyField = new EditText(this);
        keyField.setSingleLine(true);
        keyField.setSaveEnabled(false);
        keyField.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        keyField.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        // Never briefly reveal the last typed character while screenshots are enabled.
        keyField.setTransformationMethod(new android.text.method.PasswordTransformationMethod() {
            @Override public CharSequence getTransformation(CharSequence secret, View view) {
                return new CharSequence() {
                    @Override public int length() { return secret.length(); }
                    @Override public char charAt(int i) { return '•'; }
                    @Override public CharSequence subSequence(int start,int end) {
                        return new String(new char[end-start]).replace((char)0,'•');
                    }
                    @Override public String toString() { return subSequence(0,length()).toString(); }
                };
            }
        });
        keyField.setHint("DeepSeek API Key");
        keyField.setTextSize(16);
        add(settings,keyField,6);
        LinearLayout keys = box(this,true,0);
        item(keys,button(this,"删除密钥",false,v -> {
            try { KeyVault.clear(this); keyField.setText(""); keyStatus(false,"已删除密钥。"); }
            catch (Exception ex) { status.setText("删除失败，请重试。"); }
        }));
        item(keys,button(this,"保存密钥",true,v -> {
            String value = keyField.getText().toString().trim();
            if (value.isEmpty() || value.matches(".*\\s+.*")) { keyField.setError("请输入完整密钥，去掉空格和换行"); return; }
            try {
                KeyVault.save(this,value);
                keyField.setText("");
                keyStatus(true,"密钥已加密保存");
            } catch (Exception ex) { status.setText("保存失败，请检查手机安全设置后重试。"); }
        }));
        add(settings,keys,6);
        try {
            boolean saved=KeyVault.load(this)!=null;
            keyStatus(saved,saved ? "已配置 DeepSeek 密钥" : "首次联网翻译，请先保存密钥");
        } catch (Exception ex) { keyStatus(false,"无法读取密钥，请重新保存。"); }

        Switch study=new Switch(this);
        study.setText("英语学习");
        study.setTextColor(PURPLE);
        study.setTextSize(15);
        study.setMinHeight(dp(48));
        study.setPadding(dp(8),0,dp(4),0);
        SharedPreferences options=getSharedPreferences("learning",MODE_PRIVATE);
        study.setChecked(options.getBoolean("enabled",false));
        study.setOnCheckedChangeListener((v,on)->options.edit().putBoolean("enabled",on).apply());
        tint(study);
        add(settings,study,10);
        add(settings,text(this,"英译中时，为 1 至 5 个英文单词展示音标、释义和例句。",13,MUTED,false),0);

        LinearLayout demo=section(menu,"使用帮助",text(this,"",14,MUTED,false));
        add(demo,text(this,"划词试译",16,INK,true),6);
        add(demo,text(this,"长按下方英文选词，再点「aha翻译」。未命中本地词库时会将选中文字发给 DeepSeek。",14,MUTED,false),8);
        TextView sample = text(this,"Please verify your email address.",17,PURPLE,true);
        sample.setTextIsSelectable(true);
        SelectionMenu.attach(sample);
        add(demo,sample,12);
        add(demo,button(this,"翻译选中文字",false,v -> SelectionMenu.translate(sample,false)),10);

        add(demo,text(this,"屏幕框选",16,INK,true),18);
        TextView captureHelp = text(this,"在控制中心添加「框选翻译」。点开后允许截屏，框住文字再确认。也可从相册分享截图。",14,MUTED,false);
        if (Build.VERSION.SDK_INT >= 33)
            add(demo,button(this,"添加「框选翻译」快捷按钮",true,v -> addTile(captureHelp,true)),10);
        add(demo,captureHelp,8);

        add(demo,text(this,"剪贴板翻译",16,INK,true),18);
        add(demo,text(this,"选词菜单里没有「aha翻译」时，可用「分享 → 幕间译」，或复制后点「翻译剪贴板」。",14,MUTED,false),6);
        TextView tileStatus = text(this,TILE_HELP,14,MUTED,false);
        if (Build.VERSION.SDK_INT >= 33) {
            add(demo,button(this,"添加控制中心快捷按钮",false,v -> addTile(tileStatus,false)),10);
        }
        add(demo,tileStatus,8);
        add(demo,text(this,"幕间译  ·  0.8.2",13,MUTED,false),15);
        page.setFocusableInTouchMode(true);
        page.requestFocus();
        setContentView(scroll);
        inset(this,scroll);
    }

    @Override protected void onResume() {
        super.onResume();
        languages.setText(LanguagePicker.load(this).label());
        SelectionService.statusChanged=refreshStatus;
        refreshFloat();
    }

    @Override protected void onPause() {
        if (SelectionService.statusChanged==refreshStatus) SelectionService.statusChanged=null;
        super.onPause();
    }

    private void refreshFloat() {
        SelectionService service=SelectionService.connected;
        AccessibilityManager manager=getSystemService(AccessibilityManager.class);
        floatEnabled=service!=null;
        if (!floatEnabled && manager!=null) {
            for (AccessibilityServiceInfo info : manager.getEnabledAccessibilityServiceList(AccessibilityServiceInfo.FEEDBACK_ALL_MASK)) {
                if (info.getResolveInfo()==null || info.getResolveInfo().serviceInfo==null) continue;
                android.content.pm.ServiceInfo entry=info.getResolveInfo().serviceInfo;
                if (getPackageName().equals(entry.packageName) && SelectionService.class.getName().equals(entry.name)) {
                    floatEnabled=true;
                    break;
                }
            }
        }
        if (service!=null && awaitingPermission && Settings.canDrawOverlays(this)) {
            awaitingPermission=false;
            service.switchMode(true);
            return;
        }
        if (service!=null && service.compatibility() && !Settings.canDrawOverlays(this)) {
            service.switchMode(false);
            return;
        }
        String summary=service==null ? (floatEnabled ? "未连接" : "未开启")
            : service.isHidden() ? "已暂停" : service.isSmart()
                ? (getSharedPreferences("floating",MODE_PRIVATE).getBoolean("assist",false) ? "智能 · 兼容" : "智能")
                : "常驻";
        floatSummary.setText(summary);
        floatSummary.setTextColor(service!=null && !service.isHidden() ? PURPLE : MUTED);
        floatStatus.setText(service!=null ? service.status() : floatEnabled
            ? "系统开关已开，但服务未连接。请在无障碍设置里关闭后重新开启。"
            : "未开启 · 请先打开选词翻译浮钮服务");
        testFloat.setText(service!=null ? (service.isSmart() ? "试显浮钮 8 秒" : "测试悬浮窗") : floatEnabled ? "重新连接" : "开启选词翻译浮钮");
        toggleFloat.setVisibility(service==null ? View.GONE : View.VISIBLE);
        toggleFloat.setText(service!=null && service.isSmart()
            ? (service.isHidden() ? "恢复划词" : "暂停划词")
            : (service!=null && service.isHidden() ? "显示悬浮窗" : "隐藏悬浮窗"));
        floatSettings.setVisibility(service==null ? View.GONE : View.VISIBLE);
        compatibility.setVisibility(service==null ? View.GONE : View.VISIBLE);
        compatibility.setText(service!=null && service.compatibility() ? "恢复普通模式" : "兼容模式");
    }

    private void testWindow() {
        SelectionService service=SelectionService.connected;
        if (service==null) { openFloatSettings(); return; }
        service.test();
        if (!service.isSmart() && service.added()) floatStatus.setText("请看右上角的「翻译」浮钮。看不到时可切换显示模式。");
    }

    private void changeMode() {
        SelectionService service=SelectionService.connected;
        if (service==null) { openFloatSettings(); return; }
        if (service.compatibility()) {
            service.switchMode(false);
        } else if (Settings.canDrawOverlays(this)) {
            service.switchMode(true);
        } else {
            new AlertDialog.Builder(this).setTitle("切换到兼容模式")
                .setMessage("如果看不到右侧浮钮，可改用系统悬浮窗。请在系统设置中找到幕间译，允许「悬浮窗」或「显示在其他应用上层」，再返回这里。该权限仅用于显示浮钮。")
                .setNegativeButton("取消",null)
                .setPositiveButton("前往设置",(dialog,which) -> {
                    awaitingPermission=true;
                    try {
                        startActivity(new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                            android.net.Uri.parse("package:"+getPackageName())));
                    } catch (ActivityNotFoundException | SecurityException ex) {
                        try { startActivity(new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION)); }
                        catch (ActivityNotFoundException | SecurityException ignored) {
                            Toast.makeText(this,"请在手机设置中搜索「悬浮窗」，找到幕间译。",Toast.LENGTH_LONG).show();
                        }
                    }
                }).show();
        }
    }

    private void openFloatSettings() {
        new AlertDialog.Builder(this)
            .setTitle("选词翻译浮钮")
            .setMessage("在「已安装的服务」或「下载服务」里开启「幕间译 · 选词翻译浮钮」。默认在其他应用选中文字后才显示「aha翻译」。若开关已开但未连接，请关掉再打开。\n\n服务具有读取窗口内容的权限。仅开启位置避让或兼容取词时才查询对应的选区或长按控件。选区事件可能包含整段文字，仅短暂保留选中部分，约 8 秒后清空，跳过标记为密码或敏感的选区。点浮钮可预览，手动点「粘贴」才读剪贴板，确认后才发送给 DeepSeek。\n\n长按浮钮可隐藏。随时可在无障碍设置里关闭服务。")
            .setNegativeButton("取消",null)
            .setPositiveButton("前往无障碍设置",(dialog,which) -> {
                try { startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)); }
                catch (ActivityNotFoundException | SecurityException ex) {
                    Toast.makeText(this,"请在手机设置中搜索「无障碍」并打开已安装的服务。",Toast.LENGTH_LONG).show();
                }
            }).show();
    }
    private int icon(String name) {
        return getResources().getIdentifier(name,"drawable",getPackageName());
    }

    private void keyStatus(boolean saved,String detail) {
        serviceSummary.setText(saved ? "DeepSeek" : "配置密钥");
        serviceSummary.setTextColor(saved ? MUTED : PURPLE);
        status.setText(detail);
    }

    private void tint(Switch option) {
        int[][] states={{android.R.attr.state_checked},{}};
        option.setThumbTintList(new android.content.res.ColorStateList(states,new int[]{PURPLE,0xfff5f3f9}));
        option.setTrackTintList(new android.content.res.ColorStateList(states,new int[]{0xffc9b6ef,0xffc6c1ce}));
    }

    private Button quickAction(String label,String image,View.OnClickListener click) {
        Button b=button(this,label,false,click);
        b.setCompoundDrawablesRelativeWithIntrinsicBounds(0,icon(image),0,0);
        b.setCompoundDrawablePadding(dp(6));
        b.setTextSize(14);
        b.setPadding(dp(4),dp(12),dp(4),dp(12));
        b.setBackground(new android.graphics.drawable.RippleDrawable(
            android.content.res.ColorStateList.valueOf(0x226943b6),shape(this,WHITE,16),null));
        return b;
    }

    private LinearLayout section(LinearLayout menu,String name,TextView summary) {
        if (menu.getChildCount()>0) {
            View line=new View(this);
            line.setBackgroundColor(0xffefebf3);
            LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-1,Math.max(1,dp(1)));
            lp.setMargins(dp(16),0,dp(16),0);
            menu.addView(line,lp);
        }
        LinearLayout group=box(this,false,0);
        LinearLayout row=box(this,true,0);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(dp(16),dp(8),dp(16),dp(8));
        row.setMinimumHeight(dp(60));
        row.setFocusable(true);
        row.setBackgroundResource(android.R.drawable.list_selector_background);
        TextView label=text(this,name,16,INK,true);
        row.addView(label,new LinearLayout.LayoutParams(0,-2,1));
        summary.setMaxWidth(getResources().getDisplayMetrics().widthPixels/3);
        row.addView(summary);
        ImageView arrow=new ImageView(this);
        arrow.setImageResource(icon("home_next"));
        arrow.setPadding(dp(8),0,0,0);
        row.addView(arrow);
        add(group,row,0);
        LinearLayout content=box(this,false,0);
        content.setPadding(dp(16),0,dp(16),dp(18));
        content.setVisibility(View.GONE);
        add(group,content,0);
        add(menu,group,0);
        arrow.setContentDescription("展开");
        row.setOnClickListener(v -> {
            boolean expand=content.getVisibility()!=View.VISIBLE;
            if (expand && openSection!=null) openSection.performClick();
            openSection=expand ? row : null;
            content.setVisibility(expand ? View.VISIBLE : View.GONE);
            arrow.setRotation(expand ? 90 : 0);
            arrow.setContentDescription(expand ? "收起" : "展开");
            if (expand) {
                scroll.clearFocus();
                getSystemService(android.view.inputmethod.InputMethodManager.class)
                    .hideSoftInputFromWindow(row.getWindowToken(),0);
                row.post(() -> {
                    if (openSection!=row) return;
                    android.graphics.Rect rect=new android.graphics.Rect();
                    row.getDrawingRect(rect);
                    scroll.offsetDescendantRectToMyCoords(row,rect);
                    scroll.scrollTo(0,rect.top-scroll.getPaddingTop()-dp(12));
                });
            } else if (content.hasFocus()) {
                content.clearFocus();
                getSystemService(android.view.inputmethod.InputMethodManager.class)
                    .hideSoftInputFromWindow(row.getWindowToken(),0);
            }
        });
        return content;
    }

    @Override protected void onActivityResult(int code, int resultCode, Intent data) {
        super.onActivityResult(code,resultCode,data);
        if (code == 71 && resultCode == RESULT_OK && data != null && data.getData() != null) {
            startActivity(new Intent(this,ImageActivity.class).setAction(Intent.ACTION_SEND)
                .setType("image/*").putExtra(Intent.EXTRA_STREAM,data.getData()));
        }
    }
    private void addTile(TextView message, boolean capture) {
        String help = capture ? "下拉控制中心，点编辑，添加「框选翻译」。" : TILE_HELP;
        String title = capture ? "框选翻译" : "翻译剪贴板";
        if (Build.VERSION.SDK_INT < 33) return;
        StatusBarManager manager = getSystemService(StatusBarManager.class);
        if (manager == null) {
            message.setText(help);
            return;
        }
        try {
            manager.requestAddTileService(new ComponentName(this, capture ? CaptureTileService.class : ClipboardTileService.class),
                title, Icon.createWithResource(this, getResources().getIdentifier(capture ? "capture_tile" : "clipboard_tile", "drawable", getPackageName())),
                getMainExecutor(), reply -> {
                    if (isFinishing() || isDestroyed()) return;
                    if (reply == StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ADDED) {
                        message.setText("已添加。下拉控制中心即可找到「" + title + "」。");
                    } else if (reply == StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED) {
                        message.setText("已在控制中心，可在编辑页把它移到第一屏。");
                    } else {
                        message.setText(help);
                    }
                });
        } catch (RuntimeException ex) {
            message.setText(help);
        }
    }
    private int dp(int n) { return Math.round(n * getResources().getDisplayMetrics().density); }
}
