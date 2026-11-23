# ImobAdm

Painel administrativo (ASP.NET Core Razor Pages, .NET 10) auxiliar ao **Imob**. Gerencia usuários e os cadastros auxiliares (TipoFoto, TipoContrato etc.) consumindo exclusivamente a **ImobAPI**; não acessa banco de dados.

## Autenticação

- O login chama `GET Usuario/Login` da ImobAPI e guarda o JWT num cookie de autenticação (criptografado, `HttpOnly`) com a mesma validade do token.
- Só administradores entram: após o login, o app consulta `Repasse/PorCobranca/0` (restrita a administradores na API, mesma verificação do Imob). `403` bloqueia o acesso.
- Se a API devolver `401` (token expirado), a sessão local é encerrada e o usuário volta ao login.

## Configuração

`appsettings.json` → `ImobApi:BaseUrl` (padrão `https://localhost:7251/`). Em outros ambientes use a variável `ImobApi__BaseUrl`.

## Funcionalidades

- **Usuários**: listar, pesquisar, criar, editar (nome, login, senha, ativo) e inativar.
- **Cadastros**: Tipos de Usuário, Cliente, Imóvel, Contrato e Cobrança, Finalidades, Intenções, Modalidades e Objetos de Contrato, Tipos de Foto. As ações disponíveis são configuradas em `Models/ImobApiModels.cs`.
- A edição e a inativação de tipos de foto requerem os endpoints `PUT TipoFoto/Atualizar/{id}` e `PUT TipoFoto/Inativar/{id}` da ImobAPI. A listagem retorna apenas registros ativos.

## Executar

Suba a ImobAPI e execute `dotnet run` (perfil `https`, `https://localhost:7138`).
