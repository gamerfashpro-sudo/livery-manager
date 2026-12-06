using System.Net;
using System.Text.Json;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Api;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class RetryTests
{
    private sealed class Flaky : IFlightsimClient
    {
        public int Calls; public Queue<Exception?> Script = new();
        public Task<JsonElement> GetJsonAsync(string p, CancellationToken ct = default)
        {
            Calls++;
            var next = Script.Count > 0 ? Script.Dequeue() : null;
            if (next != null) return Task.FromException<JsonElement>(next);
            using var d = JsonDocument.Parse("{\"ok\":true}"); return Task.FromResult(d.RootElement.Clone());
        }
    }

    private static (RetryingClient c, Flaky f, List<TimeSpan> waits) Make(params Exception?[] script)
    {
        var f = new Flaky(); foreach (var s in script) f.Script.Enqueue(s);
        var waits = new List<TimeSpan>();
        return (new RetryingClient(f, delay: (t, _) => { waits.Add(t); return Task.CompletedTask; }), f, waits);
    }
    private static HttpRequestException Http(HttpStatusCode? s) => new("x", null, s);

    public static void Register()
    {
        Test("Retry: 503 и обрыв сети повторяются и в итоге проходят, паузы растут", () =>
        {
            var (c, f, w) = Make(Http(HttpStatusCode.ServiceUnavailable), Http(null));
            True(c.GetJsonAsync("/backend/x?a=1").GetAwaiter().GetResult().GetProperty("ok").GetBoolean());
            Eq(3, f.Calls); Eq(2, w.Count); True(w[1] > w[0], "вторая пауза длиннее");
        });

        Test("Retry: после трёх неудач отдаётся последняя ошибка, а не зацикливается", () =>
        {
            var (c, f, _) = Make(Http(HttpStatusCode.BadGateway), Http(HttpStatusCode.BadGateway), Http(HttpStatusCode.GatewayTimeout), Http(HttpStatusCode.BadGateway));
            HttpStatusCode? got = null;
            try { c.GetJsonAsync("/backend/x").GetAwaiter().GetResult(); } catch (HttpRequestException e) { got = e.StatusCode; }
            Eq(HttpStatusCode.GatewayTimeout, got); Eq(3, f.Calls);
        });

        Test("Retry: 401, 403, 404, нужна проверка и Premium не повторяются", () =>
        {
            foreach (var ex in new Exception[] { Http(HttpStatusCode.Unauthorized), Http(HttpStatusCode.Forbidden), Http(HttpStatusCode.NotFound),
                SiteHttpException.FromBody(HttpStatusCode.Forbidden, "{\"error\":\"turnstile\"}"), new UserException("dl.premium") })
            {
                var (c, f, _) = Make(ex);
                Throws<Exception>(() => c.GetJsonAsync("/backend/x").GetAwaiter().GetResult());
                Eq(1, f.Calls, ex.Message);
            }
        });

        Test("Retry: 429 повторяется; свой таймаут повторяется, отмена пользователем — нет", () =>
        {
            var (c, f, _) = Make(Http(HttpStatusCode.TooManyRequests), new TaskCanceledException());
            c.GetJsonAsync("/backend/x").GetAwaiter().GetResult(); Eq(3, f.Calls);

            using var cts = new CancellationTokenSource(); cts.Cancel();
            var (c2, f2, _) = Make(new OperationCanceledException());
            Throws<OperationCanceledException>(() => c2.GetJsonAsync("/backend/x", cts.Token).GetAwaiter().GetResult());
            Eq(1, f2.Calls);
        });
    }
}
