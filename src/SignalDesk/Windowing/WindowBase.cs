using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using System.Windows.Threading;

namespace SignalDesk.Windowing
{
    public enum DialogKind { Confirm, Warning, Error, Complete }

    /// <summary>
    /// 모든 업무 창의 기반 클래스.
    ///   · 운영체제 제목 표시줄 대신 앱 디자인의 제목 줄을 쓴다(WindowChrome)
    ///   · 확인 · 경고 대화상자를 별도 창이 아니라 이 창 콘텐츠 위에 카드로 얹는다
    /// </summary>
    public class WindowBase : Window
    {
        /// <summary>
        /// 막는 대화상자가 뜨기 직전에 불린다. 대화상자는 사용자가 누를 때까지 호출한 메서드를 붙잡아 두므로,
        /// 그 전에 정리해야 할 작업(예: 서버 쪽에 걸어 둔 잠금 풀기)을 여기에 건다.
        /// 기반 클래스가 통신 모듈을 직접 알지 않게 훅으로 뺐다.
        /// </summary>
        public static Action BeforeBlockingDialog;

        private Grid _root;
        private Border _scrim;
        private DispatcherFrame _frame;
        private bool _result;
        private bool _wrapping;

        public WindowBase()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            SetResourceReference(BackgroundProperty, "Bg.Window");
            SetResourceReference(ForegroundProperty, "Text.Primary");
            FontFamily = new FontFamily("Noto Sans KR, Malgun Gothic");
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 48,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false,
            });
        }

        /// <summary>창 콘텐츠를 「콘텐츠 + 대화상자 층」 그리드로 감싼다.</summary>
        protected override void OnContentChanged(object oldContent, object newContent)
        {
            base.OnContentChanged(oldContent, newContent);
            if (_wrapping || newContent is null || ReferenceEquals(newContent, _root)) return;

            _wrapping = true;
            _root = new Grid();
            Content = _root;
            _root.Children.Add((UIElement)newContent);
            _scrim = new Border { Visibility = Visibility.Collapsed };
            _scrim.SetResourceReference(Border.BackgroundProperty, "Bg.Scrim");
            Panel.SetZIndex(_scrim, 1000);
            _root.Children.Add(_scrim);
            _wrapping = false;
        }

        public bool Confirm(string message, string title = "확인", string okText = "확인") =>
            ShowOverlay(DialogKind.Confirm, title, message, okText, "취소");

        public void ShowWarning(string message, string title = "알림") => ShowOverlay(DialogKind.Warning, title, message, "확인", null);
        public void ShowError(string message, string title = "오류") => ShowOverlay(DialogKind.Error, title, message, "확인", null);
        public void ShowComplete(string message, string title = "완료") => ShowOverlay(DialogKind.Complete, title, message, "확인", null);

        /// <summary>
        /// 카드를 띄우고 사용자가 누를 때까지 「동기로」 기다린다.
        /// Dispatcher.PushFrame 은 UI 메시지 처리를 계속 돌리면서 이 줄에서 멈춰 있게 해 준다.
        /// 그래서 MessageBox.Show 를 쓰던 자리에 그대로 바꿔 끼울 수 있다(호출하는 코드의 흐름이 바뀌지 않는다).
        /// </summary>
        private bool ShowOverlay(DialogKind kind, string title, string message, string okText, string cancelText)
        {
            if (_scrim == null) return MessageBox.Show(message, title, cancelText == null ? MessageBoxButton.OK : MessageBoxButton.OKCancel) == MessageBoxResult.OK;

            // 겹쳐 뜨면 앞의 것을 「취소」로 닫고 새 것을 띄운다
            if (_frame != null) Close(false);

            try { BeforeBlockingDialog?.Invoke(); } catch { /* 훅 실패가 대화상자를 막으면 안 된다 */ }

            _scrim.Child = BuildCard(kind, title, message, okText, cancelText);
            _scrim.Visibility = Visibility.Visible;
            _result = false;
            _frame = new DispatcherFrame();
            Dispatcher.PushFrame(_frame);   // ← 여기서 응답을 기다린다(UI 는 계속 돈다)
            return _result;
        }

        private void Close(bool result)
        {
            _result = result;
            _scrim.Visibility = Visibility.Collapsed;
            _scrim.Child = null;
            if (_frame != null) { _frame.Continue = false; _frame = null; }
        }

        private FrameworkElement BuildCard(DialogKind kind, string title, string message, string okText, string cancelText)
        {
            var (glyph, foreKey, backKey) = kind switch
            {
                DialogKind.Confirm => ("?", "Action.Primary", "Action.PrimarySubtle"),
                DialogKind.Warning => ("!", "State.WarnText", "State.WarnBg"),
                DialogKind.Error => ("✕", "State.FaultText", "State.FaultBg"),
                _ => ("✓", "State.Ok", "Bg.Subtle"),
            };

            var card = new Border
            {
                Width = 440, CornerRadius = new CornerRadius(12), Padding = new Thickness(24),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Opacity = 0.25, Color = Colors.Black },
            };
            card.SetResourceReference(Border.BackgroundProperty, "Bg.Surface");

            var stack = new StackPanel();
            var icon = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), HorizontalAlignment = HorizontalAlignment.Left };
            icon.SetResourceReference(Border.BackgroundProperty, backKey);
            var glyphText = new TextBlock { Text = glyph, FontSize = 20, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            glyphText.SetResourceReference(TextBlock.ForegroundProperty, foreKey);
            icon.Child = glyphText;
            stack.Children.Add(icon);

            var t = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 6), TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
            stack.Children.Add(t);
            var m = new TextBlock { Text = message, FontSize = 14, LineHeight = 22, TextWrapping = TextWrapping.Wrap };
            m.SetResourceReference(TextBlock.ForegroundProperty, "Text.Secondary");
            stack.Children.Add(m);

            var buttons = new Grid { Margin = new Thickness(0, 22, 0, 0) };
            var ok = new Button { Content = okText, Height = 48, IsDefault = true };
            ok.SetResourceReference(StyleProperty, "Btn.Big");
            ok.Click += (s, e) => Close(true);
            if (cancelText != null)
            {
                buttons.ColumnDefinitions.Add(new ColumnDefinition());
                buttons.ColumnDefinitions.Add(new ColumnDefinition());
                var cancel = new Button { Content = cancelText, Height = 48, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
                cancel.SetResourceReference(StyleProperty, "Btn.Outline");
                cancel.Click += (s, e) => Close(false);
                buttons.Children.Add(cancel);
                Grid.SetColumn(ok, 1);
            }
            buttons.Children.Add(ok);
            stack.Children.Add(buttons);
            card.Child = stack;

            card.Loaded += (s, e) => ok.Focus();
            card.KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(false); };
            return card;
        }

        // 제목 줄 단추
        protected void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        protected void OnMaximizeClick(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        protected void OnCloseClick(object sender, RoutedEventArgs e) => Close();
    }
}
