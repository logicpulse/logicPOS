# A raiz dos agentes é este repositório

Os agentes de IA (Claude Code, Cursor, Codex) abrem na raiz deste repositório, não numa pasta de trabalho que o contenha. O que um agente precisa de ler para trabalhar aqui vive no repositório e é versionado; o que fica de fora é pessoal, gerado ou de fornecedor.

O `AGENTS.md` é a única fonte de instruções. O `CLAUDE.md` só o importa. O conteúdo das regras vive em `docs/agents/*.md`; em `.cursor/rules/*.mdc` ficam apenas stubs com o glob e uma referência `@docs/agents/...`, para o Cursor as anexar pelo ficheiro aberto. As skills do projeto vivem em `.claude/skills/`. Specs e issues vivem em `docs/specs/<feature>/`, só texto.

O grafo do graphify é gerado por cada pessoa em `graphify-out/` e não é versionado. O lixo de agentes (capturas, logs, diffs, builds de verificação) vai para `.agents-tmp/`, ignorado. Dados de laboratório, credenciais e preferências pessoais ficam no perfil de cada pessoa. SDK e binários de fornecedores ficam em `../tools`, fora do git.

## Alternativas rejeitadas

- **Abrir os agentes numa pasta acima do repositório**: as regras, o grafo e as specs ficavam fora do git e a equipa não recebia nada.
- **`.mdc` completas, ou só um índice no `AGENTS.md`**: conteúdo em dois sítios, ou o Cursor deixa de anexar a regra pelo ficheiro aberto.
- **Versionar o `graph.json`**: passa os 100 MB por ficheiro do GitHub e muda inteiro a cada build.
- **Specs em `.scratch/`**: parte versionada e parte não, misturadas com builds de gigabytes.
- **Memória do agente como sítio de regras do projeto**: fica presa à máquina; a equipa não a vê.

## Consequências

- `docs/agents/` deixa de estar ignorado; `.scratch/`, `.plan/`, `.agents-tmp/`, `graphify-out/` e `.worktrees/` ficam ignorados.
- As specs que estavam versionadas em `.scratch/` passam para `docs/specs/`.
- As regras pessoais (economia de tokens, preferências de entrevista) e as regras obsoletas (de projetos que já não existem neste repositório) saem do repositório.
- Factos do projeto vão para o `AGENTS.md` ou para `docs/agents/`, não para a memória do agente.
