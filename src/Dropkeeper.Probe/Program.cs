using Dropkeeper.Core.Badges;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Steam;
using Dropkeeper.Core.Storage;
using QRCoder;

// Phase 0 probe: run by the owner against a real Steam account. Never prints tokens or cookies.
const string OutDir = "probe-out";
var recheck = TimeSpan.FromMinutes(15);

Console.OutputEncoding = System.Text.Encoding.UTF8;
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    Print("Ctrl+C recebido, encerrando...");
    cts.Cancel();
};

if (args.Length == 0 || args[0] is not ("login" or "badges" or "idle"))
{
    Console.WriteLine("Uso: login | badges | idle solo <appid> <minutos> | idle multi <minutos>");
    return 2;
}

var log = new RedactingLog();
var store = await TokenStoreFactory.CreateAsync(new ProcessRunner());
if (!store.IsPersistent)
    Print("AVISO: o armazenamento de token NAO e persistente (sem Secret Service). O QR sera pedido a cada execucao.");

await using var session = new SteamSession(store, log);
session.StatusChanged += s => Print($"EVENTO status={s}");
session.PlayingBlockedChanged += b => Print($"EVENTO PlayingBlocked={b}");
session.NewItemsReceived += () => Print("EVENTO NewItemsReceived");

var exit = 0;
try
{
    await EnsureLoggedInAsync(forceQr: args[0] == "login");
    if (args[0] != "login") exit = await RunCommandAsync();
}
catch (OperationCanceledException)
{
    Print("Cancelado.");
}
catch (Exception ex)
{
    Print($"ERRO {ex.GetType().Name}: {RedactingLog.Redact(ex.Message)}");
    exit = 1;
}
finally
{
    try
    {
        await session.SetGamesPlayedAsync([]);
        Print("Jogos declarados limpos.");
    }
    catch (Exception ex)
    {
        Print($"Falha ao limpar jogos: {RedactingLog.Redact(ex.Message)}");
    }
}
return exit; // `await using` disposes the session on the way out.

async Task EnsureLoggedInAsync(bool forceQr)
{
    if (!forceQr)
    {
        Print("Tentando retomar o login salvo...");
        if (await session.TryResumeAsync(cts.Token))
        {
            Print($"Login retomado sem QR. Conta={session.AccountName} SteamId={session.SteamId}");
            return;
        }
        Print("Nao foi possivel retomar; sera necessario o QR.");
    }

    Print("Abra o app Steam no celular e escaneie o QR abaixo.");
    Print("Obs.: a URL do desafio nao esta livre de segredos; por isso so o QR e mostrado, nunca a URL.");
    await session.LoginWithQrAsync(url =>
    {
        var ascii = new AsciiQRCode(new QRCodeGenerator().CreateQrCode(url, QRCodeGenerator.ECCLevel.L));
        Console.WriteLine(ascii.GetGraphic(1));
        Print("QR atualizado (a Steam renova o desafio periodicamente).");
    }, cts.Token);
    Print($"Login por QR concluido. Conta={session.AccountName} SteamId={session.SteamId}");
    Print(store.IsPersistent ? "Token salvo." : "Token NAO salvo (armazenamento nao persistente).");
}

async Task<int> RunCommandAsync()
{
    using var source = new SteamBadgeSource(session);
    switch (args[0])
    {
        case "badges":
            await SaveRawPagesAsync(await ListBadgesAsync(source));
            return 0;
        case "idle" when args is [_, "solo", var id, var min] && uint.TryParse(id, out var appId) && double.TryParse(min, out var m):
            await IdleAsync(source, [appId], TimeSpan.FromMinutes(m));
            return 0;
        case "idle" when args is [_, "multi", var min] && double.TryParse(min, out var m):
            var games = (await source.GetAllAsync(cts.Token)).Where(g => g.CardsRemaining > 0 && g.HoursPlayed < 3).Take(32).ToList();
            Print($"Declarando {games.Count} jogos (max 32).");
            await IdleAsync(source, games.Select(g => g.AppId).ToList(), TimeSpan.FromMinutes(m));
            return 0;
        default:
            Console.WriteLine("Uso: idle solo <appid> <minutos> | idle multi <minutos>");
            return 2;
    }
}

async Task<IReadOnlyList<GameState>> ListBadgesAsync(SteamBadgeSource source)
{
    var games = await source.GetAllAsync(cts.Token);
    Print($"{games.Count} jogos com cartas restantes:");
    Console.WriteLine($"{"appid",-10} {"cartas",-7} {"horas",-8} nome");
    foreach (var g in games)
        Console.WriteLine($"{g.AppId,-10} {g.CardsRemaining,-7} {g.HoursPlayed,-8:0.0} {g.Name}");
    return games;
}

async Task SaveRawPagesAsync(IReadOnlyList<GameState> games)
{
    Directory.CreateDirectory(OutDir);
    var profile = $"https://steamcommunity.com/profiles/{session.SteamId}";
    using var http = new HttpClient(new HttpClientHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };

    async Task SaveAsync(string url, string file)
    {
        var token = await session.GetAccessTokenAsync(false, cts.Token);
        var uri = new Uri(url);
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        var cookies = SteamWebCookies.Build(session.SteamId, token);
        RedactingLog.RegisterSecret(token);
        RedactingLog.RegisterSecret(cookies.GetCookies(uri)["sessionid"]?.Value);
        req.Headers.Add("Cookie", cookies.GetCookieHeader(uri));
        using var res = await http.SendAsync(req, cts.Token);
        res.EnsureSuccessStatusCode();
        var html = RedactingLog.Redact(await res.Content.ReadAsStringAsync(cts.Token)); // masks our sessionid, token and any JWT
        await File.WriteAllTextAsync(Path.Combine(OutDir, file), html, cts.Token);
        Print($"Salvo {OutDir}/{file}");
    }

    await SaveAsync($"{profile}/badges/?p=1&l=english", "badges-p1.html");
    await Task.Delay(TimeSpan.FromSeconds(1), cts.Token);
    if (games.Count > 0)
        await SaveAsync($"{profile}/gamecards/{games[0].AppId}/?l=english", $"gamecards-{games[0].AppId}.html");
    Print("Os HTMLs contem SteamID e nome do perfil (sessionid e JWTs como webapi_token ja sao mascarados com ***): anonimize antes de commitar (probe-out/ esta no .gitignore).");
}

async Task IdleAsync(SteamBadgeSource source, IReadOnlyList<uint> appIds, TimeSpan duration)
{
    var end = DateTimeOffset.Now + duration;
    Print($"Idle de {duration.TotalMinutes:0.#} min em {appIds.Count} jogo(s); termina as {end:HH:mm:ss}.");
    LogRows("Linha de base", await source.GetAllAsync(cts.Token));
    await session.SetGamesPlayedAsync(appIds);
    while (DateTimeOffset.Now < end)
    {
        var wait = TimeSpan.FromTicks(Math.Min(recheck.Ticks, (end - DateTimeOffset.Now).Ticks));
        await Task.Delay(wait, cts.Token);
        var games = await source.GetAllAsync(cts.Token);
        LogRows("Releitura", games);
    }
    Print("Tempo cumprido.");

    void LogRows(string label, IReadOnlyList<GameState> games)
    {
        Print($"{label} dos badges (status={session.Status}):");
        foreach (var id in appIds)
        {
            var g = games.FirstOrDefault(x => x.AppId == id);
            if (g is null) Print($"  appid {id} sem cartas restantes (ou fora da lista)");
            else Print($"  {g.AppId} {g.Name}: cartas={g.CardsRemaining} horas={g.HoursPlayed:0.0}");
        }
    }
}

static void Print(string message) => Console.WriteLine($"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}");
