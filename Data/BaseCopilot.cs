using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClosedXML.Excel;
using HowdenSalesForecast.Models;
using Microsoft.Extensions.Configuration;

namespace HowdenSalesForecast.Data;

// ---------------------------------------------------------------------------
// Relatório da previsão de vendas para o agente do Copilot: os dados da Visão
// Executiva (oportunidades do CRM — planilhas NB e AFM já unidas e limpas pelo
// sistema — e o que cada vendedor indicou na previsão), em dois formatos com o
// MESMO conteúdo:
//   Base_Previsao_NB_AFM.xlsx   abas Leia-me · Funil por vendedor e etapa · Funil por etapa · Oportunidades
//   Base_Previsao_NB_AFM.json   { leiaMe, funilPorVendedorEEtapa[], funilPorEtapa[], oportunidades[] }
// Duas análises lado a lado: o FUNIL COMPLETO (todas as oportunidades) e o FUNIL
// INDICADO (só as que o vendedor indicou na previsão), por vendedor e etapa.
// É o que permite perguntar ao agente, por exemplo, "quanto o André tem em
// Closing e quanto indicou na previsão?".
//
// Regras (as da Visão Executiva): cada número de proposta uma vez (Unicas), fora
// as que viraram venda indicada no Controle, vendedor com o nome unificado, valor
// em R$ (Amount convertido do CRM), etapa como no funil da Visão Executiva.
//
// Quando grava (na pasta Copilot:Pasta — aceita %USERPROFILE% etc. —, se ela existir
// neste computador; nomes fixos, sobrescritos: o SharePoint guarda as versões):
//   · ao abrir o programa e pelos botões (Visão Executiva e Configurações);
//   · 30 s depois de qualquer alteração nas oportunidades (indicação, edição,
//     importação das planilhas) — várias alterações seguidas viram uma gravação só;
//   · pela tarefa agendada do Windows (base-copilot.cmd), com o programa fechado.
// ---------------------------------------------------------------------------
public sealed class BaseCopilotService : IDisposable
{
    public const string NomeArquivo = "Base_Previsao_NB_AFM.xlsx";
    public const string NomeJson = "Base_Previsao_NB_AFM.json";
    private static readonly CultureInfo Br = new("pt-BR");
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(30);
    private readonly IConfiguration _cfg;
    private readonly OpportunityRepository _repo;
    private readonly Catalog _cat;
    private readonly object _lock = new();
    private readonly Timer _timer;

    public BaseCopilotService(IConfiguration cfg, OpportunityRepository repo, Catalog cat)
    {
        _cfg = cfg; _repo = repo; _cat = cat;
        _timer = new Timer(_ => { try { Gravar(); } catch { } }, null, Timeout.Infinite, Timeout.Infinite);
        _repo.Mudou += AgendarGravacao;
    }

    /// <summary>A pasta de gravação, com as variáveis do Windows resolvidas (%USERPROFILE%, %OneDrive%…).</summary>
    public string Pasta => Environment.ExpandEnvironmentVariables((_cfg["Copilot:Pasta"] ?? "").Trim());
    /// <summary>
    /// A pasta existe neste computador (só aí se grava). Se só faltar a última subpasta (ex.: "Base Copilot"
    /// dentro da pasta sincronizada do SharePoint), ela é criada — assim o agente aponta para uma pasta só
    /// com o relatório, sem as outras planilhas.
    /// </summary>
    public bool PastaOk
    {
        get
        {
            var p = Pasta;
            if (p == "") return false;
            if (Directory.Exists(p)) return true;
            var pai = Path.GetDirectoryName(p.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(pai) || !Directory.Exists(pai)) return false;
            try { Directory.CreateDirectory(p); return true; } catch { return false; }
        }
    }
    public DateTime? UltimaGravacao { get; private set; }
    public string UltimaMensagem { get; private set; } = "";

    /// <summary>Alteração nas oportunidades: grava daqui a 30 s (uma alteração nova recomeça a espera).</summary>
    public void AgendarGravacao()
    {
        if (!PastaOk) return;
        try { _timer.Change(Espera, Timeout.InfiniteTimeSpan); } catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        _repo.Mudou -= AgendarGravacao;
        _timer.Dispose();
    }

    private sealed record Linha(Opportunity O, string Setor, string Vendedor, string Etapa, double Valor, bool Indicada,
        bool Aberta, string Situacao, string Categoria, double Chance);

    private List<Linha> Linhas() =>
        _repo.Unicas()
            .Where(o => !o.MovidaControleValue)
            .Select(o =>
            {
                var aberta = ForecastCategories.IsOpen(o.Category) && !o.PerdidaValue;
                var situacao = o.Category == ForecastCategory.ClosedWon ? "Ganha"
                    : o.Category == ForecastCategory.ClosedLost ? "Perdida"
                    : o.PerdidaValue ? "Marcada como perdida pelo vendedor" : "Em aberto";
                return new Linha(o,
                    o.CategoriaNbAfm is { Length: > 0 } s ? s : "—",
                    OpportunityImporter.CanonicalVendedor(_cat.KamName(o.KamId)) is { Length: > 0 } v ? v : "(sem vendedor)",
                    EtapaFunil(o),
                    Math.Round(o.AmountBrl, 2), o.IndicadaValue, aberta, situacao,
                    ForecastCategories.Label(o.Category), Math.Round(ForecastCalc.ConversionBrl(o), 2));
            })
            .OrderBy(l => l.Vendedor, StringComparer.CurrentCultureIgnoreCase).ThenBy(l => RankEtapa(l.Etapa)).ThenBy(l => l.Etapa).ThenByDescending(l => l.Valor)
            .ToList();

    /// <summary>A ordem das etapas do funil (a mesma da Visão Executiva); as outras vêm depois, em ordem alfabética.</summary>
    private static readonly string[] OrdemEtapas =
    {
        "Qualification", "Arrived at Agreement on Need", "Proposal Pending/Waiting",
        "Outstanding Quote--No Formal Negotiation", "Negotiation Phase/Review",
        "Verbal Commitment", "Letter of Intent", "T&C's stage", "E1 Order Entry",
    };
    private static int RankEtapa(string e)
    {
        var i = Array.FindIndex(OrdemEtapas, x => string.Equals(x, e, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? 999 : i;
    }

    /// <summary>A etapa como no funil da Visão Executiva (AFM convertido para a etapa equivalente do NB).</summary>
    private static string EtapaFunil(Opportunity o)
    {
        var afm = string.Equals(o.Setor, "AFM", StringComparison.OrdinalIgnoreCase) || o.Id.StartsWith("afm-", StringComparison.OrdinalIgnoreCase);
        var e = afm ? OpportunityImporter.MapAfmStage(o.Stage, o.StatusDescription) : o.Stage;
        return string.IsNullOrWhiteSpace(e) ? "(sem etapa)" : e.Trim();
    }

    private static readonly (string Campo, string Descricao)[] Regras =
    {
        ("Base", "Previsão de vendas da Howden South America (Visão Executiva do sistema Howden Sales Forecast): o FUNIL COMPLETO (todas as oportunidades do CRM, planilhas New Business e Aftermarket) e o FUNIL INDICADO (só as que o vendedor indicou na previsão)."),
        ("Duas análises", "1) Funil completo: todas as oportunidades de cada vendedor em cada etapa. 2) Funil indicado: dessas, as que o vendedor indicou na previsão. Compare os dois: quanto do funil de cada etapa o vendedor colocou na previsão."),
        ("Indicada na previsão", "Sim = o vendedor indicou a oportunidade na previsão de vendas do sistema (botão \"Indicar na Previsão\"); Não = está no funil mas não foi indicada."),
        ("Valor (R$)", "Amount convertido do CRM, em reais."),
        ("Situação", "Em aberto · Ganha · Perdida · Marcada como perdida pelo vendedor. As que viraram venda indicada (Controle) não entram, como na Visão Executiva."),
        ("Etapa", "Etapa do funil (Stage), a mesma da Visão Executiva. No Aftermarket, a etapa do CRM é convertida para a etapa equivalente do funil do New Business."),
        ("Vendedor", "Nome unificado (o mesmo vendedor escrito de formas diferentes nas planilhas aparece com um nome só)."),
        ("Número da proposta", "Cada número conta uma vez (o sistema ignora as repetições)."),
        ("Chance de conversão (R$)", "Valor × % de ganho × % de sair no mês (o mesmo da Visão Executiva)."),
        ("Abas / blocos", "Funil por vendedor e etapa: para cada vendedor e etapa, propostas e valor do funil completo, propostas e valor indicados, e o que não foi indicado. Funil por etapa: o mesmo somando todos os vendedores. Oportunidades: uma linha por proposta, com a coluna Indicada na previsão (Sim/Não)."),
        ("Datas", "Data prevista de fechamento = Close Date do CRM. Mês previsto (aaaa-mm) e Ano previsto servem para perguntas como \"o que temos para fechar em dezembro de 2026?\" ou \"maiores projetos de 2027\". Para \"fechar\", use só Situação = Em aberto. A aba Funil por mês de fechamento resume, por mês, o que está em aberto e o que foi indicado na previsão."),
        ("Resumos", "Aba Resumos: totais prontos (funil completo, em aberto, indicado, não indicado, % indicado, chance de conversão em aberto) por Dimensão = Total, Vendedor, Setor, Etapa, Situação, Categoria da previsão, Ano previsto, Mês previsto, Cliente, Mercado, País, Produto, Business Unit, Vendedor × Setor, Vendedor × Ano previsto e Vendedor × Mês previsto. Filtre Dimensão e Item."),
        ("Como responder", "Ex.: \"Quantas propostas o André tem em Qualification e quantas indicou na previsão?\" → na aba Funil por vendedor e etapa, linha vendedor contém \"André\" e etapa Qualification: Propostas no funil × Propostas indicadas (e os valores). Diga sempre a data da base."),
    };

    private sealed record LinhaFunil(string Vendedor, string Etapa, int Qtd, double Valor, int QtdInd, double ValorInd)
    {
        public int QtdNao => Qtd - QtdInd;
        public double ValorNao => Math.Round(Valor - ValorInd, 2);
        public double? PctQtd => Qtd > 0 ? Math.Round(QtdInd * 100.0 / Qtd, 1) : null;
        public double? PctValor => Valor > 0 ? Math.Round(ValorInd / Valor * 100, 1) : null;
    }

    /// <summary>Funil completo × funil indicado, por vendedor e etapa (vendedor = null: todos os vendedores, por etapa).</summary>
    private static List<LinhaFunil> Funil(List<Linha> linhas, bool porVendedor) =>
        linhas.GroupBy(l => (Vendedor: porVendedor ? l.Vendedor : "Todos os vendedores", l.Etapa))
            .Select(g => new LinhaFunil(g.Key.Vendedor, g.Key.Etapa, g.Count(), Math.Round(g.Sum(x => x.Valor), 2),
                g.Count(x => x.Indicada), Math.Round(g.Where(x => x.Indicada).Sum(x => x.Valor), 2)))
            .OrderBy(f => f.Vendedor, StringComparer.CurrentCultureIgnoreCase).ThenBy(f => RankEtapa(f.Etapa)).ThenBy(f => f.Etapa)
            .ToList();

    private sealed record LinhaMes(string Mes, int Ano, int Qtd, double Valor, int QtdInd, double ValorInd, string Maior, double MaiorValor);

    /// <summary>O que está EM ABERTO para fechar em cada mês (data prevista), e quanto disso foi indicado na previsão.</summary>
    private static List<LinhaMes> Meses(List<Linha> linhas) =>
        linhas.Where(l => l.Aberta && l.O.ExpectedDateValue is not null)
            .GroupBy(l => l.O.ExpectedDateValue!.Value.ToString("yyyy-MM"))
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var maior = g.OrderByDescending(x => x.Valor).First();
                return new LinhaMes(g.Key, int.Parse(g.Key[..4]), g.Count(), Math.Round(g.Sum(x => x.Valor), 2),
                    g.Count(x => x.Indicada), Math.Round(g.Where(x => x.Indicada).Sum(x => x.Valor), 2),
                    $"{maior.O.ProposalNumber} · {maior.O.Name} · {maior.Vendedor}", maior.Valor);
            }).ToList();

    private static void AbaMeses(XLWorkbook wb, List<LinhaMes> meses)
    {
        var ws = wb.Worksheets.Add("Funil por mês de fechamento");
        var cab = new[] { "Mês previsto", "Ano previsto", "Propostas em aberto", "Valor em aberto (R$)", "Propostas indicadas na previsão", "Valor indicado (R$)", "Valor não indicado (R$)", "Maior oportunidade do mês", "Valor da maior (R$)" };
        for (var c = 0; c < cab.Length; c++) ws.Cell(1, c + 1).SetValue(cab[c]);
        var r = 2;
        foreach (var m in meses)
        {
            ws.Cell(r, 1).SetValue(m.Mes); ws.Cell(r, 2).SetValue(m.Ano);
            ws.Cell(r, 3).SetValue(m.Qtd); ws.Cell(r, 4).SetValue(m.Valor);
            ws.Cell(r, 5).SetValue(m.QtdInd); ws.Cell(r, 6).SetValue(m.ValorInd);
            ws.Cell(r, 7).SetValue(Math.Round(m.Valor - m.ValorInd, 2));
            ws.Cell(r, 8).SetValue(m.Maior); ws.Cell(r, 9).SetValue(m.MaiorValor);
            r++;
        }
        if (r > 2)
        {
            ws.Range(1, 1, r - 1, cab.Length).CreateTable("FunilMes");
            foreach (var col in new[] { 4, 6, 7, 9 }) ws.Range(2, col, r - 1, col).Style.NumberFormat.Format = "#,##0.00";
        }
        ws.Columns().AdjustToContents(1, Math.Min(r, 300), 8, 70);
        ws.SheetView.FreezeRows(1);
    }

    // ---- Resumos prontos (para o agente acertar mesmo sem fazer contas) ----
    private sealed record LinhaResumo(string Dimensao, string Item, int Qtd, double Valor, int QtdAberto, double ValorAberto,
        int QtdInd, double ValorInd, double ChanceAberto)
    {
        public double ValorNaoInd => Math.Round(Valor - ValorInd, 2);
        public double? PctInd => Valor > 0 ? Math.Round(ValorInd / Valor * 100, 1) : null;
    }

    /// <summary>Totais prontos por dimensão (vendedor, setor, cliente…): funil completo, em aberto e indicado na previsão.</summary>
    private List<LinhaResumo> Resumos(List<Linha> linhas)
    {
        var dims = new (string Nome, Func<Linha, string> Chave)[]
        {
            ("Total", _ => "Todos"),
            ("Vendedor", l => l.Vendedor),
            ("Setor", l => l.Setor),
            ("Etapa", l => l.Etapa),
            ("Situação", l => l.Situacao),
            ("Categoria da previsão", l => l.Categoria),
            ("Ano previsto", l => l.O.ExpectedDateValue?.Year.ToString() ?? "(sem data)"),
            ("Mês previsto", l => l.O.ExpectedDateValue?.ToString("yyyy-MM") ?? "(sem data)"),
            ("Cliente", l => _cat.CustomerName(l.O.CustomerId) is { Length: > 0 } c ? c : "(sem cliente)"),
            ("Mercado", l => _cat.MarketName(l.O.MarketId) is { Length: > 0 } m ? m : "(sem mercado)"),
            ("País", l => _cat.CountryName(l.O.CountryId) is { Length: > 0 } p ? p : "(sem país)"),
            ("Produto", l => _cat.ProductName(l.O.ProductId) is { Length: > 0 } p ? p : "(sem produto)"),
            ("Business Unit", l => _cat.BuName(l.O.PvBusinessUnitId) is { Length: > 0 } b ? b : "(sem BU)"),
            ("Vendedor × Setor", l => $"{l.Vendedor} · {l.Setor}"),
            ("Vendedor × Ano previsto", l => $"{l.Vendedor} · {l.O.ExpectedDateValue?.Year.ToString() ?? "(sem data)"}"),
            ("Vendedor × Mês previsto", l => $"{l.Vendedor} · {l.O.ExpectedDateValue?.ToString("yyyy-MM") ?? "(sem data)"}"),
        };
        var r = new List<LinhaResumo>();
        foreach (var (nome, chave) in dims)
            r.AddRange(linhas.GroupBy(chave).Select(g => new LinhaResumo(nome, g.Key,
                    g.Count(), Math.Round(g.Sum(x => x.Valor), 2),
                    g.Count(x => x.Aberta), Math.Round(g.Where(x => x.Aberta).Sum(x => x.Valor), 2),
                    g.Count(x => x.Indicada), Math.Round(g.Where(x => x.Indicada).Sum(x => x.Valor), 2),
                    Math.Round(g.Where(x => x.Aberta).Sum(x => x.Chance), 2)))
                .OrderByDescending(x => nome.Contains("Mês") || nome.Contains("Ano") ? 0 : x.Valor).ThenBy(x => x.Item, StringComparer.CurrentCultureIgnoreCase));
        return r;
    }

    private static void AbaResumos(XLWorkbook wb, List<LinhaResumo> res)
    {
        var ws = wb.Worksheets.Add("Resumos");
        var cab = new[]
        {
            "Dimensão", "Item", "Propostas no funil", "Valor no funil (R$)", "Propostas em aberto", "Valor em aberto (R$)",
            "Propostas indicadas na previsão", "Valor indicado (R$)", "Valor não indicado (R$)", "% do valor indicado", "Chance de conversão em aberto (R$)",
        };
        for (var c = 0; c < cab.Length; c++) ws.Cell(1, c + 1).SetValue(cab[c]);
        var r = 2;
        foreach (var x in res)
        {
            ws.Cell(r, 1).SetValue(x.Dimensao); ws.Cell(r, 2).SetValue(x.Item);
            ws.Cell(r, 3).SetValue(x.Qtd); ws.Cell(r, 4).SetValue(x.Valor);
            ws.Cell(r, 5).SetValue(x.QtdAberto); ws.Cell(r, 6).SetValue(x.ValorAberto);
            ws.Cell(r, 7).SetValue(x.QtdInd); ws.Cell(r, 8).SetValue(x.ValorInd);
            ws.Cell(r, 9).SetValue(x.ValorNaoInd);
            if (x.PctInd is double p) ws.Cell(r, 10).SetValue(p / 100);
            ws.Cell(r, 11).SetValue(x.ChanceAberto);
            r++;
        }
        if (r > 2)
        {
            ws.Range(1, 1, r - 1, cab.Length).CreateTable("Resumos");
            foreach (var col in new[] { 4, 6, 8, 9, 11 }) ws.Range(2, col, r - 1, col).Style.NumberFormat.Format = "#,##0.00";
            ws.Range(2, 10, r - 1, 10).Style.NumberFormat.Format = "0.0%";
        }
        ws.Columns().AdjustToContents(1, Math.Min(r, 300), 8, 60);
        ws.SheetView.FreezeRows(1);
    }

    // ---------------------------------------------------------------- Excel
    /// <summary>O Excel do relatório (Leia-me, Funil por vendedor e etapa, Funil por etapa, Oportunidades).</summary>
    public byte[] Gerar() => GerarExcel(Linhas(), DateTime.Now);

    private static readonly string[] CabFunil =
    {
        "Vendedor", "Etapa", "Propostas no funil", "Valor no funil (R$)", "Propostas indicadas na previsão", "Valor indicado (R$)",
        "Propostas não indicadas", "Valor não indicado (R$)", "% das propostas indicadas", "% do valor indicado",
    };

    private static void AbaFunil(XLWorkbook wb, string nome, string tabela, List<LinhaFunil> funil)
    {
        var ws = wb.Worksheets.Add(nome);
        for (var c = 0; c < CabFunil.Length; c++) ws.Cell(1, c + 1).SetValue(CabFunil[c]);
        var r = 2;
        foreach (var f in funil)
        {
            ws.Cell(r, 1).SetValue(f.Vendedor); ws.Cell(r, 2).SetValue(f.Etapa);
            ws.Cell(r, 3).SetValue(f.Qtd); ws.Cell(r, 4).SetValue(f.Valor);
            ws.Cell(r, 5).SetValue(f.QtdInd); ws.Cell(r, 6).SetValue(f.ValorInd);
            ws.Cell(r, 7).SetValue(f.QtdNao); ws.Cell(r, 8).SetValue(f.ValorNao);
            if (f.PctQtd is double pq) ws.Cell(r, 9).SetValue(pq / 100);
            if (f.PctValor is double pv) ws.Cell(r, 10).SetValue(pv / 100);
            r++;
        }
        if (r > 2)
        {
            ws.Range(1, 1, r - 1, CabFunil.Length).CreateTable(tabela);
            foreach (var col in new[] { 4, 6, 8 }) ws.Range(2, col, r - 1, col).Style.NumberFormat.Format = "#,##0.00";
            ws.Range(2, 9, r - 1, 10).Style.NumberFormat.Format = "0.0%";
        }
        ws.Columns().AdjustToContents(1, Math.Min(r, 300), 8, 50);
        ws.SheetView.FreezeRows(1);
    }

    private byte[] GerarExcel(List<Linha> linhas, DateTime agora)
    {
        using var wb = new XLWorkbook();

        var lm = wb.Worksheets.Add("Leia-me");
        lm.Cell(1, 1).SetValue("Campo"); lm.Cell(1, 2).SetValue("Descrição");
        var li = 2;
        lm.Cell(li, 1).SetValue("Gerada em"); lm.Cell(li++, 2).SetValue(agora.ToString("dd/MM/yyyy HH:mm", Br));
        lm.Cell(li, 1).SetValue("Oportunidades"); lm.Cell(li++, 2).SetValue($"{linhas.Count:N0} no funil · {linhas.Count(l => l.Indicada):N0} indicadas na previsão");
        foreach (var (c, d) in Regras) { lm.Cell(li, 1).SetValue(c); lm.Cell(li++, 2).SetValue(d); }
        lm.Row(1).Style.Font.Bold = true;
        lm.Column(1).Width = 26; lm.Column(2).Width = 120; lm.Column(2).Style.Alignment.WrapText = true;

        AbaFunil(wb, "Funil por vendedor e etapa", "FunilVendedorEtapa", Funil(linhas, true));
        AbaFunil(wb, "Funil por etapa", "FunilEtapa", Funil(linhas, false));
        AbaMeses(wb, Meses(linhas));
        AbaResumos(wb, Resumos(linhas));

        var ws = wb.Worksheets.Add("Oportunidades");
        var cab = new[]
        {
            "Vendedor", "Etapa", "Indicada na previsão", "Valor (R$)", "Valor indicado (R$)", "Número da proposta", "Oportunidade", "Cliente",
            "Setor", "Situação", "Categoria da previsão", "Chance de conversão (R$)",
            "Data prevista de fechamento", "Mês previsto", "Ano previsto", "% de ganho", "% de sair no mês", "Mercado", "País", "Produto", "Business Unit", "Atualizada em",
        };
        for (var c = 0; c < cab.Length; c++) ws.Cell(1, c + 1).SetValue(cab[c]);
        var r = 2;
        foreach (var l in linhas)
        {
            var o = l.O; var d = o.ExpectedDateValue;
            var k = 1;
            ws.Cell(r, k++).SetValue(l.Vendedor);
            ws.Cell(r, k++).SetValue(l.Etapa);
            ws.Cell(r, k++).SetValue(l.Indicada ? "Sim" : "Não");
            ws.Cell(r, k++).SetValue(l.Valor);
            ws.Cell(r, k++).SetValue(l.Indicada ? l.Valor : 0d);
            ws.Cell(r, k++).SetValue(o.ProposalNumber);
            ws.Cell(r, k++).SetValue(o.Name);
            ws.Cell(r, k++).SetValue(_cat.CustomerName(o.CustomerId));
            ws.Cell(r, k++).SetValue(l.Setor);
            ws.Cell(r, k++).SetValue(l.Situacao);
            ws.Cell(r, k++).SetValue(l.Categoria);
            ws.Cell(r, k++).SetValue(l.Chance);
            if (d is DateTime dd) { ws.Cell(r, k).SetValue(dd); ws.Cell(r, k + 1).SetValue(dd.ToString("yyyy-MM")); ws.Cell(r, k + 2).SetValue(dd.Year); }
            k += 3;
            ws.Cell(r, k++).SetValue(o.WinProbabilityValue / 100);
            ws.Cell(r, k++).SetValue(o.CloseProbabilityValue / 100);
            ws.Cell(r, k++).SetValue(_cat.MarketName(o.MarketId));
            ws.Cell(r, k++).SetValue(_cat.CountryName(o.CountryId));
            ws.Cell(r, k++).SetValue(_cat.ProductName(o.ProductId));
            ws.Cell(r, k++).SetValue(_cat.BuName(o.PvBusinessUnitId));
            if (o.UpdatedAtValue is DateTime up) ws.Cell(r, k).SetValue(up);
            r++;
        }
        if (linhas.Count > 0)
        {
            ws.Range(1, 1, r - 1, cab.Length).CreateTable("Oportunidades");
            foreach (var col in new[] { 4, 5, 12 }) ws.Range(2, col, r - 1, col).Style.NumberFormat.Format = "#,##0.00";
            ws.Range(2, 13, r - 1, 13).Style.NumberFormat.Format = "dd/mm/yyyy";
            ws.Range(2, 16, r - 1, 17).Style.NumberFormat.Format = "0%";
            ws.Range(2, 22, r - 1, 22).Style.NumberFormat.Format = "dd/mm/yyyy hh:mm";
        }
        ws.Columns().AdjustToContents(1, Math.Min(r, 300), 8, 60);
        ws.SheetView.FreezeRows(1);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ---------------------------------------------------------------- JSON
    /// <summary>O mesmo relatório em JSON (campos em português, valores numéricos em R$).</summary>
    public byte[] GerarJson() => GerarJson(Linhas(), DateTime.Now);

    private static object FunilJson(LinhaFunil f) => new
    {
        vendedor = f.Vendedor,
        etapa = f.Etapa,
        funilCompleto = new { propostas = f.Qtd, valor = f.Valor },
        funilIndicado = new { propostas = f.QtdInd, valor = f.ValorInd },
        naoIndicado = new { propostas = f.QtdNao, valor = f.ValorNao },
        percentualPropostasIndicadas = f.PctQtd,
        percentualValorIndicado = f.PctValor,
    };

    private byte[] GerarJson(List<Linha> linhas, DateTime agora)
    {
        var doc = new
        {
            leiaMe = new
            {
                titulo = "Previsão de vendas · Howden South America · funil completo × funil indicado na previsão",
                geradaEm = agora.ToString("yyyy-MM-ddTHH:mm"),
                geradaEmTexto = agora.ToString("dd/MM/yyyy HH:mm", Br),
                moeda = "R$",
                propostasNoFunil = linhas.Count,
                propostasIndicadas = linhas.Count(l => l.Indicada),
                regras = Regras.ToDictionary(x => x.Campo, x => x.Descricao),
            },
            funilPorVendedorEEtapa = Funil(linhas, true).Select(FunilJson),
            funilPorEtapa = Funil(linhas, false).Select(FunilJson),
            resumos = Resumos(linhas).Select(x => new
            {
                dimensao = x.Dimensao, item = x.Item,
                funilCompleto = new { propostas = x.Qtd, valor = x.Valor },
                emAberto = new { propostas = x.QtdAberto, valor = x.ValorAberto },
                indicadas = new { propostas = x.QtdInd, valor = x.ValorInd },
                valorNaoIndicado = x.ValorNaoInd, percentualValorIndicado = x.PctInd, chanceConversaoEmAberto = x.ChanceAberto,
            }),
            funilPorMesDeFechamento = Meses(linhas).Select(m => new
            {
                mesPrevisto = m.Mes, anoPrevisto = m.Ano,
                emAberto = new { propostas = m.Qtd, valor = m.Valor },
                indicadas = new { propostas = m.QtdInd, valor = m.ValorInd },
                valorNaoIndicado = Math.Round(m.Valor - m.ValorInd, 2),
                maiorOportunidade = new { descricao = m.Maior, valor = m.MaiorValor },
            }),
            oportunidades = linhas.Select(l => new
            {
                vendedor = l.Vendedor,
                etapa = l.Etapa,
                indicadaNaPrevisao = l.Indicada,
                valor = l.Valor,
                valorIndicado = l.Indicada ? l.Valor : 0d,
                numeroProposta = l.O.ProposalNumber,
                oportunidade = l.O.Name,
                cliente = _cat.CustomerName(l.O.CustomerId),
                setor = l.Setor,
                situacao = l.Situacao,
                categoriaPrevisao = l.Categoria,
                chanceConversao = l.Chance,
                dataPrevistaFechamento = l.O.ExpectedDateValue?.ToString("yyyy-MM-dd"),
                mesPrevisto = l.O.ExpectedDateValue?.ToString("yyyy-MM"),
                anoPrevisto = l.O.ExpectedDateValue?.Year,
                percentualGanho = l.O.WinProbabilityValue,
                percentualSairNoMes = l.O.CloseProbabilityValue,
                mercado = _cat.MarketName(l.O.MarketId),
                pais = _cat.CountryName(l.O.CountryId),
                produto = _cat.ProductName(l.O.ProductId),
                businessUnit = _cat.BuName(l.O.PvBusinessUnitId),
                atualizadaEm = l.O.UpdatedAtValue?.ToString("yyyy-MM-ddTHH:mm"),
            }),
        };
        return JsonSerializer.SerializeToUtf8Bytes(doc, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // acentos legíveis (não ç)
        });
    }

    // ---------------------------------------------------------------- gravação
    /// <summary>
    /// Grava o Excel e o JSON na pasta configurada (sobrescreve). Sem pasta, ou pasta que não existe neste
    /// computador, não faz nada. Nunca lança: o resultado fica em UltimaMensagem.
    /// </summary>
    public bool Gravar()
    {
        lock (_lock)
        {
            var pasta = Pasta;
            if (pasta == "") { UltimaMensagem = "Pasta do Copilot não configurada (appsettings: Copilot:Pasta)."; return false; }
            if (!PastaOk) { UltimaMensagem = $"A pasta {pasta} não existe neste computador."; return false; }
            try
            {
                var linhas = Linhas(); var agora = DateTime.Now;
                Escrever(Path.Combine(pasta, NomeArquivo), GerarExcel(linhas, agora));
                Escrever(Path.Combine(pasta, NomeJson), GerarJson(linhas, agora));
                UltimaGravacao = agora;
                UltimaMensagem = $"Relatório do Copilot atualizado em {pasta} às {agora:HH:mm} ({linhas.Count:N0} oportunidades).";
                return true;
            }
            catch (Exception ex)
            {
                UltimaMensagem = "Não foi possível gravar o relatório do Copilot: " + ex.Message;
                return false;
            }
        }
    }

    /// <summary>Grava num temporário e troca de uma vez: o OneDrive nunca sobe um arquivo pela metade.</summary>
    private static void Escrever(string destino, byte[] bytes)
    {
        var tmp = destino + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, destino, overwrite: true);
    }
}
