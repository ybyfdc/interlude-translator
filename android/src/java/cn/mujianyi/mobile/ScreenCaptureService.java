package cn.mujianyi.mobile;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.hardware.display.*;
import android.media.*;
import android.media.projection.*;
import android.os.*;
import android.view.WindowManager;
import java.nio.ByteBuffer;

/** Single-frame projection. All callbacks, token checks and teardown run on the main looper. */
public final class ScreenCaptureService extends Service {
    private final Handler main = new Handler(Looper.getMainLooper());
    private MediaProjection projection;
    private ImageReader reader;
    private VirtualDisplay display;
    private long session;
    private static final String CHANNEL = "screen_selection";
    private static final String FAILED = "未能截取画面。请确认页面允许截屏，或从相册分享截图。";
    private MediaProjection.Callback callback;

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public int onStartCommand(Intent request,int flags,int startId) {
        release();
        session = request == null ? 0 : request.getLongExtra("session",0);
        try {
            NotificationManager manager = getSystemService(NotificationManager.class);
            manager.createNotificationChannel(new NotificationChannel(CHANNEL,"单次框选翻译",
                NotificationManager.IMPORTANCE_LOW));
            int icon = getResources().getIdentifier("capture_tile","drawable",getPackageName());
            Notification notification = new Notification.Builder(this,CHANNEL)
                .setSmallIcon(icon).setContentTitle("幕间译 · 正在截取当前画面")
                .setContentText("取得画面后自动停止").setOngoing(true).build();
            if (Build.VERSION.SDK_INT >= 29)
                startForeground(19,notification,android.content.pm.ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
            else startForeground(19,notification);
            if (CaptureActivity.owner(session) == null) { complete(null); return START_NOT_STICKY; }
            Intent data = request.getParcelableExtra("grant");
            if (data == null) { complete(null); return START_NOT_STICKY; }
            Point size = dimensions();
            projection = getSystemService(MediaProjectionManager.class).getMediaProjection(Activity.RESULT_OK,data);
            callback = new MediaProjection.Callback() {
                @Override public void onStop() { if (callback == this) complete(null); }
            };
            projection.registerCallback(callback,main);
            reader = ImageReader.newInstance(size.x,size.y,PixelFormat.RGBA_8888,2);
            reader.setOnImageAvailableListener(this::frame,main);
            display = projection.createVirtualDisplay("Screen selection",size.x,size.y,
                getResources().getDisplayMetrics().densityDpi,DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
                reader.getSurface(),null,main);
            if (display == null) complete(null);
            else main.postDelayed(() -> complete(null),4500);
        } catch (RuntimeException | OutOfMemoryError ex) { complete(null); }
        return START_NOT_STICKY;
    }

    private Point dimensions() {
        WindowManager wm = getSystemService(WindowManager.class);
        Point p = new Point();
        if (Build.VERSION.SDK_INT >= 30) {
            Rect bounds = wm.getMaximumWindowMetrics().getBounds();
            p.set(bounds.width(),bounds.height());
        } else wm.getDefaultDisplay().getRealSize(p);
        double scale = Math.min(1,Math.sqrt(4000000.0 / ((double)p.x*p.y)));
        return new Point(Math.max(1,(int)(p.x*scale)), Math.max(1,(int)(p.y*scale)));
    }

    private void frame(ImageReader from) {
        if (from != reader) return;
        if (CaptureActivity.owner(session) == null) { complete(null); return; }
        Bitmap b;
        try (Image image = from.acquireLatestImage()) {
            if (image == null) return;
            Image.Plane plane = image.getPlanes()[0];
            b = unpack(plane.getBuffer(),image.getWidth(),image.getHeight(),
                plane.getPixelStride(),plane.getRowStride());
            if (black(b)) { b.recycle(); return; }
        } catch (RuntimeException | OutOfMemoryError ex) { complete(null); return; }
        complete(b);
    }

    // Some drivers pad each row but expose only the used bytes of the final row.
    static Bitmap unpack(ByteBuffer pixels,int w,int h,int step,int stride) {
        if (step != 4 || w <= 0 || h <= 0 || stride < w*4L ||
                (h-1L)*stride + w*4L > pixels.remaining()) throw new IllegalArgumentException();
        // Convert RGBA bytes explicitly. Native Bitmap channel order may differ across renderers.
        ByteBuffer src = pixels.slice().order(java.nio.ByteOrder.BIG_ENDIAN);
        int[] colors = new int[w*h];
        for (int y=0; y<h; y++) {
            src.position(y*stride);
            src.asIntBuffer().get(colors,y*w,w);
        }
        for (int i=0; i<colors.length; i++) colors[i] = Integer.rotateRight(colors[i],8);
        return Bitmap.createBitmap(colors,w,h,Bitmap.Config.ARGB_8888);
    }

    static boolean black(Bitmap b) {
        for (int y=0; y<b.getHeight(); y+=Math.max(1,b.getHeight()/80))
            for (int x=0; x<b.getWidth(); x+=Math.max(1,b.getWidth()/48))
                if ((b.getPixel(x,y)&0xffffff)!=0) return false;
        return true;
    }

    private void complete(Bitmap bitmap) {
        CaptureActivity activity = CaptureActivity.owner(session);
        release();
        stopForeground(STOP_FOREGROUND_REMOVE);
        stopSelf();
        if (activity == null) {
            if (bitmap != null) bitmap.recycle();
        } else if (bitmap == null) activity.fail(FAILED);
        else activity.edit(bitmap);
    }

    private void release() {
        main.removeCallbacksAndMessages(null);
        session = 0;
        MediaProjection.Callback old = callback;
        callback = null;
        if (reader != null) {
            try { reader.setOnImageAvailableListener(null,null); } catch (RuntimeException ignored) {}
        }
        if (display != null) {
            try { display.release(); } catch (RuntimeException ignored) {}
            display = null;
        }
        if (reader != null) {
            try { reader.close(); } catch (RuntimeException ignored) {}
            reader = null;
        }
        if (projection != null) {
            try { if (old != null) projection.unregisterCallback(old); } catch (RuntimeException ignored) {}
            try { projection.stop(); } catch (RuntimeException ignored) {}
            projection = null;
        }
    }

    @Override public void onDestroy() { release(); super.onDestroy(); }
}