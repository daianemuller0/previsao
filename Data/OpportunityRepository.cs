using System.Data;
using HowdenSalesForecast.Models;

namespace HowdenSalesForecast.Data;

// Repositório da entidade central (opportunities) sobre o ParquetStore.
// Mesmo padrão do projeto de Licenças (colunas VARCHAR, consolidação na leitura),
// com CACHE em memória: a base é lida uma vez e reutilizada entre as páginas.
// Registrado como singleton — o cache é compartilhado por toda a sessão do app.
//   • All()      → devolve cópias do cache (carrega na 1ª vez).
//   • Refresh()  → relê os Parquet da rede (botão "Atualizar").
//   • Save/Delete→ grava no Parquet e atualiza o cache na hora (write-through).
public class OpportunityRepository
{
    private const string Entity = "opportunities";
    private const string Cols =
        "id, name, proposal_number, pv_number, country_id, market_id, submarket_id, product_id, " +
        "equipment_type_id, kam_id, customer_id, plant_id, commercial_category, intercompany_bu, pv_bu_id, " +
        "currency_code, amount_original, exchange_rate, gm_percent, forecast_category, pipeline_stage_id, " +
        "expected_date, win_probability, close_probability, manager_probability, justification, next_action, " +
        "next_action_date, risks, notes, postpone_count, created_at, updated_at, updated_by, " +
        "value_changed_at, date_changed_at, servico_previsto, market_onestream, ramp, coluna1, otp, top10, " +
        "stage, commercial_segment, process, brand, end_user_site, chance, customer_ref, is_inter_company, " +
        "description, status_description, amount_raw, indicada, setor, movida_controle, kyc, " +
        "crm_snapshot, perdida, bu_origem, crm_origem, moeda_origem, valor_origem, " +
        "refname, refno, productcompany, articleno, contractno, serialno, applicationtype, designation, clientrefno, pipeline";

    private readonly ParquetStore _store;
    private readonly object _lock = new();
    private List<Opportunity>? _cache;

    public OpportunityRepository(ParquetStore store) => _store = store;

    /// <summary>Momento da última leitura completa da base (para exibir na UI).</summary>
    public DateTime LoadedAt { get; private set; }

    private static string S(IDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetString(i);

    // Leitura crua do ParquetStore (consolidada por id, sem apagados).
    private List<Opportunity> LoadFromStore() =>
        _store.ReadLatest(Entity, Cols, Map, orderBy: "expected_date");

    private static Opportunity Map(IDataReader r) =>
        new()
        {
            Id = S(r, 0),
            Name = S(r, 1),
            ProposalNumber = S(r, 2),
            PvNumber = S(r, 3),
            CountryId = S(r, 4),
            MarketId = S(r, 5),
            SubMarketId = S(r, 6),
            ProductId = S(r, 7),
            EquipmentTypeId = S(r, 8),
            KamId = S(r, 9),
            CustomerId = S(r, 10),
            PlantId = S(r, 11),
            CommercialCategory = S(r, 12),
            IntercompanyBu = S(r, 13),
            PvBusinessUnitId = S(r, 14),
            CurrencyCode = string.IsNullOrWhiteSpace(S(r, 15)) ? "BRL" : S(r, 15),
            AmountOriginal = string.IsNullOrWhiteSpace(S(r, 16)) ? "0" : S(r, 16),
            ExchangeRate = string.IsNullOrWhiteSpace(S(r, 17)) ? "0" : S(r, 17),
            GmPercent = string.IsNullOrWhiteSpace(S(r, 18)) ? "0" : S(r, 18),
            ForecastCategory = string.IsNullOrWhiteSpace(S(r, 19)) ? "Pipeline" : S(r, 19),
            PipelineStageId = S(r, 20),
            ExpectedDate = S(r, 21),
            WinProbability = string.IsNullOrWhiteSpace(S(r, 22)) ? "0" : S(r, 22),
            CloseInPeriodProbability = string.IsNullOrWhiteSpace(S(r, 23)) ? "0" : S(r, 23),
            ManagerProbability = S(r, 24),
            Justification = S(r, 25),
            NextAction = S(r, 26),
            NextActionDate = S(r, 27),
            Risks = S(r, 28),
            Notes = S(r, 29),
            PostponeCount = string.IsNullOrWhiteSpace(S(r, 30)) ? "0" : S(r, 30),
            CreatedAt = S(r, 31),
            UpdatedAt = S(r, 32),
            UpdatedBy = S(r, 33),
            ValueChangedAt = S(r, 34),
            DateChangedAt = S(r, 35),
            ServicoPrevisto = S(r, 36),
            MarketOnestream = S(r, 37),
            Ramp = S(r, 38),
            Coluna1 = S(r, 39),
            Otp = S(r, 40),
            Top10 = S(r, 41),
            Stage = S(r, 42),
            CommercialSegment = S(r, 43),
            Process = S(r, 44),
            Brand = S(r, 45),
            EndUserSite = S(r, 46),
            Chance = S(r, 47),
            CustomerRef = S(r, 48),
            IsInterCompany = S(r, 49),
            Description = S(r, 50),
            StatusDescription = S(r, 51),
            AmountRaw = S(r, 52),
            Indicada = S(r, 53),
            Setor = S(r, 54),
            MovidaControle = S(r, 55),
            Kyc = S(r, 56),
            CrmSnapshot = S(r, 57),
            Perdida = S(r, 58),
            BuOrigem = S(r, 59), CrmOrigem = S(r, 60), MoedaOrigem = S(r, 61), ValorOrigem = S(r, 62),
            Refname = S(r, 63), Refno = S(r, 64), Productcompany = S(r, 65), Articleno = S(r, 66), Contractno = S(r, 67), Serialno = S(r, 68), Applicationtype = S(r, 69), Designation = S(r, 70), Clientrefno = S(r, 71),
            Pipeline = S(r, 72),
        };

    /// <summary>Relê UMA oportunidade direto dos Parquet, ignorando o cache.
    /// É o estado que está valendo para todo mundo agora — usado antes de gravar,
    /// para não escrever por cima do que outra pessoa mexeu nesse meio-tempo.</summary>
    public Opportunity? GetFresh(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        try { return _store.ReadLatestById(Entity, Cols, Map, id); }
        catch { return null; }   // rede fora do ar não pode impedir de salvar
    }

    /// <summary>Assinatura do conteúdo da linha. Duas leituras com a mesma
    /// assinatura são o mesmo estado; assinatura diferente quer dizer que alguém
    /// mexeu. Serve para detectar edição concorrente sem coluna nova na base.</summary>
    public static string Assinatura(Opportunity o)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var p in Textos) sb.Append((string?)p.GetValue(o) ?? "").Append('\u001f');
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>Campos com conteúdo diferente entre duas versões da mesma linha.
    /// É o que se mostra a quem tentou gravar sobre a alteração de outra pessoa —
    /// "mudou" sem dizer o quê não ajuda ninguém a decidir.</summary>
    public static List<string> CamposDiferentes(Opportunity a, Opportunity b) =>
        Textos.Where(p => !string.Equals((string?)p.GetValue(a) ?? "", (string?)p.GetValue(b) ?? "", StringComparison.Ordinal))
              .Select(p => Rotulos.TryGetValue(p.Name, out var r) ? r : p.Name)
              .ToList();

    // Todo o conteúdo é texto; percorrer as propriedades de texto cobre a
    // entidade inteira e continua cobrindo o que for criado depois. Fora ficam
    // as marcas de gravação, que mudam a cada salvamento sem serem conteúdo.
    private static readonly System.Reflection.PropertyInfo[] Textos =
        typeof(Opportunity).GetProperties()
            .Where(x => x.PropertyType == typeof(string) && x.CanRead && x.CanWrite
                        && x.Name is not (nameof(Opportunity.UpdatedAt) or nameof(Opportunity.UpdatedBy)
                                          or nameof(Opportunity.CrmSnapshot)))
            .ToArray();

    private static readonly Dictionary<string, string> Rotulos = new()
    {
        [nameof(Opportunity.Name)] = "Nome", [nameof(Opportunity.ProposalNumber)] = "Proposta",
        [nameof(Opportunity.PvNumber)] = "PV", [nameof(Opportunity.CustomerId)] = "Cliente",
        [nameof(Opportunity.KamId)] = "Key Account", [nameof(Opportunity.MarketId)] = "Market",
        [nameof(Opportunity.AmountOriginal)] = "Net Value", [nameof(Opportunity.ExpectedDate)] = "Data prevista",
        [nameof(Opportunity.WinProbability)] = "% de Ganho", [nameof(Opportunity.CloseInPeriodProbability)] = "% de Sair no Mês",
        [nameof(Opportunity.GmPercent)] = "PM %", [nameof(Opportunity.Ramp)] = "RAMP",
        [nameof(Opportunity.Otp)] = "OTP", [nameof(Opportunity.Top10)] = "TOP 10",
        [nameof(Opportunity.Kyc)] = "KYC", [nameof(Opportunity.Indicada)] = "Indicada na Previsão",
        [nameof(Opportunity.Notes)] = "Observação", [nameof(Opportunity.NextAction)] = "Próxima ação",
        [nameof(Opportunity.Risks)] = "Riscos", [nameof(Opportunity.Stage)] = "Etapa do funil",
        [nameof(Opportunity.Setor)] = "Setor", [nameof(Opportunity.MovidaControle)] = "Movida para o Controle",
        [nameof(Opportunity.Perdida)] = "Perdida",
        [nameof(Opportunity.BuOrigem)] = "BU de origem", [nameof(Opportunity.CrmOrigem)] = "CRM de origem",
        [nameof(Opportunity.MoedaOrigem)] = "Moeda de origem", [nameof(Opportunity.ValorOrigem)] = "Valor de origem",
    };

    // Garante o cache carregado (dentro do lock).
    private List<Opportunity> EnsureCache()
    {
        if (_cache is null)
        {
            _cache = LoadFromStore();
            LoadedAt = DateTime.Now;
        }
        return _cache;
    }

    /// <summary>Devolve cópias do cache (não afeta o cache se o chamador editar).</summary>
    public List<Opportunity> All()
    {
        lock (_lock) return EnsureCache().Select(Clone).ToList();
    }

    // ---- números de proposta repetidos ---------------------------------------
    // Regra: o mesmo número de proposta conta UMA vez no sistema. Fica a ocorrência
    // original (a criada primeiro; empate → a primeira linha da planilha, sem o
    // sufixo "-2", "-3"…); as outras são ignoradas nas telas e nas contas.
    // All() continua com todas (a sincronização e o Controle precisam delas).

    /// <summary>Número de proposta normalizado para comparar ("  ab-12 " = "AB-12"); vazio = sem número.</summary>
    public static string ChaveNumero(string? n) => string.Concat((n ?? "").Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    /// <summary>Ordem da ocorrência no arquivo pelo sufixo do id ("imp-x" = 1, "imp-x-2" = 2).</summary>
    private static int SeqDoId(string id)
    {
        var i = id.LastIndexOf('-');
        return i > 0 && int.TryParse(id[(i + 1)..], out var n) && n < 1000 ? n : 1;
    }

    /// <summary>As ocorrências do mesmo número em ordem: a primeira é a original.</summary>
    private static IEnumerable<Opportunity> OrdemOriginal(IEnumerable<Opportunity> l) =>
        l.OrderBy(o => DateTime.TryParse(o.CreatedAt, out var d) ? d : DateTime.MaxValue)
         .ThenBy(o => SeqDoId(o.Id)).ThenBy(o => o.Id, StringComparer.Ordinal);

    /// <summary>Grupos de oportunidades com o mesmo número de proposta (2 ou mais); a primeira de cada grupo é a original.</summary>
    public List<List<Opportunity>> Repetidas() =>
        All().Where(o => ChaveNumero(o.ProposalNumber) != "")
             .GroupBy(o => ChaveNumero(o.ProposalNumber))
             .Where(g => g.Count() > 1)
             .Select(g => OrdemOriginal(g).ToList())
             .OrderBy(g => g[0].ProposalNumber, StringComparer.OrdinalIgnoreCase)
             .ToList();

    /// <summary>Todas as oportunidades, com cada número de proposta uma vez só (fica a original). É o que as telas usam.</summary>
    public List<Opportunity> Unicas()
    {
        var todas = All();
        var ignorar = todas.Where(o => ChaveNumero(o.ProposalNumber) != "")
            .GroupBy(o => ChaveNumero(o.ProposalNumber)).Where(g => g.Count() > 1)
            .SelectMany(g => OrdemOriginal(g).Skip(1)).Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        return ignorar.Count == 0 ? todas : todas.Where(o => !ignorar.Contains(o.Id)).ToList();
    }

    /// <summary>Relê a base dos Parquet (descarta o cache atual).</summary>
    public void Refresh()
    {
        lock (_lock)
        {
            _cache = LoadFromStore();
            LoadedAt = DateTime.Now;
        }
    }

    public Opportunity? Get(string id)
    {
        lock (_lock) return EnsureCache().Where(o => o.Id == id).Select(Clone).FirstOrDefault();
    }

    /// <summary>Alguma oportunidade foi gravada ou apagada (a base do Copilot se regrava em seguida).</summary>
    public event Action? Mudou;
    private void Avisar() { try { Mudou?.Invoke(); } catch { /* quem escuta não derruba a gravação */ } }

    // Grava várias oportunidades num único arquivo Parquet (usado no seed).
    public void SaveMany(IEnumerable<Opportunity> opps)
    {
        var rows = opps.Select(o => (IReadOnlyList<KeyValuePair<string, object?>>)Row(o)).ToList();
        if (rows.Count == 0) return;
        _store.WriteBatch(Entity, rows);
        lock (_lock) { _cache = null; } // recarrega na próxima leitura
        Avisar();
    }

    public void Save(Opportunity o)
    {
        _store.WriteRow(Entity, Row(o));

        // Write-through: reflete no cache imediatamente (sem reler a rede).
        lock (_lock)
        {
            var cache = EnsureCache();
            cache.RemoveAll(x => x.Id == o.Id);
            cache.Add(Clone(o));
        }
        Avisar();
    }

    private static KeyValuePair<string, object?>[] Row(Opportunity o) =>
        new KeyValuePair<string, object?>[]
        {
            new("id", o.Id),
            new("name", o.Name),
            new("proposal_number", o.ProposalNumber),
            new("pv_number", o.PvNumber),
            new("country_id", o.CountryId),
            new("market_id", o.MarketId),
            new("submarket_id", o.SubMarketId),
            new("product_id", o.ProductId),
            new("equipment_type_id", o.EquipmentTypeId),
            new("kam_id", o.KamId),
            new("customer_id", o.CustomerId),
            new("plant_id", o.PlantId),
            new("commercial_category", o.CommercialCategory),
            new("intercompany_bu", o.IntercompanyBu),
            new("pv_bu_id", o.PvBusinessUnitId),
            new("currency_code", o.CurrencyCode),
            new("amount_original", o.AmountOriginal),
            new("exchange_rate", o.ExchangeRate),
            new("gm_percent", o.GmPercent),
            new("forecast_category", o.ForecastCategory),
            new("pipeline_stage_id", o.PipelineStageId),
            new("expected_date", o.ExpectedDate),
            new("win_probability", o.WinProbability),
            new("close_probability", o.CloseInPeriodProbability),
            new("manager_probability", o.ManagerProbability),
            new("justification", o.Justification),
            new("next_action", o.NextAction),
            new("next_action_date", o.NextActionDate),
            new("risks", o.Risks),
            new("notes", o.Notes),
            new("postpone_count", o.PostponeCount),
            new("created_at", o.CreatedAt),
            new("updated_at", o.UpdatedAt),
            new("updated_by", o.UpdatedBy),
            new("value_changed_at", o.ValueChangedAt),
            new("date_changed_at", o.DateChangedAt),
            new("servico_previsto", o.ServicoPrevisto),
            new("market_onestream", o.MarketOnestream),
            new("ramp", o.Ramp),
            new("coluna1", o.Coluna1),
            new("otp", o.Otp),
            new("top10", o.Top10),
            new("stage", o.Stage),
            new("commercial_segment", o.CommercialSegment),
            new("process", o.Process),
            new("brand", o.Brand),
            new("end_user_site", o.EndUserSite),
            new("chance", o.Chance),
            new("customer_ref", o.CustomerRef),
            new("is_inter_company", o.IsInterCompany),
            new("description", o.Description),
            new("status_description", o.StatusDescription),
            new("amount_raw", o.AmountRaw),
            new("indicada", o.Indicada),
            new("setor", o.Setor),
            new("movida_controle", o.MovidaControle),
            new("kyc", o.Kyc),
            new("crm_snapshot", o.CrmSnapshot),
            new("perdida", o.Perdida),
            new("bu_origem", o.BuOrigem), new("crm_origem", o.CrmOrigem),
            new("moeda_origem", o.MoedaOrigem), new("valor_origem", o.ValorOrigem),
            new("refname", o.Refname), new("refno", o.Refno), new("productcompany", o.Productcompany), new("articleno", o.Articleno), new("contractno", o.Contractno), new("serialno", o.Serialno), new("applicationtype", o.Applicationtype), new("designation", o.Designation), new("clientrefno", o.Clientrefno),
            new("pipeline", o.Pipeline),
        };

    public void Delete(string id)
    {
        _store.WriteRow(Entity, new KeyValuePair<string, object?>[] { new("id", id) }, deleted: true);
        lock (_lock) { EnsureCache().RemoveAll(x => x.Id == id); }
        Avisar();
    }

    // Oportunidades DEMONSTRATIVAS têm Id "opp-<número>". As reais são "imp-*"
    // (importadas) ou "opp-<guid>" (criadas manualmente), que não casam aqui.
    private static readonly System.Text.RegularExpressions.Regex DemoIdRx =
        new("^opp-[0-9]+$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Remove as oportunidades demonstrativas, preservando as reais.
    /// Idempotente: só grava se houver demos. Devolve quantas removeu.</summary>
    public int RemoveDemo()
    {
        List<string> ids;
        lock (_lock) ids = EnsureCache().Where(o => DemoIdRx.IsMatch(o.Id)).Select(o => o.Id).ToList();
        foreach (var id in ids) Delete(id);
        return ids.Count;
    }

    /// <summary>Apaga TODA a base de oportunidades (remove os Parquet e zera o cache).</summary>
    public void DeleteAll()
    {
        _store.Clear(Entity);
        lock (_lock) { _cache = new List<Opportunity>(); LoadedAt = DateTime.Now; }
    }

    private static Opportunity Clone(Opportunity o) => new()
    {
        Id = o.Id, Name = o.Name, ProposalNumber = o.ProposalNumber, PvNumber = o.PvNumber,
        CountryId = o.CountryId, MarketId = o.MarketId, SubMarketId = o.SubMarketId, ProductId = o.ProductId,
        EquipmentTypeId = o.EquipmentTypeId, KamId = o.KamId, CustomerId = o.CustomerId, PlantId = o.PlantId,
        CommercialCategory = o.CommercialCategory, IntercompanyBu = o.IntercompanyBu, PvBusinessUnitId = o.PvBusinessUnitId,
        CurrencyCode = o.CurrencyCode, AmountOriginal = o.AmountOriginal, ExchangeRate = o.ExchangeRate, GmPercent = o.GmPercent,
        ForecastCategory = o.ForecastCategory, PipelineStageId = o.PipelineStageId, ExpectedDate = o.ExpectedDate,
        WinProbability = o.WinProbability, CloseInPeriodProbability = o.CloseInPeriodProbability,
        ManagerProbability = o.ManagerProbability, Justification = o.Justification, NextAction = o.NextAction,
        NextActionDate = o.NextActionDate, Risks = o.Risks, Notes = o.Notes, PostponeCount = o.PostponeCount,
        CreatedAt = o.CreatedAt, UpdatedAt = o.UpdatedAt, UpdatedBy = o.UpdatedBy,
        ValueChangedAt = o.ValueChangedAt, DateChangedAt = o.DateChangedAt,
        ServicoPrevisto = o.ServicoPrevisto, MarketOnestream = o.MarketOnestream,
        Ramp = o.Ramp, Coluna1 = o.Coluna1, Otp = o.Otp, Top10 = o.Top10,
        Stage = o.Stage, CommercialSegment = o.CommercialSegment, Process = o.Process, Brand = o.Brand,
        EndUserSite = o.EndUserSite, Chance = o.Chance, CustomerRef = o.CustomerRef,
        IsInterCompany = o.IsInterCompany, Description = o.Description, StatusDescription = o.StatusDescription,
        AmountRaw = o.AmountRaw, Indicada = o.Indicada, Setor = o.Setor,
        MovidaControle = o.MovidaControle, Kyc = o.Kyc, CrmSnapshot = o.CrmSnapshot,
        Perdida = o.Perdida,
        BuOrigem = o.BuOrigem, CrmOrigem = o.CrmOrigem, MoedaOrigem = o.MoedaOrigem, ValorOrigem = o.ValorOrigem,
        Refname = o.Refname, Refno = o.Refno, Productcompany = o.Productcompany, Articleno = o.Articleno, Contractno = o.Contractno, Serialno = o.Serialno, Applicationtype = o.Applicationtype, Designation = o.Designation, Clientrefno = o.Clientrefno,
        Pipeline = o.Pipeline,
    };
}
