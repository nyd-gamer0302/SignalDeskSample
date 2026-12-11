using SignalDesk.Domain;
using SignalDesk.Infrastructure;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SignalDesk.Map
{
    /// <summary>
    /// 지도 위 이동류 화살표(교차로마다 A링 · B링 두 개)를 1초마다 갱신한다.
    ///
    /// 한 주기
    ///   1초 타이머 → 화면에 보이는 교차로만 고른다(뷰포트 컬링)
    ///   → 앞 주기가 아직 안 끝났으면 이번 주기는 건너뛴다(요청이 쌓이지 않게)
    ///   → 교차로마다 백그라운드에서 it:movement:{no} 를 읽는다. 조회는 게이트 하나로 줄을 세운다
    ///   → 결과는 UI 스레드로 넘겨 값만 바꾸고, 다시 그리기는 0.1초 모았다가 한 번에 한다
    ///
    /// 그리기
    ///   · 화살표 요소는 교차로마다 두 개를 한 번 만들고 재사용한다. 값이 바뀌면 모양 · 회전만 바꾼다
    ///   · 화살표는 진입 도로 위에 도로 방향대로 놓는다(Layout 참고)
    ///   · 줌하는 동안에도 숨기지 않는다 — 지도가 매 프레임 다시 놓으므로 크기 · 위치가 지도와 함께 연속으로 변한다
    ///   · MinZoom 아래에서는 지도 쪽이 이 층을 숨긴다
    /// </summary>
    public sealed class MovementLayer
    {
        public const int MinZoom = 3;   // 이 샘플은 교차로 간격이 넓어 도시 전체(줌 3)에서도 겹치지 않는다

        private readonly Canvas _canvas;
        private readonly IKeyValueStore _store;
        private readonly Func<IReadOnlyList<Intersection>> _visible;
        private readonly Func<bool> _active;
        private readonly Action _redraw;
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly SemaphoreSlim _gate = new(1, 1);
        private int _inFlight;

        private readonly Dictionary<int, MovementPair> _values = new();
        private readonly Dictionary<int, (Glyph A, Glyph B)> _glyphs = new();

        /// <summary>지금까지 돈 주기 · 건너뛴 주기 수(시연 · 점검용).</summary>
        public int Cycles { get; private set; }
        public int Skipped { get; private set; }

        public MovementLayer(Canvas canvas, IKeyValueStore store, Func<IReadOnlyList<Intersection>> visible, Func<bool> active, Action redraw)
        {
            _canvas = canvas;
            _store = store;
            _visible = visible;
            _active = active;
            _redraw = redraw;
            _tick.Tick += (s, e) => OnTick();
            _debounce.Tick += (s, e) => { _debounce.Stop(); _redraw(); };
        }

        public void Start() { _tick.Start(); OnTick(); }

        private void OnTick()
        {
            if (!_active()) return;
            if (Volatile.Read(ref _inFlight) > 0) { Skipped++; return; }   // 앞 주기가 아직 돈다

            var list = _visible();
            if (list.Count == 0) return;
            Cycles++;
            Interlocked.Add(ref _inFlight, list.Count);
            foreach (var it in list)
            {
                int no = it.No;
                _ = Task.Run(async () =>
                {
                    MovementPair v = null;
                    try
                    {
                        await _gate.WaitAsync();
                        try
                        {
                            var json = await _store.GetAsync(Keys.Movement(no));
                            if (json != null) v = JsonSerializer.Deserialize<MovementPair>(json);
                        }
                        finally { _gate.Release(); }
                    }
                    catch { /* 한 교차로 실패는 다음 주기에 다시 읽는다 */ }
                    finally { Interlocked.Decrement(ref _inFlight); }

                    if (v != null) _canvas.Dispatcher.BeginInvoke(() => Apply(no, v));
                });
            }
        }

        private void Apply(int no, MovementPair v)
        {
            if (_values.TryGetValue(no, out var old) && old.A == v.A && old.B == v.B) return;   // 같으면 다시 그릴 일 없음
            _values[no] = v;
            _debounce.Stop();   // 0.1초 안에 들어온 결과를 모아 한 번에 그린다
            _debounce.Start();
        }

        /// <summary>
        /// 화살표 위치 · 모양 · 크기를 맞춘다. 지도가 그려질 때마다(끌기 · 줌 애니메이션 매 프레임 포함)와 값이 바뀐 뒤 불린다.
        ///
        /// 놓는 자리 — 차가 들어오는 <b>진입 도로 위</b>, 진행 방향 오른쪽 차로, 정지선 근처.
        ///   · 방향은 도로망(<see cref="RoadNetwork"/>)의 실제 도로 방향을 따른다(격자가 비뚤어 있어 정확히 동서남북이 아니다)
        ///   · 교차로에서의 거리와 크기는 줌의 연속 함수다. 정수 줌마다 값을 정해 두면 줌 애니메이션 중에 툭툭 튄다
        ///   · 크기는 줌을 따라 커지되 위아래를 자른다 — 작으면 안 읽히고, 크면 이웃 화살표 · 마커를 덮는다
        /// <paramref name="toScreen"/> 이 null 을 주면(필터로 숨긴 교차로) 그 교차로 화살표도 숨긴다.
        /// </summary>
        public void Layout(Func<Intersection, Point?> toScreen, double zoom, IReadOnlyList<Intersection> all, RoadNetwork roads)
        {
            double size = Math.Clamp(18 + 6 * (zoom - 3), 18, 36);          // 화살표 한 변(px)
            double dist = 12 + size * 0.55 + 10 * (zoom - 3);            // 교차로 중심에서 진입 도로 쪽으로(px)
            foreach (var it in all)
            {
                if (!_values.TryGetValue(it.No, out var v)) continue;
                if (!_glyphs.TryGetValue(it.No, out var g))
                {
                    g = (new Glyph(), new Glyph());
                    _canvas.Children.Add(g.A.Root);
                    _canvas.Children.Add(g.B.Root);
                    _glyphs[it.No] = g;
                }
                var p = toScreen(it);
                bool on = p is Point pt && pt.X > -80 && pt.Y > -80 && pt.X < _canvas.ActualWidth + 80 && pt.Y < _canvas.ActualHeight + 80;
                if (!on) { g.A.Hide(); g.B.Hide(); continue; }
                Place(g.A, Movement.FromCode(v.A), it.No, p.Value, roads, zoom, size, dist);
                Place(g.B, Movement.FromCode(v.B), it.No, p.Value, roads, zoom, size, dist);
            }
        }

        private static void Place(Glyph g, Movement? m, int no, Point center, RoadNetwork roads, double zoom, double size, double dist)
        {
            if (m is not Movement mv || roads.LegOf(no, mv.From) is not RoadNetwork.Leg leg) { g.Hide(); return; }
            var toward = leg.Toward;                       // 교차로 → 진입 도로 바깥쪽
            var heading = -toward;                         // 차가 가는 방향
            var right = new Vector(-heading.Y, heading.X); // 화면 좌표(y 아래)에서 진행 방향의 오른쪽
            double lane = RoadNetwork.HalfWidthPx(zoom, leg.WidthRatio) * 0.5;
            var c = center + toward * dist + right * lane;
            double angle = Math.Atan2(heading.X, -heading.Y) * 180 / Math.PI;   // 0° = 화면 위쪽, 시계 방향
            g.Show(mv.Left, c, angle, size);
        }

        /// <summary>화살표 하나: 노면 표시처럼 어두운 테두리 + 초록 선. 위쪽으로 가는 모양으로 그리고 진행 방향만큼 돌린다.</summary>
        private sealed class Glyph
        {
            private const double Box = 26;
            private static readonly Geometry Straight = Geometry.Parse("M13,22 L13,5 M8,10 L13,4.5 L18,10");
            private static readonly Geometry LeftTurn = Geometry.Parse("M16,23 L16,13 Q16,8.5 11.5,8.5 L5,8.5 M9.5,4 L4.5,8.5 L9.5,13");
            private static readonly Brush Outline = Frozen(new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x16, 0x24)));
            private static readonly Brush Green = Frozen(new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80)));

            public readonly Grid Root = new() { Width = Box, Height = Box, Visibility = Visibility.Collapsed };
            private readonly Path _under, _over;
            private readonly RotateTransform _rotate = new(0, Box / 2, Box / 2);
            private readonly ScaleTransform _scale = new(1, 1, Box / 2, Box / 2);
            private bool? _left;

            public Glyph()
            {
                _under = new Path { Stroke = Outline, StrokeThickness = 6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                _over = new Path { Stroke = Green, StrokeThickness = 2.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                Root.Children.Add(_under);
                Root.Children.Add(_over);
                var tg = new TransformGroup();
                tg.Children.Add(_rotate);
                tg.Children.Add(_scale);
                Root.RenderTransform = tg;
            }

            public void Show(bool left, Point center, double angle, double size)
            {
                if (_left != left) { _left = left; _under.Data = _over.Data = left ? LeftTurn : Straight; }
                _rotate.Angle = angle;
                _scale.ScaleX = _scale.ScaleY = size / Box;
                Canvas.SetLeft(Root, center.X - Box / 2);
                Canvas.SetTop(Root, center.Y - Box / 2);
                Root.Visibility = Visibility.Visible;
            }

            public void Hide() => Root.Visibility = Visibility.Collapsed;

            private static Brush Frozen(Brush b) { b.Freeze(); return b; }
        }
    }
}
