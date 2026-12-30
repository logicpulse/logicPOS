using System.Globalization;
using System.Reflection;
using System.Text;
using LogicPOS.Application.Features.Finance.Documents;
using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;
using LogicPOS.Application.Features.System;
using LogicPOS.Application.Features.System.Users;
using LogicPOS.Core;
using LogicPOS.Core.Authentication;
using LogicPOS.Core.Fiscal;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Core.Finance.Postal;
using LogicPOS.Core.Licensing;
using LogicPOS.Domain.Entities;
using LogicPOS.Domain.Entities.Finance.Calculations;
using LogicPOS.Domain.Entities.Common;
using LogicPOS.Domain.Services;
using LogicPOS.Domain.ValueObjects;
using LogicPOS.Persistence.Database;
using LogicPOS.Persistence.Entities.Finance.Countries.PostalLocalities;
using LogicPOS.Persistence.Interceptors;
using LogicPOS.Persistence.Services.DemoData;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.BackOffice;

public sealed class BackOfficeListingService : IBackOfficeListingService
{
    private const int RowLimit = 500;

    private static readonly string[] Hidden =
    [
        "Id", "CreatedAt", "CreatedBy", "CreatedWhere", "UpdatedAt", "UpdatedBy", "UpdatedWhere",
        "DeletedAt", "IsDeleted", "Hash", "Hash4Code", "HashControl", "Password", "AccessPin",
        "AccessPassword", "ExternalDocument", "QrCode", "ButtonImage", "BaseConsumption", "BaseOffers",
        "PVPOffers", "Remarks",
        // Place: exist on entity / DB but GTK DialogConfigurationPlace never shows them
        "TypeSubtotal", "AccountType", "OrderPrintMode"
    ];

    private static readonly Dictionary<string, string> Headers = new(StringComparer.Ordinal)
    {
        ["Code"] = "Código",
        ["Designation"] = "Designação",
        ["Name"] = "Nome",
        ["Notes"] = "Notas",
        ["Ord"] = "Ordem",
        ["Order"] = "Ordem",
        ["Value"] = "Valor",
        ["FiscalNumber"] = "NIF",
        ["Email"] = "Email",
        ["Phone"] = "Telefone",
        ["MobilePhone"] = "Telemóvel",
        ["Barcode"] = "Código de barras",
        ["BarcodeLabelPrintModel"] = "Modelo etiqueta código barras",
        ["AssociatedPrinterId"] = "Impressora de etiquetas",
        ["Quantity"] = "Quantidade",
        ["Token"] = "Parâmetro",
        ["Acronym"] = "Acrónimo",
        ["Year"] = "Ano",
        ["Status"] = "Estado",
        ["Amount"] = "Valor",
        ["IsRead"] = "Lida",
        ["Message"] = "Mensagem",
        ["Description"] = "Descrição",
        ["Date"] = "Data",
        ["NextNumber"] = "Próximo número",
        ["HardwareId"] = "Hardware ID",
        ["IsDefault"] = "Predefinido",
        ["Favorite"] = "Favorito",
        ["Discount"] = "Desconto",
        ["Price1"] = "Preço 1",
        ["Price2"] = "Preço 2",
        ["Price3"] = "Preço 3",
        ["Price4"] = "Preço 4",
        ["Price5"] = "Preço 5",
        ["Address"] = "Morada",
        ["City"] = "Cidade",
        ["ZipCode"] = "Código-Postal",
        ["Street"] = "Rua",
        ["Locality"] = "Localidade",
        ["RefNo"] = "Número",
        ["Number"] = "Número",
        ["Type"] = "Tipo",
        ["TotalFinal"] = "Total",
        ["Paid"] = "Pago",
        ["Customer"] = "Cliente",
        ["Documents"] = "Documentos",
        ["Debt"] = "Em dívida",
        ["File"] = "Ficheiro",
        ["Size"] = "Tamanho",
        ["Path"] = "Caminho",
        ["Login"] = "Login",
        ["Pin"] = "PIN",
        ["PortalPassword"] = "Palavra-passe do portal",
        ["PortalPasswordConfirm"] = "Confirmar palavra-passe do portal",
        ["Month"] = "Mês",
        ["Day"] = "Dia",
        ["Fixed"] = "Fixo",
        ["ResourceString"] = "Descrição",
        ["StartDate"] = "Início",
        ["EndDate"] = "Fim",
        ["TaxCode"] = "Código imposto",
        ["TaxType"] = "Tipo imposto",
        ["CountryRegion"] = "Região",
        ["ReasonCode"] = "Motivo",
        ["Supplier"] = "Fornecedor",
        ["CardNumber"] = "Número do Cartão de Cliente",
        ["CardCredit"] = "Crédito do cartão",
        ["CardMode"] = "Modo do cartão",
        ["WebSite"] = "Página",
        ["Fax"] = "Fax",
        ["BirthDate"] = "Data de Nascimento",
        ["DiscountType"] = "Tipo de desconto",
        ["HasPrice"] = "Tem preço",
        ["Commission"] = "Comissão",
        ["ThermalPrinter"] = "Impressora Térmica",
        ["UpdatedAt"] = "Atualizado em",
        ["CreatedAt"] = "Criado em",
        ["DateOfContract"] = "Data de contrato",
        ["PasswordReset"] = "Repor palavra-passe",
        ["Residence"] = "Residência",
        ["DocumentNumber"] = "Número do Doc.",
        // Lookups / FKs — GTK Resx (pt-PT)
        ["CustomerTypeId"] = "Tipo de clientes",
        ["DiscountGroupId"] = "Grupo de desconto",
        ["PriceTypeId"] = "Tipo de Preço",
        ["CountryId"] = "País",
        ["CommissionGroupId"] = "Grupo de comissão",
        ["ProfileId"] = "Perfil",
        ["TerminalId"] = "Posto de Trabalho",
        ["FiscalYearId"] = "Ano fiscal",
        ["DocumentTypeId"] = "Tipo de documento",
        ["PrinterTypeId"] = "Tipos de impressoras",
        ["PrinterId"] = "Impressora",
        ["PlaceId"] = "Locais",
        ["MovementTypeId"] = "Tipo de Movimento",
        ["CustomerId"] = "Cliente",
        ["SupplierId"] = "Fornecedor",
        ["ArticleId"] = "Artigo",
        ["WarehouseId"] = "Armazém",
        ["PaymentConditionId"] = "Condições de Pagamento",
        ["PaymentMethodId"] = "Método de Pagamento",
        ["UnitMeasureId"] = "Unidade de medida",
        ["CurrencyId"] = "Moeda",
        ["UserId"] = "Utilizador",
        ["FamilyId"] = "Família",
        ["SubfamilyId"] = "Subfamília",
        ["TypeId"] = "Tipo de artigo",
        ["ClassId"] = "Classe do artigo",
        ["VatOnTableId"] = "Imposto na mesa",
        ["VatDirectSellingId"] = "Imposto venda direta",
        ["VatExemptionReasonId"] = "Motivo de isenção de IVA",
        ["VatRateId"] = "Taxa",
        // Article extras
        ["CodeDealer"] = "Código Fornecedor",
        ["IsComposed"] = "Artigo composto",
        ["UseWeighingBalance"] = "Usar Balança",
        ["UniqueArticles"] = "Artigos únicos",
        ["Disabled"] = "Inativo",
        ["PriceWithVat"] = "Preço com imposto",
        ["PVPVariable"] = "Preço variável",
        ["ChildArticleId"] = "Artigo associado",
        ["ChildQuantity"] = "Quantidade",
        ["ButtonLabel"] = "Etiqueta do botão",
        ["ButtonImage"] = "Imagem",
        ["SerialNotice"] = "Números de série",
        ["IsSdrPackaging"] = "Embalagem Volta",
        ["IsTicketing"] = "Artigo de parque / ticketing",
        // Remaining BO table fields — GTK Resx (pt-PT) only
        ["AccessCardNumber"] = "Número do cartão de acesso",
        ["BaudRate"] = "Bits por Segundo",
        ["DataBits"] = "Bits de Dados",
        ["Parity"] = "Paridade",
        ["PortName"] = "Porta",
        ["StopBits"] = "Bits de Paragem",
        ["COMPort"] = "Porta",
        ["NetworkName"] = "Network Share ou Parâmetros porta Usb",
        ["Code2"] = "Código do país",
        ["Code3"] = "Código do País (3 Caracteres)",
        ["Capital"] = "Capital",
        ["MinimumStock"] = "Stock mínimo",
        ["DefaultQuantity"] = "Quantidade por defeito",
        ["SerialNumber"] = "Número de série",
        ["WorkInStock"] = "Trabalha nos Stocks",
        ["Entity"] = "Entidade",
        ["CurrencyCode"] = "Código da Moeda",
        ["Language"] = "Idioma",
        ["Tare"] = "Tara",
        ["Weight"] = "Peso",
        ["PrintCopies"] = "Cópias",
        ["Credit"] = "Crédito",
        ["WarehouseLocationId"] = "Localização",
        ["ButtonIcon"] = "Ícone do botão",
        ["SeriesForEachTerminal"] = "Séries independentes por cada terminal",
        ["NumberRangeBegin"] = "Limite inferior",
        ["NumberRangeEnd"] = "Limite superior",
        ["ATDocCodeValidationSeries"] = "Código de validação AT",
        ["AtValidationCode"] = "Código de validação AT",
        ["CharactersPerLine"] = "Nº caracteres por linha",
        ["ThermalCutCommand"] = "Comando de Corte",
        ["ThermalEncoding"] = "Encoding",
        ["ThermalImageCompanyLogo"] = "Ficheiro de Imagem de Logotipo",
        ["ThermalMaxCharsPerLineNormal"] = "Máximo de Caracteres por Linha Letra Normal",
        ["ThermalMaxCharsPerLineNormalBold"] = "Máximo de Caracteres por Linha Letra Negrito",
        ["ThermalMaxCharsPerLineSmall"] = "Máximo de Caracteres por Linha Letra Pequena",
        ["ThermalOpenDrawerValueM"] = "Abertura Gaveta Comm. M",
        ["ThermalOpenDrawerValueT1"] = "Abertura Gaveta Comm. T1",
        ["ThermalOpenDrawerValueT2"] = "Abertura Gaveta Comm. T2",
        ["ThermalPrintLogo"] = "Imprimir Imagem de Logotipo",
        ["ThermalPrinterId"] = "Impressora Térmica",
        ["PoleDisplayId"] = "Display de Cliente",
        ["WeighingMachineId"] = "Balanças",
        ["BarcodeReaderId"] = "Leitor de Código de Barras",
        ["CardReaderId"] = "Leitor de Cartões",
        ["ReaderSizes"] = "Tamanhos Válidos do Leitor",
        ["AssignedSeating"] = "Assentos atribuídos",
        ["Locations"] = "Localizações",
        ["ExchangeRate"] = "Câmbio",
        ["Symbol"] = "Símbolo",
        ["TimerInterval"] = "Intervalo do Leitor (ms)",
        ["FrontOfficeScreen"] = "Ecrã de venda",
        ["EndPoint"] = "EndPoint",
        ["GoToStandByInSeconds"] = "Entra em Suspensão (Seg.)",
        ["PrintRequestConfirmation"] = "Pergunta se deseja imprimir o documento",
        ["PrintOpenDrawer"] = "Abrir Gaveta",
        ["FiscalNumberRegex"] = "Expressão Regular Número Fiscal",
        ["ZipCodeRegex"] = "Expressão Regular Código Postal",
        ["ZipCpde"] = "Código-Postal",
        ["ClosedAt"] = "Data de fecho",
        ["MeasurementUnitId"] = "Unidade de medida",
        ["SizeUnitId"] = "Unidade de tamanho",
        ["Payments"] = "Pagamentos",
        ["WithholdingTaxAmount"] = "Imposto retido na fonte",
        ["TypeSubtotal"] = "SubT.",
        ["CodeTable"] = "CodeTable",
        ["StandByLine1"] = "StandBy Linha #1",
        ["StandByLine2"] = "StandBy Linha #2",
        // Editor captions that would otherwise show the raw property name
        ["EnumValue"] = "Número do preço",
        ["AcronymLastSerie"] = "Última série do acrónimo",
        ["CreditDebit"] = "Crédito/Débito",
        ["PrintRequestMotive"] = "Pedir motivo ao imprimir",
        ["WayBill"] = "Documento de transporte",
        ["WsAtDocument"] = "Comunicar à AT",
        ["SaftAuditFile"] = "Incluir no SAF-T",
        ["SaftDocumentType"] = "Tipo de documento SAF-T",
        ["StockMode"] = "Movimento de stock",
        ["ExpirationDate"] = "Data de expiração",
        ["StandardApplicable"] = "Norma aplicável",
        ["AllowPayback"] = "Permite troco",
        ["Need2FA"] = "Autenticação de dois fatores",
        ["PasswordResetDate"] = "Data de reposição da palavra-passe",
        ["ShowInDialog"] = "Mostrar na seleção de impressora",
        ["VendorId"] = "ID do fabricante",
        ["ProductId"] = "ID do produto",
        ["TLD"] = "Domínio de topo",
        ["Currency"] = "Moeda",
        ["OpennedAt"] = "Data de abertura",
        ["VatDirectSelling"] = "Imposto venda direta",
        ["ValueTip"] = "Dica do valor",
        ["Required"] = "Obrigatório",
        ["RegEx"] = "Expressão regular",
        ["ResourceStringInfo"] = "Informação",
        ["FormPageNo"] = "Página do formulário",
        ["InputType"] = "Tipo de campo",
        ["ReadingDate"] = "Data de leitura"
    };

    private readonly IServiceScopeFactory _scopes;
    private readonly IPasswordHasher _passwords;
    private readonly ISystemInformationService _system;
    private readonly IAuditingInformationService _auditing;
    private readonly ILicenseModule _license;
    private readonly PortugalPostalSearch _portugalPostal;
    private readonly PageSpec[] _pages;

    public BackOfficeListingService(
        IServiceScopeFactory scopes,
        IPasswordHasher passwords,
        ISystemInformationService system,
        IAuditingInformationService auditing,
        ILicenseModule license,
        PortugalPostalSearch portugalPostal)
    {
        _scopes = scopes;
        _passwords = passwords;
        _system = system;
        _auditing = auditing;
        _license = license;
        _portugalPostal = portugalPostal;
        _pages = BuildPages();
    }

    public IReadOnlyList<string> PageTitles() => _pages.Select(page => page.Title).ToList();

    public string ResolveTitle(string title) => title switch
    {
        "Documentos Fiscais" => "Documentos",
        "Configuração" => "Parâmetros de Sistema",
        "Rel. de Fatur." => "Relatórios",
        "Vendas por dia" => "Relatórios",
        "Aber. de ano fiscal" => "Abertura de ano fiscal",
        "Ext. C.Cliente" => "Conta corrente",
        "Stocks" => "Gestão de Stocks",
        "Outras Tabelas" => "País",
        "Novo Documento" => "Novo Doc.",
        _ => title
    };

    public bool HasPage(string title) => Find(ResolveTitle(title)) is not null;

    public async Task<ListingSnapshot> QueryAsync(string title, string? search = null, string? mode = null, CancellationToken cancellationToken = default, Guid? customerId = null, DateTime? periodStart = null, DateTime? periodEnd = null)
    {
        title = ResolveTitle(title);
        var page = Find(title) ?? throw new InvalidOperationException($"Página desconhecida: {title}");
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var snapshot = page.Kind switch
        {
            PageKind.Reports => await QueryReportsAsync(database, mode, cancellationToken),
            PageKind.CurrentAccount => await QueryCurrentAccountAsync(scope.ServiceProvider, periodStart, periodEnd, customerId, cancellationToken),
            PageKind.ReceiptEmission => await QueryOpenDocumentsAsync(database, cancellationToken),
            PageKind.Files => QueryFiles(page),
            PageKind.Notice => NoticePage(page),
            _ => page.EntityType == typeof(Receipt)
                ? await QueryReceiptsAsync(database, customerId, cancellationToken)
                : await QueryEntitiesAsync(database, page, mode, search, cancellationToken)
        };

        var rows = snapshot.Rows;

        if (string.IsNullOrWhiteSpace(search) == false)
        {
            rows = rows.Where(row => row.Values.Values.Any(value =>
                TextSearch.Contains(value, search))).ToList();
        }

        return new ListingSnapshot
        {
            Title = title,
            CanCreate = page.CanCreate,
            CanEdit = page.CanEdit,
            CanDelete = page.CanDelete,
            Columns = snapshot.Columns,
            Rows = rows,
            Actions = FilterActions(title, page.Actions),
            Modes = page.Modes,
            Notice = snapshot.Notice
        };
    }

    private IReadOnlyList<ListingAction> FilterActions(string title, IReadOnlyList<ListingAction> actions)
    {
        if (title != "Séries")
        {
            return actions;
        }

        // AT series registration is Portugal-only; AGT series request is Angola-only.
        // Export button stays export-saft; Angola label is AGT (same as export menu).
        return actions
            .Where(action => action.Key switch
            {
                "register-at" => _system.IsPortugal() && AtSeriesCommunication.IsRequired(_system.GetCulture()),
                "request-agt" or "request-series" => _system.IsAngola(),
                _ => true
            })
            .Select(action => action.Key == "export-saft" && _system.IsAngola()
                ? new ListingAction { Key = action.Key, Label = "AGT" }
                : action)
            .ToList();
    }

    public async Task<IReadOnlyList<ListingField>> LoadFieldsAsync(string title, Guid? id, CancellationToken cancellationToken = default)
    {
        title = ResolveTitle(title);
        var page = Find(title) ?? throw new InvalidOperationException($"Página desconhecida: {title}");
        if (page.EntityType is null)
        {
            return [];
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        object? entity = null;
        if (id is Guid existing)
        {
            entity = await FindEntityAsync(database, page.EntityType, existing, cancellationToken);
        }

        entity ??= Activator.CreateInstance(page.EntityType)!;
        // Novo cliente: país da empresa (COMPANY_COUNTRY_OID / origem fiscal da BD), não o 1.º da lista.
        if (id is null && entity is Customer newCustomer && newCustomer.CountryId == Guid.Empty)
        {
            var preferred = await CompanyCountryResolver.ResolveAsync(database, cancellationToken, _system.GetCountryCode2());
            if (preferred is { } companyCountrySeed)
            {
                newCustomer.CountryId = companyCountrySeed.Id;
            }
        }

        if (id is null)
        {
            if (entity is Article)
            {
                // FKs + prices + code only — never DefaultString (would put «SMOKE» in Designation).
                PrepareArticleNewEditor(page.EntityType, entity, database);
                await FillForeignKeysAsync(database, page.EntityType, entity, cancellationToken);
            }
            else
            {
                PrepareNextCode(page.EntityType, entity, database);
            }
        }

        var fields = Describe(page, entity, id is null);
        if (entity is PreferenceParameter companyCountry && companyCountry.Token == "COMPANY_COUNTRY")
        {
            var countryField = fields.FirstOrDefault(field => field.Key == "Value");
            if (countryField is not null)
            {
                countryField.Value = await CompanyCountryIdAsync(database, companyCountry.Value, cancellationToken);
            }
        }
        if (entity is Article articleEntity)
        {
            await EnsureArticleFamilyFieldAsync(database, fields, articleEntity, cancellationToken);
        }

        if (entity is Article article && id is Guid articleId && articleId != Guid.Empty)
        {
            await AddArticleExtrasAsync(database, fields, article, articleId, cancellationToken);
        }
        else if (entity is Article && id is null)
        {
            AddEmptyCompositionRow(fields);
        }

        if (entity is UserProfile profile)
        {
            await AddProfilePermissionsAsync(database, fields, profile, cancellationToken);
        }

        return fields;
    }

    public async Task<IReadOnlyList<LookupOption>> LookupAsync(string typeName, CancellationToken cancellationToken = default)
    {
        // Accept either page titles ("Tipo de clientes") or entity type names ("CustomerType").
        var type = Find(ResolveTitle(typeName))?.EntityType ?? ResolveEntityType(typeName);
        if (type is null)
        {
            return [];
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        if (type == typeof(Country))
        {
            var countries = await database.Countries.AsNoTracking()
                .Where(item => item.IsDeleted == false)
                .OrderBy(item => item.Designation)
                .Select(item => new { item.Id, item.Designation, item.Code2 })
                .ToListAsync(cancellationToken);
            return countries
                .Select(item => new LookupOption
                {
                    Id = item.Id,
                    Label = item.Designation,
                    Meta = item.Code2
                })
                .ToList();
        }

        if (type == typeof(PostalLocality))
        {
            var localities = await database.PostalLocalities.AsNoTracking()
                .Where(item => item.IsDeleted == false)
                .OrderBy(item => item.ZipCode)
                .Select(item => new { item.Id, item.ZipCode, item.Locality, item.City })
                .ToListAsync(cancellationToken);
            return localities
                .Select(item => new LookupOption
                {
                    Id = item.Id,
                    Label = item.ZipCode + " — " + item.Locality,
                    Meta = item.ZipCode,
                    Search = item.ZipCode + " " + item.Locality + " " + item.City
                })
                .ToList();
        }

        if (type == typeof(ArticleSubfamily))
        {
            return await (from subfamily in database.ArticleSubfamilies.AsNoTracking()
                          where subfamily.IsDeleted == false && subfamily.Id != Guid.Empty
                          join family in database.ArticleFamilies.AsNoTracking()
                              on subfamily.FamilyId equals family.Id into families
                          from family in families.DefaultIfEmpty()
                          orderby subfamily.Designation
                          select new LookupOption
                          {
                              Id = subfamily.Id,
                              Label = subfamily.Designation,
                              FamilyId = subfamily.FamilyId,
                              FamilyLabel = family == null ? null : family.Designation
                          }).ToListAsync(cancellationToken);
        }

        var rows = await MaterializeAsync(database, type, cancellationToken);
        var articles = type.Name == "Article";
        return rows
            .Cast<object>()
            .Where(row => ReadBool(row, "IsDeleted") == false)
            .Select(row => articles
                ? LookupOption.FromArticle(ReadGuid(row, "Id"), ReadString(row, "Code"), ReadString(row, "Designation"), ReadString(row, "Barcode"), ReadGuid(row, "SubfamilyId"))
                : new LookupOption
                {
                    Id = ReadGuid(row, "Id"),
                    Label = DisplayLabel(row),
                    Meta = LookupMeta(row)
                })
            .Where(option => option.Id != Guid.Empty)
            .OrderBy(option => option.Label)
            .ToList();
    }

    private static string? LookupMeta(object item)
    {
        var type = item.GetType();
        var hasPrice = type.GetProperty("HasPrice") ?? type.GetProperty("HavePrice");
        if (hasPrice?.PropertyType == typeof(bool) && hasPrice.GetValue(item) is bool price)
        {
            return price ? "1" : "0";
        }

        var value = type.GetProperty("Value");
        if (value?.PropertyType == typeof(decimal) && value.GetValue(item) is decimal rate)
        {
            return rate.ToString(CultureInfo.InvariantCulture);
        }

        // DocumentType / similar: acronym is what report APIs expect (FS, FT, …).
        var acronym = type.GetProperty("Acronym")?.GetValue(item)?.ToString();
        if (string.IsNullOrWhiteSpace(acronym) == false)
        {
            return acronym.Trim();
        }

        var code = type.GetProperty("Code2")?.GetValue(item)?.ToString();
        return string.IsNullOrWhiteSpace(code) ? null : code;
    }

    public async Task<IReadOnlyList<PostalLocalityMatch>> SearchPostalLocalitiesAsync(
        Guid countryId,
        string search,
        int take = 25,
        PostalSearchTrigger trigger = PostalSearchTrigger.Explicit,
        CancellationToken cancellationToken = default)
    {
        if (countryId == Guid.Empty)
        {
            return [];
        }

        take = take <= 0 ? 25 : Math.Min(take, 50);
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var code = await database.Countries.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Id == countryId)
            .Select(item => item.Code2)
            .FirstOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(code))
        {
            return [];
        }

        if (PortuguesePostalFormats.SupportsSuggestion(code) == false)
        {
            return [];
        }

        return await _portugalPostal.SearchAsync(search, trigger, take, cancellationToken);
    }

    public async Task<IReadOnlyList<PostalLocalityMatch>> SearchCompanyPostalLocalitiesAsync(
        string search,
        int take = 25,
        PostalSearchTrigger trigger = PostalSearchTrigger.Explicit,
        CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var country = await CompanyCountryResolver.ResolveAsync(database, cancellationToken);
        if (country is null)
        {
            return [];
        }

        return await SearchPostalLocalitiesAsync(country.Value.Id, search, take, trigger, cancellationToken);
    }

    public async Task<ListingSaveResult> SaveAsync(string title, Guid? id, IReadOnlyDictionary<string, string> fields, CancellationToken cancellationToken = default)
    {
        title = ResolveTitle(title);
        var page = Find(title);
        if (page?.EntityType is null || page.CanEdit == false && id is not null || page.CanCreate == false && id is null)
        {
            return ListingSaveResult.Fail("Esta listagem não permite gravar.");
        }

        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var creating = id is null || id == Guid.Empty;
            object entity;
            decimal previousQuantity = 0;
            if (creating)
            {
                entity = Activator.CreateInstance(page.EntityType)!;
                page.EntityType.GetProperty("Id")?.SetValue(entity, Guid.NewGuid());
                var now = DateTime.Now;
                page.EntityType.GetProperty("CreatedAt")?.SetValue(entity, now);
                page.EntityType.GetProperty("UpdatedAt")?.SetValue(entity, now);
            }
            else
            {
                entity = await FindEntityAsync(database, page.EntityType, id!.Value, cancellationToken)
                    ?? throw new BusinessException("Registo não encontrado.");
                page.EntityType.GetProperty("UpdatedAt")?.SetValue(entity, DateTime.Now);
                if (entity is WarehouseArticle article)
                {
                    previousQuantity = article.Quantity;
                }
            }

            var error = ApplyFields(page.EntityType, entity, fields);
            if (error is not null)
            {
                return ListingSaveResult.Fail(error);
            }

            if (entity is PreferenceParameter companyCountry && companyCountry.Token == "COMPANY_COUNTRY")
            {
                var countryError = await ApplyCompanyCountryAsync(database, companyCountry, fields, cancellationToken);
                if (countryError is not null)
                {
                    return ListingSaveResult.Fail(countryError);
                }
            }

            if (entity is PreferenceParameter shortcuts
                && string.Equals(shortcuts.Token, PosShortcuts.PreferenceToken, StringComparison.OrdinalIgnoreCase)
                && PosShortcuts.Validate(shortcuts.Value) is { } shortcutProblem)
            {
                return ListingSaveResult.Fail(PosShortcutCaptions.Describe(
                    shortcutProblem,
                    retail: true,
                    CultureInfo.GetCultureInfo(UiCulture.Read(null))));
            }

            if (entity is PreferenceParameter demoPref
                && string.Equals(demoPref.Token, DemoDataParameterTokens.Enabled, StringComparison.OrdinalIgnoreCase))
            {
                var enabling = IsTruthyPreference(demoPref.Value);
                if (enabling && _license.Demo == false)
                {
                    return ListingSaveResult.Fail(
                        "Usar dados demo requer licença local Demo ou conta cloud em modo demo.");
                }
            }

            PrepareRequired(page.EntityType, entity, database);
            if (entity is User user)
            {
                ApplyPin(user, fields, creating);
                var portalError = ApplyPortalPassword(user, fields, creating);
                if (portalError is not null)
                {
                    return ListingSaveResult.Fail(portalError);
                }
            }

            if (entity is Customer customerFiscal)
            {
                var fiscalError = await ValidateCustomerFiscalNumberAsync(database, customerFiscal, cancellationToken);
                if (fiscalError is not null)
                {
                    return ListingSaveResult.Fail(
                        fiscalError,
                        ListingSaveErrorCodes.InvalidFiscalNumberCode);
                }
            }

            if (creating && entity is Customer customerToCreate)
            {
                var customerConflict = await FindCustomerCreateConflictAsync(database, customerToCreate, cancellationToken);
                if (customerConflict is not null)
                {
                    return ListingSaveResult.Fail(customerConflict);
                }
            }

            if (entity is Printer printerRow)
            {
                var printerConflict = await FindPrinterDesignationConflictAsync(database, printerRow, cancellationToken);
                if (printerConflict is not null)
                {
                    return ListingSaveResult.Fail(printerConflict);
                }
            }

            var missing = await FillForeignKeysAsync(database, page.EntityType, entity, cancellationToken);
            if (missing is not null)
            {
                return ListingSaveResult.Fail(missing);
            }

            if (entity is Article plannedArticle)
            {
                var plan = ArticleFormRules.PlanComposition(fields, plannedArticle.Id);
                if (plan.Error is not null)
                {
                    return ListingSaveResult.Fail(plan.Error);
                }
            }

            // Npgsql/SQL Server retry strategies forbid user transactions unless wrapped.
            var strategy = database.Database.CreateExecutionStrategy();
            var saveResult = await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                if (creating)
                {
                    database.Add(entity);
                }

                if (entity is WarehouseArticle stock)
                {
                    var delta = stock.Quantity - previousQuantity;
                    if (delta != 0)
                    {
                        database.StockMovements.Add(new StockMovement
                        {
                            ArticleId = stock.ArticleId,
                            WarehouseLocationId = stock.WarehouseLocationId,
                            Quantity = delta,
                            Date = DateTime.Now,
                            DocumentNumber = "STOCK",
                            Notes = delta > 0 ? "Entrada" : "Saída"
                        });
                    }
                }

                await database.SaveChangesAsync(cancellationToken);
                if (entity is Article savedArticle)
                {
                    var childError = await SaveArticleChildrenAsync(database, savedArticle.Id, fields, cancellationToken);
                    if (childError is not null)
                    {
                        return ListingSaveResult.Fail(childError);
                    }

                    var printerError = await SaveArticlePrinterAsync(database, savedArticle.Id, fields, cancellationToken);
                    if (printerError is not null)
                    {
                        return ListingSaveResult.Fail(printerError);
                    }

                    await database.SaveChangesAsync(cancellationToken);
                }

                if (entity is UserProfile profile)
                {
                    await SaveProfilePermissionsAsync(database, profile.Id, fields, cancellationToken);
                    await database.SaveChangesAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return ListingSaveResult.Ok(ReadGuid(entity, "Id"), "Registo gravado.");
            });

            if (saveResult.Succeeded
                && ((entity is PreferenceParameter preference && preference.Token is "SYSTEM_CURRENCY" or "SYSTEM_CURRENCY_OID")
                    || entity is Currency))
            {
                AppComposition.Services?.GetRequiredService<CompanyCurrency>().Reload(database);
            }

            if (saveResult.Succeeded && entity is Customer)
            {
                AppComposition.Services?.GetService<PosCustomerService>()?.InvalidateSearch();
            }

            if (saveResult.Succeeded
                && entity is PreferenceParameter enabledDemo
                && string.Equals(enabledDemo.Token, DemoDataParameterTokens.Enabled, StringComparison.OrdinalIgnoreCase)
                && IsTruthyPreference(enabledDemo.Value))
            {
                try
                {
                    var demo = scope.ServiceProvider.GetService<IDemoSalesDataService>();
                    if (demo is not null)
                        await demo.EnsureAsync(force: true, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Preference already saved; background/dashboard can retry generation.
                }
            }

            return saveResult;
        }
        catch (Exception exception)
        {
            return ListingSaveResult.Fail(DescribeException(exception));
        }
    }

    public async Task<ListingSaveResult> DeleteAsync(string title, Guid id, CancellationToken cancellationToken = default)
    {
        title = ResolveTitle(title);
        var page = Find(title);
        if (page?.EntityType is null || page.CanDelete == false)
        {
            return ListingSaveResult.Fail("Esta listagem não permite eliminar.");
        }

        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var entity = await FindEntityAsync(database, page.EntityType, id, cancellationToken);
            if (entity is null)
            {
                return ListingSaveResult.Fail("Registo não encontrado.");
            }

            if (CanRemove(entity) == false)
            {
                return ListingSaveResult.Fail("Este registo está protegido.");
            }

            page.EntityType.GetProperty("IsDeleted")?.SetValue(entity, true);
            page.EntityType.GetProperty("DeletedAt")?.SetValue(entity, DateTime.Now);
            page.EntityType.GetProperty("UpdatedAt")?.SetValue(entity, DateTime.Now);
            await database.SaveChangesAsync(cancellationToken);
            if (entity is Customer)
            {
                AppComposition.Services?.GetService<PosCustomerService>()?.InvalidateSearch();
            }

            return ListingSaveResult.Ok(id, "Registo eliminado.");
        }
        catch (Exception exception)
        {
            return ListingSaveResult.Fail(DescribeException(exception));
        }
    }

    public async Task<ListingSaveResult> RunActionAsync(string action, Guid? id, string? extra, CancellationToken cancellationToken = default)
    {
        try
        {
            return action switch
            {
                "export-saft" or "saft-period" => await ExportSaftRangeAsync(ParseStart(extra), ParseEnd(extra), cancellationToken),
                "saft-year" => await ExportSaftRangeAsync(new DateTime(DateTime.Today.Year, 1, 1), new DateTime(DateTime.Today.Year, 12, 31), cancellationToken),
                "saft-month" => await ExportSaftMonthAsync(cancellationToken),
                "register-at" => await CommunicateSeriesAtAsync(id, cancellationToken),
                "request-agt" or "request-series" => await FiscalAsync(module => module.RequestSeriesCodeAsync(DateTime.Today.Year, string.IsNullOrWhiteSpace(extra) ? "FT" : extra.Trim(), cancellationToken), cancellationToken),
                "open-day" => await OpenDayAsync(cancellationToken),
                "open-session" => await OpenSessionAsync(extra, cancellationToken),
                "close-session" => await CloseSessionAsync(extra, cancellationToken),
                "close-day" => await CloseDayAsync(cancellationToken),
                "cash-in" => await CashAsync(true, extra, cancellationToken),
                "cash-out" => await CashAsync(false, extra, cancellationToken),
                "cash-total" => await CashTotalAsync(cancellationToken),
                "stock-in" => await AdjustStockAsync(id, extra, 1, cancellationToken),
                "stock-out" => await AdjustStockAsync(id, extra, -1, cancellationToken),
                "emit-receipt" => await EmitReceiptAsync(id, cancellationToken),
                "backup" => await BackupAsync(cancellationToken),
                "restore" => await RestoreAsync(extra, cancellationToken),
                "export-articles" => await ExportArticlesAsync(cancellationToken),
                "export-customers" => await ExportCustomersAsync(cancellationToken),
                "import-articles" => await ImportArticlesAsync(extra, cancellationToken),
                "import-customers" => await ImportCustomersAsync(extra, cancellationToken),
                "undo-receipt" => await CancelReceiptAsync(id ?? Guid.Empty, extra, cancellationToken),
                "view-receipt" => await ViewReceiptAsync(id ?? Guid.Empty, cancellationToken),
                "agt-consult" => ListingSaveResult.Fail("A consulta de documentos AGT online está disponível no modo cloud."),
                _ => ListingSaveResult.Fail("Ação desconhecida.")
            };
        }
        catch (Exception exception)
        {
            return ListingSaveResult.Fail(DescribeException(exception));
        }
    }

    private async Task<ListingSnapshot> QueryReceiptsAsync(LogicPOSDbContext database, Guid? customerId, CancellationToken cancellationToken)
    {
        var query = database.Receipts.AsNoTracking().Where(item => item.IsDeleted == false);
        if (customerId is Guid customer && customer != Guid.Empty)
        {
            var allowed = await ReceiptIdsForCustomerAsync(database, customer, cancellationToken);
            if (allowed.Count == 0)
            {
                return new ListingSnapshot
                {
                    Columns = ListingColumns.For("Recibos", ["Date", "Number", "Status", "CustomerId", "FiscalNumber", "TotalFinal", "UpdatedAt"])
                };
            }

            query = query.Where(item => allowed.Contains(item.Id));
        }

        var receipts = await query
            .OrderByDescending(item => item.CreatedAt)
            .Take(RowLimit)
            .ToListAsync(cancellationToken);
        var receiptIds = receipts.Select(item => item.Id).ToList();
        var paymentLinks = await database.Payments.AsNoTracking()
            .Where(item => item.IsDeleted == false && receiptIds.Contains(item.ReceiptId))
            .Select(item => new { item.ReceiptId, item.DocumentId })
            .ToListAsync(cancellationToken);
        var documentIds = paymentLinks.Select(item => item.DocumentId).ToHashSet();
        foreach (var receipt in receipts)
        {
            foreach (var id in ReceiptListFormatting.DocumentIds(receipt.Notes))
            {
                documentIds.Add(id);
            }
        }

        var documents = await database.Documents.AsNoTracking()
            .Where(item => item.IsDeleted == false && documentIds.Contains(item.Id))
            .Select(item => new { item.Id, item.Number, Name = item.Customer.Name, FiscalNumber = item.Customer.FiscalNumber })
            .ToListAsync(cancellationToken);
        var byDocument = documents.ToDictionary(item => item.Id);
        var paymentsByReceipt = paymentLinks
            .GroupBy(item => item.ReceiptId)
            .ToDictionary(group => group.Key, group => group.Select(item => item.DocumentId).ToList());
        var columns = ListingColumns.For("Recibos", ["Date", "Number", "Status", "CustomerId", "FiscalNumber", "TotalFinal", "UpdatedAt"]);
        var rows = receipts.Select(receipt =>
        {
            var linked = new List<Guid>();
            if (paymentsByReceipt.TryGetValue(receipt.Id, out var fromPayments))
            {
                linked.AddRange(fromPayments);
            }

            linked.AddRange(ReceiptListFormatting.DocumentIds(receipt.Notes));
            var related = linked
                .Distinct()
                .Select(id => byDocument.GetValueOrDefault(id))
                .Where(item => item is not null)
                .ToList();
            var documentNumbers = related.Select(item => item!.Number).Append(receipt.SourceId);
            return new ListingRow
            {
                Id = receipt.Id,
                CanDelete = false,
                Values = new Dictionary<string, string>
                {
                    ["Date"] = UiDateTimeFormat.FormatShortDate(receipt.CreatedAt),
                    ["Number"] = string.IsNullOrWhiteSpace(receipt.RefNo) ? receipt.SourceId ?? string.Empty : receipt.RefNo,
                    ["Status"] = ReceiptListFormatting.StatusLabel(receipt.Status),
                    ["CustomerId"] = ReceiptListFormatting.JoinDistinct(related.Select(item => item!.Name)),
                    ["FiscalNumber"] = ReceiptListFormatting.JoinDistinct(related.Select(item => item!.FiscalNumber)),
                    ["TotalFinal"] = receipt.Amount.ToString("0.00", CultureInfo.CurrentCulture),
                    ["UpdatedAt"] = receipt.UpdatedAt == default
                        ? string.Empty
                        : UiDateTimeFormat.FormatShortDateTime(receipt.UpdatedAt),
                    // Not a grid column. Keeps invoice numbers searchable from the same row.
                    ["Documents"] = ReceiptListFormatting.JoinDistinct(documentNumbers)
                }
            };
        }).ToList();
        return new ListingSnapshot { Columns = columns, Rows = rows };
    }

    private static async Task<HashSet<Guid>> ReceiptIdsForCustomerAsync(
        LogicPOSDbContext database,
        Guid customerId,
        CancellationToken cancellationToken)
    {
        var documentIds = await database.Documents.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.CustomerId == customerId)
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);
        if (documentIds.Count == 0)
        {
            return [];
        }

        var documents = documentIds.ToHashSet();
        var fromPayments = await database.Payments.AsNoTracking()
            .Where(item => item.IsDeleted == false && documents.Contains(item.DocumentId))
            .Select(item => item.ReceiptId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var allowed = fromPayments.ToHashSet();
        var notes = await database.Receipts.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Notes != null && item.Notes != "")
            .Select(item => new { item.Id, item.Notes })
            .ToListAsync(cancellationToken);
        foreach (var note in notes)
        {
            if (ReceiptListFormatting.DocumentIds(note.Notes).Any(documents.Contains))
            {
                allowed.Add(note.Id);
            }
        }

        return allowed;
    }

    private async Task<ListingSnapshot> QueryPostalLocalitiesPageAsync(
        LogicPOSDbContext database,
        PageSpec page,
        string? search,
        CancellationToken cancellationToken)
    {
        var term = (search ?? string.Empty).Trim();
        var code = _system.GetCountryCode2();
        var countryId = await database.Countries.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Code2.ToUpper() == code.ToUpper())
            .Select(item => item.Id)
            .FirstOrDefaultAsync(cancellationToken);
        await using var settingsScope = _scopes.CreateAsyncScope();
        var settings = settingsScope.ServiceProvider.GetRequiredService<DatabaseSettings>();
        var seedPath = settings.SeedPath ?? "db_seeds";
        const int postalLimit = 1000;
        var entries = await Task.Run(
            () => PostalCatalog.Take(seedPath, code, term, postalLimit + 1, out _),
            cancellationToken);
        var capped = entries.Count > postalLimit;
        if (capped)
        {
            entries = entries.Take(postalLimit).ToList();
        }

        var updatedAt = PostalCatalog.UpdatedAt(seedPath, code);
        var loaded = entries
            .Select(item => new PostalLocality
            {
                CountryId = countryId,
                ZipCode = item.ZipCode,
                Street = item.Street,
                Locality = item.Locality,
                City = item.City,
                UpdatedAt = updatedAt
            })
            .ToList();

        var rows = loaded.Cast<object>().ToList();
        var fields = rows.Count == 0
            ? Describe(page, new PostalLocality(), true)
            : Describe(page, rows[0], false);
        var availableKeys = fields.Select(field => field.Key).Append("UpdatedAt");
        var columns = ListingColumns.For(page.Title, availableKeys);
        var lookups = await LoadLookupsAsync(database, page.EntityType!, columns, cancellationToken);
        return new ListingSnapshot
        {
            Columns = columns,
            Rows = rows.Select(row => ToRow(page, row, columns, lookups)).ToList(),
            Notice = capped
                ? term.Length == 0
                    ? "A mostrar os primeiros 1000. Escreva para procurar."
                    : "Há mais resultados. Continue a escrever para filtrar."
                : null
        };
    }

    private async Task<ListingSnapshot> QueryEntitiesAsync(LogicPOSDbContext database, PageSpec page, string? mode, string? search, CancellationToken cancellationToken)
    {
        if (page.EntityType == typeof(PostalLocality))
        {
            return await QueryPostalLocalitiesPageAsync(database, page, search, cancellationToken);
        }

        if (page.Filter == "company" && page.EntityType == typeof(PreferenceParameter))
        {
            await EnsureLeiPtCompanyFiscalMarksAsync(database, cancellationToken);
            if (FiscalFeatures.ShowsAtCommunication(_system.Country))
            {
                await EnsureCompanyTransportObligationParameterAsync(database, cancellationToken);
            }

            if (FiscalFeatures.ShowsAgt(_system.Country))
            {
                await EnsureAgtFeCompanyParametersAsync(database, cancellationToken);
                await EnsureAgtOperationalPreferencesAsync(database, cancellationToken);
            }
        }

        if (page.Filter == "system" && page.EntityType == typeof(PreferenceParameter))
        {
            await DemoDataPreferenceSeeder.EnsureAsync(database, cancellationToken);
        }

        // Artigos: Ativo / Inativo / Todos — Disabled is inactive. Deleted rows stay out of every mode.
        var articleStatus = page.EntityType == typeof(Article) ? (string.IsNullOrWhiteSpace(mode) ? "Ativo" : mode) : null;
        var rows = (await MaterializeCoreAsync(database, page.EntityType!, onlyActive: true, cancellationToken))
            .Cast<object>()
            .Where(row => articleStatus is null
                ? ReadBool(row, "IsDeleted") == false
                : ArticleListingVisibility.Shows(ReadBool(row, "IsDeleted"), ReadBool(row, "Disabled"), articleStatus))
            .Where(row => MatchesFilter(page, row))
            .OrderByDescending(row => ReadDate(row, "CreatedAt"))
            .Take(RowLimit)
            .ToList();

        if (page.EntityType == typeof(PreferenceParameter))
        {
            foreach (var row in rows.OfType<PreferenceParameter>())
            {
                PreferenceParameterFieldMetadata.Apply(row);
            }
        }

        var fields = rows.Count == 0
            ? Describe(page, Activator.CreateInstance(page.EntityType!)!, true)
            : Describe(page, rows[0], false);
        // UpdatedAt is form-hidden but still listed in column profiles (GTK parity).
        var availableKeys = fields.Select(field => field.Key).Append("UpdatedAt");
        var familyNameBySubfamily = new Dictionary<Guid, string>();
        var familyIdBySubfamily = new Dictionary<Guid, Guid>();
        if (page.EntityType == typeof(Article))
        {
            availableKeys = availableKeys.Append("FamilyId");
            var families = await database.ArticleSubfamilies.AsNoTracking()
                .Select(item => new
                {
                    item.Id,
                    item.FamilyId,
                    Name = item.Family == null ? "" : item.Family.Designation
                })
                .ToListAsync(cancellationToken);
            familyNameBySubfamily = families.ToDictionary(item => item.Id, item => item.Name);
            familyIdBySubfamily = families.ToDictionary(item => item.Id, item => item.FamilyId);
        }
        var columns = ListingColumns.For(page.Title, availableKeys);
        var lookups = await LoadLookupsAsync(database, page.EntityType!, columns, cancellationToken);
        return new ListingSnapshot
        {
            Columns = columns,
            Rows = rows.Select(entity =>
            {
                var row = ToRow(page, entity, columns, lookups);
                if (entity is Article article)
                {
                    row.Values["FamilyId"] = familyNameBySubfamily.GetValueOrDefault(article.SubfamilyId) ?? string.Empty;
                    // Hidden filter keys for the family/subfamily picker (display columns keep designations).
                    row.Values["SubfamilyOid"] = article.SubfamilyId == Guid.Empty
                        ? string.Empty
                        : article.SubfamilyId.ToString("D");
                    row.Values["FamilyOid"] = familyIdBySubfamily.TryGetValue(article.SubfamilyId, out var familyId)
                        && familyId != Guid.Empty
                        ? familyId.ToString("D")
                        : string.Empty;
                }
                return row;
            }).ToList()
        };
    }

    private async Task<ListingSnapshot> QueryReportsAsync(LogicPOSDbContext database, string? mode, CancellationToken cancellationToken)
    {
        mode = string.IsNullOrWhiteSpace(mode) ? "Vendas por dia" : mode;
        if (mode == "Vendas por artigo")
        {
            var details = await database.DocumentDetails.AsNoTracking()
                .Where(detail => detail.IsDeleted == false)
                .ToListAsync(cancellationToken);
            var rows = details
                .GroupBy(detail => string.IsNullOrWhiteSpace(detail.Designation) ? "(sem designação)" : detail.Designation)
                .Select(group => Row(Guid.NewGuid(), false,
                    ("Designation", group.Key),
                    ("Quantity", group.Sum(item => item.Quantity).ToString("0.##", CultureInfo.CurrentCulture)),
                    ("TotalFinal", group.Sum(item => item.TotalFinal).ToString("0.00", CultureInfo.CurrentCulture))))
                .OrderByDescending(row => ParseDecimal(row["TotalFinal"]))
                .ToList();
            return Grid("Designação", "Designation", rows, ("Quantidade", "Quantity"), ("Total", "TotalFinal"));
        }

        var documents = await database.Documents.AsNoTracking()
            .Where(document => document.IsDeleted == false && document.IsDraft == false)
            .ToListAsync(cancellationToken);
        if (mode == "Vendas por cliente")
        {
            var rows = documents
                .GroupBy(document => string.IsNullOrWhiteSpace(document.Customer.Name) ? "(sem cliente)" : document.Customer.Name)
                .Select(group => Row(Guid.NewGuid(), false,
                    ("Name", group.Key),
                    ("Documents", group.Count().ToString(CultureInfo.CurrentCulture)),
                    ("TotalFinal", group.Sum(item => item.TotalFinal).ToString("0.00", CultureInfo.CurrentCulture))))
                .OrderByDescending(row => ParseDecimal(row["TotalFinal"]))
                .ToList();
            return Grid("Cliente", "Name", rows, ("Documentos", "Documents"), ("Total", "TotalFinal"));
        }

        var byDay = documents
            .GroupBy(document => document.CreatedAt.Date)
            .OrderByDescending(group => group.Key)
            .Select(group => Row(Guid.NewGuid(), false,
                ("Date", UiDateTimeFormat.FormatShortDate(group.Key)),
                ("Documents", group.Count().ToString(CultureInfo.CurrentCulture)),
                ("TotalFinal", group.Sum(item => item.TotalFinal).ToString("0.00", CultureInfo.CurrentCulture))))
            .ToList();
        return Grid("Data", "Date", byDay, ("Documentos", "Documents"), ("Total", "TotalFinal"));
    }

    /// <summary>
    /// Same lines as the detailed current-account statement for the period.
    /// No customer lists every customer. A chosen customer lists only that account.
    /// Opening balance, movements with their related documents, total and final balance.
    /// Cancelled documents are listed and marked, and never change the balance.
    /// </summary>
    private static async Task<ListingSnapshot> QueryCurrentAccountAsync(
        IServiceProvider services,
        DateTime? periodStart,
        DateTime? periodEnd,
        Guid? customerId,
        CancellationToken cancellationToken)
    {
        var year = DefaultPeriods.Year(DateTime.Today);
        var start = periodStart ?? year.Start;
        var end = periodEnd ?? year.End;
        if (end < start)
        {
            (start, end) = (end, start);
        }

        var statement = services.GetRequiredService<ICurrentAccountReportDataBuilder>();
        var data = await statement.BuildAsync(start, end, customerId, cancellationToken, includeInvoiceReceipts: false, includeCancelled: true);
        var rows = data is null ? [] : CurrentAccountStatementRows.ListingRows(data);
        var columns = CurrentAccountStatementRows.Columns();
        return Grid(columns[0].Header, columns[0].Key, rows, columns.Skip(1).ToArray());
    }

    private async Task<ListingSnapshot> QueryOpenDocumentsAsync(LogicPOSDbContext database, CancellationToken cancellationToken)
    {
        var documents = await database.Documents.AsNoTracking()
            .Where(document => document.IsDeleted == false && document.IsDraft == false && document.Paid == false)
            .OrderByDescending(document => document.CreatedAt)
            .Take(RowLimit)
            .ToListAsync(cancellationToken);
        var rows = documents.Select(document => Row(document.Id, false,
            ("Number", document.Number),
            ("Type", document.Type),
            ("Name", document.Customer.Name),
            ("TotalFinal", DocumentMoneyTotal.FormatFixed(document.TotalFinal, CultureInfo.CurrentCulture)),
            ("Date", UiDateTimeFormat.FormatShortDateTime(document.CreatedAt)))).ToList();
        return Grid("Número", "Number", rows,
            ("Tipo", "Type"),
            ("Cliente", "Name"),
            ("Total", "TotalFinal"),
            ("Data", "Date"));
    }

    private ListingSnapshot QueryFiles(PageSpec page)
    {
        var directory = page.Kind == PageKind.Files ? Folder(page.Filter!) : Folder("backups");
        Directory.CreateDirectory(directory);
        var rows = Directory.GetFiles(directory)
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.LastWriteTime)
            .Select(file => Row(Guid.NewGuid(), false,
                ("File", file.Name),
                ("Date", UiDateTimeFormat.FormatShortDateTime(file.LastWriteTime)),
                ("Size", file.Length.ToString(CultureInfo.CurrentCulture)),
                ("Path", file.FullName)))
            .ToList();
        return Grid("Ficheiro", "File", rows, ("Data", "Date"), ("Tamanho", "Size"), ("Caminho", "Path"));
    }

    private static ListingSnapshot Grid(string firstHeader, string firstKey, List<ListingRow> rows, params (string Header, string Key)[] rest)
    {
        var columns = new List<ListingColumn> { new() { Header = firstHeader, Key = firstKey } };
        columns.AddRange(rest.Select(item => new ListingColumn { Header = item.Header, Key = item.Key }));
        return new ListingSnapshot { Columns = columns, Rows = rows };
    }

    private static ListingRow Row(Guid id, bool canDelete, params (string Key, string Value)[] cells)
    {
        return new ListingRow
        {
            Id = id,
            CanDelete = canDelete,
            Values = cells.ToDictionary(cell => cell.Key, cell => cell.Value ?? string.Empty)
        };
    }

    private ListingRow ToRow(PageSpec page, object entity, IReadOnlyList<ListingColumn> columns, IReadOnlyDictionary<string, Dictionary<Guid, string>> lookups)
    {
        var values = new Dictionary<string, string>();
        foreach (var column in columns)
        {
            values[column.Key] = column.Key switch
            {
                "ButtonImage" => ReadButtonImage(entity),
                _ => ReadCell(entity, column.Key, lookups)
            };
        }

        return new ListingRow
        {
            Id = ReadGuid(entity, "Id"),
            CanDelete = page.CanDelete && CanRemove(entity),
            Values = values
        };
    }

    private static string ReadButtonImage(object entity)
    {
        var button = entity.GetType().GetProperty("Button")?.GetValue(entity) as Button;
        return button?.Image ?? string.Empty;
    }

    private List<ListingField> Describe(PageSpec page, object entity, bool creating)
    {
        var fields = new List<ListingField>();
        foreach (var property in page.EntityType!.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.CanRead == false || property.GetMethod is null || property.GetMethod.GetParameters().Length > 0)
            {
                continue;
            }

            if (Hidden.Contains(property.Name) || property.Name is "Button")
            {
                continue;
            }

            // AO industrial withholding must not appear for PT/MZ tenants (including legacy stored amounts).
            if (property.Name == "WithholdingTaxAmount" && _system.IsAngola() == false)
            {
                continue;
            }

            // AT series validation code / «Comunicar à AT» are Portugal-only.
            if (FiscalFeatures.IsEntityFieldVisible(property.Name, _system.Country) == false)
            {
                continue;
            }

            if (page.EntityType == typeof(Printer) && property.Name.StartsWith("ThermalMaxCharsPerLine", StringComparison.Ordinal))
            {
                continue;
            }

            var kind = KindOf(property.PropertyType);
            if (kind is null)
            {
                continue;
            }

            string? lookup = null;
            if (kind == "guid")
            {
                var target = LookupType(page.EntityType, property.Name);
                if (target is null)
                {
                    continue;
                }

                lookup = target.Name;
                kind = "lookup";
            }

            var readOnly = page.CanEdit == false || (page.EntityType == typeof(PreferenceParameter) && property.Name is not ("Value" or "Notes"));
            if (entity is PreferenceParameter lockedCountry
                && lockedCountry.Token is "COMPANY_COUNTRY_CODE2" or "COMPANY_COUNTRY_OID"
                && property.Name == "Value")
            {
                readOnly = true;
            }
            if (creating && property.Name is "Code")
            {
                readOnly = true;
            }

            // GTK article prices: Value + PromotionValue + UsePromotion per Price1..Price5
            if (property.PropertyType == typeof(ArticlePrice))
            {
                var price = property.GetValue(entity) as ArticlePrice ?? ArticlePrice.Default();
                var group = FieldGroup(page.EntityType, property.Name);
                fields.Add(new ListingField
                {
                    Key = property.Name,
                    Label = FieldLabel(page.EntityType, property.Name),
                    Kind = "number",
                    Value = FormDecimal.Format(price.Value, FormDecimalKind.Money),
                    ReadOnly = readOnly,
                    Group = group
                });
                fields.Add(new ListingField
                {
                    Key = property.Name + "Promotion",
                    Label = "Promoção",
                    Kind = "number",
                    Value = FormDecimal.Format(price.PromotionValue, FormDecimalKind.Money),
                    ReadOnly = readOnly,
                    Group = group
                });
                fields.Add(new ListingField
                {
                    Key = property.Name + "UsePromotion",
                    Label = "Usa",
                    Kind = "bool",
                    Value = price.UsePromotion ? "true" : "false",
                    ReadOnly = readOnly,
                    Group = group
                });
                continue;
            }

            if (entity is PreferenceParameter companyCountry
                && companyCountry.Token == "COMPANY_COUNTRY"
                && property.Name == "Value")
            {
                fields.Add(new ListingField
                {
                    Key = "Value",
                    Label = FieldLabel(page.EntityType, property.Name),
                    Kind = "lookup",
                    Lookup = nameof(Country),
                    Value = string.Empty,
                    Required = true,
                    Group = FieldGroup(page.EntityType, property.Name)
                });
                continue;
            }

            var enumType = kind == "enum"
                ? (Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType)
                : null;
            fields.Add(new ListingField
            {
                Key = property.Name,
                Label = FieldLabel(page.EntityType, property.Name),
                Kind = property.Name is "Notes" or "Message" or "Value" ? "multiline" : kind,
                Value = ReadRaw(entity, property),
                Lookup = lookup,
                Options = enumType is { IsEnum: true } ? Enum.GetNames(enumType) : null,
                Choices = enumType is { IsEnum: true }
                    ? ListingEnumDisplay.Choices(enumType)
                    : null,
                ReadOnly = readOnly,
                Required = kind is not ("lookup") && IsRequired(property) || (lookup is not null && IsRequired(property)),
                Group = FieldGroup(page.EntityType, property.Name),
                // GTK: exemption reason only when VAT rate is 0%
                ShowWhen = property.Name == "VatExemptionReasonId" ? "VatDutyFree" : null
            });
        }

        if (page.EntityType == typeof(User))
        {
            fields.Add(new ListingField
            {
                Key = "Pin",
                Label = "PIN",
                Kind = "password",
                Value = string.Empty,
                Required = creating,
                Group = "Detalhe"
            });
            // Password is hashed/hidden; clear-text portal fields mirror the web UserEditDialog.
            fields.Add(new ListingField
            {
                Key = "PortalPassword",
                Label = Header("PortalPassword"),
                Kind = "password",
                Value = string.Empty,
                Required = creating,
                Group = "Detalhe"
            });
            fields.Add(new ListingField
            {
                Key = "PortalPasswordConfirm",
                Label = Header("PortalPasswordConfirm"),
                Kind = "password",
                Value = string.Empty,
                Required = creating,
                Group = "Detalhe"
            });
        }

        if (page.EntityType == typeof(Printer))
        {
            fields.Add(new ListingField
            {
                Key = ThermalPaper.FieldKey,
                Label = ThermalPaper.FieldLabel,
                Kind = "choice",
                Options = ThermalPaper.Labels,
                Value = ThermalPaper.LabelOf((entity as Printer)?.ThermalMaxCharsPerLineNormal),
                ReadOnly = page.CanEdit == false,
                Group = FieldGroup(page.EntityType, ThermalPaper.FieldKey)
            });
        }

        if (page.EntityType == typeof(Article) || page.EntityType == typeof(ArticleFamily) || page.EntityType == typeof(ArticleSubfamily))
        {
            var button = page.EntityType.GetProperty("Button")?.GetValue(entity) as Button;
            // GTK DialogArticle tab1 = Resx.global_record_main_detail ("Detalhes")
            var group = page.EntityType == typeof(Article) ? "Detalhes" : null;
            fields.Add(new ListingField
            {
                Key = "ButtonLabel",
                Label = Header("ButtonLabel"),
                Kind = "text",
                Value = button?.Label ?? string.Empty,
                Group = group
            });
            fields.Add(new ListingField
            {
                Key = "ButtonImage",
                Label = Header("ButtonImage"),
                Kind = "image",
                Value = button?.Image ?? string.Empty,
                Group = group
            });
        }

        if (page.EntityType == typeof(Article))
        {
            var modelIndex = fields.FindIndex(field => field.Key == "BarcodeLabelPrintModel");
            var modelValue = modelIndex >= 0 ? fields[modelIndex].Value : string.Empty;
            var modelLabel = BarcodeLabelModels.FirstOrDefault(item =>
                string.Equals(item.Model, modelValue, StringComparison.OrdinalIgnoreCase)).Label
                ?? BarcodeLabelModels[0].Label;
            var modelField = new ListingField
            {
                Key = "BarcodeLabelPrintModel",
                Label = Header("BarcodeLabelPrintModel"),
                Kind = "choice",
                Options = BarcodeLabelModels.Select(item => item.Label).ToList(),
                Value = modelLabel,
                Group = "Outros detalhes"
            };
            if (modelIndex >= 0)
            {
                fields[modelIndex] = modelField;
            }
            else
            {
                modelIndex = fields.Count;
                fields.Add(modelField);
            }

            fields.Insert(modelIndex + 1, new ListingField
            {
                Key = "AssociatedPrinterId",
                Label = Header("AssociatedPrinterId"),
                Kind = "lookup",
                Lookup = nameof(Printer),
                Value = string.Empty,
                Group = "Outros detalhes"
            });
        }

        return fields;
    }

    private static readonly (string Model, string Label)[] BarcodeLabelModels =
    [
        ("100x50", "Modelo para impressão de Código de barras 100*50"),
        ("40x30", "Modelo para impressão de Código de barras 40*30")
    ];

    private static string? FieldGroup(Type entityType, string propertyName)
    {
        if (entityType == typeof(UserProfile))
        {
            return "Perfil";
        }

        if (entityType == typeof(User))
        {
            return propertyName switch
            {
                "Name" or "Login" or "ProfileId" or "CommissionGroupId" or "DateOfContract" or "PasswordReset" or "Pin"
                    or "PortalPassword" or "PortalPasswordConfirm"
                    => "Detalhe",
                "Residence" or "Locality" or "City" or "ZipCode" or "ZipCpde" or "Phone" or "MobilePhone" or "Email"
                    => "Contactos",
                _ => "Outros"
            };
        }

        if (entityType == typeof(Customer))
        {
            return propertyName switch
            {
                "Address" or "Locality" or "ZipCode" or "City" or "CountryId"
                    or "Phone" or "MobilePhone" or "Fax" or "Email" or "WebSite"
                    => "Morada e contactos",
                "PriceTypeId" or "DiscountGroupId" or "DiscountType" or "Discount"
                    or "CardNumber" or "CardMode" or "CardCredit"
                    => "Comercial",
                _ => "Geral"
            };
        }

        if (entityType != typeof(Article))
        {
            return null;
        }

        // GTK DialogArticle AppendPage order / labels:
        // 1) global_record_main_detail ("Detalhes")
        // 2) dialog_edit_article_tab2_label ("Detalhes financeiros")
        // 3) dialog_edit_article_tab3_label ("Outros detalhes")
        // 4) dialog_edit_article_tab4_label1 ("Artigos Associados")
        // 5) global_serial_number ("Número de série")
        return propertyName switch
        {
            // Web ArticleEditDialog tab Detalhes: identification + classification + state flags
            "Ord" or "Order" or "Code" or "CodeDealer" or "Designation" or "FamilyId" or "SubfamilyId"
                or "TypeId" or "IsComposed" or "Favorite" or "UseWeighingBalance" or "Disabled"
                or "IsSdrPackaging" or "IsTicketing" or "UniqueArticles"
                or "MeasurementUnitId" or "SizeUnitId" or "CommissionGroupId" or "DiscountGroupId"
                => "Detalhes",
            "Price1" or "Price2" or "Price3" or "Price4" or "Price5" or "PriceWithVat" or "Discount"
                or "PVPVariable" or "ClassId" or "VatOnTableId" or "VatDirectSellingId" or "VatExemptionReasonId"
                => "Detalhes financeiros",
            // Barcode lives on GTK tab3 (Outros), not tab1
            _ => "Outros detalhes"
        };
    }

    /// <summary>Stable article editor tab order (GTK AppendPage order; reflection must not decide).</summary>
    public static IReadOnlyList<string> ArticleTabOrder { get; } =
    [
        "Detalhes",
        "Detalhes financeiros",
        "Outros detalhes",
        "Artigos Associados",
        "Número de série"
    ];

    /// <summary>Stable user editor tab order (GTK-style; reflection must not decide).</summary>
    public static IReadOnlyList<string> UserTabOrder { get; } =
    [
        "Detalhe",
        "Contactos",
        "Outros"
    ];

    /// <summary>Stable customer editor tab order (reflection must not decide).</summary>
    public static IReadOnlyList<string> CustomerTabOrder { get; } =
    [
        "Geral",
        "Morada e contactos",
        "Comercial"
    ];

    private static List<ListingColumn> PickColumns(IReadOnlyList<ListingField> fields)
    {
        var preferred = new[]
        {
            "Code", "Designation", "Name", "Token", "Acronym", "Number", "RefNo", "FiscalNumber",
            "Barcode", "Value", "Quantity", "Status", "Year", "Email", "Phone"
        };
        var ordered = new List<ListingField>();
        foreach (var name in preferred)
        {
            var field = fields.FirstOrDefault(item => item.Key == name);
            if (field is not null)
            {
                ordered.Add(field);
            }
        }

        foreach (var field in fields)
        {
            if (ordered.Any(item => item.Key == field.Key) == false)
            {
                ordered.Add(field);
            }
        }

        return ordered.Select(field => new ListingColumn
        {
            Key = field.Key,
            Header = field.Label,
            Visible = true
        }).ToList();
    }

    private async Task<Dictionary<string, Dictionary<Guid, string>>> LoadLookupsAsync(LogicPOSDbContext database, Type entityType, IReadOnlyList<ListingColumn> columns, CancellationToken cancellationToken)
    {
        var maps = new Dictionary<string, Dictionary<Guid, string>>(StringComparer.Ordinal);
        foreach (var column in columns.Where(item => item.Key.EndsWith("Id", StringComparison.Ordinal)))
        {
            var type = LookupType(entityType, column.Key);
            if (type is null || maps.ContainsKey(column.Key))
            {
                continue;
            }

            // Direct EF projections for article FKs (avoids reflection/materialize edge cases that left raw Guids in the grid).
            if (type == typeof(ArticleSubfamily))
            {
                maps[column.Key] = await database.ArticleSubfamilies.AsNoTracking()
                    .Select(row => new { row.Id, row.Designation, row.Code })
                    .ToDictionaryAsync(
                        row => row.Id,
                        row => FirstNonEmpty(row.Designation, row.Code) ?? row.Id.ToString(),
                        cancellationToken);
                continue;
            }

            if (type == typeof(ArticleFamily))
            {
                maps[column.Key] = await database.ArticleFamilies.AsNoTracking()
                    .Select(row => new { row.Id, row.Designation, row.Code })
                    .ToDictionaryAsync(
                        row => row.Id,
                        row => FirstNonEmpty(row.Designation, row.Code) ?? row.Id.ToString(),
                        cancellationToken);
                continue;
            }

            if (type == typeof(ArticleType))
            {
                maps[column.Key] = await database.ArticleTypes.AsNoTracking()
                    .Select(row => new { row.Id, row.Designation, row.Code })
                    .ToDictionaryAsync(
                        row => row.Id,
                        row => FirstNonEmpty(row.Designation, row.Code) ?? row.Id.ToString(),
                        cancellationToken);
                continue;
            }

            // Include soft-deleted rows so FK cells still resolve to a designation/code.
            var rows = await MaterializeLookupAsync(database, type, cancellationToken);
            maps[column.Key] = rows
                .Cast<object>()
                .GroupBy(ReadId)
                .Where(group => group.Key != Guid.Empty)
                .ToDictionary(group => group.Key, group => DisplayLabel(group.First()));
        }

        return maps;
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value) == false)
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static string ReadCell(object entity, string propertyName, IReadOnlyDictionary<string, Dictionary<Guid, string>> lookups)
    {
        var property = entity.GetType().GetProperty(propertyName);
        if (property is null)
        {
            return string.Empty;
        }

        if (lookups.TryGetValue(propertyName, out var map))
        {
            var id = ReadGuidValue(property.GetValue(entity));
            return id != Guid.Empty && map.TryGetValue(id, out var label) ? label : string.Empty;
        }

        // Never paint raw Guids for foreign-key columns when the lookup map was not loaded.
        if (propertyName.EndsWith("Id", StringComparison.Ordinal) && IsGuidProperty(property.PropertyType))
        {
            return string.Empty;
        }

        var raw = ReadRaw(entity, property);
        var value = property.GetValue(entity);
        if (value is Enum enumValue)
        {
            return ListingEnumDisplay.Label(enumValue);
        }

        if (entity is PaymentCondition && propertyName == "Designation")
        {
            return PaymentConditionLabels.Display(raw);
        }

        return raw;
    }

    private static bool IsGuidProperty(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying == typeof(Guid);
    }

    private static Guid ReadGuidValue(object? value) => value switch
    {
        Guid guid => guid,
        _ => Guid.Empty
    };

    private static string ReadRaw(object entity, PropertyInfo property)
    {
        var value = property.GetValue(entity);
        if (value is null)
        {
            return string.Empty;
        }

        if (value is ArticlePrice price)
        {
            return FormDecimal.Format(price.Value, FormDecimalKind.Money);
        }

        if (value is decimal or double or float
            && (FormDecimal.IsQuantityKey(property.Name) || FormDecimal.IsMoneyKey(property.Name)))
        {
            return FormDecimal.Format(Convert.ToDecimal(value, CultureInfo.InvariantCulture), FormDecimal.KindFor(property.Name));
        }

        if (value is bool flag)
        {
            return flag ? "Sim" : "Não";
        }

        if (value is DateTime date)
        {
            return date == default ? string.Empty : UiDateTimeFormat.FormatShortDateTime(date);
        }

        if (value is decimal number)
        {
            return number.ToString("0.##", CultureInfo.CurrentCulture);
        }

        if (value is Enum)
        {
            // Editor Value must stay the CLR name so the combo can select and save it.
            return value.ToString() ?? string.Empty;
        }

        return Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;
    }

    private static string? ApplyFields(Type type, object entity, IReadOnlyDictionary<string, string> fields)
    {
        ApplyButton(entity, fields);
        ApplyDisabled(entity, fields);
        foreach (var pair in fields)
        {
            if (pair.Key is "Pin" or "Disabled" or "PortalPassword" or "PortalPasswordConfirm")
            {
                continue;
            }

            if (pair.Key == ThermalPaper.FieldKey && entity is Printer printer)
            {
                var columns = ThermalPaper.Columns(pair.Value);
                printer.ThermalMaxCharsPerLineNormal = columns.Normal;
                printer.ThermalMaxCharsPerLineNormalBold = columns.Bold;
                printer.ThermalMaxCharsPerLineSmall = columns.Small;
                continue;
            }

            if (pair.Key == "AssociatedPrinterId")
            {
                continue;
            }

            if (TryApplyArticlePriceField(type, entity, pair.Key, pair.Value, out var priceError))
            {
                if (priceError is not null)
                {
                    return priceError;
                }

                continue;
            }

            var property = type.GetProperty(pair.Key);
            if (property is null || property.CanWrite == false)
            {
                continue;
            }

            if (pair.Key == "BarcodeLabelPrintModel" && entity is Article)
            {
                var model = BarcodeLabelModels.FirstOrDefault(item =>
                    string.Equals(item.Label, pair.Value, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Model, pair.Value, StringComparison.OrdinalIgnoreCase)).Model;
                property.SetValue(entity, string.IsNullOrWhiteSpace(model) ? "100x50" : model);
                continue;
            }

            if (TryApplyMeasuredNumber(entity, property, pair.Value, out var measuredError))
            {
                if (measuredError is not null)
                {
                    return measuredError;
                }

                continue;
            }

            var converted = ConvertValue(property.PropertyType, pair.Value);
            if (converted.Failed)
            {
                return $"Valor inválido em {Header(pair.Key)}.";
            }

            property.SetValue(entity, converted.Value);
        }

        return null;
    }

    private static bool TryApplyMeasuredNumber(object entity, PropertyInfo property, string raw, out string? error)
    {
        error = null;
        if (FormDecimal.IsQuantityKey(property.Name) == false && FormDecimal.IsMoneyKey(property.Name) == false)
        {
            return false;
        }

        var underlying = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (underlying != typeof(decimal) && underlying != typeof(float) && underlying != typeof(double))
        {
            return false;
        }

        var kind = FormDecimal.KindFor(property.Name);
        if (string.IsNullOrWhiteSpace(raw))
        {
            if (FormDecimal.ValueWhenEmpty(property.Name) is decimal emptyValue)
            {
                if (Nullable.GetUnderlyingType(property.PropertyType) is not null && emptyValue == 0m)
                {
                    property.SetValue(entity, null);
                }
                else
                {
                    object emptyStored = underlying == typeof(float) ? (float)emptyValue
                        : underlying == typeof(double) ? (double)emptyValue
                        : emptyValue;
                    property.SetValue(entity, emptyStored);
                }

                return true;
            }

            error = $"Indique {Header(property.Name)}.";
            return true;
        }

        if (FormDecimal.TryParse(raw, kind, out var number, out var issue) == false)
        {
            error = issue switch
            {
                FormDecimalIssue.AmbiguousThousands => FormDecimal.MoneyRule,
                FormDecimalIssue.TooManyDecimals => FormDecimal.QuantityRule,
                _ => $"Valor inválido em {Header(property.Name)}."
            };
            return true;
        }

        object stored = underlying == typeof(float) ? (float)number : underlying == typeof(double) ? (double)number : number;
        property.SetValue(entity, stored);
        return true;
    }

    /// <summary>Maps the editor Disabled checkbox onto inactive. Logical delete is left unchanged.</summary>
    private static void ApplyDisabled(object entity, IReadOnlyDictionary<string, string> fields)
    {
        if (fields.TryGetValue("Disabled", out var raw) == false || entity is not Article article)
        {
            return;
        }

        ArticleListingVisibility.Apply(article, raw);
    }

    /// <summary>Writes the POS button label and image stored on the Button complex property.</summary>
    private static void ApplyButton(object entity, IReadOnlyDictionary<string, string> fields)
    {
        if (fields.ContainsKey("ButtonLabel") == false && fields.ContainsKey("ButtonImage") == false)
        {
            return;
        }

        var property = entity.GetType().GetProperty("Button");
        if (property is null || property.PropertyType != typeof(Button) || property.CanWrite == false)
        {
            return;
        }

        var current = property.GetValue(entity) as Button;
        var button = new Button
        {
            Label = current?.Label,
            Image = current?.Image,
            ImageExtension = current?.ImageExtension
        };
        if (fields.TryGetValue("ButtonLabel", out var label))
        {
            button.Label = label;
        }

        if (fields.TryGetValue("ButtonImage", out var image))
        {
            button.Image = string.IsNullOrWhiteSpace(image) ? null : image;
        }

        if (fields.TryGetValue("ButtonImageExtension", out var extension))
        {
            if (string.IsNullOrWhiteSpace(extension) == false)
            {
                button.ImageExtension = extension;
            }
            else if (string.IsNullOrWhiteSpace(button.Image))
            {
                button.ImageExtension = null;
            }
        }

        property.SetValue(entity, button);
    }

    /// <summary>
    /// Applies PriceN / PriceNPromotion / PriceNUsePromotion onto ArticlePrice (GTK price table).
    /// </summary>
    private static bool TryApplyArticlePriceField(Type type, object entity, string key, string value, out string? error)
    {
        error = null;
        if (key.Length < 6
            || key.StartsWith("Price", StringComparison.Ordinal) == false
            || key[5] is < '1' or > '5')
        {
            return false;
        }

        var suffix = key.Length == 6 ? string.Empty : key[6..];
        if (suffix is not ("" or "Promotion" or "UsePromotion"))
        {
            return false;
        }

        var property = type.GetProperty($"Price{key[5]}");
        if (property is null || property.PropertyType != typeof(ArticlePrice) || property.CanWrite == false)
        {
            return false;
        }

        var price = property.GetValue(entity) as ArticlePrice ?? ArticlePrice.Default();
        if (suffix == "UsePromotion")
        {
            price.UsePromotion = value is "true" or "True" or "1" or "Sim";
            property.SetValue(entity, price);
            return true;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            if (suffix == "Promotion")
            {
                price.PromotionValue = 0;
            }
            else
            {
                price.Value = 0;
            }

            property.SetValue(entity, price);
            return true;
        }

        if (FormDecimal.TryParse(value, FormDecimalKind.Money, out var amount, out var issue) == false)
        {
            error = issue == FormDecimalIssue.AmbiguousThousands
                ? FormDecimal.MoneyRule
                : $"Valor inválido em {Header(key)}.";
            return true;
        }

        if (suffix == "Promotion")
        {
            price.PromotionValue = amount;
        }
        else
        {
            price.Value = amount;
        }

        property.SetValue(entity, price);
        return true;
    }

    private static void PrepareNextCode(Type type, object entity, LogicPOSDbContext database)
    {
        var code = type.GetProperty("Code");
        if (code is null || code.PropertyType != typeof(string))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(code.GetValue(entity) as string))
        {
            code.SetValue(entity, NextCode(database, type));
        }
    }

    /// <summary>
    /// New-article editor: seed prices/button and next code only.
    /// Does not call <see cref="DefaultString"/> so Designation stays empty for the user to fill.
    /// </summary>
    private static void PrepareArticleNewEditor(Type type, object entity, LogicPOSDbContext database)
    {
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.CanWrite == false)
            {
                continue;
            }

            if (property.PropertyType == typeof(Button) && property.GetValue(entity) is null)
            {
                property.SetValue(entity, new Button());
            }

            if (property.PropertyType == typeof(ArticlePrice) && property.GetValue(entity) is null)
            {
                property.SetValue(entity, ArticlePrice.Default());
            }
        }

        PrepareNextCode(type, entity, database);
    }

    private static void PrepareRequired(Type type, object entity, LogicPOSDbContext database)
    {
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.CanWrite == false)
            {
                continue;
            }

            if (property.PropertyType == typeof(Button) && property.GetValue(entity) is null)
            {
                property.SetValue(entity, new Button());
            }

            if (property.PropertyType == typeof(ArticlePrice) && property.GetValue(entity) is null)
            {
                property.SetValue(entity, ArticlePrice.Default());
            }

            if (property.PropertyType == typeof(string) && property.Name != "Code" && IsRequired(property) && string.IsNullOrWhiteSpace(property.GetValue(entity) as string))
            {
                property.SetValue(entity, DefaultString(type, property.Name, entity));
            }
        }

        PrepareNextCode(type, entity, database);
    }

    private static string DefaultString(Type type, string property, object entity)
    {
        if (property is "Code" or "Acronym" or "HardwareId" or "Login" or "Token" or "RefNo")
        {
            return "S" + DateTime.Now.ToString("HHmmssfff");
        }

        if (type == typeof(VatRate))
        {
            return property switch
            {
                "TaxType" => "IVA",
                "TaxCode" => "NOR",
                "CountryRegion" => "PT",
                "Description" => ReadString(entity, "Designation"),
                _ => "SMOKE"
            };
        }

        if (property == "FiscalNumber")
        {
            return "999999990";
        }

        var designation = ReadString(entity, "Designation");
        if (string.IsNullOrWhiteSpace(designation) == false && property is "Description" or "Message")
        {
            return designation;
        }

        return string.IsNullOrWhiteSpace(designation) ? "SMOKE" : designation;
    }

    private static string NextCode(LogicPOSDbContext database, Type type)
    {
        var rows = ((System.Collections.IEnumerable)QueryableSet(database, type)).Cast<object>().ToList();
        var max = 0;
        foreach (var row in rows)
        {
            var code = ReadString(row, "Code");
            if (int.TryParse(code, out var number) && number > max)
            {
                max = number;
            }
        }

        return (max + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Listing Save bypasses Domain <c>CustomerCreator</c>; apply the same Portuguese NIF
    /// rules used on the Domain create/update path (U-12).
    /// </summary>
    private static async Task<string?> ValidateCustomerFiscalNumberAsync(
        LogicPOSDbContext database,
        Customer customer,
        CancellationToken cancellationToken)
    {
        string? countryCode2 = null;
        if (customer.CountryId != Guid.Empty)
        {
            countryCode2 = await database.Countries.AsNoTracking()
                .Where(item => item.Id == customer.CountryId)
                .Select(item => item.Code2)
                .FirstOrDefaultAsync(cancellationToken);
        }

        if (PortugueseNif.AppliesToCountry(countryCode2) == false)
        {
            return null;
        }

        return PortugueseNif.IsValid(customer.FiscalNumber)
            ? null
            : "Invalid Portuguese fiscal number (NIF).";
    }

    /// <summary>
    /// Listing Save bypasses Domain <c>CustomerCreator</c>; mirror its name/fiscal uniqueness
    /// so «Consumidor Final» (and any NIF) cannot be inserted twice.
    /// </summary>
    private static async Task<string?> FindCustomerCreateConflictAsync(
        LogicPOSDbContext database,
        Customer customer,
        CancellationToken cancellationToken)
    {
        var name = customer.Name?.Trim() ?? string.Empty;
        var fiscal = customer.FiscalNumber?.Trim() ?? string.Empty;
        if (name.Length > 0
            && await database.Customers.AsNoTracking()
                .AnyAsync(item => item.IsDeleted == false && item.Name == name, cancellationToken))
        {
            return $"Nome '{name}' já existe.";
        }

        if (fiscal.Length > 0
            && await database.Customers.AsNoTracking()
                .AnyAsync(item => item.IsDeleted == false && item.FiscalNumber == fiscal, cancellationToken))
        {
            return $"Número fiscal '{fiscal}' já existe.";
        }

        return null;
    }

    /// <summary>
    /// Listing Save bypasses <c>PrinterCreator</c>. Mirror designation uniqueness only;
    /// the Windows printer name (<c>NetworkName</c>) may be shared.
    /// </summary>
    private static async Task<string?> FindPrinterDesignationConflictAsync(
        LogicPOSDbContext database,
        Printer printer,
        CancellationToken cancellationToken)
    {
        var designations = await database.Printers.AsNoTracking()
            .Where(item => item.Id != printer.Id)
            .Select(item => item.Designation)
            .ToListAsync(cancellationToken);
        return PrinterDesignationRules.ConflictMessage(printer.Designation, designations);
    }

    private async Task<string?> FillForeignKeysAsync(LogicPOSDbContext database, Type type, object entity, CancellationToken cancellationToken)
    {
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.PropertyType != typeof(Guid) || property.Name is "Id" or "CreatedBy" or "UpdatedBy" or "CreatedWhere" or "UpdatedWhere")
            {
                continue;
            }

            if (property.GetValue(entity) is Guid current && current != Guid.Empty)
            {
                continue;
            }

            if (type == typeof(User) && property.Name == "ProfileId")
            {
                return "Indique o perfil.";
            }

            var target = LookupType(type, property.Name);
            if (target is null)
            {
                continue;
            }

            if (property.Name == "CountryId" && target == typeof(Country))
            {
                var preferred = await CompanyCountryResolver.ResolveAsync(database, cancellationToken, _system.GetCountryCode2());
                if (preferred is { } country)
                {
                    property.SetValue(entity, country.Id);
                    continue;
                }
            }

            var rows = await MaterializeAsync(database, target, cancellationToken);
            var first = rows.Cast<object>().FirstOrDefault(row => ReadBool(row, "IsDeleted") == false);
            if (first is null)
            {
                return $"Crie primeiro um registo de {Header(target.Name)}.";
            }

            property.SetValue(entity, ReadGuid(first, "Id"));
        }

        return null;
    }

    private void ApplyPin(User user, IReadOnlyDictionary<string, string> fields, bool creating)
    {
        fields.TryGetValue("Pin", out var pin);
        if (string.IsNullOrWhiteSpace(pin))
        {
            if (creating)
            {
                user.AccessPin = _passwords.HashPassword("1234");
                user.PasswordReset = true;
            }

            return;
        }

        user.AccessPin = _passwords.HashPassword(pin);
        user.PasswordReset = false;
    }

    /// <summary>
    /// Sets User.Password (web/portal). Empty on edit keeps the current hash; create requires min 8 chars (web parity).
    /// </summary>
    private string? ApplyPortalPassword(User user, IReadOnlyDictionary<string, string> fields, bool creating)
    {
        fields.TryGetValue("PortalPassword", out var password);
        fields.TryGetValue("PortalPasswordConfirm", out var confirm);
        password = (password ?? string.Empty).Trim();
        confirm = (confirm ?? string.Empty).Trim();

        if (password.Length == 0 && confirm.Length == 0)
        {
            if (creating)
            {
                return "Indique a palavra-passe do portal (mínimo 8 caracteres).";
            }

            return null;
        }

        if (password.Length == 0 || confirm.Length == 0)
        {
            return "Preencha a palavra-passe do portal e a confirmação, ou deixe ambas em branco.";
        }

        if (PortalPasswordRules.IsStrongEnough(password) == false)
        {
            return $"A palavra-passe do portal tem de ter pelo menos {PortalPasswordRules.MinimumLength} caracteres.";
        }

        if (string.Equals(password, confirm, StringComparison.Ordinal) == false)
        {
            return "A confirmação da palavra-passe do portal não coincide.";
        }

        user.Password = _passwords.HashPassword(password);
        user.PasswordReset = false;
        user.PasswordResetDate = DateTime.Now;
        return null;
    }

    private async Task<ListingSaveResult> CommunicateSeriesAtAsync(Guid? id, CancellationToken cancellationToken)
    {
        if (id is null || id == Guid.Empty)
        {
            return ListingSaveResult.Fail("Selecione a série.");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var series = await database.DocumentSeries
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id.Value && item.IsDeleted == false, cancellationToken);
        if (series is null)
        {
            return ListingSaveResult.Fail("Série não encontrada.");
        }

        if (string.IsNullOrWhiteSpace(series.ATDocCodeValidationSeries) == false)
        {
            return ListingSaveResult.Ok(
                id.Value,
                $"A série «{series.Acronym}» já está comunicada à AT.{Environment.NewLine}Código: {series.ATDocCodeValidationSeries}{Environment.NewLine}Não foi enviada nova comunicação.");
        }

        return await FiscalAsync(module => module.RegisterSeriesAsync(id.Value, cancellationToken), cancellationToken);
    }

    private async Task<ListingSaveResult> FiscalAsync(Func<IFiscalModule, Task<string?>> call, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var module = scope.ServiceProvider.GetService<IFiscalModule>() ?? new NullFiscalModule();
        var message = await call(module);
        if (string.IsNullOrWhiteSpace(message))
        {
            return ListingSaveResult.Ok(Guid.Empty, "Operação fiscal concluída.");
        }

        return File.Exists(message)
            ? ListingSaveResult.Ok(Guid.Empty, message)
            : ListingSaveResult.Fail(message);
    }

    private async Task<ListingSaveResult> ExportSaftRangeAsync(DateTime start, DateTime end, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var module = scope.ServiceProvider.GetService<IFiscalModule>() ?? new NullFiscalModule();
        var export = await module.ExportSaftAsync(start, end, cancellationToken);
        return await FinalizeSaftExportAsync(export, cancellationToken);
    }

    private Task<ListingSaveResult> ExportSaftMonthAsync(CancellationToken cancellationToken)
    {
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
        return ExportSaftRangeAsync(first, first.AddMonths(1).AddDays(-1), cancellationToken);
    }

    private async Task<ListingSaveResult> FinalizeSaftExportAsync(SaftExportResult export, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(export.Error) == false)
        {
            return ListingSaveResult.Fail(export.Error);
        }

        if (string.IsNullOrWhiteSpace(export.Path) || File.Exists(export.Path) == false)
        {
            return ListingSaveResult.Ok(Guid.Empty, "Operação fiscal concluída.", export.ValidationNotice);
        }

        var folder = await GetPreferenceValueAsync(SaftExportPaths.PreferenceToken, cancellationToken);
        if (SaftExportPaths.TrySaveToFolder(export.Path, folder, out var savedPath))
        {
            return ListingSaveResult.Ok(Guid.Empty, savedPath, export.ValidationNotice);
        }

        // Avalonia asks the user where to save; keep the API/plugin temp path in Message.
        return ListingSaveResult.Ok(Guid.Empty, export.Path, export.ValidationNotice, needsSaveAs: true);
    }

    private static ListingSnapshot NoticePage(PageSpec page)
    {
        var label = page.Actions.FirstOrDefault()?.Label ?? page.Title;
        return new ListingSnapshot
        {
            Title = page.Title,
            Columns =
            [
                new ListingColumn { Key = "Operação", Header = "Operação" },
                new ListingColumn { Key = "Estado", Header = "Estado" }
            ],
            Rows =
            [
                new ListingRow
                {
                    Id = Guid.Empty,
                    Values = new Dictionary<string, string>
                    {
                        ["Operação"] = label,
                        ["Estado"] = "Pronta"
                    }
                }
            ],
            Notice = page.Filter
        };
    }

    private static DateTime ParseStart(string? extra)
    {
        var part = (extra ?? string.Empty).Split('|').FirstOrDefault();
        return DateTime.TryParse(part, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.Date
            : new DateTime(DateTime.Today.Year, 1, 1);
    }

    private static DateTime ParseEnd(string? extra)
    {
        var parts = (extra ?? string.Empty).Split('|');
        var part = parts.Length > 1 ? parts[1] : parts[0];
        return DateTime.TryParse(part, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.Date
            : DateTime.Today;
    }

    /// <summary>
    /// Web ArticleEditDialog keeps Família and Subfamília as separate lookups; Article only stores SubfamilyId.
    /// </summary>
    private static async Task EnsureArticleFamilyFieldAsync(
        LogicPOSDbContext database,
        List<ListingField> fields,
        Article article,
        CancellationToken cancellationToken)
    {
        if (fields.Any(field => field.Key == "FamilyId"))
        {
            return;
        }

        Guid? familyId = null;
        if (article.SubfamilyId != Guid.Empty)
        {
            familyId = await database.ArticleSubfamilies.AsNoTracking()
                .Where(item => item.Id == article.SubfamilyId)
                .Select(item => (Guid?)item.FamilyId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var familyField = new ListingField
        {
            Key = "FamilyId",
            Label = Header("FamilyId"),
            Kind = "lookup",
            Lookup = nameof(ArticleFamily),
            Value = familyId is Guid id && id != Guid.Empty ? id.ToString() : string.Empty,
            Group = "Detalhes"
        };
        var subfamilyIndex = fields.FindIndex(field => field.Key == "SubfamilyId");
        if (subfamilyIndex >= 0)
        {
            fields.Insert(subfamilyIndex, familyField);
        }
        else
        {
            fields.Add(familyField);
        }
    }

    private static async Task AddArticleExtrasAsync(LogicPOSDbContext database, List<ListingField> fields, Article article, Guid articleId, CancellationToken cancellationToken)
    {
        var children = await database.ArticleCompositions.AsNoTracking()
            .Where(item => item.ParentId == articleId && item.IsDeleted == false)
            .OrderBy(item => item.CreatedAt)
            .Select(item => new { item.ChildId, item.Quantity })
            .ToListAsync(cancellationToken);
        if (children.Count == 0)
        {
            AddCompositionRow(fields, 0, null, 1m);
        }
        else
        {
            for (var index = 0; index < children.Count; index++)
            {
                AddCompositionRow(fields, index, children[index].ChildId, children[index].Quantity);
            }
        }
        var serials = await database.WarehouseArticles.AsNoTracking()
            .Where(item => item.ArticleId == articleId && item.IsDeleted == false && item.SerialNumber != null && item.SerialNumber != "")
            .Select(item => item.SerialNumber!)
            .Take(20)
            .ToListAsync(cancellationToken);
        fields.Add(new ListingField
        {
            Key = "SerialNotice",
            Label = Header("SerialNotice"),
            Kind = "multiline",
            ReadOnly = true,
            Group = "Número de série",
            ShowWhen = "UniqueArticles",
            Value = serials.Count == 0 ? "Ainda não há números de série neste artigo." : string.Join(", ", serials)
        });

        var printerId = await database.PrinterAssociations.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.EntityId == articleId)
            .Select(item => (Guid?)item.PrinterId)
            .FirstOrDefaultAsync(cancellationToken);
        var printerField = fields.FirstOrDefault(field => field.Key == "AssociatedPrinterId");
        if (printerField is not null)
        {
            printerField.Value = printerId is Guid id && id != Guid.Empty ? id.ToString() : string.Empty;
        }

        _ = article;
    }

    private static void AddEmptyCompositionRow(List<ListingField> fields) => AddCompositionRow(fields, 0, null, 1m);

    private static void AddCompositionRow(List<ListingField> fields, int index, Guid? childId, decimal quantity)
    {
        fields.Add(new ListingField
        {
            Key = "ChildArticleId:" + index.ToString(CultureInfo.InvariantCulture),
            Label = Header("ChildArticleId"),
            Kind = "lookup",
            Lookup = "Article",
            Group = "Artigos Associados",
            ShowWhen = "IsComposed",
            Value = childId is Guid id && id != Guid.Empty ? id.ToString() : string.Empty
        });
        fields.Add(new ListingField
        {
            Key = "ChildQuantity:" + index.ToString(CultureInfo.InvariantCulture),
            Label = Header("ChildQuantity"),
            Kind = "text",
            Group = "Artigos Associados",
            ShowWhen = "IsComposed",
            Value = FormDecimal.Format(quantity, FormDecimalKind.Quantity)
        });
    }

    private static async Task<string?> SaveArticlePrinterAsync(
        LogicPOSDbContext database,
        Guid articleId,
        IReadOnlyDictionary<string, string> fields,
        CancellationToken cancellationToken)
    {
        if (fields.TryGetValue("AssociatedPrinterId", out var raw) == false)
        {
            return null;
        }

        Guid? printerId = null;
        if (string.IsNullOrWhiteSpace(raw) == false)
        {
            if (Guid.TryParse(raw, out var parsed) == false || parsed == Guid.Empty)
            {
                return "Impressora de etiquetas inválida.";
            }

            var exists = await database.Printers.AsNoTracking()
                .AnyAsync(item => item.Id == parsed && item.IsDeleted == false, cancellationToken);
            if (exists == false)
            {
                return "Impressora de etiquetas não encontrada.";
            }

            printerId = parsed;
        }

        var links = await database.PrinterAssociations
            .Where(item => item.EntityId == articleId && item.IsDeleted == false)
            .ToListAsync(cancellationToken);
        if (printerId is null)
        {
            foreach (var link in links)
            {
                link.IsDeleted = true;
                link.DeletedAt = DateTime.Now;
                link.UpdatedAt = DateTime.Now;
            }

            return null;
        }

        var current = links.FirstOrDefault();
        if (current is null)
        {
            database.PrinterAssociations.Add(new PrinterAssociation
            {
                PrinterId = printerId.Value,
                EntityId = articleId
            });
            return null;
        }

        current.PrinterId = printerId.Value;
        current.UpdatedAt = DateTime.Now;
        foreach (var extra in links.Skip(1))
        {
            extra.IsDeleted = true;
            extra.DeletedAt = DateTime.Now;
            extra.UpdatedAt = DateTime.Now;
        }

        return null;
    }

    private static async Task<string?> SaveArticleChildrenAsync(LogicPOSDbContext database, Guid articleId, IReadOnlyDictionary<string, string> fields, CancellationToken cancellationToken)
    {
        var plan = ArticleFormRules.PlanComposition(fields, articleId);
        if (plan.Error is not null)
        {
            return plan.Error;
        }

        if (plan.ClearExisting == false && plan.Lines.Count == 0)
        {
            return null;
        }

        var existing = await database.ArticleCompositions
            .Where(item => item.ParentId == articleId && item.IsDeleted == false)
            .ToListAsync(cancellationToken);
        var keep = new HashSet<Guid>();
        foreach (var line in plan.Lines)
        {
            keep.Add(line.ChildId);
            var row = existing.FirstOrDefault(item => item.ChildId == line.ChildId);
            if (row is null)
            {
                database.ArticleCompositions.Add(new ArticleComposition
                {
                    ParentId = articleId,
                    ChildId = line.ChildId,
                    Quantity = line.Quantity
                });
                continue;
            }

            row.Quantity = line.Quantity;
            row.UpdatedAt = DateTime.Now;
        }

        foreach (var row in existing.Where(item => keep.Contains(item.ChildId) == false))
        {
            row.IsDeleted = true;
            row.DeletedAt = DateTime.Now;
            row.UpdatedAt = DateTime.Now;
        }

        return null;
    }

    private async Task<string> CompanyCountryIdAsync(LogicPOSDbContext database, string? designation, CancellationToken cancellationToken)
    {
        var storedId = await database.PreferenceParameters.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Token == "COMPANY_COUNTRY_OID")
            .Select(item => item.Value)
            .FirstOrDefaultAsync(cancellationToken);
        if (Guid.TryParse(storedId, out var countryId) && countryId != Guid.Empty
            && await database.Countries.AsNoTracking().AnyAsync(item => item.Id == countryId && item.IsDeleted == false, cancellationToken))
        {
            return countryId.ToString();
        }

        if (string.IsNullOrWhiteSpace(designation))
        {
            return string.Empty;
        }

        var match = await database.Countries.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Designation == designation)
            .Select(item => item.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return match == Guid.Empty ? string.Empty : match.ToString();
    }

    private static async Task<string?> ApplyCompanyCountryAsync(
        LogicPOSDbContext database,
        PreferenceParameter companyCountry,
        IReadOnlyDictionary<string, string> fields,
        CancellationToken cancellationToken)
    {
        if (fields.TryGetValue("Value", out var raw) == false || string.IsNullOrWhiteSpace(raw))
        {
            return "Escolha o país.";
        }

        var country = Guid.TryParse(raw, out var countryId) && countryId != Guid.Empty
            ? await database.Countries.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == countryId && item.IsDeleted == false, cancellationToken)
            : await database.Countries.AsNoTracking()
                .FirstOrDefaultAsync(item => item.IsDeleted == false && item.Designation == raw.Trim(), cancellationToken);
        if (country is null)
        {
            return "País inválido.";
        }

        companyCountry.Value = country.Designation;
        var related = await database.PreferenceParameters
            .Where(item => item.IsDeleted == false && (item.Token == "COMPANY_COUNTRY_OID" || item.Token == "COMPANY_COUNTRY_CODE2"))
            .ToListAsync(cancellationToken);
        WriteCountryParameter(database, related, "COMPANY_COUNTRY_OID", country.Id.ToString());
        WriteCountryParameter(database, related, "COMPANY_COUNTRY_CODE2", country.Code2);
        return null;
    }

    private static void WriteCountryParameter(LogicPOSDbContext database, List<PreferenceParameter> related, string token, string value)
    {
        var row = related.FirstOrDefault(item => string.Equals(item.Token, token, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            row = new PreferenceParameter
            {
                Id = Guid.NewGuid(),
                Token = token,
                Code = token == "COMPANY_COUNTRY_OID" ? "71" : "80",
                Order = token == "COMPANY_COUNTRY_OID" ? 71u : 80u,
                Required = true,
                RegEx = token == "COMPANY_COUNTRY_OID" ? "RegexGuid" : "RegexAlfaCountryCode2",
                ResourceString = token == "COMPANY_COUNTRY_OID" ? "prefparam_company_country_oid" : "prefparam_company_country_code2",
                FormType = 1,
                InputType = LogicPOS.Domain.Enums.PreferenceParameterInputType.Text,
                CreatedAt = DateTime.Now
            };
            database.PreferenceParameters.Add(row);
        }

        row.Value = value;
        row.UpdatedAt = DateTime.Now;
    }

    private static bool CanRemove(object entity)
    {
        if (entity is User user && user.Name is "Proprietário" or "Utilizador")
        {
            return false;
        }

        if (entity is Terminal terminal && terminal.IsDefault)
        {
            return false;
        }

        if (entity is PreferenceParameter)
        {
            return false;
        }

        return true;
    }

    private bool MatchesFilter(PageSpec page, object row)
    {
        if (page.EntityType == typeof(WorkSessionPeriod) && row is WorkSessionPeriod period)
        {
            return WorkSessionListing.Include(period.Type, period.Status);
        }

        if (page.EntityType != typeof(PreferenceParameter) || row is not PreferenceParameter parameter)
        {
            return true;
        }

        // AGT-FE rows only for Angola; SERVICE_AT_* (AT credentials) only for Portugal.
        if (FiscalFeatures.IsPreferenceVisible(parameter.Token, _system.Country) == false)
        {
            return false;
        }

        if (string.Equals(parameter.Token, DemoDataParameterTokens.Enabled, StringComparison.OrdinalIgnoreCase)
            && _license.Demo == false)
        {
            return false;
        }

        // Hidden bookkeeping token for demo generation — never list in BO.
        if (string.Equals(parameter.Token, DemoDataParameterTokens.LastGeneratedDate, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var company = parameter.Token.StartsWith("COMPANY", StringComparison.OrdinalIgnoreCase)
            || parameter.Token.StartsWith("REPORT", StringComparison.OrdinalIgnoreCase)
            || parameter.Token.StartsWith("AGT_FE", StringComparison.OrdinalIgnoreCase);
        return page.Filter == "company" ? company : company == false;
    }

    private static bool IsTruthyPreference(string? value) =>
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
        || value == "1"
        || string.Equals(value, "sim", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Ensures Lei PT company fiscal-mark preferences exist. Idempotent for Id and Token:
    /// skips when either already exists and tolerates concurrent inserts (UNIQUE races).
    /// </summary>
    internal static async Task EnsureLeiPtCompanyFiscalMarksAsync(LogicPOSDbContext database, CancellationToken cancellationToken)
    {
        // Guids must not collide with seeded PreferenceParameters.Id values (e.g. SYSTEM_CURRENCY_OID).
        var marks = new (Guid Id, string Token, string Label, uint Order)[]
        {
            (new Guid("c3d4e5f6-a7b8-4901-c234-56789abcde01"), CompanyFiscalMarkTokens.RegimeArtigo53, "Regime de isenção (art.º 53.º)", 112),
            (new Guid("d4e5f6a7-b8c9-4012-d345-6789abcdef12"), CompanyFiscalMarkTokens.VendedorAmbulante, "Vendedor ambulante", 113)
        };

        var tokens = marks.Select(mark => mark.Token).ToArray();
        var ids = marks.Select(mark => mark.Id).ToArray();
        var existing = await database.PreferenceParameters
            .AsNoTracking()
            .Where(item => tokens.Contains(item.Token) || ids.Contains(item.Id))
            .Select(item => new { item.Id, item.Token })
            .ToListAsync(cancellationToken);

        var existingTokens = existing.Select(item => item.Token).ToHashSet(StringComparer.Ordinal);
        var existingIds = existing.Select(item => item.Id).ToHashSet();
        if (tokens.All(existingTokens.Contains))
        {
            return;
        }

        var now = DateTime.Now;
        var pending = false;
        foreach (var mark in marks)
        {
            if (existingTokens.Contains(mark.Token))
            {
                continue;
            }

            if (existingIds.Contains(mark.Id))
            {
                // Id reserved by another PreferenceParameters row — do not insert or overwrite.
                AppLogging.Warning(
                    null,
                    "Lei PT company fiscal mark {Token} skipped: PreferenceParameters.Id {Id} is already in use",
                    mark.Token,
                    mark.Id);
                continue;
            }

            database.PreferenceParameters.Add(new PreferenceParameter
            {
                Id = mark.Id,
                Token = mark.Token,
                Value = "False",
                Required = false,
                RegEx = "RegexBoolean",
                ResourceString = mark.Label,
                FormType = 1,
                FormPageNo = 1,
                InputType = LogicPOS.Domain.Enums.PreferenceParameterInputType.CheckButton,
                Order = mark.Order,
                Code = mark.Order.ToString(),
                CreatedAt = now,
                UpdatedAt = now
            });
            existingTokens.Add(mark.Token);
            existingIds.Add(mark.Id);
            pending = true;
        }

        if (pending == false)
        {
            return;
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another caller inserted the same Id/Token first — drop our pending inserts.
            foreach (var entry in database.ChangeTracker.Entries<PreferenceParameter>()
                         .Where(entry => entry.State == EntityState.Added)
                         .ToList())
            {
                entry.State = EntityState.Detached;
            }

            var present = await database.PreferenceParameters
                .AsNoTracking()
                .CountAsync(item => tokens.Contains(item.Token), cancellationToken);
            if (present < tokens.Length)
            {
                throw;
            }
        }
    }

    private static async Task EnsureCompanyTransportObligationParameterAsync(
        LogicPOSDbContext database,
        CancellationToken cancellationToken)
    {
        const string token = CompanyFiscalMarkTokens.CommunicateTransportDocuments;
        var exists = await database.PreferenceParameters
            .AnyAsync(item => item.IsDeleted == false && item.Token == token, cancellationToken);
        if (exists)
        {
            return;
        }

        var now = DateTime.Now;
        database.PreferenceParameters.Add(new PreferenceParameter
        {
            Id = new Guid("b4e8c2a1-7f3d-4e91-9c6a-2d8f5e0b1a43"),
            Token = token,
            Value = "False",
            Required = false,
            RegEx = "RegexBoolean",
            ResourceString = "prefparam_company_communicate_transport_documents",
            FormType = 1,
            FormPageNo = 1,
            InputType = LogicPOS.Domain.Enums.PreferenceParameterInputType.CheckButton,
            Order = 115,
            Code = "115",
            CreatedAt = now,
            UpdatedAt = now
        });
        await database.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Ensures the AGT-FE private key preference exists so BackOffice company settings can edit it
    /// even when the database was seeded without the Angola-specific row.
    /// </summary>
    private static async Task EnsureAgtFeCompanyParametersAsync(LogicPOSDbContext database, CancellationToken cancellationToken)
    {
        const string token = "AGT_FE_RSA_PRIVATE_KEY";
        var row = await database.PreferenceParameters
            .FirstOrDefaultAsync(item => item.IsDeleted == false && item.Token == token, cancellationToken);
        if (row is not null)
        {
            // Existing DBs may have Text + AlfaNumeric regex that rejects PEM (dashes, newlines, +/=).
            var dirty = false;
            if (row.InputType != LogicPOS.Domain.Enums.PreferenceParameterInputType.Multiline)
            {
                row.InputType = LogicPOS.Domain.Enums.PreferenceParameterInputType.Multiline;
                dirty = true;
            }

            if (string.Equals(row.RegEx, "RegexAlfaNumericExtended", StringComparison.OrdinalIgnoreCase))
            {
                row.RegEx = string.Empty;
                dirty = true;
            }

            if (row.Order < 999)
            {
                row.Order = 999;
                row.Code = "999";
                dirty = true;
            }

            if (dirty)
            {
                row.UpdatedAt = DateTime.Now;
                await database.SaveChangesAsync(cancellationToken);
            }

            return;
        }

        var now = DateTime.Now;
        database.PreferenceParameters.Add(new PreferenceParameter
        {
            Id = new Guid("f2d460a4-5a90-4c19-9fd9-382e3266ad3e"),
            Token = token,
            Value = null,
            Required = false,
            RegEx = string.Empty,
            ResourceString = "Chave Privada AGT-FE",
            FormType = 1,
            FormPageNo = 1,
            InputType = LogicPOS.Domain.Enums.PreferenceParameterInputType.Multiline,
            Order = 999,
            Code = "999",
            CreatedAt = now,
            UpdatedAt = now
        });
        await database.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureAgtOperationalPreferencesAsync(
        LogicPOSDbContext database,
        CancellationToken cancellationToken)
    {
        var tokens = new[]
        {
            LogicPOS.Application.Features.Finance.Agt.AgtFePreferenceTokens.ElectronicInvoicingEnabled,
            LogicPOS.Application.Features.Finance.Agt.AgtFePreferenceTokens.AutoSendDocuments,
            LogicPOS.Application.Features.Finance.Agt.AgtFePreferenceTokens.SyncValidationStatus,
            LogicPOS.Application.Features.Finance.Agt.AgtFePreferenceTokens.SyncValidationIntervalMinutes
        };
        var existing = await database.PreferenceParameters
            .Where(item => item.IsDeleted == false && tokens.Contains(item.Token))
            .Select(item => item.Token)
            .ToListAsync(cancellationToken);
        if (existing.Count == tokens.Length)
        {
            return;
        }

        var now = DateTime.Now;
        void Add(Guid id, string token, string value, string regex, string label, LogicPOS.Domain.Enums.PreferenceParameterInputType inputType, uint order)
        {
            if (existing.Contains(token))
            {
                return;
            }

            database.PreferenceParameters.Add(new PreferenceParameter
            {
                Id = id,
                Token = token,
                Value = value,
                Required = true,
                RegEx = regex,
                ResourceString = label,
                FormType = 2,
                FormPageNo = 1,
                InputType = inputType,
                Order = order,
                Code = order.ToString(),
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        Add(new Guid("a7c3e91f-4b2d-4e8a-9f1c-6d5e8b0a2c41"), tokens[0], "False", "RegexBoolean", "Facturação electrónica AGT", LogicPOS.Domain.Enums.PreferenceParameterInputType.CheckButton, 905u);
        Add(new Guid("b8d4f02a-5c3e-4f9b-a02d-7e6f9c1b3d52"), tokens[1], "False", "RegexBoolean", "Enviar documentos à AGT", LogicPOS.Domain.Enums.PreferenceParameterInputType.CheckButton, 906u);
        Add(new Guid("c9e5a13b-6d4f-40ac-b13e-8f7a0d2c4e63"), tokens[2], "False", "RegexBoolean", "Sincronizar estado de validação AGT", LogicPOS.Domain.Enums.PreferenceParameterInputType.CheckButton, 907u);
        Add(new Guid("dae6b24c-7e5a-41bd-c24f-9a8b1e3d5f74"), tokens[3], "30", "RegexInteger", "Intervalo de sincronização AGT (minutos)", LogicPOS.Domain.Enums.PreferenceParameterInputType.Text, 908u);
        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task<ListingSaveResult> OpenDayAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var dayOpen = await database.WorkSessionPeriods.AnyAsync(
            p => p.IsDeleted == false
                && p.Type == Domain.Enums.WorkSessionPeriodType.Day
                && p.Status == Domain.Enums.WorkSessionPeriodStatus.Open,
            cancellationToken);
        if (dayOpen)
        {
            return ListingSaveResult.Fail("O dia já está aberto.");
        }

        var day = new WorkSessionPeriod
        {
            Type = Domain.Enums.WorkSessionPeriodType.Day,
            Status = Domain.Enums.WorkSessionPeriodStatus.Open,
            Designation = "Dia " + DateTime.Now.ToString("yyyy-MM-dd"),
            StartDate = DateTime.Now
        };
        database.WorkSessionPeriods.Add(day);
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(day.Id, "Dia aberto.");
    }

    private async Task<ListingSaveResult> OpenSessionAsync(string? extra, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var terminalId = await ResolveTerminalIdAsync(database, cancellationToken);
        if (terminalId is null)
        {
            return ListingSaveResult.Fail("Terminal não encontrado.");
        }

        var dayId = await database.WorkSessionPeriods
            .AsNoTracking()
            .Where(item => item.IsDeleted == false
                && item.Type == Domain.Enums.WorkSessionPeriodType.Day
                && item.Status == Domain.Enums.WorkSessionPeriodStatus.Open)
            .Select(item => (Guid?)item.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (dayId is null)
        {
            return ListingSaveResult.Fail("Abra o dia antes de abrir a sessão.");
        }

        var terminalOpen = await database.WorkSessionPeriods.AnyAsync(
            item => item.IsDeleted == false
                && item.Type == Domain.Enums.WorkSessionPeriodType.Terminal
                && item.Status == Domain.Enums.WorkSessionPeriodStatus.Open
                && item.CreatedWhere == terminalId.Value,
            cancellationToken);
        if (terminalOpen)
        {
            return ListingSaveResult.Fail("Já existe uma sessão aberta.");
        }

        decimal amount = 0;
        if (string.IsNullOrWhiteSpace(extra) == false
            && (MoneyFormat.TryParse(extra, out amount) == false || amount < 0))
        {
            return ListingSaveResult.Fail("Indique o valor de abertura.");
        }

        var period = new WorkSessionPeriod
        {
            Type = Domain.Enums.WorkSessionPeriodType.Terminal,
            Status = Domain.Enums.WorkSessionPeriodStatus.Open,
            Designation = "Sessão " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            StartDate = DateTime.Now,
            ParentId = dayId,
            CreatedWhere = terminalId.Value
        };
        database.WorkSessionPeriods.Add(period);
        database.WorkSessionMovements.Add(new WorkSessionMovement
        {
            PeriodId = period.Id,
            Amount = amount,
            Type = Domain.Entities.POS.WorkSessions.Movements.Common.WorkSessionMovementType.CashDrawerOpen,
            Notes = "Abertura",
            CreatedWhere = terminalId.Value
        });
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(period.Id, "Sessão aberta.");
    }

    private async Task<ListingSaveResult> CloseSessionAsync(string? extra, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var terminalId = await ResolveTerminalIdAsync(database, cancellationToken);
        if (terminalId is null)
        {
            return ListingSaveResult.Fail("Terminal não encontrado.");
        }

        var period = await database.WorkSessionPeriods
            .Where(item => item.IsDeleted == false
                && item.Type == Domain.Enums.WorkSessionPeriodType.Terminal
                && item.Status == Domain.Enums.WorkSessionPeriodStatus.Open
                && item.CreatedWhere == terminalId.Value)
            .OrderByDescending(item => item.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (period is null)
        {
            return ListingSaveResult.Fail("Não existe uma sessão aberta.");
        }

        decimal amount = 0;
        if (string.IsNullOrWhiteSpace(extra) == false
            && (MoneyFormat.TryParse(extra, out amount) == false || amount < 0))
        {
            return ListingSaveResult.Fail("Indique o valor de fecho.");
        }

        period.Status = Domain.Enums.WorkSessionPeriodStatus.Closed;
        period.EndDate = DateTime.Now;
        period.UpdatedAt = DateTime.Now;
        database.WorkSessionMovements.Add(new WorkSessionMovement
        {
            PeriodId = period.Id,
            Amount = amount,
            Type = Domain.Entities.POS.WorkSessions.Movements.Common.WorkSessionMovementType.CashDrawerClose,
            Notes = "Fecho",
            CreatedWhere = terminalId.Value
        });
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(period.Id, "Sessão fechada.");
    }

    private static async Task<Guid?> ResolveTerminalIdAsync(LogicPOSDbContext database, CancellationToken cancellationToken)
    {
        var hardwareId = MachineIdentity.HardwareId;
        var byHardware = await database.Terminals
            .AsNoTracking()
            .Where(item => item.IsDeleted == false && item.HardwareId == hardwareId)
            .Select(item => (Guid?)item.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (byHardware is Guid matched && matched != Guid.Empty)
        {
            return matched;
        }

        return await database.Terminals
            .AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .OrderByDescending(item => item.IsDefault)
            .ThenBy(item => item.Code)
            .Select(item => (Guid?)item.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<ListingSaveResult> CloseDayAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var terminalOpen = await database.WorkSessionPeriods.AnyAsync(
            item => item.IsDeleted == false
                && item.Type == Domain.Enums.WorkSessionPeriodType.Terminal
                && item.Status == Domain.Enums.WorkSessionPeriodStatus.Open,
            cancellationToken);
        if (terminalOpen)
        {
            return ListingSaveResult.Fail("Feche a sessão do terminal antes de fechar o dia.");
        }

        var day = await database.WorkSessionPeriods.FirstOrDefaultAsync(
            item => item.IsDeleted == false
                && item.Type == Domain.Enums.WorkSessionPeriodType.Day
                && item.Status == Domain.Enums.WorkSessionPeriodStatus.Open,
            cancellationToken);
        if (day is null)
        {
            return ListingSaveResult.Fail("Não existe um dia aberto.");
        }

        day.Status = Domain.Enums.WorkSessionPeriodStatus.Closed;
        day.EndDate = DateTime.Now;
        day.UpdatedAt = DateTime.Now;
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(day.Id, "Dia fechado.");
    }

    private async Task<ListingSaveResult> CashTotalAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var terminalId = await ResolveTerminalIdAsync(database, cancellationToken);
        if (terminalId is null)
        {
            return ListingSaveResult.Ok(Guid.Empty, 0m.ToString("0.00", CultureInfo.InvariantCulture));
        }

        var period = await database.WorkSessionPeriods
            .Where(item => item.IsDeleted == false
                && item.Type == Domain.Enums.WorkSessionPeriodType.Terminal
                && item.Status == Domain.Enums.WorkSessionPeriodStatus.Open
                && item.CreatedWhere == terminalId.Value)
            .OrderByDescending(item => item.StartDate)
            .FirstOrDefaultAsync(cancellationToken);

        if (period is null)
        {
            var lastClose = await database.WorkSessionMovements
                .AsNoTracking()
                .Where(item => item.IsDeleted == false
                    && item.Type == Domain.Entities.POS.WorkSessions.Movements.Common.WorkSessionMovementType.CashDrawerClose
                    && item.CreatedWhere == terminalId.Value
                    && item.Period != null
                    && item.Period.IsDeleted == false
                    && item.Period.Type == Domain.Enums.WorkSessionPeriodType.Terminal
                    && item.Period.CreatedWhere == terminalId.Value)
                .OrderByDescending(item => item.CreatedAt)
                .Select(item => (decimal?)item.Amount)
                .FirstOrDefaultAsync(cancellationToken);
            return ListingSaveResult.Ok(Guid.Empty, (lastClose ?? 0m).ToString("0.00", CultureInfo.InvariantCulture));
        }

        var movements = await database.WorkSessionMovements
            .Where(item => item.IsDeleted == false && item.PeriodId == period.Id)
            .ToListAsync(cancellationToken);
        decimal total = 0;
        foreach (var movement in movements)
        {
            total += movement.Type switch
            {
                Domain.Entities.POS.WorkSessions.Movements.Common.WorkSessionMovementType.CashDrawerOut => -Math.Abs(movement.Amount),
                Domain.Entities.POS.WorkSessions.Movements.Common.WorkSessionMovementType.CashDrawerMoneyOut => -Math.Abs(movement.Amount),
                _ => movement.Amount
            };
        }

        return ListingSaveResult.Ok(Guid.Empty, total.ToString("0.00", CultureInfo.InvariantCulture));
    }

    private async Task<ListingSaveResult> CashAsync(bool incoming, string? extra, CancellationToken cancellationToken)
    {
        var amountText = extra;
        string? description = null;
        var split = extra?.IndexOf('|') ?? -1;
        if (split >= 0 && extra is not null)
        {
            amountText = extra[..split];
            description = extra[(split + 1)..].Trim();
        }

        if (MoneyFormat.TryParse(amountText, out var amount) == false
            || amount <= 0)
        {
            return ListingSaveResult.Fail("Indique um valor maior que zero.");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var terminalId = await ResolveTerminalIdAsync(database, cancellationToken);
        if (terminalId is null)
        {
            return ListingSaveResult.Fail("Terminal não encontrado.");
        }

        var period = await database.WorkSessionPeriods
            .Where(item => item.IsDeleted == false
                && item.Type == Domain.Enums.WorkSessionPeriodType.Terminal
                && item.Status == Domain.Enums.WorkSessionPeriodStatus.Open
                && item.CreatedWhere == terminalId.Value)
            .OrderByDescending(item => item.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (period is null)
        {
            return ListingSaveResult.Fail("Abra uma sessão antes de movimentar a caixa.");
        }

        var movement = new WorkSessionMovement
        {
            PeriodId = period.Id,
            Amount = amount,
            Type = incoming
                ? Domain.Entities.POS.WorkSessions.Movements.Common.WorkSessionMovementType.CashDrawerIn
                : Domain.Entities.POS.WorkSessions.Movements.Common.WorkSessionMovementType.CashDrawerOut,
            Notes = string.IsNullOrWhiteSpace(description)
                ? incoming ? "Entrada de caixa" : "Saída de caixa"
                : description,
            CreatedWhere = terminalId.Value
        };
        database.WorkSessionMovements.Add(movement);
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(movement.Id, incoming ? "Entrada registada." : "Saída registada.");
    }

    private async Task<ListingSaveResult> AdjustStockAsync(Guid? id, string? extra, int sign, CancellationToken cancellationToken)
    {
        if (id is null || id == Guid.Empty)
        {
            return ListingSaveResult.Fail("Selecione uma linha de stock.");
        }

        if (decimal.TryParse(extra, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) == false || amount <= 0)
        {
            amount = 1;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var stock = await database.WarehouseArticles.FirstOrDefaultAsync(item => item.Id == id && item.IsDeleted == false, cancellationToken);
        if (stock is null)
        {
            return ListingSaveResult.Fail("Linha de stock não encontrada.");
        }

        var delta = sign * amount;
        stock.Quantity += delta;
        stock.UpdatedAt = DateTime.Now;
        database.StockMovements.Add(new StockMovement
        {
            ArticleId = stock.ArticleId,
            WarehouseLocationId = stock.WarehouseLocationId,
            Quantity = delta,
            Date = DateTime.Now,
            DocumentNumber = "STOCK",
            Notes = delta > 0 ? "Entrada" : "Saída"
        });
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(stock.Id, "Stock atualizado.");
    }

    private async Task<ListingSaveResult> EmitReceiptAsync(Guid? documentId, CancellationToken cancellationToken)
    {
        if (documentId is null || documentId == Guid.Empty)
        {
            return ListingSaveResult.Fail("Selecione um documento por liquidar.");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var document = await database.Documents.FirstOrDefaultAsync(item => item.Id == documentId && item.IsDeleted == false, cancellationToken);
        if (document is null)
        {
            return ListingSaveResult.Fail("Documento não encontrado.");
        }

        if (document.Paid)
        {
            return ListingSaveResult.Fail("O documento já está pago.");
        }

        var method = await database.PaymentMethods.FirstOrDefaultAsync(item => item.IsDeleted == false, cancellationToken);
        if (method is null)
        {
            return ListingSaveResult.Fail("Crie primeiro um método de pagamento.");
        }

        var alreadyPaid = await database.Payments.AsNoTracking()
            .Where(item => item.DocumentId == document.Id)
            .WhereReceiptIsActive()
            .SumAsync(item => (decimal?)item.CreditAmount, cancellationToken) ?? 0m;
        var due = ReceiptCredit.Outstanding(document.TotalFinal, alreadyPaid);
        if (due <= 0)
        {
            return ListingSaveResult.Fail("O documento já está pago.");
        }

        document.Paid = true;
        document.PaymentDate = DateTime.Now;
        document.UpdatedAt = DateTime.Now;
        var receipt = new Receipt
        {
            PaymentMethodId = method.Id,
            DocumentType = "RG",
            RefNo = "RG " + DateTime.Now.ToString("yyyyMMddHHmmss"),
            Status = "N",
            SourcePayment = "P",
            Mechanism = "NU",
            Amount = due,
            AmountInWords = PortugueseMoneyWords.Convert(due, "EUR"),
            SourceId = document.Number,
            CurrencyCode = "EUR",
            CurrencyAmount = due,
            ExchangeRate = 1,
            Notes = string.Empty
        };
        database.Receipts.Add(receipt);
        database.Payments.Add(new Payment
        {
            Receipt = receipt,
            DocumentId = document.Id,
            CreditAmount = due
        });
        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(receipt.Id, "Recibo emitido.");
    }

    public async Task<IReadOnlyCollection<string>?> AllowedMenuTitlesAsync(CancellationToken cancellationToken = default)
    {
        var userId = _auditing.GetUserId();
        if (userId is null || userId == Guid.Empty)
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var profileId = await database.Users.AsNoTracking()
            .Where(item => item.Id == userId && item.IsDeleted == false)
            .Select(item => item.ProfileId)
            .FirstOrDefaultAsync(cancellationToken);
        if (profileId == Guid.Empty)
        {
            return null;
        }

        var grants = await database.PermissionProfiles.AsNoTracking()
            .Where(item => item.UserProfileId == profileId && item.IsDeleted == false)
            .Select(item => new { item.PermissionItemId, item.Granted })
            .ToListAsync(cancellationToken);
        var keepPermissions = ProfileMenuAccess.KeepsPermissionsMenu(profileId);
        // Owner with no rows yet keeps the full menu. Other profiles without rows get nothing
        // (seeded waiters/barmen have no PermissionProfile rows — must not mean "allow all").
        if (grants.Count == 0)
        {
            return keepPermissions
                ? null
                : ProfileMenuAccess.AllowedTitles([], keepPermissionsMenu: false);
        }

        var grantedIds = grants.Where(item => item.Granted).Select(item => item.PermissionItemId).ToHashSet();
        var tokens = await database.PermissionItems.AsNoTracking()
            .Where(item => item.IsDeleted == false && grantedIds.Contains(item.Id))
            .Select(item => item.Token)
            .ToListAsync(cancellationToken);
        return ProfileMenuAccess.AllowedTitles(tokens, keepPermissions);
    }

    private static async Task AddProfilePermissionsAsync(LogicPOSDbContext database, List<ListingField> fields, UserProfile profile, CancellationToken cancellationToken)
    {
        var items = await database.PermissionItems.AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .OrderBy(item => item.Order)
            .Select(item => new { item.Id, item.Designation, item.Token, item.PermissionGroupId })
            .ToListAsync(cancellationToken);
        if (items.Count == 0)
        {
            return;
        }

        var groups = await database.PermissionGroups.AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .ToDictionaryAsync(item => item.Id, item => item.Designation, cancellationToken);
        var granted = new HashSet<Guid>();
        var keepPermissions = false;
        if (profile.Id != Guid.Empty)
        {
            var ids = await database.PermissionProfiles.AsNoTracking()
                .Where(item => item.UserProfileId == profile.Id && item.IsDeleted == false && item.Granted)
                .Select(item => item.PermissionItemId)
                .ToListAsync(cancellationToken);
            granted = ids.ToHashSet();
            keepPermissions = ProfileMenuAccess.KeepsPermissionsMenu(profile.Id);
        }

        foreach (var item in items)
        {
            var locked = keepPermissions && item.Token == ProfileMenuAccess.PermissionsMenuToken;
            fields.Add(new ListingField
            {
                Key = "perm:" + item.Id.ToString(),
                Label = string.IsNullOrWhiteSpace(item.Designation) ? item.Id.ToString() : item.Designation,
                Kind = "bool",
                Value = locked || granted.Contains(item.Id) ? "true" : "false",
                ReadOnly = locked,
                Group = groups.TryGetValue(item.PermissionGroupId, out var group) && string.IsNullOrWhiteSpace(group) == false
                    ? group
                    : "Privilégios"
            });
        }
    }

    private static async Task SaveProfilePermissionsAsync(LogicPOSDbContext database, Guid profileId, IReadOnlyDictionary<string, string> fields, CancellationToken cancellationToken)
    {
        var submitted = fields.Where(pair => pair.Key.StartsWith("perm:", StringComparison.Ordinal)).ToList();
        if (submitted.Count == 0 || profileId == Guid.Empty)
        {
            return;
        }

        var existing = await database.PermissionProfiles
            .Where(item => item.UserProfileId == profileId)
            .ToListAsync(cancellationToken);
        foreach (var pair in submitted)
        {
            if (Guid.TryParse(pair.Key["perm:".Length..], out var itemId) == false || itemId == Guid.Empty)
            {
                continue;
            }

            var granted = pair.Value is "true" or "True" or "1";
            var row = existing.FirstOrDefault(item => item.PermissionItemId == itemId);
            if (row is null)
            {
                database.PermissionProfiles.Add(new PermissionProfile
                {
                    UserProfileId = profileId,
                    PermissionItemId = itemId,
                    Granted = granted
                });
                continue;
            }

            row.Granted = granted;
            row.IsDeleted = false;
            row.UpdatedAt = DateTime.Now;
        }

        if (ProfileMenuAccess.KeepsPermissionsMenu(profileId) == false)
        {
            return;
        }

        var menuItemId = await database.PermissionItems.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Token == ProfileMenuAccess.PermissionsMenuToken)
            .Select(item => (Guid?)item.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (menuItemId is not Guid protectedId || protectedId == Guid.Empty)
        {
            return;
        }

        var protectedRow = existing.FirstOrDefault(item => item.PermissionItemId == protectedId);
        if (protectedRow is null)
        {
            database.PermissionProfiles.Add(new PermissionProfile
            {
                UserProfileId = profileId,
                PermissionItemId = protectedId,
                Granted = true
            });
            return;
        }

        protectedRow.Granted = true;
        protectedRow.IsDeleted = false;
        protectedRow.UpdatedAt = DateTime.Now;
    }

    public async Task<string?> GetPreferenceValueAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.PreferenceParameters.AsNoTracking()
            .Where(item => item.Token == token)
            .Select(item => item.Value)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<ListingSaveResult> UndoReceiptAsync(Guid receiptId, CancellationToken cancellationToken = default)
        => CancelReceiptAsync(receiptId, "Anulação", cancellationToken);

    /// <summary>Receipts are cancelled, never deleted: number, amount and reason stay on record.</summary>
    private async Task<ListingSaveResult> CancelReceiptAsync(Guid receiptId, string? reason, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return ListingSaveResult.Fail("Indique o motivo da anulação.");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var receipt = await database.Receipts.FirstOrDefaultAsync(item => item.Id == receiptId && item.IsDeleted == false, cancellationToken);
        if (receipt is null)
        {
            return ListingSaveResult.Fail("Recibo não encontrado.");
        }

        if (receipt.Status == "A")
        {
            return ListingSaveResult.Fail("O recibo já está anulado.");
        }

        var linkedIds = await database.Payments.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.ReceiptId == receipt.Id)
            .Select(item => item.DocumentId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (linkedIds.Count == 0 && Guid.TryParse(receipt.Notes, out var legacyDocumentId))
        {
            linkedIds.Add(legacyDocumentId);
        }

        receipt.Status = "A";
        receipt.StatusDate = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        receipt.StatusReason = reason.Trim();

        // Other receipts may still settle part of the same document.
        var stillPaid = await database.Payments.AsNoTracking()
            .Where(item => linkedIds.Contains(item.DocumentId) && item.ReceiptId != receipt.Id)
            .WhereReceiptIsActive()
            .Select(item => new { item.DocumentId, item.CreditAmount })
            .ToListAsync(cancellationToken);
        var documents = await database.Documents.Where(item => linkedIds.Contains(item.Id)).ToListAsync(cancellationToken);
        foreach (var document in documents)
        {
            var paid = stillPaid.Where(item => item.DocumentId == document.Id).Sum(item => item.CreditAmount);
            if (ReceiptCredit.Outstanding(document.TotalFinal, paid) > 0)
            {
                document.Paid = false;
                document.PaymentDate = null;
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.Ok(receiptId, "Recibo anulado.");
    }

    private async Task<ListingSaveResult> ViewReceiptAsync(Guid receiptId, CancellationToken cancellationToken)
    {
        if (receiptId == Guid.Empty)
        {
            return ListingSaveResult.Fail("Selecione o recibo.");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var documents = scope.ServiceProvider.GetRequiredService<IPosDocumentService>();
        var path = await documents.CreateReceiptFileAsync(receiptId, cancellationToken);
        return string.IsNullOrWhiteSpace(path)
            ? ListingSaveResult.Fail("Não foi possível abrir o recibo.")
            : ListingSaveResult.Ok(receiptId, path);
    }

    private async Task<ListingSaveResult> BackupAsync(CancellationToken cancellationToken)
    {
        var sourcePath = await DatabasePathAsync(cancellationToken);
        var folder = Folder("backups");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "logicpos-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".db");
        await using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly }.ToString());
        await using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = target }.ToString());
        await source.OpenAsync(cancellationToken);
        await destination.OpenAsync(cancellationToken);
        source.BackupDatabase(destination);
        return ListingSaveResult.Ok(Guid.Empty, "Backup criado em " + target);
    }

    private async Task<ListingSaveResult> RestoreAsync(string? path, CancellationToken cancellationToken)
    {
        var livePath = await DatabasePathAsync(cancellationToken);
        var validation = DatabaseRestoreSafety.ValidateCandidateFile(livePath, path);
        if (validation is not null)
        {
            return ListingSaveResult.Fail(validation);
        }

        var bakError = DatabaseRestoreSafety.TryCreateLiveBak(livePath, DateTime.Now);
        if (bakError is not null)
        {
            return ListingSaveResult.Fail(bakError);
        }

        await using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        await using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = livePath }.ToString());
        await source.OpenAsync(cancellationToken);
        await destination.OpenAsync(cancellationToken);
        source.BackupDatabase(destination);
        return ListingSaveResult.Ok(Guid.Empty, "Base restaurada. Reinicie a aplicação.");
    }

    private async Task<ListingSaveResult> ExportArticlesAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var articles = await database.Articles.AsNoTracking().Where(item => item.IsDeleted == false).OrderBy(item => item.Code).ToListAsync(cancellationToken);
        var lines = new List<string> { "Code;Designation;Barcode;Price" };
        lines.AddRange(articles.Select(item => string.Join(';', Csv(item.Code), Csv(item.Designation), Csv(item.Barcode), item.Price1.Value.ToString(CultureInfo.InvariantCulture))));
        return WriteExport("artigos.csv", lines);
    }

    private async Task<ListingSaveResult> ExportCustomersAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var customers = await database.Customers.AsNoTracking().Where(item => item.IsDeleted == false).OrderBy(item => item.Code).ToListAsync(cancellationToken);
        var lines = new List<string> { "Code;Name;FiscalNumber;Email" };
        lines.AddRange(customers.Select(item => string.Join(';', Csv(item.Code), Csv(item.Name), Csv(item.FiscalNumber), Csv(item.Email))));
        return WriteExport("clientes.csv", lines);
    }

    private async Task<ListingSaveResult> ImportArticlesAsync(string? csv, CancellationToken cancellationToken)
    {
        var table = ParseCsv(csv);
        if (table.Count == 0)
        {
            return ListingSaveResult.Fail("O ficheiro não tem linhas.");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var ids = new List<Guid>();
        foreach (var row in table)
        {
            var code = Cell(row, "Code");
            var designation = Cell(row, "Designation");
            if (string.IsNullOrWhiteSpace(designation))
            {
                continue;
            }

            var article = await database.Articles.FirstOrDefaultAsync(item => item.IsDeleted == false && item.Code == code, cancellationToken);
            var creating = article is null;
            if (creating)
            {
                var fields = new Dictionary<string, string>
                {
                    ["Designation"] = designation,
                    ["Barcode"] = Cell(row, "Barcode"),
                    ["Price1"] = Cell(row, "Price")
                };
                if (string.IsNullOrWhiteSpace(code) == false)
                {
                    fields["Code"] = code;
                }

                var saved = await SaveAsync("Artigos", null, fields, cancellationToken);
                if (saved.Succeeded == false)
                {
                    return saved;
                }

                ids.Add(saved.Id);
                continue;
            }

            article!.Designation = designation;
            if (decimal.TryParse(Cell(row, "Price"), NumberStyles.Number, CultureInfo.InvariantCulture, out var price))
            {
                article.Price1 ??= ArticlePrice.Default();
                article.Price1.Value = price;
            }

            article.Barcode = Cell(row, "Barcode");
            article.UpdatedAt = DateTime.Now;
            ids.Add(article.Id);
        }

        await database.SaveChangesAsync(cancellationToken);
        return ListingSaveResult.OkMany(ids, "Importação de artigos concluída.");
    }

    private async Task<ListingSaveResult> ImportCustomersAsync(string? csv, CancellationToken cancellationToken)
    {
        var table = ParseCsv(csv);
        if (table.Count == 0)
        {
            return ListingSaveResult.Fail("O ficheiro não tem linhas.");
        }

        var ids = new List<Guid>();
        foreach (var row in table)
        {
            var name = Cell(row, "Name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var fields = new Dictionary<string, string>
            {
                ["Name"] = name,
                ["FiscalNumber"] = string.IsNullOrWhiteSpace(Cell(row, "FiscalNumber")) ? "999999990" : Cell(row, "FiscalNumber"),
                ["Email"] = Cell(row, "Email")
            };
            var code = Cell(row, "Code");
            if (string.IsNullOrWhiteSpace(code) == false)
            {
                fields["Code"] = code;
            }

            var saved = await SaveAsync("Clientes", null, fields, cancellationToken);
            if (saved.Succeeded == false)
            {
                return saved;
            }

            ids.Add(saved.Id);
        }

        return ListingSaveResult.OkMany(ids, "Importação de clientes concluída.");
    }

    private static ListingSaveResult WriteExport(string name, IEnumerable<string> lines)
    {
        var folder = Folder("exports");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + name);
        File.WriteAllLines(path, lines, new UTF8Encoding(true));
        return ListingSaveResult.Ok(Guid.Empty, "Exportado para " + path);
    }

    private static List<Dictionary<string, string>> ParseCsv(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return [];
        }

        var lines = csv.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2)
        {
            return [];
        }

        var headers = lines[0].Split(';');
        var rows = new List<Dictionary<string, string>>();
        for (var index = 1; index < lines.Length; index++)
        {
            var cells = lines[index].Split(';');
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var column = 0; column < headers.Length && column < cells.Length; column++)
            {
                row[headers[column].Trim()] = cells[column].Trim();
            }

            rows.Add(row);
        }

        return rows;
    }

    private static string Cell(Dictionary<string, string> row, string key) => row.TryGetValue(key, out var value) ? value : string.Empty;

    private static string Csv(string? value) => (value ?? string.Empty).Replace(';', ',');

    private async Task<string> DatabasePathAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var builder = new SqliteConnectionStringBuilder(database.Database.GetConnectionString());
        var path = builder.DataSource;
        if (Path.IsPathRooted(path) == false)
        {
            path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return path;
    }

    private static string Folder(string name) => Path.Combine(AppContext.BaseDirectory, name);

    private static IQueryable QueryableSet(DbContext database, Type type)
    {
        var method = typeof(DbContext).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(item => item.Name == nameof(DbContext.Set) && item.IsGenericMethodDefinition && item.GetParameters().Length == 0);
        return (IQueryable)method.MakeGenericMethod(type).Invoke(database, null)!;
    }

    private static async Task<object?> FindEntityAsync(DbContext database, Type type, Guid id, CancellationToken cancellationToken)
    {
        IQueryable query = QueryableSet(database, type);
        var parameter = System.Linq.Expressions.Expression.Parameter(type, "row");
        var body = System.Linq.Expressions.Expression.Equal(
            System.Linq.Expressions.Expression.Property(parameter, "Id"),
            System.Linq.Expressions.Expression.Constant(id));
        var lambda = System.Linq.Expressions.Expression.Lambda(body, parameter);
        var where = typeof(Queryable).GetMethods().First(method => method.Name == "Where" && method.GetParameters().Length == 2);
        query = (IQueryable)where.MakeGenericMethod(type).Invoke(null, [query, lambda])!;
        var first = typeof(EntityFrameworkQueryableExtensions).GetMethods().First(method =>
            method.Name == "FirstOrDefaultAsync"
            && method.GetParameters().Length == 2
            && method.GetParameters()[1].ParameterType == typeof(CancellationToken));
        var task = (Task)first.MakeGenericMethod(type).Invoke(null, [query, cancellationToken])!;
        await task;
        return task.GetType().GetProperty("Result")!.GetValue(task);
    }

    private static async Task<System.Collections.IList> MaterializeAsync(LogicPOSDbContext database, Type type, CancellationToken cancellationToken)
        => await MaterializeCoreAsync(database, type, onlyActive: true, cancellationToken);

    private static async Task<System.Collections.IList> MaterializeLookupAsync(LogicPOSDbContext database, Type type, CancellationToken cancellationToken)
        => await MaterializeCoreAsync(database, type, onlyActive: false, cancellationToken);

    private static async Task<System.Collections.IList> MaterializeCoreAsync(
        LogicPOSDbContext database,
        Type type,
        bool onlyActive,
        CancellationToken cancellationToken)
    {
        IQueryable query = QueryableSet(database, type);
        if (onlyActive)
        {
            var parameter = System.Linq.Expressions.Expression.Parameter(type, "row");
            var deleted = System.Linq.Expressions.Expression.Property(parameter, "IsDeleted");
            var body = System.Linq.Expressions.Expression.Equal(deleted, System.Linq.Expressions.Expression.Constant(false));
            var lambda = System.Linq.Expressions.Expression.Lambda(body, parameter);
            var where = typeof(Queryable).GetMethods().First(method => method.Name == "Where" && method.GetParameters().Length == 2);
            query = (IQueryable)where.MakeGenericMethod(type).Invoke(null, [query, lambda])!;
        }

        // Button is a ComplexType on Article/Family/Subfamily — always loaded; Include("Button") is invalid.

        var toList = typeof(EntityFrameworkQueryableExtensions).GetMethods()
            .First(method => method.Name == "ToListAsync"
                && method.GetParameters().Length == 2
                && method.GetParameters()[1].ParameterType == typeof(CancellationToken));
        var task = (Task)toList.MakeGenericMethod(type).Invoke(null, [query, cancellationToken])!;
        await task;
        return (System.Collections.IList)task.GetType().GetProperty("Result")!.GetValue(task)!;
    }

    private static Type? LookupType(Type entity, string propertyName)
    {
        if (propertyName.EndsWith("Id", StringComparison.Ordinal) == false)
        {
            return null;
        }

        var navigationName = propertyName[..^2];
        if (navigationName is "Created" or "Updated" or "Parent" or "TargetUser" or "TargetTerminal" or "LastReadUser" or "LastReadTerminal" or "Document" or "Detail" or "Payment")
        {
            return null;
        }

        // Explicit FK → entity map (navigation names like Subfamily/Family/Type do not match type names).
        if (propertyName is "SubfamilyId")
        {
            return typeof(ArticleSubfamily);
        }

        if (propertyName is "FamilyId")
        {
            return typeof(ArticleFamily);
        }

        if (propertyName is "TypeId" && entity == typeof(Article))
        {
            return typeof(ArticleType);
        }

        // Printer.Type would otherwise fall through to ArticleType ("Article" + "Type").
        if (propertyName is "TypeId" && entity == typeof(Printer))
        {
            return typeof(PrinterType);
        }

        var navigation = entity.GetProperty(navigationName);
        if (navigation is not null)
        {
            var navigationType = Nullable.GetUnderlyingType(navigation.PropertyType) ?? navigation.PropertyType;
            if (navigationType.IsClass && navigationType != typeof(string) && ResolveEntityType(navigationType.Name) == navigationType)
            {
                return navigationType;
            }

            // Navigation type from another load context: trust the CLR property type when it is a domain entity.
            if (navigationType.IsClass
                && navigationType != typeof(string)
                && navigationType.Namespace == "LogicPOS.Domain.Entities")
            {
                return navigationType;
            }
        }

        return ResolveEntityType(navigationName)
            ?? ResolveEntityType("Article" + navigationName);
    }

    private static Type? ResolveEntityType(string name)
    {
        return typeof(Article).Assembly.GetTypes().FirstOrDefault(type => type.Name == name && type.IsClass && type.Namespace == "LogicPOS.Domain.Entities");
    }

    private static string? KindOf(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying == typeof(ArticlePrice))
        {
            return "number";
        }

        if (underlying == typeof(string))
        {
            return "text";
        }

        if (underlying == typeof(bool))
        {
            return "bool";
        }

        if (underlying == typeof(DateTime))
        {
            return "date";
        }

        if (underlying == typeof(Guid))
        {
            return "guid";
        }

        if (underlying.IsEnum)
        {
            return "enum";
        }

        if (underlying == typeof(decimal) || underlying == typeof(double) || underlying == typeof(float)
            || underlying == typeof(int) || underlying == typeof(long) || underlying == typeof(short)
            || underlying == typeof(uint) || underlying == typeof(byte))
        {
            return "number";
        }

        return null!;
    }

    private static (bool Failed, object? Value) ConvertValue(Type type, string raw)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        var nullable = Nullable.GetUnderlyingType(type) is not null || type == typeof(string);
        if (string.IsNullOrWhiteSpace(raw))
        {
            if (underlying == typeof(string))
            {
                return (false, string.Empty);
            }

            if (nullable || underlying.IsClass)
            {
                return (false, null);
            }

            if (underlying == typeof(bool))
            {
                return (false, false);
            }

            if (underlying == typeof(Guid))
            {
                return (false, Guid.Empty);
            }

            if (underlying == typeof(DateTime))
            {
                return (false, DateTime.Now);
            }

            if (underlying.IsEnum)
            {
                return (false, Enum.ToObject(underlying, 0));
            }

            return (false, Convert.ChangeType(0, underlying, CultureInfo.CurrentCulture));
        }

        if (underlying == typeof(string))
        {
            return (false, raw);
        }

        if (underlying == typeof(bool))
        {
            return (false, raw is "true" or "True" or "1");
        }

        if (underlying == typeof(Guid))
        {
            return Guid.TryParse(raw, out var id) ? (false, id) : (true, null);
        }

        if (underlying == typeof(DateTime))
        {
            if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.None, out var date)
                || DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            {
                return (false, date);
            }

            return (true, null);
        }

        if (underlying.IsEnum)
        {
            return Enum.TryParse(underlying, raw, true, out var parsed) ? (false, parsed) : (true, null);
        }

        try
        {
            if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out var number) == false
                && decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out number) == false)
            {
                return (true, null);
            }

            return (false, Convert.ChangeType(number, underlying, CultureInfo.CurrentCulture));
        }
        catch
        {
            return (true, null);
        }
    }

    private static bool IsRequired(PropertyInfo property)
    {
        if (Nullable.GetUnderlyingType(property.PropertyType) is not null)
        {
            return false;
        }

        if (property.PropertyType.IsValueType == false && property.PropertyType != typeof(string))
        {
            return false;
        }

        var context = new NullabilityInfoContext();
        return context.Create(property).WriteState != NullabilityState.Nullable;
    }

    private static string FieldLabel(Type entityType, string propertyName)
    {
        if (entityType == typeof(Printer) && propertyName == "TypeId")
        {
            return "Tipo de Impressora";
        }

        if (entityType == typeof(SystemNotification) && propertyName == "TypeId")
        {
            return "Tipo de notificação";
        }

        return Header(propertyName);
    }

    private static string Header(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        if (Headers.TryGetValue(name, out var header))
        {
            return header;
        }

        // Price1Promotion / Price1UsePromotion → short GTK column labels
        if (name.Length > 6 && name.StartsWith("Price", StringComparison.Ordinal) && name[5] is >= '1' and <= '5')
        {
            var suffix = name[6..];
            if (suffix == "Promotion")
            {
                return "Promoção";
            }

            if (suffix == "UsePromotion")
            {
                return "Usa";
            }
        }

        // Reuse list-column headers already aligned with GTK (ListingColumns profiles).
        foreach (var profile in ListingColumns.AllHeaders())
        {
            if (profile.TryGetValue(name, out var fromList))
            {
                return fromList;
            }
        }

        return name;
    }

    private static string DisplayLabel(object row)
    {
        foreach (var name in new[] { "Designation", "Name", "Token", "Acronym", "Code", "ZipCode", "Message" })
        {
            var value = ReadString(row, name);
            if (string.IsNullOrWhiteSpace(value) == false)
            {
                if (name == "ZipCode")
                {
                    var locality = ReadString(row, "Locality");
                    return string.IsNullOrWhiteSpace(locality) ? value : value + " — " + locality;
                }

                if (name == "Designation" && row is PaymentCondition)
                {
                    return PaymentConditionLabels.Display(value);
                }

                return value;
            }
        }

        return ReadGuid(row, "Id").ToString();
    }

    private static Guid ReadId(object row) => ReadGuid(row, "Id");

    private static Guid ReadGuid(object row, string name)
    {
        var value = row.GetType().GetProperty(name)?.GetValue(row);
        return value is Guid id ? id : Guid.Empty;
    }

    private static bool ReadBool(object row, string name)
    {
        var value = row.GetType().GetProperty(name)?.GetValue(row);
        return value is bool flag && flag;
    }

    private static DateTime ReadDate(object row, string name)
    {
        var value = row.GetType().GetProperty(name)?.GetValue(row);
        return value is DateTime date ? date : DateTime.MinValue;
    }

    private static string ReadString(object row, string name) => row.GetType().GetProperty(name)?.GetValue(row) as string ?? string.Empty;

    private static decimal ParseDecimal(string value)
        => decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out var number) ? number : 0;

    private static string DescribeException(Exception exception) => SaveExceptionText.Describe(exception);

    private PageSpec? Find(string title) => _pages.FirstOrDefault(page => page.Title == title);

    private static PageSpec[] BuildPages()
    {
        PageSpec Entity(string title, Type type, bool create = true, bool edit = true, bool delete = true, string? filter = null, ListingAction[]? actions = null, string[]? modes = null)
            => new(title, PageKind.Entity, type, create, edit, delete, filter, actions ?? [], modes ?? []);

        return
        [
            Entity("Famílias", typeof(ArticleFamily)),
            Entity("Subfamílias", typeof(ArticleSubfamily)),
            Entity("Artigos", typeof(Article), modes: ["Ativo", "Inativo", "Todos"]),
            Entity("Tipo de artigos", typeof(ArticleType)),
            Entity("Classe do artigo", typeof(ArticleClass)),
            Entity("Tipo de Preço", typeof(PriceType)),
            Entity("Gestão de Stocks", typeof(WarehouseArticle), actions:
            [
                new ListingAction { Key = "stock-in", Label = "Entrada" },
                new ListingAction { Key = "stock-out", Label = "Saída" }
            ]),
            Entity("Abertura de ano fiscal", typeof(FiscalYear)),
            Entity("Séries", typeof(DocumentSeries), actions:
            [
                new ListingAction { Key = "export-saft", Label = "SAFT" },
                new ListingAction { Key = "register-at", Label = "Comunicar série fiscal" },
                new ListingAction { Key = "request-agt", Label = "Série AGT" }
            ]),
            Entity("Tipo de documento", typeof(DocumentType)),
            Entity("Taxas de imposto", typeof(VatRate)),
            Entity("Motivo de isenção de IVA", typeof(VatExemptionReason)),
            Entity("Condições de Pagamento", typeof(PaymentCondition)),
            Entity("Métodos de pagamento", typeof(PaymentMethod)),
            Entity("Clientes", typeof(Customer)),
            Entity("Tipo de clientes", typeof(CustomerType)),
            Entity("Grupo de descontos", typeof(DiscountGroup)),
            Entity("Utilizadores", typeof(User)),
            Entity("Permissões", typeof(UserProfile)),
            Entity("Grupo de comissões", typeof(CommissionGroup)),
            Entity("Tipos de impressora", typeof(PrinterType)),
            Entity("Impressoras", typeof(Printer)),
            Entity("Dispositivos de Entrada", typeof(InputReader)),
            Entity("Display de Cliente", typeof(PoleDisplay)),
            Entity("Balanças", typeof(WeighingMachine)),
            Entity("País", typeof(Country)),
            Entity("Códigos-postais", typeof(PostalLocality), create: false, edit: false, delete: false),
            Entity("Moeda", typeof(Currency)),
            Entity("Locais", typeof(Place)),
            Entity("Mesas", typeof(Table)),
            Entity("Tipo de Movimento", typeof(MovementType)),
            Entity("Unidades de medida", typeof(MeasurementUnit)),
            Entity("Unidades de tamanho", typeof(SizeUnit)),
            Entity("Feriados", typeof(Holiday)),
            Entity("Armazém", typeof(Warehouse)),
            Entity("Parâmetros da Empresa", typeof(PreferenceParameter), create: false, delete: false, filter: "company"),
            Entity("Parâmetros de Sistema", typeof(PreferenceParameter), create: false, delete: false, filter: "system"),
            Entity("Terminais", typeof(Terminal)),
            Entity("Recibos", typeof(Receipt), create: false, edit: false, delete: false, actions:
            [
                new ListingAction { Key = "undo-receipt", Label = "Anular" }
            ]),
            new("Emissão Recibos", PageKind.ReceiptEmission, null, false, false, false, null, [new ListingAction { Key = "emit-receipt", Label = "Emitir" }], []),
            new("Conta corrente", PageKind.CurrentAccount, null, false, false, false, null, [], []),
            new("Relatórios", PageKind.Reports, null, false, false, false, null, [], ["Vendas por dia", "Vendas por cliente", "Vendas por artigo"]),
            Entity("Notificações", typeof(SystemNotification)),
            Entity("Registo de alterações", typeof(SystemAudit), create: false, edit: false, delete: false),
            new("Backup DB", PageKind.Files, null, false, false, false, "backups", [new ListingAction { Key = "backup", Label = "Criar backup" }], []),
            new("Restaurar DB", PageKind.Files, null, false, false, false, "backups", [new ListingAction { Key = "restore", Label = "Restaurar" }], []),
            new("Importar Artigos", PageKind.Files, null, false, false, false, "exports", [new ListingAction { Key = "import-articles", Label = "Importar" }], []),
            new("Importar Clientes", PageKind.Files, null, false, false, false, "exports", [new ListingAction { Key = "import-customers", Label = "Importar" }], []),
            new("Exportar Artigos", PageKind.Files, null, false, false, false, "exports", [new ListingAction { Key = "export-articles", Label = "Exportar" }], []),
            new("Exportar Clientes", PageKind.Files, null, false, false, false, "exports", [new ListingAction { Key = "export-customers", Label = "Exportar" }], []),
            // SAF-T ano / mês / período are menu dialogs on BackOfficeWindow (not Notice listing pages).
            new("Documentos AGT", PageKind.Notice, null, false, false, false, "A consulta online de documentos AGT está disponível no modo cloud.", [new ListingAction { Key = "agt-consult", Label = "Consultar" }], []),
            new("Séries AGT", PageKind.Notice, null, false, false, false, "A consulta online de séries AGT está disponível no modo cloud.", [], []),
            Entity("Sessões de Trabalho", typeof(WorkSessionPeriod), actions:
            [
                new ListingAction { Key = "open-session", Label = "Abrir sessão" },
                new ListingAction { Key = "close-session", Label = "Fechar sessão" },
                new ListingAction { Key = "cash-in", Label = "Entrada caixa" },
                new ListingAction { Key = "cash-out", Label = "Saída caixa" }
            ])
        ];
    }

    private sealed record PageSpec(
        string Title,
        PageKind Kind,
        Type? EntityType,
        bool CanCreate,
        bool CanEdit,
        bool CanDelete,
        string? Filter,
        ListingAction[] Actions,
        string[] Modes);

    private enum PageKind
    {
        Entity,
        Reports,
        CurrentAccount,
        ReceiptEmission,
        Files,
        Notice
    }
}
