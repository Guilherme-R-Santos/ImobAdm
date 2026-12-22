using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ImobAdm.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.IdentityModel.Tokens;

namespace ImobAdm.Services;

public class ImobApiException(string message, HttpStatusCode? status = null, Exception? inner = null)
    : Exception(message, inner)
{
    public HttpStatusCode? Status { get; } = status;
}

public sealed class SessaoExpiradaException() : Exception("Sessão expirada. Faça login novamente.");

public sealed class ImobApiClient(HttpClient http, IHttpContextAccessor accessor)
{
    public const string TokenName = "access_token";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<LoginResultado> LoginAsync(string login, string senha, CancellationToken ct = default)
    {
        using var resp = await EnviarAsync(HttpMethod.Post, "Usuario/Login", new { login, senha }, null, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var mensagem = resp.StatusCode switch
            {
                HttpStatusCode.BadRequest => "Não foi possível processar o login. Verifique os dados informados e a configuração HTTPS da ImobAPI.",
                HttpStatusCode.Unauthorized => "Usuário ou senha incorretos, ou usuário inativo.",
                HttpStatusCode.TooManyRequests => "Muitas tentativas de login. Aguarde um minuto antes de tentar novamente.",
                _ => "Não foi possível autenticar na ImobAPI. Tente novamente mais tarde."
            };
            throw new ImobApiException(mensagem, resp.StatusCode);
        }
        try
        {
            var resultado = await resp.Content.ReadFromJsonAsync<LoginResultado>(Json, ct);
            if (resultado is null || string.IsNullOrWhiteSpace(resultado.Token))
                throw new ImobApiException("Resposta de autenticação inválida da ImobAPI.");
            return resultado;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new ImobApiException("Resposta de autenticação inválida da ImobAPI.");
        }
    }

    public async Task<UsuarioApi> ObterUsuarioAutenticadoAsync(string token, CancellationToken ct = default)
    {
        // A sonda de administrador deve validar o JWT na API antes de usar sua claim de identidade.
        int id;
        try
        {
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
            var ids = jwt.Claims.Where(c => c.Type == "id").Select(c => c.Value).ToList();
            if (ids.Count != 1 || !int.TryParse(ids[0], out id) || id <= 0)
                throw new ImobApiException("Não foi possível identificar o usuário autenticado.");
        }
        catch (Exception ex) when (ex is ArgumentException or SecurityTokenException)
        {
            throw new ImobApiException("Não foi possível identificar o usuário autenticado.");
        }
        using var resp = await EnviarAsync(HttpMethod.Get, $"Usuario/ObterPorId/{id}", null, token, ct);
        GarantirSucessoAutenticacao(resp);
        try
        {
            var usuario = await resp.Content.ReadFromJsonAsync<UsuarioApi>(Json, ct);
            if (usuario is null || usuario.Id != id || !usuario.Ativo)
                throw new ImobApiException("Não foi possível obter os dados do usuário autenticado.");
            return usuario;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new ImobApiException("Não foi possível obter os dados do usuário autenticado.");
        }
    }

    // A API só informa o perfil via 403 nas rotas restritas; reaproveita a sonda de administrador usada pelo Imob.
    public async Task<bool> EhAdministradorAsync(string token, CancellationToken ct = default)
    {
        using var resp = await EnviarAsync(HttpMethod.Get, "Repasse/PorCobranca/0", null, token, ct);
        if (resp.StatusCode == HttpStatusCode.OK) return true;
        if (resp.StatusCode == HttpStatusCode.Forbidden) return false;
        GarantirSucessoAutenticacao(resp);
        return false;
    }

    private static void GarantirSucessoAutenticacao(HttpResponseMessage resp)
    {
        if (resp.IsSuccessStatusCode) return;
        var mensagem = resp.StatusCode == HttpStatusCode.TooManyRequests
            ? "Muitas solicitações. Aguarde antes de tentar novamente."
            : "Não foi possível confirmar os dados da sessão na ImobAPI.";
        throw new ImobApiException(mensagem, resp.StatusCode);
    }

    public async Task<bool> EhAdministradorNaSessaoAsync(CancellationToken ct = default)
    {
        using var resp = await EnviarComSessaoAsync(HttpMethod.Get, "Repasse/PorCobranca/0", null, ct);
        if (resp.StatusCode == HttpStatusCode.Forbidden) return false;
        await GarantirSucessoAsync(resp, ct);
        return resp.StatusCode == HttpStatusCode.OK;
    }

    public async Task<List<T>> ListarAsync<T>(string url, CancellationToken ct = default)
    {
        using var resp = await EnviarComSessaoAsync(HttpMethod.Get, url, null, ct);
        await GarantirSucessoAsync(resp, ct);
        return await resp.Content.ReadFromJsonAsync<List<T>>(Json, ct) ?? [];
    }

    public async Task EnviarAsync(HttpMethod method, string url, object? body = null, CancellationToken ct = default)
    {
        using var resp = await EnviarComSessaoAsync(method, url, body, ct);
        await GarantirSucessoAsync(resp, ct);
    }

    public async Task<T> ObterAsync<T>(string url, CancellationToken ct = default)
    {
        using var resp = await EnviarComSessaoAsync(HttpMethod.Get, url, null, ct);
        await GarantirSucessoAsync(resp, ct);
        try
        {
            return await resp.Content.ReadFromJsonAsync<T>(Json, ct)
                ?? throw new ImobApiException("Resposta inválida da ImobAPI.");
        }
        catch (JsonException ex)
        {
            throw new ImobApiException("Resposta inválida da ImobAPI.", null, ex);
        }
    }

    private async Task<HttpResponseMessage> EnviarComSessaoAsync(HttpMethod method, string url, object? body, CancellationToken ct)
    {
        var context = accessor.HttpContext ?? throw new InvalidOperationException("Sem contexto HTTP.");
        var token = await context.GetTokenAsync(TokenName);
        if (string.IsNullOrEmpty(token)) throw new SessaoExpiradaException();
        var resp = await EnviarAsync(method, url, body, token, ct);
        if (resp.StatusCode == HttpStatusCode.Unauthorized)
        {
            resp.Dispose();
            throw new SessaoExpiradaException();
        }
        return resp;
    }

    private async Task<HttpResponseMessage> EnviarAsync(HttpMethod method, string url, object? body, string? token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url);
        if (!string.IsNullOrEmpty(token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) req.Content = JsonContent.Create(body, options: Json);
        try
        {
            return await http.SendAsync(req, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new ImobApiException("Não foi possível conectar à ImobAPI. Verifique a conexão e a configuração HTTPS.");
        }
    }

    private static async Task GarantirSucessoAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;
        var corpo = (await resp.Content.ReadAsStringAsync(ct)).Trim();
        throw new ImobApiException(MensagemDeErro(resp.StatusCode, corpo), resp.StatusCode);
    }

    private static string MensagemDeErro(HttpStatusCode status, string corpo)
    {
        if (status == HttpStatusCode.Forbidden) return "Você não tem permissão para esta operação.";
        if (status == HttpStatusCode.Unauthorized) return "Sessão não autorizada. Faça login novamente.";
        if (status == HttpStatusCode.TooManyRequests) return "Muitas solicitações. Aguarde e tente novamente.";
        if (status == HttpStatusCode.NotFound) return "Registro não encontrado.";
        if (status == HttpStatusCode.Conflict) return "Os dados estão em conflito. Atualize e tente novamente.";
        if ((int)status >= 500) return "A ImobAPI retornou um erro interno. Tente novamente.";
        if (corpo.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(corpo);
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("errors", out var erros) && erros.ValueKind == JsonValueKind.Object)
                {
                    var mensagens = erros.EnumerateObject()
                        .Where(p => p.Value.ValueKind == JsonValueKind.Array)
                        .SelectMany(p => p.Value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()))
                        .Where(m => !string.IsNullOrWhiteSpace(m));
                    var texto = string.Join(" ", mensagens);
                    if (texto.Length > 0) return texto;
                }
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("title", out var titulo) && titulo.ValueKind == JsonValueKind.String && titulo.GetString() is { Length: > 0 } t) return t;
            }
            catch (JsonException)
            {
            }
            return status == HttpStatusCode.BadRequest ? "Dados inválidos. Confira as informações enviadas." : $"Erro HTTP {(int)status} da ImobAPI.";
        }
        var limpo = corpo.Trim('"');
        if (limpo.Length > 0 && limpo.Length <= 300) return limpo;
        return status == HttpStatusCode.BadRequest ? "Dados inválidos. Confira as informações enviadas." : $"Erro HTTP {(int)status} da ImobAPI.";
    }
}
