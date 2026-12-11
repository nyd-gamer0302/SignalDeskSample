using SignalDesk.Domain;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace SignalDesk.Map
{
    /// <summary>
    /// 가상 도시의 도로망. 타일 그리기(<see cref="ProceduralTileSource"/>)와 이동류 화살표 배치(<see cref="MovementLayer"/>)가
    /// 같은 도로를 보게 하려고 한곳에서 만든다 — 둘이 따로 계산하면 화살표가 도로 밖에 놓인다.
    ///
    /// SeedData 가 교차로를 8×6 격자로 놓았으므로, 같은 행끼리 · 같은 열끼리 이웃을 잇고
    /// 도시 가장자리 교차로는 경계까지 도로를 늘린다.
    /// 교차로마다 동서남북 「진입 도로(leg)」의 실제 방향(단위 벡터)과 굵기 비율을 기억해 둔다.
    /// </summary>
    public sealed class RoadNetwork
    {
        public const double MajorWidth = 0.006, MinorWidth = 0.0045;

        /// <summary>진입 도로 하나: 교차로에서 그 방향 이웃(또는 경계) 쪽을 가리키는 단위 벡터, 굵기 비율(큰길 = 1).</summary>
        public readonly record struct Leg(Vector Toward, double WidthRatio);

        public IReadOnlyList<(Point A, Point B, double Width)> Segments { get; }
        private readonly Dictionary<int, Dictionary<Approach, Leg>> _legs = new();

        public RoadNetwork(IReadOnlyList<Intersection> its)
        {
            var segs = new List<(Point, Point, double)>();
            foreach (var row in its.GroupBy(i => (int)(i.Y * 6)))
            {
                double w = row.Key % 2 == 0 ? MajorWidth : MinorWidth;
                var line = row.OrderBy(i => i.X).ToList();
                Link(line, segs, w, i => new Point(0, i.Y), i => new Point(1, i.Y), Approach.West, Approach.East);
            }
            foreach (var col in its.GroupBy(i => (int)(i.X * 8)))
            {
                double w = col.Key % 3 == 0 ? MajorWidth : MinorWidth;
                var line = col.OrderBy(i => i.Y).ToList();
                Link(line, segs, w, i => new Point(i.X, 0), i => new Point(i.X, 1), Approach.North, Approach.South);
            }
            Segments = segs;
        }

        /// <summary>한 줄(행 또는 열)의 교차로를 차례로 잇고, 각 교차로의 앞 · 뒤 진입 도로를 기록한다.</summary>
        private void Link(List<Intersection> line, List<(Point, Point, double)> segs, double w,
                          Func<Intersection, Point> startEdge, Func<Intersection, Point> endEdge, Approach before, Approach after)
        {
            var pts = line.Select(i => new Point(i.X, i.Y)).ToList();
            pts.Insert(0, startEdge(line[0]));
            pts.Add(endEdge(line[^1]));
            for (int k = 0; k + 1 < pts.Count; k++) segs.Add((pts[k], pts[k + 1], w));

            for (int k = 0; k < line.Count; k++)
            {
                var here = pts[k + 1];
                Put(line[k].No, before, pts[k] - here, w);
                Put(line[k].No, after, pts[k + 2] - here, w);
            }
        }

        private void Put(int no, Approach a, Vector v, double w)
        {
            v.Normalize();
            if (!_legs.TryGetValue(no, out var d)) _legs[no] = d = new Dictionary<Approach, Leg>();
            d[a] = new Leg(v, w / MajorWidth);
        }

        public Leg? LegOf(int no, Approach a) => _legs.TryGetValue(no, out var d) && d.TryGetValue(a, out var l) ? l : null;

        /// <summary>타일에 그려지는 도로 반폭(px). 확대할수록 조금씩만 굵어진다 — 타일과 화살표가 같은 식을 쓴다.</summary>
        public static double HalfWidthPx(double zoom, double widthRatio) => (4 + 1.5 * Math.Max(0, zoom - 2)) * widthRatio;
    }
}
