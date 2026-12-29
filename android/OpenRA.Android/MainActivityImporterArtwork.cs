using System;
using Android.Graphics;
using Android.Graphics.Drawables;
using Color = Android.Graphics.Color;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    Bitmap? importerButtonAtlas;
    Bitmap? importerSupporterPanel;
    bool importerControlArtworkLoaded;

    void LoadImporterControlArtwork()
    {
        if (importerControlArtworkLoaded) return;
        importerControlArtworkLoaded = true;
        Bitmap? Load(string file)
        {
            try
            {
                return DecodeImporterArtwork("runtime/mods/ra2/uibits/importer-v3/" + file);
            }
            catch (Exception error) { global::Android.Util.Log.Warn(Tag, "Importer control artwork: " + error.GetType().Name); return null; }
        }
        importerButtonAtlas = TacticalImporter ? DecodeImporterArtwork("runtime/mods/ra2/uibits/lobby-posters/tactical-rounded-controls.png") : Load("button-states-v1.png");
        importerSupporterPanel = Load("supporter-panel-v1.png");
    }

    Drawable ImporterButtonBackground(bool navigation)
    {
        var states = new StateListDrawable();
        states.AddState(new[] { -global::Android.Resource.Attribute.StateEnabled }, LauncherControlBackground(3));
        states.AddState(new[] { global::Android.Resource.Attribute.StatePressed }, LauncherControlBackground(1));
        states.AddState(new[] { global::Android.Resource.Attribute.StateSelected }, LauncherControlBackground(1));
        states.AddState(Array.Empty<int>(), LauncherControlBackground(navigation ? 3 : 1));
        return states;
    }

    Drawable ImporterButtonFallback(int state)
    {
        // Preserve affordances even if the optional artwork could not be decoded.
        // Navigation selected/pressed states use this same red fallback.
        var fill = state switch
        {
            1 => Color.Rgb(103, 19, 23), // selected
            2 => Color.Rgb(148, 32, 35), // pressed
            3 => Color.Rgb(32, 33, 34), // disabled
            _ => Color.Rgb(32, 42, 45), // normal
        };
        var drawable = new GradientDrawable();
        drawable.SetColor(fill);
        drawable.SetCornerRadius(Dp(2));
        drawable.SetStroke(Dp(1), state == 3 ? Color.Rgb(70, 73, 74) : Color.Rgb(125, 132, 128));
        return drawable;
    }

    Drawable ImporterSupporterBackground()
    {
        return LauncherControlBackground(0);
    }

    // The metal rim occupies roughly 2 dp inside an at-most-8 dp corner cell.
    // Stretch only the middle strips/texture, preserving all four frame corners.
    sealed class ImporterNineSliceDrawable : Drawable
    {
        readonly Bitmap bitmap;
        readonly Rect source;
        readonly int sourceCorner;
        readonly float cornerPixels;
        readonly Paint paint = new(PaintFlags.FilterBitmap | PaintFlags.AntiAlias);
        readonly Rect cell = new();
        readonly RectF destination = new();

        public ImporterNineSliceDrawable(Bitmap bitmap, Rect source, int sourceCorner, float cornerPixels)
        {
            this.bitmap = bitmap;
            this.source = source;
            this.sourceCorner = Math.Min(sourceCorner, Math.Min(source.Width(), source.Height()) / 2);
            this.cornerPixels = cornerPixels;
        }

        public override void Draw(Canvas canvas)
        {
            var bounds = Bounds;
            var dx = Math.Min(cornerPixels, bounds.Width() / 2f);
            var dy = Math.Min(cornerPixels, bounds.Height() / 2f);
            for (var row = 0; row < 3; row++)
                for (var column = 0; column < 3; column++)
                {
                    int SourceEdge(int index, int start, int end) => index switch { 0 => start, 1 => start + sourceCorner, 2 => end - sourceCorner, _ => end };
                    float TargetEdge(int index, float start, float end, float inset) => index switch { 0 => start, 1 => start + inset, 2 => end - inset, _ => end };
                    cell.Set(SourceEdge(column, source.Left, source.Right), SourceEdge(row, source.Top, source.Bottom),
                        SourceEdge(column + 1, source.Left, source.Right), SourceEdge(row + 1, source.Top, source.Bottom));
                    destination.Set(TargetEdge(column, bounds.Left, bounds.Right, dx), TargetEdge(row, bounds.Top, bounds.Bottom, dy),
                        TargetEdge(column + 1, bounds.Left, bounds.Right, dx), TargetEdge(row + 1, bounds.Top, bounds.Bottom, dy));
                    canvas.DrawBitmap(bitmap, cell, destination, paint);
                }
        }

        public override void SetAlpha(int alpha) { paint.Alpha = alpha; InvalidateSelf(); }
        public override void SetColorFilter(ColorFilter? colorFilter) { paint.SetColorFilter(colorFilter); InvalidateSelf(); }
        public override int Opacity => (int)Format.Translucent;
    }

    // Idle navigation shows the shell texture and one divider, never six boxed
    // buttons. Red atlas artwork appears only for selected/pressed navigation.
    sealed class NavigationDividerDrawable : Drawable
    {
        readonly Paint paint;
        readonly float thickness;
        public NavigationDividerDrawable(float thickness, bool disabled)
        {
            this.thickness = thickness;
            paint = new Paint { Color = Color.Argb(disabled ? 65 : 135, 130, 137, 132), StrokeWidth = thickness };
        }
        public override void Draw(Canvas canvas) => canvas.DrawLine(Bounds.Left, Bounds.Bottom - thickness / 2,
            Bounds.Right, Bounds.Bottom - thickness / 2, paint);
        public override void SetAlpha(int alpha) { paint.Alpha = alpha; InvalidateSelf(); }
        public override void SetColorFilter(ColorFilter? colorFilter) { paint.SetColorFilter(colorFilter); InvalidateSelf(); }
        public override int Opacity => (int)Format.Translucent;
    }
}
