using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NowBar.App.Controls;

/// <summary>축소된 캡슐에 표시하는 얼굴의 표정.</summary>
public enum FaceMood
{
    /// <summary>평소: 기본 눈, 가끔 깜빡이고 두리번거림</summary>
    Idle,
    /// <summary>Claude 작업 중: 가늘게 뜬 눈이 좌우로 훑음 (읽는 중)</summary>
    Working,
    /// <summary>사용자 응답 필요: 위를 올려다보는 경고색 눈</summary>
    Waiting,
    /// <summary>음악 감상: 웃는 눈(◠ ◠)이 박자에 맞춰 까딱이고 음표가 떠오름</summary>
    Music,
    /// <summary>방금 작업 완료: 웃는 눈이 살짝 왼쪽으로 비키고, 오른쪽에 초록 ✓가 슥 그어짐</summary>
    Happy,
    /// <summary>오류: ✕ ✕ 눈</summary>
    Error,
    /// <summary>배터리 부족: 반쯤 감긴 지친 눈 (경고색)</summary>
    LowBattery,
    /// <summary>인터넷 끊김: 작은 점 눈이 두리번거림</summary>
    Offline,
    /// <summary>과부하(CPU·메모리): 질끈 감은 &gt; &lt; 눈이 떨리고 식은땀이 흐름</summary>
    Strained,
    /// <summary>충전기 연결: 안도한 웃는 눈(◠ ◠) 옆에 번개가 톡 튀어나와 두근두근 (몇 초 동안)</summary>
    Charging,
}

/// <summary>
/// 눈만 있는 얼굴. 하나의 요소가 직접 그리며(OnRender), 애니메이션은 눈 크기·시선·까딱임 같은 숫자 속성만 바꾼다.
/// 투명 창은 프레임마다 전체를 다시 그리므로 연속 애니메이션은 낮은 프레임(20fps)으로 돌리고,
/// 화면에 보이지 않을 때(패널이 펼쳐졌거나 창이 숨겨졌을 때)는 모두 멈춘다.
/// </summary>
public sealed class FaceView : FrameworkElement
{
    private const int LoopFps = 20;
    private static readonly Random Rng = new();

    public static readonly DependencyProperty MoodProperty = DependencyProperty.Register(
        nameof(Mood), typeof(FaceMood), typeof(FaceView),
        new FrameworkPropertyMetadata(FaceMood.Idle, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((FaceView)d).RestartAnimations(entering: true)));

    // 애니메이션 대상 속성 (모두 다시 그리기 유발)
    private static readonly DependencyProperty OpennessProperty = Register(nameof(Openness), 1.0);
    private static readonly DependencyProperty GazeXProperty = Register(nameof(GazeX), 0.0);
    private static readonly DependencyProperty GazeYProperty = Register(nameof(GazeY), 0.0);
    private static readonly DependencyProperty BobProperty = Register(nameof(Bob), 0.0);
    private static readonly DependencyProperty NoteProgressProperty = Register(nameof(NoteProgress), 0.0);
    private static readonly DependencyProperty PopProperty = Register(nameof(Pop), 1.0);
    private static readonly DependencyProperty BreathProperty = Register(nameof(Breath), 1.0);
    /// <summary>둠스데이 완료 충격파 진행 (1 = 끝남/안 보임이 기본).</summary>
    private static readonly DependencyProperty WaveProperty = Register(nameof(Wave), 1.0);

    private static DependencyProperty Register(string name, double value) =>
        DependencyProperty.Register(name, typeof(double), typeof(FaceView),
            new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public FaceMood Mood
    {
        get => (FaceMood)GetValue(MoodProperty);
        set => SetValue(MoodProperty, value);
    }

    private double Openness => (double)GetValue(OpennessProperty);
    private double GazeX => (double)GetValue(GazeXProperty);
    private double GazeY => (double)GetValue(GazeYProperty);
    private double Bob => (double)GetValue(BobProperty);
    private double NoteProgress => (double)GetValue(NoteProgressProperty);
    private double Pop => (double)GetValue(PopProperty);
    private double Breath => (double)GetValue(BreathProperty);
    private double Wave => (double)GetValue(WaveProperty);

    /// <summary>
    /// 가면 얼굴(둠스데이 테마): 쇠가면 틈으로 보이는 가늘고 날카로운 눈이 천천히 숨 쉬듯 빛난다.
    /// 테마가 "Face.Mask" 리소스로 켠다.
    /// </summary>
    private bool IsMask => TryFindResource("Face.Mask") is true;

    /// <summary>테마가 바뀌었을 때 다시 그리고 애니메이션을 맞춘다.</summary>
    public void RefreshStyle()
    {
        RestartAnimations(entering: false);
        InvalidateVisual();
    }

    private static bool MaskMood(FaceMood mood) =>
        mood is FaceMood.Idle or FaceMood.Working or FaceMood.Waiting or FaceMood.LowBattery or FaceMood.Error or FaceMood.Offline;

    private readonly DispatcherTimer _blinkTimer;

    public FaceView()
    {
        Width = 72;
        Height = 32;
        IsHitTestVisible = false;
        _blinkTimer = new DispatcherTimer(DispatcherPriority.Background);
        _blinkTimer.Tick += (_, _) => OnBlinkTick();
        IsVisibleChanged += (_, _) => RestartAnimations(entering: false);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Width, Height);

    // ── 애니메이션 ───────────────────────────────────────
    private void RestartAnimations(bool entering)
    {
        StopAll();
        if (!IsVisible) return; // 보이지 않으면 아무것도 돌리지 않는다 (CPU 0)

        // 가면 얼굴: 눈빛이 4초 주기로 천천히 밝아졌다 어두워진다 (낮은 프레임)
        if (IsMask && MaskMood(Mood))
        {
            var breath = new DoubleAnimation(1.0, 0.55, TimeSpan.FromMilliseconds(2000))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Timeline.SetDesiredFrameRate(breath, 15);
            BeginAnimation(BreathProperty, breath);
        }

        switch (Mood)
        {
            case FaceMood.Idle:
                ScheduleBlink();
                break;

            case FaceMood.Working:
                // 읽는 듯이 좌우로 천천히 훑기 (가면 얼굴은 움직이지 않고 눈만 가늘게)
                if (!IsMask) Loop(GazeXProperty, -4, 4, 1400);
                ScheduleBlink();
                break;

            case FaceMood.Waiting:
                SetValue(GazeYProperty, -3.0);
                ScheduleBlink();
                break;

            case FaceMood.Music:
                // 박자에 맞춰 까딱 (약 120bpm) + 음표가 떠오르기
                Loop(BobProperty, 0, -3, 250);
                var note = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(1800)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(note, LoopFps);
                BeginAnimation(NoteProgressProperty, note);
                break;

            case FaceMood.Happy:
                if (entering)
                {
                    Once(BobProperty, -3, 0, 260); // 기뻐서 한 번 통통
                    // 체크 표시를 왼쪽 아래에서 오른쪽 위로 그어 나간다 (살짝 늦게 시작)
                    var draw = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420))
                    {
                        BeginTime = TimeSpan.FromMilliseconds(160),
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                    };
                    Timeline.SetDesiredFrameRate(draw, 30);
                    SetValue(PopProperty, 0.0);
                    BeginAnimation(PopProperty, draw);

                    if (IsMask)
                    {
                        // 둠스데이: 눈에 불이 들어오듯 확 밝아지고, 얼굴에서 에너지 충격파가 한 번 퍼진다
                        var ignite = new DoubleAnimation(0.2, 1.0, TimeSpan.FromMilliseconds(320))
                        {
                            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
                        };
                        Timeline.SetDesiredFrameRate(ignite, 30);
                        BeginAnimation(BreathProperty, ignite);
                        var wave = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(900))
                        {
                            BeginTime = TimeSpan.FromMilliseconds(120),
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                        };
                        Timeline.SetDesiredFrameRate(wave, 30);
                        SetValue(WaveProperty, 0.0);
                        BeginAnimation(WaveProperty, wave);
                    }
                }
                break;

            case FaceMood.Error:
                break;

            case FaceMood.LowBattery:
                ScheduleBlink();
                break;

            case FaceMood.Offline:
                // 어디 갔지? 하듯 천천히 좌우를 살핌
                Loop(GazeXProperty, -4, 4, 1800);
                break;

            case FaceMood.Charging:
                // 충전기를 꽂으면: 깜짝 놀란 듯 통 튀고, 번개가 튀어나와(살짝 넘쳤다 돌아옴) 두근두근 맥박
                if (entering) Once(BobProperty, -5, 0, 380);
                var pop = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(520))
                {
                    EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.9 },
                };
                Timeline.SetDesiredFrameRate(pop, 30);
                BeginAnimation(PopProperty, pop);
                var pulse = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(pulse, LoopFps);
                BeginAnimation(NoteProgressProperty, pulse);
                break;

            case FaceMood.Strained:
                // 힘겨워 부들부들 + 땀방울이 흘러내림
                Loop(GazeXProperty, -0.8, 0.8, 100);
                var sweat = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(1600)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(sweat, LoopFps);
                BeginAnimation(NoteProgressProperty, sweat);
                break;
        }
    }

    private void StopAll()
    {
        _blinkTimer.Stop();
        foreach (var dp in new[] { OpennessProperty, GazeXProperty, GazeYProperty, BobProperty, NoteProgressProperty, PopProperty, BreathProperty, WaveProperty })
        {
            BeginAnimation(dp, null);
            ClearValue(dp);
        }
    }

    private void Loop(DependencyProperty dp, double from, double to, int halfPeriodMs)
    {
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(halfPeriodMs))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(anim, LoopFps);
        BeginAnimation(dp, anim);
    }

    private void Once(DependencyProperty dp, double from, double to, int ms)
    {
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        Timeline.SetDesiredFrameRate(anim, 30);
        BeginAnimation(dp, anim);
    }

    private void ScheduleBlink()
    {
        _blinkTimer.Interval = TimeSpan.FromMilliseconds(Rng.Next(2500, 6000));
        _blinkTimer.Start();
    }

    private void OnBlinkTick()
    {
        _blinkTimer.Stop();
        if (!IsVisible || Mood is not (FaceMood.Idle or FaceMood.Working or FaceMood.Waiting or FaceMood.LowBattery)) return;

        // 눈 깜빡임
        var blink = new DoubleAnimation(1, 0.08, TimeSpan.FromMilliseconds(80))
        {
            AutoReverse = true,
            FillBehavior = FillBehavior.Stop,
        };
        Timeline.SetDesiredFrameRate(blink, 30);
        BeginAnimation(OpennessProperty, blink);

        // 평소에는 가끔 다른 곳을 힐끗 본다
        if (Mood == FaceMood.Idle && Rng.NextDouble() < 0.35)
        {
            var target = Rng.Next(-3, 4);
            var glance = new DoubleAnimation(target, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            };
            Timeline.SetDesiredFrameRate(glance, 30);
            BeginAnimation(GazeXProperty, glance);
        }

        ScheduleBlink();
    }

    // ── 그리기 ───────────────────────────────────────────
    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var eyeBrush = ResBrush("Brush.FaceEye", ResBrush("Brush.Text", Brushes.White));
        var cy = h / 2 + GazeY + Bob;
        var spacing = 15.0; // 얼굴 중심에서 각 눈까지
        var leftX = w / 2 - spacing + GazeX;
        var rightX = w / 2 + spacing + GazeX;

        if (IsMask)
        {
            DrawHoodedFace(dc, eyeBrush, w / 2, cy);
            return;
        }

        switch (Mood)
        {
            case FaceMood.Music:
                DrawHappyEyes(dc, eyeBrush, leftX, rightX, cy);
                DrawNote(dc, rightX + 14, cy);
                break;

            case FaceMood.Happy:
                // 눈을 왼쪽으로 조금 옮겨 체크 표시 자리를 만든다
                DrawHappyEyes(dc, eyeBrush, leftX - 6, rightX - 6, cy);
                DrawCheck(dc, rightX + 7, cy, Pop);
                break;

            case FaceMood.Error:
                var danger = ResBrush("Brush.Danger", Brushes.IndianRed);
                DrawCross(dc, danger, leftX, cy);
                DrawCross(dc, danger, rightX, cy);
                break;

            case FaceMood.Waiting:
                var warning = ResBrush("Brush.Warning", Brushes.Orange);
                DrawOpenEye(dc, warning, leftX, cy, 20);
                DrawOpenEye(dc, warning, rightX, cy, 20);
                break;

            case FaceMood.Working:
                DrawOpenEye(dc, eyeBrush, leftX, cy, 11);
                DrawOpenEye(dc, eyeBrush, rightX, cy, 11);
                break;

            case FaceMood.LowBattery:
                // 지쳐서 반쯤 감긴 눈: 아래쪽 절반만 보이고 위는 평평한 눈꺼풀
                var tired = ResBrush("Brush.Warning", Brushes.Orange);
                DrawTiredEye(dc, tired, leftX, cy + 3);
                DrawTiredEye(dc, tired, rightX, cy + 3);
                break;

            case FaceMood.Offline:
                var dim = ResBrush("Brush.SubText", Brushes.Gray);
                dc.DrawEllipse(dim, null, new Point(leftX, cy), 3.5 * Openness, 3.5 * Openness);
                dc.DrawEllipse(dim, null, new Point(rightX, cy), 3.5 * Openness, 3.5 * Openness);
                break;

            case FaceMood.Charging:
                DrawHappyEyes(dc, eyeBrush, leftX, rightX, cy);
                DrawBolt(dc, rightX + 12.5, cy - 1);
                break;

            case FaceMood.Strained:
                DrawSquint(dc, eyeBrush, leftX, cy, pointRight: true);
                DrawSquint(dc, eyeBrush, rightX, cy, pointRight: false);
                DrawSweat(dc, rightX + 13, cy);
                break;

            default:
                DrawOpenEye(dc, eyeBrush, leftX, cy, 17);
                DrawOpenEye(dc, eyeBrush, rightX, cy, 17);
                break;
        }
    }

    // ── 둠스데이: 후드 쓴 쇠가면 ─────────────────────────
    /// <summary>
    /// 가면 얼굴: 후드 속 어둠에서 빛나는 크고 날카로운 눈 틈만 보인다.
    /// 후드는 캡슐 둥근 가장자리 전체가 맡고(MainWindow의 HoodRim), 상태별 장식(음표·번개·✓·땀)은 눈 오른쪽에 붙는다.
    /// (특정 캐릭터의 가면을 본뜨지 않은 독자 디자인)
    /// </summary>
    private void DrawHoodedFace(DrawingContext dc, Brush eyeBrush, double cx, double cy)
    {
        var accent = ResBrush("Brush.Accent", Brushes.LimeGreen);

        // 작업 완료 충격파는 후드 뒤에서 퍼진다
        if (Mood == FaceMood.Happy && Wave < 0.999)
        {
            var p = Wave;
            dc.PushOpacity(Math.Max(0, 1 - p) * 0.85);
            dc.DrawEllipse(null, new Pen(accent, 2.4 * (1 - p) + 0.4), new Point(cx, cy), 16 + 34 * p, 11 + 10 * p);
            dc.Pop();
        }


        // 눈: 상태에 따라 틈의 두께·색
        var (brush, scale) = Mood switch
        {
            FaceMood.Error => (ResBrush("Brush.Danger", Brushes.IndianRed), 1.0),
            FaceMood.Waiting => (ResBrush("Brush.Warning", Brushes.Orange), 1.45),
            FaceMood.Working => (eyeBrush, 0.65),          // 집중해서 가늘게
            FaceMood.LowBattery => (ResBrush("Brush.Warning", Brushes.Orange), 0.5),
            FaceMood.Strained => (ResBrush("Brush.Warning", Brushes.Orange), 0.55),
            FaceMood.Offline => (ResBrush("Brush.SubText", Brushes.Gray), 0.45),
            FaceMood.Happy or FaceMood.Music or FaceMood.Charging => (eyeBrush, 0.8), // 만족스럽게 내려다보는
            _ => (eyeBrush, 1.0),
        };
        // 가면에 조각된 홈(이음선) — 눈보다 먼저 그린다
        DrawCarvedSeams(dc, cx, cy);

        // 쇠가면에 파낸 눈 틈: 어두운 홈 + 아래 가장자리에 빛 받는 모서리, 그 안에서 눈이 빛난다
        const double spacing = 12;
        DrawEyeSlot(dc, cx - spacing, cy, outer: -1);
        DrawEyeSlot(dc, cx + spacing, cy, outer: 1);
        dc.PushOpacity(Breath);
        // 눈 둘레 빛 번짐 (틈 밖으로 새어 나오는 빛) — 눈에만
        var glow = Mood is FaceMood.Error or FaceMood.Waiting or FaceMood.LowBattery or FaceMood.Strained or FaceMood.Offline ? brush : accent;
        foreach (var (o, sc, wd) in new[] { (0.16, 2.3, 1.35), (0.28, 1.6, 1.12) })
        {
            dc.PushOpacity(o);
            DrawSlit(dc, glow, cx - spacing + GazeX * 0.3, cy, outer: -1, scale * sc, width: wd);
            DrawSlit(dc, glow, cx + spacing + GazeX * 0.3, cy, outer: 1, scale * sc, width: wd);
            dc.Pop();
        }
        DrawSlit(dc, brush, cx - spacing + GazeX * 0.3, cy, outer: -1, scale * 0.95, width: 0.9);
        DrawSlit(dc, brush, cx + spacing + GazeX * 0.3, cy, outer: 1, scale * 0.95, width: 0.9);
        dc.Pop();

        // 오른쪽 장식
        switch (Mood)
        {
            case FaceMood.Happy: DrawBladeCheck(dc, accent, cx + 26, cy, Pop); break;
            case FaceMood.Music: DrawNote(dc, cx + 30, cy); break;
            case FaceMood.Charging: DrawBolt(dc, cx + 32, cy - 1); break;
            case FaceMood.Strained: DrawSweat(dc, cx + 29, cy); break;
        }
    }

    private static readonly Brush SlotBrush = FreezeBrush(new SolidColorBrush(Color.FromRgb(0x05, 0x07, 0x06)));
    private static readonly Brush SlotBevelBrush = FreezeBrush(new SolidColorBrush(Color.FromArgb(0xB0, 0xA9, 0xB6, 0xAE)));
    private static readonly Brush SlotShadeBrush = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x90, 0x10, 0x14, 0x12)));

    private static Brush FreezeBrush(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static readonly Pen GroovePen = FreezePen(new Pen(FreezeBrush(new SolidColorBrush(Color.FromRgb(0x04, 0x06, 0x05))), 1.3)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });
    private static readonly Pen GrooveLightPen = FreezePen(new Pen(FreezeBrush(new SolidColorBrush(Color.FromArgb(0xB0, 0x9A, 0xA8, 0xA0))), 0.9)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });

    private static Pen FreezePen(Pen pen)
    {
        pen.Freeze();
        return pen;
    }

    /// <summary>
    /// 쇠가면에 조각된 이음선: 이마·턱의 세로선, 가운데로 내려오는 날카로운 눈썹 홈, 각지게 꺾이는 뺨 선, 각진 코. (+ 면 음영)
    /// 홈마다 어두운 선 아래에 빛을 받는 얇은 선을 깔아 끌로 판 듯한 입체감을 낸다. (독자 디자인)
    /// </summary>
    private static void DrawCarvedSeams(DrawingContext dc, double cx, double cy)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            // 이마 세로선, 턱 세로선
            ctx.BeginFigure(new Point(cx, cy - 14.5), false, false);
            ctx.LineTo(new Point(cx, cy - 9), true, true);
            ctx.BeginFigure(new Point(cx, cy + 14), false, false); // 턱 세로선 (코 아래로 띄워서)
            ctx.LineTo(new Point(cx, cy + 17.5), true, true);
            foreach (var side in new[] { -1, 1 })
            {
                // 눈썹 홈: 가운데 쪽이 낮고 바깥으로 올라가는 날카로운 선
                ctx.BeginFigure(new Point(cx + 3 * side, cy - 6), false, false);
                ctx.LineTo(new Point(cx + 25 * side, cy - 13.5), true, true);
                // 뺨 선: 눈꼬리 아래에서 바깥으로 꺾였다가 턱으로 각지게 내려온다
                ctx.BeginFigure(new Point(cx + 21 * side, cy + 3), false, false);
                ctx.LineTo(new Point(cx + 25 * side, cy + 10), true, true);
                ctx.LineTo(new Point(cx + 19.5 * side, cy + 17.5), true, true);
            }
            // 코: 콧등 양쪽 직선이 아래에서 각지게 벌어졌다가 코끝 아래로 꺾여 들어온다
            foreach (var side in new[] { -1, 1 })
            {
                ctx.BeginFigure(new Point(cx + 1.6 * side, cy - 4), false, false);
                ctx.LineTo(new Point(cx + 2.4 * side, cy + 4), true, true);
                ctx.LineTo(new Point(cx + 5.2 * side, cy + 9), true, true);
                ctx.LineTo(new Point(cx + 1.8 * side, cy + 10.5), true, true);
            }
        }
        g.Freeze();

        DrawFacets(dc, cx, cy);

        dc.PushTransform(new TranslateTransform(0, 0.9));
        dc.DrawGeometry(null, GrooveLightPen, g);   // 홈 아래 모서리의 빛
        dc.Pop();
        dc.DrawGeometry(null, GroovePen, g);        // 홈
    }

    private static readonly Brush FacetLightBrush = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush NoseShadeBrush = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x40, 0x00, 0x00, 0x00)));

    /// <summary>뺨 옆면 그늘: 뺨 선 쪽이 가장 어둡고 바깥으로 갈수록 자연스럽게 사라진다 (경계선이 생기지 않게).</summary>
    private static Brush CheekShade(int side)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(side < 0 ? 1 : 0, 0.5),
            EndPoint = new Point(side < 0 ? 0 : 1, 0.5),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x60, 0, 0, 0), 0),
                new GradientStop(Color.FromArgb(0x30, 0, 0, 0), 0.5),
                new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 1),
            },
        };
        brush.Freeze();
        return brush;
    }

    private static readonly Brush LeftCheekShade = CheekShade(-1);
    private static readonly Brush RightCheekShade = CheekShade(1);

    /// <summary>
    /// 각진 면: 눈썹 홈 위 이마 판은 살짝 밝게, 뺨 선 바깥 옆면은 어둡게(바깥으로 옅어짐), 코 한쪽 면에 그늘.
    /// 모두 후드 안쪽(캡슐 위아래 가장자리 안) 범위에서만 그린다.
    /// </summary>
    private static void DrawFacets(DrawingContext dc, double cx, double cy)
    {
        const double top = -14.5, bottom = 17.5; // 후드 띠 안쪽 (위 8px·아래 4.5px + 캡슐 테두리)
        var brow = new StreamGeometry();
        using (var ctx = brow.Open())
        {
            ctx.BeginFigure(new Point(cx - 3, cy - 6), true, true);
            ctx.LineTo(new Point(cx - 25, cy - 13.5), true, true);
            ctx.LineTo(new Point(cx - 25, cy + top), true, true);
            ctx.LineTo(new Point(cx + 25, cy + top), true, true);
            ctx.LineTo(new Point(cx + 25, cy - 13.5), true, true);
            ctx.LineTo(new Point(cx + 3, cy - 6), true, true);
        }
        brow.Freeze();
        dc.DrawGeometry(FacetLightBrush, null, brow);

        foreach (var side in new[] { -1, 1 })
        {
            var cheek = new StreamGeometry();
            using (var ctx = cheek.Open())
            {
                ctx.BeginFigure(new Point(cx + 23 * side, cy - 2), true, true);
                ctx.LineTo(new Point(cx + 21 * side, cy + 3), true, true);
                ctx.LineTo(new Point(cx + 25 * side, cy + 10), true, true);
                ctx.LineTo(new Point(cx + 19 * side, cy + bottom), true, true);
                ctx.LineTo(new Point(cx + 44 * side, cy + bottom), true, true);
                ctx.LineTo(new Point(cx + 44 * side, cy - 2), true, true);
            }
            cheek.Freeze();
            dc.PushTransform(new TranslateTransform(0, 0));
            dc.DrawGeometry(side < 0 ? LeftCheekShade : RightCheekShade, null, cheek);
            dc.Pop();
        }

        var nose = new StreamGeometry();
        using (var ctx = nose.Open())
        {
            ctx.BeginFigure(new Point(cx - 1.6, cy - 4), true, true);
            ctx.LineTo(new Point(cx - 2.4, cy + 4), true, true);
            ctx.LineTo(new Point(cx - 5.2, cy + 9), true, true);
            ctx.LineTo(new Point(cx - 1.8, cy + 10.5), true, true);
            ctx.LineTo(new Point(cx, cy + 9.5), true, true);
            ctx.LineTo(new Point(cx, cy - 4), true, true);
        }
        nose.Freeze();
        dc.DrawGeometry(NoseShadeBrush, null, nose);
    }

    /// <summary>
    /// 가면에 파낸 눈 틈 하나 (깜빡임·표정과 상관없이 고정된 모양):
    /// 위쪽 가장자리엔 그늘, 아래쪽 가장자리엔 빛을 받는 얇은 모서리, 안은 깊은 어둠.
    /// </summary>
    private static void DrawEyeSlot(DrawingContext dc, double cx, double cy, int outer)
    {
        var slot = SlitGeometry(cx, cy, outer, h: 1.6, k: 1.12);
        dc.PushTransform(new TranslateTransform(0, 1.1));
        dc.DrawGeometry(SlotBevelBrush, null, slot);   // 아래 모서리의 빛 (아래로 살짝 밀어 가장자리만 보이게)
        dc.Pop();
        dc.PushTransform(new TranslateTransform(0, -0.9));
        dc.DrawGeometry(SlotShadeBrush, null, slot);   // 위 가장자리의 그늘
        dc.Pop();
        dc.DrawGeometry(SlotBrush, null, slot);        // 깊은 홈
    }

    /// <summary>칼날 모양 ✓: 꺾이는 곳은 두껍고 끝은 날카롭다. progress만큼 왼쪽부터 드러난다.</summary>
    private static void DrawBladeCheck(DrawingContext dc, Brush brush, double x, double cy, double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        if (progress <= 0.01) return;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(x - 1.2, cy - 1.6), true, true);   // 짧은 팔 위
            ctx.LineTo(new Point(x + 3.6, cy + 2.4), true, true);        // 꺾이는 곳 안쪽
            ctx.LineTo(new Point(x + 13, cy - 7.5), true, true);         // 긴 팔 뾰족한 끝
            ctx.LineTo(new Point(x + 3.8, cy + 6.2), true, true);        // 꺾이는 곳 바깥 (두꺼운 아래)
            ctx.LineTo(new Point(x - 2.6, cy + 0.4), true, true);        // 짧은 팔 아래
        }
        g.Freeze();
        dc.PushClip(new RectangleGeometry(new Rect(x - 4, cy - 10, 19 * progress, 20)));
        dc.DrawGeometry(brush, null, g);
        dc.Pop();
    }

    /// <summary>
    /// 쇠가면 틈 같은 눈 하나: 바깥쪽 끝이 위로 뾰족하게 올라가고 안쪽 끝은 둥글다.
    /// outer = -1이면 왼쪽 눈(바깥이 왼쪽), 1이면 오른쪽 눈.
    /// </summary>
    private void DrawSlit(DrawingContext dc, Brush brush, double cx, double cy, int outer, double scale, double width = 1.0) =>
        dc.DrawGeometry(brush, null, SlitGeometry(cx, cy, outer, Math.Max(0.15, Openness) * scale, width));

    /// <summary>날카로운 틈 모양 (바깥쪽 끝이 위로 뾰족, 안쪽 끝은 둥금). h = 세로 배율, k = 가로 배율.</summary>
    private static StreamGeometry SlitGeometry(double cx, double cy, int outer, double h, double k)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(cx + 9.5 * k * outer, cy - 3.8 * h), true, true);      // 바깥쪽 뾰족한 끝
            ctx.LineTo(new Point(cx - 6.5 * k * outer, cy - 1.8 * h), true, true);           // 윗선 → 안쪽 위
            ctx.QuadraticBezierTo(new Point(cx - 9.5 * k * outer, cy + 0.6 * h),              // 안쪽 둥근 끝
                new Point(cx - 6.5 * k * outer, cy + 2.8 * h), true, true);
            ctx.LineTo(new Point(cx + 6.5 * k * outer, cy + 0.9 * h), true, true);           // 아랫선 → 바깥쪽
        }
        g.Freeze();
        return g;
    }

    /// <summary>세로로 긴 둥근 눈. 깜빡일 때는 높이만 줄어든다.</summary>
    private void DrawOpenEye(DrawingContext dc, Brush brush, double cx, double cy, double fullHeight)
    {
        const double eyeWidth = 9;
        var height = Math.Max(2, fullHeight * Openness);
        var radius = Math.Min(eyeWidth, height) / 2;
        dc.DrawRoundedRectangle(brush, null, new Rect(cx - eyeWidth / 2, cy - height / 2, eyeWidth, height), radius, radius);
    }

    /// <summary>반쯤 감긴 눈 — 아래가 둥글고 위가 평평한 반원.</summary>
    private void DrawTiredEye(DrawingContext dc, Brush brush, double cx, double cy)
    {
        var h = Math.Max(1.5, 7 * Openness);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(cx - 5, cy - h / 2), true, true);
            ctx.LineTo(new Point(cx + 5, cy - h / 2), false, false);
            ctx.ArcTo(new Point(cx - 5, cy - h / 2), new Size(5, h), 0, false, SweepDirection.Clockwise, false, false);
        }
        g.Freeze();
        dc.DrawGeometry(brush, null, g);
    }

    /// <summary>웃는 눈 ◠ — 위로 볼록한 곡선.</summary>
    private static void DrawHappyEyes(DrawingContext dc, Brush brush, double leftX, double rightX, double cy)
    {
        var pen = RoundPen(brush, 3.4);
        foreach (var cx in new[] { leftX, rightX })
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(cx - 7, cy + 3), false, false);
                ctx.QuadraticBezierTo(new Point(cx, cy - 7), new Point(cx + 7, cy + 3), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);
        }
    }

    private static void DrawCross(DrawingContext dc, Brush brush, double cx, double cy)
    {
        var pen = RoundPen(brush, 3);
        const double r = 5.5;
        dc.DrawLine(pen, new Point(cx - r, cy - r), new Point(cx + r, cy + r));
        dc.DrawLine(pen, new Point(cx - r, cy + r), new Point(cx + r, cy - r));
    }

    /// <summary>질끈 감은 눈: 왼쪽은 &gt;, 오른쪽은 &lt;.</summary>
    private static void DrawSquint(DrawingContext dc, Brush brush, double cx, double cy, bool pointRight)
    {
        var dir = pointRight ? 1 : -1;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(cx - 5 * dir, cy - 6), false, false);
            ctx.LineTo(new Point(cx + 5 * dir, cy), true, true);
            ctx.LineTo(new Point(cx - 5 * dir, cy + 6), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, RoundPen(brush, 3.2), g);
    }

    /// <summary>오른쪽 눈 옆에서 흘러내리는 땀방울 (정보색).</summary>
    private void DrawSweat(DrawingContext dc, double x, double cy)
    {
        var p = NoteProgress;
        var opacity = p < 0.75 ? 1 : (1 - p) / 0.25;
        var y = cy - 8 + p * 10;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            // 위가 뾰족한 물방울
            ctx.BeginFigure(new Point(x, y - 4.5), true, true);
            ctx.QuadraticBezierTo(new Point(x + 3.2, y), new Point(x + 2.6, y + 1.6), true, true);
            ctx.ArcTo(new Point(x - 2.6, y + 1.6), new Size(2.8, 2.8), 0, true, SweepDirection.Clockwise, true, true);
            ctx.QuadraticBezierTo(new Point(x - 3.2, y), new Point(x, y - 4.5), true, true);
        }
        g.Freeze();
        dc.PushOpacity(opacity);
        dc.DrawGeometry(ResBrush("Brush.Info", Brushes.SkyBlue), null, g);
        dc.Pop();
    }

    /// <summary>초록 체크 ✓ — progress 0~1만큼 왼쪽 아래 → 꺾임 → 오른쪽 위로 그려진다.</summary>
    private void DrawCheck(DrawingContext dc, double x, double cy, double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        if (progress <= 0.01) return;
        var a = new Point(x, cy);
        var b = new Point(x + 4, cy + 4);
        var c = new Point(x + 11, cy - 5);
        var first = (b - a).Length;
        var total = first + (c - b).Length;
        var drawn = total * progress;

        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(a, false, false);
            if (drawn <= first)
            {
                ctx.LineTo(a + (b - a) * (drawn / first), true, true);
            }
            else
            {
                ctx.LineTo(b, true, true);
                ctx.LineTo(b + (c - b) * ((drawn - first) / (total - first)), true, true);
            }
        }
        g.Freeze();
        dc.DrawGeometry(null, RoundPen(ResBrush("Brush.Accent", Brushes.LimeGreen), 3.2), g);
    }

    /// <summary>오른쪽 눈 옆의 번개 (강조색): 튀어나온 뒤 맥박처럼 커졌다 작아지며 은은하게 빛난다.</summary>
    private void DrawBolt(DrawingContext dc, double x, double cy)
    {
        if (TryFindResource("Icon.Bolt") is not Geometry bolt) return;
        var beat = Math.Sin(NoteProgress * Math.PI * 2); // -1 ~ 1
        var pop = Math.Max(0, Pop);
        if (pop <= 0.01) return;
        var size = 13 * pop * (1 + 0.1 * beat);
        var scale = size / 24.0;
        var accent = ResBrush("Brush.Accent", Brushes.LimeGreen);

        dc.PushTransform(new TranslateTransform(x - size / 2, cy - size / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        // 뒤에 번지는 빛 (두꺼운 반투명 테두리)
        dc.PushOpacity(0.18 + 0.14 * (beat + 1) / 2);
        dc.DrawGeometry(null, RoundPen(accent, 7), bolt);
        dc.Pop();
        dc.DrawGeometry(accent, RoundPen(accent, 1.5), bolt);
        dc.Pop();
        dc.Pop();
    }

    /// <summary>오른쪽 눈 옆에서 떠오르며 사라지는 작은 음표 (강조색).</summary>
    private void DrawNote(DrawingContext dc, double x, double cy)
    {
        if (TryFindResource("Icon.Music") is not Geometry note) return;
        var p = NoteProgress;
        var opacity = Math.Sin(p * Math.PI); // 0 → 1 → 0
        if (opacity <= 0.02) return;

        const double size = 11;
        var scale = size / 24.0;
        var pen = RoundPen(ResBrush("Brush.Accent", Brushes.LimeGreen), 2.4 / scale * 0.5);
        dc.PushOpacity(opacity);
        dc.PushTransform(new TranslateTransform(x, cy - 2 - p * 9 - size / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(null, pen, note);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private static Pen RoundPen(Brush brush, double thickness) => new(brush, thickness)
    {
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round,
        LineJoin = PenLineJoin.Round,
    };

    private Brush ResBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
}
