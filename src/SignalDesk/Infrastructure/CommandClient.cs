using System;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SignalDesk.Infrastructure
{
    public sealed class CommandRequest
    {
        public string SessionId { get; set; }
        public int ItNo { get; set; }
        public string Command { get; set; }
        public int Seq { get; set; }
    }

    public sealed class CommandResponse
    {
        public string SessionId { get; set; }
        public int Seq { get; set; }
        public bool Ok { get; set; }
        public string Message { get; set; }
    }

    public sealed class CommandResult
    {
        public bool Ok { get; init; }
        public bool TimedOut { get; init; }
        public string Message { get; init; }
        public TimeSpan Elapsed { get; init; }
        public string SessionId { get; init; }
    }

    /// <summary>
    /// Redis 위의 요청/응답.
    ///   1) 명령을 세션 ID 와 함께 큐에 넣는다(LPUSH)
    ///   2) 응답 키를 짧은 간격(50ms)으로 확인한다
    ///   3) 응답이 오면 키를 지우고 돌려준다. 정해진 시간 안에 안 오면 시간 초과.
    ///
    /// 한 작업에서 여러 번 보내는 명령은 같은 세션 ID 로 묶어야 서버가 한 덩어리로 다룬다.
    /// 그래서 <see cref="BeginSession"/> 으로 「지금 진행 중인 세션」을 AsyncLocal 에 실어 둔다.
    /// await 를 몇 번 건너도 같은 비동기 흐름 안이면 같은 세션이 보이므로, 호출하는 쪽은 세션을 인자로 넘길 필요가 없다.
    /// </summary>
    public sealed class CommandClient
    {
        private readonly IKeyValueStore _store;
        private static readonly AsyncLocal<SessionHolder> Ambient = new();
        private static int _seq;

        public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(50);
        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);

        public CommandClient(IKeyValueStore store) => _store = store;

        // AsyncLocal 은 자식 흐름에서 값을 새로 대입하면 부모에게 보이지 않는다.
        // 참조형 홀더를 두고 그 안의 필드를 바꾸면 같은 흐름 전체가 같은 세션을 본다.
        private sealed class SessionHolder { public string Id; }

        /// <summary>using 블록 안의 모든 SendAsync 가 같은 세션 ID 를 쓴다.</summary>
        public static IDisposable BeginSession()
        {
            var prev = Ambient.Value;
            Ambient.Value = new SessionHolder { Id = NewSessionId() };
            return new Scope(() => Ambient.Value = prev);
        }

        public static string CurrentSessionId => Ambient.Value?.Id;

        private static string NewSessionId() => Guid.NewGuid().ToString("N").Substring(0, 12);

        public async Task<CommandResult> SendAsync(int itNo, string command, IProgress<string> progress = null, CancellationToken ct = default)
        {
            string session = CurrentSessionId ?? NewSessionId();
            int seq = Interlocked.Increment(ref _seq);
            var sw = Stopwatch.StartNew();

            var req = new CommandRequest { SessionId = session, ItNo = itNo, Command = command, Seq = seq };
            await _store.ListPushAsync(Keys.CommandQueue, JsonSerializer.Serialize(req)).ConfigureAwait(false);
            progress?.Report($"→ {command} 요청 · 세션 {session[..6]}…");

            string responseKey = Keys.Response(session) + ":" + seq;
            while (sw.Elapsed < Timeout)
            {
                ct.ThrowIfCancellationRequested();
                string raw = await _store.GetAsync(responseKey).ConfigureAwait(false);
                if (raw != null)
                {
                    await _store.DeleteAsync(responseKey).ConfigureAwait(false);
                    var res = JsonSerializer.Deserialize<CommandResponse>(raw);
                    return new CommandResult { Ok = res.Ok, Message = res.Message, Elapsed = sw.Elapsed, SessionId = session };
                }
                progress?.Report($"… 응답 대기 {sw.Elapsed.TotalSeconds:0.0}초");
                await Task.Delay(PollInterval, ct).ConfigureAwait(false);
            }
            return new CommandResult { Ok = false, TimedOut = true, Message = "응답 시간 초과", Elapsed = sw.Elapsed, SessionId = session };
        }

        private sealed class Scope : IDisposable
        {
            private Action _onDispose;
            public Scope(Action onDispose) => _onDispose = onDispose;
            public void Dispose() { _onDispose?.Invoke(); _onDispose = null; }
        }
    }
}
