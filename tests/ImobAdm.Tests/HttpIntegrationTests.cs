using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ImobAdm.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace ImobAdm.Tests;

public class HttpIntegrationTests
{
    private sealed class ApiFalsa : HttpMessageHandler
    {
        public bool Admin { get; set; } = true;
        public string Status { get; set; } = "Aberto";
        public Guid Versao { get; set; } = Guid.NewGuid();
        public List<string> Caminhos { get; } = [];
        public List<Guid> VersoesRecebidas { get; } = [];
        public List<string> Publicacoes { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var path = req.RequestUri!.AbsolutePath;
            Caminhos.Add(path);
            if (path == "/Usuario/Login") return Json($"{{\"token\":\"token-teste\",\"expiration\":\"{DateTime.UtcNow.AddHours(1):O}\"}}");
            if (path == "/Repasse/PorCobranca/0") return Json("{}", Admin ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
            if (path.StartsWith("/Usuario/ObterPorLogin/")) return Json("{\"id\":1,\"nome\":\"Admin\",\"login\":\"admin\",\"ativo\":true}");
            if (path == "/Chamado/ObterPorId/9") return Json($$"""{"id":9,"tipo":"RecuperacaoSenha","status":"{{Status}}","nomeSolicitante":"Pessoa","loginSolicitado":"pessoa","dataCriacaoUtc":"2026-01-01T00:00:00Z","dataAtualizacaoUtc":"2026-01-01T00:00:00Z","versao":"{{Versao}}","historico":[{"tipoEvento":"Comentario","interno":true,"descricao":"nota interna","dataCriacaoUtc":"2026-01-01T00:00:00Z"}]}""");
            if (path == "/Chamado/9/Assumir")
            {
                using var body = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
                var recebida = body.RootElement.GetProperty("versao").GetGuid();
                VersoesRecebidas.Add(recebida);
                if (recebida != Versao) return Json("{}", HttpStatusCode.Conflict);
                Status = "EmAtendimento"; Versao = Guid.NewGuid();
                return Json($$"""{"versao":"{{Versao}}"}""");
            }
            if (path == "/VersaoImob/Atual") return Publicacoes.Count == 0 ? Json("{}", HttpStatusCode.NotFound) :
                Json(JsonSerializer.Serialize(new { versao = Publicacoes[^1], dataPublicacaoUtc = DateTime.UtcNow }));
            if (path == "/VersaoImob/Historico") return Json(JsonSerializer.Serialize(new { total = Publicacoes.Count, pagina = 1, tamanho = 20,
                itens = Publicacoes.Select((numero, indice) => new { id = indice + 1, numero, dataPublicacaoUtc = DateTime.UtcNow, cadastradorUsuarioId = 1 }).Reverse() }));
            if (path == "/VersaoImob/Publicar")
            {
                if (!Admin) return Json("{}", HttpStatusCode.Forbidden);
                using var body = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
                Publicacoes.Add(body.RootElement.GetProperty("numero").GetString()!);
                return Json("{}", HttpStatusCode.Created);
            }
            return Json("{}", HttpStatusCode.NotFound);
        }
        private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed class Factory(ApiFalsa api) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ImobApiClient>();
                services.AddHttpClient<ImobApiClient>(client => client.BaseAddress = new Uri("https://api.example/"))
                    .ConfigurePrimaryHttpMessageHandler(() => api);
            });
        }
    }

    private static string Antiforgery(string html)
    {
        var input = Regex.Match(html, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*>").Value;
        var value = Regex.Match(input, "value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(value);
        return WebUtility.HtmlDecode(value);
    }

    private static async Task<HttpResponseMessage> Login(HttpClient client)
    {
        var html = await client.GetStringAsync("/Login");
        return await client.PostAsync("/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Antiforgery(html), ["Login"] = "admin", ["Senha"] = "teste"
        }));
    }

    [Theory]
    [InlineData("/Chamados")] [InlineData("/Chamados/Detalhe/9")] [InlineData("/Versoes")]
    public async Task PaginasExigemSessao(string path)
    {
        using var factory = new Factory(new ApiFalsa());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Login", response.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task LoginRecusaQuemNaoEhAdministrador()
    {
        var api = new ApiFalsa { Admin = false };
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var login = await Login(client);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("Acesso restrito", await login.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Chamados")).StatusCode);
    }

    [Fact]
    public async Task PostExigeAntiforgeryERecarregaVersaoAposAcao()
    {
        var api = new ApiFalsa();
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await Login(client)).StatusCode);
        var html = await client.GetStringAsync("/Chamados/Detalhe/9");
        Assert.Contains("Assumir atendimento", html);
        Assert.DoesNotContain("Concluído</option>", html);
        Assert.Contains("nota interna", html);
        var antiga = api.Versao;
        var dados = new Dictionary<string, string> { ["versao"] = antiga.ToString() };
        var semToken = await client.PostAsync("/Chamados/Detalhe/9?handler=Assumir", new FormUrlEncodedContent(dados));
        Assert.Equal(HttpStatusCode.BadRequest, semToken.StatusCode);
        Assert.DoesNotContain("/Chamado/9/Assumir", api.Caminhos);
        dados["__RequestVerificationToken"] = Antiforgery(html);
        var aceito = await client.PostAsync("/Chamados/Detalhe/9?handler=Assumir", new FormUrlEncodedContent(dados));
        Assert.Equal(HttpStatusCode.Redirect, aceito.StatusCode);
        Assert.Equal(antiga, Assert.Single(api.VersoesRecebidas));
        html = await client.GetStringAsync("/Chamados/Detalhe/9");
        Assert.DoesNotContain("Assumir atendimento", html);
        Assert.Contains("Concluído</option>", html);
        Assert.Contains(api.Versao.ToString(), html);
    }

    [Fact]
    public async Task ConflitoRecarregaDadosSemRepetirPost()
    {
        var api = new ApiFalsa();
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Login(client);
        var html = await client.GetStringAsync("/Chamados/Detalhe/9");
        var antiga = api.Versao;
        api.Versao = Guid.NewGuid();
        var post = await client.PostAsync("/Chamados/Detalhe/9?handler=Assumir", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Antiforgery(html), ["versao"] = antiga.ToString()
        }));
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        html = WebUtility.HtmlDecode(await client.GetStringAsync(post.Headers.Location!));
        Assert.Contains("Os dados foram recarregados", html);
        Assert.Contains(api.Versao.ToString(), html);
        Assert.Single(api.VersoesRecebidas);
    }

    [Fact]
    public async Task PublicacaoEReversaoPelaInterfaceExigemConfirmacaoEAntiforgery()
    {
        var api = new ApiFalsa();
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Login(client);
        var html = await client.GetStringAsync("/Versoes");
        Assert.Contains("Nenhuma versão publicada", WebUtility.HtmlDecode(html));
        var dados = new Dictionary<string, string> { ["numero"] = "1.2.0", ["confirmar"] = "true" };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/Versoes?handler=Publicar", new FormUrlEncodedContent(dados))).StatusCode);
        dados["__RequestVerificationToken"] = Antiforgery(html);
        dados.Remove("confirmar");
        await client.PostAsync("/Versoes?handler=Publicar", new FormUrlEncodedContent(dados));
        Assert.Empty(api.Publicacoes);
        dados["confirmar"] = "true";
        foreach (var numero in new[] { "1.2.0", "1.3.0", "1.2.0" })
        {
            dados["numero"] = numero;
            Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/Versoes?handler=Publicar", new FormUrlEncodedContent(dados))).StatusCode);
        }
        Assert.Equal(new[] { "1.2.0", "1.3.0", "1.2.0" }, api.Publicacoes);
        html = WebUtility.HtmlDecode(await client.GetStringAsync("/Versoes"));
        Assert.Contains("Atual: 1.2.0", html);
        Assert.Contains("1.3.0", html);
        Assert.Contains("Total: 3", html);
    }

    [Fact]
    public async Task DetalheRecusaSessaoCujoPerfilFoiRevogado()
    {
        var api = new ApiFalsa();
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Login(client);
        api.Admin = false;
        var html = await client.GetStringAsync("/Chamados/Detalhe/9");
        Assert.Contains("não tem permissão", WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("/Chamado/ObterPorId/9", api.Caminhos);
    }
}
