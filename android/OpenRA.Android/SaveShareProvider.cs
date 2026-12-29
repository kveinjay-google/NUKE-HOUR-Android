using System;
using System.IO;
using Android.Content;
using Android.Database;
using Android.OS;
using Android.Provider;

namespace OpenRA.Android;

[ContentProvider(new[] { "${saveShareAuthority}" }, Name = "com.nukehour.SaveShareProvider", Exported = false, GrantUriPermissions = true)]
public sealed class SaveShareProvider : ContentProvider
{
    internal const string ArchiveName = "save.orasav.zip";
    public override bool OnCreate() => true;

    string? Resolve(global::Android.Net.Uri uri)
    {
        var parts = uri.PathSegments;
        if (uri.Authority != Context!.PackageName + ".saves" || parts?.Count != 2 ||
            !Guid.TryParseExact(parts[0], "N", out var id) || parts[1] != ArchiveName)
            return null;
        return Path.Combine(Context.CacheDir!.AbsolutePath, "shared-saves", id.ToString("N"), ArchiveName);
    }

    public override string? GetType(global::Android.Net.Uri uri) => Resolve(uri) != null ? "application/zip" : null;

    public override ParcelFileDescriptor? OpenFile(global::Android.Net.Uri uri, string mode)
    {
        var path = Resolve(uri);
        if (path == null || mode != "r") throw new Java.IO.FileNotFoundException();
        return ParcelFileDescriptor.Open(new Java.IO.File(path), ParcelFileMode.ReadOnly);
    }

    public override ICursor? Query(global::Android.Net.Uri uri, string[]? projection, string? selection, string[]? selectionArgs, string? sortOrder)
    {
        var path = Resolve(uri);
        if (path == null || !File.Exists(path)) return null;
        var columns = projection ?? new[] { OpenableColumns.DisplayName, OpenableColumns.Size };
        var cursor = new MatrixCursor(columns);
        var row = cursor.NewRow();
        foreach (var column in columns)
        {
            if (column == OpenableColumns.DisplayName) row.Add(ArchiveName);
            else if (column == OpenableColumns.Size) row.Add(new Java.Lang.Long(new FileInfo(path).Length));
            else row.Add(null);
        }
        return cursor;
    }

    public override global::Android.Net.Uri? Insert(global::Android.Net.Uri uri, ContentValues? values) => throw new NotSupportedException();
    public override int Delete(global::Android.Net.Uri uri, string? selection, string[]? selectionArgs) => throw new NotSupportedException();
    public override int Update(global::Android.Net.Uri uri, ContentValues? values, string? selection, string[]? selectionArgs) => throw new NotSupportedException();
}
