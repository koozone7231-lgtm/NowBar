using System.Windows.Media;
using NowBar.App.Models;
using NowBar.App.Services;

namespace NowBar.Tests;

public sealed class ThemeTests
{
    [Fact]
    public void Doomsday_is_its_own_dark_palette()
    {
        var p = ThemeService.For(AppTheme.Doomsday);
        Assert.NotEqual(ThemeService.Dark, p);
        Assert.NotNull(p.FaceEye);      // 빛나는 눈
        Assert.NotNull(p.BorderSheen);  // 금속 광택 테두리
        Assert.NotNull(p.FaceGlow);
        // 어두운 배경 위 밝은 글자 (읽을 수 있는 대비)
        Assert.True(Luma(p.Text) - Luma(p.Background) > 0.75);
        Assert.True(Luma(p.SubText) - Luma(p.Surface) > 0.35);
    }

    [Fact]
    public void Doomsday_always_uses_emerald()
    {
        Assert.Equal(Hex(ThemeService.DoomsdayAccent), ThemeService.ResolveAccent(AppTheme.Doomsday, ThemeService.DefaultAccent));
        Assert.Equal(Hex(ThemeService.DoomsdayAccent), ThemeService.ResolveAccent(AppTheme.Doomsday, "#539DF5"));
        Assert.Equal(Hex("#539DF5"), ThemeService.ResolveAccent(AppTheme.Dark, "#539DF5"));
        Assert.Equal(Hex(ThemeService.DefaultAccent), ThemeService.ResolveAccent(AppTheme.Dark, ThemeService.DefaultAccent));
    }

    [Fact]
    public void Doomsday_survives_saving_and_loading()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { Theme = AppTheme.Doomsday }, SettingsService.JsonOptions);
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, SettingsService.JsonOptions)!;
        Assert.Equal(AppTheme.Doomsday, back.Theme);
    }

    private static Color Hex(string h) => (Color)ColorConverter.ConvertFromString(h);
    private static double Luma(string h) { var c = Hex(h); return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255; }
}

public sealed class ReleaseCountdownTests
{
    [Theory]
    [InlineData(2026, 12, 9, "D-7")]
    [InlineData(2026, 12, 15, "D-1")]
    [InlineData(2026, 12, 16, "D-DAY")]
    [InlineData(2026, 12, 17, null)]   // 개봉 다음 날부터 숨김
    [InlineData(2026, 11, 16, "D-30")]
    public void Counts_down_to_the_korean_release(int y, int m, int d, string? expected) =>
        Assert.Equal(expected, ReleaseCountdown.Label(new DateOnly(y, m, d)));

    [Fact]
    public void Tooltip_names_the_date()
    {
        Assert.Contains("7일", ReleaseCountdown.Tooltip(new DateOnly(2026, 12, 9)));
        Assert.Contains("12월 16일", ReleaseCountdown.Tooltip(new DateOnly(2026, 12, 9)));
        Assert.Contains("오늘", ReleaseCountdown.Tooltip(new DateOnly(2026, 12, 16)));
    }
}
