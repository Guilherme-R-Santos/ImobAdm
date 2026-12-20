using System.Net;
using ImobAdm.Models;
using ImobAdm.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ImobAdm.Pages.Chamados;

[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class DetalheModel(ImobApiClient api) : PageModel
{
    public ChamadoApi? Chamado { get; private set; }
    public string? Erro { get; private set; }

    public async Task OnGetAsync(int id, CancellationToken ct)
    {
        try
        {
            // O detalhe da API também é acessível ao solicitante; esta área é exclusiva de administradores.
            if (!await api.EhAdministradorNaSessaoAsync(ct)) { Erro = "Você não tem permissão para esta operação."; return; }
            Chamado = await api.ObterAsync<ChamadoApi>($"Chamado/ObterPorId/{id}", ct);
        }
        catch (ImobApiException ex) { Erro = ex.Message; }
    }

    public Task<IActionResult> OnPostAssumirAsync(int id, Guid versao, CancellationToken ct) =>
        Executar(id, versao, "Assumir", new { versao }, ct);

    public Task<IActionResult> OnPostStatusAsync(int id, Guid versao, string? status, string? descricao, CancellationToken ct)
    {
        if (status is not ("Concluido" or "Rejeitado" or "Cancelado")) return ErroVoltar(id, "Status inválido.");
        if (status is "Rejeitado" or "Cancelado" && string.IsNullOrWhiteSpace(descricao)) return ErroVoltar(id, "Informe o motivo da rejeição ou do cancelamento.");
        if (descricao?.Length > 2000) return ErroVoltar(id, "A descrição deve ter no máximo 2000 caracteres.");
        return Executar(id, versao, "AlterarStatus", new { versao, status, descricao }, ct);
    }

    public Task<IActionResult> OnPostComentarioAsync(int id, Guid versao, string? descricao, bool interno, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(descricao) || descricao.Length > 2000) return ErroVoltar(id, "Informe um comentário de até 2000 caracteres.");
        return Executar(id, versao, "Comentarios", new { versao, descricao, interno }, ct);
    }

    private async Task<IActionResult> Executar(int id, Guid versao, string acao, object corpo, CancellationToken ct)
    {
        if (id <= 0 || versao == Guid.Empty) return await ErroVoltar(id, "Identificação ou versão do chamado inválida.");
        try
        {
            await api.EnviarAsync(HttpMethod.Post, $"Chamado/{id}/{acao}", corpo, ct);
            TempData["Sucesso"] = "Chamado atualizado. Nenhuma operação de usuário foi executada.";
        }
        catch (ImobApiException ex)
        {
            TempData["Erro"] = ex.Status == HttpStatusCode.Conflict
                ? "O chamado foi alterado ou a operação não é mais válida. Os dados foram recarregados; confira antes de tentar novamente."
                : ex.Message;
        }
        return RedirectToPage(new { id });
    }

    private Task<IActionResult> ErroVoltar(int id, string erro)
    {
        TempData["Erro"] = erro;
        return Task.FromResult<IActionResult>(RedirectToPage(new { id }));
    }
}
