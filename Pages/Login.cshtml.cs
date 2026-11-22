using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ImobAdm.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ImobAdm.Pages;

[AllowAnonymous]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class LoginModel(ImobApiClient api) : PageModel
{
    [BindProperty, Required(ErrorMessage = "Informe o usuário.")]
    public string? Login { get; set; }

    [BindProperty, Required(ErrorMessage = "Informe a senha.")]
    public string? Senha { get; set; }

    public string? Erro { get; set; }
    public string? Aviso { get; set; }

    public IActionResult OnGet(bool expirada = false)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToPage("/Index");
        if (expirada) Aviso = "Sua sessão expirou. Faça login novamente.";
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null, CancellationToken ct = default)
    {
        if (!ModelState.IsValid) return Page();

        try
        {
            var login = Login!.Trim();
            var resultado = await api.LoginAsync(login, Senha!, ct);

            if (!await api.EhAdministradorAsync(resultado.Token, ct))
            {
                Erro = "Acesso restrito a usuários administradores.";
                return Page();
            }

            var usuario = await api.ObterUsuarioPorLoginAsync(login, resultado.Token, ct);
            var expiraEm = resultado.Expiration.ToUniversalTime();

            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, usuario.Login ?? login),
                new("id", usuario.Id.ToString()),
                new("nome", usuario.Nome ?? login),
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));

            var props = new AuthenticationProperties { ExpiresUtc = expiraEm, IsPersistent = false };
            props.StoreTokens([new AuthenticationToken { Name = ImobApiClient.TokenName, Value = resultado.Token }]);

            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, props);

            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
                ? LocalRedirect(returnUrl)
                : RedirectToPage("/Index");
        }
        catch (ImobApiException ex)
        {
            Erro = ex.Message;
            return Page();
        }
    }
}
