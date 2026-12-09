namespace AmiIptvPlayer.App.Services;

// Shared keys for the theme resources defined in Resources/Styles/Colors.xaml.
// MauiThemeApplier uses these constants so a typo or a rename breaks the
// build instead of silently creating a new resource key at runtime.
internal static class ThemeResourceKeys
{
    internal const string AccentColor = "AccentColor";

    internal const string PageBackgroundColor = "PageBackgroundColor";

    internal const string CardBackgroundColor = "CardBackgroundColor";

    internal const string PrimaryTextColor = "PrimaryTextColor";

    internal const string SecondaryTextColor = "SecondaryTextColor";
}
