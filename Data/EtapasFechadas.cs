using HowdenSalesForecast.Models;

namespace HowdenSalesForecast.Data;

// ---------------------------------------------------------------------------
// Etapas que já FECHARAM a proposta e por isso não são funil:
//   · Closed Won e E1 Order Entry (ou OTP) → o pedido já chegou;
//   · Closed Lost, Closed Abandoned (e Cancelled, Project Cancelled…) → perdida/abandonada.
// Vale para a Visão Executiva e para a base do Copilot. A etapa comparada é a do
// funil (no Aftermarket, já convertida para a etapa equivalente do New Business).
// ---------------------------------------------------------------------------
public static class EtapasFechadas
{
    public const string Ganha = "Ganha (pedido recebido)";
    public const string Perdida = "Perdida";
    public const string Abandonada = "Abandonada";

    /// <summary>A etapa do funil (AFM convertido para a etapa equivalente do NB), sem espaços nas pontas; "" se vazia.</summary>
    public static string EtapaDoFunil(Opportunity o)
    {
        var afm = string.Equals(o.Setor, "AFM", StringComparison.OrdinalIgnoreCase) || o.Id.StartsWith("afm-", StringComparison.OrdinalIgnoreCase);
        var e = afm ? OpportunityImporter.MapAfmStage(o.Stage, o.StatusDescription) : o.Stage;
        return (e ?? "").Trim();
    }

    /// <summary>Situação de uma etapa fechada (Ganha / Perdida / Abandonada); null = etapa de funil (em aberto).</summary>
    public static string? Situacao(string etapa)
    {
        var n = new string((etapa ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (n is "closedwon" or "e1orderentry" or "otp") return Ganha;
        if (n.StartsWith("closedabandon")) return Abandonada;
        if (n.StartsWith("closed") || n.StartsWith("cancel") || n.StartsWith("projectcancel")) return Perdida;
        return null;
    }

    public const string EmAberto = "Em aberto";
    /// <summary>Os status, na ordem do filtro.</summary>
    public static readonly string[] Todos = { EmAberto, Ganha, Perdida, Abandonada };

    /// <summary>Status da oportunidade pela etapa: Em aberto (funil) · Ganha (pedido recebido) · Perdida · Abandonada.</summary>
    public static string Status(Opportunity o) => Situacao(EtapaDoFunil(o)) ?? EmAberto;

    /// <summary>A oportunidade está numa etapa fechada (fora do funil).</summary>
    public static bool Fechada(Opportunity o) => Situacao(EtapaDoFunil(o)) is not null;
}
