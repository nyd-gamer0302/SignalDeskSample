using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SignalDesk.Domain
{
    /// <summary>교차로 운영 상태 7가지.</summary>
    public enum IntersectionStatus
    {
        Central,   // 중앙제어
        Local,     // 로컬제어
        CommLost,  // 서버 통신 불가
        Flash,     // 점멸
        Off,       // 소등
        Transit,   // 전이
        Reserved,  // 예약명령
    }

    /// <summary>
    /// 교차로 하나. 화면 목록·지도·상세 패널이 같은 객체를 바인딩한다.
    /// 값은 폴링 서비스가 UI 스레드에서만 바꾼다(Dispatcher 로 넘긴 뒤).
    /// </summary>
    public sealed class Intersection : INotifyPropertyChanged
    {
        public int No { get; init; }
        public string Name { get; init; }
        public string Area { get; init; }
        public int Group { get; init; }

        /// <summary>가상 도시의 위치(0~1 정규화 좌표). 지도 컨트롤이 화면 좌표로 바꾼다.</summary>
        public double X { get; init; }
        public double Y { get; init; }

        private IntersectionStatus _status;
        public IntersectionStatus Status { get => _status; set => Set(ref _status, value); }

        private int _cycle = 120;
        public int Cycle { get => _cycle; set => Set(ref _cycle, value); }

        private int _offset;
        public int Offset { get => _offset; set => Set(ref _offset, value); }

        private int _elapsed;
        /// <summary>주기 안에서 지난 초.</summary>
        public int Elapsed { get => _elapsed; set { if (Set(ref _elapsed, value)) OnChanged(nameof(Progress)); } }

        private int _phase = 1;
        public int Phase { get => _phase; set => Set(ref _phase, value); }

        private int _phaseRemain;
        public int PhaseRemain { get => _phaseRemain; set => Set(ref _phaseRemain, value); }

        private int _plan = 3;
        public int Plan { get => _plan; set => Set(ref _plan, value); }

        public double Progress => Cycle <= 0 ? 0 : (double)Elapsed / Cycle;

        public string Title => $"{No} {Name}";
        public string AreaText => $"{Area} · 그룹 {Group:0000}";

        public event PropertyChangedEventHandler PropertyChanged;

        private bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            OnChanged(name);
            return true;
        }

        private void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>서버가 1초마다 내보내는 교차로 상태 한 건(통신용 DTO).</summary>
    public sealed class StatusSnapshot
    {
        public int No { get; set; }
        public IntersectionStatus Status { get; set; }
        public int Cycle { get; set; }
        public int Offset { get; set; }
        public int Elapsed { get; set; }
        public int Phase { get; set; }
        public int PhaseRemain { get; set; }
        public int Plan { get; set; }
    }
}
