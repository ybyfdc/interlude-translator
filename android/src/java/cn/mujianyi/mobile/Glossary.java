package cn.mujianyi.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.*;
import android.text.*;
import android.view.*;
import android.widget.*;
import java.util.*;
import static cn.mujianyi.mobile.Ui.*;

/** One private dictionary per direction and domain. No entries are included in HTTP requests. */
final class Glossary {
    private static final int MAX_SOURCE=120, MAX_TARGET=300;
    private final SharedPreferences entries;
    private final String scope;

    Glossary(Context context,Profile p) {
        entries=context.getSharedPreferences("terms_"+p.from.name()+"_"+p.to.name()+"_"+p.domain.name(),Context.MODE_PRIVATE);
        scope=p.from.label+" → "+p.to.label+"  ·  "+p.domain.label;
    }

    private static String normalize(String raw) {
        return raw==null ? "" : raw.trim().replaceAll("[ \\t\\u00a0\\u3000]+"," ");
    }

    static boolean valid(String raw) {
        if (raw==null || raw.length()>MAX_SOURCE || raw.contains("\n") || raw.contains("\r")) return false;
        String s=normalize(raw);
        return !s.isEmpty() && TextUtils.getTrimmedLength(s)>0;
    }

    String get(String raw) { return valid(raw) ? entries.getString(normalize(raw),null) : null; }

    private static EditText input(Activity owner,String hint, String value,int lines) {
        EditText field=new EditText(owner);
        field.setTextSize(16);
        field.setHint(hint);
        field.setSingleLine(lines==1);
        field.setMaxLines(lines);
        field.setSaveEnabled(false);
        field.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        field.setText(value);
        return field;
    }

    void edit(Activity owner,String source,String suggestion,Runnable saved) {
        boolean fixed=source!=null;
        String existing=get(source);
        ScrollView scroller=new ScrollView(owner);
        LinearLayout form=box(owner,false,16);
        scroller.addView(form);
        add(form,text(owner,scope,14,PURPLE,true),0);
        EditText word=input(owner,"原文",source,1);
        if (fixed) {
            word.setFocusable(false);
            word.setKeyListener(null);
        }
        add(form,word,8);
        EditText meaning=input(owner,"我的译法",existing!=null?existing:suggestion,4);
        add(form,meaning,8);
        add(form,text(owner,"仅保存在本机。整段匹配，区分大小写。原文最多 120 字，译法最多 300 字。",13,MUTED,false),8);
        AlertDialog editor=new AlertDialog.Builder(owner)
            .setTitle(existing==null?"添加术语":"编辑术语").setView(scroller)
            .setNegativeButton("取消",null).setPositiveButton("保存",null).show();
        editor.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            String raw=word.getText().toString(),key=normalize(raw);
            String value=meaning.getText().toString().trim();
            if (!valid(raw)) { word.setError("请输入 1 至 120 字的单行原文"); return; }
            if (!fixed && entries.contains(key)) { word.setError("术语已存在，请在列表中编辑"); return; }
            if (normalize(value).trim().isEmpty() || value.length()>MAX_TARGET) { meaning.setError("请输入 1 至 300 字的译法"); return; }
            entries.edit().putString(key,value).apply();
            editor.dismiss();
            saved.run();
        });
    }

    void manage(Activity owner) {
        LinearLayout page=box(owner,false,16);
        add(page,text(owner,scope,14,PURPLE,true),0);
        add(page,text(owner,"这里只显示当前语言和场景的术语。点一项编辑，长按可删除。",13,MUTED,false),6);
        EditText filter=input(owner,"搜索原文或译法","",1);
        add(page,filter,8);
        ListView list=new ListView(owner);
        TextView empty=text(owner,"",15,MUTED,false);
        empty.setGravity(Gravity.CENTER);
        add(page,empty,8);
        page.addView(list,new LinearLayout.LayoutParams(-1,0,1));
        ArrayList<String> keys=new ArrayList<>();
        ArrayAdapter<String> rows=new ArrayAdapter<>(owner,android.R.layout.simple_list_item_1);
        list.setAdapter(rows);
        Runnable refresh=() -> {
            Map<String,?> terms=entries.getAll();
            String query=filter.getText().toString().trim().toLowerCase(Locale.ROOT);
            keys.clear();
            for (String key:terms.keySet()) {
                if ((key+"\n"+terms.get(key)).toLowerCase(Locale.ROOT).contains(query)) keys.add(key);
            }
            Collections.sort(keys,String.CASE_INSENSITIVE_ORDER);
            rows.setNotifyOnChange(false);
            rows.clear();
            for (String key:keys) rows.add(key+"\n"+terms.get(key));
            rows.notifyDataSetChanged();
            empty.setVisibility(keys.isEmpty()?View.VISIBLE:View.GONE);
            empty.setText(terms.isEmpty()?"还没有术语，点「添加」开始。":"没有匹配项");
        };
        filter.addTextChangedListener(new TextWatcher(){
            public void beforeTextChanged(CharSequence s,int start,int count,int after){}
            public void onTextChanged(CharSequence s,int start,int before,int count){}
            public void afterTextChanged(Editable s){refresh.run();}
        });
        list.setOnItemClickListener((l,v,i,id)->edit(owner,keys.get(i),null,refresh));
        list.setOnItemLongClickListener((l,v,i,id)->{
            String key=keys.get(i);
            new AlertDialog.Builder(owner).setTitle("删除术语？").setMessage(key+"\n"+get(key))
                .setNegativeButton("取消",null).setPositiveButton("删除",(d,b)->{
                    entries.edit().remove(key).apply();
                    refresh.run();
                }).show();
            return true;
        });
        AlertDialog panel=new AlertDialog.Builder(owner).setTitle("个人术语库").setView(page)
            .setNegativeButton("关闭",null).setPositiveButton("添加",null).show();
        panel.getWindow().setLayout(-1,(int)(owner.getResources().getDisplayMetrics().heightPixels*.80f));
        panel.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v ->
            edit(owner,null,null,()-> { filter.setText(""); refresh.run(); }));
        refresh.run();
    }
}
