using SignalDesk.Domain;
using System;
using System.Collections.Generic;

namespace SignalDesk.Infrastructure
{
    /// <summary>
    /// 가상 도시의 교차로 목록. 실제 시스템이라면 REST 로 받아 오는 값이다.
    /// 지명은 모두 지어낸 것이다.
    /// </summary>
    public static class SeedData
    {
        private static readonly string[] Names =
        {
            "시청앞", "중앙로", "역전", "시장입구", "학교앞", "공원", "터미널", "법원",
            "병원앞", "신도시1", "신도시2", "강변", "다리북단", "다리남단", "산업단지", "물류센터",
            "체육관", "도서관", "우체국", "소방서", "경찰서", "문화회관", "구청", "세무서",
            "주민센터", "아파트입구", "상가", "대학교", "기숙사", "연구소", "정수장", "변전소",
            "버스차고", "고속도로입구", "고속도로출구", "환승센터", "주차장", "호수공원", "전망대", "캠핑장",
            "농협", "보건소", "초등학교", "중학교", "고등학교", "시민광장", "광장북측", "광장남측",
        };

        private static readonly string[] Areas = { "중앙동", "역전동", "강변동", "신도시동", "산단동", "호수동" };

        public static IReadOnlyList<Intersection> Intersections { get; } = Build();

        private static List<Intersection> Build()
        {
            var rnd = new Random(42);
            var list = new List<Intersection>();
            const int cols = 8, rows = 6;
            for (int i = 0; i < Names.Length; i++)
            {
                int c = i % cols, r = i / cols;
                list.Add(new Intersection
                {
                    No = i + 12,
                    Name = Names[i],
                    Area = Areas[(c / 3 + r / 2 * 3) % Areas.Length],
                    Group = 1 + c / 3 + (r / 3) * 3,
                    X = (c + 0.5 + (rnd.NextDouble() - 0.5) * 0.3) / cols,
                    Y = (r + 0.5 + (rnd.NextDouble() - 0.5) * 0.3) / rows,
                });
            }
            return list;
        }
    }
}
