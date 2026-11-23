using System.Security.Claims;
using ImobAdm.Models;
using ImobAdm.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ImobAdm.Pages.Cadastros;

public class IndexModel(ImobApiClient api) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Slug { get; set; }

    public CatalogoDefinicao Definicao { get; private set; } = null!;
    public List<CatalogoItem> Itens { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!Carregar()) return NotFound();
        try
        {
            Itens = (await api.ListarAsync<CatalogoItem>(Definicao.Listar, ct)).OrderBy(i => i.Nome).ToList();
        }
        catch (ImobApiException ex)
        {
            TempData["Erro"] = ex.Message;
        }
        return Page();
    }

    public async Task<IActionResult> OnPostCriarAsync(string? nome, CancellationToken ct)
    {
        if (!Carregar()) return NotFound();
        if (!NomeValido(nome)) return Voltar(erro: "Informe um nome de até 100 caracteres.");
        if (!int.TryParse(User.FindFirstValue("id"), out var cadastradorId)) return Voltar(erro: "Não foi possível identificar o usuário logado.");

        // Algumas rotas da API não preenchem Ativo/DataCadastro (ex.: Finalidade); enviamos sempre.
        var corpo = new { nome = nome!.Trim(), ativo = true, dataCadastro = DateTime.Now, cadastrador = new { id = cadastradorId } };
        return await Executar(() => api.EnviarAsync(HttpMethod.Post, Definicao.Criar, corpo, ct), "Registro criado com sucesso.");
    }

    public async Task<IActionResult> OnPostEditarAsync(int id, string? nome, CancellationToken ct)
    {
        if (!Carregar()) return NotFound();
        if (Definicao.Atualizar is null) return BadRequest();
        if (!NomeValido(nome)) return Voltar(erro: "Informe um nome de até 100 caracteres.");

        // TipoUsuario/Atualizar copia o Ativo do corpo, então ele precisa ir como true.
        var corpo = new { nome = nome!.Trim(), ativo = true };
        return await Executar(() => api.EnviarAsync(HttpMethod.Put, Definicao.Atualizar.Replace("{id}", id.ToString()), corpo, ct), "Registro atualizado com sucesso.");
    }

    public async Task<IActionResult> OnPostInativarAsync(int id, CancellationToken ct)
    {
        if (!Carregar()) return NotFound();
        if (Definicao.Inativar is null) return BadRequest();
        return await Executar(() => api.EnviarAsync(HttpMethod.Put, Definicao.Inativar.Replace("{id}", id.ToString()), null, ct), "Registro inativado com sucesso.");
    }

    private bool Carregar()
    {
        var definicao = Catalogos.Obter(Slug);
        if (definicao is null) return false;
        Definicao = definicao;
        return true;
    }

    private static bool NomeValido(string? nome) => !string.IsNullOrWhiteSpace(nome) && nome.Trim().Length <= 100;

    private async Task<IActionResult> Executar(Func<Task> acao, string sucesso)
    {
        try
        {
            await acao();
            return Voltar(sucesso: sucesso);
        }
        catch (ImobApiException ex)
        {
            return Voltar(erro: ex.Message);
        }
    }

    private IActionResult Voltar(string? sucesso = null, string? erro = null)
    {
        if (sucesso is not null) TempData["Sucesso"] = sucesso;
        if (erro is not null) TempData["Erro"] = erro;
        return RedirectToPage(new { slug = Definicao.Slug });
    }
}
