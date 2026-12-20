using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ImobAdm.Models;
using ImobAdm.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Chamados = ImobAdm.Pages.Chamados;
using Versoes = ImobAdm.Pages.Versoes;
using Usuarios = ImobAdm.Pages.Usuarios;

namespace ImobAdm.Tests;

public class AdministracaoTests
{
    private sealed class ApiHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> resposta) : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Body, string? Authorization)> Pedidos { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Pedidos.Add((request.Method.Method, request.RequestUri!.PathAndQuery, body, request.Headers.Authorization?.ToString()));
            return resposta(request, body);
        }
    }

    private sealed class AuthService : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            var props = new AuthenticationProperties();
            props.StoreTokens([new AuthenticationToken { Name = ImobApiClient.TokenName, Value = "jwt-teste" }]);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim("id", "1")], "test")), props, "test");
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private sealed class TempProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static (ImobApiClient Api, ApiHandler Handler, DefaultHttpContext Context) Setup(Func<HttpRequestMessage, string?, HttpResponseMessage> response)
    {
        var handler = new ApiHandler(response);
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton<IAuthenticationService, AuthService>().BuildServiceProvider() };
        var api = new ImobApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.example/") }, new HttpContextAccessor { HttpContext = context });
        return (api, handler, context);
    }
    private static T Configurar<T>(T page, HttpContext context) where T : PageModel
    {
        page.PageContext = new PageContext { HttpContext = context };
        page.TempData = new TempDataDictionary(context, new TempProvider());
        return page;
    }

    [Fact]
    public async Task FilaEnviaFiltrosPaginacaoETokenEExibeVazio()
    {
        var (api, handler, ctx) = Setup((_, _) => Json("{\"total\":0,\"pagina\":2,\"tamanho\":10,\"itens\":[]}"));
        var page = Configurar(new Chamados.IndexModel(api), ctx);
        await page.OnGetAsync("Aberto", "RecuperacaoSenha", 2, 10);
        Assert.Empty(page.Resultado!.Itens);
        Assert.Equal(0, page.Resultado.Total);
        var pedido = Assert.Single(handler.Pedidos);
        Assert.Equal("/Chamado/ObterTodos?pagina=2&tamanho=10&status=Aberto&tipo=RecuperacaoSenha", pedido.Path);
        Assert.Equal("Bearer jwt-teste", pedido.Authorization);
    }

    [Theory]
    [InlineData(0, 20)] [InlineData(1, 0)] [InlineData(1, 101)] [InlineData(int.MaxValue, 100)]
    public async Task PaginacaoInvalidaNaoConsultaApi(int pagina, int tamanho)
    {
        var (api, handler, ctx) = Setup((_, _) => Json("{}"));
        var page = Configurar(new Chamados.IndexModel(api), ctx);
        await page.OnGetAsync(null, null, pagina, tamanho);
        Assert.NotNull(page.Erro);
        Assert.Empty(handler.Pedidos);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)] [InlineData(HttpStatusCode.TooManyRequests)] [InlineData(HttpStatusCode.BadRequest)]
    public async Task ErrosDaApiNaoSaoExibidosComoListaVazia(HttpStatusCode status)
    {
        var (api, _, ctx) = Setup((_, _) => Json("{}", status));
        var page = Configurar(new Chamados.IndexModel(api), ctx);
        await page.OnGetAsync(null, null);
        Assert.Null(page.Resultado);
        Assert.NotNull(page.Erro);
    }

    [Fact]
    public async Task NaoAutorizadoExpiraSessao()
    {
        var (api, _, _) = Setup((_, _) => Json("{}", HttpStatusCode.Unauthorized));
        await Assert.ThrowsAsync<SessaoExpiradaException>(() => api.ObterAsync<ChamadoApi>("Chamado/ObterPorId/1"));
    }

    [Fact]
    public async Task FalhaDeConexaoMostraErroSemListaVazia()
    {
        var (api, _, ctx) = Setup((_, _) => throw new HttpRequestException("falha simulada"));
        var page = Configurar(new Chamados.IndexModel(api), ctx);
        await page.OnGetAsync(null, null);
        Assert.Null(page.Resultado);
        Assert.Contains("conectar", page.Erro);
    }

    [Fact]
    public async Task DetalheInexistenteMostraErro()
    {
        var (api, _, ctx) = Setup((req, _) => req.RequestUri!.AbsolutePath.StartsWith("/Repasse/") ? Json("{}") : Json("{}", HttpStatusCode.NotFound));
        var page = Configurar(new Chamados.DetalheModel(api), ctx);
        await page.OnGetAsync(1, default);
        Assert.Null(page.Chamado);
        Assert.Contains("não encontrado", page.Erro);
    }

    [Fact]
    public async Task DetalheNaoEhConsultadoQuandoPerfilAdministrativoFoiRevogado()
    {
        var (api, handler, ctx) = Setup((_, _) => Json("{}", HttpStatusCode.Forbidden));
        var page = Configurar(new Chamados.DetalheModel(api), ctx);
        await page.OnGetAsync(1, default);
        Assert.Null(page.Chamado);
        Assert.NotNull(page.Erro);
        Assert.Equal("/Repasse/PorCobranca/0", Assert.Single(handler.Pedidos).Path);
    }

    [Theory]
    [InlineData("Aberto", true, true, false, true)]
    [InlineData("EmAtendimento", false, true, true, true)]
    [InlineData("Concluido", false, false, false, false)]
    [InlineData("Rejeitado", false, false, false, false)]
    [InlineData("Cancelado", false, false, false, false)]
    [InlineData("NovoStatus", false, false, false, false)]
    public void AcoesRespeitamEstadoDoChamado(string status, bool assumir, bool comentar, bool concluir, bool rejeitar)
    {
        var chamado = new ChamadoApi { Status = status };
        Assert.Equal(assumir, ChamadoAcoes.PodeAssumir(chamado));
        Assert.Equal(comentar, ChamadoAcoes.PodeComentar(chamado));
        Assert.Equal(concluir, ChamadoAcoes.PodeEncerrarComo(chamado, "Concluido"));
        Assert.Equal(rejeitar, ChamadoAcoes.PodeEncerrarComo(chamado, "Rejeitado"));
        Assert.Equal(rejeitar, ChamadoAcoes.PodeEncerrarComo(chamado, "Cancelado"));
        chamado.DataEncerramentoUtc = DateTimeOffset.UtcNow;
        Assert.False(ChamadoAcoes.PodeComentar(chamado));
        Assert.False(ChamadoAcoes.PodeAssumir(chamado));
        Assert.False(ChamadoAcoes.PodeEncerrarComo(chamado, "Concluido"));
    }

    [Fact]
    public async Task ConflitoNaoRepeteAcaoERedirecionaParaDetalhe()
    {
        var (api, handler, ctx) = Setup((_, _) => Json("{}", HttpStatusCode.Conflict));
        var page = Configurar(new Chamados.DetalheModel(api), ctx);
        var versao = Guid.NewGuid();
        var result = Assert.IsType<RedirectToPageResult>(await page.OnPostAssumirAsync(3, versao, default));
        Assert.Equal(3, result.RouteValues!["id"]);
        Assert.Contains("recarregados", page.TempData["Erro"]!.ToString());
        var pedido = Assert.Single(handler.Pedidos);
        Assert.Equal("/Chamado/3/Assumir", pedido.Path);
        Assert.Equal(versao, JsonDocument.Parse(pedido.Body!).RootElement.GetProperty("versao").GetGuid());
    }

    [Fact]
    public async Task ComentarioInternoEnviaVersaoENaoSolicitaUsuario()
    {
        var (api, handler, ctx) = Setup((_, _) => Json("{}"));
        var page = Configurar(new Chamados.DetalheModel(api), ctx);
        var versao = Guid.NewGuid();
        await page.OnPostComentarioAsync(7, versao, "Conferência realizada", true, default);
        var pedido = Assert.Single(handler.Pedidos);
        Assert.Equal("/Chamado/7/Comentarios", pedido.Path);
        using var doc = JsonDocument.Parse(pedido.Body!);
        Assert.True(doc.RootElement.GetProperty("interno").GetBoolean());
        Assert.Equal(versao, doc.RootElement.GetProperty("versao").GetGuid());
    }

    [Theory]
    [InlineData("Rejeitado")] [InlineData("Cancelado")]
    public async Task EncerramentoExigeMotivo(string status)
    {
        var (api, handler, ctx) = Setup((_, _) => Json("{}"));
        var page = Configurar(new Chamados.DetalheModel(api), ctx);
        await page.OnPostStatusAsync(4, Guid.NewGuid(), status, " ", default);
        Assert.Empty(handler.Pedidos);
        Assert.NotNull(page.TempData["Erro"]);
    }

    [Fact]
    public async Task ConclusaoNaoChamaOperacaoDeUsuario()
    {
        var (api, handler, ctx) = Setup((_, _) => Json("{}"));
        var page = Configurar(new Chamados.DetalheModel(api), ctx);
        await page.OnPostStatusAsync(4, Guid.NewGuid(), "Concluido", "Atendido", default);
        var pedido = Assert.Single(handler.Pedidos);
        Assert.Equal("/Chamado/4/AlterarStatus", pedido.Path);
        Assert.Equal("Concluido", JsonDocument.Parse(pedido.Body!).RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public void DataSemIndicacaoDeFusoEhInterpretadaComoUtc()
    {
        var chamado = JsonSerializer.Deserialize<ChamadoApi>("{\"DataCriacaoUtc\":\"2026-01-02T03:04:05\",\"DataEncerramentoUtc\":\"2026-01-02T03:04:05\"}")!;
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), chamado.DataCriacaoUtc);
        Assert.Equal(chamado.DataCriacaoUtc, chamado.DataEncerramentoUtc);
    }

    [Theory]
    [InlineData("1.2.3", true)] [InlineData("0.2147483647.0", true)] [InlineData("1.02.3", false)]
    [InlineData("2147483648.0.0", false)] [InlineData("1.2", false)] [InlineData("1.2.3.4", false)] [InlineData(" 1.2.3", false)]
    public void ValidaNumeroDaVersao(string numero, bool valido) => Assert.Equal(valido, Versoes.IndexModel.NumeroValido(numero));

    [Fact]
    public async Task PublicacaoEReversaoExigemConfirmacaoEPublicamSemApagar()
    {
        var (api, handler, ctx) = Setup((_, _) => Json("{}", HttpStatusCode.Created));
        var page = Configurar(new Versoes.IndexModel(api), ctx);
        await page.OnPostPublicarAsync("1.2.0", "", false, default);
        Assert.Empty(handler.Pedidos);
        await page.OnPostPublicarAsync("1.2.0", "primeira", true, default);
        await page.OnPostPublicarAsync("1.3.0", null, true, default);
        await page.OnPostPublicarAsync("1.2.0", "reversão", true, default);
        Assert.Equal(3, handler.Pedidos.Count);
        Assert.All(handler.Pedidos, p => Assert.Equal(("POST", "/VersaoImob/Publicar"), (p.Method, p.Path)));
        Assert.Equal("1.2.0", JsonDocument.Parse(handler.Pedidos[2].Body!).RootElement.GetProperty("numero").GetString());
    }

    [Fact]
    public async Task SemVersaoAtualEHistoricoVazioNaoSaoErros()
    {
        var (api, handler, ctx) = Setup((req, _) => req.RequestUri!.AbsolutePath.EndsWith("Atual")
            ? Json("{}", HttpStatusCode.NotFound) : Json("{\"total\":0,\"pagina\":1,\"tamanho\":20,\"itens\":[]}"));
        var page = Configurar(new Versoes.IndexModel(api), ctx);
        await page.OnGetAsync();
        Assert.Null(page.Atual); Assert.Null(page.ErroAtual); Assert.Empty(page.Historico!.Itens);
        Assert.Equal(2, handler.Pedidos.Count);
    }

    [Fact]
    public async Task SenhaUsaCamposAtuaisERecusaFormularioDesatualizado()
    {
        var (api, handler, ctx) = Setup((req, _) => req.Method == HttpMethod.Get
            ? Json("[{\"id\":5,\"nome\":\"Nome Atual\",\"login\":\"novo\",\"ativo\":true}]") : Json("{}"));
        var page = Configurar(new Usuarios.IndexModel(api), ctx);
        await page.OnPostEditarAsync(5, "Nome Antigo", "antigo", "SenhaForte1!", true, default);
        Assert.Single(handler.Pedidos);
        Assert.NotNull(page.TempData["Erro"]);
        await page.OnPostEditarAsync(5, "Nome Atual", "novo", "SenhaForte1!", true, default);
        Assert.Equal(3, handler.Pedidos.Count);
        using var doc = JsonDocument.Parse(handler.Pedidos[2].Body!);
        Assert.Equal("Nome Atual", doc.RootElement.GetProperty("nome").GetString());
        Assert.Equal("novo", doc.RootElement.GetProperty("login").GetString());
        Assert.True(doc.RootElement.GetProperty("ativo").GetBoolean());
    }
}
