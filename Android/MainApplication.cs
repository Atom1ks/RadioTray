using Android.App;
using Android.Runtime;

namespace RadioTray.Android;

[Application(
    Label = "RadioTray",
    Icon = "@drawable/radio",
    UsesCleartextTraffic = true,
    Theme = "@android:style/Theme.Material.NoActionBar")]
public sealed class MainApplication : Application
{
    public const string PlaybackChannelId = "radiotray-playback";

    public MainApplication(IntPtr handle, JniHandleOwnership owner) : base(handle, owner)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;

        var channel = new NotificationChannel(
            PlaybackChannelId,
            "Воспроизведение RadioTray",
            NotificationImportance.Low);
        GetSystemService(NotificationService)?.JavaCast<NotificationManager>()?.CreateNotificationChannel(channel);
    }
}