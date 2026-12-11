using SignalDesk.Domain;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace SignalDesk.Controls
{
    /// <summary>상태 점(+ 이름). 목록 · 상세 · 알림 이력이 같이 쓴다.</summary>
    public sealed class StatusPill : StackPanel
    {
        private readonly Ellipse _dot = new() { Width = 12, Height = 12, StrokeThickness = 1.2, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _text = new() { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };

        public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
            nameof(Status), typeof(IntersectionStatus), typeof(StatusPill),
            new PropertyMetadata(IntersectionStatus.Central, (d, e) => ((StatusPill)d).Apply()));
        public IntersectionStatus Status { get => (IntersectionStatus)GetValue(StatusProperty); set => SetValue(StatusProperty, value); }

        public static readonly DependencyProperty ShowLabelProperty = DependencyProperty.Register(
            nameof(ShowLabel), typeof(bool), typeof(StatusPill),
            new PropertyMetadata(true, (d, e) => ((StatusPill)d).Apply()));
        public bool ShowLabel { get => (bool)GetValue(ShowLabelProperty); set => SetValue(ShowLabelProperty, value); }

        public StatusPill()
        {
            Orientation = Orientation.Horizontal;
            VerticalAlignment = VerticalAlignment.Center;
            Children.Add(_dot);
            Children.Add(_text);
            _text.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
            Apply();
        }

        private void Apply()
        {
            var look = StatusLook.Of(Status);
            _dot.Fill = look.Fill;
            _dot.Stroke = look.Stroke;
            _text.Text = look.Label;
            _text.Visibility = ShowLabel ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
