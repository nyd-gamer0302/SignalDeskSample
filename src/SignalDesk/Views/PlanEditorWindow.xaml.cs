using DevExpress.Xpf.Grid;
using Microsoft.Win32;
using SignalDesk.Domain;
using SignalDesk.Windowing;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SignalDesk.Views
{
    /// <summary>
    /// 신호 계획 편집. DevExpress 표의 밴드 헤더 · 조건부 서식 · 엑셀 내보내기를 쓴다.
    /// 저장 · 경고는 창 안 대화상자(<see cref="WindowBase.Confirm"/>)로 묻는다.
    /// </summary>
    public partial class PlanEditorWindow : WindowBase
    {
        private readonly IReadOnlyList<Intersection> _its;
        private ObservableCollection<PlanRow> _rows = new();
        private readonly Stack<List<PlanRow.Snapshot>> _undo = new();
        private DateTime? _savedAt;

        public PlanEditorWindow(IReadOnlyList<Intersection> its)
        {
            InitializeComponent();
            _its = its;
            ItCombo.ItemsSource = its;
            ItCombo.SelectedIndex = 0;
        }

        public void SelectIntersection(int no)
        {
            var it = _its.FirstOrDefault(i => i.No == no);
            if (it != null && !ReferenceEquals(ItCombo.SelectedItem, it))
                ItCombo.SelectedItem = it;
        }

        private Intersection Current => ItCombo.SelectedItem as Intersection;
        private string Day => (DayCombo.SelectedItem as ComboBoxItem)?.Content as string ?? "평일";

        private void OnPick(object sender, SelectionChangedEventArgs e)
        {
            if (!IsInitialized || Current == null || DayCombo == null) return;
            if (_rows.Any(r => r.ChangedCount > 0) && !Confirm("저장하지 않은 변경이 있습니다.\n버리고 다른 계획을 열까요?", "변경 버리기", "버리기"))
                return;
            Load();
        }

        /// <summary>샘플용 계획 — 교차로 · 요일마다 값이 조금씩 다르게 만든다. 5번 계획은 일부러 합계를 어긋나게 둔다.</summary>
        private void Load()
        {
            var it = Current;
            int seed = it.No * 3 + Day.Length;
            int[] Split(int cycle, int bias) { int q = cycle / 4; return new[] { q + bias, q - bias, q + 2, cycle - (3 * q + 2) }; }   // 합 = 주기
            var plans = new (string start, int cycle, int off)[] { ("00:00", 80, 0), ("07:00", 140, 34), ("10:00", 120, 34), ("17:00", 150, 40), ("21:00", 100, 10), ("23:00", 80, 0) };
            _rows = new ObservableCollection<PlanRow>(plans.Select((p, i) =>
            {
                var a = Split(p.cycle, (seed + i) % 5);
                var b = (int[])a.Clone();
                if (i == 4) b[3] -= 2;   // 주기 불일치 예시
                return PlanRow.Create(i + 1, p.start, p.cycle, (p.off + seed) % p.cycle, a, b);
            }));
            foreach (var r in _rows) r.PropertyChanged += (s, e) => UpdateFooter();
            Grid.ItemsSource = _rows;
            _undo.Clear();
            _savedAt = null;
            SubTitle.Text = $"{it.Title} · {Day}";
            UpdateFooter();
        }

        // 편집이 시작되기 직전의 값을 되돌리기용으로 남긴다
        private void OnShowingEditor(object sender, ShowingEditorEventArgs e) =>
            _undo.Push(_rows.Select(r => r.Take()).ToList());

        private void OnCellValueChanged(object sender, CellValueChangedEventArgs e) => UpdateFooter();

        private void OnUndo(object sender, RoutedEventArgs e)
        {
            // 편집기만 열었다 닫은 경우도 쌓이므로, 실제로 값이 다른 시점까지 거슬러 올라간다
            while (_undo.Count > 0)
            {
                var snap = _undo.Pop();
                if (snap.Zip(_rows, (s, r) => SameValues(s, r.Take())).All(x => x)) continue;
                for (int i = 0; i < _rows.Count; i++) _rows[i].Restore(snap[i]);
                break;
            }
            Grid.RefreshData();
            UpdateFooter();
        }

        private static bool SameValues(PlanRow.Snapshot a, PlanRow.Snapshot b) =>
            a.Cycle == b.Cycle && a.Offset == b.Offset && a.A.SequenceEqual(b.A) && a.B.SequenceEqual(b.B);

        private void OnSave(object sender, RoutedEventArgs e)
        {
            View.PostEditor();
            int changed = _rows.Sum(r => r.ChangedCount);
            if (changed == 0) { ShowWarning("바뀐 값이 없습니다.", "저장"); return; }

            var bad = _rows.Where(r => r.Mismatch).Select(r => r.PlanNo).ToList();
            if (bad.Count > 0)
            {
                ShowWarning($"계획 {string.Join(", ", bad)} 의 현시 합계가 주기와 다릅니다.\n고친 뒤 저장해 주세요.", "저장할 수 없음");
                return;
            }

            // ↓ 이 줄에서 사용자가 누를 때까지 기다린다(창 안 대화상자, Dispatcher.PushFrame)
            if (!Confirm($"바뀐 값 {changed}칸을 저장합니다.\n저장하면 신호제어기로 내려 보낼 수 있습니다.", "바뀐 값을 저장할까요?", "저장"))
                return;

            foreach (var r in _rows) r.MarkSaved();
            _undo.Clear();
            _savedAt = DateTime.Now;
            Grid.RefreshData();
            UpdateFooter();
            ShowComplete("저장했습니다.");
        }

        private void OnExport(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Excel 통합 문서 (*.xlsx)|*.xlsx",
                FileName = $"신호계획_{Current?.No}_{Day}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx",
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                View.ExportToXlsx(dlg.FileName);   // 밴드 헤더 · 조건부 서식이 그대로 엑셀에 들어간다
                ShowComplete($"엑셀로 내보냈습니다.\n{dlg.FileName}");
            }
            catch (Exception ex)
            {
                ShowError($"내보내지 못했습니다.\n{ex.Message}");
            }
        }

        private void UpdateFooter()
        {
            int changed = _rows.Sum(r => r.ChangedCount);
            ChangedText.Text = changed == 0 ? "바뀐 칸 없음" : $"● 바뀐 칸 {changed}개";
            SavedText.Text = _savedAt is DateTime t ? $"마지막 저장 {t:HH:mm:ss}" : "아직 저장하지 않음";
            UndoButton.IsEnabled = _undo.Count > 0;
        }
    }
}
