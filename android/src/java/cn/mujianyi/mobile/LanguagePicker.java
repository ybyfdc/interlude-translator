package cn.mujianyi.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.content.SharedPreferences;
import android.widget.*;
import java.util.function.Consumer;
import static cn.mujianyi.mobile.Ui.*;
import cn.mujianyi.mobile.Profile.Domain;
import cn.mujianyi.mobile.Profile.Language;

final class LanguagePicker {
    private static final String PREFS="translation_languages";
    private final Activity owner;
    private Language from,to;
    private Domain domain;
    private final Button source,target,subject,swap;
    private final TextView help;

    static Profile load(Context c) {
        SharedPreferences p=c.getSharedPreferences(PREFS,Context.MODE_PRIVATE);
        try {
            return new Profile(Language.valueOf(p.getString("source","AUTO")),
                Language.valueOf(p.getString("target","ZH")),Domain.valueOf(p.getString("domain","GENERAL")));
        } catch (IllegalArgumentException | ClassCastException ex) { return Profile.DEFAULT; }
    }

    LanguagePicker(Activity a,Profile current,boolean repeat,Consumer<Profile> apply) {
        owner=a;
        from=current.from; to=current.to; domain=current.domain;
        ScrollView scroller=new ScrollView(a);
        LinearLayout box=box(a,false,18);
        scroller.addView(box);
        LinearLayout direction=box(a,true,0);
        source=button(a,"",false,v -> languages(true));
        target=button(a,"",false,v -> languages(false));
        subject=button(a,"",false,v -> domains());
        swap=button(a,"⇄",false,v -> {
            Language prev=from;
            from=to;
            to=prev;
            refresh();
        });
        swap.setContentDescription("交换原文和译文语言");
        item(direction,source);
        LinearLayout.LayoutParams middle=new LinearLayout.LayoutParams(dp(a,46),-2);
        middle.setMarginStart(dp(a,7));
        direction.addView(swap,middle);
        item(direction,target);
        LinearLayout headers=box(a,true,0);
        item(headers,text(a,"原文语言",14,MUTED,false));
        headers.addView(new android.view.View(a),new LinearLayout.LayoutParams(dp(a,53),1));
        item(headers,text(a,"译文语言",14,MUTED,false));
        add(box,headers,0);
        add(box,direction,6);
        add(box,text(a,"翻译场景",14,MUTED,false),16);
        add(box,subject,6);
        help=text(a,"",14,MUTED,false);
        add(box,help,10);
        add(box,text(a,"保存后对划词、粘贴和截图生效。"+(repeat ? "重译会再次处理本次内容，联网调用可能计费。" : ""),13,MUTED,false),10);
        refresh();
        AlertDialog dialog=new AlertDialog.Builder(a).setTitle("翻译语言与场景")
            .setView(scroller).setNegativeButton("取消",null)
            .setPositiveButton(repeat ? "保存并重译" : "保存",null).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            if (from==to) { help.setText("请更换原文或译文语言，两者不能相同。"); return; }
            Profile profile=new Profile(from,to,domain);
            a.getSharedPreferences(PREFS,Context.MODE_PRIVATE).edit()
                .putString("source",from.name()).putString("target",to.name()).putString("domain",domain.name()).apply();
            dialog.dismiss();
            apply.accept(profile);
        });
    }

    private void refresh() {
        source.setText(from.label+" ▾");
        target.setText(to.label+" ▾");
        subject.setText(domain.label+" ▾");
        swap.setEnabled(from!=Language.AUTO);
        help.setText(from==to ? "请选择不同的原文和译文语言。" : domain==Domain.GENERAL
            ? "单词容易有歧义。可指定原文语言，或选择更贴近原文的专业场景。"
            : "优先使用「"+domain.label+"」领域的表达。部分英文术语译为简体中文时可直接查本地词表。");
    }

    private void languages(boolean input) {
        Language[] all=Language.values();
        int offset=input?0:1;
        String[] labels=new String[all.length-offset];
        for (int i=0;i<labels.length;i++) {
            Language l=all[i+offset];
            labels[i]=l.label+(l==Language.AUTO ? "" : "  ·  "+l.name);
        }
        new AlertDialog.Builder(owner).setTitle(input?"原文语言":"译文语言")
            .setSingleChoiceItems(labels,(input?from:to).ordinal()-offset,(d,i) -> {
                if (input) from=all[i]; else to=all[i+offset];
                d.dismiss();
                refresh();
            }).setNegativeButton("取消",null).show();
    }

    private void domains() {
        Domain[] all=Domain.values();
        String[] labels=new String[all.length];
        for (int i=0;i<labels.length;i++) labels[i]=all[i].label;
        new AlertDialog.Builder(owner).setTitle("翻译场景")
            .setSingleChoiceItems(labels,domain.ordinal(),(d,i) -> {
                domain=all[i];
                d.dismiss();
                refresh();
            }).setNegativeButton("取消",null).show();
    }
}
