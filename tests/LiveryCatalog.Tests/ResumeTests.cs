using System.Net;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Api;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class ResumeTests
{
    private sealed class Progress0<T>(Action<T> a) : IProgress<T> { public void Report(T v) => a(v); }

    // Сервер с обрывами: какие запросы пришли и с каким Range — видно по журналу
    private sealed class Server : IDisposable
    {
        public readonly HttpListener L = new(); public readonly int Port = Random.Shared.Next(20000, 40000);
        public readonly byte[] Payload = new byte[400_000];
        public readonly List<string> Seen = new();
        private readonly Dictionary<string, int> _hits = new();
        public Server()
        {
            Random.Shared.NextBytes(Payload);
            L.Prefixes.Add($"http://127.0.0.1:{Port}/"); L.Start();
            Task.Run(async () =>
            {
                while (L.IsListening)
                {
                    HttpListenerContext c; try { c = await L.GetContextAsync(); } catch { return; }
                    _ = Task.Run(() => Handle(c));
                }
            });
        }
        public string Url(string p) => $"http://127.0.0.1:{Port}{p}";

        private async Task Handle(HttpListenerContext c)
        {
            var path = c.Request.Url!.AbsolutePath; var range = c.Request.Headers["Range"];
            int hit; lock (Seen) { hit = _hits[path] = _hits.GetValueOrDefault(path) + 1; Seen.Add($"{path}#{hit} {range}"); }
            try
            {
                long from = 0; var partial = false;
                if (range != null && path != "/norange" && path != "/416") { from = long.Parse(range.Replace("bytes=", "").TrimEnd('-')); partial = true; }
                if (path == "/416" && range != null) { c.Response.StatusCode = 416; c.Response.Close(); return; }
                if (path == "/403") { c.Response.StatusCode = 403; c.Response.Close(); return; }

                var body = Payload.AsMemory((int)from);
                if (partial) { c.Response.StatusCode = 206; c.Response.AddHeader("Content-Range", $"bytes {from}-{Payload.Length - 1}/{Payload.Length}"); }
                c.Response.ContentLength64 = body.Length;

                var cutFirst = hit == 1 && path is "/resume" or "/norange" or "/416" or "/cutforever";
                if (path == "/cutforever" || cutFirst) { await c.Response.OutputStream.WriteAsync(body[..100_000]); c.Response.Abort(); return; }
                if (hit == 1 && path == "/stall") { await c.Response.OutputStream.WriteAsync(body[..20_000]); await c.Response.OutputStream.FlushAsync(); await Task.Delay(4000); c.Response.Abort(); return; }
                await c.Response.OutputStream.WriteAsync(body); c.Response.Close();
            }
            catch { /* клиент ушёл */ }
        }
        public void Dispose() { try { L.Stop(); } catch { } }
    }

    private static string Run(Server s, string path, out long done, TimeSpan? stall = null, int retries = 2)
    {
        var dest = Path.Combine(Path.GetTempPath(), "lc-" + Guid.NewGuid().ToString("N"));
        var f = new HttpFileFetcher(new HttpClient(), Enumerable.Repeat(TimeSpan.Zero, retries).ToArray(), stall);
        long last = 0;
        f.FetchAsync(s.Url(path), dest, new Progress0<(long, long?)>(p => last = p.Item1), default).GetAwaiter().GetResult();
        done = last;
        return dest;
    }

    public static void Register()
    {
        Test("Докачка: после обрыва файл дописывается с места обрыва (Range), содержимое побайтно совпадает", () =>
        {
            using var s = new Server(); string? dest = null;
            try
            {
                dest = Run(s, "/resume", out var done);
                True(File.ReadAllBytes(dest).AsSpan().SequenceEqual(s.Payload), "файл совпал");
                Eq((long)s.Payload.Length, done, "прогресс дошёл до конца");
                var second = s.Seen.Single(x => x.StartsWith("/resume#2"));
                True(second.Contains("bytes=") && !second.EndsWith(" "), "второй запрос с Range: " + second);
                True(!s.Seen.Single(x => x.StartsWith("/resume#1")).Contains("bytes="), "первый без Range");
            }
            finally { if (dest != null) File.Delete(dest); }
        });

        Test("Докачка: сервер игнорирует Range и отдаёт 200 — файл качается заново и не портится", () =>
        {
            using var s = new Server(); string? dest = null;
            try
            {
                dest = Run(s, "/norange", out var done);
                True(File.ReadAllBytes(dest).AsSpan().SequenceEqual(s.Payload), "файл совпал, а не склеен из двух кусков");
                Eq((long)s.Payload.Length, done);
            }
            finally { if (dest != null) File.Delete(dest); }
        });

        Test("Докачка: 416 на Range — начинаем сначала без Range, файл целый", () =>
        {
            using var s = new Server(); string? dest = null;
            try
            {
                dest = Run(s, "/416", out _);
                True(File.ReadAllBytes(dest).AsSpan().SequenceEqual(s.Payload), "файл совпал");
                True(s.Seen.Count(x => x.StartsWith("/416")) == 3, string.Join("|", s.Seen));
                True(!s.Seen.Last().Contains("bytes="), "последний запрос без Range");
            }
            finally { if (dest != null) File.Delete(dest); }
        });

        Test("Докачка: зависшее соединение обрывается по таймауту и докачивается", () =>
        {
            using var s = new Server(); string? dest = null;
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                dest = Run(s, "/stall", out _, stall: TimeSpan.FromMilliseconds(400));
                True(sw.Elapsed < TimeSpan.FromSeconds(3), "не ждали 4 секунды сервера: " + sw.Elapsed);
                True(File.ReadAllBytes(dest).AsSpan().SequenceEqual(s.Payload), "файл совпал");
            }
            finally { if (dest != null) File.Delete(dest); }
        });

        Test("Докачка: если обрывы не прекращаются, после лимита повторов ошибка, без бесконечного цикла", () =>
        {
            using var s = new Server();
            var dest = Path.Combine(Path.GetTempPath(), "lc-" + Guid.NewGuid().ToString("N"));
            try
            {
                var f = new HttpFileFetcher(new HttpClient(), new[] { TimeSpan.Zero, TimeSpan.Zero });
                Throws<IOException>(() => f.FetchAsync(s.Url("/cutforever"), dest, new Progress0<(long, long?)>(_ => { }), default).GetAwaiter().GetResult());
                Eq(3, s.Seen.Count(x => x.StartsWith("/cutforever")), "1 запрос + 2 повтора");
            }
            finally { try { File.Delete(dest); } catch { } }
        });

        Test("Докачка: 403 не повторяется (ссылка отклонена — это не сбой сети)", () =>
        {
            using var s = new Server();
            var dest = Path.Combine(Path.GetTempPath(), "lc-" + Guid.NewGuid().ToString("N"));
            var f = new HttpFileFetcher(new HttpClient(), new[] { TimeSpan.Zero, TimeSpan.Zero });
            Throws<HttpRequestException>(() => f.FetchAsync(s.Url("/403"), dest, new Progress0<(long, long?)>(_ => { }), default).GetAwaiter().GetResult(), "403");
            Eq(1, s.Seen.Count(x => x.StartsWith("/403")));
        });

        Test("Докачка: отмена пользователем не запускает повторы", () =>
        {
            using var s = new Server();
            var dest = Path.Combine(Path.GetTempPath(), "lc-" + Guid.NewGuid().ToString("N"));
            using var cts = new CancellationTokenSource(); cts.Cancel();
            var f = new HttpFileFetcher(new HttpClient(), new[] { TimeSpan.Zero, TimeSpan.Zero });
            Throws<OperationCanceledException>(() => f.FetchAsync(s.Url("/cutforever"), dest, new Progress0<(long, long?)>(_ => { }), cts.Token).GetAwaiter().GetResult());
            Eq(0, s.Seen.Count(x => x.StartsWith("/cutforever")) > 1 ? 1 : 0, "повторов не было");
        });
    }
}
