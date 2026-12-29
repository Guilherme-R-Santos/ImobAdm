using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ImobAdm.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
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
        public HttpStatusCode LoginStatus { get; set; } = HttpStatusCode.OK;
        public bool FalhaConexao { get; set; }
        public string IdJwt { get; set; } = "1";
        public string LoginRecebido { get; private set; } = "";
        public string SenhaRecebida { get; private set; } = "";
        public List<(HttpMethod Metodo, string Url)> Pedidos { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var path = req.RequestUri!.AbsolutePath;
            Caminhos.Add(path);
            Pedidos.Add((req.Method, req.RequestUri.PathAndQuery));
            if (path == "/Usuario/Login")
            {
                if (FalhaConexao) throw new HttpRequestException("detalhe-sensivel-simulado");
                if (req.Method != HttpMethod.Post || req.Content?.Headers.ContentType?.MediaType != "application/json") return Json("{}", HttpStatusCode.BadRequest);
                using var body = JsonDocument.Parse(await req.Content.ReadAsStringAsync(ct));
                LoginRecebido = body.RootElement.GetProperty("login").GetString()!;
                SenhaRecebida = body.RootElement.GetProperty("senha").GetString()!;
                if (LoginStatus != HttpStatusCode.OK) return Json("{\"erro\":\"senha-secreta-na-resposta\"}", LoginStatus);
                var expira = DateTime.UtcNow.AddHours(1);
                var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(claims: [new Claim("id", IdJwt)], expires: expira));
                return Json(JsonSerializer.Serialize(new { token, expiration = expira, tipo = "Bearer" }));
            }
            if (path == "/Repasse/PorCobranca/0") return Json("{}", Admin ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
            if (path == "/Usuario/ObterPorId/1") return Json(JsonSerializer.Serialize(new { id = 1, nome = "Admin", login = LoginRecebido, ativo = true }));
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

    private sealed class RelogioTeste : TimeProvider
    {
        private DateTimeOffset agora = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => agora;
        public void Avancar(TimeSpan intervalo) => agora += intervalo;
    }

    private sealed class Factory(ApiFalsa api, TimeProvider? relogio = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                if (relogio is not null)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(relogio);
                }
                services.RemoveAll<ImobApiClient>();
                services.AddHttpClient<ImobApiClient>(client => client.BaseAddress = new Uri("https://api.example/"))
                    .ConfigurePrimaryHttpMessageHandler(() => api);
            });
        }
    }

    private sealed class FactoryConfiguracao(string ambiente, string url) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(ambiente);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["ImobApi:BaseUrl"] = url }));
        }
    }

    private static string Antiforgery(string html)
    {
        var input = Regex.Match(html, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*>").Value;
        var value = Regex.Match(input, "value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(value);
        return WebUtility.HtmlDecode(value);
    }

    private static async Task<HttpResponseMessage> Login(HttpClient client, string login = "admin", string senha = "teste")
    {
        var html = await client.GetStringAsync("/Login");
        return await client.PostAsync("/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Antiforgery(html), ["Login"] = login, ["Senha"] = senha
        }));
    }

    [Fact]
    public async Task SessaoExpiraPorInatividadeMesmoAposAtividadeAnterior()
    {
        var relogio = new RelogioTeste();
        using var factory = new Factory(new ApiFalsa(), relogio);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await Login(client)).StatusCode);
        relogio.Avancar(TimeSpan.FromMinutes(14));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Versoes")).StatusCode);
        relogio.Avancar(TimeSpan.FromMinutes(14));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Versoes")).StatusCode);
        relogio.Avancar(TimeSpan.FromMinutes(15));
        var resposta = await client.GetAsync("/Versoes");
        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("/Login", resposta.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task AtividadeNaoProlongaValidadeDoToken()
    {
        var relogio = new RelogioTeste();
        using var factory = new Factory(new ApiFalsa(), relogio);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await Login(client)).StatusCode);
        for (var i = 0; i < 4; i++)
        {
            relogio.Avancar(TimeSpan.FromMinutes(14));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Versoes")).StatusCode);
        }
        relogio.Avancar(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Versoes")).StatusCode);
    }

    [Fact]
    public async Task ReinicioInvalidaCookieDaSessaoAnterior()
    {
        using var primeira = new Factory(new ApiFalsa());
        using var client = primeira.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var respostaLogin = await Login(client);
        var cookie = respostaLogin.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ImobAdm.Auth=")).Split(';')[0];
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Versoes")).StatusCode);

        using var reiniciada = new Factory(new ApiFalsa());
        using var novoCliente = reiniciada.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        var opcoes = reiniciada.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);
        Assert.NotNull(opcoes.TicketDataFormat.Unprotect(cookie["ImobAdm.Auth=".Length..]));
        using var requisicao = new HttpRequestMessage(HttpMethod.Get, "/Versoes");
        requisicao.Headers.Add("Cookie", cookie);
        var resposta = await novoCliente.SendAsync(requisicao);
        Assert.Equal(HttpStatusCode.Redirect, resposta.StatusCode);
        Assert.Equal("/Login", resposta.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task LogoutInvalidaCopiaDoCookieNoServidor()
    {
        using var factory = new Factory(new ApiFalsa());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var respostaLogin = await Login(client);
        var cookie = respostaLogin.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ImobAdm.Auth=")).Split(';')[0];
        var pagina = await client.GetStringAsync("/");
        var saida = await client.PostAsync("/Logout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Antiforgery(pagina)
        }));
        Assert.Equal(HttpStatusCode.Redirect, saida.StatusCode);
        using var outroCliente = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        using var requisicao = new HttpRequestMessage(HttpMethod.Get, "/Versoes");
        requisicao.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Redirect, (await outroCliente.SendAsync(requisicao)).StatusCode);
    }

    [Fact]
    public async Task NavegacaoAutenticadaPreservaLinksEIdentificaPaginaAtual()
    {
        using var factory = new Factory(new ApiFalsa());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var login = await client.GetStringAsync("/Login");
        Assert.DoesNotContain("id=\"menuPrincipal\"", login);
        Assert.Equal(HttpStatusCode.Redirect, (await Login(client)).StatusCode);

        var inicio = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        Assert.Contains("data-bs-target=\"#menuPrincipal\"", inicio);
        Assert.Contains("id=\"menuPrincipal\"", inicio);
        Assert.Contains("data-bs-dismiss=\"offcanvas\"", inicio);
        Assert.Matches("aria-current=\"page\"[^>]*href=\"/\"", inicio);
        Assert.Contains("href=\"/Usuarios\"", inicio);
        Assert.Contains("href=\"/Chamados\"", inicio);
        Assert.Contains("href=\"/Versoes\"", inicio);
        Assert.Contains("data-bs-toggle=\"collapse\" data-bs-target=\"#menuCadastros\" aria-expanded=\"false\" aria-controls=\"menuCadastros\"", inicio);
        Assert.Matches("class=\"collapse\\s*\" id=\"menuCadastros\"", inicio);
        foreach (var cadastro in ImobAdm.Models.Catalogos.Todos)
            Assert.Contains($"href=\"/Cadastros/{cadastro.Slug}\"", inicio);
        Assert.Contains("action=\"/Logout\"", inicio);

        var detalhe = WebUtility.HtmlDecode(await client.GetStringAsync("/Chamados/Detalhe/9"));
        Assert.Matches("aria-current=\"page\"[^>]*href=\"/Chamados\"", detalhe);
        var cadastroAtual = WebUtility.HtmlDecode(await client.GetStringAsync("/Cadastros/tipos-usuario"));
        Assert.Contains("data-bs-toggle=\"collapse\" data-bs-target=\"#menuCadastros\" aria-expanded=\"true\" aria-controls=\"menuCadastros\"", cadastroAtual);
        Assert.Contains("class=\"collapse show\" id=\"menuCadastros\"", cadastroAtual);
        Assert.Matches("aria-current=\"page\"[^>]*href=\"/Cadastros/tipos-usuario\"", cadastroAtual);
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
    public async Task LoginEnviaJsonSemCredenciaisNaUrlECriaSessao()
    {
        const string login = "usuário+測試/@?&";
        const string senha = "Á漢字!+&?/#=\\\"";
        var api = new ApiFalsa();
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await Login(client, login, senha)).StatusCode);
        Assert.Equal(login, api.LoginRecebido);
        Assert.Equal(senha, api.SenhaRecebida);
        Assert.Equal((HttpMethod.Post, "/Usuario/Login"), api.Pedidos[0]);
        Assert.All(api.Pedidos, pedido => { Assert.DoesNotContain(login, Uri.UnescapeDataString(pedido.Url)); Assert.DoesNotContain(senha, Uri.UnescapeDataString(pedido.Url)); });
        Assert.Equal("/Repasse/PorCobranca/0", api.Pedidos[1].Url);
        Assert.Equal("/Usuario/ObterPorId/1", api.Pedidos[2].Url);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Chamados/Detalhe/9")).StatusCode);
    }

    [Theory]
    [InlineData("", "teste", "Informe o usuário.")]
    [InlineData("admin", "", "Informe a senha.")]
    [InlineData("   ", "teste", "Informe o usuário.")]
    [InlineData("admin", "   ", "Informe a senha.")]
    public async Task LoginComCampoVazioValidaFormularioSemChamarApi(string login, string senha, string mensagem)
    {
        var api = new ApiFalsa();
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await Login(client, login, senha);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(mensagem, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
        Assert.Empty(api.Pedidos);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Chamados")).StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Não foi possível processar o login. Verifique os dados informados e a configuração HTTPS da ImobAPI.")]
    [InlineData(HttpStatusCode.Unauthorized, "Usuário ou senha incorretos, ou usuário inativo.")]
    [InlineData(HttpStatusCode.TooManyRequests, "Muitas tentativas de login. Aguarde um minuto antes de tentar novamente.")]
    public async Task LoginComErroNaoCriaSessaoNemRepete(HttpStatusCode status, string mensagem)
    {
        var api = new ApiFalsa { LoginStatus = status };
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await Login(client);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(mensagem, html);
        Assert.DoesNotContain("senha-secreta-na-resposta", html);
        Assert.Single(api.Pedidos);
        Assert.Equal((HttpMethod.Post, "/Usuario/Login"), api.Pedidos[0]);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Chamados")).StatusCode);
    }

    [Fact]
    public async Task LoginNaoCriaSessaoComIdInvalidoNoJwt()
    {
        var api = new ApiFalsa { IdJwt = "invalido" };
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = WebUtility.HtmlDecode(await (await Login(client)).Content.ReadAsStringAsync());
        Assert.Contains("Não foi possível identificar o usuário autenticado", html);
        Assert.Equal(2, api.Pedidos.Count);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Chamados")).StatusCode);
    }

    [Fact]
    public async Task LoginMostraFalhaDeConexaoSemDetalhesSensiveis()
    {
        var api = new ApiFalsa { FalhaConexao = true };
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = WebUtility.HtmlDecode(await (await Login(client)).Content.ReadAsStringAsync());
        Assert.Contains("Verifique a conexão e a configuração HTTPS", html);
        Assert.DoesNotContain("detalhe-sensivel-simulado", html);
        Assert.Single(api.Pedidos);
    }

    [Theory]
    [InlineData("Production", "http://api.example/", false)]
    [InlineData("Production", "https://api.example/", true)]
    [InlineData("Development", "http://api.example/", true)]
    public async Task ConfiguracaoExigeHttpsForaDeDesenvolvimento(string ambiente, string url, bool valida)
    {
        using var factory = new FactoryConfiguracao(ambiente, url);
        if (!valida)
        {
            var erro = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
            Assert.Contains("obrigatório usar HTTPS", erro.Message);
            return;
        }
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Login")).StatusCode);
    }

    [Fact]
    public void ClienteDaApiNaoSegueRedirecionamentos()
    {
        using var factory = new FactoryConfiguracao("Production", "https://api.example/");
        using var client = factory.CreateClient();
        HttpMessageHandler handler = factory.Services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(nameof(ImobApiClient));
        while (handler is DelegatingHandler delegating) handler = delegating.InnerHandler!;
        Assert.False(Assert.IsType<HttpClientHandler>(handler).AllowAutoRedirect);
    }

    [Fact]
    public async Task LoginExigeAntiforgery()
    {
        var api = new ApiFalsa();
        using var factory = new Factory(api);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.PostAsync("/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["Login"] = "admin", ["Senha"] = "teste" }));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(api.Pedidos);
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
