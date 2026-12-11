using SignalDesk.Alerts;
using SignalDesk.Windowing;
using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace SignalDesk.Views
{
    /// <summary>확정된 알림을 모두 보여 준다(토스트는 묶어서 보이지만 이력은 곳마다 한 줄).</summary>
    public partial class AlertHistoryWindow : WindowBase
    {
        private readonly ObservableCollection<StatusAlert> _history;

        public AlertHistoryWindow(ObservableCollection<StatusAlert> history)
        {
            InitializeComponent();
            _history = history;
            Grid.ItemsSource = history;
            history.CollectionChanged += OnChanged;
            Closed += (s, e) => history.CollectionChanged -= OnChanged;
            UpdateCount();
        }

        private void OnChanged(object sender, NotifyCollectionChangedEventArgs e) => UpdateCount();

        private void UpdateCount() => CountText.Text = _history.Count == 0 ? "아직 알림이 없습니다" : $"{_history.Count}건";
    }
}
