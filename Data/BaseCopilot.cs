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
//   Base_Previsao_NB_AFM.xlsx   abas Leia-me · Oportunidades · Vendedor x Etapa
//   Base_Previsao_NB_AFM.json   { leiaMe, oportunidades[], vendedorEtapa[], totaisVendedor[] }
// É o que permite perguntar ao agente, por exemplo, "quanto o André tem em
// Closing e quanto indicou na previsão?".
//
// Regras (as da Visão Executiva): cada número de proposta uma vez (Unicas), fora
// as que viraram venda indicada no Controle, vendedor com o nome unificado, valor
// em R$ (Amount convertido do CRM). Os resumos usam só as oportunidades em aberto.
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
    /// <summary>A pasta existe neste computador (só aí se grava).</summary>
    public bool PastaOk => Pasta != "" && Directory.Exists(Pasta);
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
                    string.IsNullOrWhiteSpace(o.Stage) ? "(sem etapa)" : o.Stage.Trim(),
                    Math.Round(o.AmountBrl, 2), o.IndicadaValue, aberta, situacao,
                    ForecastCategories.Label(o.Category), Math.Round(ForecastCalc.ConversionBrl(o), 2));
            })
            .OrderBy(l => l.Vendedor, StringComparer.CurrentCultureIgnoreCase).ThenBy(l => l.Etapa).ThenByDescending(l => l.Valor)
            .ToList();

    private static readonly (string Campo, string Descricao)[] Regras =
    {
        ("Base", "Previsão de vendas da Howden South America (Visão Executiva do sistema Howden Sales Forecast): oportunidades do CRM (planilhas New Business e Aftermarket) e o que cada vendedor indicou na previsão."),
        ("Valor (R$)", "Amount convertido do CRM, em reais."),
        ("Situação", "Em aberto · Ganha · Perdida · Marcada como perdida pelo vendedor. As que viraram venda indicada (Controle) não entram."),
        ("Indicada na previsão", "Sim = o vendedor indicou a oportunidade na previsão de vendas do sistema. Valor indicado (R$) = o valor dessas oportunidades; nas não indicadas é 0."),
        ("Chance de conversão (R$)", "Valor × % de ganho × % de sair no mês (o mesmo da Visão Executiva)."),
        ("Vendedor", "Nome unificado (o mesmo vendedor escrito de formas diferentes nas planilhas aparece com um nome só)."),
        ("Etapa", "Etapa do funil (Stage). No Aftermarket, a etapa do CRM é convertida para a etapa equivalente do funil do New Business."),
        ("Número da proposta", "Cada número conta uma vez (o sistema ignora as repetições)."),
        ("Resumos", "Vendedor x Etapa e Totais por vendedor usam só as oportunidades EM ABERTO: quantidade e valor em aberto, quantidade e valor indicados na previsão e o valor em aberto NÃO indicado (diferença)."),
        ("Como responder", "Ex.: \"Quanto o André tem em Closing e quanto indicou na previsão?\" → use Vendedor x Etapa (vendedor contém \"André\", etapa Closing) ou some Valor (R$) e Valor indicado (R$) das oportunidades em aberto com esse vendedor e essa etapa. Diga sempre a data da base."),
    };

    // ---------------------------------------------------------------- Excel
    /// <summary>O Excel do relatório (Leia-me, Oportunidades, Vendedor x Etapa).</summary>
    public byte[] Gerar() => GerarExcel(Linhas(), DateTime.Now);

    private byte[] GerarExcel(List<Linha> linhas, DateTime agora)
    {
        using var wb = new XLWorkbook();

        var lm = wb.Worksheets.Add("Leia-me");
        lm.Cell(1, 1).SetValue("Campo"); lm.Cell(1, 2).SetValue("Descrição");
        var li = 2;
        lm.Cell(li, 1).SetValue("Gerada em"); lm.Cell(li++, 2).SetValue(agora.ToString("dd/MM/yyyy HH:mm", Br));
        lm.Cell(li, 1).SetValue("Oportunidades"); lm.Cell(li++, 2).SetValue($"{linhas.Count:N0} no total · {linhas.Count(l => l.Aberta):N0} em aberto");
        foreach (var (c, d) in Regras) { lm.Cell(li, 1).SetValue(c); lm.Cell(li++, 2).SetValue(d); }
        lm.Row(1).Style.Font.Bold = true;
        lm.Column(1).Width = 26; lm.Column(2).Width = 120; lm.Column(2).Style.Alignment.WrapText = true;

        var ws = wb.Worksheets.Add("Oportunidades");
        var cab = new[]
        {
            "Setor", "Número da proposta", "Oportunidade", "Cliente", "Vendedor", "Etapa", "Situação", "Valor (R$)",
            "Indicada na previsão", "Valor indicado (R$)", "Categoria da previsão", "Chance de conversão (R$)",
            "Data prevista de fechamento", "Mês previsto", "% de ganho", "% de sair no mês", "Mercado", "País", "Produto", "Business Unit", "Atualizada em",
        };
        for (var c = 0; c < cab.Length; c++) ws.Cell(1, c + 1).SetValue(cab[c]);
        var r = 2;
        foreach (var l in linhas)
        {
            var o = l.O; var d = o.ExpectedDateValue;
            var k = 1;
            ws.Cell(r, k++).SetValue(l.Setor);
            ws.Cell(r, k++).SetValue(o.ProposalNumber);
            ws.Cell(r, k++).SetValue(o.Name);
            ws.Cell(r, k++).SetValue(_cat.CustomerName(o.CustomerId));
            ws.Cell(r, k++).SetValue(l.Vendedor);
            ws.Cell(r, k++).SetValue(l.Etapa);
            ws.Cell(r, k++).SetValue(l.Situacao);
            ws.Cell(r, k++).SetValue(l.Valor);
            ws.Cell(r, k++).SetValue(l.Indicada ? "Sim" : "Não");
            ws.Cell(r, k++).SetValue(l.Indicada ? l.Valor : 0d);
            ws.Cell(r, k++).SetValue(l.Categoria);
            ws.Cell(r, k++).SetValue(l.Chance);
            if (d is DateTime dd) { ws.Cell(r, k).SetValue(dd); ws.Cell(r, k + 1).SetValue(dd.ToString("yyyy-MM")); }
            k += 2;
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
            foreach (var col in new[] { 8, 10, 12 }) ws.Range(2, col, r - 1, col).Style.NumberFormat.Format = "#,##0.00";
            ws.Range(2, 13, r - 1, 13).Style.NumberFormat.Format = "dd/mm/yyyy";
            ws.Range(2, 15, r - 1, 16).Style.NumberFormat.Format = "0%";
            ws.Range(2, 21, r - 1, 21).Style.NumberFormat.Format = "dd/mm/yyyy hh:mm";
        }
        ws.Columns().AdjustToContents(1, Math.Min(r, 300), 8, 60);
        ws.SheetView.FreezeRows(1);

        var rs = wb.Worksheets.Add("Vendedor x Etapa");
        var cab2 = new[]
        {
            "Vendedor", "Etapa", "Setor", "Oportunidades em aberto", "Valor em aberto (R$)",
            "Oportunidades indicadas", "Valor indicado (R$)", "Valor em aberto não indicado (R$)", "% do valor indicado",
        };
        for (var c = 0; c < cab2.Length; c++) rs.Cell(1, c + 1).SetValue(cab2[c]);
        var r2 = 2;
        foreach (var g in Resumo(linhas))
        {
            rs.Cell(r2, 1).SetValue(g.Vendedor); rs.Cell(r2, 2).SetValue(g.Etapa); rs.Cell(r2, 3).SetValue(g.Setor);
            rs.Cell(r2, 4).SetValue(g.Qtd); rs.Cell(r2, 5).SetValue(g.Aberto);
            rs.Cell(r2, 6).SetValue(g.QtdIndicadas); rs.Cell(r2, 7).SetValue(g.Indicado);
            rs.Cell(r2, 8).SetValue(g.Aberto - g.Indicado);
            if (g.Aberto > 0) rs.Cell(r2, 9).SetValue(g.Indicado / g.Aberto);
            r2++;
        }
        if (r2 > 2)
        {
            rs.Range(1, 1, r2 - 1, cab2.Length).CreateTable("VendedorEtapa");
            rs.Range(2, 5, r2 - 1, 5).Style.NumberFormat.Format = "#,##0.00";
            rs.Range(2, 7, r2 - 1, 8).Style.NumberFormat.Format = "#,##0.00";
            rs.Range(2, 9, r2 - 1, 9).Style.NumberFormat.Format = "0%";
        }
        rs.Columns().AdjustToContents(1, Math.Min(r2, 300), 8, 50);
        rs.SheetView.FreezeRows(1);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private sealed record GrupoResumo(string Vendedor, string Etapa, string Setor, int Qtd, double Aberto, int QtdIndicadas, double Indicado);

    /// <summary>Em aberto × indicado na previsão, por vendedor, etapa e setor (só as em aberto).</summary>
    private static List<GrupoResumo> Resumo(List<Linha> linhas) =>
        linhas.Where(l => l.Aberta).GroupBy(l => (l.Vendedor, l.Etapa, l.Setor))
            .OrderBy(g => g.Key.Vendedor, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Key.Etapa).ThenBy(g => g.Key.Setor)
            .Select(g => new GrupoResumo(g.Key.Vendedor, g.Key.Etapa, g.Key.Setor, g.Count(), Math.Round(g.Sum(x => x.Valor), 2),
                g.Count(x => x.Indicada), Math.Round(g.Where(x => x.Indicada).Sum(x => x.Valor), 2)))
            .ToList();

    // ---------------------------------------------------------------- JSON
    /// <summary>O mesmo relatório em JSON (campos em português, valores numéricos em R$).</summary>
    public byte[] GerarJson() => GerarJson(Linhas(), DateTime.Now);

    private byte[] GerarJson(List<Linha> linhas, DateTime agora)
    {
        var resumo = Resumo(linhas);
        var doc = new
        {
            leiaMe = new
            {
                titulo = "Previsão de vendas · Howden South America (NB + AFM × indicado na previsão)",
                geradaEm = agora.ToString("yyyy-MM-ddTHH:mm"),
                geradaEmTexto = agora.ToString("dd/MM/yyyy HH:mm", Br),
                moeda = "R$",
                oportunidades = linhas.Count,
                oportunidadesEmAberto = linhas.Count(l => l.Aberta),
                regras = Regras.ToDictionary(x => x.Campo, x => x.Descricao),
            },
            totaisVendedor = linhas.Where(l => l.Aberta).GroupBy(l => l.Vendedor)
                .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => new
                {
                    vendedor = g.Key,
                    oportunidadesEmAberto = g.Count(),
                    valorEmAberto = Math.Round(g.Sum(x => x.Valor), 2),
                    oportunidadesIndicadas = g.Count(x => x.Indicada),
                    valorIndicado = Math.Round(g.Where(x => x.Indicada).Sum(x => x.Valor), 2),
                    valorNaoIndicado = Math.Round(g.Where(x => !x.Indicada).Sum(x => x.Valor), 2),
                }),
            vendedorEtapa = resumo.Select(g => new
            {
                vendedor = g.Vendedor, etapa = g.Etapa, setor = g.Setor,
                oportunidadesEmAberto = g.Qtd, valorEmAberto = g.Aberto,
                oportunidadesIndicadas = g.QtdIndicadas, valorIndicado = g.Indicado,
                valorNaoIndicado = Math.Round(g.Aberto - g.Indicado, 2),
                percentualIndicado = g.Aberto > 0 ? Math.Round(g.Indicado / g.Aberto * 100, 1) : (double?)null,
            }),
            oportunidades = linhas.Select(l => new
            {
                setor = l.Setor,
                numeroProposta = l.O.ProposalNumber,
                oportunidade = l.O.Name,
                cliente = _cat.CustomerName(l.O.CustomerId),
                vendedor = l.Vendedor,
                etapa = l.Etapa,
                situacao = l.Situacao,
                valor = l.Valor,
                indicadaNaPrevisao = l.Indicada,
                valorIndicado = l.Indicada ? l.Valor : 0d,
                categoriaPrevisao = l.Categoria,
                chanceConversao = l.Chance,
                dataPrevistaFechamento = l.O.ExpectedDateValue?.ToString("yyyy-MM-dd"),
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
            if (!Directory.Exists(pasta)) { UltimaMensagem = $"A pasta {pasta} não existe neste computador."; return false; }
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
