using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace ChatPLAY;

/// <summary>
/// O coração do ChatPLAY: junta os chats e entrega tudo para a doca do OBS
/// por http://127.0.0.1:PORTA/doca (um servidor HTTP mínimo, só no próprio PC).
/// </summary>
public sealed class Central
{
    const int HistoricoMax = 150;

    sealed class Cliente
    {
        public required TcpClient Tcp;
        public required NetworkStream Rede;
        public required bool Obs;
        public readonly Channel<string> Fila = Channel.CreateBounded<string>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
    }

    readonly object trava = new();
    readonly List<Mensagem> historico = new();
    readonly Dictionary<string, EstadoFonte> estados = new()
    {
        ["twitch"] = new EstadoFonte("twitch"),
        ["youtube"] = new EstadoFonte("youtube"),
    };
    readonly List<Cliente> clientes = new();
    readonly Twitch twitch = new();
    readonly YouTube youtube = new();
    readonly byte[] doca;
    TcpListener? ouvinte;
    System.Threading.Timer? batida;

    public Config Cfg { get; }
    public string? ErroServidor { get; private set; }
    public bool Rodando { get; private set; }
    public string Endereco => $"http://127.0.0.1:{Cfg.Porta}/doca";

    /// <summary>Algo mudou (estado de um chat, OBS conectou/desconectou...): a janela redesenha.</summary>
    public event Action? Mudou;
    /// <summary>Os canais foram trocados pela doca do OBS.</summary>
    public event Action? ConfigMudou;

    public Central(Config cfg)
    {
        Cfg = cfg;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("doca.html")!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        doca = ms.ToArray();

        twitch.NovaMensagem += NovaMensagem;
        twitch.Apagou += ApagarMensagens;
        twitch.EstadoMudou += NovoEstado;
        youtube.NovaMensagem += NovaMensagem;
        youtube.Apagou += ApagarMensagens;
        youtube.EstadoMudou += NovoEstado;
    }

    // ---------- Fontes ----------

    void NovaMensagem(Mensagem m)
    {
        lock (trava)
        {
            historico.Add(m);
            if (historico.Count > HistoricoMax) historico.RemoveAt(0);
        }
        Enviar("msg", m);
    }

    void ApagarMensagens(Apagar a)
    {
        lock (trava)
        {
            historico.RemoveAll(m => (a.Ids != null && a.Ids.Contains(m.Id))
                || (a.Autor != null && m.AutorId == a.Autor)
                || (a.Plataforma != null && m.Plataforma == a.Plataforma));
        }
        Enviar("apagar", a);
    }

    void NovoEstado(EstadoFonte e)
    {
        lock (trava) estados[e.Plataforma] = e;
        Enviar("estado", e);
        Mudou?.Invoke();
    }

    public EstadoFonte Estado(string plataforma)
    {
        lock (trava) return estados[plataforma];
    }

    public (int total, int obs) Conexoes()
    {
        lock (trava) return (clientes.Count, clientes.Count(c => c.Obs));
    }

    public void SalvarCanais(string twitchCanal, string youtubeCanal)
    {
        Cfg.Twitch.Canal = twitchCanal.Trim()[..Math.Min(twitchCanal.Trim().Length, 100)];
        Cfg.Youtube.Canal = youtubeCanal.Trim()[..Math.Min(youtubeCanal.Trim().Length, 300)];
        Cfg.Salvar();
        AplicarConfig();
        Enviar("config", Cfg);
    }

    void AplicarConfig()
    {
        twitch.DefinirCanal(Cfg.Twitch.Canal);
        youtube.DefinirCanal(Cfg.Youtube.Canal);
    }

    // ---------- Servidor ----------

    public void Iniciar()
    {
        try
        {
            ouvinte = new TcpListener(IPAddress.Loopback, Cfg.Porta);
            ouvinte.Start();
        }
        catch (SocketException)
        {
            ErroServidor = $"A porta {Cfg.Porta} já está sendo usada por outro programa.";
            Mudou?.Invoke();
            return;
        }
        Rodando = true;
        _ = Task.Run(Aceitar);
        // Mantém as conexões da doca vivas.
        batida = new System.Threading.Timer(_ => EnviarBruto(": oi\n\n"), null, 25000, 25000);
        AplicarConfig();
        _ = Emotes.CarregarGlobais();
        Mudou?.Invoke();
    }

    async Task Aceitar()
    {
        while (true)
        {
            TcpClient tcp;
            try { tcp = await ouvinte!.AcceptTcpClientAsync(); }
            catch { return; }
            _ = Task.Run(() => Atender(tcp));
        }
    }

    sealed record Pedido(string Metodo, string Caminho, Dictionary<string, string> Cabecalhos, byte[] Corpo)
    {
        public string Cab(string nome) => Cabecalhos.TryGetValue(nome, out var v) ? v : "";
    }

    async Task Atender(TcpClient tcp)
    {
        var manter = false;
        try
        {
            tcp.NoDelay = true;
            var rede = tcp.GetStream();
            var p = await LerPedido(rede);
            if (p == null) return;

            // Só aceita pedidos feitos para este PC (protege contra sites mal-intencionados).
            var host = p.Cab("host");
            if (host != $"127.0.0.1:{Cfg.Porta}" && host != $"localhost:{Cfg.Porta}")
            {
                await Responder(rede, 403, "text/plain; charset=utf-8", "Proibido"u8.ToArray());
                return;
            }

            var caminho = p.Caminho.Split('?')[0];
            switch (p.Metodo, caminho)
            {
                case ("GET", "/"):
                case ("GET", "/doca"):
                    await Responder(rede, 200, "text/html; charset=utf-8", doca);
                    break;

                case ("GET", "/eventos"):
                    manter = true;
                    await Eventos(tcp, rede, p);
                    break;

                case ("GET", "/api/config"):
                    await Responder(rede, 200, "application/json", Encoding.UTF8.GetBytes(Json.Texto(Cfg)));
                    break;

                case ("POST", "/api/config"):
                    var origem = p.Cab("origin");
                    if (!p.Cab("content-type").Contains("application/json")
                        || (origem.Length > 0 && origem != $"http://127.0.0.1:{Cfg.Porta}" && origem != $"http://localhost:{Cfg.Porta}"))
                    {
                        await Responder(rede, 403, "text/plain; charset=utf-8", "Proibido"u8.ToArray());
                        break;
                    }
                    try
                    {
                        using var doc = JsonDocument.Parse(p.Corpo);
                        string Ler(string plat) =>
                            doc.RootElement.TryGetProperty(plat, out var o) && o.TryGetProperty("canal", out var c) && c.ValueKind == JsonValueKind.String
                                ? c.GetString()! : (plat == "twitch" ? Cfg.Twitch.Canal : Cfg.Youtube.Canal);
                        SalvarCanais(Ler("twitch"), Ler("youtube"));
                        ConfigMudou?.Invoke();
                    }
                    catch (JsonException) { }
                    await Responder(rede, 200, "application/json", Encoding.UTF8.GetBytes(Json.Texto(Cfg)));
                    break;

                default:
                    await Responder(rede, 404, "text/plain; charset=utf-8", "Não encontrado"u8.ToArray());
                    break;
            }
        }
        catch { /* conexão caiu */ }
        finally
        {
            if (!manter) tcp.Dispose();
        }
    }

    static async Task<Pedido?> LerPedido(NetworkStream rede)
    {
        using var limite = new CancellationTokenSource(10000);
        var buf = new byte[16 * 1024];
        var usado = 0;
        var fim = -1;
        while (fim < 0)
        {
            if (usado == buf.Length) return null;
            var n = await rede.ReadAsync(buf.AsMemory(usado), limite.Token);
            if (n == 0) return null;
            usado += n;
            fim = buf.AsSpan(0, usado).IndexOf("\r\n\r\n"u8);
        }
        var linhas = Encoding.UTF8.GetString(buf, 0, fim).Split("\r\n");
        var primeira = linhas[0].Split(' ');
        if (primeira.Length < 2) return null;
        var cab = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in linhas.Skip(1))
        {
            var dp = l.IndexOf(':');
            if (dp > 0) cab[l[..dp].Trim()] = l[(dp + 1)..].Trim();
        }
        var corpo = Array.Empty<byte>();
        if (cab.TryGetValue("content-length", out var cl) && int.TryParse(cl, out var tam) && tam > 0)
        {
            if (tam > 10000) return null;
            corpo = new byte[tam];
            var jaLido = Math.Min(usado - (fim + 4), tam);
            Array.Copy(buf, fim + 4, corpo, 0, jaLido);
            while (jaLido < tam)
            {
                var n = await rede.ReadAsync(corpo.AsMemory(jaLido), limite.Token);
                if (n == 0) return null;
                jaLido += n;
            }
        }
        return new Pedido(primeira[0].ToUpperInvariant(), primeira[1], cab, corpo);
    }

    static async Task Responder(NetworkStream rede, int codigo, string tipo, byte[] corpo)
    {
        var texto = codigo switch { 200 => "OK", 403 => "Forbidden", 404 => "Not Found", _ => "Error" };
        var cab = $"HTTP/1.1 {codigo} {texto}\r\nContent-Type: {tipo}\r\nContent-Length: {corpo.Length}\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n";
        await rede.WriteAsync(Encoding.ASCII.GetBytes(cab));
        await rede.WriteAsync(corpo);
        await rede.FlushAsync();
    }

    async Task Eventos(TcpClient tcp, NetworkStream rede, Pedido p)
    {
        // O navegador do OBS se identifica com "OBS/versão".
        var cliente = new Cliente { Tcp = tcp, Rede = rede, Obs = p.Cab("user-agent").Contains("OBS/", StringComparison.OrdinalIgnoreCase) };
        string inicio;
        lock (trava)
        {
            inicio = $"event: inicio\ndata: {Json.Texto(new { historico, estados, config = Cfg })}\n\n";
            clientes.Add(cliente);
        }
        Mudou?.Invoke();

        try
        {
            await rede.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\n\r\n"));
            await rede.WriteAsync(Encoding.UTF8.GetBytes(inicio));
            await rede.FlushAsync();

            // Percebe na hora quando a doca fecha (a leitura termina).
            var fechou = Task.Run(async () =>
            {
                var b = new byte[64];
                try { while (await rede.ReadAsync(b) > 0) { } } catch { }
            });
            var escrita = Task.Run(async () =>
            {
                try
                {
                    await foreach (var pacote in cliente.Fila.Reader.ReadAllAsync())
                    {
                        await rede.WriteAsync(Encoding.UTF8.GetBytes(pacote));
                        await rede.FlushAsync();
                    }
                }
                catch { }
            });
            await Task.WhenAny(fechou, escrita);
        }
        catch { }
        finally
        {
            lock (trava) clientes.Remove(cliente);
            cliente.Fila.Writer.TryComplete();
            tcp.Dispose();
            Mudou?.Invoke();
        }
    }

    void Enviar(string tipo, object dados) => EnviarBruto($"event: {tipo}\ndata: {Json.Texto(dados)}\n\n");

    void EnviarBruto(string pacote)
    {
        lock (trava)
        {
            foreach (var c in clientes) c.Fila.Writer.TryWrite(pacote);
        }
    }

    public void Parar()
    {
        twitch.DefinirCanal("");
        youtube.DefinirCanal("");
        batida?.Dispose();
        try { ouvinte?.Stop(); } catch { }
    }
}
