using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SignalDesk.Infrastructure
{
    /// <summary>
    /// 클라이언트가 쓰는 Redis 명령만 추린 인터페이스.
    /// 실제 Redis(StackExchange.Redis)로 바꿔 끼울 수 있도록 통신 코드는 이것만 본다.
    /// </summary>
    public interface IKeyValueStore
    {
        Task<string> GetAsync(string key);
        Task<IReadOnlyList<string>> GetManyAsync(IReadOnlyList<string> keys);   // MGET / 파이프라인 한 번
        Task SetAsync(string key, string value);
        Task DeleteAsync(string key);
        Task ListPushAsync(string key, string value);   // LPUSH
        Task<string> ListPopAsync(string key);           // RPOP
    }

    /// <summary>
    /// 프로세스 안에서 도는 가짜 Redis. 네트워크 왕복 지연을 흉내 내려고 매 호출에 1~3ms 를 쉰다.
    /// 서버 없이도 샘플이 돌게 하려는 것이다.
    /// </summary>
    public sealed class InMemoryStore : IKeyValueStore
    {
        private readonly ConcurrentDictionary<string, string> _kv = new();
        private readonly ConcurrentDictionary<string, ConcurrentQueue<string>> _lists = new();
        private readonly Random _rnd = new();

        private Task Rtt()
        {
            int ms;
            lock (_rnd) ms = _rnd.Next(1, 4);
            return Task.Delay(ms);
        }

        public async Task<string> GetAsync(string key)
        {
            await Rtt();
            return _kv.TryGetValue(key, out var v) ? v : null;
        }

        public async Task<IReadOnlyList<string>> GetManyAsync(IReadOnlyList<string> keys)
        {
            await Rtt();
            var result = new string[keys.Count];
            for (int i = 0; i < keys.Count; i++)
                result[i] = _kv.TryGetValue(keys[i], out var v) ? v : null;
            return result;
        }

        public async Task SetAsync(string key, string value)
        {
            await Rtt();
            _kv[key] = value;
        }

        public async Task DeleteAsync(string key)
        {
            await Rtt();
            _kv.TryRemove(key, out _);
        }

        public async Task ListPushAsync(string key, string value)
        {
            await Rtt();
            _lists.GetOrAdd(key, _ => new ConcurrentQueue<string>()).Enqueue(value);
        }

        public async Task<string> ListPopAsync(string key)
        {
            await Rtt();
            return _lists.TryGetValue(key, out var q) && q.TryDequeue(out var v) ? v : null;
        }
    }

    /// <summary>키 이름은 한곳에서 만든다.</summary>
    public static class Keys
    {
        public const string ServerTime = "server:time";
        public const string CommandQueue = "cmd:queue";
        public static string Status(int no) => $"it:status:{no}";
        public static string Movement(int no) => $"it:movement:{no}";   // 링별 지금 이동류
        public static string Response(string sessionId) => $"cmd:response:{sessionId}";
    }
}
