using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ChatPLAY;

/// <summary>
/// Chat do YouTube em modo leitura — sem chave de API e sem conta.
/// Usa o mesmo caminho que a página de chat do YouTube usa por dentro (pode
/// mudar de vez em quando; por isso fica tudo isolado neste arquivo).
///
/// Fluxo: canal -> página /live -> ID da live -> página do chat -> busca as
/// mensagens novas no ritmo que o próprio YouTube pede.
/// </summary>
public sealed class YouTube
{
    const string Navegador = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    static readonly TimeSpan EsperaSemLive = TimeSpan.FromMinutes(1);
    static readonly HttpClient Http = CriarHttp();

    public event Action<Mensagem>? NovaMensagem;
    public event Action<Apagar>? Apagou;
    public event Action<EstadoFonte>? EstadoMudou;

    readonly object trava = new();
    CancellationTokenSource? cts;
    string entrada = "";
    string estadoAtual = "desligado";

    sealed record Alvo(string? Video, string? Pagina);
    sealed record Sessao(string VideoId, string Continuacao, string Chave, string Versao, JsonArray? AcoesIniciais);
    sealed class CanalNaoEncontrado : Exception { }

    static HttpClient CriarHttp()
    {
        var h = new SocketsHttpHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        };
        var c = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Navegador);
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "pt-BR,pt;q=0.9,en;q=0.8");
        c.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", "CONSENT=YES+1; SOCS=CAI");
        return c;
    }

    public void DefinirCanal(string? texto)
    {
        texto = (texto ?? "").Trim();
        lock (trava)
        {
            if (texto == entrada && cts != null) return;
            cts?.Cancel();
            cts = null;
            entrada = texto;
            var alvo = Interpretar(texto);
            if (alvo == null)
            {
                estadoAtual = "desligado";
                EstadoMudou?.Invoke(new EstadoFonte("youtube"));
                return;
            }
            cts = new CancellationTokenSource();
            var token = cts.Token;
            var rotulo = Rotulo(texto, alvo);
            _ = Task.Run(() => Rodar(alvo, rotulo, token));
        }
    }

    // Entende o que a pessoa digitou: @canal, link do canal, ID UC..., ou link de uma live.
    static Alvo? Interpretar(string s)
    {
        if (s.Length == 0) return null;
        var video = Regex.Match(s, @"(?:[?&]v=|youtu\.be/|/live/|/shorts/)([\w-]{11})");
        if (video.Success) return new Alvo(video.Groups[1].Value, null);
        var canalId = Regex.Match(s, @"(UC[\w-]{22})");
        if (canalId.Success) return new Alvo(null, $"https://www.youtube.com/channel/{canalId.Groups[1].Value}/live");
        var arroba = Regex.Match(s, @"@([\w.\-]+)");
        if (arroba.Success) return new Alvo(null, $"https://www.youtube.com/@{Uri.EscapeDataString(arroba.Groups[1].Value)}/live");
        var antigo = Regex.Match(s, @"youtube\.com/(c|user)/([^/?#]+)");
        if (antigo.Success) return new Alvo(null, $"https://www.youtube.com/{antigo.Groups[1].Value}/{antigo.Groups[2].Value}/live");
        var nome = Regex.Replace(Regex.Replace(s, @"^.*youtube\.com/", ""), @"[/?#].*$", "");
        return nome.Length == 0 ? null : new Alvo(null, $"https://www.youtube.com/@{Uri.EscapeDataString(nome)}/live");
    }

    static string Rotulo(string s, Alvo alvo)
    {
        var arroba = Regex.Match(s, @"@[\w.\-]+");
        if (arroba.Success) return arroba.Value;
        if (alvo.Video != null) return "live " + alvo.Video;
        var r = Regex.Replace(s, @"^https?://(www\.)?youtube\.com/", "");
        return r.Length > 30 ? r[..30] : r;
    }

    void Estado(string estado, string detalhe, string rotulo, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        estadoAtual = estado;
        EstadoMudou?.Invoke(new EstadoFonte("youtube", estado, detalhe, rotulo));
    }

    async Task Rodar(Alvo alvo, string rotulo, CancellationToken ct)
    {
        var falhas = 0;
        var vistos = new HashSet<string>();
        var ordem = new Queue<string>();

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (estadoAtual != "esperando") Estado("conectando", "", rotulo, ct);

                var videoId = alvo.Video ?? await ProcurarLive(alvo.Pagina!, ct);
                var sessao = videoId == null ? null : await AbrirChat(videoId, ct);
                if (sessao == null)
                {
                    falhas = 0;
                    Estado("esperando", alvo.Video != null ? "essa live não tem chat aberto" : "sem live agora", rotulo, ct);
                    await Task.Delay(EsperaSemLive, ct);
                    continue;
                }

                falhas = 0;
                Estado("conectado", "", rotulo, ct);
                if (sessao.AcoesIniciais != null) Tratar(sessao.AcoesIniciais, vistos, ordem, ct);

                // Busca as mensagens novas até a live acabar.
                var continuacao = sessao.Continuacao;
                while (true)
                {
                    var (acoes, proxima, espera) = await Buscar(sessao, continuacao, ct);
                    if (acoes != null) Tratar(acoes, vistos, ordem, ct);
                    if (string.IsNullOrEmpty(proxima)) break;
                    continuacao = proxima;
                    if (estadoAtual != "conectado") Estado("conectado", "", rotulo, ct);
                    await Task.Delay(Math.Clamp(espera <= 0 ? 3000 : espera, 1500, 10000), ct);
                }

                Estado("esperando", "a live acabou", rotulo, ct);
                await Task.Delay(EsperaSemLive, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (CanalNaoEncontrado)
            {
                Estado("erro", "canal não encontrado", rotulo, ct);
                return;
            }
            catch (Exception e)
            {
                var espera = Math.Min(60000, 2000 * (1 << Math.Min(falhas++, 5)));
                var motivo = e is TaskCanceledException ? "sem resposta" : e.Message;
                Estado("reconectando", $"{motivo} — de novo em {espera / 1000} s", rotulo, ct);
                try { await Task.Delay(espera, ct); } catch { return; }
            }
        }
    }

    // 1) Descobre qual live está no ar no canal (null = nenhuma).
    static async Task<string?> ProcurarLive(string pagina, CancellationToken ct)
    {
        using var r = await Http.GetAsync(pagina, ct);
        if (r.StatusCode == HttpStatusCode.NotFound) throw new CanalNaoEncontrado();
        var html = await r.Content.ReadAsStringAsync(ct);
        var canonico = Regex.Match(html, @"<link rel=""canonical"" href=""https://www\.youtube\.com/watch\?v=([\w-]{11})""");
        var aoVivo = Regex.IsMatch(html, @"""isLiveNow"":true|""isLive"":true|""isUpcoming"":true");
        return canonico.Success && aoVivo ? canonico.Groups[1].Value : null;
    }

    // 2) Abre a página do chat para pegar o ponto de partida (null = sem chat).
    static async Task<Sessao?> AbrirChat(string videoId, CancellationToken ct)
    {
        using var r = await Http.GetAsync($"https://www.youtube.com/live_chat?is_popout=1&v={videoId}", ct);
        var html = await r.Content.ReadAsStringAsync(ct);
        var chave = Regex.Match(html, @"""INNERTUBE_API_KEY"":""([^""]+)""").Groups[1].Value;
        var versao = Regex.Match(html, @"""INNERTUBE_CONTEXT_CLIENT_VERSION"":""([^""]+)""").Groups[1].Value;
        if (versao.Length == 0) versao = "2.20241201.00.00";

        var chat = ExtrairJson(html, "ytInitialData")?["contents"]?["liveChatRenderer"];
        if (chat == null) return null;

        // Prefere "Chat ao vivo" (todas as mensagens) em vez de "Chat principal" (filtrado).
        string? todas = null;
        if (chat["header"]?["liveChatHeaderRenderer"]?["viewSelector"]?["sortFilterSubMenuRenderer"]?["subMenuItems"] is JsonArray menu && menu.Count > 1)
            todas = Json.Str(menu[1]?["continuation"]?["reloadContinuationData"]?["continuation"]);

        var continuacao = todas ?? PegarContinuacao(chat["continuations"]).continuacao;
        if (string.IsNullOrEmpty(continuacao)) return null;
        // Com "todas", as mensagens iniciais já vêm na primeira busca.
        return new Sessao(videoId, continuacao, chave, versao, todas == null ? chat["actions"] as JsonArray : null);
    }

    // 3) Busca as mensagens novas. proxima vazia = a live acabou.
    static async Task<(JsonArray? acoes, string proxima, int espera)> Buscar(Sessao s, string continuacao, CancellationToken ct)
    {
        var url = "https://www.youtube.com/youtubei/v1/live_chat/get_live_chat?prettyPrint=false" + (s.Chave.Length > 0 ? "&key=" + s.Chave : "");
        var corpo = Json.Texto(new
        {
            context = new { client = new { clientName = "WEB", clientVersion = s.Versao, hl = "pt", gl = "BR" } },
            continuation = continuacao,
        });
        using var r = await Http.PostAsync(url, new StringContent(corpo, Encoding.UTF8, "application/json"), ct);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"YouTube respondeu {(int)r.StatusCode}");
        var dados = Json.Ler(await r.Content.ReadAsStringAsync(ct));
        var cont = dados?["continuationContents"]?["liveChatContinuation"];
        if (cont == null) return (null, "", 0);
        var (proxima, espera) = PegarContinuacao(cont["continuations"]);
        return (cont["actions"] as JsonArray, proxima, espera);
    }

    static (string continuacao, int espera) PegarContinuacao(JsonNode? lista)
    {
        var c = (lista as JsonArray)?.FirstOrDefault();
        var d = c?["invalidationContinuationData"] ?? c?["timedContinuationData"] ?? c?["reloadContinuationData"];
        return (Json.Str(d?["continuation"]) ?? "", Json.Int(d?["timeoutMs"]));
    }

    void Tratar(JsonArray acoes, HashSet<string> vistos, Queue<string> ordem, CancellationToken ct)
    {
        foreach (var a in acoes)
        {
            if (ct.IsCancellationRequested) return;
            var texto = a?["addChatItemAction"]?["item"]?["liveChatTextMessageRenderer"];
            if (texto != null)
            {
                var m = Montar(texto, vistos, ordem);
                if (m != null) NovaMensagem?.Invoke(m);
                continue;
            }
            var apagado = a?["removeChatItemAction"] ?? a?["markChatItemAsDeletedAction"];
            var idApagado = Json.Str(apagado?["targetItemId"]);
            if (idApagado != null) { Apagou?.Invoke(new Apagar { Ids = new() { "yt:" + idApagado } }); continue; }
            var banido = a?["removeChatItemByAuthorAction"] ?? a?["markChatItemsByAuthorAsDeletedAction"];
            var canalBanido = Json.Str(banido?["externalChannelId"]);
            if (canalBanido != null) Apagou?.Invoke(new Apagar { Autor = "yt:" + canalBanido });
            // Super Chat, membros, stickers e avisos do sistema ficam de fora de propósito.
        }
    }

    static Mensagem? Montar(JsonNode r, HashSet<string> vistos, Queue<string> ordem)
    {
        var id = Json.Str(r["id"]);
        if (id == null || !vistos.Add(id)) return null;
        ordem.Enqueue(id);
        while (ordem.Count > 2000) vistos.Remove(ordem.Dequeue());

        var partes = Partes(r["message"]?["runs"]);
        if (partes.Count == 0) return null;
        var nome = Json.Str(r["authorName"]?["simpleText"]) ?? "Anônimo";
        var autorId = Json.Str(r["authorExternalChannelId"]) ?? nome;
        long.TryParse(Json.Str(r["timestampUsec"]), out var usec);
        return new Mensagem
        {
            Id = "yt:" + id,
            Plataforma = "youtube",
            Autor = nome.TrimStart('@'),
            AutorId = "yt:" + autorId,
            Cor = Cores.De(autorId),
            Partes = partes,
            Ts = usec > 0 ? usec / 1000 : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
    }

    // Emoji comum vira texto (mais leve); emoji personalizado do canal vira imagem.
    static List<Parte> Partes(JsonNode? runs)
    {
        var partes = new List<Parte>();
        void Texto(string v)
        {
            if (v.Length == 0) return;
            if (partes.Count > 0 && partes[^1].T == "texto") partes[^1].V += v;
            else partes.Add(Parte.Texto(v));
        }
        if (runs is not JsonArray lista) return partes;
        foreach (var run in lista)
        {
            var t = Json.Str(run?["text"]);
            if (t != null) { Texto(t); continue; }
            var e = run?["emoji"];
            if (e == null) continue;
            var atalho = (e["shortcuts"] as JsonArray)?.FirstOrDefault();
            var nome = Json.Str(atalho) ?? Json.Str(e["emojiId"]) ?? "";
            if (Json.Bool(e["isCustomEmoji"]) && e["image"]?["thumbnails"] is JsonArray fotos && fotos.Count > 0)
            {
                var foto = fotos.FirstOrDefault(f => Json.Int(f?["width"]) >= 48) ?? fotos[^1];
                var url = Json.Str(foto?["url"]);
                if (url != null)
                {
                    if (url.StartsWith("//")) url = "https:" + url;
                    partes.Add(Parte.Emote(url, nome, "YouTube", false));
                    continue;
                }
            }
            Texto(Json.Str(e["emojiId"]) ?? nome);
        }
        return partes;
    }

    // Pega um objeto JSON que vem dentro do HTML (ex.: ytInitialData = {...};)
    static JsonNode? ExtrairJson(string html, string marcador)
    {
        var i = html.IndexOf(marcador, StringComparison.Ordinal);
        if (i < 0) return null;
        i = html.IndexOf('{', i + marcador.Length);
        if (i < 0) return null;
        var nivel = 0;
        var emTexto = false;
        for (var j = i; j < html.Length; j++)
        {
            var c = html[j];
            if (emTexto)
            {
                if (c == '\\') j++;
                else if (c == '"') emTexto = false;
            }
            else if (c == '"') emTexto = true;
            else if (c == '{') nivel++;
            else if (c == '}' && --nivel == 0) return Json.Ler(html[i..(j + 1)]);
        }
        return null;
    }
}
