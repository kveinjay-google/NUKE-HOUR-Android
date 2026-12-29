using System;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    Bitmap? launcherShellArtwork;
    Bitmap? launcherControlsArtwork;
    Bitmap? launcherIconsArtwork;
    Bitmap? launcherNavigationArtwork;

    Drawable LauncherArtworkBackground()
    {
        launcherShellArtwork ??= DecodeImporterArtwork("runtime/mods/ra2/uibits/launcher-v4/shell.png");
        return launcherShellArtwork == null ? PanelBackground()
            : new LauncherShellDrawable(launcherShellArtwork, Dp((IsNativeTablet ? 72 : 60) + 12));
    }

    // Repaint the existing silver rail after child buttons, preserving its artwork.
    sealed class LauncherShellLayout : LinearLayout
    {
        readonly Drawable rail;
        readonly int inset;
        readonly int radius;
        readonly int footerHeight;

        public LauncherShellLayout(global::Android.Content.Context context, Drawable rail,
            int inset, int radius, int footerHeight) : base(context)
        {
            this.rail = rail;
            this.inset = inset;
            this.radius = radius;
            this.footerHeight = footerHeight;
        }

        protected override void DispatchDraw(Canvas canvas)
        {
            base.DispatchDraw(canvas);
            var save = canvas.Save();
            canvas.ClipRect(0, Math.Max(0, Height - footerHeight), Width, Height);
            using var opening = new global::Android.Graphics.Path();
            opening.AddRoundRect(new RectF(inset, -radius, Width - inset, Height - inset),
                radius, radius, global::Android.Graphics.Path.Direction.Cw!);
            canvas.ClipOutPath(opening);
            rail.SetBounds(0, 0, Width, Height);
            rail.Draw(canvas);
            canvas.RestoreToCount(save);
        }
    }

    // Stretch the authored body separately so the divider follows the real footer.
    sealed class LauncherShellDrawable : Drawable
    {
        readonly Bitmap bitmap;
        readonly int footerHeight;
        readonly Paint paint = new(PaintFlags.FilterBitmap);

        public LauncherShellDrawable(Bitmap bitmap, int footerHeight)
        {
            this.bitmap = bitmap;
            this.footerHeight = footerHeight;
        }

        public override void Draw(Canvas canvas)
        {
            var headerSource = bitmap.Height * 94 / 1000;
            var dividerSource = bitmap.Height * 870 / 1000;
            var headerBottom = Bounds.Top + Bounds.Width() * headerSource / bitmap.Width;
            var dividerTop = Math.Max(headerBottom, Bounds.Bottom - footerHeight);
            canvas.DrawBitmap(bitmap, new Rect(0, 0, bitmap.Width, headerSource),
                new Rect(Bounds.Left, Bounds.Top, Bounds.Right, headerBottom), paint);
            canvas.DrawBitmap(bitmap, new Rect(0, headerSource, bitmap.Width, dividerSource),
                new Rect(Bounds.Left, headerBottom, Bounds.Right, dividerTop), paint);
            canvas.DrawBitmap(bitmap, new Rect(0, dividerSource, bitmap.Width, bitmap.Height),
                new Rect(Bounds.Left, dividerTop, Bounds.Right, Bounds.Bottom), paint);
        }

        public override void SetAlpha(int alpha) { paint.Alpha = alpha; InvalidateSelf(); }
        public override void SetColorFilter(ColorFilter? filter) { paint.SetColorFilter(filter); InvalidateSelf(); }
        public override int Opacity => (int)Format.Opaque;
    }

    Drawable LauncherControlBackground(int row)
    {
        launcherControlsArtwork ??= DecodeImporterArtwork("runtime/mods/ra2/uibits/launcher-v4/controls.png");
        if (launcherControlsArtwork == null) return ImporterButtonFallback(row == 1 ? 1 : 0);
        var atlas = launcherControlsArtwork;
        // Equal-height generated rows. Retain round corners while stretching only
        // the full interior and straight rim strips, with no cropped right edge.
        return new ImporterNineSliceDrawable(atlas,
            new Rect(0, atlas.Height * row / 4, atlas.Width, atlas.Height * (row + 1) / 4),
            Math.Max(1, atlas.Width * 48 / 1536), Dp(row == 0 ? 18 : 12));
    }

    Drawable LauncherNavigationBackground(bool selected, bool first, bool last)
    {
        launcherControlsArtwork ??= DecodeImporterArtwork("runtime/mods/ra2/uibits/launcher-v4/controls.png");
        return launcherControlsArtwork == null ? ImporterButtonFallback(selected ? 1 : 0)
            : new LauncherNavigationDrawable(launcherControlsArtwork, selected, Dp(1), first ? Dp(18) : 0, last ? Dp(18) : 0);
    }

    // Clip the children and their native pressed/foreground layers together.
    sealed class LauncherNavigationLayout : LinearLayout
    {
        readonly float radius;

        public LauncherNavigationLayout(global::Android.Content.Context context, float radius) : base(context)
        {
            this.radius = radius;
            SetLayerType(LayerType.Software, null);
        }

        protected override void DispatchDraw(Canvas canvas)
        {
            var save = canvas.Save();
            using var clip = new global::Android.Graphics.Path();
            clip.AddRoundRect(new RectF(0, 0, Width, Height),
                new[] { 0f, 0f, 0f, 0f, radius, radius, radius, radius },
                global::Android.Graphics.Path.Direction.Cw!);
            canvas.ClipPath(clip);
            base.DispatchDraw(canvas);
            canvas.RestoreToCount(save);
        }
    }

    // Use the authored texture and straight rim only, without individual rounded cards.
    sealed class LauncherNavigationDrawable : Drawable
    {
        readonly Bitmap bitmap;
        readonly bool selected;
        bool pressed;
        readonly int rim;
        readonly float leftRadius;
        readonly float rightRadius;
        readonly Paint paint = new(PaintFlags.FilterBitmap);

        public LauncherNavigationDrawable(Bitmap bitmap, bool selected, int rim, float leftRadius, float rightRadius)
        {
            this.bitmap = bitmap;
            this.selected = selected;
            this.rim = rim;
            this.leftRadius = leftRadius;
            this.rightRadius = rightRadius;
        }

        public override void Draw(Canvas canvas)
        {
            canvas.Save();
            using var clip = new global::Android.Graphics.Path();
            clip.AddRoundRect(new RectF(Bounds), new[] { 0f, 0f, 0f, 0f,
                rightRadius, rightRadius, leftRadius, leftRadius }, global::Android.Graphics.Path.Direction.Cw!);
            canvas.ClipPath(clip);
            // Preserve the authored red active texture. Only paint changes on press.
            var top = bitmap.Height * (selected || pressed ? 1 : 3) / 4;
            var height = bitmap.Height / 4;
            canvas.DrawBitmap(bitmap, new Rect(bitmap.Width / 10, top + height / 8,
                bitmap.Width * 9 / 10, top + height * 7 / 8), Bounds, paint);
            canvas.DrawBitmap(bitmap, new Rect(bitmap.Width / 2, top + 10,
                bitmap.Width / 2 + 2, top + 16),
                new Rect(Bounds.Left, Bounds.Top, Bounds.Right, Bounds.Top + rim), paint);
            canvas.DrawBitmap(bitmap, new Rect(7, top + height / 3, 14, top + height * 2 / 3),
                new Rect(Bounds.Left, Bounds.Top, Bounds.Left + rim, Bounds.Bottom), paint);
            canvas.Restore();
        }

        public override bool IsStateful => true;

        protected override bool OnStateChange(int[]? state)
        {
            var next = state != null && Array.IndexOf(state, global::Android.Resource.Attribute.StatePressed) >= 0;
            if (pressed == next) return false;
            pressed = next;
            InvalidateSelf();
            return true;
        }

        public override void SetAlpha(int alpha) { paint.Alpha = alpha; InvalidateSelf(); }
        public override void SetColorFilter(ColorFilter? filter) { paint.SetColorFilter(filter); InvalidateSelf(); }
        public override int Opacity => (int)Format.Translucent;
    }

    void SetLauncherNavigationIcon(Button button, string key, string label)
    {
        var index = key switch { "home" => 0, "resources" => 1, "thanks" => 2, "about" => 3, _ => -1 };
        if (index < 0) return;
        launcherNavigationArtwork ??= DecodeImporterArtwork("runtime/mods/ra2/uibits/launcher-v4/navigation.png");
        if (launcherNavigationArtwork == null) return;
        var atlas = launcherNavigationArtwork;
        var icon = new LauncherIconDrawable(atlas, new Rect(atlas.Width * index / 4, 0, atlas.Width * (index + 1) / 4, atlas.Height));
        icon.SetBounds(0, 0, Dp(IsNativeTablet ? 46 : 42), Dp(IsNativeTablet ? 46 : 42));
        var text = new global::Android.Text.SpannableString("\uFFFC  " + label);
        text.SetSpan(new LauncherNavigationIconSpan(icon), 0, 1, global::Android.Text.SpanTypes.ExclusiveExclusive);
        button.TextFormatted = text;
    }

    sealed class LauncherNavigationIconSpan : global::Android.Text.Style.ImageSpan
    {
        public LauncherNavigationIconSpan(Drawable drawable) : base(drawable) { }

        public override int GetSize(Paint paint, Java.Lang.ICharSequence? text, int start, int end,
            Paint.FontMetricsInt? fontMetrics)
        {
            // Keep the text baseline centered. ImageSpan otherwise expands ascent only.
            if (fontMetrics != null) paint.GetFontMetricsInt(fontMetrics);
            return Drawable?.Bounds.Width() ?? 0;
        }

        public override void Draw(Canvas canvas, Java.Lang.ICharSequence? text, int start, int end,
            float x, int top, int y, int bottom, Paint paint)
        {
            var drawable = Drawable;
            if (drawable == null) return;
            var metrics = paint.GetFontMetrics();
            var iconTop = y + (metrics.Ascent + metrics.Descent) / 2 - drawable.Bounds.Height() / 2f;
            canvas.Save();
            canvas.Translate(x, iconTop);
            drawable.Draw(canvas);
            canvas.Restore();
        }
    }

    ImageView LauncherIcon(int index)
    {
        launcherIconsArtwork ??= DecodeImporterArtwork("runtime/mods/ra2/uibits/launcher-v4/icons.png");
        var image = new ImageView(this);
        image.SetScaleType(ImageView.ScaleType.FitCenter);
        if (launcherIconsArtwork != null)
        {
            var atlas = launcherIconsArtwork;
            var left = atlas.Width * (index % 4) / 4;
            var top = atlas.Height * (index / 4) / 2;
            image.SetImageDrawable(new LauncherIconDrawable(atlas,
                new Rect(left, top, atlas.Width * (index % 4 + 1) / 4, atlas.Height * (index / 4 + 1) / 2)));
        }
        return image;
    }

    LinearLayout AddLauncherCard(LinearLayout row, int icon, string title)
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.Background = LauncherControlBackground(0);
        card.SetPadding(Dp(18), Dp(10), Dp(18), Dp(12));
        row.AddView(card, new LinearLayout.LayoutParams(0, -1, 1) { LeftMargin = Dp(6), RightMargin = Dp(6) });
        row.SetGravity(GravityFlags.CenterVertical);
        row.LayoutChange += (_, _) =>
        {
            var height = Math.Max(Dp(120), (int)(row.Height * .74));
            if (card.LayoutParameters!.Height != height)
                card.LayoutParameters = new LinearLayout.LayoutParams(0, height, 1) { LeftMargin = Dp(6), RightMargin = Dp(6) };
        };
        card.AddView(LauncherIcon(icon), new LinearLayout.LayoutParams(-1, 0, 1));
        var label = NoticeText(title, IsNativeTablet ? 28 : 22, ShellText);
        label.Gravity = GravityFlags.Center;
        card.AddView(label, new LinearLayout.LayoutParams(-1, Dp(38)));
        return card;
    }

    void AddLauncherCardAction(LinearLayout card, string title, Action action)
    {
        var button = ImportAction(title, action);
        button.Background = LauncherControlBackground(1);
        card.AddView(button, new LinearLayout.LayoutParams(-1, Dp(ShellActionHeight)));
    }

    void AddLauncherTile(LinearLayout row, int icon, string title, Action action)
    {
        var tile = AddLauncherCard(row, icon, title);
        tile.Clickable = true;
        tile.Focusable = true;
        tile.ContentDescription = title;
        tile.Click += (_, _) => action();
    }

    sealed class LauncherIconDrawable : Drawable
    {
        readonly Bitmap bitmap;
        readonly Rect source;
        readonly Paint paint = new(PaintFlags.FilterBitmap | PaintFlags.AntiAlias);
        public LauncherIconDrawable(Bitmap bitmap, Rect source) { this.bitmap = bitmap; this.source = source; }
        public override void Draw(Canvas canvas)
        {
            var scale = Math.Min(Bounds.Width() / (float)source.Width(), Bounds.Height() / (float)source.Height());
            var width = source.Width() * scale;
            var height = source.Height() * scale;
            var left = Bounds.Left + (Bounds.Width() - width) / 2;
            var top = Bounds.Top + (Bounds.Height() - height) / 2;
            canvas.DrawBitmap(bitmap, source, new RectF(left, top, left + width, top + height), paint);
        }
        public override void SetAlpha(int alpha) { paint.Alpha = alpha; InvalidateSelf(); }
        public override void SetColorFilter(ColorFilter? filter) { paint.SetColorFilter(filter); InvalidateSelf(); }
        public override int Opacity => (int)Format.Translucent;
    }
}
