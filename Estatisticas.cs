// Aba Estatisticas: graficos do espaco usado e da saude dos discos, a partir dos arquivos da pasta historico.
// Desenho proprio (GDI+), sem biblioteca. Um grafico por medida: nunca dois eixos Y no mesmo quadro.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

static class Tema
{
    public static readonly Color Serie = Color.FromArgb(0x25, 0x7d, 0xe0), Tinta = Color.FromArgb(0x19, 0x19, 0x19), Tinta2 = Color.FromArgb(0x66, 0x66, 0x66),
        Grade = Color.FromArgb(0xe7, 0xe7, 0xe7), Base = Color.FromArgb(0xc2, 0xc2, 0xc2), Critico = Color.FromArgb(0xb4, 0x14, 0x14), Alerta = Color.FromArgb(0xaa, 0x5a, 0), Bom = Color.FromArgb(0, 0x6c, 0x10);
    public static readonly CultureInfo Br = new CultureInfo("pt-BR");
}

class PontoG { public DateTime D; public double V; }

// Grafico de linha ou de colunas, uma serie so, com valor sob o mouse.
class Grafico : Control
{
    public string Titulo = "", Unidade = "", NomeLimite = "";
    public int Casas;
    public bool Colunas, Hora;
    public double Limite = double.NaN;     // linha de referencia
    public double MinMax = 1;              // menor topo do eixo (contador zerado nao vira escala 0 a 0,1)
    public double Teto = double.NaN;       // topo fixo (100%)
    public List<PontoG> Pts = new List<PontoG>();
    int foco = -1; Rectangle area; DateTime d0, d1;

    public Grafico() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.White; }

    string Num(double v) { return v.ToString("N" + Casas, Tema.Br) + Unidade; }
    float X(DateTime d) { return area.Left + (float)((d - d0).TotalSeconds / (d1 - d0).TotalSeconds * area.Width); }

    static double Passo(double faixa)
    {
        double b = faixa / 4, p = Math.Pow(10, Math.Floor(Math.Log10(b))), m = b / p;
        return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 2.5 ? 2.5 : m <= 5 ? 5 : 10) * p;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int n = -1; float m = float.MaxValue;
        if (area.Width > 0 && e.X >= area.Left - 10 && e.X <= area.Right + 10)
            for (int i = 0; i < Pts.Count; i++) { float x = Math.Abs(X(Pts[i].D) - e.X); if (x < m) { m = x; n = i; } }
        if (n != foco) { foco = n; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (foco != -1) { foco = -1; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; float f = g.DpiX / 96f;
        g.Clear(BackColor); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using (var neg = new Font(Font, FontStyle.Bold))
        using (var peq = new Font(Font.FontFamily, 8f))
        using (var tinta = new SolidBrush(Tema.Tinta))
        using (var tinta2 = new SolidBrush(Tema.Tinta2))
        using (var serie = new SolidBrush(Tema.Serie))
        {
            g.DrawString(Titulo, neg, tinta, 6 * f, 4 * f);
            area = Rectangle.Empty;
            if (Pts.Count == 0) { g.DrawString(Colunas ? "São necessárias leituras em pelo menos dois dias." : "Sem leituras no período.", Font, tinta2, 6 * f, 28 * f); return; }

            double min = 0, max = 0;
            foreach (var p in Pts) { min = Math.Min(min, p.V); max = Math.Max(max, p.V); }
            if (!double.IsNaN(Limite)) max = Math.Max(max, Limite);
            if (max - min < MinMax) max = min + MinMax;
            double passo = Math.Max(Passo(max - min), Math.Pow(10, -Casas));
            min = Math.Floor(min / passo) * passo;
            max = double.IsNaN(Teto) ? Math.Ceiling(max / passo - 1e-9) * passo : Teto;

            float larg = 0; for (double v = min; v <= max + passo / 2; v += passo) larg = Math.Max(larg, g.MeasureString(Num(v), peq).Width);
            area = Rectangle.FromLTRB((int)(larg + 10 * f), (int)(28 * f), Width - (int)(24 * f), Height - (int)(22 * f));
            if (area.Width < 40 || area.Height < 20) return;
            Func<double, float> y = v => area.Bottom - (float)((v - min) / (max - min) * area.Height);

            using (var pg = new Pen(Tema.Grade, 1)) using (var pb = new Pen(Tema.Base, 1))
                for (double v = min; v <= max + passo / 1000; v += passo)
                {
                    bool zero = Math.Abs(v) < passo / 1000;
                    g.DrawLine(zero ? pb : pg, area.Left, y(v), area.Right, y(v));
                    string t = Num(zero ? 0 : v); var m = g.MeasureString(t, peq);
                    g.DrawString(t, peq, tinta2, area.Left - m.Width - 3 * f, y(v) - m.Height / 2);
                }

            // eixo do tempo
            d0 = Pts[0].D; d1 = Pts[Pts.Count - 1].D;
            double dias = (d1 - d0).TotalDays;
            if (dias < 0.02) { d0 = d0.AddHours(-12); d1 = d1.AddHours(12); }
            if (Colunas) { double folga = Math.Max(0.6, dias * 0.02); d0 = d0.AddDays(-folga); d1 = d1.AddDays(folga); }
            dias = (d1 - d0).TotalDays;
            string fmt = dias <= 2 ? "dd/MM HH:mm" : dias > 330 ? "MM/yyyy" : "dd/MM";
            int nx = Math.Max(2, Math.Min(6, (int)(area.Width / (90 * f)))); string ant = "";
            for (int i = 0; i < nx; i++)
            {
                DateTime d = d0.AddSeconds((d1 - d0).TotalSeconds * i / (nx - 1)); string t = d.ToString(fmt, Tema.Br);
                if (t == ant) continue; ant = t;
                var m = g.MeasureString(t, peq); float x = Math.Max(area.Left - 4 * f, Math.Min(Width - m.Width - 2, X(d) - m.Width / 2));
                g.DrawString(t, peq, tinta2, x, area.Bottom + 4 * f);
            }

            if (!double.IsNaN(Limite))
            {
                using (var p = new Pen(Tema.Tinta2, 1.5f * f) { DashPattern = new[] { 4f, 2.7f } }) g.DrawLine(p, area.Left, y(Limite), area.Right, y(Limite));
                string t = NomeLimite + " " + Num(Limite); var m = g.MeasureString(t, peq);
                // o nome fica no alto do quadro, na linha do titulo, para nunca cair sobre os dados
                g.DrawString("- - -  " + t, peq, tinta2, Width - g.MeasureString("- - -  " + t, peq).Width - 6 * f, 6 * f);
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Colunas)
            {
                double menor = double.MaxValue;
                for (int i = 1; i < Pts.Count; i++) menor = Math.Min(menor, (Pts[i].D.Date - Pts[i - 1].D.Date).TotalDays);
                float vaga = Pts.Count < 2 ? 24 * f : (float)(Math.Max(1, menor) / dias * area.Width), w = Math.Max(1, Math.Min(24 * f, vaga - 2 * f));
                g.SmoothingMode = SmoothingMode.None;
                foreach (var p in Pts)
                {
                    float a = Math.Min(y(0), y(p.V)), h = Math.Abs(y(0) - y(p.V));
                    if (h > 0) g.FillRectangle(serie, X(p.D) - w / 2, a, w, Math.Max(1, h));
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
            }
            else
            {
                var l = new PointF[Pts.Count];
                for (int i = 0; i < l.Length; i++) l[i] = new PointF(X(Pts[i].D), y(Pts[i].V));
                if (l.Length > 1)
                {
                    var a = new List<PointF>(l); a.Add(new PointF(l[l.Length - 1].X, y(0))); a.Add(new PointF(l[0].X, y(0)));
                    using (var b = new SolidBrush(Color.FromArgb(26, Tema.Serie))) g.FillPolygon(b, a.ToArray());
                    using (var p = new Pen(Tema.Serie, 2 * f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(p, l);
                }
                Bola(g, l[l.Length - 1], f, serie);
            }

            if (foco >= 0 && foco < Pts.Count)
            {
                var p = Pts[foco]; float x = X(p.D);
                using (var c = new Pen(Tema.Tinta2, 1)) g.DrawLine(c, x, area.Top, x, area.Bottom);
                if (!Colunas) Bola(g, new PointF(x, y(p.V)), f, serie);
                string t = p.D.ToString(Hora ? "dd/MM/yyyy HH:mm" : "dd/MM/yyyy", Tema.Br) + "   " + (Colunas && p.V > 0 ? "+" : "") + Num(p.V); var m = g.MeasureString(t, neg);
                float lx = x + 10 * f; if (lx + m.Width + 12 * f > Width) lx = x - m.Width - 22 * f;
                var q = new RectangleF(Math.Max(2, lx), area.Top + 2 * f, m.Width + 12 * f, m.Height + 8 * f);
                using (var b = new SolidBrush(Tema.Tinta)) g.FillRectangle(b, q);
                g.DrawString(t, neg, Brushes.White, q.X + 6 * f, q.Y + 4 * f);
            }
        }
    }

    static void Bola(Graphics g, PointF p, float f, Brush b)
    {
        float r = 6 * f; g.FillEllipse(Brushes.White, p.X - r, p.Y - r, 2 * r, 2 * r);
        r = 4 * f; g.FillEllipse(b, p.X - r, p.Y - r, 2 * r, 2 * r);
    }
}

// Numeros em destaque, lado a lado.
class Destaques : Control
{
    public class Item { public string Nome, Valor; public Color Cor; }
    public readonly List<Item> Itens = new List<Item>();
    public Destaques() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
    public void Por(string nome, string valor) { Por(nome, valor, Tema.Tinta); }
    public void Por(string nome, string valor, Color cor) { Itens.Add(new Item { Nome = nome, Valor = valor, Cor = cor }); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; float f = g.DpiX / 96f; g.Clear(BackColor);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        if (Itens.Count == 0) return;
        float w = (Width - 8 * f * (Itens.Count - 1)) / Itens.Count;
        using (var peq = new Font(Font.FontFamily, 8.25f)) using (var gr = new Font("Segoe UI Semibold", 13f)) using (var t2 = new SolidBrush(Tema.Tinta2)) using (var corte = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
            for (int i = 0; i < Itens.Count; i++)
            {
                float x = i * (w + 8 * f);
                g.FillRectangle(Brushes.White, x, 0, w, Height);
                g.DrawString(Itens[i].Nome, peq, t2, new RectangleF(x + 6 * f, 5 * f, w - 8 * f, 18 * f), corte);
                using (var b = new SolidBrush(Itens[i].Cor)) g.DrawString(Itens[i].Valor, gr, b, new RectangleF(x + 5 * f, 21 * f, w - 8 * f, 28 * f), corte);
            }
    }
}

// Um arquivo da pasta historico (unidade ou disco) com as leituras.
class Fonte
{
    public string Nome = "", Arquivo = "", Tipo = "", Situacao = "", Texto = "";
    public bool Unidade;
    public List<KeyValuePair<DateTime, long[]>> Linhas = new List<KeyValuePair<DateTime, long[]>>();
    public override string ToString() { return Nome; }

    public static List<Fonte> Da(string pasta)
    {
        var r = new List<Fonte>(); string h = Path.Combine(pasta, "historico");
        if (!Directory.Exists(h)) return r;
        var discos = Discos(Path.Combine(pasta, "saude-disco.txt"));
        var arqs = Directory.GetFiles(h, "*.csv"); Array.Sort(arqs, StringComparer.OrdinalIgnoreCase);
        foreach (var a in arqs)
        {
            var o = new Fonte { Arquivo = a }; string n = Path.GetFileNameWithoutExtension(a);
            string[] lin;
            try { lin = LerLinhas(a); } catch (IOException) { continue; }
            if (lin.Length == 0) continue;
            if (lin[0] == "data;total;livre" && n.StartsWith("espaco_"))
            {
                int p = n.LastIndexOf('_'); if (p < 8) continue;
                string maq = n.Substring(7, p - 7);
                o.Unidade = true; o.Nome = "Espaço: unidade " + n.Substring(p + 1) + ":" + (string.Equals(maq, Environment.MachineName, StringComparison.OrdinalIgnoreCase) ? "" : " (" + maq + ")");
            }
            else if (lin[0].StartsWith("data;horas;"))
            {
                o.Nome = "Saúde: " + n.Replace('_', ' ');
                string[] d; if (discos.TryGetValue(n, out d)) { o.Nome = "Saúde: " + d[0] + (d[1] == "" ? "" : " (" + d[1] + ")"); o.Tipo = d[2]; o.Situacao = d[3]; o.Texto = d[4]; }
            }
            else continue;
            int cols = o.Unidade ? 2 : 9;
            for (int i = 1; i < lin.Length; i++)
            {
                var c = lin[i].Split(';'); DateTime q; if (c.Length < cols + 1 || !DateTime.TryParseExact(c[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out q)) continue;
                var v = new long[cols]; bool ok = true; for (int k = 0; k < cols; k++) ok &= long.TryParse(c[k + 1], out v[k]);
                if (ok && !(o.Unidade && v[0] <= 0)) o.Linhas.Add(new KeyValuePair<DateTime, long[]>(q, v));
            }
            if (o.Linhas.Count == 0) continue;
            o.Linhas.Sort((x, y) => x.Key.CompareTo(y.Key));
            r.Add(o);
        }
        r.Sort((x, y) => x.Unidade != y.Unidade ? (x.Unidade ? -1 : 1) : string.Compare(x.Nome, y.Nome, StringComparison.OrdinalIgnoreCase));
        return r;
    }

    // a leitura automatica pode estar gravando: abre sem travar ninguem
    static string[] LerLinhas(string a)
    {
        using (var s = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(s, Encoding.UTF8))
            return r.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
    }

    // situacao de hoje, do saude-disco.txt: nome do historico -> modelo, letras, tipo, situacao, mensagem
    static Dictionary<string, string[]> Discos(string txt)
    {
        var r = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(txt)) return r;
        try
        {
            foreach (var l in LerLinhas(txt))
            {
                if (l.Length < 358 || l[0] != 'D') continue;
                string m = l.Substring(4, 40).Trim(), s = l.Substring(44, 30).Trim(); var b = new StringBuilder();
                foreach (char c in m + "_" + s) b.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
                r[b.ToString()] = new[] { m, l.Substring(74, 20).Trim(), l.Substring(94, 4).Trim(), l.Substring(1, 1), l.Substring(158, 200).Trim() };
            }
        }
        catch (IOException) { }
        return r;
    }

    // 120 dias inventados, para mostrar os graficos antes de haver historico
    public static List<Fonte> Exemplo()
    {
        const long GB = 1073741824; var r = new List<Fonte>(); var z = new Random(7); DateTime fim = DateTime.Today.AddHours(8);
        var u = new Fonte { Nome = "Espaço: unidade C: (exemplo)", Unidade = true }; double usado = 268 * GB;
        var hd = new Fonte { Nome = "Saúde: HD com setores ruins (exemplo)", Tipo = "HD", Situacao = "R", Texto = "Setores realocados aumentaram nos últimos 30 dias. Faça backup e troque o disco." };
        var ssd = new Fonte { Nome = "Saúde: SSD (exemplo)", Tipo = "SSD", Situacao = "O", Texto = "Nenhum sinal de problema nos indicadores lidos." };
        for (int i = 120; i >= 0; i--)
            for (int h = 0; h < 24; h += 6)
            {
                DateTime q = fim.AddDays(-i).AddHours(h - 18);
                usado += (0.15 + z.NextDouble() * 0.5) * GB; if (i == 45 && h == 12) usado -= 38 * GB;
                u.Linhas.Add(new KeyValuePair<DateTime, long[]>(q, new[] { 480 * GB, 480 * GB - (long)usado }));
                long ruins = i > 60 ? 0 : (60 - i) / 6 * 8, t = 38 + (h >= 12 ? 5 : 0) + z.Next(4) + (120 - i) / 15;
                hd.Linhas.Add(new KeyValuePair<DateTime, long[]>(q, new long[] { 21000 + (120 - i) * 24 + h, t, -1, ruins, ruins / 4, 0, 0, 0, -1 }));
                ssd.Linhas.Add(new KeyValuePair<DateTime, long[]>(q, new long[] { 5000 + (120 - i) * 24 + h, 33 + z.Next(6), 96 - (120 - i) / 40, 0, -1, -1, 0, 0, -1 }));
            }
        r.Add(u); r.Add(hd); r.Add(ssd); return r;
    }
}

class Estatisticas : UserControl
{
    readonly ComboBox cbFonte = new ComboBox(), cbPeriodo = new ComboBox();
    readonly CheckBox ckExemplo = new CheckBox();
    readonly Button btAtualizar = new Button(), btPlanilha = new Button();
    readonly Destaques nums = new Destaques();
    readonly Label lbTexto = new Label();
    readonly TableLayoutPanel quadros = new TableLayoutPanel();
    string pasta = ""; bool montando;
    static readonly int[] Dias = { 7, 30, 90, 365, 0 };

    public Estatisticas()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f); AutoScaleMode = AutoScaleMode.Inherit;
        Size = new Size(688, 624);
        cbFonte.DropDownStyle = cbPeriodo.DropDownStyle = ComboBoxStyle.DropDownList;
        cbFonte.SetBounds(10, 12, 330, 23); cbFonte.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right; cbFonte.AccessibleName = "Unidade ou disco";
        cbPeriodo.SetBounds(348, 12, 120, 23); cbPeriodo.Anchor = AnchorStyles.Top | AnchorStyles.Right; cbPeriodo.AccessibleName = "Período";
        cbPeriodo.Items.AddRange(new object[] { "Últimos 7 dias", "Últimos 30 dias", "Últimos 90 dias", "Último ano", "Tudo" }); cbPeriodo.SelectedIndex = 1;
        btAtualizar.Text = "&Atualizar"; btAtualizar.SetBounds(476, 11, 90, 25); btPlanilha.Text = "Abrir &planilha"; btPlanilha.SetBounds(574, 11, 104, 25);
        btAtualizar.Anchor = btPlanilha.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        ckExemplo.Text = "Mostrar um &exemplo com dados fictícios"; ckExemplo.Location = new Point(12, 42); ckExemplo.AutoSize = true;
        nums.SetBounds(10, 68, 668, 54); nums.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        lbTexto.SetBounds(10, 128, 668, 34); lbTexto.Anchor = nums.Anchor; lbTexto.UseMnemonic = false; lbTexto.AutoEllipsis = true;
        quadros.SetBounds(10, 166, 668, 450); quadros.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom; quadros.ColumnCount = 1;
        Controls.AddRange(new Control[] { cbFonte, cbPeriodo, btAtualizar, btPlanilha, ckExemplo, nums, lbTexto, quadros });
        ResumeLayout(false);
        cbFonte.SelectedIndexChanged += delegate { if (!montando) Mostrar(); };
        cbPeriodo.SelectedIndexChanged += delegate { if (!montando) Mostrar(); };
        ckExemplo.CheckedChanged += delegate { Carregar(pasta); };
        btAtualizar.Click += delegate { Carregar(pasta); };
        btPlanilha.Click += delegate { Planilha(); };
    }

    public void Carregar(string p)
    {
        pasta = p; string antes = cbFonte.Text, erro = "";
        List<Fonte> l;
        try { l = ckExemplo.Checked ? Fonte.Exemplo() : p == "" ? new List<Fonte>() : Fonte.Da(p); }
        catch (Exception ex) { l = new List<Fonte>(); erro = ex.Message.Trim(); }
        montando = true;
        cbFonte.Items.Clear(); foreach (var f in l) cbFonte.Items.Add(f);
        int i = cbFonte.FindStringExact(antes); if (l.Count > 0) cbFonte.SelectedIndex = Math.Max(0, i);
        montando = false;
        Mostrar();
        if (erro != "") lbTexto.Text = "Não foi possível ler as informações: " + erro;
    }

    void Mostrar()
    {
        var f = cbFonte.SelectedItem as Fonte;
        cbFonte.Enabled = cbPeriodo.Enabled = f != null; btPlanilha.Enabled = f != null && f.Arquivo != "";
        nums.Itens.Clear(); lbTexto.ForeColor = Tema.Tinta; var g = new List<Grafico>();
        if (f == null) lbTexto.Text = "Ainda não há leituras nesta pasta. Execute \"Ler os discos agora\" na aba Configuração ou marque o exemplo acima.";
        else if (f.Unidade) Espaco_(f, g); else Saude(f, g);
        if (ckExemplo.Checked) lbTexto.Text = "DADOS FICTÍCIOS. " + lbTexto.Text;
        quadros.SuspendLayout();
        while (quadros.Controls.Count > 0) quadros.Controls[0].Dispose();
        quadros.RowStyles.Clear(); quadros.RowCount = g.Count;
        for (int i = 0; i < g.Count; i++)
        {
            if (ckExemplo.Checked) g[i].Titulo += " - dados fictícios";
            g[i].Dock = DockStyle.Fill; g[i].Margin = new Padding(0, 0, 0, 8);
            quadros.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / g.Count)); quadros.Controls.Add(g[i], 0, i);
        }
        quadros.ResumeLayout(); nums.Invalidate();
    }

    // periodo escolhido, contado da ultima leitura; acima de 7 dias, um ponto por dia
    bool Curto { get { return Dias[cbPeriodo.SelectedIndex] == 7; } }
    List<PontoG> Pontos(Fonte f, Func<long[], double> valor, bool maximo, bool porDia)
    {
        int d = Dias[cbPeriodo.SelectedIndex]; DateTime de = d == 0 ? DateTime.MinValue : f.Linhas[f.Linhas.Count - 1].Key.AddDays(-d); var r = new List<PontoG>();
        foreach (var l in f.Linhas)
        {
            double v = valor(l.Value); if (l.Key < de || v < 0) continue;
            if (porDia && r.Count > 0 && r[r.Count - 1].D.Date == l.Key.Date) { var u = r[r.Count - 1]; u.V = maximo ? Math.Max(u.V, v) : v; if (!maximo) u.D = l.Key; }
            else r.Add(new PontoG { D = l.Key, V = v });
        }
        return r;
    }

    void Espaco_(Fonte f, List<Grafico> g)
    {
        var ult = f.Linhas[f.Linhas.Count - 1]; const double GB = 1073741824;
        // mesma conta do relatorio e do arquivo de integracao
        var u = new Unidade { Total = ult.Value[0], Livre = ult.Value[1] };
        foreach (var l in f.Linhas) u.Hist.Add(new Ponto { Data = l.Key, Usado = l.Value[0] - l.Value[1] });
        global::Espaco.Calcular(u, ult.Key);
        nums.Por("Tamanho", Saida.Gb(u.Total));
        nums.Por("Usado (" + Math.Ceiling(100.0 * (u.Total - u.Livre) / u.Total).ToString("N0", Tema.Br) + "%)", Saida.Gb(u.Total - u.Livre));
        nums.Por("Livre", Saida.Tam(u.Livre) + (u.Critica ? " - CRÍTICO" : ""), u.Critica ? Tema.Critico : Tema.Tinta);
        nums.Por("Aumento por dia", u.PorDia < 0 ? "sem histórico" : u.PorDia == 0 ? "não aumenta" : Saida.Tam((long)u.PorDia));
        nums.Por("Dias até 1 GB livre", u.Dias < 0 ? "-" : u.Dias.ToString("N0", Tema.Br), u.Dias >= 0 && u.Dias <= 30 ? Tema.Alerta : Tema.Tinta);
        lbTexto.Text = u.Texto + " Última leitura: " + ult.Key.ToString("dd/MM/yyyy HH:mm") + ".";
        double tot = u.Total / GB; int casas = tot < 20 ? 1 : 0;
        g.Add(new Grafico { Titulo = "Espaço usado", Unidade = " GB", Casas = casas, Pts = Pontos(f, v => (v[0] - v[1]) / GB, false, !Curto), Limite = tot, NomeLimite = "Tamanho da unidade:", Hora = Curto });
        var dia = Pontos(f, v => (v[0] - v[1]) / GB, false, true); var dif = new List<PontoG>();
        for (int i = 1; i < dia.Count; i++) dif.Add(new PontoG { D = dia[i].D.Date, V = dia[i].V - dia[i - 1].V });
        g.Add(new Grafico { Titulo = "Variação do uso em relação ao dia anterior com leitura", Unidade = " GB", Casas = 1, Colunas = true, Pts = dif });
    }

    void Saude(Fonte f, List<Grafico> g)
    {
        var u = f.Linhas[f.Linhas.Count - 1]; var v = u.Value; bool nvme = f.Tipo == "NVME" || (v[3] < 0 && v[8] >= 0);
        string s = f.Situacao;
        nums.Por("Situação", s == "O" ? "Bom" : s == "A" ? "Atenção" : s == "R" ? "Ruim" : s == "N" ? "Não lido" : "sem leitura atual", s == "O" ? Tema.Bom : s == "A" ? Tema.Alerta : s == "R" ? Tema.Critico : Tema.Tinta2);
        nums.Por("Temperatura", v[1] < 0 ? "-" : v[1] + " °C");
        nums.Por("Tempo ligado", v[0] < 0 ? "-" : v[0].ToString("N0", Tema.Br) + " h");
        if (v[2] >= 0) nums.Por("Vida útil do SSD", v[2] + "%", v[2] <= 10 ? Tema.Critico : Tema.Tinta);
        Func<long[], double> ruins = x => nvme ? x[8] : x[3] < 0 && x[4] < 0 && x[5] < 0 ? -1 : Math.Max(0, x[3]) + Math.Max(0, x[4]) + Math.Max(0, x[5]);
        nums.Por(nvme ? "Erros de mídia" : "Setores com problema", ruins(v) < 0 ? "-" : ruins(v).ToString("N0", Tema.Br), ruins(v) > 0 && f.Tipo == "HD" ? Tema.Alerta : Tema.Tinta);
        lbTexto.Text = (f.Texto == "" ? "" : f.Texto + " ") + "Última leitura: " + u.Key.ToString("dd/MM/yyyy HH:mm") + ".";
        var t = Pontos(f, x => x[1], true, !Curto);
        g.Add(new Grafico { Titulo = Curto ? "Temperatura" : "Temperatura (maior do dia)", Unidade = " °C", Pts = t, Limite = f.Tipo == "" ? double.NaN : f.Tipo == "HD" ? 55 : 70, NomeLimite = "Atenção a partir de", Hora = Curto, MinMax = 40 });
        var r = Pontos(f, ruins, true, !Curto);
        if (r.Count > 0) g.Add(new Grafico { Titulo = nvme ? "Erros de mídia" : "Setores com problema (realocados, pendentes e incorrigíveis)", Pts = r, MinMax = 4, Hora = Curto });
        var vida = Pontos(f, x => x[2], false, !Curto);
        if (vida.Count > 0) g.Add(new Grafico { Titulo = "Vida útil restante do SSD", Unidade = "%", Pts = vida, Teto = 100, MinMax = 100, Hora = Curto });
    }

    // abre uma copia: o Excel trava o arquivo aberto e a leitura automatica nao conseguiria gravar
    void Planilha()
    {
        var f = cbFonte.SelectedItem as Fonte; if (f == null || f.Arquivo == "") return;
        try
        {
            string d = Path.Combine(Path.GetTempPath(), "SaudeDisco-planilhas"); Directory.CreateDirectory(d);
            string c = Path.Combine(d, Path.GetFileNameWithoutExtension(f.Arquivo) + "_" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".csv"); File.Copy(f.Arquivo, c);
            Process.Start(new ProcessStartInfo(c) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "SaudeDisco", MessageBoxButtons.OK, MessageBoxIcon.Information); }
    }
}
