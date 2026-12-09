namespace NowBar.App.Models;

/// <summary>
/// 둠스데이 테마의 개봉 카운트다운: 「어벤져스: 둠스데이」 국내 개봉일(2026-12-16, 북미보다 이틀 먼저)까지 남은 날.
/// 개봉 전에는 D-n, 당일은 D-DAY, 다음 날부터는 보이지 않는다.
/// </summary>
public static class ReleaseCountdown
{
    public static readonly DateOnly ReleaseDate = new(2026, 12, 16);
    public const string Title = "어벤져스: 둠스데이";

    /// <summary>캡슐에 표시할 글자. 개봉 다음 날부터는 null.</summary>
    public static string? Label(DateOnly today)
    {
        var days = ReleaseDate.DayNumber - today.DayNumber;
        if (days < 0) return null;
        return days == 0 ? "D-DAY" : $"D-{days}";
    }

    public static string Tooltip(DateOnly today)
    {
        var days = ReleaseDate.DayNumber - today.DayNumber;
        return days switch
        {
            > 0 => $"{Title} 국내 개봉 ({ReleaseDate:M월 d일})까지 {days}일",
            0 => $"오늘 {Title} 국내 개봉!",
            _ => $"{Title} 상영 중",
        };
    }
}
