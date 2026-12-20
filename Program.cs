using ImobAdm.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

// A rota de login da API recebe credenciais na URL; não registrar URLs nem cabeçalhos desse cliente.
builder.Logging.AddFilter("System.Net.Http.HttpClient.ImobApiClient", LogLevel.None);

var apiBaseUrl = builder.Configuration["ImobApi:BaseUrl"];
if (string.IsNullOrWhiteSpace(apiBaseUrl))
    throw new InvalidOperationException("ImobApi:BaseUrl não configurada.");

builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient<ImobApiClient>(client =>
{
    client.BaseAddress = new Uri(apiBaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.AccessDeniedPath = "/Login";
        options.Cookie.Name = "ImobAdm.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.SlidingExpiration = false;
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

builder.Services.AddRazorPages();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

// O JWT da ImobAPI expirou (ou foi rejeitado): encerra a sessão local e volta ao login.
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (SessaoExpiradaException) when (!context.Response.HasStarted)
    {
        await context.SignOutAsync();
        context.Response.Redirect("/Login?expirada=true");
    }
});

app.MapStaticAssets().AllowAnonymous();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();

public partial class Program;
