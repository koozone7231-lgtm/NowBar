using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using NowBar.App.Helpers;
using NowBar.App.Models;
using NowBar.App.ViewModels;

namespace NowBar.App;

/// <summary>
/// 상단 중앙 캡슐 창. 확장/축소 애니메이션, 마우스 오버 지연 처리, 항상 위 유지만 담당한다
/// (데이터/상태는 ViewModel).
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _collapseTimer;
    private readonly DispatcherTimer _hoverWatchdog;
    private readonly DispatcherTimer _housekeeping;
    private IntPtr _hwnd;
    private bool _hiddenForFullscreen;
    private bool _userHidden;

    // 숨김 모드: 화면 위로 올라가 있는지, 내려온 뒤 다시 올라갈 때까지 마우스가 떠나 있던 횟수
    private readonly DispatcherTimer _retuckTimer;
    private bool _tucked;
    private int _awayTicks;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        _settings = vm.Settings;
        DataContext = vm;

        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_settings.CollapseDelayMs) };
        _collapseTimer.Tick += CollapseTimer_Tick;

        // MouseLeave를 놓치는 경우(빠른 이동, 다른 창 전환)를 대비한 보조 검사
        _hoverWatchdog = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        _hoverWatchdog.Tick += HoverWatchdog_Tick;

        // 항상 위 재지정 + 전체 화면 앱 감지
        _housekeeping = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _housekeeping.Tick += (_, _) => Housekeeping();

        // 숨김 모드에서 내려온 뒤, 패널이 접히고 마우스가 떠나 있으면 잠시 후 다시 올라간다
        _retuckTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _retuckTimer.Tick += RetuckTimer_Tick;

        // 설정 패널에서 사용하는 확인 창 (이 창을 소유자로 해 항상 NowBar 위에 표시)
        _vm.ConfirmUnsavedSettings = AskUnsavedSettings;
        _vm.SettingsPanel.ConfirmPlan = (plan, title) => Views.HooksApprovalWindow.Ask(this, plan, title);

        // 설정이 열린 채로 NowBar 바깥(다른 창·바탕 화면)을 누르면 설정을 닫고 접는다
        Deactivated += (_, _) => Dispatcher.BeginInvoke(CloseSettingsOnOutsideClick, DispatcherPriority.Background);
        Deactivated += (_, _) => Dispatcher.BeginInvoke(CloseAskOnOutsideClick, DispatcherPriority.Background);

        // 빠른 질문: 답이 흘러 들어오는 동안 캡슐 높이를 자주 맞추되, 너무 자주 다시 그리지 않게 묶는다
        _askLayoutTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
        _askLayoutTimer.Tick += (_, _) => { _askLayoutTimer.Stop(); UpdateAskLayout(animate: true); };
        _vm.Ask.PropertyChanged += OnAskChanged;
        _vm.Ask.LayoutChanged += (_, _) => { if (!_askLayoutTimer.IsEnabled) _askLayoutTimer.Start(); };

        _vm.PropertyChanged += OnViewModelChanged;
        _vm.AI.PropertyChanged += OnAIChanged;
        _settings.PropertyChanged += OnSettingsChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        Closed += (_, _) => Cleanup();
    }

    /// <summary>트레이 메뉴에서 사용자가 숨긴 상태.</summary>
    public bool UserHidden
    {
        get => _userHidden;
        set
        {
            _userHidden = value;
            UpdateVisibility();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        // Alt+Tab 목록에서 제외 (작업 표시줄에는 ShowInTaskbar=false로 이미 표시 안 됨)
        var ex = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex = (ex | NativeMethods.WS_EX_TOOLWINDOW) & ~(long)NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));

        Topmost = _settings.AlwaysOnTop;
        ApplyLayout(animate: false);
        ApplyHiddenMode(animate: false);
        _housekeeping.Start();
    }

    // ── 배치/크기 ────────────────────────────────────────
    private void ApplyLayout(bool animate)
    {
        var rect = WindowPositionHelper.ComputeWindowRect(_settings);
        Left = rect.Left;
        Top = rect.Top;
        Width = rect.Width;
        Height = rect.Height;

        Island.Margin = new Thickness(0, _settings.TopOffset, 0, 0);
        WorkingGlow.Margin = Island.Margin;
        IslandShadow.Margin = Island.Margin;
        TabRow.Height = new GridLength(_settings.CapsuleHeight - 2);
        TabsGrid.Width = _settings.ExpandedWidth - 2;
        UpdateDetailSize();

        AnimateIsland(_vm.IsExpanded, animate ? _settings.AnimationMs : 1);
        if (_tucked) AnimationHelper.Animate(TuckShift, TranslateTransform.YProperty, -TuckDistance, 1);
    }

    // ── 빠른 질문 ────────────────────────────────────────
    private readonly DispatcherTimer _askLayoutTimer;

    /// <summary>전역 단축키: 캡슐을 입력창으로 바꾸고 키보드 입력을 받는다.</summary>
    public void OpenAsk()
    {
        if (_userHidden) UserHidden = false;
        if (_vm.Ask.IsOpen)
        {
            ActivateForTyping();
            return;
        }
        _vm.Ask.Open();
    }

    private double AskWidth => Math.Max(_settings.ExpandedWidth, 480);

    private void OnAskChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AskViewModel.IsOpen):
                if (_vm.Ask.IsOpen) ShowAsk();
                else HideAsk();
                break;
            case nameof(AskViewModel.Answer):
            case nameof(AskViewModel.IsBusy):
                RenderAnswer();
                if (e.PropertyName == nameof(AskViewModel.IsBusy) && !_vm.Ask.IsBusy && _vm.Ask.IsOpen)
                {
                    // 답이 끝나면 질문을 선택해 두어, 바로 새 질문을 입력할 수 있게
                    AskBox.SelectAll();
                    FocusAskBox();
                }
                break;
        }
    }

    private void ShowAsk()
    {
        if (_tucked) Untuck(animate: true);
        _collapseTimer.Stop();
        if (_vm.IsExpanded) _vm.IsExpanded = false;
        _vm.IsPinned = false;

        CompactPill.Visibility = Visibility.Hidden;
        CompactPill.IsHitTestVisible = false;
        SetExpandedPartsVisible(false);
        AskHost.Visibility = Visibility.Visible;
        AskHost.Opacity = 0;
        AnimationHelper.Animate(AskHost, OpacityProperty, 1, _settings.AnimationMs);
        RenderAnswer();
        UpdateAskLayout(animate: true);
        ActivateForTyping();
    }

    /// <summary>단축키를 받은 프로그램은 앞으로 나올 수 있다 → 바로 입력할 수 있게 포커스를 가져온다.</summary>
    private void ActivateForTyping()
    {
        Activate();
        if (_hwnd != IntPtr.Zero && !NativeMethods.SetForegroundWindow(_hwnd))
        {
            // Windows가 앞으로 나오기를 막으면, 지금 앞에 있는 창의 입력 큐에 잠깐 붙어서 다시 시도한다
            var foreground = NativeMethods.GetForegroundWindow();
            var theirs = NativeMethods.GetWindowThreadProcessId(foreground, IntPtr.Zero);
            var mine = NativeMethods.GetCurrentThreadId();
            if (theirs != 0 && theirs != mine && NativeMethods.AttachThreadInput(mine, theirs, true))
            {
                NativeMethods.BringWindowToTop(_hwnd);
                NativeMethods.SetForegroundWindow(_hwnd);
                NativeMethods.AttachThreadInput(mine, theirs, false);
            }
            if (NativeMethods.GetForegroundWindow() != _hwnd)
                Logger.Info("빠른 질문 창을 앞으로 가져오지 못함 (입력창을 한 번 눌러 주세요)");
        }
        FocusAskBox();
    }

    private void HideAsk()
    {
        _askLayoutTimer.Stop();
        AskHost.Visibility = Visibility.Collapsed;
        AskAnswerText.Inlines.Clear();
        AnimateIsland(_vm.IsExpanded, _settings.AnimationMs);
        if (_settings.HiddenMode) StartRetuckWatch();
    }

    private void FocusAskBox()
    {
        Dispatcher.BeginInvoke(() =>
        {
            AskBox.Focus();
            Keyboard.Focus(AskBox);
        }, DispatcherPriority.Input);
    }

    /// <summary>입력창 한 줄(캡슐 높이) + 결과 영역 높이에 캡슐 크기를 맞춘다.</summary>
    private void UpdateAskLayout(bool animate)
    {
        if (!_vm.Ask.IsOpen) return;
        var width = AskWidth;
        AskInputRow.Height = _settings.CapsuleHeight - 2;
        AskContent.Width = width - 2;
        AskContent.Measure(new Size(width - 2, double.PositiveInfinity));
        var height = Math.Max(_settings.CapsuleHeight, AskContent.DesiredSize.Height + 2);
        var radius = _vm.Ask.ShowResult ? _settings.CornerRadius : Math.Min(_settings.CornerRadius, _settings.CapsuleHeight / 2);
        Island.CornerRadius = new CornerRadius(radius);
        var ms = animate ? _settings.AnimationMs : 1;
        AnimationHelper.Animate(Island, WidthProperty, width, ms);
        AnimationHelper.Animate(Island, HeightProperty, height, ms);
    }

    private void RenderAnswer()
    {
        var ask = _vm.Ask;
        AskAnswerText.Inlines.Clear();
        if (ask.HasAnswer)
        {
            AskAnswerText.Inlines.AddRange(MarkdownLite.ToInlines(ask.Answer));
            AskAnswerText.Foreground = (System.Windows.Media.Brush)FindResource("Brush.Text");
            if (ask.IsBusy) AskScroll.ScrollToEnd();
        }
        else if (ask.IsBusy)
        {
            AskAnswerText.Inlines.Add(new System.Windows.Documents.Run("Claude가 생각하고 있어요..."));
            AskAnswerText.Foreground = (System.Windows.Media.Brush)FindResource("Brush.SubText");
        }
    }

    private void AskBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            // 방금 받은 답을 Claude Code 작업창에서 이어 가기
            if (_vm.Ask.CanContinue) _vm.Ask.ContinueInClaudeCodeCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (_vm.Ask.SubmitCommand.CanExecute(null)) _vm.Ask.SubmitCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>질문 창이 열린 채 바깥을 누르면 닫는다 (답을 기다리는 중이면 그대로 둔다).</summary>
    private void CloseAskOnOutsideClick()
    {
        if (!_vm.Ask.IsOpen || _vm.Ask.IsBusy || IsActive) return;
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out var pid);
        if (pid == Environment.ProcessId) return;
        _vm.Ask.Close();
    }

    // ── 숨김 모드 ────────────────────────────────────────
    private TranslateTransform TuckShift => (TranslateTransform)((FrameworkElement)Content).Resources["TuckShift"];

    /// <summary>캡슐과 그림자가 화면 위로 완전히 사라지는 거리.</summary>
    private double TuckDistance => _settings.TopOffset + _settings.CapsuleHeight + 40;

    private void ApplyHiddenMode(bool animate)
    {
        if (!_settings.HiddenMode)
        {
            _retuckTimer.Stop();
            Untuck(animate);
            return;
        }
        if (!_vm.IsExpanded && !_vm.IsPinned && !_vm.IsSettingsOpen) Tuck(animate);
        else StartRetuckWatch();
    }

    private void Tuck(bool animate)
    {
        if (_tucked) return;
        _tucked = true;
        _retuckTimer.Stop();
        Island.IsHitTestVisible = false; // 맨 위로 마우스가 지나가도 펼쳐지지 않게
        var ms = animate ? Math.Max(_settings.AnimationMs, 220) : 1;
        AnimationHelper.Animate(TuckShift, TranslateTransform.YProperty, -TuckDistance, ms, completed: () =>
        {
            // 올라간 뒤에는 렌더링에서 빼서 얼굴 애니메이션도 멈춘다
            if (!_tucked) return;
            Island.Visibility = Visibility.Hidden;
            IslandShadow.Visibility = Visibility.Hidden;
        });
        TuckHandle.Visibility = Visibility.Visible;
        AnimationHelper.Animate(TuckHandle, OpacityProperty, 1, ms);
    }

    private void Untuck(bool animate)
    {
        if (!_tucked) return;
        _tucked = false;
        Island.Visibility = Visibility.Visible;
        IslandShadow.Visibility = Visibility.Visible;
        Island.IsHitTestVisible = true;
        var ms = animate ? Math.Max(_settings.AnimationMs, 220) : 1;
        AnimationHelper.Animate(TuckShift, TranslateTransform.YProperty, 0, ms);
        AnimationHelper.Animate(TuckHandle, OpacityProperty, 0, ms, completed: () =>
        {
            if (!_tucked) TuckHandle.Visibility = Visibility.Collapsed;
        });
        if (_settings.HiddenMode) StartRetuckWatch();
    }

    private void StartRetuckWatch()
    {
        _awayTicks = 0;
        _retuckTimer.Start();
    }

    private void RetuckTimer_Tick(object? sender, EventArgs e)
    {
        if (!_settings.HiddenMode || _tucked)
        {
            _retuckTimer.Stop();
            return;
        }
        if (_vm.IsExpanded || _vm.IsPinned || _vm.IsSettingsOpen || _vm.Ask.IsOpen || Mouse.Captured is not null
            || Island.ContextMenu?.IsOpen == true || IsCursorOverIsland())
        {
            _awayTicks = 0;
            return;
        }
        // 약 2초 동안 마우스가 떠나 있으면 다시 올라간다
        if (++_awayTicks >= 4) Tuck(animate: true);
    }

    private void TuckHandle_Click(object sender, MouseButtonEventArgs e)
    {
        Logger.Info("숨김 모드 손잡이로 내림");
        Untuck(animate: true);
        e.Handled = true;
    }

    /// <summary>축소 크기: 얼굴 모드는 얼굴에 맞춘 작은 캡슐, 항목 모드는 설정한 너비.</summary>
    private double CompactTargetWidth =>
        _settings.CompactDisplay == CompactDisplay.Face
            ? AppSettings.FaceCompactWidth + (_vm.ShowCountdown ? 58 : 0) // 카운트다운 자리
            : _settings.CompactWidth;

    // 확장 크기: 설정이 열려 있으면 설정 패널 크기(더 넓고 높게), 아니면 일반 확장 크기
    private double ExpandedTargetWidth =>
        _vm.IsSettingsOpen ? Math.Max(_settings.ExpandedWidth, AppSettings.SettingsPanelWidth) : _settings.ExpandedWidth;

    private double ExpandedTargetHeight =>
        _vm.IsSettingsOpen ? Math.Max(_settings.ExpandedHeight, AppSettings.SettingsPanelHeight) : _settings.ExpandedHeight;

    /// <summary>상세 영역은 목표 크기로 고정 배치하고 캡슐 크기 애니메이션으로 잘라 보여준다 (애니메이션 중 레이아웃 흔들림 방지).</summary>
    private void UpdateDetailSize()
    {
        DetailHost.Width = ExpandedTargetWidth - 2;
        DetailHost.Height = Math.Max(0, ExpandedTargetHeight - _settings.CapsuleHeight);
    }

    private void AnimateIsland(bool expand, int durationMs)
    {
        var width = expand ? ExpandedTargetWidth : CompactTargetWidth;
        var height = expand ? ExpandedTargetHeight : _settings.CapsuleHeight;
        var compactRadius = Math.Min(_settings.CornerRadius, _settings.CapsuleHeight / 2);

        // 애니메이션은 현재 값에서 시작하므로 최초 1회는 크기를 직접 지정 (NaN에서 시작 불가)
        if (double.IsNaN(Island.Width) || double.IsNaN(Island.Height))
        {
            Island.Width = width;
            Island.Height = height;
            Island.CornerRadius = new CornerRadius(expand ? _settings.CornerRadius : compactRadius);
            DetailHost.Opacity = expand ? 1 : 0;
            TabsGrid.Opacity = expand ? 1 : 0;
            CompactPill.Opacity = expand ? 0 : 1;
            CompactPill.Visibility = expand ? Visibility.Hidden : Visibility.Visible;
            SetHitTest(expand);
            SetExpandedPartsVisible(expand);
            return;
        }

        if (expand)
        {
            Island.CornerRadius = new CornerRadius(_settings.CornerRadius);
            SetExpandedPartsVisible(true);
        }
        else
        {
            CompactPill.Visibility = Visibility.Visible; // 얼굴이 다시 나타나며 표정 애니메이션 재개
        }

        AnimationHelper.Animate(Island, WidthProperty, width, durationMs);
        AnimationHelper.Animate(Island, HeightProperty, height, durationMs, completed: () =>
        {
            if (!_vm.IsExpanded) Island.CornerRadius = new CornerRadius(compactRadius);
        });
        var fadeOut = Math.Max(1, durationMs / 2);
        AnimationHelper.Animate(DetailHost, OpacityProperty, expand ? 1 : 0, expand ? durationMs : fadeOut, completed: () =>
        {
            // 축소가 끝나면 보이지 않는 패널을 렌더링에서 제외 (매초 바뀌는 시간 텍스트가 창을 다시 그리지 않도록)
            if (!_vm.IsExpanded) SetExpandedPartsVisible(false);
        });
        // 항목 하나 ↔ 세 탭 교차 전환
        AnimationHelper.Animate(TabsGrid, OpacityProperty, expand ? 1 : 0, expand ? durationMs : fadeOut);
        AnimationHelper.Animate(CompactPill, OpacityProperty, expand ? 0 : 1, expand ? fadeOut : durationMs, completed: () =>
        {
            // 펼쳐진 동안에는 축소 내용(얼굴)을 렌더링에서 빼서 표정 애니메이션을 멈춘다
            if (_vm.IsExpanded) CompactPill.Visibility = Visibility.Hidden;
        });
        SetHitTest(expand);
    }

    private void SetExpandedPartsVisible(bool visible)
    {
        var v = visible ? Visibility.Visible : Visibility.Hidden;
        DetailHost.Visibility = v;
        TabsGrid.Visibility = v;
    }

    private void SetHitTest(bool expanded)
    {
        DetailHost.IsHitTestVisible = expanded;
        TabsGrid.IsHitTestVisible = expanded;
        CompactPill.IsHitTestVisible = !expanded;
    }

    // ── Claude 작업 중 글로우 ────────────────────────────
    private bool _glowOn;

    private void OnAIChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AIActivityViewModel.IsWorking) or "") UpdateGlow();
    }

    private void UpdateGlow()
    {
        var on = _settings.ShowWorkingGlow && _vm.AI.IsWorking;
        if (on == _glowOn) return;
        _glowOn = on;

        if (on)
        {
            WorkingGlow.Visibility = Visibility.Visible;
            // 은은한 호흡 효과. 투명 창은 프레임마다 전체를 다시 그리므로 프레임 수를 낮춰 CPU 사용을 줄인다.
            var pulse = new DoubleAnimation(0.45, 1.0, TimeSpan.FromMilliseconds(1300))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Timeline.SetDesiredFrameRate(pulse, 20);
            WorkingGlow.BeginAnimation(OpacityProperty, pulse, HandoffBehavior.SnapshotAndReplace);
        }
        else
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(400));
            Timeline.SetDesiredFrameRate(fade, 30);
            fade.Completed += (_, _) =>
            {
                if (!_glowOn) WorkingGlow.Visibility = Visibility.Collapsed; // 애니메이션 완전 정지
            };
            WorkingGlow.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        }
    }

    // ── 마우스 오버 확장 / 지연 축소 ─────────────────────
    private void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop(); // 축소 대기 중 다시 들어오면 취소
        if (_vm.Ask.IsOpen) return; // 질문 중에는 패널을 펼치지 않는다
        if (_settings.AutoExpand) _vm.IsExpanded = true;
    }

    private void Island_MouseLeave(object sender, MouseEventArgs e) => ScheduleCollapse();

    private bool _closingSettingsOnDeactivate;

    private void CloseSettingsOnOutsideClick()
    {
        if (!_vm.IsSettingsOpen || _closingSettingsOnDeactivate || IsActive) return;
        // 저장 확인 창·연동 승인 창처럼 NowBar가 띄운 창으로 넘어간 경우는 바깥이 아니다
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out var pid);
        if (pid == Environment.ProcessId) return;

        _closingSettingsOnDeactivate = true;
        try
        {
            // 저장하지 않은 변경이 있으면 물어보고, 취소하면 설정을 그대로 둔다
            if (!_vm.TryCloseSettings()) return;
            _vm.CollapseAndUnpin();
        }
        finally
        {
            _closingSettingsOnDeactivate = false;
        }
    }

    /// <summary>"여기 있어요" 알림: 잠깐 펼쳤다가, 마우스가 올라와 있지 않으면 다시 접는다.</summary>
    public void Peek()
    {
        // 마우스가 밖에 있으면 감시 타이머가 바로 접으므로 잠깐 고정해 둔다
        if (_vm.IsPinned) return;
        _vm.IsPinned = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_vm.IsPinned) return; // 그 사이 사용자가 직접 고정 해제
            _vm.IsPinned = false;
            ScheduleCollapse();
        };
        timer.Start();
    }

    private void ScheduleCollapse()
    {
        if (!_vm.IsExpanded || _vm.IsPinned || _vm.IsSettingsOpen) return;
        _collapseTimer.Interval = TimeSpan.FromMilliseconds(_settings.CollapseDelayMs);
        _collapseTimer.Stop();
        _collapseTimer.Start();
    }

    private void CollapseTimer_Tick(object? sender, EventArgs e)
    {
        _collapseTimer.Stop();
        if (ShouldStayOpen())
        {
            // 슬라이더 드래그 등으로 마우스가 캡처된 상태면 다시 확인
            if (!_vm.IsPinned && Mouse.Captured is not null) _collapseTimer.Start();
            return;
        }
        _vm.IsExpanded = false;
    }

    private bool ShouldStayOpen() =>
        _vm.IsPinned
        || _vm.IsSettingsOpen                // 설정 편집 중에는 마우스가 나가도 닫지 않음
        || Mouse.Captured is not null        // 슬라이더 드래그, 열린 메뉴
        || Island.ContextMenu?.IsOpen == true
        || IsCursorOverIsland();

    private void HoverWatchdog_Tick(object? sender, EventArgs e)
    {
        if (!_vm.IsExpanded || _vm.IsPinned || _vm.IsSettingsOpen)
        {
            _hoverWatchdog.Stop();
            return;
        }
        if (!_collapseTimer.IsEnabled && !ShouldStayOpen())
            ScheduleCollapse();
    }

    private bool IsCursorOverIsland()
    {
        if (!IsVisible || !NativeMethods.GetCursorPos(out var p)) return false;
        try
        {
            // 확장 중에는 애니메이션 진행 중인 현재 크기가 아니라 최종 확장 크기로 판단한다.
            // (커서를 빠르게 아래로 내리면 패널이 다 커지기 전에 '밖'으로 판정되어 닫히는 문제 방지)
            var width = _vm.IsExpanded ? Math.Max(Island.ActualWidth, ExpandedTargetWidth) : Island.ActualWidth;
            var height = _vm.IsExpanded ? Math.Max(Island.ActualHeight, ExpandedTargetHeight) : Island.ActualHeight;
            var center = Island.ActualWidth / 2;
            var topLeft = Island.PointToScreen(new Point(center - width / 2, 0));
            var bottomRight = Island.PointToScreen(new Point(center + width / 2, height));
            return p.X >= topLeft.X && p.X <= bottomRight.X && p.Y >= topLeft.Y && p.Y <= bottomRight.Y;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _vm.Ask.IsOpen)
        {
            // 답을 기다리는 중이면 멈추고, 아니면 닫는다
            if (_vm.Ask.IsBusy) _vm.Ask.StopCommand.Execute(null);
            else _vm.Ask.Close();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            // 설정이 열려 있으면 설정만 닫고(저장 확인 포함), 아니면 고정 해제 + 축소
            if (_vm.IsSettingsOpen) _vm.TryCloseSettings();
            else _vm.CollapseAndUnpin();
            e.Handled = true;
        }
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && _vm.IsSettingsOpen)
        {
            if (_vm.SettingsPanel.SaveCommand.CanExecute(null)) _vm.SettingsPanel.SaveCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsExpanded):
                // 트레이·두 번째 실행 등으로 펼치면 숨김 모드에서도 내려온다
                if (_vm.IsExpanded && _tucked) Untuck(animate: true);
                if (_vm.IsExpanded && _vm.Ask.IsOpen) _vm.Ask.Close();
                AnimateIsland(_vm.IsExpanded, _settings.AnimationMs);
                if (_vm.IsExpanded)
                {
                    _hoverWatchdog.Start();
                    if (!IsCursorOverIsland()) ScheduleCollapse(); // 트레이/클릭으로 연 경우
                }
                else
                {
                    _collapseTimer.Stop();
                    _hoverWatchdog.Stop();
                }
                break;
            case nameof(MainViewModel.ShowCountdown):
                if (!_vm.IsExpanded && !_vm.Ask.IsOpen) AnimateIsland(false, _settings.AnimationMs);
                break;
            case nameof(MainViewModel.IsPinned):
                if (_vm.IsPinned && _tucked) Untuck(animate: true);
                if (_vm.IsPinned) _collapseTimer.Stop();
                else if (!IsCursorOverIsland()) ScheduleCollapse();
                break;
            case nameof(MainViewModel.IsSettingsOpen):
                // 설정 열기/닫기: 패널을 설정 크기 ↔ 일반 확장 크기로 부드럽게 변경
                UpdateDetailSize();
                if (_vm.IsExpanded) AnimateIsland(true, _settings.AnimationMs);
                if (_vm.IsSettingsOpen)
                {
                    _collapseTimer.Stop();
                    Activate(); // 입력칸에 바로 입력할 수 있도록 (사용자가 설정을 연 경우에만)
                }
                else if (!_vm.IsPinned && !IsCursorOverIsland())
                {
                    ScheduleCollapse();
                }
                break;
        }
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppSettings.CompactWidth):
            case nameof(AppSettings.CompactDisplay):
            case nameof(AppSettings.CapsuleHeight):
            case nameof(AppSettings.ExpandedWidth):
            case nameof(AppSettings.ExpandedHeight):
            case nameof(AppSettings.TopOffset):
            case nameof(AppSettings.HorizontalOffset):
            case nameof(AppSettings.CornerRadius):
                ApplyLayout(animate: true);
                break;
            case nameof(AppSettings.AlwaysOnTop):
                Topmost = _settings.AlwaysOnTop;
                if (!_settings.AlwaysOnTop && _hwnd != IntPtr.Zero)
                    NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
                break;
            case nameof(AppSettings.HideInFullscreen):
                Housekeeping();
                break;
            case nameof(AppSettings.HiddenMode):
                Logger.Info(_settings.HiddenMode ? "숨김 모드 켬" : "숨김 모드 끔");
                ApplyHiddenMode(animate: true);
                break;
            case nameof(AppSettings.ShowWorkingGlow):
                UpdateGlow();
                break;
            case nameof(AppSettings.Theme):
                Face.RefreshStyle(); // 가면 얼굴 켜기/끄기
                break;
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.InvokeAsync(() => ApplyLayout(animate: false));

    // ── 항상 위 / 전체 화면 ──────────────────────────────
    private void Housekeeping()
    {
        if (_hwnd == IntPtr.Zero) return;

        var fullscreen = _settings.HideInFullscreen && !_vm.IsPinned && !_vm.IsSettingsOpen && !_vm.Ask.IsOpen
            ? FullscreenDetector.Check(_hwnd)
            : default;
        if (fullscreen.IsFullscreen != _hiddenForFullscreen)
        {
            // 어떤 창 때문에 숨었는지 남겨 두면 "안 보인다"는 문의를 확인할 수 있다
            Logger.Info(fullscreen.IsFullscreen ? $"전체 화면 앱 감지로 숨김: {fullscreen.Reason}" : "전체 화면 앱 종료 → 다시 표시");
        }
        _hiddenForFullscreen = fullscreen.IsFullscreen;
        UpdateVisibility();

        // 다른 최상위 창(작업 표시줄 등)에 실제로 가려졌을 때만 최상위 재지정 (포커스는 가져오지 않음).
        // 매번 재지정하면 투명 창 전체가 다시 그려져 다른 '항상 위' 앱과 함께 있을 때 CPU를 계속 사용한다.
        if (_settings.AlwaysOnTop && IsVisible && IsCoveredByOtherWindow())
            NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
    }

    /// <summary>캡슐 중앙 지점의 맨 위 창이 NowBar가 아니면 가려진 것으로 본다.</summary>
    private bool IsCoveredByOtherWindow()
    {
        try
        {
            // 숨김 모드로 올라가 있으면 손잡이가 가려졌는지 본다
            FrameworkElement target = _tucked ? TuckHandle : Island;
            var center = target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
            var hit = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = (int)center.X, Y = (int)center.Y });
            return hit != IntPtr.Zero && NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT) != _hwnd;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void UpdateVisibility()
    {
        var shouldShow = !_userHidden && !_hiddenForFullscreen;
        if (shouldShow && !IsVisible) Show();
        else if (!shouldShow && IsVisible)
        {
            _vm.CollapseAndUnpin();
            Hide();
        }
    }

    private bool? AskUnsavedSettings()
    {
        var answer = MessageBox.Show(this,
            "저장하지 않은 설정 변경 사항이 있습니다.\n저장하시겠습니까?\n\n[아니요]를 누르면 설정을 열기 전 상태로 되돌립니다.",
            "NowBar 설정", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };
    }

    // ── 메뉴 ─────────────────────────────────────────────
    private void HideMenu_Click(object sender, RoutedEventArgs e) => UserHidden = true;

    private void ExitMenu_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ExitApp();

    private void Cleanup()
    {
        _collapseTimer.Stop();
        _hoverWatchdog.Stop();
        _housekeeping.Stop();
        _retuckTimer.Stop();
        _askLayoutTimer.Stop();
        _vm.Ask.PropertyChanged -= OnAskChanged;
        _vm.PropertyChanged -= OnViewModelChanged;
        _vm.AI.PropertyChanged -= OnAIChanged;
        _settings.PropertyChanged -= OnSettingsChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }
}
