package cn.mujianyi.mobile;

import android.content.Context;
import android.graphics.*;
import android.view.*;
import java.util.function.Consumer;
import static cn.mujianyi.mobile.Ui.*;

final class CropView extends View {
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final RectF frame = new RectF();
    private final Consumer<Boolean> changed;
    private final Bitmap image;
    private Rect selection;
    private float fromX, fromY;
    private boolean tracking;

    CropView(Context context, Bitmap bitmap, Consumer<Boolean> changed) {
        super(context);
        this.image = bitmap;
        this.changed = changed;
        setContentDescription("在图片上拖动选择要翻译的区域，或使用整图按钮");
        setBackground(shape(context,0xff211a30,14));
    }

    @Override protected void onSizeChanged(int w,int h,int oldW,int oldH) {
        float ratio = Math.min((float)w/image.getWidth(),(float)h/image.getHeight());
        float x = image.getWidth()*ratio, y = image.getHeight()*ratio;
        frame.set((w-x)/2,(h-y)/2,(w+x)/2,(h+y)/2);
    }

    void selectAll() {
        tracking = false;
        selection = new Rect(0,0,image.getWidth(),image.getHeight());
        changed.accept(true);
        invalidate();
    }

    Bitmap bitmap() { return image; }
    Rect selected() { return selection == null ? null : new Rect(selection); }

    @Override protected void onDraw(Canvas canvas) {
        if (frame.isEmpty()) return;
        paint.setStyle(Paint.Style.FILL);
        paint.setColor(Color.WHITE);
        canvas.drawBitmap(image,null,frame,paint);
        if (selection == null) return;
        float x = frame.width()/image.getWidth(), y = frame.height()/image.getHeight();
        RectF visible = new RectF(frame.left+selection.left*x,frame.top+selection.top*y,
            frame.left+selection.right*x,frame.top+selection.bottom*y);
        canvas.save();
        canvas.clipRect(frame);
        canvas.clipOutRect(visible);
        canvas.drawColor(0x990d0b18);
        canvas.restore();
        paint.setColor(0xffa77bff);
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(dp(getContext(),2));
        canvas.drawRect(visible,paint);
    }

    private static int map(float pos,float origin,float extent,int total) {
        return Math.max(0,Math.min(total,Math.round((pos-origin)*total/extent)));
    }

    @Override public boolean onTouchEvent(MotionEvent e) {
        if (!isEnabled() || frame.isEmpty()) return false;
        float x=e.getX(), y=e.getY();
        switch(e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                if (!frame.contains(x,y)) return false;
                tracking = true;
                fromX=x; fromY=y;
                selection=null;
                changed.accept(false);
                invalidate();
                return true;
            case MotionEvent.ACTION_MOVE:
            case MotionEvent.ACTION_UP:
                if (!tracking) return false;
                int w=image.getWidth(), h=image.getHeight();
                Rect r = new Rect(map(fromX,frame.left,frame.width(),w),map(fromY,frame.top,frame.height(),h),
                    map(x,frame.left,frame.width(),w),map(y,frame.top,frame.height(),h));
                r.sort();
                selection = r.width()>=8 && r.height()>=8 ? r : null;
                if (e.getActionMasked()==MotionEvent.ACTION_UP) {
                    tracking=false;
                    changed.accept(selection!=null);
                    performClick();
                }
                invalidate();
                return true;
            case MotionEvent.ACTION_CANCEL:
            case MotionEvent.ACTION_POINTER_DOWN:
                tracking=false;
                selection=null;
                changed.accept(false);
                invalidate();
                return true;
            default: return tracking;
        }
    }

    @Override public boolean performClick() { super.performClick(); return true; }
}