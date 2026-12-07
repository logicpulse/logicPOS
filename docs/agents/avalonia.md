# App Avalonia (`LogicPOS.sln`)

Requer o SDK **.NET 10**. As camadas de `src/` ainda são `net9.0`; a app é `net10.0`.

## Módulos

| Projeto | TFM | Responsabilidade |
|---|---|---|
| `LogicPOS.Desktop` | net10.0 | Executável (assembly `logicpos`). `Program.cs` regista CP860 (obrigatório para ESC/POS e display de cliente), trata `--smoke` e liga `AppComposition.Configure`. Copia `db_seeds/**` para o output |
| `LogicPOS.App` (`logicpos.csproj`) | net10.0 | Biblioteca de UI: `Views/`, `Hardware/`, `Themes/`, `Styles.axaml`, `Assets/`. Bindings compilados por omissão |
| `LogicPOS.Core` | net10.0 | Arranque (`AppComposition.cs`, `DatabaseStartup.cs`), `BackOffice/`, `FrontOffice/` (com `Pdf/`), `Fiscal/`, `Finance/`, `Updates/`, `UiCulture`, `UiCaption`, … |
| `src/LogicPOS.Domain` | net9.0 | Entidades, enums, erros, value objects; sem dependências |
| `src/LogicPOS.Application` | net9.0 | Casos de uso (`Features/`) |
| `src/LogicPOS.Shared` | net9.0 | Extensões e features partilhadas |
| `src/Persistence/LogicPOS.Persistence` | net9.0 | `LogicPOSDbContext`, configurações EF, DI por provider, `Seeding/`, `DataFixes/` |
| `src/Persistence/Migrators/*.{SQLite,MySQL,SQLServer,PostgreSQL}` | net9.0 | Uma assembly de migrações por motor |
| `tests/LogicPOS.Core.Tests` | net10.0 | xUnit; vê `internal` de App, Core, Application, Persistence, Domain |
| `tests/LogicPOS.Core.Tests.FiscalPlugin` | net10.0 | Plugin fiscal de exemplo (`SampleFiscalPlugin`) |
| `tools/SoftwareProducerVerifier` | net9.0 | Utilitário de dev/ops, fora da solução |

`LogicPOS.Globalization` (csproj antigo, fora da solução) guarda os `.resx`; a app embute-os por glob (`logicpos.csproj`, `Resx*.resx`). `Directory.Build.props` fixa `SQLitePCLRaw.lib.e_sqlite3` (CVE-2025-6965): manter.

## Onde pôr código

| Quero… | Onde |
|---|---|
| Janela, vista ou diálogo | `LogicPOS.App/Views/<Nome>.axaml` + `.axaml.cs` (`*Window`, `*View`, `*Wizard`); estilos em `Styles.axaml` e `Themes/` |
| Hardware (impressoras, scanner, display) | `LogicPOS.App/Hardware/` |
| Serviço sem UI | `LogicPOS.Core/{BackOffice,FrontOffice,Finance,…}`; registar na DI de `AppComposition.cs` com `AddSingleton<Impl>()` + `AddSingleton<IIface>(p => p.GetRequiredService<Impl>())` |
| Caso de uso | `src/LogicPOS.Application/Features/` |
| Entidade | `src/LogicPOS.Domain/Entities/` + configuração em `src/Persistence/LogicPOS.Persistence/Entities/` + migração nos 4 motores |
| Seed | `db_seeds/` e `src/Persistence/LogicPOS.Persistence/Seeding/` |
| Texto | `.resx` em `LogicPOS.Globalization/Localization/`; textos PT escritos em código/XAML precisam do par EN em `LogicPOS.Core/UiCaption.cs`; menu lateral em `LogicPOS.App/AppText.cs` |
| PDF | `LogicPOS.Core/FrontOffice/Pdf/*Model.cs`, `A4DocumentPdf.cs`, `ThermalTicketPdf.cs`; térmica ESC/POS em `FrontOffice/EscPosTicketPrinter.cs` e `LogicPOS.App/Hardware/Thermal*.cs` |
| Regra por país (PT/AO) | `LogicPOS.Core/FiscalFeatures.cs`; o país vem da chave `Country` e escolhe `db_seeds/<país>` |
| Plugin fiscal | Fora deste repo. Contrato `LogicPOS.Core/Fiscal/IFiscalModule.cs`; exemplo em `tests/LogicPOS.Core.Tests.FiscalPlugin` |

### Arranque e plugin fiscal

- `AppComposition.Configure` exige `appsettings.json` ao lado do exe, força `DatabaseSettings:UseCloud=false`, resolve `SeedPath`, aplica `Culture`, regista a DI e chama `DatabaseStartup.EnsureDatabase`. Erros vão para `StartupError`.
- **Não cria ano fiscal nem séries automaticamente** (`AppComposition.cs`).
- `FiscalModuleLoader` procura `plugins/*Plugin.dll` (ordem alfabética) e depois `LogicPOS.Fiscal.dll`; chama `AddFiscal(IServiceCollection)` ou regista um `IFiscalModule` com construtor sem parâmetros. Sem plugin regista `NullFiscalModule` e a app emite sem marcas fiscais.

## Comandos

```powershell
dotnet build LogicPOS.sln -c Debug
dotnet test tests/LogicPOS.Core.Tests/LogicPOS.Core.Tests.csproj -c Debug
dotnet run --project LogicPOS.Desktop -c Debug
```

- Smoke: `logicpos.exe --smoke` corre `BackOfficeSmoke.RunAsync`, escreve `smoke-crud.log` e sai com 0 se o relatório começar por «SMOKE OK».
- Testes que chamam `AppComposition.Configure` vão na coleção `AppComposition` (sem paralelismo); os que mexem na cultura na `UiCultureCollection`.
- Migrações EF: não há instruções escritas. Só o PostgreSQL tem `IDesignTimeDbContextFactory` (`Migrators.PostgreSQL/LogicPOSDbContextFactory.cs`, com `Npgsql.EnableLegacyTimestampBehavior` igual ao runtime). As migrações mais recentes estão escritas à mão (`[DbContext]` + `[Migration]`, sem `.Designer.cs`). Correm no arranque por `DatabaseStartup.EnsureDatabase`.

## Paridade

- **Migrações nos 4 motores**: cada migração nova existe em SQLite, MySQL, SQL Server e PostgreSQL e atualiza os 4 snapshots, com tipos de coluna próprios de cada motor. O PostgreSQL começa num `Initial` consolidado (`20261023113207`).
- **Correções de seeds**: migrações `FixSeedTexts*` e `FixClear*` existem nos 4 motores e partilham código em `LogicPOS.Persistence/DataFixes/`; testes em `tests/LogicPOS.Core.Tests/Seeds/`.
- **Seeds** (`db_seeds/`): raiz comum; por país `pt/`, `ao/`, `mz/` (mesmos ficheiros; só `pt/` tem `postalstreets.json`); por módulo `modules/<módulo>/` com 11 ficheiros iguais. Um módulo novo leva os 11. Testes de consistência: `SeedDuplicateTokenTests`, `RequiredSeedLoadTests`, `DemoSeedTextTests`, `LeiPtFiscalMarkGuidTests`.
- **RESX**: base + `en-GB`, `en-US`, `es-ES`, `fr-FR`, `pt-AO`, `pt-BR`, `pt-MZ`, `pt-PT` (cada um com `.Designer.cs`). Chave nova: constante em `ResourceNames.cs` + `<data>` em todos os `.resx`. `de-DE`/`de-CH` existem em disco mas estão fora do csproj e do `LocalizedString`; não lhes acrescentar sem decisão.
- **Textos PT no código**: par EN em `UiCaption.cs` (testes `UiCaptionTests`, `UiCultureTests`, `SidebarMenuTextTests`).
- **Plugin vs sem plugin**: cada ponto fiscal novo tem comportamento com `NullFiscalModule` (testes `PublicEditionStartupTests`, `FiscalFeaturesTests`, `FiscalMarksPrintTests`).
- **Dois `appsettings.json`** (`LogicPOS.Desktop` e `LogicPOS.App`) com as mesmas chaves (`Country`, `Culture`, `DatabaseSettings:*`, `LogicPOS:Scanner:*`); o usado é o do Desktop. Não os alterar.
- **Versão duplicada** em `LogicPOS.Desktop.csproj` e `LogicPOS.App/logicpos.csproj`: mudar as duas.
- Países: AGT só Angola; comunicação AT só Portugal (`FiscalFeatures.cs`).

## Regras

- Ver `AGENTS.md` (diffs mínimos, appsettings, ícones, nada de fluxos fixos, UTF-8 com BOM).
- **Não fazer glob de `Themes` em `AvaloniaResource`** (`logicpos.csproj`): duplicar `GlassButton.axaml` rebenta o `Main`. `AvaloniaResource` só para `Assets/**`.
- A comunicação com a AT (webservice, certificados, séries) não pertence a este repo (`LogicPOS.Core.csproj`).
- `FiscalCountry` não serve para moradas; validar NIF nos caminhos de gravação, não ao materializar.
- O atualizador nunca substitui definições locais nem ficheiros de base de dados (`ApplicationUpdater.cs`).
- PDF imprime 1:1 a partir do DPI de render; documentos impressos não mostram valores negativos (Despacho 8632/2014).
- Desktop nunca edge-to-edge (margens mínimas de `PortraitChrome`); grelha de artigos do POS sempre com 4 colunas.
- A faixa de edição de desenvolvimento nunca aparece em canal `retail` (`DevEditionBanner.cs`).
- Código postal só de Portugal via API pública sem chave (`docs/adr/0001`); não usar `postallocalities.json`, `postalstreets.json` nem a tabela `PostalLocalities`.
- Regras de produto: `GLOSSARY.md` (FT só se liquida com recibo; nota de crédito sempre a partir do documento de origem, com motivo; SQLite fica na pasta raiz).

## UI e ícones

- Avalonia 12 com `FluentTheme`, DataGrid Fluent e `Styles.axaml` (`App.axaml`); SVG via `Svg.Controls.Skia.Avalonia`; fonte Montserrat (`Assets/Fonts`).
- Recursos em `LogicPOS.App/Assets/**` (`avares://LogicPOS.App/Assets/...`); imagens em `Assets/Images/{Articles,BackOffice/Menu,Branding,Dashboard,Dialogs,Documents,Flags,Listing,Login,Notifications,OperationModes,Other,Pdf,Pos}`.
- **Só ícones que já existem.** Catálogos a reutilizar:
  - `Views/BackOfficePageIcons.cs`: título de página do back office → `BackOffice/Menu/menu_*.svg` (o mesmo da barra lateral).
  - `Views/DialogTitleIcons.cs`: `Create` (`Listing/botao_novo_w.svg`), `Edit` (`Documents/botao_editar_w.svg`), `Info/Question/Warning/Error` (`Dialogs/icon_pos_dialog_*_window.png`). Diálogos de erro e aviso usam estes.
  - `Views/CustomerFieldIcons.cs`: ícones dos campos de cliente.
  - Sufixos observados: `_b` escuro/azul, `_w` branco, `_g` cinzento.
- Temas: `Themes/GlassButton.axaml`, `Themes/DashboardPalette.axaml`, `GlassButtonTheme.cs`; chrome de diálogos FO em `Views/FoDialogChrome.cs`. Bindings compilados: declarar `x:DataType`.
- Arranque: `StartupLoadingWindow` → (primeira execução) `EditionSetupWindow`, `FirstUserSetupWindow` → `LoginShellWindow`.
- Layout: `UiViewport.cs` (1920×1080 e 1080×1920), `PortraitChrome.cs`, `PosLayout.cs`, `TouchKeyboard.cs`, `TouchFields.cs`. Feedback curto com `Toast.cs`.
- Listagem e edição genérica: `Views/EntityListing.axaml.cs` (+ `EntityListing.BulkEdit.cs`).

## Versão e publicação

- Versão em `LogicPOS.Desktop.csproj` e `LogicPOS.App/logicpos.csproj` (ambos com `IncludeSourceRevisionInInformationalVersion=false`). Lida em runtime por `AssemblyInformationalVersionAttribute`; o sufixo `+retail` desliga a faixa de desenvolvimento.
- Changelog: `docs/changelogs.txt` (`#<versão> <dd Mês aaaa>` + linhas `- …`, mais recente no topo).
- Publicar a edição pública: `dotnet publish LogicPOS.Desktop -c Release -r win-x64 --self-contained true`, com `-p:Version`, `AssemblyVersion`/`FileVersion` (`<v>.0`) e `InformationalVersion` (`<v>+<canal>`). Copiar `db_seeds` e `application.ico`. Para Linux, `SkiaSharp.NativeAssets.Linux` já está fixado no Desktop.
- `publish.ps1` e `Pack-AvaloniaUpdateZip.ps1` dependem de projetos fora deste repo: não servem para a edição pública tal como estão. O zip de atualização nunca leva `appsettings*`.
- Assinatura de código: nenhuma neste repo. Ícone do exe: `LogicPOS.App/Assets/application.ico`.
- Licença: GPLv3.
