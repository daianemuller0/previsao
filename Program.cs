using System.Globalization;
using System.Security.Claims;
using System.Text;
using HowdenSalesForecast.Components;
using HowdenSalesForecast.Data;
using HowdenSalesForecast.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

// Porta padrão (modo por-usuário). Para "servidor central", rode com:
//   "Howden Sales Forecast.exe" --urls http://0.0.0.0:5080
// Se a 5080 já estiver ocupada (o programa aberto noutra janela, por exemplo),
// usa a próxima porta livre em vez de encerrar com erro de bind do Kestrel.
var modoPessoal = string.IsNullOrEmpty(builder.Configuration["urls"]) &&
                  string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"));
if (modoPessoal)
{
    builder.WebHost.UseUrls($"http://localhost:{PortaLivre(5080)}");
}

// Primeira porta livre a partir de "inicial" (tenta 20; 0 = o SO escolhe).
static int PortaLivre(int inicial)
{
    for (var p = inicial; p < inicial + 20; p++)
    {
        try
        {
            var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, p);
            l.Start();
            l.Stop();
            return p;
        }
        catch (System.Net.Sockets.SocketException) { /* ocupada: tenta a próxima */ }
    }
    return 0;
}

// --- Blazor Server (componentes interativos no servidor) ---
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(o =>
    {
        // Quanto tempo um circuito sem conexão fica guardado esperando a volta.
        // Tem de ser MAIOR que a carência de encerramento (FecharAoSairSegundos,
        // 60s por padrão): senão a aba reconecta dentro do prazo, não acha mais o
        // circuito dela e mostra "falha ao reconectar" com o programa vivo.
        o.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(2);
    });

// O programa roda sem janela: quem o fecha é o navegador. No modo por-usuário,
// encerra o processo quando a última aba some — num servidor central isso
// derrubaria o serviço para todos, então lá fica desligado.
if (modoPessoal)
{
    builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler, DesligaAoFechar>();
    // Se o navegador nem chegar a abrir, ninguém se conecta: o programa desiste
    // em vez de ficar de pé para sempre, invisível.
    builder.Services.AddHostedService<EncerraSemNinguem>();
}

// --- Autenticação por cookie (sessão no navegador do usuário) ---
builder.Services.AddCascadingAuthenticationState();
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
        // O login fica guardado por 7 dias, e as abas extras iam junto no cookie
        // do dia do login: quem já estava logado não via a aba liberada depois.
        // Aqui as abas extras são relidas da conta a cada 5 minutos, sem precisar
        // sair e entrar.
        options.Events.OnValidatePrincipal = ctx =>
        {
            var atual = ctx.Principal;
            if (atual?.Identity is not ClaimsIdentity { IsAuthenticated: true } ident) return Task.CompletedTask;
            var lido = atual.FindFirst(AccessRoles.AcessoLidoClaim)?.Value;
            if (lido is not null && DateTime.TryParse(lido, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var quando)
                && DateTime.UtcNow - quando < TimeSpan.FromMinutes(5)) return Task.CompletedTask;

            string abas;
            try
            {
                var conta = ctx.HttpContext.RequestServices.GetRequiredService<UserRepository>()
                    .Get(atual.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "");
                // Sem conta (credencial mestre de administração): mantém o que tinha.
                abas = conta is null ? atual.FindFirst(AccessRoles.AbasClaim)?.Value ?? ""
                                     : string.Join(";", conta.AbasExtrasList);
            }
            catch { return Task.CompletedTask; }   // pasta de dados indisponível: segue com o cookie atual

            var nova = new ClaimsIdentity(
                atual.Claims.Where(c => c.Type != AccessRoles.AbasClaim && c.Type != AccessRoles.AcessoLidoClaim),
                ident.AuthenticationType);
            nova.AddClaim(new Claim(AccessRoles.AbasClaim, abas));
            nova.AddClaim(new Claim(AccessRoles.AcessoLidoClaim, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
            ctx.ReplacePrincipal(new ClaimsPrincipal(nova));
            ctx.ShouldRenew = true;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization(authOpts =>
{
    // Abas que podem ser liberadas por login (Administração › abas extras):
    // a página exige o papel que já tem a aba OU a aba no claim do login.
    foreach (var (abaLib, _) in AccessRoles.AbasLiberaveis)
        authOpts.AddPolicy(AccessRoles.PoliticaAba + abaLib, polAba => polAba.RequireAssertion(authCtx =>
            authCtx.User.Identity?.IsAuthenticated == true &&
            AccessRoles.CanTab(authCtx.User.FindFirst(ClaimTypes.Role)?.Value ?? "", abaLib,
                               authCtx.User.FindFirst(AccessRoles.AbasClaim)?.Value)));
});

// --- Dados: DuckDB sobre Parquet numa pasta (padrão aprovado internamente) ---
var dataFolder = builder.Configuration["Data:Folder"] ?? "data";
builder.Services.AddSingleton(new ParquetStore(dataFolder));
builder.Services.AddSingleton<Catalog>();
// Singleton: mantém o cache das oportunidades compartilhado entre as páginas.
builder.Services.AddSingleton<OpportunityRepository>();
// Importador de planilha (.xlsx/.xlsm/.xls/.csv) da base de oportunidades.
builder.Services.AddScoped<OpportunityImporter>();
// Listas de preenchimento (dados-mestre editáveis).
builder.Services.AddSingleton<ListRepository>();
// Controle Orçamentário (valores, auditoria e observações).
builder.Services.AddSingleton<ControleRepository>();
// Follow-up das propostas em aberto (estado + histórico de interações).
builder.Services.AddSingleton<FollowUpRepository>();
// Busca do contato do cliente (nome + e-mail) nos arquivos de proposta da rede.
builder.Services.AddSingleton<ContactLookupService>();
// Contas de acesso (login/senha + carteira permitida por vendedor).
builder.Services.AddSingleton<UserRepository>();
// Preferência de colunas da tabela de oportunidades, por usuário.
builder.Services.AddSingleton<ColumnPrefsRepository>();
// Ajustes dos gráficos de barras (ordem e espessura), por usuário.
builder.Services.AddSingleton<ChartPrefsRepository>();
// Abertura de rascunhos no Outlook (automação COM) para o follow-up em massa.
builder.Services.AddSingleton<OutlookMailService>();
// Gráficos personalizados do estúdio da Visão Executiva.
builder.Services.AddSingleton<ChartConfigRepository>();
// Identidade visual (logos da capa e da página interna).
builder.Services.AddSingleton<BrandRepository>();
// Compactação periódica dos Parquet em segundo plano.
builder.Services.AddHostedService<CompactionService>();
// Atualização da base às 08:00 e às 13:00, para quem deixa o programa aberto.
builder.Services.AddHostedService<AtualizacaoAgendada>();
// Sincronização das bases (planilhas do CRM na rede): New Business + Aftermarket.
builder.Services.AddSingleton<DataSyncService>();
// Guia Aplicação: planilhas de aplicadores (AFM + NB) unificadas numa tabela.
builder.Services.AddSingleton<AplicacaoService>();
builder.Services.AddSingleton<AtrasoVendedorRepository>();   // triagem das atrasadas: aplicador × vendedor
// Módulo Conversão: planilha de propostas (rede) + taxa USD/BRL por ano.
builder.Services.AddSingleton<ConversaoService>();
builder.Services.AddSingleton<CambioAnualRepository>();
// Guia Vendas × Propostas: vendas mês a mês, budgets e propostas informadas
builder.Services.AddSingleton<VendasMensaisRepository>();
builder.Services.AddSingleton<BaseCopilotService>();
builder.Services.AddSingleton<VendidoService>();
// Recorte das telas durante a sessão: abrir uma proposta e voltar não refaz os
// filtros. Scoped = por circuito, ou seja, por pessoa e por aba do navegador.
builder.Services.AddScoped<FiltroMemoria>();
// Cotações diárias do Banco Central (PTAX) — o fechamento do mês sai dessa série.
// Timeout curto de propósito: se a rede da empresa bloquear a saída, o programa
// não pode ficar pendurado esperando; o Controle digita a cotação e segue.
builder.Services.AddHttpClient("bcb", c => c.Timeout = TimeSpan.FromSeconds(12));
builder.Services.AddSingleton<CambioDiarioService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CambioDiarioService>());

var app = builder.Build();

// Cronômetro da subida: cada etapa que toca a pasta de rede imprime quanto
// levou. Quando alguém reclamar de demora para abrir, o console diz onde o
// tempo foi — em vez de adivinharmos.
var _t0 = System.Diagnostics.Stopwatch.StartNew();
var _log = Path.Combine(AppContext.BaseDirectory, "subida.log");

// Sem janela não há console para ler: as medições vão para "subida.log", ao lado
// do programa. É o que responde "por que demorou para abrir?".
void Anota(string linha)
{
    Console.WriteLine(linha);
    try { File.AppendAllText(_log, $"{DateTime.Now:dd/MM HH:mm:ss}  {linha}{Environment.NewLine}"); } catch { }
}

void Etapa(string nome, Action acao)
{
    var t = System.Diagnostics.Stopwatch.StartNew();
    try { acao(); }
    finally { Anota($"[subida] {nome}: {t.ElapsedMilliseconds} ms (total {_t0.ElapsedMilliseconds} ms)"); }
}

// Semente dos dados demonstrativos na primeira execução (pasta vazia).
using (var scope = app.Services.CreateScope())
{
    var store = scope.ServiceProvider.GetRequiredService<ParquetStore>();
    Anota($"[subida] pasta de dados: {store.Folder} · espelho local: {(store.EspelhoAtivo ? "sim" : "não (pasta local)")}");
    Etapa("catálogo", () => DbInitializer.Initialize(store, scope.ServiceProvider.GetRequiredService<Catalog>()));
    Etapa("listas", () => scope.ServiceProvider.GetRequiredService<ListRepository>().SeedIfEmpty());
    var controleRepo = scope.ServiceProvider.GetRequiredService<ControleRepository>();
    Etapa("controle", () => { controleRepo.SeedIfEmpty(); controleRepo.SeedRegistrosIfEmpty(); });
    Etapa("gráficos", () => scope.ServiceProvider.GetRequiredService<ChartConfigRepository>().SeedIfEmpty());
    // Contas de acesso: semeia os logins dos vendedores na primeira execução.
    Etapa("usuários", () => scope.ServiceProvider.GetRequiredService<UserRepository>().SeedIfEmpty());
}

// ---- Modo "só a base do Copilot" (tarefa agendada do Windows) ---------------
// "Howden Sales Forecast.exe" --BaseCopilot=true --Copilot:Pasta="C:\...\pasta"
// Importa as listagens NB/AFM da rede, grava o Excel do agente do Copilot na pasta
// e FECHA — sem tela e sem servidor. É o que deixa a base em dia nos horários das
// listagens (08:00 e 13:00) mesmo quando ninguém abriu o programa.
if (builder.Configuration.GetValue("BaseCopilot", false))
{
    try
    {
        var oppRepo = app.Services.GetRequiredService<OpportunityRepository>();
        Etapa("leitura da base", () => oppRepo.RemoveDemo());
        var sync = app.Services.GetRequiredService<DataSyncService>();
        Etapa("sincronização das planilhas", () => sync.SyncAll());
        Anota($"[base copilot] {sync.LastNb.Message}");
        Anota($"[base copilot] {sync.LastAfm.Message}");
        oppRepo.Refresh();
        var copilot = app.Services.GetRequiredService<BaseCopilotService>();
        var ok = false;
        Etapa("base do Copilot", () => ok = copilot.Gravar());
        Anota($"[base copilot] {copilot.UltimaMensagem}");
        Environment.ExitCode = ok ? 0 : 1;
    }
    catch (Exception ex)
    {
        Anota($"[base copilot] falhou: {ex.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

// Aquece o cache em SEGUNDO PLANO (compacta + lê a base). Não bloqueia a subida
// do app — mesmo com a pasta de rede lenta, a tela de login abre imediatamente.
_ = Task.Run(() =>
{
    try
    {
        var oppRepo = app.Services.GetRequiredService<OpportunityRepository>();
        // RemoveDemo já carrega o cache; só vale reler se ele tiver apagado algo.
        // Antes eram DUAS leituras completas da base a cada abertura — caro em
        // qualquer rede, proibitivo por VPN.
        var demos = 0;
        Etapa("leitura da base", () => demos = oppRepo.RemoveDemo());
        if (demos > 0) Etapa("releitura (demos removidas)", () => oppRepo.Refresh());
        // A compactação NÃO roda aqui: reescrever a base inteira na rede a cada
        // abertura é caro. O CompactionService cuida disso em segundo plano,
        // só quando há arquivos demais.

        // Atualiza as bases (New Business + Aftermarket) a partir das planilhas do
        // CRM na rede. Os vendedores atualizam o CRM e a exportação cai nesses
        // caminhos; a cada abertura do programa reimportamos o estado mais recente.
        var sync = app.Services.GetRequiredService<DataSyncService>();
        Etapa("sincronização das planilhas", () => sync.SyncAll());
        Anota($"[subida] {sync.LastNb.Message}");
        Anota($"[subida] {sync.LastAfm.Message}");

        // Planilha do módulo Conversão: lida na subida (só relê se o arquivo mudou).
        var conversao = app.Services.GetRequiredService<ConversaoService>();
        Etapa("conversão de propostas", () => conversao.Carregar(false));
        Anota($"[subida] Conversão: {conversao.Mensagem}");

        // Base do agente do Copilot: NÃO é gravada ao abrir — só pelo botão (a pasta do OneDrive é de uma pessoa só).
    }
    catch { /* pasta indisponível ou lenta: o app segue no ar */ }
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStaticFiles();
app.UseAntiforgery();
app.UseAuthentication();
app.UseAuthorization();

// --- Login/logout (precisam do HttpContext para gravar o cookie) ---
// Credencial única da equipe (Auth:Usuario / Auth:Senha). O "perfil" escolhido
// no formulário vira o papel (role) usado para adaptar a navegação — demonstra
// os três níveis de experiência (executivo, gestão, operação).
app.MapPost("/auth/login", async (HttpContext http, IConfiguration cfg, UserRepository users) =>
{
    var form = await http.Request.ReadFormAsync();
    var usuario = form["usuario"].ToString().Trim();
    var senha = form["senha"].ToString();

    List<Claim>? claims = null;

    // 1) Conta de acesso individual (vendedor / controle / diretor / admin).
    var login = usuario.ToLowerInvariant();
    if (login.Contains('@')) login = login.Split('@')[0];   // aceita usuario@dominio
    var user = users.Get(login);
    if (user is not null && user.IsActive && users.Verify(user, senha))
    {
        claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Login),
            new(ClaimTypes.Name, user.Nome),
            new(ClaimTypes.Role, AccessRoles.Normalize(user.Role)),
            new(AccessScope.VendedoresClaim, user.Vendedores),
            new(AccessRoles.AbasClaim, string.Join(";", user.AbasExtrasList)),
        };
    }

    // 2) Credencial mestre de administração (appsettings) — sempre disponível.
    if (claims is null)
    {
        var cfgUsuario = cfg["Auth:Usuario"] ?? "howden";
        var cfgSenha = cfg["Auth:Senha"] ?? "howden2026";
        if (usuario.Equals(cfgUsuario, StringComparison.OrdinalIgnoreCase) && senha == cfgSenha)
        {
            claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, "admin"),
                new(ClaimTypes.Name, "Administrador"),
                new(ClaimTypes.Role, AccessRoles.Admin),
                new(AccessScope.VendedoresClaim, ""),
            };
        }
    }

    if (claims is null) return Results.Redirect("/login?error=1");

    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
    return Results.Redirect("/");
}).DisableAntiforgery();

app.MapPost("/auth/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
}).DisableAntiforgery();

// Aviso de que a aba está sendo FECHADA de verdade (beacon do "pagehide", em
// app.js). É o que separa "a pessoa saiu" de "a conexão caiu": sem ele, o
// programa não teria como distinguir os dois e teria de escolher entre encerrar
// cedo demais ou tarde demais. Anônimo de propósito — o aviso também chega
// quando alguém fecha a aba na tela de login.
app.MapPost("/app/saindo", (IHostApplicationLifetime vida, IConfiguration cfg) =>
{
    var s = cfg.GetValue("FecharAoSairSegundos", DesligaAoFechar.PadraoSegundos);
    if (s > 0) DesligaAoFechar.AvisarSaida(vida, TimeSpan.FromSeconds(Math.Clamp(s, 5, 600)));
    return Results.NoContent();
}).AllowAnonymous().DisableAntiforgery();

// "O programa ainda está de pé?" — usado pela página quando a reconexão falha,
// para saber a hora certa de recarregar sozinha. Precisa ser barato e anônimo.
app.MapGet("/app/vivo", () => Results.NoContent()).AllowAnonymous();

// Exporta o forecast consolidado em CSV (BOM UTF-8, separador ';' p/ Excel pt-BR).
app.MapGet("/forecast/export", (HttpContext http, OpportunityRepository repo, Catalog cat) =>
{
    var today = DateTime.Today;
    // Recorte de acesso: cada login só exporta a carteira que pode enxergar, e
    // nunca as oportunidades já movidas para o Controle (venda indicada).
    var scope = AccessScope.Resolve(http.User);
    static string Campo(string s) => s.Contains(';') || s.Contains('"') || s.Contains('\n')
        ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    string Inv(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    var sb = new StringBuilder();
    sb.AppendLine("Proposta;Oportunidade;Categoria;Status pipeline;Data prevista;Quarter;Pais;Mercado;" +
                  "Produto;KAM;Cliente;Planta;Moeda;Valor USD;Valor BRL;GM%;Prob ganho;Prob periodo;" +
                  "Forecast ponderado USD;Margem USD;Risco;Categoria comercial;Proxima acao;Atualizado em");
    var exportaveis = repo.Unicas()   // número de proposta repetido conta uma vez
        .Where(o => !o.MovidaControleValue)
        .Where(o => scope.CanSeeVendedor(OpportunityImporter.CanonicalVendedor(cat.KamName(o.KamId))));
    foreach (var o in exportaveis)
    {
        var d = o.ExpectedDateValue ?? today;
        sb.AppendLine(string.Join(';', new[]
        {
            Campo(o.ProposalNumber), Campo(o.Name), ForecastCategories.Label(o.Category),
            Campo(cat.StageName(o.PipelineStageId)), Fmt.Date(o.ExpectedDate), Fmt.Quarter(d),
            Campo(cat.CountryName(o.CountryId)), Campo(cat.MarketName(o.MarketId)),
            Campo(cat.ProductName(o.ProductId)), Campo(cat.KamName(o.KamId)),
            Campo(cat.CustomerName(o.CustomerId)), Campo(cat.PlantName(o.PlantId)),
            o.CurrencyCode, Inv(o.AmountUsd), Inv(o.AmountBrl), Inv(o.GmPercentValue),
            Inv(o.WinProbabilityValue), Inv(o.CloseProbabilityValue),
            Inv(ForecastCalc.WeightedUsd(o)), Inv(ForecastCalc.MarginUsd(o)),
            RiskLevels.Label(ForecastCalc.Level(o, today)), o.CommercialCategory,
            Campo(o.NextAction), Fmt.Date(o.UpdatedAt),
        }));
    }
    var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    return Results.File(bytes, "text/csv; charset=utf-8", "forecast.csv");
}).RequireAuthorization();

// Exporta o Controle Orçamentário em CSV (separador ';' p/ Excel pt-BR).
app.MapGet("/controle/export", (ControleRepository repo, HttpRequest req) =>
{
    var year = int.TryParse(req.Query["ano"], out var y) ? y : DateTime.Today.Year;
    string Inv(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    var status = repo.MonthStatus(year);
    var sb = new StringBuilder();
    sb.AppendLine("Ano;Mes;Categoria;Orcamento;Realizado;Forecast;StatusMes;AtualizadoPor;AtualizadoEm");
    foreach (var e in repo.Entries(year).OrderBy(e => e.MonthV).ThenBy(e => e.Category))
        sb.AppendLine(string.Join(';', new[]
        {
            e.Year, e.Month, e.Category, Inv(e.BudgetV), Inv(e.RealizadoV),
            e.HasForecast ? Inv(e.ForecastV) : "", status.GetValueOrDefault(e.MonthV, "Aberto"),
            e.UpdatedBy, e.UpdatedAt,
        }));
    var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    return Results.File(bytes, "text/csv; charset=utf-8", $"controle_{year}.csv");
    // Mesma restrição da aba Controle: só Controle e Administrador.
}).RequireAuthorization(p => p.RequireRole(AccessRoles.Controle, AccessRoles.Admin, AccessRoles.GestorAfm));

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Modo por-usuário: abre o navegador ao iniciar. Desligue com "OpenBrowser": false.
if (builder.Configuration.GetValue("OpenBrowser", true))
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try
        {
            var url = (app.Urls.FirstOrDefault() ?? "http://localhost:5080")
                .Replace("0.0.0.0", "localhost").Replace("[::]", "localhost");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { /* sem navegador disponível: apenas ignora */ }
    });
}

app.Run();
