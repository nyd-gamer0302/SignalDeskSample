using SignalDesk.Domain;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SignalDesk.Infrastructure
{
    /// <summary>
    /// 일정 주기로 저장소를 읽는 백그라운드 서비스의 공통 틀.
    /// 주기는 서비스 안에 박지 않고 만드는 쪽이 넘긴다(어디서 몇 초로 도는지 한곳에서 보이게).
    /// 이벤트는 백그라운드 스레드에서 나가므로, 화면을 바꾸는 구독자는 Dispatcher 로 넘겨야 한다.
    /// </summary>
    public abstract class PollingService : IDisposable
    {
        private readonly TimeSpan _interval;
        private CancellationTokenSource _cts;

        protected PollingService(TimeSpan interval) => _interval = interval;

        public void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    var started = Stopwatch.GetTimestamp();
                    try { await TickAsync(ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex) { Debug.WriteLine($"{GetType().Name} 폴링 실패: {ex.Message}"); }

                    // 읽는 데 걸린 시간만큼 빼고 쉰다 — 주기가 조금씩 밀리지 않게
                    var spent = Stopwatch.GetElapsedTime(started);
                    var wait = _interval - spent;
                    if (wait > TimeSpan.Zero)
                    {
                        try { await Task.Delay(wait, ct).ConfigureAwait(false); }
                        catch (OperationCanceledException) { return; }
                    }
                }
            }, ct);
        }

        protected abstract Task TickAsync(CancellationToken ct);

        public void Dispose() => _cts?.Cancel();
    }

    /// <summary>교차로 상태 전부를 한 번에(MGET) 읽는다.</summary>
    public sealed class StatusPoller : PollingService
    {
        private readonly IKeyValueStore _store;
        private readonly string[] _keys;

        public event Action<IReadOnlyList<StatusSnapshot>> Updated;

        public StatusPoller(IKeyValueStore store, IEnumerable<int> itNos, TimeSpan interval) : base(interval)
        {
            _store = store;
            _keys = itNos.Select(Keys.Status).ToArray();
        }

        protected override async Task TickAsync(CancellationToken ct)
        {
            var raws = await _store.GetManyAsync(_keys).ConfigureAwait(false);
            var list = new List<StatusSnapshot>(raws.Count);
            foreach (var raw in raws)
                if (raw != null) list.Add(JsonSerializer.Deserialize<StatusSnapshot>(raw));
            Updated?.Invoke(list);
        }
    }

    /// <summary>서버 시각(서버가 살아 있는지의 신호이기도 하다).</summary>
    public sealed class ServerTimePoller : PollingService
    {
        private readonly IKeyValueStore _store;
        public event Action<DateTime?> Updated;

        public ServerTimePoller(IKeyValueStore store, TimeSpan interval) : base(interval) => _store = store;

        protected override async Task TickAsync(CancellationToken ct)
        {
            var raw = await _store.GetAsync(Keys.ServerTime).ConfigureAwait(false);
            Updated?.Invoke(DateTime.TryParse(raw, out var t) ? t : null);
        }
    }
}
