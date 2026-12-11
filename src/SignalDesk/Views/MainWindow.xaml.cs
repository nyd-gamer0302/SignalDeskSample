using SignalDesk.Alerts;
using SignalDesk.Controls;
using SignalDesk.Domain;
using SignalDesk.Infrastructure;
using SignalDesk.Theming;
using SignalDesk.Windowing;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;

namespace SignalDesk.Views
{
    /// <summary>
    /// 메인 창. 왼쪽 교차로 목록 · 가운데 지도 · 아래 상태바.
    /// 목록 · 지도 · 감시 창이 같은 Intersection 객체를 본다.
    /// 상태는 백그라운드 폴러가 1초마다 읽고, 화면 반영만 UI 스레드로 넘긴다.
    /// </summary>
    public partial class MainWindow : WindowBase
    {
        private readonly IReadOnlyList<Intersection> _its = SeedData.Intersections;
        private readonly Dictionary<int, Intersection> _byNo;
        private readonly StatusPoller _statusPoller;
        private readonly ServerTimePoller _timePoller;
        private readonly CommandClient _commands = new(App.Store);
        private readonly StatusAlertDetector _detector = new();
        public AlertNotifier Notifier { get; } = new();

        private Intersection _selected;
        private bool _suppressListSelect;

        public MainWindow()
        {
            InitializeComponent();
            WindowChrome.GetWindowChrome(this).CaptionHeight = 32;
            _byNo = _its.ToDictionary(i => i.No);

            (ThemeManager.Current == AppThemeKind.Dark ? ThemeDark : ThemeLight).IsChecked = true;

            ItList.ItemsSource = _its;
            Map.SetIntersections(_its);
            Map.EnableMovement(App.Store);
            Map.MarkerClicked += it => Select(it, centerMap: false);
            UpdateCounts();
            Select(_its[19], centerMap: true);

            // 주기는 서비스 안이 아니라 여기서 넘긴다 — 무엇이 몇 초로 도는지 한곳에서 보인다
            _statusPoller = new StatusPoller(App.Store, _its.Select(i => i.No), TimeSpan.FromSeconds(1));
            _statusPoller.Updated += OnStatusesFromBackground;
            _timePoller = new ServerTimePoller(App.Store, TimeSpan.FromMilliseconds(900));
            _timePoller.Updated += t => Dispatcher.BeginInvoke(() =>
            {
                ClockText.Text = t?.ToString("yyyy-MM-dd HH:mm:ss") ?? "서버 응답 없음";
                ServerText.Text = t.HasValue ? "서버 정상" : "서버 응답 없음";
                ServerDot.SetResourceReference(Shape.FillProperty, t.HasValue ? "State.Ok" : "State.FaultText");
            });

            Loaded += (s, e) => { _statusPoller.Start(); _timePoller.Start(); };
            Closed += (s, e) => { _statusPoller.Dispose(); _timePoller.Dispose(); };

            // 막는 대화상자가 뜨기 전에 진행 중인 명령 세션을 정리하는 자리(샘플은 기록만 남긴다)
            WindowBase.BeforeBlockingDialog = () => Debug.WriteLine($"대화상자 표시 전 정리 · 세션 {CommandClient.CurrentSessionId ?? "없음"}");
        }

        #region 1초 갱신

        /// <summary>백그라운드 스레드에서 불린다. 화면을 건드리지 않고 UI 스레드로 넘기기만 한다.</summary>
        private void OnStatusesFromBackground(IReadOnlyList<StatusSnapshot> list) =>
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () => ApplyStatuses(list));

        private void ApplyStatuses(IReadOnlyList<StatusSnapshot> list)
        {
            foreach (var s in list)
            {
                if (!_byNo.TryGetValue(s.No, out var it)) continue;
                it.Status = s.Status;
                it.Cycle = s.Cycle;
                it.Offset = s.Offset;
                it.Elapsed = s.Elapsed;
                it.Phase = s.Phase;
                it.PhaseRemain = s.PhaseRemain;
                it.Plan = s.Plan;
            }
            UpdateCounts();

            var alerts = _detector.Feed(_its.Select(i => (i.No, i.Name, i.Status)), DateTime.Now);
            if (alerts.Count > 0)
                foreach (var t in Notifier.Process(alerts)) ShowToast(t);
        }

        #endregion

        #region 목록 · 범례

        private void UpdateCounts()
        {
            Legend.Children.Clear();
            foreach (var st in StatusLook.Order)
            {
                var look = StatusLook.Of(st);
                int n = _its.Count(i => i.Status == st);
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
                var box = new Border { MinWidth = 30, Height = 18, CornerRadius = new CornerRadius(3), Background = look.Fill, BorderBrush = look.Stroke, BorderThickness = new Thickness(st == IntersectionStatus.Off ? 1 : 0), Padding = new Thickness(4, 0, 4, 0) };
                box.Child = new TextBlock { Text = n.ToString(), FontSize = 12, FontWeight = FontWeights.Bold, Foreground = look.OnFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(box);
                var l = new TextBlock { Text = look.Label, FontSize = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                l.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
                row.Children.Add(l);
                Legend.Children.Add(row);
            }
        }

        private void OnSearchChanged(object sender, TextChangedEventArgs e)
        {
            string q = SearchBox.Text.Trim();
            var shown = q.Length == 0 ? _its : _its.Where(i => i.Name.Contains(q) || i.No.ToString().Contains(q)).ToList();
            _suppressListSelect = true;
            ItList.ItemsSource = shown;
            ItList.SelectedItem = _selected;
            _suppressListSelect = false;
            CountText.Text = q.Length == 0 ? $"교차로 {_its.Count}곳" : $"검색 결과 {shown.Count}곳";
        }

        private void OnListSelect(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressListSelect) return;
            if (ItList.SelectedItem is Intersection it) Select(it, centerMap: true);
        }

        private void Select(Intersection it, bool centerMap)
        {
            _selected = it;
            Map.SelectedNo = it.No;
            if (centerMap) Map.CenterOn(it);
            SelItText.Text = $"교차로 {it.No:0000}";
            SelGrpText.Text = $"그룹 {it.Group:0000}";
            CountText.Text = $"교차로 {_its.Count}곳";

            // 목록 선택을 맞출 때 다시 Select 가 불리지 않게 막는다
            _suppressListSelect = true;
            ItList.SelectedItem = it;
            ItList.ScrollIntoView(it);
            _suppressListSelect = false;

            if (_monitor != null && _monitor.IsLoaded) _monitor.ShowIntersection(it);
        }

        #endregion

        #region 창 열기

        private ItMonitorWindow _monitor;

        private void OnOpenMonitor(object sender, RoutedEventArgs e)
        {
            _monitor = WindowManager.OpenOrActivate(this, () => Track(new ItMonitorWindow(_commands), "교차로 운영 감시"));
            if (_selected != null) _monitor.ShowIntersection(_selected);
        }

        private void OnOpenPlan(object sender, RoutedEventArgs e)
        {
            var win = WindowManager.OpenOrActivate(this, () => Track(new PlanEditorWindow(_its), "신호 계획 편집"));
            if (_selected != null) win.SelectIntersection(_selected.No);
        }

        private void OnOpenAlerts(object sender, RoutedEventArgs e) =>
            WindowManager.OpenOrActivate(this, () => Track(new AlertHistoryWindow(Notifier.History), "상태 알림 이력"));

        /// <summary>상태바 「최근」 줄에 열린 창을 꼬리표로 단다(누르면 그 창을 앞으로).</summary>
        private T Track<T>(T win, string title) where T : Window
        {
            var chip = new Border { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(8, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand };
            chip.SetResourceReference(Border.BorderBrushProperty, "Action.Indicator");
            chip.SetResourceReference(Border.BackgroundProperty, "Bg.Subtle");
            var t = new TextBlock { Text = title, FontSize = 12 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
            chip.Child = t;
            chip.MouseLeftButtonUp += (s, e) => { if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal; win.Activate(); };
            OpenWindows.Children.Add(chip);
            win.Closed += (s, e) => OpenWindows.Children.Remove(chip);
            return win;
        }

        #endregion

        #region 알림 토스트

        /// <summary>토스트는 원래 프로젝트처럼 두 테마 모두 어두운 카드다.</summary>
        private void ShowToast(ToastModel m)
        {
            var look = StatusLook.Of(m.Status);
            var card = new Border
            {
                CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(4, 0, 0, 0), Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x25, 0x47)), BorderBrush = look.Fill,
                Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Opacity = 0.4 },
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = m.Title, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
            stack.Children.Add(new TextBlock { Text = m.Body, FontSize = 13, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xD5, 0xD6, 0xF4)) });
            stack.Children.Add(new TextBlock { Text = "눌러서 그 교차로 보기", FontSize = 12, Margin = new Thickness(0, 4, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xC8)) });
            card.Child = stack;

            card.MouseLeftButtonUp += (s, e) =>
            {
                if (_byNo.TryGetValue(m.FirstNo, out var it)) { Select(it, centerMap: true); Map.CenterOn(it, 4); }
                ToastHost.Children.Remove(card);
            };
            ToastHost.Children.Insert(0, card);
            while (ToastHost.Children.Count > AlertNotifier.MaxToasts)
                ToastHost.Children.RemoveAt(ToastHost.Children.Count - 1);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            timer.Tick += (s, e) => { timer.Stop(); ToastHost.Children.Remove(card); };
            timer.Start();
        }

        #endregion

        #region 메뉴 · 테마

        private void OnPrimaryTab(object sender, RoutedEventArgs e)
        {
            if (SubIt == null) return;
            SubIt.Visibility = TabIt.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SubLog.Visibility = TabLog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SubSet.Visibility = TabSet.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnThemeClick(object sender, RoutedEventArgs e)
        {
            var want = ThemeDark.IsChecked == true ? AppThemeKind.Dark : AppThemeKind.Light;
            if (want == ThemeManager.Current) return;
            ThemeManager.Save(want);
            if (Confirm("화면 테마는 시작할 때 정해집니다.\n지금 다시 시작해서 적용할까요?", "화면 테마", "다시 시작"))
            {
                Process.Start(Environment.ProcessPath!);
                Application.Current.Shutdown();
            }
        }

        #endregion
    }
}
