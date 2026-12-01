namespace SoundHitch;

internal static class AppIcons
{
    internal static Icon Application { get; } = new(typeof(AppIcons), "Assets.App.ico");
    internal static Icon Paused { get; } = new(typeof(AppIcons), "Assets.Paused.ico");
}
