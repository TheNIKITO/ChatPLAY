namespace ChatPLAY;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Só um ChatPLAY por vez: se já estiver aberto, só mostra a janela dele.
        using var unico = new Mutex(true, @"Local\ChatPLAY_unico", out var primeiro);
        using var sinal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ChatPLAY_mostrar");
        if (!primeiro)
        {
            sinal.Set();
            return;
        }

        // Se algo der muito errado, deixa anotado em %APPDATA%\ChatPLAY\erro.log.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Anotar(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Anotar(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();

        ApplicationConfiguration.Initialize();
        var central = new Central(Config.Carregar());
        var janela = new Janela(central, iniciarNaBandeja: args.Contains("--bandeja"));

        new Thread(() =>
        {
            while (sinal.WaitOne())
                if (janela.IsHandleCreated) janela.BeginInvoke(janela.Mostrar);
        }) { IsBackground = true }.Start();

        Application.Run(janela);
        central.Parar();
    }

    static void Anotar(Exception? e)
    {
        try
        {
            Directory.CreateDirectory(Config.Pasta);
            File.AppendAllText(Path.Combine(Config.Pasta, "erro.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {e}\n\n");
        }
        catch { }
    }
}
