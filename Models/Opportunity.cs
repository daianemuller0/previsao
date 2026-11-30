using System.Globalization;

namespace HowdenSalesForecast.Models;

// ---------------------------------------------------------------------------
// Oportunidade comercial — entidade central do forecast.
// Segue o padrão Parquet do projeto: campos persistidos como texto (VARCHAR);
// os acessores tipados fazem a conversão. Referências a dados-mestre por Id.
// ---------------------------------------------------------------------------
public class Opportunity
{
    // Identificação
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";            // Nome da oportunidade
    public string ProposalNumber { get; set; } = "";  // Proposta
    public string PvNumber { get; set; } = "";        // PV

    // Classificação (foreign keys para o catálogo)
    public string CountryId { get; set; } = "";
    public string MarketId { get; set; } = "";
    public string SubMarketId { get; set; } = "";
    public string ProductId { get; set; } = "";
    public string EquipmentTypeId { get; set; } = "";
    public string KamId { get; set; } = "";
    public string CustomerId { get; set; } = "";
    public string PlantId { get; set; } = "";
    public string CommercialCategory { get; set; } = "NB"; // NB/RT/AFM/SV
    public string IntercompanyBu { get; set; } = "";        // BU Intercompany
    public string PvBusinessUnitId { get; set; } = "";      // BU do PV / Unidade de Venda
    public string ServicoPrevisto { get; set; } = "";       // Serviço previsto (SIM/NÃO)
    public string MarketOnestream { get; set; } = "";       // Market onestream
    public string Ramp { get; set; } = "";                  // RAMP
    public string Coluna1 { get; set; } = "";               // Coluna1 (livre)
    public string Otp { get; set; } = "";                   // OTP (marcador Sim/Não · controle externo)
    public string Top10 { get; set; } = "";                 // TOP 10 (marcador Sim/Não · controle externo)

    // ---- Funil de Vendas HSA (layout novo da planilha) --------------------
    // Colunas: Close Date, Installation Location (→ CountryId), Commercial Segment,
    // Market (→ MarketId), Sub-Market (→ SubMarketId), Product Type (→ ProductId),
    // Outside Sales Rep (→ KamId · "Vendedor"), Account Name (→ CustomerId),
    // Business Unit (→ PvBusinessUnitId), Amount (converted) (→ valor).
    public string Stage { get; set; } = "";                 // Stage (etapa do funil)
    public string CommercialSegment { get; set; } = "";     // Commercial Segment
    public string Process { get; set; } = "";               // Process
    public string Brand { get; set; } = "";                 // Brand
    public string EndUserSite { get; set; } = "";           // Parent Opportunity: End User Site
    public string Chance { get; set; } = "";                // Chance
    public string CustomerRef { get; set; } = "";           // Customer Ref#
    public string IsInterCompany { get; set; } = "";        // Is Inter Company
    public string Description { get; set; } = "";           // Description
    public string StatusDescription { get; set; } = "";     // Status Description
    public string AmountRaw { get; set; } = "";             // Amount (moeda de origem, não convertido)
    public string Indicada { get; set; } = "";              // Indicada na Previsão pelo vendedor (Sim)
    public string Setor { get; set; } = "";                 // Origem: NB (planilha NB) ou AFM (planilha AFM)
    public string MovidaControle { get; set; } = "";        // "Sim" = venda indicada → movida p/ Controle (some das Oportunidades)
    public string Kyc { get; set; } = "";                   // KYC (Know Your Customer): "Sim"/"Não"
    public string Perdida { get; set; } = "";               // "Sim" = o vendedor indicou como perdida (fica onde está, só ganha a marca)
    // ---- Origem intercompany (planilha do Aftermarket, colunas AE..AI) ----
    public string BuOrigem { get; set; } = "";              // BU de origem: BU_IC_FR (AF); se vazia, BU_RFQ_IC (AE)
    public string CrmOrigem { get; set; } = "";             // CRM de origem: No_IC_FR (AG)
    public string MoedaOrigem { get; set; } = "";           // Moeda (AH)
    public string ValorOrigem { get; set; } = "";           // Valor (AI, Potential Value Quote), na moeda de origem
    // ---- Referência do equipamento (planilha do Aftermarket, colunas AK..AS) ----
    public string Refname { get; set; } = "";                   // Refname (AK)
    public string Refno { get; set; } = "";                     // Refno (AL)
    public string Productcompany { get; set; } = "";            // Productcompany (AM)
    public string Articleno { get; set; } = "";                 // Articleno (AN)
    public string Contractno { get; set; } = "";                // Contractno (AO)
    public string Serialno { get; set; } = "";                  // Serialno (AP)
    public string Applicationtype { get; set; } = "";           // Applicationtype (AQ)
    public string Designation { get; set; } = "";               // Designation (AR)
    public string Clientrefno { get; set; } = "";               // Clientrefno (AS)
    // Include in Pipeline (Sim/Não): planilha do New Business, coluna W. Aftermarket não usa (fica vazio).
    public string Pipeline { get; set; } = "";
    /// <summary>Rótulo do filtro para quem não tem Pipeline (o AFM, por enquanto).</summary>
    public const string SemPipeline = "(não informado)";
    /// <summary>Ordem do filtro: Sim, Não, outros valores, "(não informado)".</summary>
    public static int OrdemPipeline(string v) => v == "Sim" ? 0 : v == "Não" ? 1 : v == SemPipeline ? 3 : 2;
    public string PipelineEfetivo => string.IsNullOrWhiteSpace(Pipeline) ? SemPipeline : Pipeline.Trim();

    // Valores financeiros
    public string CurrencyCode { get; set; } = "BRL";
    public string AmountOriginal { get; set; } = "0"; // valor na moeda de origem
    public string ExchangeRate { get; set; } = "0";   // fator moeda de origem → BRL (Valor BRL = original × taxa)
    public string GmPercent { get; set; } = "0";      // margem bruta %

    // Forecast
    public string ForecastCategory { get; set; } = "Pipeline";
    public string PipelineStageId { get; set; } = "";
    public string ExpectedDate { get; set; } = "";        // ISO yyyy-MM-dd
    public string WinProbability { get; set; } = "0";     // % de ganho
    public string CloseInPeriodProbability { get; set; } = "0"; // % de sair no mês
    public string ManagerProbability { get; set; } = "";  // previsão do gestor (%)
    public string Justification { get; set; } = "";

    // Operação
    public string NextAction { get; set; } = "";
    public string NextActionDate { get; set; } = "";
    public string Risks { get; set; } = "";
    public string Notes { get; set; } = "";               // Observações
    public string PostponeCount { get; set; } = "0";      // nº de postergações

    // Auditoria
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string UpdatedBy { get; set; } = "";
    public string ValueChangedAt { get; set; } = "";
    public string DateChangedAt { get; set; } = "";
    // Valores que a planilha do CRM trouxe na última importação, só dos campos
    // que o sistema protege (data, valor, %…). É a memória que permite saber se
    // o CRM mudou de ideia ou se está repetindo o mesmo valor de sempre.
    public string CrmSnapshot { get; set; } = "";

    // ---- acessores tipados -------------------------------------------------

    private static double Num(string s)
    {
        double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v);
        return v;
    }

    public double AmountOriginalValue => Num(AmountOriginal);
    public double ExchangeRateValue => Num(ExchangeRate);
    public double ValorOrigemValue => Num(ValorOrigem);
    public double GmPercentValue => Num(GmPercent);
    public double WinProbabilityValue => Num(WinProbability);
    public double CloseProbabilityValue => Num(CloseInPeriodProbability);
    public double? ManagerProbabilityValue =>
        string.IsNullOrWhiteSpace(ManagerProbability) ? null : Num(ManagerProbability);
    public int PostponeCountValue => (int)Num(PostponeCount);

    public ForecastCategory Category => ForecastCategories.Parse(ForecastCategory);

    // Indicada na Previsão de Vendas (marcador do vendedor).
    public bool IndicadaValue => string.Equals(Indicada, "Sim", StringComparison.OrdinalIgnoreCase);

    // Setor de origem (NB/AFM). Registros antigos ficaram sem o campo; nesses o
    // prefixo do id ainda conta de qual planilha vieram.
    /// <summary>Veio de planilha do CRM? Os ids "imp-" (New Business) e "afm-"
    /// (Aftermarket) são das origens sincronizadas; qualquer outro foi criado à
    /// mão no sistema. É o que separa o setor que se deduz do que se escolhe.</summary>
    public bool VeioDePlanilha =>
        Id.StartsWith("imp-", StringComparison.OrdinalIgnoreCase)
        || Id.StartsWith("afm-", StringComparison.OrdinalIgnoreCase);

    public string SetorEfetivo =>
        !string.IsNullOrWhiteSpace(Setor) ? Setor.Trim()
        : Id.StartsWith("afm-", StringComparison.OrdinalIgnoreCase) ? "AFM"
        : Id.StartsWith("imp-", StringComparison.OrdinalIgnoreCase) ? "NB"
        : "";

    // Categoria comercial: vem do setor de origem. Só cai no campo gravado para
    // as oportunidades criadas à mão, que não têm planilha por trás.
    public string CategoriaNbAfm =>
        SetorEfetivo != "" ? SetorEfetivo : CommercialCategory;

    /// <summary>Opções da categoria para as oportunidades criadas à mão.</summary>
    public static readonly string[] SetoresManuais = { "NB", "AFM" };

    // A previsão só está completa quando estes campos estão preenchidos — é o
    // que o vendedor precisa informar ao indicar a oportunidade.
    public IReadOnlyList<string> PendenciasPrevisao
    {
        get
        {
            var f = new List<string>();
            if (WinProbabilityValue <= 0) f.Add("% de Ganho");
            if (CloseProbabilityValue <= 0) f.Add("% de Sair no Mês");
            if (string.IsNullOrWhiteSpace(Ramp)) f.Add("RAMP");
            if (string.IsNullOrWhiteSpace(Otp)) f.Add("OTP");
            if (string.IsNullOrWhiteSpace(Top10)) f.Add("TOP 10");
            if (string.IsNullOrWhiteSpace(Kyc)) f.Add("KYC");
            return f;
        }
    }

    public bool PrevisaoIncompleta => IndicadaValue && PendenciasPrevisao.Count > 0;

    // Venda indicada: movida para o Controle (Ofertas e pedidos) e retirada das Oportunidades.
    public bool MovidaControleValue => string.Equals(MovidaControle, "Sim", StringComparison.OrdinalIgnoreCase);

    // Perdida: marcada pelo vendedor. Não sai de lugar nenhum nem muda valor —
    // é só a marca, para a linha ficar vermelha e o filtro achar.
    public bool PerdidaValue => string.Equals(Perdida, "Sim", StringComparison.OrdinalIgnoreCase);

    private bool IsBrl => CurrencyCode.Equals("BRL", StringComparison.OrdinalIgnoreCase);
    private bool IsUsd => CurrencyCode.Equals("USD", StringComparison.OrdinalIgnoreCase);

    // Valor em BRL. Cotação = BRL por USD (Valor USD = Valor BRL ÷ taxa).
    public double AmountBrl => IsBrl
        ? AmountOriginalValue
        : AmountOriginalValue * (ExchangeRateValue > 0 ? ExchangeRateValue : 0);

    // Taxa global BRL por USD (moeda executiva de consolidação). Sincronizada do
    // catálogo na inicialização. O valor em USD deriva SEMPRE do valor em BRL —
    // que já sai correto da conversão da moeda de origem (origem → BRL).
    public static double BrlPerUsd = 5.3726;

    // Valor em USD = valor em BRL ÷ (BRL por USD). Não usa a taxa por-linha
    // (que é origem → BRL) para o passo do dólar — isso gerava valores absurdos
    // quando a moeda de origem não era USD (ex.: CLP).
    public double AmountUsd => IsUsd
        ? AmountOriginalValue
        : (BrlPerUsd > 0 ? AmountBrl / BrlPerUsd : 0);

    public DateTime? ExpectedDateValue =>
        DateTime.TryParse(ExpectedDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public DateTime? UpdatedAtValue =>
        DateTime.TryParse(UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
