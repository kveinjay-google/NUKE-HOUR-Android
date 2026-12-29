using System;
using System.IO;
using System.Threading.Tasks;
using Android.Content;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    internal async Task ShareGameSaveAsync(string source)
    {
        var root = Path.Combine(CacheDir!.AbsolutePath, "shared-saves");
        var id = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(root, id);
        var destination = Path.Combine(directory, SaveShareProvider.ArchiveName);
        try
        {
            // The browser deletes its temporary export as soon as this callback completes.
            // Keep an independent cache copy while the receiving application reads its URI.
            await Task.Run(() =>
            {
                Directory.CreateDirectory(root);
                foreach (var old in Directory.EnumerateDirectories(root))
                {
                    if (!Guid.TryParseExact(Path.GetFileName(old), "N", out _) ||
                        Directory.GetLastWriteTimeUtc(old) >= DateTime.UtcNow.AddDays(-7)) continue;
                    try { Directory.Delete(old, true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                Directory.CreateDirectory(directory);
                File.Copy(source, destination, false);
            });

            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            RunOnUiThread(() =>
            {
                try
                {
                    if (IsDestroyed || IsFinishing) throw new InvalidOperationException("Game window unavailable for sharing.");
                    var uri = global::Android.Net.Uri.Parse("content://" + PackageName + ".saves/" + id + "/" + SaveShareProvider.ArchiveName)!;
                    var intent = new Intent(Intent.ActionSend);
                    intent.SetType("application/zip");
                    intent.PutExtra(Intent.ExtraStream, uri);
                    intent.ClipData = ClipData.NewRawUri("NUKE HOUR save", uri);
                    intent.AddFlags(ActivityFlags.GrantReadUriPermission);
                    StartActivity(Intent.CreateChooser(intent, ShellCopy("分享存档", "Share saved game")));
                    completion.TrySetResult(true);
                }
                catch (Exception error) { completion.TrySetException(error); }
            });
            await completion.Task;
        }
        catch
        {
            try { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
