using SignalDesk.Domain;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace SignalDesk.Alerts
{
    /// <summary>알림 카드 한 장에 들어갈 내용.</summary>
    public sealed class ToastModel
    {
        public IntersectionStatus Status { get; init; }
        public string Title { get; init; }
        public string Body { get; init; }
        public bool IsRecovery { get; init; }
        public int FirstNo { get; init; }
    }

    /// <summary>
    /// 확정된 알림을 카드로 바꾼다.
    ///   · 같은 순간 같은 종류가 여러 곳이면 한 장으로 묶는다(「점멸 3곳 발생」)
    ///   · 화면에 쌓이는 카드는 <see cref="MaxToasts"/> 장까지 — 넘치면 오래된 것부터 닫힌다.
    ///     묶지 않으면 한꺼번에 여러 곳이 바뀔 때 앞의 카드가 읽히기도 전에 밀려난다
    /// 모든 알림은 개별로 이력에 남긴다(묶음은 화면 표시용일 뿐).
    /// </summary>
    public sealed class AlertNotifier
    {
        public const int MaxToasts = 5;

        public ObservableCollection<StatusAlert> History { get; } = new();

        public List<ToastModel> Process(IReadOnlyList<StatusAlert> alerts)
        {
            foreach (var a in alerts) History.Insert(0, a);
            while (History.Count > 500) History.RemoveAt(History.Count - 1);

            var toasts = new List<ToastModel>();
            foreach (var g in alerts.GroupBy(a => (a.To, a.IsRecovery)))
            {
                var list = g.ToList();
                var first = list[0];
                string what = first.IsRecovery ? "정상 복귀" : StatusLook.Of(first.To).Label;
                toasts.Add(new ToastModel
                {
                    Status = first.IsRecovery ? IntersectionStatus.Central : first.To,
                    IsRecovery = first.IsRecovery,
                    FirstNo = first.No,
                    Title = first.IsRecovery
                        ? (list.Count == 1 ? "정상 복귀" : $"{list.Count}곳 정상 복귀")
                        : (list.Count == 1 ? $"{what} 발생" : $"{what} {list.Count}곳 발생"),
                    Body = list.Count == 1
                        ? $"{first.No} {first.Name} · {first.ConfirmSeconds}초 이상 지속"
                        : $"{first.No} {first.Name} 외 {list.Count - 1}곳 · {first.ConfirmSeconds}초 이상 지속",
                });
            }
            return toasts;
        }
    }
}
