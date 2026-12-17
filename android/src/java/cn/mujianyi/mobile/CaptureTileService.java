package cn.mujianyi.mobile;

import android.content.Intent;

public final class CaptureTileService extends ClipboardTileService {
    @Override Intent previewIntent() { return CaptureActivity.intent(this); }
}