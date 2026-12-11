using SignalDesk.Domain;
using System;
using System.Collections.Generic;

namespace SignalDesk.Alerts
{
    public sealed class StatusAlert
    {
        public DateTime Time { get; init; }
        public int No { get; init; }
        public string Name { get; init; }
        public IntersectionStatus From { get; init; }
        public IntersectionStatus To { get; init; }
        public int ConfirmSeconds { get; init; }
        public bool IsRecovery => To == IntersectionStatus.Central;
        public string ToLabel => StatusLook.Of(To).Label;
        public string FromLabel => StatusLook.Of(From).Label;
        public string Text => IsRecovery ? $"{FromLabel} → 정상 복귀" : $"{ToLabel} 발생";
    }

    /// <summary>
    /// 1초마다 들어오는 현재값에서 「바뀐 순간」만 뽑는다.
    ///   · 같은 값이 정해진 횟수만큼 연속으로 나와야 확정한다 — 한순간 튀는 값으로 알림을 내지 않는다
    ///     점멸·소등·통신 불가 3초, 전이는 10초(전이는 정상 운영 중에도 잠깐씩 생긴다)
    ///   · 프로그램을 켠 순간 이미 그 상태였던 곳은 알리지 않는다(첫 값은 기준으로만 삼는다)
    /// UI 를 모르는 순수 로직이라 단위 시험하기 쉽다.
    /// </summary>
    public sealed class StatusAlertDetector
    {
        public static int ConfirmTicks(IntersectionStatus to) => to switch
        {
            IntersectionStatus.Transit => 10,
            _ => 3,
        };

        private sealed class Track
        {
            public IntersectionStatus Confirmed;
            public IntersectionStatus Candidate;
            public int Ticks;
        }

        private readonly Dictionary<int, Track> _tracks = new();

        public List<StatusAlert> Feed(IEnumerable<(int no, string name, IntersectionStatus status)> current, DateTime now)
        {
            var alerts = new List<StatusAlert>();
            foreach (var (no, name, status) in current)
            {
                if (!_tracks.TryGetValue(no, out var t))
                {
                    _tracks[no] = new Track { Confirmed = status, Candidate = status };   // 첫 값 = 기준
                    continue;
                }
                if (status == t.Confirmed) { t.Candidate = status; t.Ticks = 0; continue; }

                if (status == t.Candidate) t.Ticks++;
                else { t.Candidate = status; t.Ticks = 1; }

                int need = ConfirmTicks(status);
                if (t.Ticks < need) continue;

                alerts.Add(new StatusAlert { Time = now, No = no, Name = name, From = t.Confirmed, To = status, ConfirmSeconds = need });
                t.Confirmed = status;
                t.Ticks = 0;
            }
            return alerts;
        }
    }
}
