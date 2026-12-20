using System.Security.Claims;
using ImobAdm.Models;
using ImobAdm.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ImobAdm.Pages.Usuarios;

public class IndexModel(ImobApiClient api) : PageModel
{
    public List<UsuarioApi> Usuarios { get; private set; } = [];
    public List<CatalogoItem> Tipos { get; private set; } = [];
    public int UsuarioLogadoId => int.TryParse(User.FindFirstValue("id"), out var id) ? id : 0;

    public async Task OnGetAsync(CancellationToken ct)
    {
        try
        {
            Usuarios = (await api.ListarAsync<UsuarioApi>("Usuario/ObterTodos", ct)).OrderBy(u => u.Nome).ToList();
            Tipos = await api.ListarAsync<CatalogoItem>("TipoUsuario/ObterTodos", ct);
        }
        catch (ImobApiException ex)
        {
            TempData["Erro"] = ex.Message;
        }
    }

    public async Task<IActionResult> OnPostCriarAsync(int tipoId, string? nome, string? login, string? email, string? senha, CancellationToken ct)
    {
        if (tipoId <= 0) return Voltar(erro: "Selecione o tipo de usuário.");
        if (string.IsNullOrWhiteSpace(nome) || string.IsNullOrWhiteSpace(login)) return Voltar(erro: "Informe nome e login.");
        if (!string.IsNullOrWhiteSpace(email) && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            return Voltar(erro: "E-mail inválido.");
        if (ValidarSenha(senha) is { } erroSenha) return Voltar(erro: erroSenha);

        var corpo = new { tipo = new { id = tipoId }, nome = nome.Trim(), login = login.Trim(), email = email?.Trim() ?? "", senha };
        return await Executar(() => api.EnviarAsync(HttpMethod.Post, "Usuario/Criar", corpo, ct), "Usuário criado com sucesso.");
    }

    public async Task<IActionResult> OnPostEditarAsync(int id, string? nome, string? login, string? senha, bool ativo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(nome) || string.IsNullOrWhiteSpace(login)) return Voltar(erro: "Informe nome e login.");
        if (!string.IsNullOrEmpty(senha) && ValidarSenha(senha) is { } erroSenha) return Voltar(erro: erroSenha);
        if (!ativo && id == UsuarioLogadoId) return Voltar(erro: "Você não pode inativar o seu próprio usuário.");

        if (!string.IsNullOrEmpty(senha))
        {
            try
            {
                var atual = (await api.ListarAsync<UsuarioApi>("Usuario/ObterTodos", ct)).SingleOrDefault(u => u.Id == id);
                if (atual is null) return Voltar(erro: "Usuário não encontrado.");
                if (string.IsNullOrWhiteSpace(atual.Nome) || string.IsNullOrWhiteSpace(atual.Login))
                    return Voltar(erro: "Dados atuais do usuário inválidos. A senha não foi alterada.");
                if (atual.Nome != nome.Trim() || atual.Login != login.Trim() || atual.Ativo != ativo)
                    return Voltar(erro: "Os dados atuais diferem do formulário. Atualize a listagem e altere nome, login ou situação separadamente da senha.");
                var troca = new { nome = atual.Nome, login = atual.Login, ativo = atual.Ativo, senha };
                await api.EnviarAsync(HttpMethod.Put, $"Usuario/Atualizar/{id}", troca, ct);
                return Voltar(sucesso: "Senha atualizada. Entregue-a por canal confiável fora do chamado.");
            }
            catch (ImobApiException ex) { return Voltar(erro: ex.Message); }
        }

        var corpo = new { nome = nome.Trim(), login = login.Trim(), ativo };
        return await Executar(() => api.EnviarAsync(HttpMethod.Put, $"Usuario/Atualizar/{id}", corpo, ct), "Usuário atualizado com sucesso.");
    }

    public async Task<IActionResult> OnPostInativarAsync(int id, CancellationToken ct)
    {
        if (id == UsuarioLogadoId) return Voltar(erro: "Você não pode inativar o seu próprio usuário.");
        return await Executar(() => api.EnviarAsync(HttpMethod.Put, $"Usuario/InativarUsuario/{id}", null, ct), "Usuário inativado com sucesso.");
    }

    // Espelha as regras do UsuarioController da ImobAPI para falhar antes da requisição.
    private static string? ValidarSenha(string? senha)
    {
        if (string.IsNullOrEmpty(senha) || senha.Length is < 8 or > 20)
            return "A senha deve ter de 8 a 20 caracteres.";
        if (!senha.Any(char.IsUpper)) return "A senha deve conter pelo menos uma letra maiúscula.";
        if (!senha.Any(char.IsLower)) return "A senha deve conter pelo menos uma letra minúscula.";
        if (!senha.Any(char.IsDigit)) return "A senha deve conter pelo menos um número.";
        if (!senha.Any(c => !char.IsLetterOrDigit(c))) return "A senha deve conter pelo menos um caractere especial.";
        return null;
    }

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
        return RedirectToPage();
    }
}
