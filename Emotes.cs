using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ChatPLAY;

/// <summary>
/// Emotes de terceiros (7TV, BTTV, FFZ) — APIs públicas, sem conta nem chave.
/// Um mapa "palavra -> emote" global e outro por canal (ID da Twitch).
/// </summary>
public static class Emotes
{
    public sealed record Info(string Url, string Fonte, bool Zw);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static volatile Dictionary<string, Info> globais = new();
    static readonly ConcurrentDictionary<string, Dictionary<string, Info>> porCanal = new();
    static readonly Regex Espacos = new(@"(\s+)", RegexOptions.Compiled);

    static readonly HashSet<string> ZwBttv = new() { "IceCold", "SoSnowy", "TopHat", "SantaHat", "ReinDeer", "CandyCane", "cvMask", "cvHazmat" };

    static async Task<JsonNode?> Baixar(string url)
    {
        try
        {
            using var r = await Http.GetAsync(url);
            if (!r.IsSuccessStatusCode) return null;
            return Json.Ler(await r.Content.ReadAsStringAsync());
        }
        catch { return null; }
    }

    static void De7tv(JsonNode? lista, Dictionary<string, Info> m)
    {
        if (lista is not JsonArray a) return;
        foreach (var e in a)
        {
            var nome = Json.Str(e?["name"]);
            var host = e?["data"]?["host"];
            var url = Json.Str(host?["url"]);
            if (nome == null || url == null) continue;
            var temWebp = host?["files"] is JsonArray arqs && arqs.Any(f => Json.Str(f?["name"]) == "2x.webp");
            var zw = (Json.Int(e?["flags"]) & 1) != 0 || (Json.Int(e?["data"]?["flags"]) & 256) != 0;
            m[nome] = new Info($"https:{url}/{(temWebp ? "2x.webp" : "2x.avif")}", "7TV", zw);
        }
    }

    static void DeBttv(IEnumerable<JsonNode?> lista, Dictionary<string, Info> m)
    {
        foreach (var e in lista)
        {
            var id = Json.Str(e?["id"]);
            var code = Json.Str(e?["code"]);
            if (id == null || code == null) continue;
            m[code] = new Info($"https://cdn.betterttv.net/emote/{id}/2x", "BTTV", ZwBttv.Contains(code));
        }
    }

    static void DeFfz(JsonNode? lista, Dictionary<string, Info> m)
    {
        if (lista is not JsonArray a) return;
        foreach (var e in a)
        {
            var code = Json.Str(e?["code"]);
            var url = Json.Str(e?["images"]?["2x"]) ?? Json.Str(e?["images"]?["1x"]);
            if (code != null && url != null) m[code] = new Info(url, "FFZ", false);
        }
    }

    static IEnumerable<JsonNode?> Lista(JsonNode? n) => n is JsonArray a ? a : Enumerable.Empty<JsonNode?>();

    public static async Task<int> CarregarGlobais()
    {
        var s = Baixar("https://7tv.io/v3/emote-sets/global");
        var b = Baixar("https://api.betterttv.net/3/cached/emotes/global");
        var f = Baixar("https://api.betterttv.net/3/cached/frankerfacez/emotes/global");
        await Task.WhenAll(s, b, f);
        // Ordem: os últimos ganham (7TV por cima de BTTV por cima de FFZ).
        var m = new Dictionary<string, Info>();
        DeFfz(f.Result, m);
        DeBttv(Lista(b.Result), m);
        De7tv(s.Result?["emotes"], m);
        globais = m;
        return m.Count;
    }

    public static async Task<int> CarregarCanal(string twitchId)
    {
        if (string.IsNullOrEmpty(twitchId)) return 0;
        var s = Baixar($"https://7tv.io/v3/users/twitch/{twitchId}");
        var b = Baixar($"https://api.betterttv.net/3/cached/users/twitch/{twitchId}");
        var f = Baixar($"https://api.betterttv.net/3/cached/frankerfacez/users/twitch/{twitchId}");
        await Task.WhenAll(s, b, f);
        var m = new Dictionary<string, Info>();
        DeFfz(f.Result, m);
        DeBttv(Lista(b.Result?["channelEmotes"]).Concat(Lista(b.Result?["sharedEmotes"])), m);
        De7tv(s.Result?["emote_set"]?["emotes"], m);
        porCanal[twitchId] = m;
        return m.Count;
    }

    static Info? Procurar(string palavra, string twitchId)
    {
        if (twitchId.Length > 0 && porCanal.TryGetValue(twitchId, out var c) && c.TryGetValue(palavra, out var e)) return e;
        return globais.TryGetValue(palavra, out var g) ? g : null;
    }

    /// <summary>Troca palavras do texto por emotes de terceiros.</summary>
    public static List<Parte> Aplicar(List<Parte> partes, string twitchId)
    {
        var saida = new List<Parte>(partes.Count);
        foreach (var p in partes)
        {
            if (p.T != "texto" || string.IsNullOrEmpty(p.V)) { saida.Add(p); continue; }
            foreach (var pedaco in Espacos.Split(p.V))
            {
                if (pedaco.Length == 0) continue;
                var e = char.IsWhiteSpace(pedaco[0]) ? null : Procurar(pedaco, twitchId);
                if (e != null) saida.Add(Parte.Emote(e.Url, pedaco, e.Fonte, e.Zw));
                else if (saida.Count > 0 && saida[^1].T == "texto") saida[^1].V += pedaco;
                else saida.Add(Parte.Texto(pedaco));
            }
        }
        return saida;
    }
}
