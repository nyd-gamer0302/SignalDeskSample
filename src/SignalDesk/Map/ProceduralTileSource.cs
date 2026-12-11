using SignalDesk.Domain;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SignalDesk.Map
{
    public enum MapLayer { Normal, Satellite }

    /// <summary>
    /// 타일 한 장(256×256)을 만들어 주는 곳. 실제 서비스라면 HTTP 로 지도 타일을 받아 오는 자리다.
    /// 샘플은 인터넷 없이 돌도록 가상 도시를 픽셀로 직접 그리고, 네트워크처럼 30~150ms 를 일부러 늦춘다.
    ///   · 백그라운드 스레드에서 픽셀 배열을 채워 BitmapSource 로 만들고 Freeze 한다(UI 스레드로 넘길 수 있게)
    ///   · 도로는 교차로를 잇는 선분이라 마커가 늘 도로 위에 놓인다
    /// </summary>
    public sealed class ProceduralTileSource
    {
        public const int TileSize = 256;

        private readonly (Point a, Point b, double w)[] _roads;
        private readonly Color _land, _block, _road, _water, _park;
        private readonly Random _latency = new();

        public ProceduralTileSource(IReadOnlyList<Intersection> its, Color land, Color block, Color road, Color water, Color park)
        {
            _land = land; _block = block; _road = road; _water = water; _park = park;
            var segs = new List<(Point, Point, double)>();
            // 같은 행끼리, 같은 열끼리 잇는다(SeedData 가 8×6 격자로 놓았다)
            foreach (var row in its.GroupBy(i => (int)(i.Y * 6)))
            {
                var pts = row.OrderBy(i => i.X).Select(i => new Point(i.X, i.Y)).ToList();
                pts.Insert(0, new Point(0, pts[0].Y));
                pts.Add(new Point(1, pts[^1].Y));
                for (int k = 0; k + 1 < pts.Count; k++) segs.Add((pts[k], pts[k + 1], row.Key % 2 == 0 ? 0.006 : 0.0045));
            }
            foreach (var col in its.GroupBy(i => (int)(i.X * 8)))
            {
                var pts = col.OrderBy(i => i.Y).Select(i => new Point(i.X, i.Y)).ToList();
                pts.Insert(0, new Point(pts[0].X, 0));
                pts.Add(new Point(pts[^1].X, 1));
                for (int k = 0; k + 1 < pts.Count; k++) segs.Add((pts[k], pts[k + 1], col.Key % 3 == 0 ? 0.006 : 0.0045));
            }
            _roads = segs.ToArray();
        }

        public async Task<BitmapSource> GetTileAsync(MapLayer layer, int zoom, int tx, int ty, CancellationToken ct)
        {
            int delay;
            lock (_latency) delay = _latency.Next(30, 150);
            await Task.Delay(delay, ct).ConfigureAwait(false);
            return await Task.Run(() => Render(layer, zoom, tx, ty), ct).ConfigureAwait(false);
        }

        private BitmapSource Render(MapLayer layer, int zoom, int tx, int ty)
        {
            double world = TileSize * Math.Pow(2, zoom);
            var px = new byte[TileSize * TileSize * 4];
            double pxWorld = 1.0 / world;   // 화면 1px 이 정규화 좌표에서 얼마인지
            // 도로 반폭(px): 확대할수록 조금씩만 굵어진다(실제 지도처럼 줌에 비례해 커지면 화면을 덮는다)
            double halfPx = 4 + 1.5 * Math.Max(0, zoom - 2);

            for (int y = 0; y < TileSize; y++)
            {
                double wy = (ty * TileSize + y) * pxWorld;
                for (int x = 0; x < TileSize; x++)
                {
                    double wx = (tx * TileSize + x) * pxWorld;
                    Color c = Pick(layer, wx, wy, halfPx, pxWorld);
                    int i = (y * TileSize + x) * 4;
                    px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = 255;
                }
            }
            var bmp = BitmapSource.Create(TileSize, TileSize, 96, 96, PixelFormats.Bgra32, null, px, TileSize * 4);
            bmp.Freeze();
            return bmp;
        }

        private Color Pick(MapLayer layer, double x, double y, double halfPx, double pxWorld)
        {
            if (x < 0 || y < 0 || x > 1 || y > 1) return Shade(_land, 0.92);

            // 강: 도시 아래쪽을 가로지르는 곡선 띠
            double river = 0.78 + 0.08 * Math.Sin(x * 6.0) - 0.05 * x;
            bool water = Math.Abs(y - river) < 0.018;

            double best = double.MaxValue, bw = 0;
            foreach (var (a, b, w) in _roads)
            {
                double d = DistToSeg(x, y, a, b);
                if (d < best) { best = d; bw = w; }
            }
            double half = bw / 0.006 * halfPx * pxWorld;   // 큰길 · 작은길 굵기 차이 유지
            bool road = best < half;
            bool edge = !road && best < half + pxWorld * 1.2;

            if (layer == MapLayer.Satellite)
            {
                double n = Noise(x * 900, y * 900);
                if (road) return Color.FromRgb(120, 120, 118);
                if (water) return Color.FromRgb((byte)(40 + n * 10), (byte)(70 + n * 10), (byte)(95 + n * 15));
                bool parkS = (x - 0.82) * (x - 0.82) + (y - 0.2) * (y - 0.2) < 0.006;
                if (parkS) return Color.FromRgb((byte)(55 + n * 25), (byte)(85 + n * 30), (byte)(50 + n * 15));
                byte g = (byte)(90 + n * 50);
                return Color.FromRgb(g, (byte)(g - 6), (byte)(g - 14));
            }

            if (road) return _road;
            if (water) return _water;
            if (edge) return Shade(_block, 0.95);
            bool park = (x - 0.82) * (x - 0.82) + (y - 0.2) * (y - 0.2) < 0.006;
            if (park) return _park;
            // 도로 사이 블록을 조금 진하게
            return best > half * 2 + 0.012 ? _block : _land;
        }

        private static double DistToSeg(double x, double y, Point a, Point b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len2 = dx * dx + dy * dy;
            double t = len2 == 0 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / len2, 0, 1);
            double px = a.X + t * dx - x, py = a.Y + t * dy - y;
            return Math.Sqrt(px * px + py * py);
        }

        private static double Noise(double x, double y)
        {
            double v = Math.Sin(x * 12.9898 + y * 78.233) * 43758.5453;
            return v - Math.Floor(v);
        }

        private static Color Shade(Color c, double f) =>
            Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
    }
}
