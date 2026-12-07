# Instruções para agentes de IA: LogicPOS

## Onde trabalhar

- Abrir os agentes (Claude Code, Cursor, Codex) na raiz deste repositório. Todos os caminhos aqui citados são relativos a ela. Ver `docs/adr/0004-raiz-dos-agentes.md`.
- Este ficheiro é a fonte única de instruções. O `CLAUDE.md` só o importa; as `.cursor/rules/*.mdc` são stubs que apontam para `docs/agents/`.
- Specs e issues: `docs/specs/<feature>/` (só texto, versionado). Ver `docs/agents/issue-tracker.md`.
- Ficheiros temporários de agentes (capturas, logs, diffs, builds de verificação, relatórios) vão para `.agents-tmp/`, que está ignorado. Nunca para a raiz, `.scratch/` ou pastas soltas.
- Skills do projeto: `.claude/skills/<nome>/SKILL.md`. Noutros agentes, ler o `SKILL.md` diretamente.
- Grafo do graphify: `graphify-out/`, gerado por cada pessoa e não versionado (o `graph.json` passa o limite de 100 MB do GitHub).
- SDK, PDF e binários de fornecedores ficam em `../tools`, fora do git.
- Solução: `LogicPOS.sln`, na raiz.
- Dados de laboratório, IPs, credenciais e preferências pessoais ficam no perfil de cada pessoa (`~/.claude`), nunca aqui.
- Repositório público e open source: nunca acrescentar conteúdo de certificação fiscal, comunicação com autoridades tributárias, certificados, segredos nem specs de produtos fechados.

## O que é

- **LogicPOS.App** / **LogicPOS.Core**: desktop Avalonia (**net10.0**). Arranque em `LogicPOS.Core/AppComposition.cs`.
- **LogicPOS.Desktop**: o executável (assembly `logicpos`). `LogicPOS.App` é uma biblioteca.
- Plugin fiscal opcional: `plugins\*Plugin.dll` ao lado da app, carregado por `LogicPOS.Core/Fiscal/FiscalModuleLoader.cs` através do contrato `IFiscalModule`. Sem plugin, a app usa `NullFiscalModule` e não imprime marcas fiscais.
- **LogicPOS.Globalization**: textos em **RESX**; manter as culturas alinhadas quando se muda um texto.
- Modelo de dados e persistência: `src/` (Domain, Application, Persistence, Migrators por provider).
- Configuração: `appsettings.json` de `LogicPOS.Desktop` (há uma cópia com as mesmas chaves em `LogicPOS.App`), só base de dados direta.

## Regras

1. **Diffs mínimos**: mudar só o que a tarefa pede; não refatorar código alheio nem apagar comentários.
2. **Seguir o estilo existente**: nomes, classes parciais, organização de pastas.
3. **Nunca alterar ficheiros `appsettings*.json`** nem commitar passwords, connection strings, URL de serviços ou tokens.
4. **Nada de fluxos, passos ou labels fixos no código**: tornar configurável por templates e parâmetros.
5. **Ícones**: usar só ícones que já existem na aplicação; nunca inventar nem acrescentar novos sem pedido.
6. **Ficheiros em UTF-8 com BOM.**
7. **Git**: ver `docs/agents/git.md` (commit, push e merge só quando pedido).

## Comandos

```powershell
dotnet build LogicPOS.sln -c Debug
dotnet test tests/LogicPOS.Core.Tests/LogicPOS.Core.Tests.csproj -c Debug
dotnet run --project LogicPOS.Desktop -c Debug
```

## Onde procurar

| Tarefa | Local |
|---|---|
| Arranque Avalonia | `LogicPOS.Core/AppComposition.cs` |
| Plugin fiscal (contrato e carregamento) | `LogicPOS.Core/Fiscal/` |
| PDF | `LogicPOS.Core/FrontOffice/Pdf/DocumentModel.cs` |
| Janelas | `LogicPOS.App` |
| Modelo de dados | `src/` |
| Glossário e decisões | `GLOSSARY.md`, `docs/adr/` |

## Regras por área

Ler a regra antes de mexer na área:

| Área | Regra |
|---|---|
| App Avalonia: módulos, onde pôr código, build, testes, paridade, versão e publicação | `docs/agents/avalonia.md` |
| Git: commits, push, merges | `docs/agents/git.md` |
| Documentação de domínio (glossário, ADR) | `docs/agents/domain.md` |
| Issue tracker local (`docs/specs/`) | `docs/agents/issue-tracker.md` |
| Labels de triagem | `docs/agents/triage-labels.md` |

## Agent skills

### Issue tracker

Markdown local versionado em `docs/specs/<feature>/`. Ver `docs/agents/issue-tracker.md`.

### Triage labels

Cinco papéis, cada label igual ao nome: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. Ver `docs/agents/triage-labels.md`.

### Domain docs

Contexto único: `GLOSSARY.md` na raiz e `docs/adr/`. Ver `docs/agents/domain.md`.
