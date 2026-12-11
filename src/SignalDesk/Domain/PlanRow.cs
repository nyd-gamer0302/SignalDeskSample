using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace SignalDesk.Domain
{
    /// <summary>
    /// 신호 계획 한 줄: 시작 시각 · 주기 · 옵셋 · A링/B링 현시 시간 4개씩.
    /// 표의 조건부 서식이 쓰도록 합계 · 주기 불일치 · 칸별 「고쳤음」 여부를 속성으로 낸다.
    /// </summary>
    public sealed class PlanRow : INotifyPropertyChanged
    {
        public int PlanNo { get; init; }
        public string Start { get; init; }

        private int _cycle, _offset;
        public int Cycle { get => _cycle; set { if (Set(ref _cycle, value)) Recalc(); } }
        public int Offset { get => _offset; set => Set(ref _offset, value); }

        private readonly int[] _a = new int[4], _b = new int[4];
        private int[] _origA = new int[4], _origB = new int[4];
        private int _origCycle, _origOffset;

        public int A1 { get => _a[0]; set => SetRing(_a, 0, value); }
        public int A2 { get => _a[1]; set => SetRing(_a, 1, value); }
        public int A3 { get => _a[2]; set => SetRing(_a, 2, value); }
        public int A4 { get => _a[3]; set => SetRing(_a, 3, value); }
        public int B1 { get => _b[0]; set => SetRing(_b, 0, value); }
        public int B2 { get => _b[1]; set => SetRing(_b, 1, value); }
        public int B3 { get => _b[2]; set => SetRing(_b, 2, value); }
        public int B4 { get => _b[3]; set => SetRing(_b, 3, value); }

        public int SumA => _a.Sum();
        public int SumB => _b.Sum();
        public string SumText => $"{SumA}/{SumB}";
        public bool Mismatch => SumA != Cycle || SumB != Cycle;
        public string Check => Mismatch ? "주기 불일치" : "정상";

        // 조건부 서식용 「처음 값과 다름」 표시
        public bool A1Changed => _a[0] != _origA[0];
        public bool A2Changed => _a[1] != _origA[1];
        public bool A3Changed => _a[2] != _origA[2];
        public bool A4Changed => _a[3] != _origA[3];
        public bool B1Changed => _b[0] != _origB[0];
        public bool B2Changed => _b[1] != _origB[1];
        public bool B3Changed => _b[2] != _origB[2];
        public bool B4Changed => _b[3] != _origB[3];
        public bool CycleChanged => _cycle != _origCycle;
        public bool OffsetChanged => _offset != _origOffset;

        public int ChangedCount =>
            Enumerable.Range(0, 4).Count(i => _a[i] != _origA[i]) + Enumerable.Range(0, 4).Count(i => _b[i] != _origB[i])
            + (CycleChanged ? 1 : 0) + (OffsetChanged ? 1 : 0);

        public static PlanRow Create(int no, string start, int cycle, int offset, int[] a, int[] b)
        {
            var r = new PlanRow { PlanNo = no, Start = start };
            r._cycle = cycle; r._offset = offset;
            a.CopyTo(r._a, 0); b.CopyTo(r._b, 0);
            r.MarkSaved();
            return r;
        }

        /// <summary>지금 값을 「저장된 값」으로 삼는다(고친 칸 표시가 사라진다).</summary>
        public void MarkSaved()
        {
            _origA = (int[])_a.Clone();
            _origB = (int[])_b.Clone();
            _origCycle = _cycle;
            _origOffset = _offset;
            RaiseAll();
        }

        public Snapshot Take() => new(_cycle, _offset, (int[])_a.Clone(), (int[])_b.Clone());

        public void Restore(Snapshot s)
        {
            _cycle = s.Cycle; _offset = s.Offset;
            s.A.CopyTo(_a, 0); s.B.CopyTo(_b, 0);
            RaiseAll();
        }

        public sealed record Snapshot(int Cycle, int Offset, int[] A, int[] B);

        private void SetRing(int[] ring, int i, int value, [CallerMemberName] string name = null)
        {
            if (ring[i] == value) return;
            ring[i] = value;
            OnChanged(name);
            OnChanged(name + "Changed");
            Recalc();
        }

        private void Recalc()
        {
            foreach (var n in new[] { nameof(SumA), nameof(SumB), nameof(SumText), nameof(Mismatch), nameof(Check), nameof(ChangedCount), nameof(CycleChanged), nameof(OffsetChanged) })
                OnChanged(n);
        }

        private void RaiseAll() => OnChanged(string.Empty);

        public event PropertyChangedEventHandler PropertyChanged;

        private bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnChanged(name);
            OnChanged(nameof(ChangedCount));
            OnChanged(name + "Changed");
            return true;
        }

        private void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
