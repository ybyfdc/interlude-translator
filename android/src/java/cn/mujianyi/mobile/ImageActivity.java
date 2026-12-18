package cn.mujianyi.mobile;

import android.app.Activity;
import android.content.*;
import android.graphics.*;
import android.net.Uri;
import android.os.*;
import android.util.Base64;
import android.view.*;
import android.widget.*;
import java.io.*;
import java.util.concurrent.*;
import static cn.mujianyi.mobile.Ui.*;

public final class ImageActivity extends Activity {
    private final ExecutorService loader = Executors.newSingleThreadExecutor();
    private Translation translation;
    private Profile profile;
    private Button languages;
    private LinearLayout page;
    private TextView tip, output;
    private FrameLayout stage;
    private CropView crop;
    private ScrollView reader;
    private Button select, send;
    private boolean reading;
    private static final String CHOOSE = "在图上拖动框选文字，或点「整图」。确认后才会把选区发送给 DeepSeek。";

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        page = box(this,false,14);
        page.setBackgroundColor(PAPER);
        LinearLayout bar = box(this,true,0);
        bar.setGravity(Gravity.CENTER_VERTICAL);
        bar.addView(text(this,"截图翻译",21,INK,true),new LinearLayout.LayoutParams(0,-2,1));
        bar.addView(button(this,"关闭",false,v -> finish()),new LinearLayout.LayoutParams(dp(this,72),-2));
        add(page,bar,0);
        profile=LanguagePicker.load(this);
        languages=button(this,profile.label(),false,v -> new LanguagePicker(this,profile,reading,p -> {
            profile=p;
            languages.setText(p.label());
            if (reading) translateCrop();
        }));
        languages.setTextSize(14);
        add(page,languages,4);
        tip=text(this,"正在读取图片…",14,MUTED,false);
        add(page,tip,6);
        stage = new FrameLayout(this);
        LinearLayout.LayoutParams mid = new LinearLayout.LayoutParams(-1,0,1);
        mid.setMargins(0,dp(this,10),0,dp(this,10));
        page.addView(stage,mid);
        LinearLayout controls = box(this,true,0);
        select=button(this,"整图",false,v -> {
            if (reading) resetPreview();
            else if (crop!=null) crop.selectAll();
        });
        select.setEnabled(false);
        item(controls,select);
        send=button(this,"翻译选区",true,v -> {
            if (reading) Ui.copy(this,output.getText());
            else submit();
        });
        send.setEnabled(false);
        item(controls,send);
        add(page,controls,0);
        setContentView(page);
        inset(this,page);
        translation=new Translation(this,(text,busy,ready) -> {
            output.setText(text);
            languages.setEnabled(!busy);
            tip.setText(busy ? "正在翻译选区…" : ready ? profile.to.label : "翻译未完成");
            select.setEnabled(!busy);
            send.setEnabled(ready);
        });
        Uri uri = sharedImage(getIntent());
        if (uri==null) { tip.setText("请从相册分享一张图片，或在幕间译首页选图。"); return; }
        loader.execute(() -> {
            try {
                Bitmap image=decode(getContentResolver(),uri);
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    crop=new CropView(this,image,chosen -> {
                        send.setEnabled(chosen);
                        tip.setText(chosen ? "紫框内的图片将发送给 DeepSeek，按用量计费。请避开隐私，可拖动重画。" : CHOOSE);
                    });
                    stage.addView(crop,new FrameLayout.LayoutParams(-1,-1));
                    select.setEnabled(true);
                    tip.setText(CHOOSE);
                });
            } catch (Exception | OutOfMemoryError e) {
                runOnUiThread(() -> {
                    if (!isFinishing() && !isDestroyed()) tip.setText("图片无法读取或过大，请先裁剪或重新选择截图。");
                });
            }
        });
    }

    static Uri sharedImage(Intent i) {
        if (!Intent.ACTION_SEND.equals(i.getAction()) || i.getType()==null || !i.getType().startsWith("image/")) return null;
        try {
            Uri uri=i.getParcelableExtra(Intent.EXTRA_STREAM);
            if (uri==null && i.getClipData()!=null && i.getClipData().getItemCount()==1)
                uri=i.getClipData().getItemAt(0).getUri();
            return uri!=null && "content".equals(uri.getScheme()) ? uri : null;
        } catch (RuntimeException e) { return null; }
    }

    private static int sample(int w,int h) throws IOException {
        if (w<=0 || h<=0 || Math.max(w,h)>65536 || (long)w*h>120000000L) throw new IOException();
        int factor=1;
        while (Math.max(w,h)/factor>4096 || (long)w*h/factor/factor>4500000L) factor*=2;
        return factor;
    }

    static Bitmap decode(ContentResolver resolver,Uri uri) throws IOException {
        if (Build.VERSION.SDK_INT>=28) {
            return ImageDecoder.decodeBitmap(ImageDecoder.createSource(resolver,uri),(decoder,info,src) -> {
                try { decoder.setTargetSampleSize(sample(info.getSize().getWidth(),info.getSize().getHeight())); }
                catch (IOException e) { throw new IllegalArgumentException(); }
                decoder.setAllocator(ImageDecoder.ALLOCATOR_SOFTWARE);
            });
        }
        BitmapFactory.Options opts=new BitmapFactory.Options();
        opts.inJustDecodeBounds=true;
        try (InputStream in=resolver.openInputStream(uri)) { BitmapFactory.decodeStream(in,null,opts); }
        opts.inSampleSize=sample(opts.outWidth,opts.outHeight);
        opts.inJustDecodeBounds=false;
        try (InputStream in=resolver.openInputStream(uri)) {
            Bitmap result=BitmapFactory.decodeStream(in,null,opts);
            if (result==null) throw new IOException();
            return result;
        }
    }

    // Encode a new bitmap only. The original file, metadata and pixels outside the selection stay local.
    static String jpeg(Bitmap image,Rect r) throws IOException {
        float scale=Math.min(1f,2400f/Math.max(r.width(),r.height()));
        int w=Math.max(1,Math.round(scale*r.width())), h=Math.max(1,Math.round(scale*r.height()));
        Bitmap part=Bitmap.createBitmap(w,h,Bitmap.Config.ARGB_8888);
        try {
            Canvas canvas=new Canvas(part);
            canvas.drawColor(Color.WHITE);
            canvas.drawBitmap(image,r,new Rect(0,0,w,h),new Paint(Paint.FILTER_BITMAP_FLAG));
            ByteArrayOutputStream bytes=new ByteArrayOutputStream();
            if (!part.compress(Bitmap.CompressFormat.JPEG,91,bytes)) throw new IOException();
            return Base64.encodeToString(bytes.toByteArray(),Base64.NO_WRAP);
        } finally { part.recycle(); }
    }

    private void submit() {
        if (crop==null || crop.selected()==null || reading) return;
        reading=true;
        crop.setVisibility(View.GONE);
        reader=new ScrollView(this);
        reader.setBackground(shape(this,WHITE,16));
        output=text(this,"",19,INK,false);
        output.setTextIsSelectable(true);
        SelectionMenu.attach(output);
        int pad=dp(this,16);
        output.setPadding(pad,pad,pad,pad);
        reader.addView(output);
        stage.addView(reader,new FrameLayout.LayoutParams(-1,-1));
        select.setText("重新框选");
        send.setText("复制译文");
        translateCrop();
    }

    private void translateCrop() {
        Rect r=crop.selected();
        reader.scrollTo(0,0);
        translation.start(profile,null,() -> jpeg(crop.bitmap(),r));
    }

    private void resetPreview() {
        reading=false;
        stage.removeView(reader);
        reader=null;
        output=null;
        crop.setVisibility(View.VISIBLE);
        select.setText("整图");
        send.setText("翻译选区");
        send.setEnabled(crop.selected()!=null);
        tip.setText("可在原图上重新框选。点「翻译选区」后将选区发送给 DeepSeek。");
    }

    @Override protected void onStart() {
        super.onStart();
        SelectionService.previewVisible(true);
    }

    @Override protected void onStop() {
        SelectionService.previewVisible(false);
        super.onStop();
    }

    @Override protected void onDestroy() {
        loader.shutdownNow();
        if (translation!=null) translation.close();
        super.onDestroy();
    }
}