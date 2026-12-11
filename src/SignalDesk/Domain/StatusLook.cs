using System.Collections.Generic;
using System.Windows.Media;

namespace SignalDesk.Domain
{
    /// <summary>
    /// 상태마다 이름 · 색을 한곳에 둔다. 색을 바꿀 때는 이 표만 고친다.
    /// 지도 마커 · 목록 점 · 범례 · 알림이 모두 여기서 색을 받는다.
    /// 전이는 지도 위 보라색 길과 헷갈리지 않게 흰 테두리를 두르고, 소등(거의 검정)은 밝은 테두리로 구분한다.
    /// 상태색은 다크 · 화이트 테마 공통이다(의미색이라 테마를 따라 바꾸지 않는다).
    /// </summary>
    public sealed class StatusLook
    {
        public string Label { get; private init; }
        public Brush Fill { get; private init; }
        public Brush Stroke { get; private init; }
        /// <summary>범례 숫자 상자 위 글자색(밝은 색 위는 검정, 어두운 색 위는 흰색).</summary>
        public Brush OnFill { get; private init; }

        private static Brush B(uint rgb)
        {
            var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            b.Freeze();
            return b;
        }

        private static readonly Brush Dark = B(0x0A0D1C), White = B(0xFFFFFF), Light = B(0xB6B9CE);

        private static readonly Dictionary<IntersectionStatus, StatusLook> Map = new()
        {
            [IntersectionStatus.Central] = new() { Label = "중앙제어", Fill = B(0x66CB5D), Stroke = Dark, OnFill = Dark },
            [IntersectionStatus.Local] = new() { Label = "로컬제어", Fill = B(0x2FB3C4), Stroke = Dark, OnFill = Dark },
            [IntersectionStatus.CommLost] = new() { Label = "서버통신불가", Fill = B(0xBC2323), Stroke = White, OnFill = White },
            [IntersectionStatus.Flash] = new() { Label = "점멸 중", Fill = B(0xAEAA33), Stroke = Dark, OnFill = Dark },
            [IntersectionStatus.Off] = new() { Label = "소등 중", Fill = B(0x0A0D1C), Stroke = Light, OnFill = White },
            [IntersectionStatus.Transit] = new() { Label = "전이 중", Fill = B(0x8E44D8), Stroke = White, OnFill = White },
            [IntersectionStatus.Reserved] = new() { Label = "예약명령", Fill = B(0xD39C44), Stroke = Dark, OnFill = Dark },
        };

        public static StatusLook Of(IntersectionStatus s) => Map[s];

        /// <summary>범례 · 필터의 차례.</summary>
        public static IReadOnlyList<IntersectionStatus> Order { get; } = new[]
        {
            IntersectionStatus.CommLost, IntersectionStatus.Off, IntersectionStatus.Flash, IntersectionStatus.Transit,
            IntersectionStatus.Reserved, IntersectionStatus.Central, IntersectionStatus.Local,
        };
    }
}
