using System.Net;
using ImobAdm.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// Não registrar URLs, cabeçalhos ou corpos das chamadas autenticadas à API.
builder.Logging.AddFilter("System.Net.Http.HttpClient.ImobApiClient", LogLevel.None);

static Uri ObterEnderecoApi(IConfiguration configuracao, IHostEnvironment ambiente)
{
    var apiBaseUrl = configuracao["ImobApi:BaseUrl"];
    if (string.IsNullOrWhiteSpace(apiBaseUrl))
        throw new InvalidOperationException("ImobApi:BaseUrl não configurada.");
    if (!Uri.TryCreate(apiBaseUrl.TrimEnd('/') + "/", UriKind.Absolute, out var apiUri) ||
        (apiUri.Scheme != Uri.UriSchemeHttps && (apiUri.Scheme != Uri.UriSchemeHttp || !ambiente.IsDevelopment())) ||
        !string.IsNullOrEmpty(apiUri.UserInfo) || !string.IsNullOrEmpty(apiUri.Query) || !string.IsNullOrEmpty(apiUri.Fragment))
        throw new InvalidOperationException("ImobApi:BaseUrl inválida; fora do desenvolvimento é obrigatório usar HTTPS, sem credenciais, consulta ou fragmento na URL.");
    return apiUri;
}

// Confia apenas nos proxies explicitamente configurados em ProxyReverso:ProxiesConfiaveis (ex.: gateway do Docker).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();

    var proxies = builder.Configuration["ProxyReverso:ProxiesConfiaveis"];
    if (!string.IsNullOrWhiteSpace(proxies))
    {
        foreach (var item in proxies.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(item, out var ip))
                options.KnownProxies.Add(ip);
        }
    }
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ArmazenamentoSessoes>();
builder.Services.AddHttpClient<ImobApiClient>((services, client) =>
{
    client.BaseAddress = ObterEnderecoApi(services.GetRequiredService<IConfiguration>(), services.GetRequiredService<IHostEnvironment>());
    client.Timeout = TimeSpan.FromSeconds(30);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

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

builder.Services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
    .Configure<ArmazenamentoSessoes>((options, sessoes) => options.SessionStore = sessoes);

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

builder.Services.AddRazorPages();

var app = builder.Build();
_ = ObterEnderecoApi(app.Configuration, app.Environment);

app.UseForwardedHeaders();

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