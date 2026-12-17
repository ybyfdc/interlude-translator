package cn.mujianyi.mobile;

import android.app.Activity;
import android.content.*;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.view.*;
import android.widget.*;

final class Ui {
    static final int INK = 0xff281f39, MUTED = 0xff665e78, PURPLE = 0xff6943b6;
    static final int LIGHT = 0xffefe9fb, PAPER = 0xfff7f5fb, WHITE = 0xffffffff;
    static int dp(Context c, int n) { return Math.round(n * c.getResources().getDisplayMetrics().density); }
    static GradientDrawable shape(Context c, int color, int radius) {
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(color);
        bg.setCornerRadius(dp(c,radius));
        return bg;
    }
    static LinearLayout box(Context c, boolean row, int pad) {
        LinearLayout layout = new LinearLayout(c);
        layout.setOrientation(row ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);
        int p = dp(c,pad);
        layout.setPadding(p,p,p,p);
        return layout;
    }
    static TextView text(Context c, String value, int size, int color, boolean bold) {
        TextView label = new TextView(c);
        label.setText(value);
        label.setTextSize(size);
        label.setTextColor(color);
        label.setLineSpacing(dp(c,2),1);
        if (bold) label.setTypeface(Typeface.DEFAULT,Typeface.BOLD);
        return label;
    }
    static Button button(Context c, String title, boolean primary, View.OnClickListener action) {
        Button b = new Button(c);
        b.setAllCaps(false);
        b.setText(title);
        b.setTextSize(15);
        b.setStateListAnimator(null);
        b.setMinHeight(dp(c,46));
        b.setMinimumHeight(dp(c,46));
        b.setMinimumWidth(0);
        b.setMinWidth(0);
        b.setPadding(dp(c,5),dp(c,5),dp(c,5),dp(c,5));
        b.setBackground(new android.graphics.drawable.RippleDrawable(
            android.content.res.ColorStateList.valueOf(0x225a409b),
            shape(c,primary ? PURPLE : LIGHT,13),null));
        b.setTextColor(new android.content.res.ColorStateList(
            new int[][]{new int[]{-android.R.attr.state_enabled},new int[]{}},
            new int[]{primary ? 0xffd1c7e9 : 0xff9890ac, primary ? WHITE : PURPLE}));
        b.setOnClickListener(action);
        return b;
    }
    static void add(LinearLayout parent, View view, int gap) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(-1,-2);
        p.topMargin = dp(parent.getContext(),gap);
        parent.addView(view,p);
    }
    static void item(LinearLayout row, View view) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(0,-2,1);
        if (row.getChildCount() > 0) p.setMarginStart(dp(row.getContext(),7));
        row.addView(view,p);
    }
    static void inset(Activity a, View root) {
        if (Build.VERSION.SDK_INT >= 30) {
            a.getWindow().setDecorFitsSystemWindows(false);
            WindowInsetsController controller = a.getWindow().getInsetsController();
            if (controller != null) controller.setSystemBarsAppearance(
                WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS,
                WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS);
            int l=root.getPaddingLeft(),t=root.getPaddingTop(),r=root.getPaddingRight(),b=root.getPaddingBottom();
            root.setOnApplyWindowInsetsListener((v,wi) -> {
                android.graphics.Insets i = wi.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                v.setPadding(l+i.left,t+i.top,r+i.right,b+i.bottom);
                return wi;
            });
            root.requestApplyInsets();
        }
    }
    static void copy(Activity a, CharSequence value) {
        try {
            a.getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("译文",value.toString()));
            if (Build.VERSION.SDK_INT < 33) Toast.makeText(a,"已复制译文",Toast.LENGTH_SHORT).show();
        } catch (RuntimeException e) { Toast.makeText(a,"复制失败，请长按译文选择。",Toast.LENGTH_SHORT).show(); }
    }
}