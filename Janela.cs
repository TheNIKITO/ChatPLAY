using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ChatPLAY;

/// <summary>Janela do ChatPLAY: status dos chats, endereço para o OBS e se o OBS conectou.</summary>
public sealed class Janela : Form
{
    static readonly Color Fundo = Color.FromArgb(0x0e, 0x0e, 0x10);
    static readonly Color Cartao = Color.FromArgb(0x18, 0x18, 0x1b);
    static readonly Color Borda = Color.FromArgb(0x2c, 0x2c, 0x33);
    static readonly Color Texto = Color.FromArgb(0xef, 0xef, 0xf1);
    static readonly Color Fraco = Color.FromArgb(0x9a, 0x9a, 0xa3);
    static readonly Color Vermelho = Color.FromArgb(0xe5, 0x38, 0x3b);
    static readonly Color Verde = Color.FromArgb(0x2e, 0xcc, 0x71);
    static readonly Color Amarelo = Color.FromArgb(0xf1, 0xc4, 0x0f);
    static readonly Color Azul = Color.FromArgb(0x5b, 0x7c, 0xfa);
    static readonly Color Cinza = Color.FromArgb(0x60, 0x60, 0x68);

    const string ChaveIniciar = @"Software\Microsoft\Windows\CurrentVersion\Run";

    readonly Central central;
    readonly NotifyIcon bandeja;
    bool iniciarNaBandeja;
    bool saindo;
    bool avisouBandeja;
    bool estavaConectado;

    readonly Label lblGeral = new();
    readonly Label pontoTwitch = Ponto(), txtTwitch = new();
    readonly Label pontoYoutube = Ponto(), txtYoutube = new();
    readonly Label pontoObs = Ponto(), txtObs = new();
    readonly TextBox caixaEndereco = new();
    readonly TextBox caixaTwitch = new();
    readonly TextBox caixaYoutube = new();
    readonly Button btnCopiar = new();
    readonly Button btnSalvar = new();
    readonly CheckBox chkWindows = new();

    public Janela(Central central, bool iniciarNaBandeja)
    {
        this.central = central;
        this.iniciarNaBandeja = iniciarNaBandeja;

        Text = "ChatPLAY";
        Icon = Icone.Criar(32);
        BackColor = Fundo;
        ForeColor = Texto;
        Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(18, 14, 18, 16);

        Montar();

        bandeja = new NotifyIcon { Icon = Icone.Criar(16), Text = "ChatPLAY", Visible = true };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir o ChatPLAY", null, (_, _) => Mostrar());
        menu.Items.Add("Copiar endereço do OBS", null, (_, _) => Copiar());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => Sair());
        bandeja.ContextMenuStrip = menu;
        bandeja.DoubleClick += (_, _) => Mostrar();

        central.Mudou += () => Atualizar();
        central.ConfigMudou += () => NaTela(() =>
        {
            if (!caixaTwitch.Focused) caixaTwitch.Text = central.Cfg.Twitch.Canal;
            if (!caixaYoutube.Focused) caixaYoutube.Text = central.Cfg.Youtube.Canal;
        });
        HandleCreated += (_, _) => { ModoEscuro(); central.Iniciar(); Atualizar(); };
    }

    // ---------- Montagem da tela ----------

    static Label Ponto() => new() { Text = "●", AutoSize = true, ForeColor = Cinza, Font = new Font("Segoe UI", 11f), Margin = new Padding(0, 1, 4, 0) };

    Label Rotulo(string t, Color? cor = null, float tam = 9.5f, FontStyle estilo = FontStyle.Regular) =>
        new() { Text = t, AutoSize = true, ForeColor = cor ?? Fraco, Font = new Font("Segoe UI", tam, estilo), Margin = new Padding(0, 2, 0, 2) };

    static TableLayoutPanel Coluna() => new()
    {
        ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill, Margin = new Padding(0), Padding = new Padding(0),
    };

    static FlowLayoutPanel Linha() => new()
    {
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 3, 0, 3), Padding = new Padding(0),
    };

    Panel Secao(string titulo, Control conteudo)
    {
        var p = new CaixaArredondada { Padding = new Padding(14, 10, 14, 12), Margin = new Padding(0, 10, 0, 0), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        var c = Coluna();
        c.Controls.Add(Rotulo(titulo.ToUpperInvariant(), Fraco, 8.5f, FontStyle.Bold));
        c.Controls.Add(conteudo);
        p.Controls.Add(c);
        return p;
    }

    static void Estilo(TextBox t, int largura)
    {
        t.BackColor = Fundo;
        t.ForeColor = Texto;
        t.BorderStyle = BorderStyle.FixedSingle;
        t.Width = largura;
        t.Margin = new Padding(0, 2, 8, 2);
    }

    static void Estilo(Button b, bool principal)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = principal ? Vermelho : Borda;
        b.FlatAppearance.BorderSize = 1;
        b.BackColor = principal ? Vermelho : Cartao;
        b.ForeColor = Color.White;
        b.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        b.AutoSize = true;
        b.Padding = new Padding(10, 2, 10, 2);
        b.Margin = new Padding(0, 1, 0, 1);
        b.Cursor = Cursors.Hand;
    }

    void Montar()
    {
        var raiz = Coluna();
        raiz.Dock = DockStyle.None;

        // Cabeçalho
        var topo = Linha();
        topo.Controls.Add(new Label { Text = "Chat", AutoSize = true, Font = new Font("Segoe UI", 20f, FontStyle.Bold), ForeColor = Texto, Margin = new Padding(0) });
        topo.Controls.Add(new Label { Text = "PLAY", AutoSize = true, Font = new Font("Segoe UI", 20f, FontStyle.Bold), ForeColor = Vermelho, Margin = new Padding(0) });
        raiz.Controls.Add(topo);
        lblGeral.AutoSize = true;
        lblGeral.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        lblGeral.ForeColor = Amarelo;
        lblGeral.Margin = new Padding(2, 0, 0, 2);
        lblGeral.Text = "Conectando…";
        raiz.Controls.Add(lblGeral);

        // OBS
        var obs = Coluna();
        obs.Controls.Add(Rotulo("Endereço para colocar no OBS:", Texto));
        var lEnd = Linha();
        Estilo(caixaEndereco, 280);
        caixaEndereco.ReadOnly = true;
        caixaEndereco.Font = new Font("Consolas", 11f);
        caixaEndereco.Text = central.Endereco;
        caixaEndereco.Click += (_, _) => caixaEndereco.SelectAll();
        lEnd.Controls.Add(caixaEndereco);
        btnCopiar.Text = "Copiar";
        Estilo(btnCopiar, true);
        btnCopiar.Click += (_, _) => Copiar();
        lEnd.Controls.Add(btnCopiar);
        obs.Controls.Add(lEnd);
        var dica = Rotulo("No OBS: menu Docas → Docas de navegador personalizadas.\nNome: ChatPLAY · URL: o endereço acima · clique em Aplicar.", Fraco, 8.75f);
        obs.Controls.Add(dica);
        var lObs = Linha();
        lObs.Margin = new Padding(0, 8, 0, 0);
        txtObs.AutoSize = true;
        txtObs.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        lObs.Controls.Add(pontoObs);
        lObs.Controls.Add(txtObs);
        obs.Controls.Add(lObs);
        raiz.Controls.Add(Secao("OBS", obs));

        // Chats
        var chats = Coluna();
        foreach (var (ponto, txt) in new[] { (pontoTwitch, txtTwitch), (pontoYoutube, txtYoutube) })
        {
            var l = Linha();
            txt.AutoSize = true;
            txt.MaximumSize = new Size(380, 0);
            l.Controls.Add(ponto);
            l.Controls.Add(txt);
            chats.Controls.Add(l);
        }
        raiz.Controls.Add(Secao("Chats", chats));

        // Canais
        var canais = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 0, 0) };
        canais.Controls.Add(Rotulo("Twitch", Texto), 0, 0);
        Estilo(caixaTwitch, 290);
        caixaTwitch.PlaceholderText = "nome do canal ou twitch.tv/canal";
        caixaTwitch.Text = central.Cfg.Twitch.Canal;
        canais.Controls.Add(caixaTwitch, 1, 0);
        canais.Controls.Add(Rotulo("YouTube", Texto), 0, 1);
        Estilo(caixaYoutube, 290);
        caixaYoutube.PlaceholderText = "@canal ou youtube.com/@canal";
        caixaYoutube.Text = central.Cfg.Youtube.Canal;
        canais.Controls.Add(caixaYoutube, 1, 1);
        foreach (Control c in canais.Controls) if (c is Label lb) lb.Margin = new Padding(0, 5, 10, 0);
        foreach (var cx in new[] { caixaTwitch, caixaYoutube })
            cx.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Salvar(); } };

        var colCanais = Coluna();
        colCanais.Controls.Add(canais);
        var lSalvar = Linha();
        lSalvar.Margin = new Padding(0, 6, 0, 0);
        btnSalvar.Text = "Salvar canais";
        Estilo(btnSalvar, true);
        btnSalvar.Click += (_, _) => Salvar();
        lSalvar.Controls.Add(btnSalvar);
        colCanais.Controls.Add(lSalvar);
        colCanais.Controls.Add(Rotulo("O YouTube acha sozinho a live que estiver no ar no canal.", Fraco, 8.75f));
        raiz.Controls.Add(Secao("Seus canais", colCanais));

        // Rodapé
        chkWindows.Text = "Abrir junto com o Windows (fica perto do relógio)";
        chkWindows.AutoSize = true;
        chkWindows.ForeColor = Fraco;
        chkWindows.Font = new Font("Segoe UI", 9f);
        chkWindows.Margin = new Padding(2, 10, 0, 0);
        chkWindows.Checked = IniciaComWindows();
        chkWindows.CheckedChanged += (_, _) => DefinirIniciarComWindows(chkWindows.Checked);
        raiz.Controls.Add(chkWindows);

        var rodape = Linha();
        rodape.Margin = new Padding(0, 8, 0, 0);
        rodape.Controls.Add(Rotulo("Fechar a janela deixa o ChatPLAY rodando perto do relógio.", Fraco, 8.75f));
        var btnSair = new Button { Text = "Sair" };
        Estilo(btnSair, false);
        btnSair.Margin = new Padding(12, 0, 0, 0);
        btnSair.Click += (_, _) => Sair();
        rodape.Controls.Add(btnSair);
        raiz.Controls.Add(rodape);

        Controls.Add(raiz);
    }

    // ---------- Atualização ----------

    void NaTela(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) BeginInvoke(a); else a();
    }

    void Atualizar() => NaTela(Redesenhar);

    void Redesenhar()
    {
        var tw = central.Estado("twitch");
        var yt = central.Estado("youtube");
        PintarChat(pontoTwitch, txtTwitch, "Twitch", tw);
        PintarChat(pontoYoutube, txtYoutube, "YouTube", yt);

        var (total, obs) = central.Conexoes();
        var conectado = total > 0;

        if (central.ErroServidor != null)
        {
            pontoObs.ForeColor = Vermelho;
            txtObs.ForeColor = Vermelho;
            txtObs.Text = central.ErroServidor;
            lblGeral.ForeColor = Vermelho;
            lblGeral.Text = "Não deu para iniciar";
        }
        else if (conectado)
        {
            pontoObs.ForeColor = Verde;
            txtObs.ForeColor = Verde;
            txtObs.Text = obs > 0
                ? (obs == 1 ? "OBS conectado ✓" : $"OBS conectado ✓ ({obs} docas)")
                : "Doca aberta num navegador ✓";
            lblGeral.ForeColor = Verde;
            lblGeral.Text = "Conexão feita com o OBS ✓";
        }
        else
        {
            pontoObs.ForeColor = Amarelo;
            txtObs.ForeColor = Texto;
            txtObs.Text = "Aguardando o OBS se conectar…";
            var conectando = new[] { tw, yt }.Any(e => e.Estado is "conectando" or "reconectando") || !central.Rodando;
            lblGeral.ForeColor = Amarelo;
            lblGeral.Text = conectando ? "Conectando…" : "Pronto · aguardando o OBS";
        }

        var dica = $"ChatPLAY — {lblGeral.Text}";
        bandeja.Text = dica.Length > 63 ? dica[..63] : dica;

        if (conectado && !estavaConectado && !Visible)
            bandeja.ShowBalloonTip(3000, "ChatPLAY", "Conexão feita com o OBS ✓", ToolTipIcon.Info);
        estavaConectado = conectado;
    }

    static void PintarChat(Label ponto, Label txt, string nome, EstadoFonte e)
    {
        (ponto.ForeColor, var texto) = e.Estado switch
        {
            "conectado" => (Verde, $"conectado · {e.Canal}"),
            "conectando" => (Amarelo, $"conectando{(e.Canal.Length > 0 ? " · " + e.Canal : "")}…"),
            "reconectando" => (Amarelo, $"reconectando ({e.Detalhe})"),
            "esperando" => (Azul, $"{e.Canal} · {e.Detalhe} (procura de novo a cada minuto)"),
            "erro" => (Vermelho, $"{e.Canal} · {e.Detalhe}"),
            _ => (Cinza, "sem canal — coloque abaixo"),
        };
        txt.Text = $"{nome}: {texto}";
        txt.ForeColor = e.Estado == "desligado" ? Fraco : Texto;
    }

    // ---------- Ações ----------

    void Copiar()
    {
        try { Clipboard.SetText(central.Endereco); } catch { return; }
        Piscar(btnCopiar, "Copiado ✓", "Copiar");
    }

    void Salvar()
    {
        central.SalvarCanais(caixaTwitch.Text, caixaYoutube.Text);
        Piscar(btnSalvar, "Salvo ✓", "Salvar canais");
    }

    static void Piscar(Button b, string agora, string depois)
    {
        b.Text = agora;
        var t = new System.Windows.Forms.Timer { Interval = 1800 };
        t.Tick += (_, _) => { t.Dispose(); if (!b.IsDisposed) b.Text = depois; };
        t.Start();
    }

    public void Mostrar()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    void Sair()
    {
        saindo = true;
        bandeja.Visible = false;
        central.Parar();
        Application.Exit();
    }

    static bool IniciaComWindows()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(ChaveIniciar);
            return k?.GetValue("ChatPLAY") is string;
        }
        catch { return false; }
    }

    static void DefinirIniciarComWindows(bool sim)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(ChaveIniciar);
            if (sim) k.SetValue("ChatPLAY", $"\"{Environment.ProcessPath}\" --bandeja");
            else k.DeleteValue("ChatPLAY", false);
        }
        catch { }
    }

    // ---------- Janela / bandeja ----------

    protected override void SetVisibleCore(bool value)
    {
        if (iniciarNaBandeja)
        {
            iniciarNaBandeja = false;
            if (!IsHandleCreated) CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!saindo && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            if (!avisouBandeja)
            {
                avisouBandeja = true;
                bandeja.ShowBalloonTip(3000, "ChatPLAY continua rodando", "Ele fica aqui perto do relógio. Clique com o botão direito para sair.", ToolTipIcon.Info);
            }
            return;
        }
        bandeja.Visible = false;
        base.OnFormClosing(e);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    void ModoEscuro()
    {
        var sim = 1;
        try { DwmSetWindowAttribute(Handle, 20, ref sim, sizeof(int)); } catch { }
    }

    /// <summary>Painel com cantos arredondados e borda fina.</summary>
    sealed class CaixaArredondada : Panel
    {
        public CaixaArredondada()
        {
            DoubleBuffered = true;
            BackColor = Fundo;
            ResizeRedraw = true;
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            e.Control!.BackColor = Cartao;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using var caminho = Icone.Arredondado(r, 10);
            using var pincel = new SolidBrush(Cartao);
            using var caneta = new Pen(Borda);
            g.FillPath(pincel, caminho);
            g.DrawPath(caneta, caminho);
        }
    }
}
