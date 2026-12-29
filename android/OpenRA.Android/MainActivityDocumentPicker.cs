using Android.Content;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    void StartDocumentPicker(Intent intent, int requestCode)
    {
        // OEM file managers may replace OPEN_DOCUMENT with a cramped sheet.
        // DocumentsUI keeps the standard full-screen browser and URI grants.
        foreach (var package in new[] { "com.google.android.documentsui", "com.android.documentsui" })
        {
            using var systemIntent = new Intent(intent);
            systemIntent.SetPackage(package);
            try
            {
                StartActivityForResult(systemIntent, requestCode);
                return;
            }
            catch (ActivityNotFoundException)
            {
                // Some devices omit or disable this system component.
            }
        }

        StartActivityForResult(intent, requestCode);
    }
}
