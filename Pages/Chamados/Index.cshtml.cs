using ImobAdm.Models;
using ImobAdm.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ImobAdm.Pages.Chamados;

[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class IndexModel(ImobApiClient api) : PageModel
{
    public PaginaApi<ChamadoApi>? Resultado { get; private set; }
    public string? Erro { get; private set; }
    public string? Status { get; private set; }
    public string? Tipo { get; private set; }
    public int Pagina { get; private set; }
    public int Tamanho { get; private set; }

    public async Task OnGetAsync(string? status, string? tipo, int pagina = 1, int tamanho = 20, CancellationToken ct = default)
    {
        Status = status; Tipo = tipo; Pagina = pagina; Tamanho = tamanho;
        if (!AdministracaoFormatos.PaginacaoValida(pagina, tamanho)) { Erro = "Paginação inválida: página a partir de 1 e tamanho entre 1 e 100."; return; }
        var url = $"Chamado/ObterTodos?pagina={pagina}&tamanho={tamanho}";
        if (!string.IsNullOrWhiteSpace(status)) url += $"&status={Uri.EscapeDataString(status)}";
        if (!string.IsNullOrWhiteSpace(tipo)) url += $"&tipo={Uri.EscapeDataString(tipo)}";
        try { Resultado = await api.ObterAsync<PaginaApi<ChamadoApi>>(url, ct); }
        catch (ImobApiException ex) { Erro = ex.Message; }
    }
}
