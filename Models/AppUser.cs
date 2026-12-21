namespace HowdenSalesForecast.Models;

// ---------------------------------------------------------------------------
// Conta de acesso à plataforma (controle de acesso por vendedor).
// Cada vendedor tem login/senha e enxerga apenas a carteira permitida
// (a dele + as que o PDF de regras autoriza). Diretor/Controle veem tudo.
// ---------------------------------------------------------------------------
public class AppUser
{
    public string Login { get; set; } = "";       // chave única (minúsculo)
    public string Nome { get; set; } = "";         // nome de exibição
    public string Role { get; set; } = AccessRoles.Vendedor;
    public string Salt { get; set; } = "";         // sal do hash da senha
    public string Hash { get; set; } = "";         // SHA-256(sal + senha)
    public string Vendedores { get; set; } = "";   // canônicos separados por ';' (só role vendedor)
    public string AbasExtras { get; set; } = "";   // abas liberadas além das do papel, separadas por ';' (ex.: "vendido")
    public string Ativo { get; set; } = "Sim";
    public string UpdatedBy { get; set; } = "";
    public string UpdatedAt { get; set; } = "";

    public bool IsActive => !string.Equals(Ativo, "Nao", StringComparison.OrdinalIgnoreCase)
                          && !string.Equals(Ativo, "Não", StringComparison.OrdinalIgnoreCase);

    // Diretor/Controle/Admin/Gestor enxergam TODOS os vendedores.
    public bool ScopeAll => AccessRoles.SeesAll(Role);
    /// <summary>Setor a que o papel está preso ("AFM" para o Gestor Aftermarket; vazio = todos).</summary>
    public string SetorFixo => AccessRoles.SetorFixo(Role);

    public List<string> VendedorList =>
        Vendedores.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>Abas extras válidas deste login (só as de <see cref="AccessRoles.AbasLiberaveis"/>).</summary>
    public List<string> AbasExtrasList => AccessRoles.ParseExtras(AbasExtras);
}

// Papéis de acesso e as abas que cada um enxerga.
public static class AccessRoles
{
    public const string Vendedor = "vendedor";
    public const string Controle = "controle";
    public const string Diretor = "diretor";
    public const string GestorAfm = "gestor_afm";   // Gestor Aftermarket: tudo de todos, mas só o setor AFM
    public const string Admin = "admin";

    public static readonly (string Role, string Label)[] All =
    {
        (Vendedor, "Vendedor"),
        (Controle, "Controle"),
        (Diretor, "Diretor"),
        (GestorAfm, "Gestor Aftermarket"),
        (Admin, "Administrador"),
    };

    public static string Label(string role) => All.FirstOrDefault(x => x.Role == role).Label ?? "Vendedor";

    public static string Normalize(string? role)
    {
        var r = (role ?? "").Trim().ToLowerInvariant();
        return All.Any(x => x.Role == r) ? r : Vendedor;
    }

    // Roles que enxergam a base inteira (sem recorte por vendedor).
    public static bool SeesAll(string role) => role is Controle or Diretor or Admin or GestorAfm;

    // Recorte por SETOR: o Gestor Aftermarket só vê o que é AFM (coluna Setor);
    // nada de NB. Vazio = sem recorte de setor.
    public static string SetorFixo(string role) => Normalize(role) == GestorAfm ? "AFM" : "";

    // Abas (chaves iguais às do NavMenu) permitidas por papel.
    public static readonly Dictionary<string, string[]> Tabs = new()
    {
        [Vendedor] = new[] { "executivo", "oportunidades", "followup" },
        [Diretor]  = new[] { "executivo", "oportunidades", "followup" },
        [Controle] = new[] { "executivo", "oportunidades", "controle" },
        [GestorAfm] = new[] { "executivo", "oportunidades", "controle", "aplicacao" },
        [Admin]    = new[] { "executivo", "conversao", "vendas", "vendido", "resumo", "apresentacao", "oportunidades", "followup", "controle", "aplicacao", "listas", "configuracoes", "identidade", "administracao", "repetidas" },
    };

    public static bool CanTab(string role, string tabKey) =>
        Tabs.TryGetValue(Normalize(role), out var keys) && keys.Contains(tabKey);

    // ---- Abas extras por login ----
    // Uma aba pode ser liberada para um login específico, sem mudar o papel
    // (que valeria para todos daquele papel). Só entram aqui abas cuja página
    // é protegida pela política "aba:<chave>" — as outras abas de administrador
    // têm regras internas só para admin e não funcionariam liberadas assim.
    public static readonly (string Key, string Label)[] AbasLiberaveis =
    {
        ("vendido", "Vendido"),
    };

    /// <summary>Claim com as abas extras do login (separadas por ';').</summary>
    public const string AbasClaim = "abas";

    /// <summary>Quando as abas extras do cookie foram lidas da conta (UTC, ISO).</summary>
    public const string AcessoLidoClaim = "acesso_lido";

    /// <summary>Prefixo das políticas de autorização por aba (ex.: "aba:vendido").</summary>
    public const string PoliticaAba = "aba:";

    public static List<string> ParseExtras(string? abas) =>
        (abas ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(a => a.ToLowerInvariant())
            .Where(a => AbasLiberaveis.Any(x => x.Key == a))
            .Distinct().ToList();

    /// <summary>Aba permitida pelo papel OU liberada para o login.</summary>
    public static bool CanTab(string role, string tabKey, string? abasExtras) =>
        CanTab(role, tabKey) || ParseExtras(abasExtras).Contains(tabKey);
}
