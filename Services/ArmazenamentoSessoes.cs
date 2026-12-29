using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;

namespace ImobAdm.Services;

public sealed class ArmazenamentoSessoes(TimeProvider relogio) : ITicketStore, IDisposable
{
    public static readonly TimeSpan LimiteInatividade = TimeSpan.FromMinutes(15);
    private readonly MemoryCache cache = new(new MemoryCacheOptions());

    private sealed class Sessao(AuthenticationTicket ticket, DateTimeOffset agora)
    {
        public AuthenticationTicket Ticket { get; set; } = ticket;
        public DateTimeOffset UltimaAtividade { get; set; } = agora;
        public bool Encerrada { get; set; }
    }

    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var expiracao = ticket.Properties.ExpiresUtc
            ?? throw new InvalidOperationException("A sessão precisa ter uma data de expiração.");
        var chave = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        cache.Set(chave, new Sessao(ticket, relogio.GetUtcNow()), new MemoryCacheEntryOptions
        {
            AbsoluteExpiration = expiracao,
            SlidingExpiration = LimiteInatividade
        });
        return Task.FromResult(chave);
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (!cache.TryGetValue(key, out Sessao? sessao) || sessao is null)
            return Task.FromResult<AuthenticationTicket?>(null);

        lock (sessao)
        {
            var agora = relogio.GetUtcNow();
            if (sessao.Encerrada || agora - sessao.UltimaAtividade >= LimiteInatividade ||
                agora >= sessao.Ticket.Properties.ExpiresUtc)
            {
                sessao.Encerrada = true;
                cache.Remove(key);
                return Task.FromResult<AuthenticationTicket?>(null);
            }
            sessao.UltimaAtividade = agora;
            return Task.FromResult<AuthenticationTicket?>(sessao.Ticket);
        }
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        if (cache.TryGetValue(key, out Sessao? sessao) && sessao is not null)
        {
            lock (sessao)
            {
                if (!sessao.Encerrada)
                    sessao.Ticket = ticket;
            }
        }
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key)
    {
        if (cache.TryGetValue(key, out Sessao? sessao) && sessao is not null)
        {
            lock (sessao)
            {
                sessao.Encerrada = true;
                cache.Remove(key);
            }
        }
        return Task.CompletedTask;
    }

    public void Dispose() => cache.Dispose();
}
