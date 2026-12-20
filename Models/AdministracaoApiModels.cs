using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ImobAdm.Models;

public sealed class DataUtcConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && DateTimeOffset.TryParse(reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var data)
            ? data : throw new JsonException("Data UTC inválida.");

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToUniversalTime());
}

public sealed class PaginaApi<T>
{
    public int Total { get; set; }
    public int Pagina { get; set; }
    public int Tamanho { get; set; }
    public List<T> Itens { get; set; } = [];
}

public sealed class ChamadoApi
{
    public int Id { get; set; }
    public string? Tipo { get; set; }
    public string? Status { get; set; }
    public string? NomeSolicitante { get; set; }
    public string? EmailSolicitante { get; set; }
    public string? TelefoneSolicitante { get; set; }
    public string? LoginSolicitado { get; set; }
    public int? TipoUsuarioSolicitadoId { get; set; }
    public int? SolicitanteUsuarioId { get; set; }
    public int? ResponsavelUsuarioId { get; set; }
    public string? Descricao { get; set; }
    [JsonConverter(typeof(DataUtcConverter))] public DateTimeOffset DataCriacaoUtc { get; set; }
    [JsonConverter(typeof(DataUtcConverter))] public DateTimeOffset DataAtualizacaoUtc { get; set; }
    [JsonConverter(typeof(DataUtcConverter))] public DateTimeOffset? DataEncerramentoUtc { get; set; }
    public Guid Versao { get; set; }
    public List<ChamadoHistoricoApi> Historico { get; set; } = [];
}

public sealed class ChamadoHistoricoApi
{
    public string? TipoEvento { get; set; }
    public string? StatusAnterior { get; set; }
    public string? StatusNovo { get; set; }
    public int? AutorUsuarioId { get; set; }
    public string? Descricao { get; set; }
    public bool Interno { get; set; }
    [JsonConverter(typeof(DataUtcConverter))] public DateTimeOffset DataCriacaoUtc { get; set; }
}

public sealed class VersaoImobApi
{
    public int Id { get; set; }
    public string? Numero { get; set; }
    public string? Observacoes { get; set; }
    [JsonConverter(typeof(DataUtcConverter))] public DateTimeOffset DataPublicacaoUtc { get; set; }
    public int CadastradorUsuarioId { get; set; }
}

public sealed class VersaoAtualApi
{
    public string? Versao { get; set; }
    public string? Observacoes { get; set; }
    [JsonConverter(typeof(DataUtcConverter))] public DateTimeOffset DataPublicacaoUtc { get; set; }
}

public static class AdministracaoFormatos
{
    public static bool PaginacaoValida(int pagina, int tamanho) =>
        pagina >= 1 && tamanho is >= 1 and <= 100 && (long)(pagina - 1) * tamanho <= int.MaxValue;

    public static string Data(DateTimeOffset? data) => data.HasValue ? data.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "—";
}

public static class ChamadoAcoes
{
    public static bool PodeAssumir(ChamadoApi chamado) => chamado.DataEncerramentoUtc is null && chamado.Status == "Aberto";
    public static bool PodeComentar(ChamadoApi chamado) => chamado.DataEncerramentoUtc is null && chamado.Status is "Aberto" or "EmAtendimento";
    public static bool PodeEncerrarComo(ChamadoApi chamado, string status) => PodeComentar(chamado) &&
        (status is "Rejeitado" or "Cancelado" || status == "Concluido" && chamado.Status == "EmAtendimento");
}
