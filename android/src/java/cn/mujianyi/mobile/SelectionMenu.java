package cn.mujianyi.mobile;

import android.content.ComponentName;
import android.content.Intent;
import android.view.ActionMode;
import android.view.Menu;
import android.view.MenuItem;
import android.view.View;
import android.widget.TextView;
import android.widget.Toast;

/** Our own text fields must still offer translation if the OS hides PROCESS_TEXT actions. */
final class SelectionMenu implements ActionMode.Callback {
    private static final int TRANSLATE = View.generateViewId();
    private final TextView field;

    static void attach(TextView field) {
        field.setCustomSelectionActionModeCallback(new SelectionMenu(field));
    }

    private SelectionMenu(TextView field) { this.field = field; }

    @Override public boolean onCreateActionMode(ActionMode mode, Menu menu) {
        populate(menu);
        return true;
    }

    @Override public boolean onPrepareActionMode(ActionMode mode, Menu menu) {
        return populate(menu);
    }

    private boolean populate(Menu menu) {
        boolean changed = false;
        // Android may append our exported action after onCreateActionMode.
        for (int index = 0; index < menu.size(); index++) {
            MenuItem item = menu.getItem(index);
            Intent intent = item.getIntent();
            ComponentName component = intent == null ? null : intent.getComponent();
            if (component != null && item.isVisible()
                && field.getContext().getPackageName().equals(component.getPackageName())
                && (Intent.ACTION_PROCESS_TEXT.equals(intent.getAction())
                    || Intent.ACTION_TRANSLATE.equals(intent.getAction()))) {
                item.setVisible(false);
                changed = true;
            }
        }
        if (menu.findItem(TRANSLATE) == null) {
            menu.add(Menu.NONE, TRANSLATE, 0, "aha翻译")
                .setShowAsAction(MenuItem.SHOW_AS_ACTION_ALWAYS | MenuItem.SHOW_AS_ACTION_WITH_TEXT);
            changed = true;
        }
        return changed;
    }

    @Override public boolean onActionItemClicked(ActionMode mode, MenuItem item) {
        if (item.getItemId() != TRANSLATE) return false;
        if (translate(field, false)) mode.finish();
        return true;
    }

    @Override public void onDestroyActionMode(ActionMode mode) {}

    static boolean translate(TextView view, boolean allowFullText) {
        int left = Math.min(view.getSelectionStart(),view.getSelectionEnd());
        int right = Math.max(view.getSelectionStart(),view.getSelectionEnd());
        CharSequence raw = view.getText();
        boolean selected = left >= 0 && right > left && right <= raw.length();
        String text = selected ? raw.subSequence(left,right).toString().trim()
            : allowFullText ? raw.toString().trim() : "";
        if (text.isEmpty() || text.length() > 8000) {
            String message = text.isEmpty() ? (allowFullText ? "请输入文字" : "请先选中要翻译的文字")
                : "请分段翻译，每次最多 8000 字";
            Toast.makeText(view.getContext(),message,Toast.LENGTH_SHORT).show();
            return false;
        }
        view.getContext().startActivity(new Intent(view.getContext(),TranslateActivity.class)
            .setAction(Intent.ACTION_PROCESS_TEXT).setType("text/plain")
            .putExtra(Intent.EXTRA_PROCESS_TEXT, text)
            .putExtra(Intent.EXTRA_PROCESS_TEXT_READONLY,true));
        return true;
    }
}