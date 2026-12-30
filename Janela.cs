// Janela do SaudeDisco.exe chamado sem parametros: configura a leitura automatica e executa tudo por caixas de selecao.
// So usa o que ja existe em SaudeDisco.cs (Agenda.Criar/Remover e Programa.Ler). A aba Estatisticas fica em Estatisticas.cs.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

class Janela : Form
{
    [DllImport("kernel32.dll")] static extern bool FreeConsole();

    static readonly Color Verde = Color.FromArgb(0, 110, 50), Laranja = Color.FromArgb(170, 90, 0), Vermelho = Color.FromArgb(180, 20, 20);

    readonly Label lbTarefa = new Label(), lbDetalhe = new Label(), lbMaquina = new Label(), lbUsuario = new Label(), lbFim = new Label();
    readonly TextBox txPasta = new TextBox(), txSenha = new TextBox(), txLog = new TextBox();
    readonly CheckBox ckHora = new CheckBox(), ckDia = new CheckBox(), ckSemana = new CheckBox(), ckRemover = new CheckBox(), ckLer = new CheckBox(), ckAbrir = new CheckBox(), ckDemo = new CheckBox(), ckDemoVirtual = new CheckBox();
    readonly Button btPasta = new Button(), btExecutar = new Button(), btRelatorio = new Button(), btAbrirPasta = new Button(), btFechar = new Button();
    readonly GroupBox gpSituacao = new GroupBox(), gpPasta = new GroupBox(), gpFazer = new GroupBox();
    readonly TabControl abas = new TabControl(); readonly TabPage pgConfig = new TabPage("Configuração"), pgEstat = new TabPage("Estatísticas");
    readonly Estatisticas estat = new Estatisticas();
    Agenda.Info tarefa = new Agenda.Info();
    bool ocupado;

    public static int Abrir()
    {
        FreeConsole();
        Agenda.NaJanela = true;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Janela());
        return 0;
    }

    Janela()
    {
        SuspendLayout();
        Text = "SaudeDisco";
        Name = "SaudeDisco";
        Font = new Font("Segoe UI", 9f);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(696, 654);
        abas.Dock = DockStyle.Fill; pgConfig.SetBounds(4, 26, 688, 624); pgEstat.SetBounds(4, 26, 688, 624);
        pgConfig.UseVisualStyleBackColor = pgEstat.UseVisualStyleBackColor = true;
        abas.Size = ClientSize; abas.TabPages.Add(pgConfig); abas.TabPages.Add(pgEstat); Controls.Add(abas);
        estat.Dock = DockStyle.Fill; pgEstat.Controls.Add(estat);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = SystemIcons.Shield; } catch { }

        Grupo(gpSituacao, "Situação neste computador", 10, 98);
        Rotulo(gpSituacao, lbTarefa, 12, 22, 636, 20); lbTarefa.Font = new Font("Segoe UI", 9.75f, FontStyle.Bold);
        Rotulo(gpSituacao, lbDetalhe, 12, 44, 636, 18);
        Rotulo(gpSituacao, lbMaquina, 12, 63, 636, 32);

        Grupo(gpPasta, "Pasta para salvar as informações", 112, 92);
        txPasta.SetBounds(14, 22, 520, 23); txPasta.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right; txPasta.AccessibleName = "Pasta"; gpPasta.Controls.Add(txPasta);
        Botao(gpPasta, btPasta, "&Procurar...", 542, 21, 104); btPasta.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        var dica = new Label(); Rotulo(gpPasta, dica, 12, 50, 636, 36); dica.ForeColor = SystemColors.GrayText;
        dica.Text = "É a pasta onde SaudeDisco salva as informações para integração com outros sistemas.\r\nSalvar em outro computador? Exemplo: \\\\SERVIDOR\\Compartilhamento\\SaudeDisco";

        Grupo(gpFazer, "O que fazer", 208, 220);
        Caixa(ckHora, "Configurar a leitura automática de &hora em hora (recomendado)", 14, 22); Horario("Aos 5 minutos. Exemplo: 1:05, 2:05, 3:05...", 23);
        Caixa(ckDia, "Configurar a leitura automática uma vez ao &dia", 14, 46); Horario("Às 03:05", 47);
        Caixa(ckSemana, "Configurar a leitura automática uma vez na &semana", 14, 70); Horario("Segunda-feira, às 03:05", 71);
        Rotulo(gpFazer, lbUsuario, 34, 95, 400, 20); lbUsuario.TextAlign = ContentAlignment.MiddleLeft;
        txSenha.SetBounds(440, 93, 206, 23); txSenha.UseSystemPasswordChar = true; txSenha.AccessibleName = "Senha do Windows"; txSenha.Anchor = AnchorStyles.Top | AnchorStyles.Right; gpFazer.Controls.Add(txSenha);
        Caixa(ckRemover, "&Remover a leitura automática (as leituras gravadas ficam)", 14, 120);
        Caixa(ckLer, "&Ler os discos agora e salvar as informações", 14, 144);
        Caixa(ckDemo, "De&monstração com discos fictícios", 14, 168);
        Caixa(ckDemoVirtual, "Demonstração de servidor &virtualizado", 300, 168);
        Caixa(ckAbrir, "&Abrir o relatório no navegador depois de ler", 14, 192);

        Botao(pgConfig, btExecutar, "&Executar", 10, 438, 120); btExecutar.Height = 30; btExecutar.Font = new Font(Font, FontStyle.Bold);
        Botao(pgConfig, btRelatorio, "Último rela&tório", 138, 438, 120); btRelatorio.Height = 30;
        Botao(pgConfig, btAbrirPasta, "A&brir a pasta", 266, 438, 120); btAbrirPasta.Height = 30;
        Botao(pgConfig, btFechar, "&Fechar", 558, 438, 120); btFechar.Height = 30; btFechar.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        Rotulo(pgConfig, lbFim, 10, 474, 668, 20); lbFim.Font = new Font("Segoe UI", 9.75f, FontStyle.Bold); lbFim.AccessibleName = "Resultado";
        txLog.SetBounds(10, 498, 668, 118); txLog.Multiline = true; txLog.ReadOnly = true; txLog.ScrollBars = ScrollBars.Vertical; txLog.BackColor = SystemColors.Window; txLog.AccessibleName = "Andamento";
        txLog.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom; pgConfig.Controls.Add(txLog);
        AcceptButton = btExecutar;
        ResumeLayout(false);
        Rectangle tela = Screen.PrimaryScreen.WorkingArea;
        MinimumSize = new Size(Math.Min(Width, tela.Width), Math.Min(Height * 9 / 10, tela.Height));
        if (Height > tela.Height) Height = tela.Height;

        // so uma das quatro: as frequencias e a remocao se excluem
        foreach (var c in new[] { ckHora, ckDia, ckSemana, ckRemover })
        {
            var este = c;
            c.CheckedChanged += delegate { if (este.Checked) foreach (var o in new[] { ckHora, ckDia, ckSemana, ckRemover }) if (o != este) o.Checked = false; Ajustar(); };
        }
        abas.SelectedIndexChanged += delegate { if (abas.SelectedTab == pgEstat) estat.Carregar(LetraDeRede(txPasta.Text.Trim())); AcceptButton = abas.SelectedTab == pgConfig ? btExecutar : null; };
        ckLer.CheckedChanged += delegate { Ajustar(); };
        ckDemo.CheckedChanged += delegate { if (ckDemo.Checked) ckDemoVirtual.Checked = false; Ajustar(); };
        ckDemoVirtual.CheckedChanged += delegate { if (ckDemoVirtual.Checked) ckDemo.Checked = false; Ajustar(); };
        txPasta.TextChanged += delegate { Ajustar(); };
        btPasta.Click += delegate { Procurar(); };
        btExecutar.Click += delegate { Executar(); };
        btRelatorio.Click += delegate { UltimoRelatorio(); };
        btAbrirPasta.Click += delegate { AbrirPasta(); };
        btFechar.Click += delegate { Close(); };
        FormClosing += delegate(object o, FormClosingEventArgs e) { if (ocupado && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Aviso("Aguarde terminar a execução."); } };

        Console.SetOut(new Quadro(this));
        MostrarSituacao();
        // a copia de Arquivos de Programas nao sabe onde gravar: sem tarefa, a pasta tem de ser informada
        txPasta.Text = tarefa.Pasta != "" ? tarefa.Pasta : Agenda.ExecutandoDaCopia ? "" : Programa.PastaPadrao();
        if (!tarefa.Existe || tarefa.OutraVersao) (tarefa.Cada == "semana" ? ckSemana : tarefa.Cada == "dia" ? ckDia : ckHora).Checked = true;
        ckLer.Checked = ckAbrir.Checked = true;
        Ajustar();
    }

    bool Agendar { get { return ckHora.Checked || ckDia.Checked || ckSemana.Checked; } }

    // ---- montagem da tela
    void Grupo(GroupBox g, string titulo, int y, int altura) { g.Text = titulo; g.SetBounds(10, y, 668, altura); g.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right; pgConfig.Controls.Add(g); }
    static void Rotulo(Control dono, Label l, int x, int y, int largura, int altura) { l.SetBounds(x, y, largura, altura); l.AutoEllipsis = true; l.UseMnemonic = false; l.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right; dono.Controls.Add(l); }
    static void Botao(Control dono, Button b, string texto, int x, int y, int largura) { b.Text = texto; b.SetBounds(x, y, largura, 25); dono.Controls.Add(b); }
    void Caixa(CheckBox c, string texto, int x, int y) { c.Text = texto; c.Location = new Point(x, y); c.AutoSize = true; gpFazer.Controls.Add(c); }
    void Horario(string texto, int y) { var l = new Label(); Rotulo(gpFazer, l, 396, y, 264, 18); l.Text = texto; l.ForeColor = SystemColors.GrayText; }
    void Aviso(string t) { MessageBox.Show(this, t, "SaudeDisco", MessageBoxButtons.OK, MessageBoxIcon.Information); }
    static string Hora(DateTime d) { return d.Year < 2000 ? "ainda não" : d.ToString("dd/MM/yyyy HH:mm"); }

    void MostrarSituacao()
    {
        tarefa = Agenda.Consultar();
        if (tarefa.Erro != "") { lbTarefa.Text = "Não foi possível consultar a leitura automática."; lbTarefa.ForeColor = Vermelho; lbDetalhe.Text = tarefa.Erro; }
        else if (!tarefa.Existe) { lbTarefa.Text = "Leitura automática: NÃO CONFIGURADA"; lbTarefa.ForeColor = Laranja; lbDetalhe.Text = "Marque uma das opções \"Configurar\" e clique em Executar."; }
        else
        {
            bool erro = tarefa.Resultado == 9 || tarefa.Resultado < 0, nunca = tarefa.Ultima.Year < 2000;
            lbTarefa.Text = "Leitura automática: " + (!tarefa.Ativa ? "DESATIVADA no Agendador do Windows" : tarefa.OutraVersao ? "configurada com OUTRA VERSÃO do programa" : erro && !nunca ? "a última execução deu ERRO" : "CONFIGURADA, " + Agenda.Descricao(tarefa.Cada));
            lbTarefa.ForeColor = !tarefa.Ativa || tarefa.OutraVersao ? Laranja : erro && !nunca ? Vermelho : Verde;
            lbDetalhe.Text = "Última: " + Hora(tarefa.Ultima) + "    Próxima: " + Hora(tarefa.Proxima) + "    Salva em: " + tarefa.Pasta;
        }
        string h = Virtual.Hospedeiro();
        lbMaquina.Text = Environment.MachineName + (Virtual.Maquina()
            ? " é uma máquina virtual: aqui só o espaço em disco é lido. Para a saúde, configure também no servidor físico" + (h == "" ? "" : " (" + h + ")") + ", com a pasta deste computador pela rede."
            : " é um computador físico: a saúde e o espaço dos discos são lidos aqui.");
    }

    void Ajustar()
    {
        if (ocupado) return;
        bool remota = Remota(LetraDeRede(txPasta.Text.Trim()));
        lbUsuario.Visible = txSenha.Visible = remota;
        lbUsuario.Text = "Senha do Windows de " + Agenda.Usuario + ":";
        lbUsuario.Enabled = txSenha.Enabled = remota && Agendar;
        ckRemover.Enabled = tarefa.Existe || tarefa.Erro != "";
        if (!ckRemover.Enabled) ckRemover.Checked = false;
        ckAbrir.Enabled = ckLer.Checked || ckDemo.Checked || ckDemoVirtual.Checked;
        btExecutar.Enabled = Agendar || ckRemover.Checked || ckAbrir.Enabled;
    }

    // ---- pasta
    static bool Remota(string p) { try { return p.Length > 2 && Path.IsPathRooted(p) && Espaco.PastaRemota(p); } catch { return false; } }

    // o administrador e a tarefa nao enxergam letra de rede (Z:): troca pelo caminho \\servidor\compartilhamento
    static string LetraDeRede(string p)
    {
        if (p.Length < 2 || p[1] != ':') return p;
        try
        {
            string r = Convert.ToString(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Network\" + p[0], "RemotePath", ""));
            return string.IsNullOrEmpty(r) ? p : r.TrimEnd('\\') + p.Substring(2);
        }
        catch { return p; }
    }

    static bool TerminaCerto(string p) { return string.Equals(Path.GetFileName(p.TrimEnd('\\')), "SaudeDisco", StringComparison.OrdinalIgnoreCase); }

    void Procurar()
    {
        using (var d = new FolderBrowserDialog())
        {
            d.Description = "Escolha onde salvar. As informações ficam numa pasta chamada SaudeDisco.";
            string p = txPasta.Text.Trim();
            try { if (!Directory.Exists(p)) p = Path.GetDirectoryName(p); if (Directory.Exists(p)) d.SelectedPath = p; } catch { }
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string n = LetraDeRede(d.SelectedPath);
            txPasta.Text = TerminaCerto(n) ? n : Path.Combine(n, "SaudeDisco");
        }
    }

    // confere e completa a pasta digitada; null = nao continuar
    string PastaConferida()
    {
        string p = LetraDeRede(txPasta.Text.Trim().Trim('"').Trim());
        bool ok = p.Length > 2 && p.IndexOfAny(Path.GetInvalidPathChars()) < 0 && (p.StartsWith("\\\\") || (p[1] == ':' && p[2] == '\\'));
        if (ok) try { p = Path.GetFullPath(p); } catch { ok = false; }
        if (!ok) { Aviso("Informe a pasta completa. Exemplos:\r\n\r\nC:\\Sistema\\SaudeDisco\r\n\\\\SERVIDOR\\Compartilhamento\\SaudeDisco"); txPasta.Focus(); return null; }
        if (p.Length > 3) p = p.TrimEnd('\\');
        if (!TerminaCerto(p))
        {
            string c = Path.Combine(p, "SaudeDisco");
            var r = MessageBox.Show(this, "As informações costumam ficar numa pasta chamada SaudeDisco.\r\n\r\nSalvar em " + c + "?\r\n\r\nNão = salvar em " + p, "SaudeDisco", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return null;
            if (r == DialogResult.Yes) p = c;
        }
        txPasta.Text = p;
        return p;
    }

    // ---- execucao
    void Executar()
    {
        bool agendar = Agendar, remover = ckRemover.Checked, ler = ckLer.Checked, demo = ckDemo.Checked, demoVirtual = ckDemoVirtual.Checked, abrir = ckAbrir.Checked;
        string pasta = "", senha = null, cada = ckSemana.Checked ? "semana" : ckDia.Checked ? "dia" : "hora";
        bool demoReal = false;
        if (demo || demoVirtual)
        {
            var r = MessageBox.Show(this, "Salvar os arquivos da demonstração na pasta configurada?\r\n\r\nATENÇÃO: os dados são FICTÍCIOS, com disco ruim e unidade quase cheia. Eles substituem os arquivos reais, e os sistemas que leem essa pasta podem avisar os usuários. Para voltar ao normal, execute \"Ler os discos agora\".\r\n\r\nSim = salvar na pasta configurada\r\nNão = salvar só na pasta temporária",
                "SaudeDisco", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r == DialogResult.Cancel) return;
            demoReal = r == DialogResult.Yes;
        }
        if (agendar || ler || demoReal) { pasta = PastaConferida(); if (pasta == null) return; }
        if (agendar && Remota(pasta))
        {
            senha = txSenha.Text;
            if (senha == "") { Ajustar(); Aviso("A pasta fica em outro computador. Informe a senha do Windows de " + Agenda.Usuario + " (a senha, não o PIN)."); txSenha.Focus(); return; }
        }
        if (remover && MessageBox.Show(this, "Remover a leitura automática deste computador?\r\n\r\nNão haverá leituras novas.", "SaudeDisco", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        Ocupar(true);
        txLog.Clear(); lbFim.ForeColor = SystemColors.ControlText; lbFim.Text = "Executando...";
        var t = new Thread((ThreadStart)delegate
        {
            int cfg = 0, lido = -1;
            try
            {
                if (remover) { Console.WriteLine("== Removendo a leitura automática"); cfg = Agenda.Remover(); }
                if (agendar) { Console.WriteLine("== Configurando a leitura automática"); cfg = Agenda.Criar(pasta, true, cada, senha); }
            }
            catch (Exception ex) { Console.WriteLine("Erro: " + ex.Message.Trim()); cfg = 9; }
            if (ler) { Console.WriteLine("== Lendo os discos"); lido = Programa.Ler(pasta, false, false, abrir); }
            if (demo || demoVirtual)
            {
                // sem confirmacao vai para pasta propria: disco ficticio na de integracao gera aviso falso nos outros sistemas
                Console.WriteLine(demoReal ? "== Demonstração: dados FICTÍCIOS na pasta configurada" : "== Demonstração (não salva na pasta configurada)");
                int d = Programa.Ler(demoReal ? pasta : Path.Combine(Path.GetTempPath(), "SaudeDisco-demonstracao"), true, demoVirtual, abrir);
                if (d == 9) cfg = 9;
            }
            BeginInvoke((MethodInvoker)delegate { Terminar(cfg, lido, agendar, remover, demoReal); });
        });
        t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
    }

    void Ocupar(bool sim)
    {
        ocupado = sim; UseWaitCursor = sim;
        gpPasta.Enabled = gpFazer.Enabled = btExecutar.Enabled = btRelatorio.Enabled = btAbrirPasta.Enabled = btFechar.Enabled = !sim;
    }

    void Terminar(int cfg, int lido, bool agendar, bool remover, bool demoReal)
    {
        Ocupar(false);
        MostrarSituacao();
        string s = cfg == 9 ? "Terminou com ERRO: veja abaixo." : agendar ? "Leitura automática configurada, " + Agenda.Descricao(tarefa.Cada) + "." : remover ? "Leitura automática removida." : lido < 0 ? "Demonstração pronta." : "";
        lbFim.ForeColor = cfg == 9 ? Vermelho : Verde;
        if (lido == 9) { s = "Terminou com ERRO: veja abaixo."; lbFim.ForeColor = Vermelho; }
        else if (lido >= 0)
        {
            s += (s == "" ? "" : " ") + (lido == 0 ? "Discos em bom estado." : lido == 1 ? "Há disco que pede ATENÇÃO." : lido == 2 ? "Há disco RUIM ou unidade quase sem espaço." : lido == 3 ? "Algum disco NÃO foi lido." : "Só há disco virtual: foi gravado o espaço.");
            if (cfg != 9) lbFim.ForeColor = lido == 2 ? Vermelho : lido == 1 || lido == 3 ? Laranja : Verde;
        }
        if (demoReal && cfg != 9 && lido != 9) { s = "Dados FICTÍCIOS na pasta configurada. Depois do teste, leia os discos."; lbFim.ForeColor = Laranja; }
        lbFim.Text = s;
        if (cfg != 9) { ckHora.Checked = ckDia.Checked = ckSemana.Checked = ckRemover.Checked = false; txSenha.Clear(); }
        Ajustar();
    }

    void UltimoRelatorio()
    {
        string a = "", p = LetraDeRede(txPasta.Text.Trim());
        foreach (var n in new[] { "saude-disco.html", "saude-disco-virtual.html" })
            try { string c = Path.Combine(p, n); if (File.Exists(c) && (a == "" || File.GetLastWriteTimeUtc(c) > File.GetLastWriteTimeUtc(a))) a = c; } catch (ArgumentException) { }
        if (a == "") Aviso("Ainda não há relatório nesta pasta."); else Chamar(a);
    }

    void AbrirPasta()
    {
        string p = LetraDeRede(txPasta.Text.Trim());
        if (p == "" || !Directory.Exists(p)) Aviso("A pasta ainda não existe. Ela é criada na primeira leitura."); else Chamar(p);
    }

    void Chamar(string alvo) { try { Process.Start(new ProcessStartInfo(alvo) { UseShellExecute = true }); } catch (Exception ex) { Aviso(ex.Message); } }

    // Console.WriteLine das rotinas -> quadro de andamento
    class Quadro : TextWriter
    {
        readonly Janela j;
        public Quadro(Janela dona) { j = dona; }
        public override Encoding Encoding { get { return Encoding.UTF8; } }
        public override void Write(char c) { Write(c.ToString()); }
        public override void WriteLine() { Write("\r\n"); }
        public override void WriteLine(string s) { Write(s + "\r\n"); }
        public override void Write(string s)
        {
            if (!j.IsHandleCreated) return;
            try { j.BeginInvoke((MethodInvoker)delegate { j.txLog.AppendText(s); }); } catch (InvalidOperationException) { }
        }
    }
}
