using System.Text.Json;

namespace ChatPLAY;

public sealed class CanalCfg
{
    public string Canal { get; set; } = "";
}

/// <summary>Configuração guardada em %APPDATA%\ChatPLAY\config.json.</summary>
public sealed class Config
{
    public int Porta { get; set; } = 4545;
    public CanalCfg Twitch { get; set; } = new();
    public CanalCfg Youtube { get; set; } = new();

    public static string Pasta =>
        Environment.GetEnvironmentVariable("CHATPLAY_DADOS")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChatPLAY");

    static string Arquivo => Path.Combine(Pasta, "config.json");

    public static Config Carregar()
    {
        try
        {
            var c = JsonSerializer.Deserialize<Config>(File.ReadAllText(Arquivo), Json.Opcoes) ?? new Config();
            c.Twitch ??= new();
            c.Youtube ??= new();
            if (c.Porta is < 1024 or > 65535) c.Porta = 4545;
            return c;
        }
        catch
        {
            return new Config();
        }
    }

    public void Salvar()
    {
        try
        {
            Directory.CreateDirectory(Pasta);
            File.WriteAllText(Arquivo, JsonSerializer.Serialize(this, new JsonSerializerOptions(Json.Opcoes) { WriteIndented = true }));
        }
        catch { /* sem permissão: segue só na memória */ }
    }
}
