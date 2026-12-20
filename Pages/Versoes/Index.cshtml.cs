using System.Net;
using System.Text.RegularExpressions;
using ImobAdm.Models;
using ImobAdm.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ImobAdm.Pages.Versoes;

[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class IndexModel(ImobApiClient api) : PageModel
{
    public PaginaApi<VersaoImobApi>? Historico { get; private set; }
    public VersaoAtualApi? Atual { get; private set; }
    public string? ErroAtual { get; private set; }
    public string? ErroHistorico { get; private set; }
    public int Pagina { get; private set; }
    public int Tamanho { get; private set; }

    public async Task OnGetAsync(int pagina = 1, int tamanho = 20, CancellationToken ct = default)
    {
        Pagina = pagina; Tamanho = tamanho;
        if (!AdministracaoFormatos.PaginacaoValida(pagina, tamanho)) { ErroHistorico = "Paginação inválida: página a partir de 1 e tamanho entre 1 e 100."; return; }
        try { Atual = await api.ObterAsync<VersaoAtualApi>("VersaoImob/Atual", ct); }
        catch (ImobApiException ex) when (ex.Status == HttpStatusCode.NotFound) { }
        catch (ImobApiException ex) { ErroAtual = ex.Message; }
        try { Historico = await api.ObterAsync<PaginaApi<VersaoImobApi>>($"VersaoImob/Historico?pagina={pagina}&tamanho={tamanho}", ct); }
        catch (ImobApiException ex) { ErroHistorico = ex.Message; }
    }

    public async Task<IActionResult> OnPostPublicarAsync(string? numero, string? observacoes, bool confirmar, CancellationToken ct)
    {
        if (!confirmar) return Voltar("Confirme explicitamente a publicação ou reversão.");
        if (!NumeroValido(numero)) return Voltar("Informe major.minor.patch numérico, sem zeros à esquerda; cada componente deve caber em inteiro de 32 bits.");
        if (observacoes?.Length > 2000) return Voltar("As observações devem ter no máximo 2000 caracteres.");
        try
        {
            await api.EnviarAsync(HttpMethod.Post, "VersaoImob/Publicar", new { numero, observacoes }, ct);
            TempData["Sucesso"] = "Versão publicada e definida como atual.";
        }
        catch (ImobApiException ex) { return Voltar(ex.Message); }
        return RedirectToPage();
    }

    public static bool NumeroValido(string? numero) => numero is not null && numero.Length <= 32 &&
        Regex.IsMatch(numero, @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z") &&
        numero.Split('.').All(parte => int.TryParse(parte, out _));

    private IActionResult Voltar(string erro) { TempData["Erro"] = erro; return RedirectToPage(); }
}
