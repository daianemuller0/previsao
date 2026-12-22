namespace HowdenSalesForecast.Data;

// ---------------------------------------------------------------------------
// Guia Aplicação · triagem das propostas atrasadas.
//
// Uma proposta atrasada pode ser atraso do aplicador ou atraso do vendedor
// (faltou informação, definição comercial…). Por padrão, toda atrasada conta
// como do aplicador; a gestora arrasta para "vendedor" as que não são. Aqui
// fica gravado SÓ o que foi movido para o vendedor: a chave da proposta
// (origem + número), o motivo, quem moveu e quando. Voltar para o aplicador
// apaga a marca.
//
// Fica no ParquetStore (pasta de dados compartilhada), então todos veem a
// mesma triagem. Sem cache longo: cada leitura confere a pasta (o ParquetStore
// só relê os arquivos quando algo mudou), assim a marca feita numa máquina
// aparece nas outras ao atualizar a página.
// ---------------------------------------------------------------------------
public sealed class AtrasoVendedorRepository
{
    private const string Ent = "aplic_atraso_vendedor";
    private const string Cols = "id, motivo, por, em";

    public sealed record Marca(string Id, string Motivo, string Por, DateTime? Em);

    /// <summary>Motivos sugeridos ao mover uma proposta para o vendedor.</summary>
    public static readonly string[] Motivos =
    {
        "Aguardando informação do vendedor",
        "Aguardando retorno do cliente",
        "Definição comercial / preço",
        "Outro",
    };

    private readonly ParquetStore _store;
    public AtrasoVendedorRepository(ParquetStore store) => _store = store;

    /// <summary>Sobe a cada gravação feita por esta instância.</summary>
    public int Version { get; private set; }

    /// <summary>Chave da proposta: origem (AFM/NB) + número da cotação.</summary>
    public static string Chave(AplicacaoService.Linha l) =>
        (l.Origem ?? "").Trim().ToUpperInvariant() + "|" + (l.Chave ?? "").Trim().ToUpperInvariant();

    public Dictionary<string, Marca> Todas()
    {
        var d = new Dictionary<string, Marca>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var m in _store.ReadLatest(Ent, Cols, r => new Marca(
                         r.IsDBNull(0) ? "" : r.GetString(0),
                         r.IsDBNull(1) ? "" : r.GetString(1),
                         r.IsDBNull(2) ? "" : r.GetString(2),
                         !r.IsDBNull(3) && DateTime.TryParse(r.GetString(3), System.Globalization.CultureInfo.InvariantCulture,
                             System.Globalization.DateTimeStyles.RoundtripKind, out var em) ? em : null)))
                if (!string.IsNullOrWhiteSpace(m.Id)) d[m.Id] = m;
        }
        catch { /* primeira execução / pasta indisponível: nada marcado */ }
        return d;
    }

    public void Marcar(string id, string motivo, string por)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        _store.WriteRow(Ent, new KeyValuePair<string, object?>[]
        {
            new("id", id), new("motivo", motivo ?? ""), new("por", por ?? ""),
            new("em", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)),
        });
        Version++;
    }

    public void Desmarcar(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        _store.WriteRow(Ent, new KeyValuePair<string, object?>[] { new("id", id) }, deleted: true);
        Version++;
    }
}
