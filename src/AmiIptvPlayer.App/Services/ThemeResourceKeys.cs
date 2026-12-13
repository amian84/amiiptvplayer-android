namespace AmiIptvPlayer.App.Services;

// Shared keys for the theme resources defined in Resources/Styles/Colors.xaml.
// MauiThemeApplier uses these constants so the key names live in one
// place. They are still plain strings: renaming a key here without
// renaming it in Colors.xaml (or in the DynamicResource references)
// would fail silently at runtime, not at build time, so keep the three
// in sync when touching them.
internal static class ThemeResourceKeys
{
    internal const string AccentColor = "AccentColor";

    internal const string PageBackgroundColor = "PageBackgroundColor";

    internal const string CardBackgroundColor = "CardBackgroundColor";

    internal const string PrimaryTextColor = "PrimaryTextColor";

    internal const string SecondaryTextColor = "SecondaryTextColor";
}
