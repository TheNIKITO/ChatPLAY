using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;

namespace ChatPLAY;

/// <summary>
/// Chat da Twitch em modo leitura (anônimo, sem login nem conta de desenvolvedor),
/// pelo IRC da Twitch com as "tags" ligadas.
/// </summary>
public sealed class Twitch
{
    static readonly Uri Endereco = new("wss://irc-ws.chat.twitch.tv:443");

    public event Action<Mensagem>? NovaMensagem;
    public event Action<Apagar>? Apagou;
    public event Action<EstadoFonte>? EstadoMudou;

    readonly object trava = new();
    CancellationTokenSource? cts;
    string canal = "";

    public void DefinirCanal(string? entrada)
    {
        var c = (entrada ?? "").Trim().ToLowerInvariant();
        c = Regex.Replace(c, @"^.*twitch\.tv/", "");
        c = Regex.Replace(c, @"[/?#].*$", "");
        c = Regex.Replace(c, "[^a-z0-9_]", "");
        lock (trava)
        {
            if (c == canal && cts != null) return;
            cts?.Cancel();
            cts = null;
            canal = c;
            if (c.Length == 0)
            {
                EstadoMudou?.Invoke(new EstadoFonte("twitch"));
                return;
            }
            cts = new CancellationTokenSource();
            var token = cts.Token;
            _ = Task.Run(() => Rodar(c, token));
        }
    }

    void Estado(string estado, string detalhe, string c, CancellationToken ct)
    {
        if (!ct.IsCancellationRequested) EstadoMudou?.Invoke(new EstadoFonte("twitch", estado, detalhe, c));
    }

    async Task Rodar(string c, CancellationToken ct)
    {
        var tentativas = 0;
        var roomId = "";
        var buf = new byte[32 * 1024];
        var acumulado = new MemoryStream();

        while (!ct.IsCancellationRequested)
        {
            Estado("conectando", "", c, ct);
            var recebeuSala = false;
            var ativo = true;
            try
            {
                using var ws = new ClientWebSocket();
                using (var limite = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    limite.CancelAfter(15000);
                    await ws.ConnectAsync(Endereco, limite.Token);
                }

                Task Enviar(string linha) => ws.SendAsync(Encoding.UTF8.GetBytes(linha), WebSocketMessageType.Text, true, ct);
                await Enviar("CAP REQ :twitch.tv/tags twitch.tv/commands");
                await Enviar("PASS SCHMOOPIIE");
                await Enviar($"NICK justinfan{Random.Shared.Next(10000, 90000)}");
                await Enviar($"JOIN #{c}");

                // Canal que não existe não responde nada: avisa depois de 15 s.
                _ = Task.Delay(15000, ct).ContinueWith(_ =>
                {
                    if (ativo && !recebeuSala) Estado("erro", "canal não encontrado", c, ct);
                }, TaskScheduler.Default);

                using var vida = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var reconectar = false;
                while (!reconectar)
                {
                    // 6 minutos sem nada (nem PING) = conexão caída.
                    vida.CancelAfter(TimeSpan.FromMinutes(6));
                    var r = await ws.ReceiveAsync(buf, vida.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    acumulado.Write(buf, 0, r.Count);
                    if (!r.EndOfMessage) continue;
                    var texto = Encoding.UTF8.GetString(acumulado.GetBuffer(), 0, (int)acumulado.Length);
                    acumulado.SetLength(0);

                    foreach (var linha in texto.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
                    {
                        var m = Irc.Ler(linha);
                        switch (m.Comando)
                        {
                            case "PING":
                                await Enviar("PONG :" + (m.Params.Count > 0 ? m.Params[^1] : "tmi.twitch.tv"));
                                break;
                            case "RECONNECT":
                                reconectar = true;
                                break;
                            case "ROOMSTATE":
                                if (!recebeuSala)
                                {
                                    recebeuSala = true;
                                    tentativas = 0;
                                    Estado("conectado", "", c, ct);
                                }
                                var id = m.Tag("room-id");
                                if (id.Length > 0 && id != roomId)
                                {
                                    roomId = id;
                                    _ = Emotes.CarregarCanal(id);
                                }
                                break;
                            case "PRIVMSG":
                                if (!ct.IsCancellationRequested) NovaMensagem?.Invoke(Montar(m, roomId));
                                break;
                            case "CLEARMSG":
                                var alvo = m.Tag("target-msg-id");
                                if (alvo.Length > 0) Apagou?.Invoke(new Apagar { Ids = new() { "tw:" + alvo } });
                                break;
                            case "CLEARCHAT":
                                var usuario = m.Tag("target-user-id");
                                Apagou?.Invoke(usuario.Length > 0 ? new Apagar { Autor = "tw:" + usuario } : new Apagar { Plataforma = "twitch" });
                                break;
                        }
                    }
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested) { /* cai para a reconexão */ }
            catch { return; }
            finally { ativo = false; acumulado.SetLength(0); }

            if (ct.IsCancellationRequested) return;
            var espera = Math.Min(30000, 1000 * (1 << Math.Min(tentativas++, 5)));
            Estado("reconectando", $"de novo em {espera / 1000} s", c, ct);
            try { await Task.Delay(espera, ct); } catch { return; }
        }
    }

    static Mensagem Montar(Irc m, string roomId)
    {
        var texto = m.Params.Count > 1 ? m.Params[1] : "";
        var acao = false;
        if (texto.StartsWith("\u0001ACTION ") && texto.EndsWith('\u0001'))
        {
            texto = texto[8..^1];
            acao = true;
        }
        var login = m.Prefixo.Split('!')[0];
        var nome = m.Tag("display-name");
        if (nome.Length == 0) nome = login;
        var cor = m.Tag("color");
        var partes = Emotes.Aplicar(PartesComEmotes(texto, m.Tag("emotes")), roomId);
        long.TryParse(m.Tag("tmi-sent-ts"), out var ts);
        var id = m.Tag("id");
        var usuario = m.Tag("user-id");
        return new Mensagem
        {
            Id = "tw:" + (id.Length > 0 ? id : Guid.NewGuid().ToString()),
            Plataforma = "twitch",
            Autor = nome,
            AutorId = "tw:" + (usuario.Length > 0 ? usuario : login),
            Cor = cor.Length > 0 ? cor : Cores.De(login),
            Partes = partes,
            Acao = acao,
            Ts = ts > 0 ? ts : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
    }

    /// <summary>
    /// Monta as partes com os emotes oficiais. A Twitch conta posições em
    /// "caracteres de verdade" (code points), não em UTF-16: sem esse cuidado,
    /// um emoji antes do emote faria a imagem cair no lugar errado.
    /// </summary>
    public static List<Parte> PartesComEmotes(string texto, string tagEmotes)
    {
        var inicio = new List<int>(texto.Length + 1);
        for (var i = 0; i < texto.Length; i += char.IsSurrogatePair(texto, i) ? 2 : 1) inicio.Add(i);
        var total = inicio.Count;
        inicio.Add(texto.Length);
        string Pedaco(int a, int b) => texto[inicio[a]..inicio[b]]; // [a, b)

        var trechos = new List<(int a, int b, string id)>();
        if (tagEmotes.Length > 0)
        {
            foreach (var grupo in tagEmotes.Split('/'))
            {
                var dp = grupo.IndexOf(':');
                if (dp < 0) continue;
                var id = grupo[..dp];
                foreach (var pos in grupo[(dp + 1)..].Split(','))
                {
                    var tr = pos.Split('-');
                    if (tr.Length == 2 && int.TryParse(tr[0], out var a) && int.TryParse(tr[1], out var b)) trechos.Add((a, b, id));
                }
            }
            trechos.Sort((x, y) => x.a.CompareTo(y.a));
        }

        var partes = new List<Parte>();
        var atual = 0;
        foreach (var (a, b, id) in trechos)
        {
            if (a < atual || b >= total || b < a) continue;
            if (a > atual) partes.Add(Parte.Texto(Pedaco(atual, a)));
            partes.Add(Parte.Emote($"https://static-cdn.jtvnw.net/emoticons/v2/{id}/default/dark/2.0", Pedaco(a, b + 1), "Twitch", false));
            atual = b + 1;
        }
        if (atual < total) partes.Add(Parte.Texto(Pedaco(atual, total)));
        return partes;
    }
}

/// <summary>Uma linha do IRC: @tags :prefixo COMANDO params :texto</summary>
public sealed class Irc
{
    public Dictionary<string, string> Tags { get; } = new();
    public string Prefixo { get; private set; } = "";
    public string Comando { get; private set; } = "";
    public List<string> Params { get; } = new();

    public string Tag(string nome) => Tags.TryGetValue(nome, out var v) ? v : "";

    static string Desescapar(string v)
    {
        if (v.IndexOf('\\') < 0) return v;
        var sb = new StringBuilder(v.Length);
        for (var i = 0; i < v.Length; i++)
        {
            if (v[i] != '\\' || i + 1 >= v.Length) { sb.Append(v[i]); continue; }
            var c = v[++i];
            sb.Append(c switch { 's' => ' ', ':' => ';', '\\' => '\\', 'r' => '\r', 'n' => '\n', _ => c });
        }
        return sb.ToString();
    }

    public static Irc Ler(string linha)
    {
        var m = new Irc();
        var i = 0;
        if (linha.StartsWith('@'))
        {
            var fim = linha.IndexOf(' ');
            if (fim < 0) return m;
            foreach (var par in linha[1..fim].Split(';'))
            {
                var eq = par.IndexOf('=');
                if (eq < 0) m.Tags[par] = "";
                else m.Tags[par[..eq]] = Desescapar(par[(eq + 1)..]);
            }
            i = fim + 1;
        }
        if (i < linha.Length && linha[i] == ':')
        {
            var fim = linha.IndexOf(' ', i);
            if (fim < 0) return m;
            m.Prefixo = linha[(i + 1)..fim];
            i = fim + 1;
        }
        var resto = linha[i..];
        var dp = resto.IndexOf(" :", StringComparison.Ordinal);
        var cabeca = dp < 0 ? resto : resto[..dp];
        var partes = cabeca.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (partes.Length > 0)
        {
            m.Comando = partes[0];
            m.Params.AddRange(partes.Skip(1));
        }
        if (dp >= 0) m.Params.Add(resto[(dp + 2)..]);
        return m;
    }
}
