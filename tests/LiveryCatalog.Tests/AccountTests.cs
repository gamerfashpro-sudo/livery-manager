using System.Net;
using System.Text.Json;
using LiveryCatalog.Core;
using LiveryCatalog.Core.Api;
using LiveryCatalog.Core.Services;
using static LiveryCatalog.Tests.T;

namespace LiveryCatalog.Tests;

public static class AccountTests
{
    private sealed class Client : IFlightsimClient
    {
        public Func<string, JsonElement> Reply = _ => throw new InvalidOperationException();
        public List<string> Urls = new();
        public Task<JsonElement> GetJsonAsync(string p, CancellationToken ct = default) { Urls.Add(p); try { return Task.FromResult(Reply(p)); } catch (Exception e) { return Task.FromException<JsonElement>(e); } }
    }
    private sealed class Ui : IAccountUi { public int Opened; public Task OpenLoginAsync() { Opened++; return Task.CompletedTask; } }
    private static JsonElement J(string s) { using var d = JsonDocument.Parse(s); return d.RootElement.Clone(); }
    private static AccountStatus Status(Func<string, JsonElement> reply) => new AccountService(new Client { Reply = reply }, new Ui()).StatusAsync().GetAwaiter().GetResult();

    public static void Register()
    {
        Test("Account: объект с именем — вошёл, имя берётся; обёртки data/user разбираются", () =>
        {
            var s = Status(_ => J("{\"id\":5,\"username\":\"pilot\"}")); True(s.LoggedIn); Eq("pilot", s.Name);
            Eq("pilot", Status(_ => J("{\"data\":{\"username\":\"pilot\"}}")).Name);
            Eq("pilot", Status(_ => J("{\"user\":{\"name\":\"pilot\"}}")).Name);
            var onlyId = Status(_ => J("{\"id\":\"77\"}")); True(onlyId.LoggedIn); Eq(null, onlyId.Name);
        });

        Test("Account: пустые и гостевые ответы — не вошёл", () =>
        {
            True(!Status(_ => J("null")).LoggedIn); True(!Status(_ => J("{}")).LoggedIn); True(!Status(_ => J("[]")).LoggedIn);
            True(!Status(_ => J("{\"id\":0}")).LoggedIn); True(!Status(_ => J("{\"user\":null}")).LoggedIn);
        });

        Test("Account: 401 и 403 — не вошёл, а 500 и обрыв сети — ошибка наружу", () =>
        {
            True(!Status(_ => throw new HttpRequestException("x", null, HttpStatusCode.Unauthorized)).LoggedIn);
            True(!Status(_ => throw new HttpRequestException("x", null, HttpStatusCode.Forbidden)).LoggedIn);
            Throws<HttpRequestException>(() => Status(_ => throw new HttpRequestException("x", null, HttpStatusCode.InternalServerError)));
            Throws<HttpRequestException>(() => Status(_ => throw new HttpRequestException("сеть")));
        });

        Test("Account: Login открывает окно и потом заново проверяет статус", () =>
        {
            var ui = new Ui(); var c = new Client { Reply = _ => J("{\"username\":\"p\"}") };
            var st = new AccountService(c, ui).LoginAsync().GetAwaiter().GetResult();
            Eq(1, ui.Opened); True(st.LoggedIn); Eq("/backend/user/me", c.Urls.Single());
        });

        Test("DownloadSource: адрес с id и attachment; 403 превращается в просьбу войти", () =>
        {
            var c = new Client { Reply = _ => J("{\"url\":\"https://cdn.x/f.zip\"}") };
            var src = new FlightsimDownloadSource(c, new HttpFileFetcher(new HttpClient()));
            Eq("https://cdn.x/f.zip", src.ResolveAsync("42", 3, default).GetAwaiter().GetResult().Url);
            Eq("/backend/files/download?id=42&attachment=3", c.Urls.Single());

            var denied = new FlightsimDownloadSource(new Client { Reply = _ => throw new HttpRequestException("x", null, HttpStatusCode.Forbidden) }, new HttpFileFetcher(new HttpClient()));
            try { denied.ResolveAsync("42", 0, default).GetAwaiter().GetResult(); throw new Exception("ожидалась UserException"); }
            catch (UserException e) { Eq("dl.login", e.Code); }

            var broken = new FlightsimDownloadSource(new Client { Reply = _ => throw new HttpRequestException("x", null, HttpStatusCode.BadGateway) }, new HttpFileFetcher(new HttpClient()));
            Throws<HttpRequestException>(() => broken.ResolveAsync("42", 0, default).GetAwaiter().GetResult());
        });

        Test("SiteHttpException: текст ошибки из тела, HTML и мусор дают только код", () =>
        {
            var e = SiteHttpException.FromBody(HttpStatusCode.BadRequest, "{\"error\":\"Turnstile token required\"}");
            Eq("Turnstile token required", e.SiteMessage); Eq(HttpStatusCode.BadRequest, e.StatusCode!.Value);
            Eq("nope", SiteHttpException.FromBody(HttpStatusCode.BadRequest, "{\"message\":\"nope\"}").SiteMessage);
            Eq(null, SiteHttpException.FromBody(HttpStatusCode.Forbidden, "<html>Just a moment</html>").SiteMessage);
            Eq(null, SiteHttpException.FromBody(HttpStatusCode.Forbidden, "").SiteMessage);
            Eq(null, SiteHttpException.FromBody(HttpStatusCode.Forbidden, null).SiteMessage);
            True(SiteHttpException.FromBody(HttpStatusCode.Forbidden, "{\"upSellModal\":true}").UpSell);
            True(!SiteHttpException.FromBody(HttpStatusCode.Forbidden, "{\"upSellModal\":false}").UpSell);
            Eq(300, SiteHttpException.FromBody(HttpStatusCode.BadRequest, "{\"error\":\"" + new string('x', 900) + "\"}").SiteMessage!.Length);
        });

        Test("ErrorText: код и текст сайта показываются вместе", () =>
        {
            Messages.Lang = "ru";
            var withMsg = LiveryCatalog.Core.Bridge.ErrorText.From(SiteHttpException.FromBody(HttpStatusCode.BadRequest, "{\"error\":\"Invalid attachment\"}"));
            True(withMsg.Contains("400") && withMsg.Contains("Invalid attachment"), withMsg);
            var bare = LiveryCatalog.Core.Bridge.ErrorText.From(SiteHttpException.FromBody(HttpStatusCode.BadRequest, "<html/>"));
            True(bare.Contains("400") && !bare.Contains(":"), bare);
        });

        Test("DownloadSource: ответы об ошибке — Premium, captcha, вход, текст сайта", () =>
        {
            string Code(HttpStatusCode st, string body)
            {
                var src = new FlightsimDownloadSource(new Client { Reply = _ => throw SiteHttpException.FromBody(st, body) }, new HttpFileFetcher(new HttpClient()));
                try { src.ResolveAsync("1", 0, default).GetAwaiter().GetResult(); return "no-exception"; }
                catch (UserException e) { return e.Code; }
                catch (HttpRequestException) { return "http"; }
            }
            Eq("dl.premium", Code(HttpStatusCode.Forbidden, "{\"upSellModal\":true}"));
            Eq("dl.premium", Code(HttpStatusCode.BadRequest, "{\"upsellModal\":{\"a\":1},\"error\":\"limit\"}"));
            Eq("dl.captcha", Code(HttpStatusCode.BadRequest, "{\"error\":\"Turnstile verification failed\"}"));
            Eq("dl.login", Code(HttpStatusCode.Unauthorized, "{}"));
            Eq("dl.login", Code(HttpStatusCode.Forbidden, "<html/>"));
            Eq("http", Code(HttpStatusCode.BadRequest, "{\"error\":\"Invalid attachment\"}")); // текст сайта дойдёт до пользователя через ErrorText
            Eq("http", Code(HttpStatusCode.Forbidden, "{\"error\":\"Account not verified\"}"));
        });
    }
}
