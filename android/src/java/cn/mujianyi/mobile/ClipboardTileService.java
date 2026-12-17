package cn.mujianyi.mobile;

import android.app.PendingIntent;
import android.content.Intent;
import android.os.Build;
import android.service.quicksettings.Tile;
import android.service.quicksettings.TileService;

public class ClipboardTileService extends TileService {
    @Override public void onTileAdded() { makeAvailable(); }
    @Override public void onStartListening() { makeAvailable(); }

    private void makeAvailable() {
        Tile tile = getQsTile();
        if (tile == null) return;
        tile.setState(Tile.STATE_INACTIVE);
        tile.updateTile();
    }

    @Override public void onClick() {
        super.onClick();
        if (isLocked()) unlockAndRun(this::openPreview);
        else openPreview();
    }

    Intent previewIntent() { return new Intent(this, ClipboardTranslateActivity.class); }

    private void openPreview() {
        Intent intent = previewIntent()
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TASK);
        if (Build.VERSION.SDK_INT >= 34) {
            startActivityAndCollapse(PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE));
        } else {
            startActivityAndCollapse(intent);
        }
    }
}
