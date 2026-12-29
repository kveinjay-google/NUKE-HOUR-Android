using System;
using Android.Content;
using Android.Database;
using Android.OS;
using Android.Provider;

namespace OpenRA.Android;

[ContentProvider(new[] { "${diagnosticAuthority}" }, Name = "com.nukehour.DiagnosticLogProvider", Exported = false, GrantUriPermissions = true)]
public sealed class DiagnosticLogProvider : ContentProvider
{
    const string FileName = "nukehour-diagnostics.txt";
    bool Matches(global::Android.Net.Uri uri) => uri.Authority == Context!.PackageName + ".diagnostics" && uri.Path == "/" + FileName;
    string LogPath => System.IO.Path.Combine(Context!.CacheDir!.AbsolutePath, "shared-diagnostics", FileName);
    public override bool OnCreate() => true;
    public override string? GetType(global::Android.Net.Uri uri) => Matches(uri) ? "text/plain" : null;
    public override ParcelFileDescriptor? OpenFile(global::Android.Net.Uri uri, string mode)
    {
        if (!Matches(uri) || mode != "r") throw new Java.IO.FileNotFoundException();
        return ParcelFileDescriptor.Open(new Java.IO.File(LogPath), ParcelFileMode.ReadOnly);
    }
    public override ICursor? Query(global::Android.Net.Uri uri, string[]? projection, string? selection, string[]? selectionArgs, string? sortOrder)
    {
        if (!Matches(uri)) return null;
        var columns = projection ?? new[] { OpenableColumns.DisplayName, OpenableColumns.Size };
        var cursor = new MatrixCursor(columns);
        var row = cursor.NewRow();
        foreach (var column in columns)
        {
            if (column == OpenableColumns.DisplayName) row.Add(FileName);
            else if (column == OpenableColumns.Size) row.Add(new Java.Lang.Long(new System.IO.FileInfo(LogPath).Length));
            else row.Add(null);
        }
        return cursor;
    }
    public override global::Android.Net.Uri? Insert(global::Android.Net.Uri uri, ContentValues? values) => throw new NotSupportedException();
    public override int Delete(global::Android.Net.Uri uri, string? selection, string[]? selectionArgs) => throw new NotSupportedException();
    public override int Update(global::Android.Net.Uri uri, ContentValues? values, string? selection, string[]? selectionArgs) => throw new NotSupportedException();
}
