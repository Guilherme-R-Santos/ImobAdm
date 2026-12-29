# ImobAdm

Painel administrativo (ASP.NET Core Razor Pages, .NET 10) auxiliar ao **Imob**. Gerencia usuários e os cadastros auxiliares (TipoFoto, TipoContrato etc.) consumindo exclusivamente a **ImobAPI**; não acessa banco de dados.

## Autenticação

- O login chama `POST Usuario/Login` com login e senha em JSON. O JWT fica em memória no servidor; o navegador recebe um cookie de sessão protegido e `HttpOnly`, que identifica a sessão. Não há repetição automática de tentativas.
- A sessão termina após 15 minutos sem requisições autenticadas, ao expirar o token da API ou quando a aplicação reinicia. A atividade não prolonga a validade do token. Ao sair, a sessão no servidor também é removida.
- As sessões são locais ao processo: reinícios e reciclagens exigem novo login. Em ambientes com múltiplas instâncias, as requisições de cada sessão precisam permanecer na mesma instância; ao trocar de instância, o usuário precisará entrar novamente.
- Só administradores entram: após o login, o app consulta `Repasse/PorCobranca/0` (restrita a administradores na API, mesma verificação do Imob). `403` bloqueia o acesso.
- Se a API devolver `401` (token expirado), a sessão local é encerrada e o usuário volta ao login. A API limita o login a cinco tentativas por IP por minuto, por instância; em caso de `429`, aguarde antes de tentar novamente.

## Configuração

Configure `ImobApi:BaseUrl` em `appsettings.json` ou pela variável `ImobApi__BaseUrl`. Em desenvolvimento, HTTP e HTTPS são aceitos; nos demais ambientes a URL da API deve usar HTTPS. Redirecionamentos da API não são seguidos automaticamente.

## Funcionalidades

- **Usuários**: listar, pesquisar, criar, editar (nome, login, senha, ativo) e inativar. Na troca administrativa de senha, os demais campos são consultados novamente e não devem ser alterados na mesma operação; a API não oferece concorrência para impedir mudanças simultâneas entre essa consulta e o PUT.
- **Chamados**: fila paginada, detalhes, histórico e tratamento com controle de versão. Informações do solicitante não são prova de identidade: confirme identidade e autorização por canal confiável. Não registre senhas em chamados. Operações de usuário são separadas e não ocorrem ao concluir; compartilhe senhas por canal confiável externo.
- **Versões do Imob**: publicação confirmada, versão atual e histórico paginado. Para reverter, publique novamente uma versão anterior; a publicação mais recente por ID é a atual. A atualização é manual mediante suporte, e observações não definem a mensagem do aplicativo.
- Datas UTC das novas áreas são apresentadas no fuso local do servidor.
- **Cadastros**: Tipos de Usuário, Cliente, Imóvel, Contrato e Cobrança, Finalidades, Intenções, Modalidades e Objetos de Contrato, Tipos de Foto. As ações disponíveis são configuradas em `Models/ImobApiModels.cs`.
- A edição e a inativação de tipos de foto requerem os endpoints `PUT TipoFoto/Atualizar/{id}` e `PUT TipoFoto/Inativar/{id}` da ImobAPI. A listagem retorna apenas registros ativos.

## Executar

Suba a ImobAPI e execute `dotnet run` (perfil `https`, `https://localhost:7138`).

## Testes

Execute `dotnet test tests\ImobAdm.Tests\ImobAdm.Tests.csproj`. Os testes de integração usam uma ImobAPI simulada, sem acesso ao banco.
