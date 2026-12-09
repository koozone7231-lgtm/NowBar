using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NowBar.App.Controls;

namespace NowBar.Tests;

/// <summary>모든 얼굴 표정이 예외 없이 그려지고 눈이 실제로 보이는지 (화면 밖 렌더링).</summary>
public sealed class FaceRenderTests
{
    public static IEnumerable<object[]> Moods() => Enum.GetValues<FaceMood>().Select(m => new object[] { m });

    private static ResourceDictionary? FindIcons()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "src", "NowBar.App", "Resources", "Icons", "Icons.xaml");
            if (!File.Exists(path)) continue;
            using var stream = File.OpenRead(path);
            return (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
        }
        return null;
    }

    [Theory]
    [MemberData(nameof(Moods))]
    public void Every_mood_renders_visible_eyes(FaceMood mood) => Render(mood, mask: false);

    /// <summary>둠스데이 테마의 가면 얼굴도 모든 표정에서 눈이 보이는지.</summary>
    [Theory]
    [MemberData(nameof(Moods))]
    public void Every_mood_renders_with_the_mask_face(FaceMood mood) => Render(mood, mask: true);

    private static void Render(FaceMood mood, bool mask)
    {
        int lit = 0;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var face = new FaceView { Mood = mood };
                // 음표·번개 아이콘은 앱의 아이콘 사전에서 찾으므로, 소스의 아이콘 사전을 읽어 붙인다
                if (FindIcons() is { } icons) face.Resources.MergedDictionaries.Add(icons);
                if (mask) face.Resources["Face.Mask"] = true;
                var host = new System.Windows.Controls.Border { Background = Brushes.Black, Child = face, Width = 72, Height = 32 };
                host.Measure(new Size(72, 32));
                host.Arrange(new Rect(0, 0, 72, 32));
                host.UpdateLayout();

                var bmp = new RenderTargetBitmap(72 * 2, 32 * 2, 192, 192, PixelFormats.Pbgra32);
                bmp.Render(host);
                var pixels = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
                bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
                for (var i = 0; i < pixels.Length; i += 4)
                    if (pixels[i] + pixels[i + 1] + pixels[i + 2] > 150) lit++;

                // 확인용 이미지 저장 (테스트 데이터 폴더)
                var dir = Path.Combine(Path.GetTempPath(), "nowbar-face-renders");
                Directory.CreateDirectory(dir);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(Path.Combine(dir, $"{(mask ? "mask-" : "")}{mood}.png"));
                encoder.Save(fs);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(error);
        Assert.True(lit > 20, $"{mood}: 눈이 거의 그려지지 않았습니다 ({lit}px)");
    }
}

/// <summary>둠스데이 작업 완료: 충격파가 퍼지는 도중 프레임이 실제로 링을 그리는지 (애니메이션 값을 직접 지정).</summary>
public sealed class DoomsdayVictoryFrameTests
{
    [Theory]
    [InlineData(0.3)]
    [InlineData(0.6)]
    public void Shockwave_is_drawn_mid_animation(double wave)
    {
        int ringPixels = 0;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var face = new FaceView { Mood = FaceMood.Happy };
                face.Resources["Face.Mask"] = true;
                face.Resources["Brush.Accent"] = new SolidColorBrush(Color.FromRgb(0x2E, 0xE0, 0x7A));
                var dp = (DependencyProperty)typeof(FaceView).GetField("WaveProperty",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
                face.SetValue(dp, wave);
                var host = new System.Windows.Controls.Border { Background = Brushes.Black, Child = face, Width = 140, Height = 48, Padding = new Thickness(34, 8, 34, 8) };
                host.Measure(new Size(140, 48));
                host.Arrange(new Rect(0, 0, 140, 48));
                host.UpdateLayout();
                var bmp = new RenderTargetBitmap(280, 96, 192, 192, PixelFormats.Pbgra32);
                bmp.Render(host);
                var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
                bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
                // 왼쪽 절반의 초록 픽셀 = 링 (✓는 오른쪽, 눈은 흰색)
                for (var y = 0; y < bmp.PixelHeight; y++)
                    for (var x = 0; x < bmp.PixelWidth / 2; x++)
                    {
                        var i = (y * bmp.PixelWidth + x) * 4;
                        if (px[i + 1] > 60 && px[i + 1] > px[i + 2] + 20) ringPixels++;
                    }
                var dir = Path.Combine(Path.GetTempPath(), "nowbar-face-renders");
                Directory.CreateDirectory(dir);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(Path.Combine(dir, $"victory-wave-{wave:0.0}.png"));
                enc.Save(fs);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
        Assert.True(ringPixels > 10, $"링이 보이지 않음 ({ringPixels}px)");
    }
}

/// <summary>둠스데이 가면 눈을 캡슐 크기(120×48, 어두운 배경)로 모든 표정 렌더링 — 확인용 이미지 + 후드가 실제로 그려지는지.</summary>
public sealed class HoodedFaceRenderTests
{
    public static IEnumerable<object[]> Moods() => Enum.GetValues<FaceMood>().Select(m => new object[] { m });

    [Theory]
    [MemberData(nameof(Moods))]
    public void Hood_and_mask_render_in_a_capsule(FaceMood mood)
    {
        int hoodPixels = 0;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var face = new FaceView { Mood = mood };
                face.Resources["Face.Mask"] = true;
                face.Resources["Brush.Accent"] = new SolidColorBrush(Color.FromRgb(0x2E, 0xE0, 0x7A));
                face.Resources["Brush.FaceEye"] = new SolidColorBrush(Color.FromRgb(0x8C, 0xFF, 0xC0));
                var host = new System.Windows.Controls.Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x10, 0x0D)), Child = face,
                    Width = 140, Height = 48, Padding = new Thickness(34, 8, 34, 8),
                };
                host.Measure(new Size(140, 48));
                host.Arrange(new Rect(0, 0, 140, 48));
                host.UpdateLayout();
                var bmp = new RenderTargetBitmap(420, 144, 288, 288, PixelFormats.Pbgra32);
                bmp.Render(host);
                var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
                bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
                // 빛나는 눈 픽셀 수 (밝은 색)
                for (var i = 0; i < px.Length; i += 4)
                    if (Math.Max(px[i + 2], Math.Max(px[i + 1], px[i])) > 100) hoodPixels++; // 오프라인은 회색 눈
                var dir = Path.Combine(Path.GetTempPath(), "nowbar-face-renders");
                Directory.CreateDirectory(dir);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(Path.Combine(dir, $"hood-{mood}.png"));
                enc.Save(fs);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
        Assert.True(hoodPixels > 200, $"{mood}: 눈이 거의 보이지 않음 ({hoodPixels}px)");
    }
}
