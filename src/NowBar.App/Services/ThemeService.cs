using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using NowBar.App.Models;

namespace NowBar.App.Services;

/// <summary>
/// 설정(테마·배경 투명도·강조색)에 맞춰 앱 전역 브러시 리소스를 교체한다. 모든 화면은 DynamicResource로 참조한다.
/// 기본(다크·라이트)은 Spotify 영감 디자인: UI는 무채색, 색은 강조색 하나와 의미 색(경고·오류·안내)만 사용한다.
/// 둠스데이: 종말 분위기의 독자 디자인 — 녹색 기운이 도는 쇠빛 검정, 독성 에메랄드 강조, 건메탈→에메랄드 테두리,
/// 빛바랜 금색 경고, 가면 뒤에서 빛나는 듯한 민트색 눈. (특정 영화·캐릭터의 로고·이미지는 쓰지 않는다)
/// </summary>
public static class ThemeService
{
    public const string DefaultAccent = "#1ED760";
    /// <summary>둠스데이 테마의 강조색 (테마 분위기를 위해 고정).</summary>
    public const string DoomsdayAccent = "#2EE07A";

    public static readonly string[] AccentPresets =
        [DefaultAccent, "#539DF5", "#FFA42B", "#F3727F", "#BCA5FF", "#FFFFFF"];

    /// <summary>테마 하나의 색 묶음.</summary>
    public sealed record Palette(
        string Background, string Card, string Surface, string Selected, string Border, string Outline, string Divider,
        string Text, string SubText, string Hover, string Pressed, string Track,
        string Warning, string Danger, string Info,
        string? FaceEye = null, string? BorderSheen = null, string? FaceGlow = null);

    public static readonly Palette Dark = new(
        "#121212", "#181818", "#1F1F1F", "#2A2A2A", "#2A2A2A", "#7C7C7C", "#2A2A2A",
        "#FFFFFF", "#B3B3B3", "#12FFFFFF", "#22FFFFFF", "#4D4D4D",
        "#FFA42B", "#F3727F", "#539DF5");

    public static readonly Palette Light = new(
        "#F6F6F6", "#FFFFFF", "#EEEEEE", "#E2E2E2", "#DDDDDD", "#8A8A8A", "#E2E2E2",
        "#121212", "#6A6A6A", "#0D000000", "#1A000000", "#CBCBCB",
        "#C76B00", "#D2283A", "#1F6FD1");

    public static readonly Palette Doomsday = new(
        Background: "#0B100D", Card: "#101813", Surface: "#16211B", Selected: "#1E2D24",
        Border: "#2C3D33", Outline: "#6E8577", Divider: "#1C2A22",
        Text: "#E6EEE8", SubText: "#8EA396", Hover: "#142EE07A", Pressed: "#262EE07A", Track: "#2B3B32",
        Warning: "#E2B04A", Danger: "#FF5E52", Info: "#63B6C8",
        FaceEye: "#8CFFC0", BorderSheen: "#1F7A4A", FaceGlow: DoomsdayAccent);

    public static Palette For(AppTheme theme) => theme switch
    {
        AppTheme.Light => Light,
        AppTheme.Doomsday => Doomsday,
        _ => Dark,
    };

    /// <summary>테마와 사용자 강조색 설정으로 실제 강조색을 정한다.</summary>
    public static Color ResolveAccent(AppTheme theme, string? accentSetting)
    {
        // 둠스데이는 테마의 일부로 독성 에메랄드에 고정 (강조색 설정은 다크·라이트에서만)
        if (theme == AppTheme.Doomsday) return Hex(DoomsdayAccent);
        return TryHex(accentSetting) ?? Hex(DefaultAccent);
    }

    public static void Apply(AppSettings s)
    {
        var res = Application.Current.Resources;
        var p = For(s.Theme);

        var bg = Hex(p.Background);
        var alpha = (byte)Math.Round(Math.Clamp(s.BackgroundOpacity, 0.5, 1.0) * 255);
        var text = Hex(p.Text);

        Set(res, "Brush.Island", Color.FromArgb(alpha, bg.R, bg.G, bg.B));
        Set(res, "Brush.Window", bg);
        Set(res, "Brush.Card", Hex(p.Card));
        Set(res, "Brush.Surface", Hex(p.Surface));
        Set(res, "Brush.Selected", Hex(p.Selected));
        Set(res, "Brush.Outline", Hex(p.Outline));
        Set(res, "Brush.Divider", Hex(p.Divider));
        Set(res, "Brush.Text", text);
        Set(res, "Brush.SubText", Hex(p.SubText));
        // 탭 아이콘은 무채색 — 색은 앨범 이미지와 강조색에서만 나온다
        Set(res, "Brush.Weather", text);
        Set(res, "Brush.Music", text);
        Set(res, "Brush.AI", text);
        Set(res, "Brush.Hover", Hex(p.Hover));
        Set(res, "Brush.Pressed", Hex(p.Pressed));
        Set(res, "Brush.Track", Hex(p.Track));
        Set(res, "Brush.Warning", Hex(p.Warning));
        Set(res, "Brush.Danger", Hex(p.Danger));
        Set(res, "Brush.Info", Hex(p.Info));

        // 테두리: 둠스데이는 건메탈 → 에메랄드 → 건메탈로 비스듬히 흐르는 금속 광택
        if (p.BorderSheen is { } sheen)
        {
            var border = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops =
                {
                    new GradientStop(Hex(p.Border), 0),
                    new GradientStop(Hex(sheen), 0.5),
                    new GradientStop(Hex(p.Border), 1),
                },
            };
            border.Freeze();
            res["Brush.Border"] = border;
        }
        else
        {
            Set(res, "Brush.Border", Hex(p.Border));
        }

        var accent = ResolveAccent(s.Theme, s.AccentColor);
        Set(res, "Brush.Accent", accent);
        Set(res, "Brush.Success", accent);
        // 강조색 위 글자는 밝기에 따라 검정/흰색 선택
        var luminance = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255;
        Set(res, "Brush.OnAccent", luminance > 0.55 ? Hex("#000000") : Hex("#FFFFFF"));

        // 둠스데이: 가면 얼굴 (가늘고 날카로운 눈) + 캡슐 가장자리를 두른 후드
        res["Face.Mask"] = s.Theme == AppTheme.Doomsday;
        var hood = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop(Hex("#3DB873"), 0),    // 위: 빛을 받은 에메랄드 천
                new GradientStop(Hex("#25854F"), 0.4),
                new GradientStop(Hex("#145232"), 1),    // 아래: 그늘
            },
        };
        hood.Freeze();
        res["Brush.Hood"] = hood;
        Set(res, "Brush.HoodShadow", Hex("#050806"));
        Set(res, "Brush.HoodHighlight", Color.FromArgb(0xE6, 0xC4, 0xFF, 0xDD)); // 후드 바깥 가장자리의 빛
        Set(res, "Brush.HoodOutline", Hex("#03100A"));                            // 그 바깥의 짙은 테 (밝은 화면에서도 또렷하게)
        // 쇠가면 표면: 녹색 기운이 도는 어두운 강철. 위쪽에 가는 반사광 띠, 아래로 갈수록 거의 검정
        var plate = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop(Hex("#2B3430"), 0),
                new GradientStop(Hex("#46524C"), 0.16),   // 반사광
                new GradientStop(Hex("#2A322E"), 0.3),
                new GradientStop(Hex("#19201D"), 0.65),
                new GradientStop(Hex("#0D1210"), 1),
            },
        };
        plate.Freeze();
        res["Brush.MaskPlate"] = plate;
        Set(res, "Brush.HoodEdge", Color.FromArgb(0x66, accentForHood(s).R, accentForHood(s).G, accentForHood(s).B));

        // 얼굴 눈: 기본은 글자색, 둠스데이는 빛나는 민트색 + 은은한 번짐
        Set(res, "Brush.FaceEye", p.FaceEye is { } eye ? Hex(eye) : text);
        // 가면 얼굴은 눈에만 빛을 직접 그리므로 얼굴 전체 효과는 쓰지 않는다 (반투명 면 음영까지 번지지 않게).
        // 글자(카운트다운)에는 은은한 빛.
        res["Effect.FaceGlow"] = null;
        if (p.FaceGlow is not null)
        {
            var glow = new DropShadowEffect { Color = accent, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.9 };
            glow.Freeze();
            res["Effect.TextGlow"] = glow;
        }
        else
        {
            res["Effect.TextGlow"] = null;
        }
    }

    private static Color accentForHood(AppSettings s) => ResolveAccent(s.Theme, s.AccentColor);

    public static Color? TryHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try { return (Color)ColorConverter.ConvertFromString(hex.Trim()); }
        catch (FormatException) { return null; }
    }

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static void Set(ResourceDictionary res, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[key] = brush;
    }
}
