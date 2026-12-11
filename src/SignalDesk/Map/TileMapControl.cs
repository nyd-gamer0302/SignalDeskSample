using SignalDesk.Domain;
using SignalDesk.Theming;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SignalDesk.Map
{
    /// <summary>
    /// 지도 라이브러리 없이 만든 타일 지도 컨트롤.
    ///
    /// 그리는 순서
    ///   끌기·확대 → 화면에 보이는 타일 계산 → 없는 타일은 받아 오기(동시 최대 12개) → 메모리 캐시(최대 256장)
    ///   → 캔버스에 배치 → 그 위에 이동류 화살표 · 교차로 마커 얹기
    ///
    /// 줌
    ///   · 연속 줌: 휠 한 칸 = 1레벨이지만 화면은 매 프레임 남은 거리의 18%씩 다가간다(CompositionTarget.Rendering).
    ///     커서 아래 지점은 줌 내내 그 자리에 고정된다
    ///   · 타일은 정수 레벨(floor)로 받고, 레벨 사이 배율은 타일을 늘려서 보여 준다
    ///   · 새 레벨 타일이 오기 전에는 캐시에 남은 윗 레벨(최대 3단계) · 아랫 레벨 타일을 늘리거나 줄여 깔아 둔다.
    ///     그래서 줌인·줌아웃 중에 빈 바탕이 드러나지 않는다
    ///   · 마커와 이동류 화살표는 줌하는 동안에도 매 프레임 다시 놓아 지도와 함께 움직인다
    ///
    /// 지켜야 할 것
    ///   · 다시 그리기 요청이 몰려도(1초마다 마커 색 변경 + 타일 도착 + 끌기) 그리기는 한 번에 하나만 돈다.
    ///     그리는 중에 들어온 요청은 플래그 하나로 합쳐 끝난 뒤 한 번만 더 그린다
    ///   · 일반↔위성을 바꿀 때도 새 타일이 올 때까지 옛 타일을 남겨 화면이 비었다 채워지지 않게 한다
    ///   · 타일 Image 는 매번 새로 만들지 않고 키별로 재사용한다(줌 중에는 매 프레임 그리므로)
    ///   · 중심은 도시 범위 밖으로 나가지 않는다
    /// </summary>
    public sealed class TileMapControl : Grid
    {
        public const int MaxCachedTiles = 256;   // 2560×1440 한 화면 ≈ 77장 + 대체용 윗·아랫 레벨
        private const int MaxConcurrentFetch = 12;

        private readonly Canvas _tiles = new() { ClipToBounds = true };
        private readonly Canvas _arrows = new() { ClipToBounds = true, IsHitTestVisible = false };
        private readonly Canvas _markers = new() { ClipToBounds = true };
        private readonly Dictionary<TileKey, Image> _shown = new();   // 지금 캔버스에 올라 있는 타일
        private MovementLayer _movement;
        private readonly Border _hoverCard = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        private readonly Ellipse _selRing = new() { Width = 28, Height = 28, StrokeThickness = 3, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private readonly StackPanel _zoomPanel = new();
        private readonly Border _layerHost = new();

        private ProceduralTileSource _source;
        private readonly SemaphoreSlim _fetchGate = new(MaxConcurrentFetch);
        private readonly Dictionary<TileKey, BitmapSource> _cache = new();
        private readonly LinkedList<TileKey> _lru = new();
        private readonly HashSet<TileKey> _pending = new();
        private readonly Dictionary<int, FrameworkElement> _markerByNo = new();

        private IReadOnlyList<Intersection> _its = Array.Empty<Intersection>();
        private MapLayer _layer = MapLayer.Normal;
        private int _zoom = 2;                    // 타일을 받는 정수 레벨 = floor(_zoomFloat)
        private double _zoomFloat = 2;            // 화면에 보이는 연속 줌
        private double _zoomTarget = 2;           // 휠·버튼이 정한 목표
        private Point _zoomAnchor;                // 줌 내내 고정할 화면 점
        private bool _zooming;
        private const double ZoomLerp = 0.18, ZoomEps = 0.004;
        private Point _center = new(0.5, 0.5);   // 정규화 좌표(0~1)

        private bool _isRendering, _pending2;
        private Point? _dragFrom;
        private Point _dragCenter;

        private readonly record struct TileKey(MapLayer Layer, int Z, int X, int Y);

        public event Action<Intersection> MarkerClicked;

        #region 의존성 속성 — 화면마다 켜고 끈다

        public static readonly DependencyProperty ShowZoomButtonsProperty = DependencyProperty.Register(
            nameof(ShowZoomButtons), typeof(bool), typeof(TileMapControl),
            new PropertyMetadata(true, (d, e) => ((TileMapControl)d)._zoomPanel.Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed));
        public bool ShowZoomButtons { get => (bool)GetValue(ShowZoomButtonsProperty); set => SetValue(ShowZoomButtonsProperty, value); }

        public static readonly DependencyProperty ShowLayerToggleProperty = DependencyProperty.Register(
            nameof(ShowLayerToggle), typeof(bool), typeof(TileMapControl),
            new PropertyMetadata(true, (d, e) => ((TileMapControl)d)._layerHost.Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed));
        public bool ShowLayerToggle { get => (bool)GetValue(ShowLayerToggleProperty); set => SetValue(ShowLayerToggleProperty, value); }

        public static readonly DependencyProperty MinZoomProperty = DependencyProperty.Register(
            nameof(MinZoom), typeof(int), typeof(TileMapControl), new PropertyMetadata(2));
        public int MinZoom { get => (int)GetValue(MinZoomProperty); set => SetValue(MinZoomProperty, value); }

        public static readonly DependencyProperty MaxZoomProperty = DependencyProperty.Register(
            nameof(MaxZoom), typeof(int), typeof(TileMapControl), new PropertyMetadata(5));
        public int MaxZoom { get => (int)GetValue(MaxZoomProperty); set => SetValue(MaxZoomProperty, value); }

        public static readonly DependencyProperty SelectedNoProperty = DependencyProperty.Register(
            nameof(SelectedNo), typeof(int), typeof(TileMapControl),
            new PropertyMetadata(0, (d, e) => ((TileMapControl)d).RequestRender()));
        public int SelectedNo { get => (int)GetValue(SelectedNoProperty); set => SetValue(SelectedNoProperty, value); }

        #endregion

        public TileMapControl()
        {
            ClipToBounds = true;
            SetResourceReference(BackgroundProperty, "Bg.Subtle");
            Children.Add(_tiles);
            Children.Add(_arrows);
            Children.Add(_markers);
            _selRing.Stroke = Brushes.White;
            _selRing.Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.8 };
            _markers.Children.Add(_selRing);
            _markers.Children.Add(_hoverCard);
            Panel.SetZIndex(_hoverCard, 100);
            BuildZoomButtons();
            BuildLayerToggle();

            SizeChanged += (s, e) => { ClampCenter(); RequestRender(); };
            Loaded += (s, e) => RequestRender();
            MouseLeftButtonDown += OnDragStart;
            MouseMove += OnDragMove;
            MouseLeftButtonUp += (s, e) => { _dragFrom = null; ReleaseMouseCapture(); };
            MouseWheel += OnWheel;
        }

        public void SetIntersections(IReadOnlyList<Intersection> its)
        {
            _its = its;
            SetZoomNow(_zoomFloat);
            _source = new ProceduralTileSource(its,
                ThemeManager.Color("Map.Land"), ThemeManager.Color("Map.Block"), ThemeManager.Color("Map.Road"),
                ThemeManager.Color("Map.Water"), ThemeManager.Color("Map.Park"));
            foreach (var it in its)
            {
                var m = BuildMarker(it);
                _markerByNo[it.No] = m;
                _markers.Children.Add(m);
                it.PropertyChanged += OnItChanged;
            }
            RequestRender();
        }

        public void CenterOn(Intersection it, int? zoom = null)
        {
            if (zoom.HasValue) SetZoomNow(zoom.Value);
            _center = new Point(it.X, it.Y);
            ClampCenter();
            RequestRender();
        }

        #region 그리기

        /// <summary>
        /// 다시 그리기 합치기. 그리는 중이면 「한 번 더」 표시만 남기고 돌아간다.
        /// 한 번 그린 뒤 UI 스레드에 다른 일을 처리할 틈(Yield)을 주고, 그 사이 요청이 있었으면 한 번 더 그린다.
        /// </summary>
        public async void RequestRender()
        {
            if (_isRendering) { _pending2 = true; return; }
            _isRendering = true;
            try
            {
                do
                {
                    _pending2 = false;
                    DrawOnce();
                    await Dispatcher.Yield(DispatcherPriority.Background);
                }
                while (_pending2);
            }
            finally { _isRendering = false; }
        }

        private static double WorldPxAt(double z) => ProceduralTileSource.TileSize * Math.Pow(2, z);
        private double WorldPx => WorldPxAt(_zoomFloat);

        private Point ToScreen(double x, double y) =>
            new((x - _center.X) * WorldPx + ActualWidth / 2, (y - _center.Y) * WorldPx + ActualHeight / 2);

        private void SetZoomNow(double z)
        {
            _zoomFloat = _zoomTarget = Math.Clamp(z, MinZoom, MaxZoom);
            _zoom = (int)Math.Floor(_zoomFloat + 1e-6);
        }

        /// <summary>그릴 타일 한 장: 어느 레벨 타일을, 화면 어디에, 어느 층에.</summary>
        private readonly record struct Placed(TileKey Key, BitmapSource Bmp, int Layer);

        private void DrawOnce()
        {
            if (_source == null || ActualWidth <= 0) return;
            double world = WorldPx;
            int z = _zoom, n = 1 << z;
            double tile = ProceduralTileSource.TileSize * Math.Pow(2, _zoomFloat - z);   // 이 레벨 타일 한 장의 화면 크기
            double left = _center.X * world - ActualWidth / 2, top = _center.Y * world - ActualHeight / 2;
            int tx0 = (int)Math.Floor(left / tile), ty0 = (int)Math.Floor(top / tile);
            int tx1 = (int)Math.Floor((left + ActualWidth) / tile), ty1 = (int)Math.Floor((top + ActualHeight) / tile);

            var other = _layer == MapLayer.Normal ? MapLayer.Satellite : MapLayer.Normal;
            var want = new Dictionary<TileKey, Placed>();
            void Add(TileKey k, BitmapSource b, int layer) { if (!want.ContainsKey(k)) want[k] = new Placed(k, b, layer); }

            for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                if (tx < 0 || ty < 0 || tx >= n || ty >= n) continue;
                var key = new TileKey(_layer, z, tx, ty);
                var bmp = TryCache(key);
                if (bmp != null) { Add(key, bmp, 3); continue; }
                _ = FetchAsync(key);

                // 아직 없는 자리 — 캐시에 남은 것으로 메운다. 정확한 타일이 오면 그 위를 덮는다
                // ① 아랫 레벨(더 자세한) 타일 네 장: 줌아웃 직후
                if (z + 1 <= MaxZoom)
                    for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        var ck = new TileKey(_layer, z + 1, tx * 2 + dx, ty * 2 + dy);
                        var cb = TryCache(ck);
                        if (cb != null) Add(ck, cb, 2);
                    }
                // ② 다른 바탕(일반↔위성 전환 중)의 같은 타일
                var ok = key with { Layer = other };
                var ob = TryCache(ok);
                if (ob != null) Add(ok, ob, 1);
                // ③ 윗 레벨(덜 자세한) 타일을 늘려서: 줌인 직후. 세 단계까지 올라가 본다
                for (int d = 1; d <= 3 && z - d >= 0; d++)
                {
                    var pk = new TileKey(_layer, z - d, tx >> d, ty >> d);
                    var pb = TryCache(pk);
                    if (pb != null) { Add(pk, pb, 0); break; }
                }
            }

            // 화면에 올리기 — 같은 키의 Image 는 재사용하고, 이번에 안 쓰는 것만 뗀다
            foreach (var k in new List<TileKey>(_shown.Keys))
                if (!want.ContainsKey(k)) { _tiles.Children.Remove(_shown[k]); _shown.Remove(k); }
            foreach (var pl in want.Values)
            {
                if (!_shown.TryGetValue(pl.Key, out var img))
                {
                    img = new Image { Source = pl.Bmp, Stretch = Stretch.Fill };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Linear);
                    _shown[pl.Key] = img;
                    _tiles.Children.Add(img);
                }
                img.Source = pl.Bmp;
                double size = ProceduralTileSource.TileSize * Math.Pow(2, _zoomFloat - pl.Key.Z);
                // 양 끝을 따로 반올림해야 이웃 타일과 틈도 겹침도 없다
                double x0 = Math.Round(pl.Key.X * size - left), x1 = Math.Round((pl.Key.X + 1) * size - left);
                double y0 = Math.Round(pl.Key.Y * size - top), y1 = Math.Round((pl.Key.Y + 1) * size - top);
                Canvas.SetLeft(img, x0); Canvas.SetTop(img, y0);
                img.Width = x1 - x0; img.Height = y1 - y0;
                Panel.SetZIndex(img, pl.Layer);
            }

            foreach (var it in _its)
            {
                if (!_markerByNo.TryGetValue(it.No, out var m)) continue;
                var p = ToScreen(it.X, it.Y);
                Canvas.SetLeft(m, p.X - 8);
                Canvas.SetTop(m, p.Y - 8);
                if (it.No == SelectedNo)
                {
                    _selRing.Visibility = Visibility.Visible;
                    Canvas.SetLeft(_selRing, p.X - 14);
                    Canvas.SetTop(_selRing, p.Y - 14);
                }
            }
            if (SelectedNo == 0) _selRing.Visibility = Visibility.Collapsed;
            LayoutArrows();
        }

        private BitmapSource TryCache(TileKey key)
        {
            if (!_cache.TryGetValue(key, out var bmp)) return null;
            _lru.Remove(key);
            _lru.AddFirst(key);
            return bmp;
        }

        private async Task FetchAsync(TileKey key)
        {
            if (!_pending.Add(key)) return;
            try
            {
                await _fetchGate.WaitAsync();   // 동시에 12개까지만 — 한꺼번에 몰리면 늦게 온 타일이 계속 밀린다
                BitmapSource bmp;
                try { bmp = await _source.GetTileAsync(key.Layer, key.Z, key.X, key.Y, CancellationToken.None); }
                finally { _fetchGate.Release(); }

                // await 뒤에도 UI 스레드다(호출한 쪽이 UI 스레드라 SynchronizationContext 로 돌아온다)
                _cache[key] = bmp;
                _lru.AddFirst(key);
                while (_cache.Count > MaxCachedTiles)
                {
                    var old = _lru.Last.Value;
                    _lru.RemoveLast();
                    _cache.Remove(old);
                }
                RequestRender();
            }
            finally { _pending.Remove(key); }
        }

        #endregion

        #region 이동류 화살표

        /// <summary>이동류 표시를 켠다. 1초마다 화면에 보이는 교차로의 이동류를 저장소에서 읽어 그린다.</summary>
        public void EnableMovement(Infrastructure.IKeyValueStore store)
        {
            _movement = new MovementLayer(_arrows, store, VisibleIntersections, () => !_zooming && _zoomFloat >= MovementLayer.MinZoom - 1e-6, LayoutArrows);
            _movement.Start();
        }

        /// <summary>지금 화면 안에 있고 필터로 숨기지 않은 교차로(뷰포트 컬링).</summary>
        private IReadOnlyList<Intersection> VisibleIntersections()
        {
            var list = new List<Intersection>();
            foreach (var it in _its)
            {
                if (!_markerByNo.TryGetValue(it.No, out var m) || m.Visibility != Visibility.Visible) continue;
                var p = ToScreen(it.X, it.Y);
                if (p.X < -40 || p.Y < -40 || p.X > ActualWidth + 40 || p.Y > ActualHeight + 40) continue;
                list.Add(it);
            }
            return list;
        }

        private void LayoutArrows()
        {
            if (_movement == null) return;
            bool show = _zoomFloat >= MovementLayer.MinZoom - 1e-6;   // 줌 중에도 보인다 — 매 프레임 다시 놓는다
            _arrows.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            _movement.Layout(it =>
            {
                if (!_markerByNo.TryGetValue(it.No, out var m) || m.Visibility != Visibility.Visible) return null;
                return ToScreen(it.X, it.Y);
            }, _zoomFloat, _its, _source.Network);
        }

        #endregion

        #region 마커

        private FrameworkElement BuildMarker(Intersection it)
        {
            var dot = new Ellipse { Width = 14, Height = 14, StrokeThickness = 1.5 };
            var g = new Grid { Width = 16, Height = 16, Cursor = Cursors.Hand, Tag = it, Background = Brushes.Transparent };
            g.Children.Add(dot);
            Paint(g, it);
            g.MouseEnter += (s, e) => ShowHover(it, g);
            g.MouseLeave += (s, e) => _hoverCard.Visibility = Visibility.Collapsed;
            g.MouseLeftButtonDown += (s, e) => { e.Handled = true; SelectedNo = it.No; MarkerClicked?.Invoke(it); };
            return g;
        }

        private void Paint(Grid marker, Intersection it)
        {
            var look = StatusLook.Of(it.Status);
            var dot = (Ellipse)marker.Children[0];
            dot.Fill = look.Fill;
            dot.Stroke = look.Stroke;
            marker.Visibility = _hidden.Contains(it.Status) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnItChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(Intersection.Status)) return;
            var it = (Intersection)sender;
            if (_markerByNo.TryGetValue(it.No, out var m)) Paint((Grid)m, it);
        }

        private void ShowHover(Intersection it, FrameworkElement marker)
        {
            var stack = new StackPanel();
            stack.Children.Add(Text(it.Title, 15, "Text.Strong", true));
            stack.Children.Add(new Controls.StatusPill { Status = it.Status, Margin = new Thickness(0, 4, 0, 4) });
            stack.Children.Add(Text($"주기 {it.Cycle}초 · 현시 {it.Phase}/4 · 옵셋 {it.Offset}초", 13, "Text.Secondary", false));
            stack.Children.Add(Text(it.AreaText, 13, "Text.Secondary", false));
            _hoverCard.Child = stack;
            _hoverCard.Padding = new Thickness(14, 10, 14, 10);
            _hoverCard.CornerRadius = new CornerRadius(10);
            _hoverCard.SetResourceReference(Border.BackgroundProperty, "Bg.Surface");
            _hoverCard.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.18 };
            Canvas.SetLeft(_hoverCard, Canvas.GetLeft(marker) + 30);
            Canvas.SetTop(_hoverCard, Canvas.GetTop(marker) - 10);
            _hoverCard.Visibility = Visibility.Visible;
        }

        private static TextBlock Text(string s, double size, string brushKey, bool bold)
        {
            var t = new TextBlock { Text = s, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal };
            t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            return t;
        }

        #endregion

        #region 조작

        private void OnDragStart(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is not Canvas && e.OriginalSource is not Image && e.OriginalSource != this) return;
            _dragFrom = e.GetPosition(this);
            _dragCenter = _center;
            CaptureMouse();
        }

        private void OnDragMove(object sender, MouseEventArgs e)
        {
            if (_dragFrom is not Point from || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(this);
            _center = new Point(_dragCenter.X - (p.X - from.X) / WorldPx, _dragCenter.Y - (p.Y - from.Y) / WorldPx);
            ClampCenter();
            RequestRender();
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            ZoomTo(Math.Round(_zoomTarget) + (e.Delta > 0 ? 1 : -1), e.GetPosition(this));
        }

        private void ZoomBy(int d) => ZoomTo(Math.Round(_zoomTarget) + d, new Point(ActualWidth / 2, ActualHeight / 2));

        /// <summary>목표 줌만 정하고, 실제 변화는 매 프레임 조금씩(OnZoomFrame).</summary>
        private void ZoomTo(double target, Point anchor)
        {
            target = Math.Clamp(target, MinZoom, MaxZoom);
            if (Math.Abs(target - _zoomTarget) < 1e-6 && !_zooming) return;
            _zoomTarget = target;
            _zoomAnchor = anchor;
            _hoverCard.Visibility = Visibility.Collapsed;
            if (_zooming) return;
            _zooming = true;
            CompositionTarget.Rendering += OnZoomFrame;
        }

        private void OnZoomFrame(object sender, EventArgs e)
        {
            double prev = _zoomFloat, diff = _zoomTarget - prev;
            double next = Math.Abs(diff) <= ZoomEps ? _zoomTarget : prev + diff * ZoomLerp;

            // 앵커 아래의 지도 점이 줌 뒤에도 같은 화면 점에 오도록 중심을 옮긴다
            double ax = _zoomAnchor.X - ActualWidth / 2, ay = _zoomAnchor.Y - ActualHeight / 2;
            double wx = _center.X + ax / WorldPxAt(prev), wy = _center.Y + ay / WorldPxAt(prev);
            _zoomFloat = next;
            _zoom = (int)Math.Floor(next + 1e-6);
            _center = new Point(wx - ax / WorldPxAt(next), wy - ay / WorldPxAt(next));
            ClampCenter();
            DrawOnce();

            if (next == _zoomTarget)
            {
                CompositionTarget.Rendering -= OnZoomFrame;
                _zooming = false;
                RequestRender();   // 정착 — 화살표 다시 보이기
            }
        }

        /// <summary>중심을 도시 범위 안으로 묶는다.</summary>
        private void ClampCenter()
        {
            // 화면 절반만큼 안쪽까지만 — 도시 바깥 빈 곳이 보이지 않게 한다(도시가 화면보다 작으면 가운데)
            double hx = ActualWidth / 2 / WorldPx, hy = ActualHeight / 2 / WorldPx;
            double x = hx >= 0.5 ? 0.5 : Math.Clamp(_center.X, hx, 1 - hx);
            double y = hy >= 0.5 ? 0.5 : Math.Clamp(_center.Y, hy, 1 - hy);
            _center = new Point(x, y);
        }

        /// <summary>왼쪽 위 세로 도구 단추(확대 · 축소 · 전체 · 위성).</summary>
        private void BuildZoomButtons()
        {
            _zoomPanel.HorizontalAlignment = HorizontalAlignment.Left;
            _zoomPanel.VerticalAlignment = VerticalAlignment.Top;
            _zoomPanel.Margin = new Thickness(16);
            _zoomPanel.Children.Add(MapButton("＋", "확대", () => ZoomBy(1)));
            _zoomPanel.Children.Add(MapButton("－", "축소", () => ZoomBy(-1)));
            _zoomPanel.Children.Add(MapButton("◎", "도시 전체", () => { _center = new Point(0.5, 0.5); ZoomTo(MinZoom, new Point(ActualWidth / 2, ActualHeight / 2)); }));
            Children.Add(_zoomPanel);
        }

        private static Button MapButton(string glyph, string tip, Action onClick)
        {
            var b = new Button { Content = glyph, Width = 30, Height = 30, FontSize = 15, Cursor = Cursors.Hand, ToolTip = tip, Margin = new Thickness(0, 0, 0, 4) };
            b.SetResourceReference(Control.ForegroundProperty, "Icon.Primary");
            b.SetResourceReference(Control.BackgroundProperty, "Bg.ToolButton");
            b.SetResourceReference(Control.BorderBrushProperty, "Border.Default");
            b.Template = FlatTemplate();
            b.Click += (s, e) => onClick();
            return b;
        }

        /// <summary>일반 / 위성 바탕 전환(도구 단추 아래).</summary>
        private void BuildLayerToggle()
        {
            var sat = new System.Windows.Controls.Primitives.ToggleButton { Content = "위성", Width = 30, Height = 30, FontSize = 11, Cursor = Cursors.Hand, ToolTip = "위성 / 일반 지도" };
            sat.SetResourceReference(Control.ForegroundProperty, "Icon.Primary");
            sat.SetResourceReference(Control.BackgroundProperty, "Bg.ToolButton");
            sat.SetResourceReference(Control.BorderBrushProperty, "Border.Default");
            sat.Template = FlatTemplate();
            sat.Checked += (s, e) => { _layer = MapLayer.Satellite; sat.SetResourceReference(Control.BackgroundProperty, "Action.Primary"); RequestRender(); };
            sat.Unchecked += (s, e) => { _layer = MapLayer.Normal; sat.SetResourceReference(Control.BackgroundProperty, "Bg.ToolButton"); RequestRender(); };
            _layerHost.Child = sat;
            _zoomPanel.Children.Add(_layerHost);
            BuildStatusFilter();
        }

        // ── 상태 필터(오른쪽 위) — 고른 상태의 마커만 보인다
        private readonly HashSet<IntersectionStatus> _hidden = new();

        private void BuildStatusFilter()
        {
            var card = new Border { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16), Padding = new Thickness(10, 8, 12, 8), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "Bg.ToolButton");
            card.SetResourceReference(Border.BorderBrushProperty, "Border.Default");
            var stack = new StackPanel();
            var head = new TextBlock { Text = "상태 필터", FontWeight = FontWeights.Bold, FontSize = 13, Margin = new Thickness(0, 0, 0, 4) };
            head.SetResourceReference(TextBlock.ForegroundProperty, "Text.Strong");
            stack.Children.Add(head);
            foreach (var st in StatusLook.Order)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new Controls.StatusPill { Status = st });
                var cb = new CheckBox { IsChecked = true, Content = row, Margin = new Thickness(0, 2, 0, 2), VerticalContentAlignment = VerticalAlignment.Center };
                cb.Checked += (s, e) => { _hidden.Remove(st); RepaintAll(); };
                cb.Unchecked += (s, e) => { _hidden.Add(st); RepaintAll(); };
                stack.Children.Add(cb);
            }
            card.Child = stack;
            Children.Add(card);
        }

        private void RepaintAll()
        {
            foreach (var it in _its)
                if (_markerByNo.TryGetValue(it.No, out var m)) Paint((Grid)m, it);
        }

        private static ControlTemplate FlatTemplate()
        {
            var t = new ControlTemplate(typeof(ButtonBase));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            t.VisualTree = bd;
            return t;
        }

        #endregion
    }
}
