package cn.mujianyi.mobile;

import android.graphics.*;
import android.os.*;
import android.view.accessibility.AccessibilityNodeInfo;

/** Screen pixels, including the status bar. Never inspect siblings or the window tree. */
final class SmartPlacement {
    private static final String KEY=AccessibilityNodeInfo.EXTRA_DATA_TEXT_CHARACTER_LOCATION_KEY;

    static Rect locate(AccessibilityNodeInfo node,int start,int end) {
        Rect field=new Rect();
        node.getBoundsInScreen(field);
        if (field.isEmpty()) return null;
        int length=end-start;
        // Avoid costly requests for long passages or stale selection offsets.
        if (length<=0 || length>256 || !node.getAvailableExtraData().contains(KEY)) return field;
        Bundle args=new Bundle();
        args.putInt(AccessibilityNodeInfo.EXTRA_DATA_TEXT_CHARACTER_LOCATION_ARG_START_INDEX,start);
        args.putInt(AccessibilityNodeInfo.EXTRA_DATA_TEXT_CHARACTER_LOCATION_ARG_LENGTH,length);
        if (!node.refreshWithExtraData(KEY,args)) return field;
        return union(node.getExtras().getParcelableArray(KEY),length,field);
    }

    static Rect union(Parcelable[] boxes,int length,Rect field) {
        if (boxes==null || boxes.length!=length) return field;
        Rect text=new Rect();
        for (Parcelable box:boxes) {
            if (!(box instanceof RectF)) return field;
            Rect r=new Rect();
            ((RectF)box).roundOut(r);
            if (!r.intersect(field)) return field;
            text.union(r);
        }
        return text.isEmpty() ? field : text;
    }

    static Point choose(Rect safe,Rect anchor,int width,int height,int gap,int menu) {
        int left=safe.left, right=Math.max(left,safe.right-width);
        int top=safe.top, bottom=Math.max(top,safe.bottom-height);
        Rect line=anchor==null ? new Rect() : new Rect(anchor);
        if (!line.intersect(safe)) return new Point(right,top+(bottom-top)/6);
        // Keep the toolbar and selection handles free on both sides of the text.
        int x=Math.max(left,Math.min(right,line.centerX()-width/2));
        int below=line.bottom+menu, above=line.top-menu-height;
        if (below<=bottom) return new Point(x,below);
        if (above>=top) return new Point(x,above);
        // Landscape or a tall paragraph. Prefer a free side, then the farthest corner.
        int y=Math.max(top,Math.min(bottom,line.centerY()-height/2));
        boolean preferRight=line.centerX()<=safe.centerX();
        if (right>=line.right+gap && preferRight) return new Point(right,y);
        if (left+width+gap<=line.left) return new Point(left,y);
        if (right>=line.right+gap) return new Point(right,y);
        return new Point(preferRight ? right : left,line.centerY()<=safe.centerY() ? bottom : top);
    }
}
