using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ChatPLAY;

/// <summary>Um pedaço da mensagem: texto ou emote.</summary>
public sealed class Parte
{
    public string T { get; set; } = "texto";
    public string? V { get; set; }
    public string? Url { get; set; }
    public string? Nome { get; set; }
    public string? Fonte { get; set; }
    public bool? Zw { get; set; }

    public static Parte Texto(string v) => new() { T = "texto", V = v };
    public static Parte Emote(string url, string nome, string fonte, bool zw) =>
        new() { T = "emote", Url = url, Nome = nome, Fonte = fonte, Zw = zw };
}

/// <summary>Mensagem já no formato único (igual para Twitch e YouTube).</summary>
public sealed class Mensagem
{
    public string Id { get; set; } = "";
    public string Plataforma { get; set; } = "";
    public string Autor { get; set; } = "";
    public string AutorId { get; set; } = "";
    public string Cor { get; set; } = "#cccccc";
    public List<Parte> Partes { get; set; } = new();
    public bool Acao { get; set; }
    public long Ts { get; set; }
}

public sealed class EstadoFonte
{
    public string Plataforma { get; set; } = "";
    public string Estado { get; set; } = "desligado";
    public string Detalhe { get; set; } = "";
    public string Canal { get; set; } = "";

    public EstadoFonte() { }
    public EstadoFonte(string plataforma, string estado = "desligado", string detalhe = "", string canal = "")
    {
        Plataforma = plataforma; Estado = estado; Detalhe = detalhe; Canal = canal;
    }
}

/// <summary>Pedido para apagar mensagens (mod apagou, ban, chat limpo).</summary>
public sealed class Apagar
{
    public List<string>? Ids { get; set; }
    public string? Autor { get; set; }
    public string? Plataforma { get; set; }
}

public static class Json
{
    public static readonly JsonSerializerOptions Opcoes = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
    };

    public static string Texto(object o) => JsonSerializer.Serialize(o, Opcoes);

    // Leitura tolerante de JSON de terceiros.
    public static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public static int Int(JsonNode? n)
    {
        if (n is not JsonValue v) return 0;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return (int)l;
        if (v.TryGetValue<string>(out var s) && int.TryParse(s, out i)) return i;
        return 0;
    }
    public static bool Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static JsonNode? Ler(string texto)
    {
        try { return JsonNode.Parse(texto); } catch { return null; }
    }
}

public static class Cores
{
    // Paleta que a Twitch usa para quem nunca escolheu cor.
    static readonly string[] Padrao = { "#FF0000", "#0000FF", "#008000", "#B22222", "#FF7F50", "#9ACD32", "#FF4500",
        "#2E8B57", "#DAA520", "#D2691E", "#5F9EA0", "#1E90FF", "#FF69B4", "#8A2BE2", "#00FF7F" };

    public static string De(string chave)
    {
        uint h = 0;
        foreach (var c in chave) h = unchecked(h * 31 + c);
        return Padrao[h % Padrao.Length];
    }
}
