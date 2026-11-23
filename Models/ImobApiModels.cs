namespace ImobAdm.Models;

public sealed record LoginResultado(string Token, DateTime Expiration, string? Tipo);

public sealed class UsuarioApi
{
    public int Id { get; set; }
    public string? Nome { get; set; }
    public string? Login { get; set; }
    public string? Email { get; set; }
    public bool Ativo { get; set; }
    public DateTime DataCadastro { get; set; }
    public DateTime? DataAtualizacao { get; set; }
    public DateTime? DataInativacao { get; set; }
}

public sealed class CatalogoItem
{
    public int Id { get; set; }
    public string? Nome { get; set; }
    public bool Ativo { get; set; }
    public DateTime? DataCadastro { get; set; }
    public DateTime? DataAtualizacao { get; set; }
    public DateTime? DataInativacao { get; set; }
}

public sealed record CatalogoDefinicao(
    string Slug,
    string Titulo,
    string Singular,
    string Listar,
    string Criar,
    string? Atualizar = null,
    string? Inativar = null,
    bool ListaInativos = false);

public static class Catalogos
{
    // Rotas conforme os controllers da ImobAPI; cada cadastro expõe um conjunto diferente de ações.
    public static readonly IReadOnlyList<CatalogoDefinicao> Todos =
    [
        new("tipos-usuario", "Tipos de Usuário", "tipo de usuário", "TipoUsuario/ObterTodos", "TipoUsuario/Criar", "TipoUsuario/Atualizar/{id}", "TipoUsuario/Inativar/{id}"),
        new("tipos-cliente", "Tipos de Cliente", "tipo de cliente", "TipoCliente/ListarTipos", "TipoCliente/CriarTipo", "TipoCliente/AtualizarTipo/{id}", "TipoCliente/InativarTipo/{id}"),
        new("tipos-imovel", "Tipos de Imóvel", "tipo de imóvel", "TipoImovel/ObterTodos", "TipoImovel/Criar", "TipoImovel/Atualizar/{id}", "TipoImovel/Inativar/{id}"),
        new("finalidades", "Finalidades", "finalidade", "Finalidade/ObterTodos", "Finalidade/Criar", null, "Finalidade/Inativar/{id}", ListaInativos: true),
        new("intencoes", "Intenções", "intenção", "Intencao/ObterTodas", "Intencao/Criar", "Intencao/Atualizar/{id}", "Intencao/Inativar/{id}"),
        new("tipos-contrato", "Tipos de Contrato", "tipo de contrato", "TipoContrato/ObterTodos", "TipoContrato/Criar", "TipoContrato/Atualizar/{id}", "TipoContrato/Inativar/{id}"),
        new("modalidades-contrato", "Modalidades de Contrato", "modalidade de contrato", "ModalidadeContrato/ObterTodos", "ModalidadeContrato/Criar", "ModalidadeContrato/Atualizar/{id}", "ModalidadeContrato/Inativar/{id}"),
        new("objetos-contrato", "Objetos de Contrato", "objeto de contrato", "ObjetoContrato/ObterTodos", "ObjetoContrato/Criar", "ObjetoContrato/Atualizar/{id}", "ObjetoContrato/Inativar/{id}"),
        new("tipos-cobranca", "Tipos de Cobrança", "tipo de cobrança", "TipoCobranca/ListarTipos", "TipoCobranca/CriarTipo", "TipoCobranca/AtualizarTipo/{id}", "TipoCobranca/InativarTipo/{id}"),
        new("tipos-foto", "Tipos de Foto", "tipo de foto", "TipoFoto/ObterTodos", "TipoFoto/Criar", "TipoFoto/Atualizar/{id}", "TipoFoto/Inativar/{id}"),
    ];

    public static CatalogoDefinicao? Obter(string? slug) =>
        Todos.FirstOrDefault(c => string.Equals(c.Slug, slug, StringComparison.OrdinalIgnoreCase));
}
