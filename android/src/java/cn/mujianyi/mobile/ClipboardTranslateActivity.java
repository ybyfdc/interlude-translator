package cn.mujianyi.mobile;

/** Clipboard preview, reachable only through the app's own quick settings action. */
public final class ClipboardTranslateActivity extends TranslateActivity {
    @Override protected boolean isClipboardEntry() { return true; }
}
