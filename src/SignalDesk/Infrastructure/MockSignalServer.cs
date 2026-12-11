using SignalDesk.Domain;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SignalDesk.Infrastructure
{
    /// <summary>
    /// 신호제어 서버 흉내. 클라이언트와는 <see cref="IKeyValueStore"/> 로만 이야기한다.
    ///   · 1초마다 교차로 상태를 it:status:{no} 에, 링별 지금 이동류를 it:movement:{no} 에 쓴다
    ///   · cmd:queue 에 들어온 명령을 꺼내 0.2~0.7초 뒤 cmd:response:{session}:{seq} 에 답한다
    /// 실제 서버였다면 여기서 신호제어기와 통신한다.
    /// </summary>
    public sealed class MockSignalServer : IDisposable
    {
        private readonly IKeyValueStore _store;
        private readonly CancellationTokenSource _cts = new();
        private readonly Random _rnd = new(7);
        private readonly Dictionary<int, StatusSnapshot> _state = new();
        private readonly Dictionary<int, int> _holdTicks = new();   // 이상 상태가 몇 초 더 이어질지
        private readonly object _gate = new();

        public MockSignalServer(IKeyValueStore store)
        {
            _store = store;
            foreach (var it in SeedData.Intersections)
            {
                int cycle = new[] { 100, 120, 140, 150 }[it.No % 4];
                _state[it.No] = new StatusSnapshot
                {
                    No = it.No, Status = IntersectionStatus.Central, Cycle = cycle,
                    Offset = (it.No * 7) % cycle, Elapsed = _rnd.Next(cycle), Plan = 3,
                };
            }
            // 처음부터 이상인 곳 몇 개 — 클라이언트는 「켠 순간 이미 그 상태」인 것은 알리지 않아야 한다
            _state[18].Status = IntersectionStatus.CommLost; _holdTicks[18] = 9999;
            _state[25].Status = IntersectionStatus.Local; _holdTicks[25] = 9999;
            _state[33].Status = IntersectionStatus.Reserved; _holdTicks[33] = 9999;
        }

        public void Start()
        {
            _ = Task.Run(() => TickLoopAsync(_cts.Token));
            _ = Task.Run(() => CommandLoopAsync(_cts.Token));
        }

        private async Task TickLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                List<(int no, string json)> writes;
                List<(int no, string json)> moves;
                lock (_gate)
                {
                    foreach (var s in _state.Values)
                    {
                        Advance(s);
                        RandomEvent(s);
                    }
                    writes = _state.Values.Select(s => (s.No, JsonSerializer.Serialize(s))).ToList();
                    moves = _state.Values.Select(s => (s.No, JsonSerializer.Serialize(MovementOf(s)))).ToList();
                }
                foreach (var (no, json) in writes)
                    await _store.SetAsync(Keys.Status(no), json);
                foreach (var (no, json) in moves)
                    await _store.SetAsync(Keys.Movement(no), json);
                await _store.SetAsync(Keys.ServerTime, DateTime.Now.ToString("O"));
                try { await Task.Delay(1000, ct); } catch (TaskCanceledException) { }
            }
        }

        private static void Advance(StatusSnapshot s)
        {
            if (s.Status is IntersectionStatus.Flash or IntersectionStatus.Off or IntersectionStatus.CommLost) return;
            s.Elapsed = (s.Elapsed + 1) % s.Cycle;
            int phaseLen = s.Cycle / 4;
            s.Phase = Math.Min(4, s.Elapsed / phaseLen + 1);
            s.PhaseRemain = phaseLen - s.Elapsed % phaseLen;
        }

        /// <summary>
        /// 현시 → 링별 이동류. 4현시 기본형: ① 남북 직진 ② 남북 좌회전 ③ 동서 직진 ④ 동서 좌회전.
        /// 홀수 번 교차로는 동서부터 시작해 이웃 교차로와 화살표가 다르게 보이게 한다. 점멸 · 소등 · 통신 불가면 이동류 없음.
        /// </summary>
        private static MovementPair MovementOf(StatusSnapshot s)
        {
            if (s.Status is IntersectionStatus.Flash or IntersectionStatus.Off or IntersectionStatus.CommLost)
                return new MovementPair();
            int idx = (Math.Max(1, s.Phase) - 1 + (s.No % 2) * 2) % 4;
            bool left = idx % 2 == 1;
            var a = new Movement(idx < 2 ? Approach.North : Approach.East, left);
            var b = new Movement(idx < 2 ? Approach.South : Approach.West, left);
            return new MovementPair { A = a.Code, B = b.Code };
        }

        /// <summary>가끔 이상 상태가 생기고, 정해진 시간 뒤 돌아온다. 1초짜리 튐도 일부러 섞는다.</summary>
        private void RandomEvent(StatusSnapshot s)
        {
            if (_holdTicks.TryGetValue(s.No, out int left))
            {
                if (left > 0) { _holdTicks[s.No] = left - 1; return; }
                _holdTicks.Remove(s.No);
                s.Status = IntersectionStatus.Central;
                return;
            }
            double r = _rnd.NextDouble();
            if (r < 0.004) { s.Status = IntersectionStatus.Flash; _holdTicks[s.No] = _rnd.Next(4, 15); }
            else if (r < 0.006) { s.Status = IntersectionStatus.Transit; _holdTicks[s.No] = _rnd.Next(5, 20); }
            else if (r < 0.007) { s.Status = IntersectionStatus.Off; _holdTicks[s.No] = _rnd.Next(4, 10); }
            else if (r < 0.012) { s.Status = IntersectionStatus.Flash; _holdTicks[s.No] = 0; }   // 1초 튐 — 알림이 뜨면 안 된다
        }

        private async Task CommandLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                string raw = await _store.ListPopAsync(Keys.CommandQueue);
                if (raw == null)
                {
                    try { await Task.Delay(30, ct); } catch (TaskCanceledException) { }
                    continue;
                }
                var req = JsonSerializer.Deserialize<CommandRequest>(raw);
                _ = RespondLaterAsync(req, ct);
            }
        }

        private async Task RespondLaterAsync(CommandRequest req, CancellationToken ct)
        {
            int delay;
            lock (_rnd) delay = _rnd.Next(200, 700);
            try { await Task.Delay(delay, ct); } catch (TaskCanceledException) { return; }

            bool ok;
            string msg;
            lock (_gate)
            {
                if (!_state.TryGetValue(req.ItNo, out var s)) { ok = false; msg = "없는 교차로"; }
                else if (s.Status == IntersectionStatus.CommLost) { ok = false; msg = "신호제어기와 통신이 끊겨 명령을 보낼 수 없음"; }
                else
                {
                    ok = true;
                    msg = "성공";
                    switch (req.Command)
                    {
                        case "점멸": s.Status = IntersectionStatus.Flash; _holdTicks[s.No] = 9999; break;
                        case "소등": s.Status = IntersectionStatus.Off; _holdTicks[s.No] = 9999; break;
                        case "중앙제어 복귀": s.Status = IntersectionStatus.Central; _holdTicks.Remove(s.No); break;
                        case "수동 진행":
                            int len = s.Cycle / 4;
                            s.Elapsed = (s.Phase * len) % s.Cycle;
                            Advance(s);
                            break;
                    }
                }
            }
            var res = new CommandResponse { SessionId = req.SessionId, Seq = req.Seq, Ok = ok, Message = msg };
            await _store.SetAsync(Keys.Response(req.SessionId) + ":" + req.Seq, JsonSerializer.Serialize(res));
        }

        public void Dispose() => _cts.Cancel();
    }
}
