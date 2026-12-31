// SaudeDisco - le a saude dos discos direto do hardware (SMART / NVMe), sem software de terceiros.
// Compila com o csc.exe que vem no Windows (.NET Framework 4, C# 5): ver compilar.cmd.
// SOMENTE LEITURA: os unicos comandos enviados ao disco sao IDENTIFY (EC), SMART READ DATA (B0/D0),
// SMART READ THRESHOLDS (B0/D1) e o log de saude do NVMe (02h). Na controladora RAID, so consultas (classe Lsi).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

enum Situacao { Ok = 0, NaoLido = 1, Atencao = 2, Ruim = 3, Virtual = 4 }

class Atributo { public int Id, Atual, Pior, Limite; public bool PreFalha; public long Bruto; public byte[] B = new byte[6]; }

// Unidade (C:, D:...) do disco; Total = -1 quando o Windows nao informa (bloqueada ou sem formatacao)
class Unidade
{
    public string Letra = "", Nome = ""; public long Total = -1, Livre = -1;
    public bool Fixa = true, Critica;
    public double PorDia = -1;            // aumento do uso em bytes por dia; 0 = nao aumenta; -1 = historico insuficiente
    public int Dias = -1, DiasHist;       // dias ate restar 1 GB (-1 = sem estimativa); dias de historico
    public List<Ponto> Hist = new List<Ponto>();
    public string Texto = "";
}
class Ponto { public DateTime Data; public double Usado; }

class Disco
{
    public int Numero = -1;               // -1 = disco atras do RAID, sem PhysicalDrive proprio
    public string Modelo = "", Serie = "", Firmware = "", Letras = "", Ligacao = "", Caminho = "";
    public int BusType, PortaScsi = -1, Baia = -1;
    public bool Volume;                   // volume RAID cujos discos fisicos foram lidos pela controladora
    public long Bytes;
    public bool Ssd, Nvme, Lido;
    public int Temp = -1, Vida = -1, Reserva = -1;
    public long Horas = -1, Ciclos = -1, Realoc = -1, Pend = -1, Incor = -1, Relatados = -1, Crc = -1, Midia = -1, GravadoGB = -1, Quedas = -1;
    public int AlertaNvme, LimiteReserva;
    public List<Unidade> Unidades = new List<Unidade>();
    public List<Atributo> Atr = new List<Atributo>();
    public Situacao Sit = Situacao.Ok;
    public List<string> Msg = new List<string>();
    public List<string> Diag = new List<string>();
    public void Nota(Situacao s, string m) { if (s > Sit) Sit = s; Msg.Add(m); }
}

static class Win
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string n, uint acesso, uint comp, IntPtr s, uint disp, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle h, uint c, byte[] i, int il, byte[] o, int ol, out int r, IntPtr v);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CancelIoEx(SafeFileHandle h, IntPtr o);
    public static void Cancelar(SafeFileHandle h) { CancelIoEx(h, IntPtr.Zero); }

    public const uint RW = 0xC0000000;
    public static SafeFileHandle Abrir(string nome, uint acesso, out int erro)
    {
        var h = CreateFile(nome, acesso, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        erro = h.IsInvalid ? Marshal.GetLastWin32Error() : 0;
        return h;
    }
    public static bool Ioctl(SafeFileHandle h, uint c, byte[] i, byte[] o, out int ret, out int erro)
    {
        bool ok = DeviceIoControl(h, c, i, i == null ? 0 : i.Length, o, o.Length, out ret, IntPtr.Zero);
        erro = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }
}

static class Buf
{
    public static void P32(byte[] b, int o, int v) { BitConverter.GetBytes(v).CopyTo(b, o); }
    public static void P16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
    public static void Ptr(byte[] b, int o, int v) { if (IntPtr.Size == 8) BitConverter.GetBytes((long)v).CopyTo(b, o); else P32(b, o, v); }
    public static byte[] Parte(byte[] b, int o, int n) { var r = new byte[n]; Array.Copy(b, o, r, 0, n); return r; }
    public static bool Vazio(byte[] b) { foreach (var x in b) if (x != 0) return false; return true; }
    public static bool SomaOk(byte[] b) { int s = 0; for (int i = 0; i < 512; i++) s += b[i]; return (s & 255) == 0; }
}

// Um "caminho" manda um comando ATA de leitura de 512 bytes e devolve os dados.
delegate byte[] CmdAta(byte comando, byte feature, out string erro);

static class Leitor
{
    static readonly string[] Bus = { "?", "SCSI", "ATAPI", "ATA", "1394", "SSA", "Fibre", "USB", "RAID", "iSCSI", "SAS", "SATA", "SD", "MMC", "Virtual", "Virtual", "Storage Spaces", "NVMe" };

    public static List<Disco> Todos(List<string> geral)
    {
        var lista = new List<Disco>();
        var letras = Letras();
        for (int n = 0; n < 64; n++)
        {
            int e;
            using (var h = Win.Abrir(@"\\.\PhysicalDrive" + n, 0, out e))
            {
                if (h.IsInvalid) continue;
                var d = new Disco { Numero = n };
                Descrever(h, d);
                if (letras.ContainsKey(n)) { d.Letras = letras[n]; LerEspaco(d); }
                lista.Add(d);
            }
        }
        foreach (var d in lista) if (!Virtual.Marcar(d)) Ler(d);
        Csmi(lista, geral);
        MegaRaid(lista, geral);
        foreach (var d in lista)
            if (!d.Lido && !d.Volume && d.Sit != Situacao.Virtual) Avaliador.MarcarNaoLido(d);
        return lista;
    }

    static Dictionary<int, string> Letras()
    {
        var r = new Dictionary<int, string>();
        for (char c = 'A'; c <= 'Z'; c++)
        {
            int e, ret;
            if (new DriveInfo(c.ToString()).DriveType == DriveType.Network) continue;
            using (var h = Win.Abrir(@"\\.\" + c + ":", 0, out e))
            {
                if (h.IsInvalid) continue;
                var o = new byte[12];
                if (!Win.Ioctl(h, 0x2D1080, null, o, out ret, out e)) continue;   // GET_DEVICE_NUMBER
                if (BitConverter.ToInt32(o, 0) != 7) continue;                    // 7 = disco
                int n = BitConverter.ToInt32(o, 4);
                r[n] = (r.ContainsKey(n) ? r[n] + " " : "") + c + ":";
            }
        }
        return r;
    }

    static void LerEspaco(Disco d)
    {
        foreach (string l in d.Letras.Split(new[] { (char)32 }, StringSplitOptions.RemoveEmptyEntries))
        {
            var u = new Unidade { Letra = l };
            try
            {
                var i = new DriveInfo(l);
                if (i.IsReady) { u.Total = i.TotalSize; u.Livre = i.TotalFreeSpace; u.Nome = i.VolumeLabel; }
                u.Fixa = i.DriveType == DriveType.Fixed;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            d.Unidades.Add(u);
        }
    }

    static string Txt(byte[] b, int o)
    {
        if (o <= 0 || o >= b.Length) return "";
        int f = o; while (f < b.Length && b[f] != 0) f++;
        return Limpo(Encoding.ASCII.GetString(b, o, f - o));
    }
    static string Limpo(string s)
    {
        var r = new StringBuilder();
        foreach (char c in s) r.Append(c >= 32 && c < 127 ? c : ' ');
        return r.ToString().Trim();
    }

    static void Descrever(SafeFileHandle h, Disco d)
    {
        int ret, e;
        var o = new byte[1024];
        if (Win.Ioctl(h, 0x2D1400, new byte[12], o, out ret, out e))               // propriedades do dispositivo
        {
            d.Modelo = (Txt(o, BitConverter.ToInt32(o, 12)) + " " + Txt(o, BitConverter.ToInt32(o, 16))).Trim();
            d.Firmware = Txt(o, BitConverter.ToInt32(o, 20));
            d.Serie = Txt(o, BitConverter.ToInt32(o, 24));
            d.BusType = BitConverter.ToInt32(o, 28);
            d.Ligacao = d.BusType >= 0 && d.BusType < Bus.Length ? Bus[d.BusType] : "?";
        }
        var g = new byte[256];
        if (Win.Ioctl(h, 0x700A0, null, g, out ret, out e)) d.Bytes = BitConverter.ToInt64(g, 24);
        var s = new byte[8];
        if (Win.Ioctl(h, 0x41018, null, s, out ret, out e)) d.PortaScsi = s[4];    // GET_ADDRESS
    }

    static void Ler(Disco d)
    {
        int e;
        // O NVMe pode aceitar a consulta sem acesso de gravacao; os comandos ATA/SCSI exigem administrador.
        using (var h = Win.Abrir(@"\\.\PhysicalDrive" + d.Numero, Win.RW, out e))
        {
            if (h.IsInvalid)
            {
                d.Diag.Add("Abrir com acesso direto: erro " + e + (e == 5 ? " (falta administrador)" : ""));
                using (var h0 = Win.Abrir(@"\\.\PhysicalDrive" + d.Numero, 0, out e))
                    if (!h0.IsInvalid) LerNvme(h0, d);
                return;
            }
            if (d.BusType == 16) { d.Diag.Add("Disco virtual: nao tem SMART proprio"); return; }
            if (d.BusType != 7 && LerNvme(h, d)) return;
            if (d.BusType == 17) return;

            CmdAta smart = delegate(byte c, byte f, out string er) { return SmartRcv(h, d.Numero, c, f, out er); };
            CmdAta pass = delegate(byte c, byte f, out string er) { return AtaPass(h, c, f, out er); };
            CmdAta sat16 = delegate(byte c, byte f, out string er) { return Sat(h, true, c, f, out er); };
            CmdAta sat12 = delegate(byte c, byte f, out string er) { return Sat(h, false, c, f, out er); };
            if (d.BusType == 7)
            {
                if (LerAta(d, "USB (SAT 16)", sat16)) return;
                if (LerAta(d, "USB (SAT 12)", sat12)) return;
                LerAta(d, "ATA direto", pass);
            }
            else
            {
                if (LerAta(d, "ATA direto", pass)) return;
                if (LerAta(d, "SMART do Windows", smart)) return;
                LerAta(d, "SCSI (SAT 16)", sat16);
            }
        }
    }

    // ---------------- NVMe ----------------
    static bool LerNvme(SafeFileHandle h, Disco d)
    {
        foreach (int prop in new[] { 50, 49 })
        {
            var b = new byte[560];
            Buf.P32(b, 0, prop); Buf.P32(b, 8, 3); Buf.P32(b, 12, 2); Buf.P32(b, 16, 2); Buf.P32(b, 24, 40); Buf.P32(b, 28, 512);
            var o = new byte[560]; int ret, e;
            if (!Win.Ioctl(h, 0x2D1400, b, o, out ret, out e)) { d.Diag.Add("NVMe (" + prop + "): erro " + e); continue; }
            var log = Buf.Parte(o, 48, 512);
            if (ret < 48 + 200 || Buf.Vazio(log)) { d.Diag.Add("NVMe (" + prop + "): resposta vazia"); continue; }
            Interpretar.Nvme(d, log);
            LerNvmeId(h, d);
            d.Caminho = "NVMe"; d.Diag.Add("NVMe (" + prop + "): lido"); d.Lido = true;
            return true;
        }
        return false;
    }

    // Identificacao do controlador: o Windows costuma devolver o EUI-64 no lugar do numero de serie do NVMe.
    static void LerNvmeId(SafeFileHandle h, Disco d)
    {
        foreach (int prop in new[] { 49, 50 })
        {
            var b = new byte[48 + 4096];
            Buf.P32(b, 0, prop); Buf.P32(b, 8, 3); Buf.P32(b, 12, 1); Buf.P32(b, 16, 1); Buf.P32(b, 24, 40); Buf.P32(b, 28, 4096);
            var o = new byte[b.Length]; int ret, e;
            if (!Win.Ioctl(h, 0x2D1400, b, o, out ret, out e)) { d.Diag.Add("Identificação NVMe (" + prop + "): erro " + e); continue; }
            if (ret >= 48 + 72 && Interpretar.NvmeId(d, Buf.Parte(o, 48, 4096))) { d.Diag.Add("Identificação NVMe (" + prop + "): lida"); return; }
            d.Diag.Add("Identificação NVMe (" + prop + "): sem número de série");
        }
    }

    // ---------------- ATA ----------------
    public static bool LerAta(Disco d, string nome, CmdAta cmd)
    {
        string er;
        var id = cmd(0xEC, 0, out er);
        if (id == null) { d.Diag.Add(nome + ": IDENTIFY " + er); return false; }
        if (Buf.Vazio(id) || (id[1] & 0x80) != 0) { d.Diag.Add(nome + ": IDENTIFY sem dados validos"); return false; }
        var s = cmd(0xB0, 0xD0, out er);
        if (s == null)
        {
            bool desligado = (id[170] & 1) == 0;
            d.Diag.Add(nome + ": SMART " + er + (desligado ? " (o disco informa SMART desligado)" : ""));
            return false;
        }
        var lim = cmd(0xB0, 0xD1, out er);
        if (lim == null) d.Diag.Add(nome + ": limites " + er);
        else if (!Buf.SomaOk(lim)) { d.Diag.Add(nome + ": limites com soma de verificacao errada, ignorados"); lim = null; }
        if (!Buf.SomaOk(s)) { d.Diag.Add(nome + ": SMART com soma de verificacao errada, descartado"); return false; }
        if (!Interpretar.Smart(d, id, s, lim)) { d.Diag.Add(nome + ": SMART sem atributos"); return false; }
        d.Caminho = nome; d.Diag.Add(nome + ": lido"); d.Lido = true;
        return true;
    }

    // registrador: SMART exige a assinatura 4F/C2
    static byte Mid(byte c) { return (byte)(c == 0xB0 ? 0x4F : 0); }
    static byte High(byte c) { return (byte)(c == 0xB0 ? 0xC2 : 0); }

    static byte[] SmartRcv(SafeFileHandle h, int disco, byte c, byte f, out string er)
    {
        var b = new byte[33];
        Buf.P32(b, 0, 512); b[4] = f; b[5] = 1; b[6] = 1; b[7] = Mid(c); b[8] = High(c); b[9] = 0xA0; b[10] = c; b[12] = (byte)disco;
        var o = new byte[528]; int ret, e;
        if (!Win.Ioctl(h, 0x7C088, b, o, out ret, out e)) { er = "erro " + e; return null; }
        if (o[4] != 0) { er = "erro do driver " + o[4]; return null; }
        er = ""; return Buf.Parte(o, 16, 512);
    }

    static byte[] AtaPass(SafeFileHandle h, byte c, byte f, out string er)
    {
        bool x64 = IntPtr.Size == 8;
        int tam = x64 ? 48 : 40, reg = x64 ? 40 : 32;
        var b = new byte[tam + 512];
        Buf.P16(b, 0, tam); Buf.P16(b, 2, 3);                    // DRDY + DATA_IN
        Buf.P32(b, 8, 512); Buf.P32(b, 12, 10); Buf.Ptr(b, x64 ? 24 : 20, tam);
        b[reg] = f; b[reg + 1] = 1; b[reg + 2] = 1; b[reg + 3] = Mid(c); b[reg + 4] = High(c); b[reg + 5] = 0xA0; b[reg + 6] = c;
        var o = new byte[tam + 512]; int ret, e;
        if (!Win.Ioctl(h, 0x4D02C, b, o, out ret, out e)) { er = "erro " + e; return null; }
        if ((o[reg + 6] & 1) != 0) { er = "recusado pelo disco"; return null; }
        if (ret < tam + 512) { er = "resposta incompleta"; return null; }
        er = ""; return Buf.Parte(o, tam, 512);
    }

    static byte[] Sat(SafeFileHandle h, bool cdb16, byte c, byte f, out string er)
    {
        bool x64 = IntPtr.Size == 8;
        int tam = x64 ? 56 : 44, cdb = x64 ? 36 : 28;
        const int sense = 64, dados = 96;
        var b = new byte[dados + 512];
        Buf.P16(b, 0, tam); b[6] = (byte)(cdb16 ? 16 : 12); b[7] = 32; b[8] = 1;   // 1 = leitura
        Buf.P32(b, 12, 512); Buf.P32(b, 16, 10); Buf.Ptr(b, x64 ? 24 : 20, dados); Buf.P32(b, x64 ? 32 : 24, sense);
        if (cdb16)
        {
            b[cdb] = 0x85; b[cdb + 1] = 0x08; b[cdb + 2] = 0x0E; b[cdb + 4] = f; b[cdb + 6] = 1; b[cdb + 8] = 1;
            b[cdb + 10] = Mid(c); b[cdb + 12] = High(c); b[cdb + 13] = 0xA0; b[cdb + 14] = c;
        }
        else
        {
            b[cdb] = 0xA1; b[cdb + 1] = 0x08; b[cdb + 2] = 0x0E; b[cdb + 3] = f; b[cdb + 4] = 1; b[cdb + 5] = 1;
            b[cdb + 6] = Mid(c); b[cdb + 7] = High(c); b[cdb + 8] = 0xA0; b[cdb + 9] = c;
        }
        var o = new byte[dados + 512]; int ret, e;
        if (!Win.Ioctl(h, 0x4D004, b, o, out ret, out e)) { er = "erro " + e; return null; }
        if (o[2] != 0) { er = "recusado pelo adaptador (status " + o[2] + ")"; return null; }
        er = ""; return Buf.Parte(o, dados, 512);
    }

    // ---------------- RAID pelo driver (CSMI, ex.: Intel RST) ----------------
    static byte[] CsmiBuf(int total, int codigo)
    {
        var b = new byte[total];
        Buf.P32(b, 0, 28); Encoding.ASCII.GetBytes("CSMISAS").CopyTo(b, 4);
        Buf.P32(b, 12, 60); Buf.P32(b, 16, codigo); Buf.P32(b, 24, total - 28);
        return b;
    }

    static void Csmi(List<Disco> lista, List<string> geral)
    {
        for (int p = 0; p < 16; p++)
        {
            int e, ret;
            using (var h = Win.Abrir(@"\\.\Scsi" + p + ":", Win.RW, out e))
            {
                if (h.IsInvalid) { if (e != 2) geral.Add("Porta Scsi" + p + ": abrir, erro " + e + (e == 5 ? " (falta administrador)" : "")); continue; }
                var b = CsmiBuf(28 + 2052, 20);                                    // GET_PHY_INFO
                var o = new byte[b.Length];
                if (!Win.Ioctl(h, 0x4D008, b, o, out ret, out e)) { geral.Add("Porta Scsi" + p + ": sem CSMI (erro " + e + ")"); continue; }
                int rc = BitConverter.ToInt32(o, 20);
                if (rc != 0) { geral.Add("Porta Scsi" + p + ": CSMI recusado (" + rc + ")"); continue; }
                int nphy = Math.Min((int)o[28], 32);
                geral.Add("Porta Scsi" + p + ": CSMI ok, " + nphy + " conexoes");
                for (int i = 0; i < nphy; i++)
                {
                    int x = 32 + i * 64;
                    if (o[x + 36] == 0) continue;                                  // nada ligado nesta conexao
                    byte phy = o[x + 20], porta = o[x + 28];
                    var sas = Buf.Parte(o, x + 36 + 12, 8);
                    CmdAta cmd = delegate(byte c, byte f, out string er) { return CsmiAta(h, phy, porta, sas, c, f, out er); };
                    var d = new Disco { Ligacao = "RAID" };
                    string nome = "RAID CSMI (Scsi" + p + ", conexao " + i + ")";
                    if (!LerAta(d, nome, cmd)) { foreach (var m in d.Diag) geral.Add(m); continue; }
                    Disco igual = null;
                    foreach (var k in lista) if (d.Serie != "" && k.Serie == d.Serie) igual = k;
                    if (igual == null) { geral.Add(nome + ": " + d.Modelo + " lido"); lista.Add(d); }
                    else if (!igual.Lido)
                    {
                        d.Numero = igual.Numero; d.Letras = igual.Letras; d.Unidades = igual.Unidades; d.BusType = igual.BusType; d.Bytes = igual.Bytes;
                        d.Diag.InsertRange(0, igual.Diag);
                        lista[lista.IndexOf(igual)] = d;
                    }
                }
            }
        }
    }

    // So nas portas com volume RAID/SAS/SCSI que ainda nao foi lido: nos outros computadores nada e enviado.
    static void MegaRaid(List<Disco> lista, List<string> geral)
    {
        var portas = new List<int>();
        foreach (var d in lista)
            if (!d.Lido && d.Sit != Situacao.Virtual && d.PortaScsi >= 0 && (d.BusType == 8 || d.BusType == 10 || d.BusType == 1) && !portas.Contains(d.PortaScsi)) portas.Add(d.PortaScsi);
        foreach (int p in portas)
        {
            int e;
            using (var h = Win.Abrir(@"\\.\Scsi" + p + ":", Win.RW, out e))
            {
                if (h.IsInvalid) { geral.Add("Porta Scsi" + p + ": MegaRAID/PERC, abrir, erro " + e); continue; }
                Lsi.Ler(Lsi.ComPrazo(delegate(byte[] b, out int ret, out string er)
                {
                    var o = new byte[b.Length]; int k;
                    if (!Win.Ioctl(h, 0x4D008, b, o, out ret, out k)) { er = "erro " + k; return null; }
                    er = ""; return o;
                }, Lsi.PrazoPrograma, delegate { Win.Cancelar(h); }), p, lista, geral);
            }
        }
    }

    static byte[] CsmiAta(SafeFileHandle h, byte phy, byte porta, byte[] sas, byte c, byte f, out string er)
    {
        const int dados = 28 + 44 + 92;
        var b = CsmiBuf(dados + 512, 25);                                          // STP_PASSTHRU
        b[28] = phy; b[29] = porta; sas.CopyTo(b, 32);
        int fis = 44;
        b[fis] = 0x27; b[fis + 1] = 0x80; b[fis + 2] = c; b[fis + 3] = f; b[fis + 4] = 1; b[fis + 5] = Mid(c); b[fis + 6] = High(c);
        b[fis + 7] = 0xA0; b[fis + 12] = 1;
        Buf.P32(b, 64, 0x11); Buf.P32(b, 68, 512);                                 // leitura, PIO
        var o = new byte[b.Length]; int ret, e;
        if (!Win.Ioctl(h, 0x4D008, b, o, out ret, out e)) { er = "erro " + e; return null; }
        int rc = BitConverter.ToInt32(o, 20);
        if (rc != 0) { er = "recusado pelo driver (" + rc + ")"; return null; }
        if (o[72] != 0) { er = "conexao recusada (" + o[72] + ")"; return null; }
        er = ""; return Buf.Parte(o, dados, 512);
    }
}

// RAID de servidor com chip LSI/Broadcom MegaRAID (Dell PERC, Lenovo, Intel): o driver da controladora repassa consultas
// aos discos fisicos. Protocolo igual ao do CrystalDiskInfo; campos conforme o megaraid_sas.h do Linux.
// So consulta: lista de discos, dados do disco, lista de volumes e os mesmos comandos ATA de leitura.
static class Lsi
{
    public delegate byte[] Porta(byte[] pedido, out int ret, out string er);
    const int Dados = 188;                                     // 28 do SRB_IO_CONTROL + quadro + sense
    const int PrazoControladora = 10;                          // segundos, informado em cada pedido
    public const int PrazoPrograma = 15000;                    // milissegundos, contado aqui caso a controladora ignore o dela

    // Pedido em outra linha de execucao: sem resposta no prazo, desiste dele e nao manda mais nenhum a esta porta.
    public static Porta ComPrazo(Porta p, int prazo, Action cancelar)
    {
        bool parada = false;
        return delegate(byte[] b, out int ret, out string er)
        {
            ret = 0;
            if (parada) { er = "a controladora ficou sem resposta por " + prazo / 1000 + " segundos, pedidos interrompidos"; return null; }
            byte[] o = null; int n = 0; string m = "";
            var t = new Thread(delegate()
            {
                int n1; string m1; byte[] o1;
                try { o1 = p(b, out n1, out m1); } catch (Exception ex) { o1 = null; n1 = 0; m1 = ex.Message; }
                o = o1; n = n1; m = m1;
            });
            t.IsBackground = true;
            t.Start();
            if (!t.Join(prazo))
            {
                parada = true;
                var c = new Thread(delegate() { cancelar(); });    // o cancelamento tambem pode ficar preso no driver
                c.IsBackground = true; c.Start(); c.Join(2000);
                er = "sem resposta em " + prazo / 1000 + " segundos, leitura interrompida"; return null;
            }
            ret = n; er = m; return o;
        };
    }

    static byte[] Quadro(int n)
    {
        var b = new byte[Dados + 4096];
        Buf.P32(b, 0, 28); Encoding.ASCII.GetBytes("LSILOGIC").CopyTo(b, 4); Buf.P32(b, 12, PrazoControladora); Buf.P32(b, 24, Dados + n);
        Buf.P16(b, 46, PrazoControladora);
        return b;
    }
    static byte[] Enviar(Porta p, byte[] b, int minimo, out string er)
    {
        int ret;
        var o = p(b, out ret, out er);
        if (o == null) return null;
        if (ret < 28 + 40) { er = "resposta incompleta"; return null; }
        if (o[30] != 0) { er = "recusado pela controladora (" + o[30].ToString("X2") + (o[31] != 0 && b[28] == 4 ? ", disco " + o[31].ToString("X2") : "") + ")"; return null; }
        if (ret < Dados + minimo) { er = "resposta incompleta"; return null; }
        er = ""; return Buf.Parte(o, Dados, Math.Min(ret, o.Length) - Dados);
    }
    // consulta a propria controladora
    static byte[] Consulta(Porta p, int codigo, int disco, int n, int minimo, out string er)
    {
        byte[] r = null; er = "";
        foreach (int sentido in new[] { 0, 0x10 })             // ha firmware que exige o sentido "leitura"
        {
            var b = Quadro(n);
            b[28] = 5; Buf.P16(b, 44, sentido); Buf.P32(b, 48, n); Buf.P32(b, 52, codigo); Buf.P16(b, 56, disco);
            r = Enviar(p, b, minimo, out er);
            if (r != null) break;
        }
        return r;
    }
    // comando ATA de leitura para um disco fisico
    static byte[] Ata(Porta p, int disco, byte c, byte f, out string er)
    {
        var b = Quadro(512);
        b[28] = 4; b[30] = 0xFF; b[32] = (byte)disco; b[34] = 12; Buf.P16(b, 44, 0x10); Buf.P32(b, 48, 512);
        const int x = 60;
        b[x] = 0xA1; b[x + 1] = 0x08; b[x + 2] = 0x0E; b[x + 3] = f; b[x + 4] = 1;
        if (c == 0xB0) { b[x + 6] = 0x4F; b[x + 7] = 0xC2; }
        b[x + 9] = c;
        var r = Enviar(p, b, 512, out er);
        return r == null ? null : Buf.Parte(r, 0, 512);
    }

    public static void Ler(Porta p, int porta, List<Disco> lista, List<string> geral)
    {
        string er, nomeP = "Porta Scsi" + porta;
        var l = Consulta(p, 0x02010000, 0, 1024, 8, out er);
        if (l != null && BitConverter.ToInt32(l, 0) > 1024) l = Consulta(p, 0x02010000, 0, 4096, 8, out er);
        if (l == null) { geral.Add(nomeP + ": sem MegaRAID/PERC (" + er + ")"); return; }
        int n = Math.Max(0, Math.Min(BitConverter.ToInt32(l, 4), (l.Length - 8) / 24)), lidos = 0, discos = 0;
        geral.Add(nomeP + ": MegaRAID/PERC ok, " + n + " dispositivos");
        for (int i = 0; i < n; i++)
        {
            int x = 8 + i * 24, id = BitConverter.ToUInt16(l, x);
            if (l[x + 6] != 0) continue;                       // gabinete, nao e disco
            discos++;
            var d = LerDisco(p, porta, id, l[x + 5]);
            if (d.Lido) lidos++;
            Disco igual = null;
            foreach (var k in lista) if (d.Serie != "" && k.Serie == d.Serie) igual = k;
            if (igual == null) lista.Add(d);
            else if (!igual.Lido && d.Lido)
            {
                d.Numero = igual.Numero; d.Letras = igual.Letras; d.Unidades = igual.Unidades; d.BusType = igual.BusType;
                d.Diag.InsertRange(0, igual.Diag);
                lista[lista.IndexOf(igual)] = d;
            }
        }
        if (discos == 0) return;

        // volumes: a saude esta nos discos fisicos; aqui vale o estado do conjunto
        int pior = -1;
        var v = Consulta(p, 0x03010000, 0, 1032, 8, out er);
        if (v == null) geral.Add(nomeP + ": estado do RAID, " + er);
        else
            for (int i = 0; i < Math.Min(BitConverter.ToInt32(v, 0), (v.Length - 8) / 16); i++)
            {
                int e = v[8 + i * 16 + 4];
                geral.Add(nomeP + ": volume " + v[8 + i * 16] + ", " + (e == 3 ? "ótimo" : e == 2 ? "degradado" : e == 1 ? "parcialmente degradado" : e == 0 ? "fora do ar" : "estado " + e));
                if (e <= 3 && (pior < 0 || e < pior)) pior = e;
            }
        foreach (var d in lista)
        {
            if (d.Lido || d.Numero < 0 || d.PortaScsi != porta || d.Volume) continue;
            if (pior >= 0 && pior < 3)
            {
                d.Volume = true;
                d.Nota(Situacao.Ruim, pior == 0 ? "RAID FORA DO AR: há disco com falha ou ausente." : "RAID DEGRADADO: há disco com falha, ausente ou em reconstrução. Confira os discos físicos e o backup.");
            }
            else if (lidos == discos)
            {
                d.Volume = true;
                d.Msg.Add("Volume RAID" + (pior == 3 ? " em estado ótimo" : " (estado do conjunto não informado)") + (discos == 1
                    ? ", com um disco físico só, mostrado à parte. Sem espelhamento: se ele falhar, os dados deste volume se perdem."
                    : ". A saúde está nos " + discos + " discos físicos, mostrados à parte."));
            }
        }
    }

    static string Ascii(byte[] b, int o, int n)
    {
        var s = new StringBuilder();
        for (int i = o; i < o + n; i++) s.Append(b[i] >= 32 && b[i] < 127 ? (char)b[i] : ' ');
        return s.ToString().Trim();
    }

    static Disco LerDisco(Porta p, int porta, int id, int baia)
    {
        string er, nome = "RAID MegaRAID/PERC (Scsi" + porta + ", disco " + id + ", baia " + baia + ")";
        var d = new Disco { Ligacao = "RAID", BusType = 8, Baia = baia, Modelo = "Disco da baia " + baia };
        bool sata = true;
        var i = Consulta(p, 0x02020000, id, 512, 512, out er);
        if (i == null || BitConverter.ToUInt16(i, 0) != id) { d.Diag.Add(nome + ": dados da controladora, " + (i == null ? er : "resposta de outro disco")); i = null; }
        else
        {
            d.Diag.Add(nome + ": dados da controladora lidos");
            string marca = Ascii(i, 4 + 8, 8);
            sata = marca == "ATA";                             // disco SAS nao recebe comando ATA
            d.Modelo = ((sata ? "" : marca + " ") + Ascii(i, 4 + 16, 16)).Trim();
            d.Firmware = Ascii(i, 4 + 32, 4);
            d.Serie = Ascii(i, 4 + 36, 20);
            d.Ssd = i[370] == 1;
            long blocos = BitConverter.ToInt64(i, 232);
            int bloco = BitConverter.ToUInt16(i, 404);
            if (blocos > 0 && blocos < 1L << 42) d.Bytes = blocos * (bloco == 4096 ? 4096 : 512);
        }
        if (id > 255) d.Diag.Add(nome + ": número acima de 255, SMART não consultado");
        else if (sata) Leitor.LerAta(d, nome, delegate(byte c, byte f, out string e) { return Ata(p, id, c, f, out e); });
        else d.Diag.Add(nome + ": disco SAS, sem atributos SMART");
        if (i == null) return d;

        if (!d.Lido)
        {
            d.Lido = true; d.Caminho = nome;
            d.Msg.Add("Lidos só os indicadores da controladora: estado, erros de mídia e aviso de falha.");
        }
        if (d.Temp < 0 && i[402] > 0 && i[402] < 120) d.Temp = i[402];
        d.Midia = BitConverter.ToUInt32(i, 168);
        long avisos = BitConverter.ToUInt32(i, 176);
        int estado = BitConverter.ToUInt16(i, 184);
        d.Diag.Add(nome + ": estado " + estado.ToString("X2") + ", erros de mídia " + d.Midia + ", outros erros " + BitConverter.ToUInt32(i, 172) + ", avisos de falha " + avisos);
        string onde = " (baia " + baia + ")";
        if (avisos > 0) d.Nota(Situacao.Ruim, "A controladora prevê falha deste disco" + onde + ". Troque o disco.");
        if (estado == 0x01 || estado == 0x10 || estado == 0x11) d.Nota(Situacao.Ruim, "Disco fora do RAID por falha" + onde + ". Troque o disco.");
        if (estado == 0x14 || estado == 0x20) d.Nota(Situacao.Atencao, "Disco em reconstrução ou cópia" + onde + ".");
        if (d.Midia > 0) d.Nota(Situacao.Atencao, "Erros de mídia registrados pela controladora: " + d.Midia + onde + ".");
        return d;
    }
}

static class Interpretar
{
    static string IdTxt(byte[] id, int palavra, int n)
    {
        var s = new StringBuilder();
        for (int i = 0; i < n; i++) { char c = (char)id[palavra * 2 + (i ^ 1)]; s.Append(c >= 32 && c < 127 ? c : ' '); }
        return s.ToString().Trim();
    }

    public static bool Smart(Disco d, byte[] id, byte[] s, byte[] lim)
    {
        var limites = new Dictionary<int, int>();
        if (lim != null) for (int i = 0; i < 30; i++) { int x = 2 + i * 12; if (lim[x] != 0) limites[lim[x]] = lim[x + 1]; }
        var lista = new List<Atributo>();
        for (int i = 0; i < 30; i++)
        {
            int x = 2 + i * 12;
            if (s[x] == 0) continue;
            var a = new Atributo { Id = s[x], PreFalha = (s[x + 1] & 1) != 0, Atual = s[x + 3], Pior = s[x + 4], Limite = -1 };
            Array.Copy(s, x + 5, a.B, 0, 6);
            for (int k = 5; k >= 0; k--) a.Bruto = a.Bruto * 256 + a.B[k];
            if (limites.ContainsKey(a.Id)) a.Limite = limites[a.Id];
            lista.Add(a);
        }
        if (lista.Count == 0) return false;
        d.Atr = lista;

        string m = IdTxt(id, 27, 40), sr = IdTxt(id, 10, 20), fw = IdTxt(id, 23, 8);
        if (m != "") d.Modelo = m;
        if (sr != "") d.Serie = sr;
        if (fw != "") d.Firmware = fw;
        if (d.Bytes == 0) d.Bytes = (long)(BitConverter.ToUInt64(id, 200) & 0xFFFFFFFFFFFF) * 512;
        int rot = BitConverter.ToUInt16(id, 434);
        string mu = d.Modelo.ToUpperInvariant();
        d.Ssd = rot == 1 || (rot == 0 && mu.Contains("SSD"));

        d.Realoc = Baixo(d, 5); d.Pend = Baixo(d, 197); d.Incor = Baixo(d, 198); d.Crc = Baixo(d, 199);
        d.Relatados = Baixo(d, 187); d.Horas = Baixo(d, 9); d.Ciclos = Baixo(d, 12);
        foreach (int t in new[] { 194, 190 })
        {
            var a = Um(d, t);
            if (a != null && d.Temp < 0 && a.B[0] > 0 && a.B[0] < 120) d.Temp = a.B[0];
        }
        if (d.Ssd) d.Vida = VidaSsd(d, mu);
        return true;
    }

    public static Atributo Um(Disco d, int id) { foreach (var a in d.Atr) if (a.Id == id) return a; return null; }
    static long Baixo(Disco d, int id) { var a = Um(d, id); return a == null ? -1 : a.Bruto & 0xFFFFFFFF; }

    // Vida restante do SSD SATA: cada fabricante usa um atributo. Fora da tabela = -1 (desconhecida).
    static int VidaSsd(Disco d, string m)
    {
        int id = 0;
        if (m.Contains("SAMSUNG")) id = 177;
        else if (m.StartsWith("CT") || m.Contains("CRUCIAL") || m.Contains("MICRON")) id = 202;
        else if (m.Contains("KINGSTON")) id = 231;
        else if (m.Contains("INTEL") || m.Contains("SOLIDIGM")) id = 233;
        // SK hynix de servidor (tambem os da Dell): modelos em que a base do smartmontools da o 245 como vida restante.
        else if (System.Text.RegularExpressions.Regex.IsMatch(m, "^(HFS(480|960|1T9|3T8)G3(H2X069N|[2E]FEH-)|SK HYNIX SE5110)")) id = 245;
        else if (m.StartsWith("WDC WDS") || m.StartsWith("WD ") || m.Contains("SANDISK"))
        {
            // Mesma regra do CrystalDiskInfo: % usado no 2o byte; so a linha SDSSDP/SDSSDRC usa centesimos nos 2 primeiros.
            // Modelos OEM e linhas antigas com outro significado ficam como desconhecidos.
            foreach (string x in new[] { "G1001", "1006", "G1012", "Z400S", "SSD P4", "U100", "U110", "I100", "I110", "PSSD", "SDLF1" }) if (m.Contains(x)) return -1;
            var w = Um(d, 230);
            if (w == null) return -1;
            int v = 100 - (m.Contains("SDSSDP") || m.Contains("SDSSDRC") ? (w.B[1] * 256 + w.B[0]) / 100 : w.B[1]);
            return v < 0 ? 0 : v;
        }
        var a = id == 0 ? null : Um(d, id);
        return a == null || a.Atual > 100 ? -1 : a.Atual;
    }

    static string Ascii(byte[] b, int o, int n)
    {
        var s = new StringBuilder();
        for (int i = 0; i < n; i++) s.Append(b[o + i] >= 32 && b[o + i] < 127 ? (char)b[o + i] : (char)32);
        return s.ToString().Trim();
    }
    public static bool NvmeId(Disco d, byte[] id)
    {
        string sr = Ascii(id, 4, 20), m = Ascii(id, 24, 40), fw = Ascii(id, 64, 8);
        if (sr == "") return false;
        d.Serie = sr;
        if (m != "") d.Modelo = m;
        if (fw != "") d.Firmware = fw;
        return true;
    }

    public static void Nvme(Disco d, byte[] l)
    {
        d.Nvme = true; d.Ssd = true;
        d.AlertaNvme = l[0];
        int k = BitConverter.ToUInt16(l, 1); if (k > 0) d.Temp = k - 273;
        d.Reserva = l[3]; d.LimiteReserva = l[4];
        d.Vida = Math.Max(0, 100 - l[5]);
        d.GravadoGB = (long)(BitConverter.ToUInt64(l, 48) * 512000.0 / 1073741824);   // GB de 1024, como o CrystalDiskInfo
        d.Ciclos = (long)BitConverter.ToUInt64(l, 112);
        d.Horas = (long)BitConverter.ToUInt64(l, 128);
        d.Quedas = (long)BitConverter.ToUInt64(l, 144);
        d.Midia = (long)BitConverter.ToUInt64(l, 160);
    }
}

// Disco de maquina virtual: nem tenta ler, porque alguns simuladores respondem um SMART falso, sempre bom.
static class Virtual
{
    // "Virtual Disk" sozinho nao serve: controladoras Dell antigas usam esse nome para volume RAID de discos reais.
    static readonly string[] Nomes = { "VIRTUAL HD", "MSFT VIRTUAL", "VMWARE", "VBOX", "QEMU", "VIRTIO", "XENSRC", "XEN ", "GOOGLE PERSISTENTDISK", "AMAZON ELASTIC" };

    public static bool Marcar(Disco d)
    {
        string m = d.Modelo.ToUpperInvariant();
        bool v = d.BusType == 14 || d.BusType == 15;
        foreach (var n in Nomes) if (m.Contains(n)) v = true;
        if (!v) return false;
        d.Sit = Situacao.Virtual;
        d.Diag.Add("Disco virtual reconhecido pelo nome ou pela ligação; a leitura não foi tentada.");
        if (d.BusType == 15 && Hospedeiro() == "" && !m.Contains("VMWARE"))
        {
            d.Msg.Add("Arquivo de disco virtual (VHD) montado neste computador: não tem saúde própria. Vale a saúde do disco onde o arquivo está.");
            return true;
        }
        d.Msg.Add("Disco virtual: este computador é uma máquina virtual, e a saúde do disco real não pode ser lida daqui de dentro.");
        string h = Hospedeiro();
        d.Msg.Add("Abra o SaudeDisco.exe no servidor físico" + (h == "" ? "" : " (" + h + ")") +
            " e configure a leitura automática com a pasta deste computador pela rede: \\\\" + Environment.MachineName + "\\COMPARTILHAMENTO\\SaudeDisco");
        d.Msg.Add("Se o servidor físico for VMware ou Linux, veja a saúde dos discos no painel dele. Na nuvem, os discos são responsabilidade do provedor.");
        return true;
    }

    // o proprio computador e uma maquina virtual?
    public static bool Maquina()
    {
        string t = "";
        foreach (var c in new[] { "SystemManufacturer", "SystemProductName" })
            try { t += " " + Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", c, ""); } catch { }
        t = t.ToUpperInvariant();
        foreach (var n in new[] { "VIRTUAL MACHINE", "VMWARE", "VIRTUALBOX", "INNOTEK", "QEMU", "KVM", "XEN", "GOOGLE COMPUTE", "AMAZON EC2", "OPENSTACK", "PARALLELS" }) if (t.Contains(n)) return true;
        return false;
    }

    // o Hyper-V informa o nome do servidor fisico dentro da maquina virtual
    public static string Hospedeiro()
    {
        try { return Convert.ToString(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Virtual Machine\Guest\Parameters", "PhysicalHostName", "")) ?? ""; }
        catch { return ""; }
    }
}

static class Avaliador
{
    public static void MarcarNaoLido(Disco d)
    {
        bool semAcesso = false;
        foreach (var s in d.Diag) if (s.Contains("administrador")) semAcesso = true;
        d.Nota(Situacao.NaoLido, semAcesso ? "Não foi possível ler: execute como administrador."
            : d.BusType == 7 ? "Não foi possível ler: o adaptador USB não repassou o comando ao disco."
            : "Não foi possível ler a saúde deste disco (volume RAID, disco virtual ou driver que bloqueia o acesso).");
    }

    public static void Avaliar(Disco d, Leitura antes)
    {
        if (!d.Lido) return;
        foreach (var a in d.Atr)
            if (a.PreFalha && a.Limite > 0 && a.Atual > 0 && a.Atual <= a.Limite)
                d.Nota(Situacao.Ruim, "O próprio disco prevê falha: " + Nomes.De(a.Id) + " (" + a.Atual + ", limite " + a.Limite + "). Troque o disco.");

        // Em SSD, 5/197/198 mudam de significado conforme o fabricante: so o aumento chama atencao.
        if (!d.Ssd)
        {
            if (d.Realoc > 0) d.Nota(Situacao.Atencao, "Setores realocados: " + d.Realoc + ".");
            if (d.Pend > 0) d.Nota(Situacao.Atencao, "Setores pendentes (com dificuldade de leitura): " + d.Pend + ".");
            if (d.Incor > 0) d.Nota(Situacao.Atencao, "Setores incorrigíveis: " + d.Incor + ".");
            if (d.Relatados > 0) d.Nota(Situacao.Atencao, "Erros de leitura não corrigidos: " + d.Relatados + ".");
        }
        if (d.Nvme)
        {
            if ((d.AlertaNvme & 0x1D) != 0) d.Nota(Situacao.Ruim, "O próprio disco emitiu alerta crítico (código " + d.AlertaNvme + "). Troque o disco.");
            if ((d.AlertaNvme & 2) != 0) d.Nota(Situacao.Atencao, "O disco informa temperatura fora da faixa.");
            if (d.LimiteReserva > 0 && d.Reserva < d.LimiteReserva && (d.AlertaNvme & 1) == 0) d.Nota(Situacao.Ruim, "Blocos de reserva abaixo do limite: " + d.Reserva + "%.");
            if (d.Midia > 0) d.Nota(Situacao.Atencao, "Erros de mídia: " + d.Midia + ".");
        }
        if (d.Vida >= 0 && d.Vida <= 10) d.Nota(Situacao.Atencao, "Vida útil restante do SSD: " + d.Vida + "%. Programe a troca.");
        int quente = d.Ssd ? 70 : 55;
        if (d.Temp >= quente) d.Nota(Situacao.Atencao, "Temperatura alta: " + d.Temp + " °C.");

        if (antes != null)
        {
            var grave = d.Ssd ? Situacao.Atencao : Situacao.Ruim;
            Subiu(d, grave, "Setores realocados", antes.Realoc, d.Realoc, antes.Data);
            Subiu(d, grave, "Setores pendentes", antes.Pend, d.Pend, antes.Data);
            Subiu(d, grave, "Setores incorrigíveis", antes.Incor, d.Incor, antes.Data);
            Subiu(d, grave, "Erros de leitura não corrigidos", antes.Relatados, d.Relatados, antes.Data);
            Subiu(d, Situacao.Ruim, "Erros de mídia", antes.Midia, d.Midia, antes.Data);
            Subiu(d, Situacao.Atencao, "Erros de comunicação (confira o cabo)", antes.Crc, d.Crc, antes.Data);
        }
        if (d.Msg.Count == 0) d.Msg.Add("Nenhum sinal de problema nos indicadores lidos.");
    }

    static void Subiu(Disco d, Situacao s, string nome, long de, long para, DateTime quando)
    {
        if (de >= 0 && para > de) d.Nota(s, nome + ": AUMENTO de " + de + " para " + para + " desde " + quando.ToString("dd/MM/yyyy") + ".");
    }
}

class Leitura { public DateTime Data; public long Realoc, Pend, Incor, Relatados, Crc, Midia; }

static class Historico
{
    static string Arq(string pasta, Disco d)
    {
        var s = new StringBuilder();
        foreach (char c in d.Modelo + "_" + d.Serie) s.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
        return Path.Combine(pasta, "historico", s + ".csv");
    }

    // leitura mais antiga dos ultimos 30 dias
    public static Leitura Base(string pasta, Disco d, DateTime agora)
    {
        if (!d.Lido || d.Serie == "" || !File.Exists(Arq(pasta, d))) return null;
        foreach (var lin in File.ReadAllLines(Arq(pasta, d)))
        {
            var c = lin.Split(';'); DateTime q; var v = new long[6]; bool ok = c.Length >= 10;
            if (!ok || !DateTime.TryParseExact(c[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out q)) continue;
            for (int i = 0; i < 6; i++) ok &= long.TryParse(c[i + 4], out v[i]);
            if (!ok || q < agora.AddDays(-30) || q > agora) continue;
            return new Leitura { Data = q, Realoc = v[0], Pend = v[1], Incor = v[2], Relatados = v[3], Crc = v[4], Midia = v[5] };
        }
        return null;
    }

    public static void Gravar(string pasta, Disco d, DateTime agora)
    {
        if (!d.Lido || d.Serie == "") return;
        string a = Arq(pasta, d);
        Directory.CreateDirectory(Path.GetDirectoryName(a));
        if (!File.Exists(a)) File.WriteAllText(a, "data;horas;temperatura;vida;realocados;pendentes;incorrigiveis;relatados;crc;midia\r\n");
        File.AppendAllText(a, string.Join(";", new[] { agora.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), "" + d.Horas, "" + d.Temp, "" + d.Vida,
            "" + d.Realoc, "" + d.Pend, "" + d.Incor, "" + d.Relatados, "" + d.Crc, "" + d.Midia }) + "\r\n");
    }
}

// Espaco das unidades: historico diario, aumento do uso por dia e dias restantes.
static class Espaco
{
    const long GB = 1073741824;
    public const long LivreCritico = GB;          // com 1 GB livre os sistemas ja correm risco
    const long TotalMinimo = 10 * GB;             // particao pequena de recuperacao nao gera aviso
    const int Janela = 30, MinimoDias = 7;

    static string Arq(string pasta, Unidade u) { return Path.Combine(pasta, "historico", "espaco_" + Environment.MachineName + "_" + u.Letra.Substring(0, 1) + ".csv"); }

    public static void Carregar(string pasta, Unidade u, DateTime agora)
    {
        if (u.Total <= 0) return;
        string a = Arq(pasta, u); var inv = CultureInfo.InvariantCulture;
        if (File.Exists(a))
            foreach (var lin in File.ReadAllLines(a))
            {
                var c = lin.Split((char)59); DateTime q; long t, l;
                if (c.Length < 3 || !DateTime.TryParseExact(c[0], "yyyy-MM-dd HH:mm:ss", inv, DateTimeStyles.None, out q)) continue;
                if (!long.TryParse(c[1], out t) || !long.TryParse(c[2], out l) || q > agora) continue;
                u.Hist.Add(new Ponto { Data = q, Usado = t - l });
            }
        else { Directory.CreateDirectory(Path.GetDirectoryName(a)); File.WriteAllText(a, "data;total;livre\r\n"); }
        File.AppendAllText(a, agora.ToString("yyyy-MM-dd HH:mm:ss", inv) + ";" + u.Total + ";" + u.Livre + "\r\n");
    }

    public static void Calcular(Unidade u, DateTime agora)
    {
        if (u.Total <= 0) { u.Texto = "Espaço não informado pelo Windows."; return; }
        u.Critica = u.Fixa && u.Total >= TotalMinimo && u.Livre <= LivreCritico;

        // uma leitura por dia (a ultima); a de agora vale para hoje
        var dia = new SortedDictionary<DateTime, Ponto>();
        foreach (var h in u.Hist) if (h.Data >= agora.AddDays(-Janela) && (!dia.ContainsKey(h.Data.Date) || dia[h.Data.Date].Data <= h.Data)) dia[h.Data.Date] = h;
        dia[agora.Date] = new Ponto { Data = agora, Usado = u.Total - u.Livre };
        var pts = new List<Ponto>(dia.Values);
        u.DiasHist = (int)(pts[pts.Count - 1].Data.Date - pts[0].Data.Date).TotalDays;

        if (u.DiasHist >= MinimoDias && pts.Count >= 4)
        {
            double m = Ritmo(pts);
            u.PorDia = m < 1048576 ? 0 : m;
            if (u.PorDia > 0) u.Dias = (int)Math.Min(99998, Math.Max(0, Math.Floor((u.Livre - LivreCritico) / u.PorDia)));
        }
        string s = "Livre " + Saida.Tam(u.Livre) + " de " + Saida.Tam(u.Total) + ".";
        if (u.PorDia > 0)
        {
            s += " O uso aumenta " + Saida.Tam((long)u.PorDia) + " por dia.";
            if (!u.Critica) s += " Nesse ritmo, chega a 1 GB livre em " + u.Dias + (u.Dias == 1 ? " dia." : " dias.");
        }
        else if (u.PorDia == 0) s += " O uso não está aumentando.";
        else s += " Estimativa só depois de " + MinimoDias + " dias de leituras (há " + u.DiasHist + ").";
        u.Texto = s;
    }

    // Media do aumento por dia. Uma limpeza grande e unica no periodo sai da conta (senao esconderia o crescimento);
    // quedas grandes repetidas sao rodizio de backup e ficam, porque compensam o que cresceu.
    static double Ritmo(List<Ponto> pts)
    {
        var abs = new List<double>();
        for (int i = 1; i < pts.Count; i++) abs.Add(Math.Abs(pts[i].Usado - pts[i - 1].Usado));
        abs.Sort();
        double corte = Math.Max(GB, 10 * abs[abs.Count / 2]);
        int quedas = 0, qual = 0;
        for (int i = 1; i < pts.Count; i++) if (pts[i - 1].Usado - pts[i].Usado > corte) { quedas++; qual = i; }
        double soma = pts[pts.Count - 1].Usado - pts[0].Usado, dias = (pts[pts.Count - 1].Data - pts[0].Data).TotalDays;
        if (quedas == 1) { soma -= pts[qual].Usado - pts[qual - 1].Usado; dias -= (pts[qual].Data - pts[qual - 1].Data).TotalDays; }
        return dias > 0 ? soma / dias : 0;
    }
    // Gravando na pasta de OUTRO computador, o espaco daqui nao interessa ao sistema de la.
    public static bool PastaRemota(string pasta)
    {
        string c = Path.GetFullPath(pasta);
        if (c.StartsWith("\\\\"))
        {
            string m = c.Substring(2).Split((char)92)[0];
            return !string.Equals(m, Environment.MachineName, StringComparison.OrdinalIgnoreCase) && !string.Equals(m, "localhost", StringComparison.OrdinalIgnoreCase) && m != "127.0.0.1";
        }
        try { return new DriveInfo(Path.GetPathRoot(c)).DriveType == DriveType.Network; } catch (ArgumentException) { return false; }
    }
}

static class Nomes
{
    static readonly Dictionary<int, string> N = new Dictionary<int, string> {
        {1,"Taxa de erros de leitura"},{3,"Tempo de partida"},{4,"Partidas do motor"},{5,"Setores realocados"},{7,"Erros de posicionamento"},{9,"Horas ligado"},
        {10,"Tentativas de partida"},{12,"Vezes que foi ligado"},{173,"Desgaste (média de apagamentos)"},{177,"Nivelamento de desgaste"},{184,"Erros fim a fim"},
        {187,"Erros não corrigidos relatados"},{188,"Comandos sem resposta"},{190,"Temperatura do ar"},{192,"Desligamentos bruscos"},{193,"Ciclos de carga"},
        {194,"Temperatura"},{196,"Eventos de realocação"},{197,"Setores pendentes"},{198,"Setores incorrigíveis"},{199,"Erros de comunicação (CRC)"},
        {202,"Vida útil do SSD"},{230,"Desgaste da mídia"},{231,"Vida restante do SSD"},{232,"Reserva disponível"},{233,"Desgaste da mídia / gravação"},{241,"Total gravado"},{242,"Total lido"},{245,"Vida restante do SSD (conforme o modelo)"}};
    public static string De(int id) { return N.ContainsKey(id) ? N[id] : "Específico do fabricante"; }
}

static class Saida
{
    static string H(string s) { return WebUtility.HtmlEncode(s); }
    static string V(long v, string un) { return v < 0 ? "não informado" : v.ToString("N0", new CultureInfo("pt-BR")) + un; }
    public static string Nome(Situacao s) { return s == Situacao.Ok ? "Bom" : s == Situacao.Atencao ? "Atenção" : s == Situacao.Ruim ? "Ruim" : s == Situacao.Virtual ? "Virtual" : "Não lido"; }

    public static string Html(List<Disco> l, List<string> geral, DateTime agora, bool simulado)
    {
        var b = new StringBuilder();
        b.Append("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Saúde dos discos</title><style>");
        b.Append("body{font:15px Segoe UI,Arial,sans-serif;background:#f3f5f8;color:#1d2733;margin:0;padding:24px}main{max-width:980px;margin:auto}h1{font-size:24px;margin:0}h2{font-size:18px;margin:0}.sub{color:#556;margin:4px 0 20px}");
        b.Append(".d{background:#fff;border:1px solid #d9dfe7;border-radius:8px;padding:18px;margin-bottom:16px}.topo{display:flex;justify-content:space-between;gap:12px;align-items:flex-start}.s{padding:5px 14px;border-radius:6px;font-weight:600;white-space:nowrap}");
        b.Append(".s0{background:#d9f2df;color:#14592a}.s1{background:#e3e7ec;color:#3c4650}.s2{background:#ffedb8;color:#694a00}.s3{background:#fbd5d5;color:#8a1414}.u{margin:12px 0}.e{font-size:13px;color:#556;margin-top:3px}.k{color:#8a1414;font-weight:600}.u .l{display:flex;justify-content:space-between;gap:12px;flex-wrap:wrap}.b{height:8px;background:#e3e7ec;border-radius:4px;overflow:hidden;margin-top:4px;-webkit-print-color-adjust:exact;print-color-adjust:exact}.b i{display:block;height:100%;background:#2f6fb5}.b i.c{background:#c0392b}.s4{background:#dbe7f7;color:#1b4275}ul{margin:12px 0;padding-left:20px}");
        b.Append(".g{display:grid;grid-template-columns:repeat(auto-fill,minmax(180px,1fr));gap:10px}.g div{background:#f6f8fa;border-radius:6px;padding:8px 10px}.g span{display:block;font-size:12px;color:#556}details{margin-top:12px}summary{cursor:pointer;color:#1b4f8f}");
        b.Append("table{border-collapse:collapse;width:100%;margin-top:8px;font-size:13px}th,td{text-align:right;padding:4px 8px;border-bottom:1px solid #e4e8ee}th:nth-child(2),td:nth-child(2){text-align:left}.sim{background:#8a1414;color:#fff;padding:10px;border-radius:6px;font-weight:600;margin-bottom:16px}@media print{body{background:#fff;padding:0}.d{break-inside:avoid}}</style></head><body><main>");
        if (simulado) b.Append("<div class=\"sim\">DADOS SIMULADOS: não são os discos deste computador.</div>");
        b.Append("<h1>Saúde dos discos</h1><p class=\"sub\">" + H(Environment.MachineName) + " · " + agora.ToString("dd/MM/yyyy HH:mm") + "</p>");
        if (l.Count == 0) b.Append("<p>Nenhum disco encontrado.</p>");
        foreach (var d in l)
        {
            b.Append("<section class=\"d\"><div class=\"topo\"><div><h2>" + H(d.Modelo == "" ? "Disco sem nome" : d.Modelo) + "</h2><div class=\"sub\" style=\"margin-bottom:0\">" +
                H((d.Numero >= 0 ? "Disco " + d.Numero : "Disco dentro do RAID" + (d.Baia >= 0 ? ", baia " + d.Baia : "")) + (d.Letras != "" ? " (" + d.Letras + ")" : "") + " · " + d.Bytes / 1000000000 + " GB · " + (d.Lido ? (d.Nvme ? "SSD NVMe" : d.Ssd ? "SSD" : "HD") + " · " : "") + "ligação " + d.Ligacao + " · série " + d.Serie) +
                "</div></div><div class=\"s s" + (int)d.Sit + "\">" + Nome(d.Sit) + "</div></div><ul>");
            foreach (var m in d.Msg) b.Append("<li>" + H(m) + "</li>");
            b.Append("</ul>");
            foreach (var u in d.Unidades) HtmlEspaco(b, u);
            if (d.Lido)
            {
                b.Append("<div class=\"g\">");
                Campo(b, "Temperatura", V(d.Temp, " °C")); Campo(b, "Horas ligado", V(d.Horas, " h")); Campo(b, "Vezes que foi ligado", V(d.Ciclos, ""));
                if (d.Ssd) Campo(b, "Vida útil restante", d.Vida < 0 && !d.Nvme ? "fabricante fora da tabela" : V(d.Vida, "%"));
                if (d.Nvme) { Campo(b, "Erros de mídia", V(d.Midia, "")); Campo(b, "Blocos de reserva", V(d.Reserva, "%")); Campo(b, "Total gravado", V(d.GravadoGB, " GB")); Campo(b, "Desligamentos bruscos", V(d.Quedas, "")); }
                else { Campo(b, "Setores realocados", V(d.Realoc, "")); Campo(b, "Setores pendentes", V(d.Pend, "")); Campo(b, "Setores incorrigíveis", V(d.Incor, "")); Campo(b, "Erros de comunicação", V(d.Crc, "")); if (d.Baia >= 0) Campo(b, "Erros de mídia (controladora)", V(d.Midia, "")); }
                b.Append("</div>");
            }
            if (d.Atr.Count > 0)
            {
                b.Append("<details><summary>Todos os atributos SMART</summary><table><tr><th>ID</th><th>Atributo</th><th>Atual</th><th>Pior</th><th>Limite</th><th>Valor bruto</th><th>Hexadecimal</th></tr>");
                foreach (var a in d.Atr) b.Append("<tr><td>" + a.Id.ToString("X2") + "</td><td>" + H(Nomes.De(a.Id)) + "</td><td>" + a.Atual + "</td><td>" + a.Pior + "</td><td>" + (a.Limite < 0 ? "-" : "" + a.Limite) + "</td><td>" + a.Bruto + "</td><td>" + a.Bruto.ToString("X12") + "</td></tr>");
                b.Append("</table></details>");
            }
            Lista(b, "Como foi lido", d.Diag);
            b.Append("</section>");
        }
        Lista(b, "Controladoras consultadas", geral);
        b.Append("<p class=\"sub\">Um disco pode falhar sem aviso. Este relatório não substitui o backup.</p></main></body></html>");
        return b.ToString();
    }
    // GB de 1024, como o Explorador de Arquivos
    public static string Gb(long v) { return (v / 1073741824.0).ToString("N1", new CultureInfo("pt-BR")) + " GB"; }
    public static string Tam(long v) { return v < 1073741824 ? (v / 1048576).ToString("N0", new CultureInfo("pt-BR")) + " MB" : Gb(v); }
    static void HtmlEspaco(StringBuilder b, Unidade u)
    {
        string nome = u.Letra + (u.Nome == "" ? "" : " " + u.Nome);
        if (u.Total <= 0) { b.Append("<div class=\"u\"><div class=\"l\"><strong>" + H(nome) + "</strong><span>espaço não informado pelo Windows</span></div></div>"); return; }
        double livre = 100.0 * u.Livre / u.Total;
        b.Append("<div class=\"u\"><div class=\"l\"><strong>" + H(nome) + "</strong><span>Tamanho " + Gb(u.Total) + " · Usado " + Gb(u.Total - u.Livre) + " · <strong>Livre " + Gb(u.Livre) + " (" + Math.Floor(livre).ToString("0") + "%)</strong></span></div><div class=\"b\"><i" +
            (livre < 10 || u.Critica ? " class=\"c\"" : "") + " style=\"width:" + (100 - livre).ToString("0.0", CultureInfo.InvariantCulture) + "%\"></i></div><div class=\"e" + (u.Critica ? " k" : "") + "\">" + H((u.Critica ? "CRÍTICO: libere espaço. " : "") + u.Texto) + "</div></div>");
    }
    static void Campo(StringBuilder b, string t, string v) { b.Append("<div><span>" + H(t) + "</span>" + H(v) + "</div>"); }
    static void Lista(StringBuilder b, string t, List<string> l)
    {
        if (l.Count == 0) return;
        b.Append("<details><summary>" + H(t) + "</summary><ul>"); foreach (var x in l) b.Append("<li>" + H(x) + "</li>"); b.Append("</ul></details>");
    }

    // TXT de largura fixa para integracao (layout no README.md)
    static string X(string s, int n)
    {
        var r = new StringBuilder();
        foreach (char c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) r.Append(c >= 32 && c < 127 ? c : ' ');
        return r.ToString().PadRight(n).Substring(0, n);
    }
    static string Z(long v, int n) { string s = v.ToString(CultureInfo.InvariantCulture); return v < 0 || s.Length > n ? new string('9', n) : s.PadLeft(n, '0'); }
    // espaco-disco.txt: H igual ao do saude-disco.txt e um registro U por unidade (MB de 1024)
    public static string TxtEspaco(List<Disco> l, DateTime agora)
    {
        var b = new StringBuilder(); int n = 0;
        foreach (var d in l)
            foreach (var u in d.Unidades)
            {
                n++;
                bool t = u.Total > 0;
                b.Append("U" + (!t ? "N" : u.Critica ? "R" : "O") + Z(d.Numero, 2) + X(u.Letra, 2) + X(u.Nome, 30) + Z(t ? u.Total / 1048576 : -1, 9) + Z(t ? (u.Total - u.Livre) / 1048576 : -1, 9) + Z(t ? u.Livre / 1048576 : -1, 9) +
                    Z(u.PorDia < 0 ? -1 : (long)(u.PorDia / 1048576), 9) + Z(u.Dias, 5) + Z(u.DiasHist, 3) + X(u.Texto, 200) + "\r\n");
            }
        return "H" + agora.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + X(Environment.MachineName, 30) + Z(n, 3) + "\r\n" + b;
    }
    public static string Txt(List<Disco> l, DateTime agora)
    {
        var b = new StringBuilder();
        b.Append("H" + agora.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + X(Environment.MachineName, 30) + Z(l.Count, 3) + "\r\n");
        foreach (var d in l)
            b.Append("D" + "ONARV"[(int)d.Sit] + Z(d.Numero, 2) + X(d.Modelo, 40) + X(d.Serie, 30) + X(d.Letras, 20) + X(d.Lido ? (d.Nvme ? "NVME" : d.Ssd ? "SSD" : "HD") : "", 4) +
                Z(d.Bytes / 1000000000, 7) + Z(d.Temp, 3) + Z(d.Horas, 7) + Z(d.Vida, 3) + Z(d.Realoc, 10) + Z(d.Pend, 10) + Z(d.Incor, 10) + Z(d.Midia, 10) + X(string.Join(" ", d.Msg.ToArray()), 200) + "\r\n");
        return b.ToString();
    }
}

// Discos ficticios montados byte a byte, para conferir a interpretacao e a tela sem depender do hardware.
static class Simulador
{
    static void Soma(byte[] b) { int s = 0; for (int i = 0; i < 511; i++) s += b[i]; b[511] = (byte)(256 - (s & 255)); }
    static void Palavras(byte[] id, int p, int n, string t) { t = t.PadRight(n); for (int i = 0; i < n; i++) id[p * 2 + (i ^ 1)] = (byte)t[i]; }
    static Disco Ata(int n, string modelo, string serie, int rot, long[][] at, long gb)
    {
        var id = new byte[512]; var s = new byte[512]; var l = new byte[512];
        Palavras(id, 27, 40, modelo); Palavras(id, 10, 20, serie); Palavras(id, 23, 8, "FW01"); Buf.P16(id, 434, rot);
        BitConverter.GetBytes(gb * 1000000000 / 512).CopyTo(id, 200);
        for (int i = 0; i < at.Length; i++)
        {
            int x = 2 + i * 12; s[x] = (byte)at[i][0]; s[x + 1] = 3; s[x + 3] = s[x + 4] = (byte)at[i][1];
            for (int k = 0; k < 6; k++) s[x + 5 + k] = (byte)(at[i][3] >> (8 * k));
            l[x] = s[x]; l[x + 1] = (byte)at[i][2];
        }
        Soma(s); Soma(l);
        var d = new Disco { Numero = n, Ligacao = "SATA", Caminho = "simulado" };
        d.Lido = Buf.SomaOk(s) && Buf.SomaOk(l) && Interpretar.Smart(d, id, s, l);
        d.Diag.Add("Simulado");
        return d;
    }
    public static List<Disco> SoVirtual()
    {
        var v = new Disco { Numero = 0, Modelo = "Virtual HD", Letras = "C: E:", BusType = 3, Ligacao = "ATA", Bytes = 429000000000 };
        v.Unidades.Add(new Unidade { Letra = "C:", Nome = "Sistema", Total = 400L * 1073741824, Livre = 90L * 1073741824 });
        Virtual.Marcar(v);
        return new List<Disco> { v };
    }
    public static List<Disco> Discos()
    {
        var r = new List<Disco>();
        r.Add(Ata(0, "HD SIMULADO BOM", "S1", 7200, new[] { new long[] { 5, 100, 36, 0 }, new long[] { 9, 90, 0, 12345 }, new long[] { 12, 100, 0, 77 }, new long[] { 194, 36, 0, 0x001400220024 }, new long[] { 197, 100, 0, 0 }, new long[] { 198, 100, 0, 0 } }, 1000));
        r.Add(Ata(1, "HD SIMULADO SETORES", "S2", 7200, new[] { new long[] { 5, 99, 36, 24 }, new long[] { 9, 50, 0, 44000 }, new long[] { 194, 41, 0, 41 }, new long[] { 197, 100, 0, 8 }, new long[] { 198, 100, 0, 8 } }, 2000));
        r.Add(Ata(2, "HD SIMULADO FALHA", "S3", 5400, new[] { new long[] { 5, 20, 36, 3900 }, new long[] { 9, 20, 0, 60000 }, new long[] { 194, 58, 0, 58 } }, 500));
        r.Add(Ata(6, "SDSSDP SANDISK SIMULADO", "S7", 1, new[] { new long[] { 230, 100, 0, 0x25F8 } }, 128));
        r.Add(Ata(3, "WDC WDS240 SIMULADO", "S4", 1, new[] { new long[] { 5, 100, 0, 3 }, new long[] { 9, 100, 0, 9000 }, new long[] { 194, 60, 0, 40 }, new long[] { 230, 100, 0, 0x071002280710 } }, 240));
        const long G = 1073741824;
        r[0].Letras = "C: D:";
        r[0].Unidades.Add(new Unidade { Letra = "C:", Nome = "Sistema", Total = 200 * G, Livre = 800 * 1048576L });
        r[0].Unidades.Add(new Unidade { Letra = "D:", Nome = "Dados", Total = 731 * G, Livre = 420 * G });
        r[1].Letras = "E:"; r[1].Unidades.Add(new Unidade { Letra = "E:" });
        // C: cresce 0,5 GB/dia; D: 2 GB/dia, com uma limpeza de 60 GB no meio
        for (int k = 20; k >= 1; k--)
        {
            var q = DateTime.Now.AddDays(-k);
            r[0].Unidades[0].Hist.Add(new Ponto { Data = q, Usado = 200.0 * G - 800 * 1048576L - k * 0.5 * G });
            r[0].Unidades[1].Hist.Add(new Ponto { Data = q, Usado = 311.0 * G - k * 2.0 * G + (k > 8 ? 60.0 * G : 0) });
        }
        var log = new byte[512]; Buf.P16(log, 1, 273 + 41); log[3] = 0x64; log[4] = 5; log[5] = 3;
        BitConverter.GetBytes(0x812783L).CopyTo(log, 48); BitConverter.GetBytes(0x1BL).CopyTo(log, 112); BitConverter.GetBytes(0x1B14L).CopyTo(log, 128); BitConverter.GetBytes(0x10L).CopyTo(log, 144);
        var nv = new Disco { Numero = 4, Modelo = "NVME SIMULADO", Serie = "S5", Ligacao = "NVMe", Bytes = 1000000000000, Lido = true }; Interpretar.Nvme(nv, log);
        var nid = new byte[4096]; Encoding.ASCII.GetBytes("SERIE-NVME-SIMULADA ").CopyTo(nid, 4); Encoding.ASCII.GetBytes("NVME SIMULADO".PadRight(40)).CopyTo(nid, 24); Encoding.ASCII.GetBytes("FW01    ").CopyTo(nid, 64);
        Interpretar.NvmeId(nv, nid); nv.Diag.Add("Simulado"); r.Add(nv);
        foreach (var n in new[] { "Msft Virtual Disk", "VMware Virtual disk", "QEMU HARDDISK", "Dell VIRTUAL DISK" })
        {
            var v = new Disco { Numero = 10 + r.Count, Modelo = n, Ligacao = "SAS", BusType = 10, Bytes = 100000000000 };
            if (!Virtual.Marcar(v)) Avaliador.MarcarNaoLido(v);
            r.Add(v);
        }
        var u = new Disco { Numero = 5, Modelo = "USB SIMULADO SEM LEITURA", Serie = "S6", BusType = 7, Ligacao = "USB", Bytes = 500000000000 }; Avaliador.MarcarNaoLido(u); r.Add(u);
        return r;
    }
}

// Tarefa do Windows: de hora em hora, uma vez ao dia ou uma vez na semana. O .exe e copiado para Arquivos de Programas porque a tarefa roda com
// privilegio total: na pasta das informacoes, onde os usuarios gravam, qualquer um poderia trocar o programa.
static class Agenda
{
    const string Nome = "SaudeDisco";
    static string PastaExe { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "SaudeDisco"); } }
    static string Exe { get { return Path.Combine(PastaExe, "SaudeDisco.exe"); } }
    static string Atual { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }
    static bool Instalado { get { return string.Equals(Atual, Exe, StringComparison.OrdinalIgnoreCase); } }

    public static bool NaJanela;            // sem console: a resposta do schtasks vai para o quadro da janela
    static int Schtasks(string argumentos)
    {
        var i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), argumentos) { UseShellExecute = false };
        if (NaJanela)
        {
            i.CreateNoWindow = i.RedirectStandardOutput = i.RedirectStandardError = true;
            i.StandardOutputEncoding = i.StandardErrorEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        using (var p = Process.Start(i))
        {
            if (NaJanela)
            {
                string t = p.StandardOutput.ReadToEnd().Trim(), e = p.StandardError.ReadToEnd().Trim();
                p.WaitForExit();
                if (p.ExitCode != 0) Console.WriteLine((t + " " + e).Trim());
            }
            p.WaitForExit(); return p.ExitCode;
        }
    }

    // o que a janela mostra da tarefa que ja existe
    public class Info { public bool Existe, Ativa, OutraVersao; public string Pasta = "", Erro = "", Cada = "hora"; public DateTime Ultima, Proxima; public int Resultado; }

    static dynamic Raiz()
    {
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        s.Connect();
        return s.GetFolder("\\");
    }

    public static Info Consultar()
    {
        var r = new Info();
        try
        {
            dynamic t = Raiz().GetTask(Nome);
            r.Existe = true; r.Ativa = t.Enabled; r.Ultima = t.LastRunTime; r.Proxima = t.NextRunTime; r.Resultado = t.LastTaskResult;
            string a = WebUtility.HtmlDecode((string)t.Xml);
            int p = a.IndexOf("/saida \"", StringComparison.OrdinalIgnoreCase);
            if (p >= 0) r.Pasta = a.Substring(p + 8).Split((char)34)[0];
            r.Cada = a.Contains("<ScheduleByWeek>") ? "semana" : a.Contains("<ScheduleByDay>") ? "dia" : "hora";
            r.OutraVersao = !Instalado && !Iguais(Atual, Exe);
        }
        catch (FileNotFoundException) { }
        catch (Exception ex) { r.Erro = ex.Message; }
        return r;
    }

    static bool Iguais(string a, string b)
    {
        if (!File.Exists(b)) return false;
        byte[] x = File.ReadAllBytes(a), y = File.ReadAllBytes(b);
        if (x.Length != y.Length) return false;
        for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
        return true;
    }

    public static bool ExecutandoDaCopia { get { return Instalado; } }
    public static string Usuario { get { return System.Security.Principal.WindowsIdentity.GetCurrent().Name; } }

    // senha: so quando vem da janela (pasta de outro computador); na linha de comando o schtasks e quem pergunta
    // de madrugada; se o computador estiver desligado, o Windows roda assim que ligar (StartWhenAvailable)
    public static string Descricao(string cada) { return cada == "semana" ? "uma vez na semana" : cada == "dia" ? "uma vez ao dia" : "de hora em hora"; }
    static string Horario(string cada) { return cada == "semana" ? ", às segundas-feiras, às 03:05" : cada == "dia" ? ", às 03:05" : ", aos 5 minutos"; }
    static string Gatilho(string cada)
    {
        string ini = "<StartBoundary>" + DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (cada == "hora")
            return "<TimeTrigger><Repetition><Interval>PT1H</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>" + ini + "T00:05:00</StartBoundary><Enabled>true</Enabled></TimeTrigger>";
        return "<CalendarTrigger>" + ini + "T03:05:00</StartBoundary><Enabled>true</Enabled>" + (cada == "dia"
            ? "<ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>"
            : "<ScheduleByWeek><DaysOfWeek><Monday /></DaysOfWeek><WeeksInterval>1</WeeksInterval></ScheduleByWeek>") + "</CalendarTrigger>";
    }

    public static int Criar(string pasta, bool informouSaida, string cada, string senha = null)
    {
        if (Instalado && !informouSaida) { Console.WriteLine("Informe a pasta: SaudeDisco.exe /agendar /saida \"C:\\Pasta\\SaudeDisco\""); return 9; }
        pasta = Path.GetFullPath(pasta);
        if (pasta.Length > 3) pasta = pasta.TrimEnd((char)92);
        bool remota = Espaco.PastaRemota(pasta);
        if (remota && !pasta.StartsWith("\\\\")) { Console.WriteLine("A tarefa não enxerga letra de rede. Use o caminho \\\\SERVIDOR\\COMPARTILHAMENTO\\SaudeDisco."); return 9; }
        Directory.CreateDirectory(pasta);
        if (!Instalado)
        {
            Directory.CreateDirectory(PastaExe);
            for (int i = 1; ; i++)
            {
                try { File.Copy(Atual, Exe, true); break; }
                catch (IOException) { if (i == 20) throw; System.Threading.Thread.Sleep(1000); }   // a tarefa pode estar rodando
            }
        }

        // Pasta deste computador: conta SYSTEM, sem senha. Pela rede: o usuario atual, que tem acesso ao compartilhamento.
        string usuario = Usuario;
        Func<string, string> x = System.Security.SecurityElement.Escape;
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
            "<RegistrationInfo><Description>Lê a saúde e o espaço dos discos " + Descricao(cada) + ".</Description></RegistrationInfo>" +
            "<Triggers>" + Gatilho(cada) + "</Triggers>" +
            "<Principals><Principal id=\"Author\"><UserId>" + (remota ? x(usuario) : "S-1-5-18") + "</UserId>" + (remota ? "<LogonType>Password</LogonType>" : "") + "<RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
            "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
            "<StartWhenAvailable>true</StartWhenAvailable><Enabled>true</Enabled><ExecutionTimeLimit>PT15M</ExecutionTimeLimit></Settings>" +
            "<Actions Context=\"Author\"><Exec><Command>" + x("\"" + Exe + "\"") + "</Command><Arguments>" + x("/silencioso /saida \"" + pasta + "\"") + "</Arguments></Exec></Actions></Task>";
        int r;
        if (remota && senha != null)
        {
            // direto no Agendador: a senha nao aparece na linha de comando de nenhum programa
            Raiz().RegisterTask(Nome, xml, 6, usuario, senha, 1, null);
            r = 0;
        }
        else
        {
            string arq = Path.Combine(PastaExe, "tarefa.xml");
            File.WriteAllText(arq, xml, Encoding.Unicode);
            if (remota) Console.WriteLine("A pasta fica em outro computador. Digite a senha do Windows de " + usuario + " (ela fica guardada pelo próprio Windows):");
            r = Schtasks("/create /f /tn " + Nome + " /xml \"" + arq + "\"" + (remota ? " /ru \"" + usuario + "\" /rp *" : ""));
            File.Delete(arq);
        }
        if (r != 0) { Console.WriteLine("A tarefa NÃO foi criada."); return 9; }

        // roda agora e confere se o arquivo de integracao foi mesmo gravado pela tarefa
        string alvo = Path.Combine(pasta, remota ? "saude-disco.txt" : "espaco-disco.txt");
        DateTime antes = File.Exists(alvo) ? File.GetLastWriteTimeUtc(alvo) : DateTime.MinValue;
        Console.WriteLine("Fazendo a primeira leitura pela tarefa...");
        Schtasks("/run /tn " + Nome);
        for (int i = 0; i < 90; i++)
        {
            System.Threading.Thread.Sleep(1000);
            if (File.Exists(alvo) && File.GetLastWriteTimeUtc(alvo) != antes)
            {
                Console.WriteLine("Pronto. A leitura será feita " + Descricao(cada) + Horario(cada) + ".");
                Console.WriteLine("Programa: " + Exe);
                Console.WriteLine("Gravando em: " + pasta);
                return 0;
            }
        }
        Console.WriteLine("ATENÇÃO: a tarefa foi criada, mas não gravou " + alvo + ". Confira a permissão na pasta e o arquivo saude-disco-erro.txt.");
        return 9;
    }

    public static int Remover()
    {
        int r = Schtasks("/delete /f /tn " + Nome);
        if (!Instalado && File.Exists(Exe))
        {
            for (int i = 1; ; i++)
            {
                try { File.Delete(Exe); break; }
                catch (UnauthorizedAccessException) { if (i == 20) throw; System.Threading.Thread.Sleep(1000); }
            }
            if (Directory.GetFileSystemEntries(PastaExe).Length == 0) Directory.Delete(PastaExe);
        }
        Console.WriteLine(r == 0 ? "Tarefa removida. As leituras já gravadas foram mantidas." : "A tarefa não foi removida.");
        return r == 0 ? 0 : 9;
    }
}

static class Programa
{
    // Os sistemas integrados leem <pasta do sistema>\SaudeDisco\saude-disco.txt.
    // .exe na pasta do sistema: grava na subpasta SaudeDisco; .exe ja dentro de uma pasta SaudeDisco: grava nela mesma.
    public static string PastaPadrao()
    {
        string aqui = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        if (string.Equals(Path.GetFileName(aqui), "SaudeDisco", StringComparison.OrdinalIgnoreCase)) return aqui;
        return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SaudeDisco");
    }

    // Outro sistema pode estar com o arquivo aberto: tenta por alguns segundos.
    static void Gravar(string arquivo, string texto)
    {
        for (int i = 1; ; i++)
        {
            try { File.WriteAllText(arquivo, texto, Encoding.ASCII); return; }
            catch (IOException) { if (i == 10) throw; System.Threading.Thread.Sleep(500); }
        }
    }

    // TXT antigo gravado por esta mesma maquina virtual ("nao lido") sai; o do servidor fisico fica.
    static void ApagarTxtDaqui(string txt)
    {
        if (!File.Exists(txt)) return;
        string h; using (var r = new StreamReader(txt, Encoding.ASCII)) h = r.ReadLine() ?? "";
        if (h.Length >= 45 && h[0] == (char)72 && string.Equals(h.Substring(15, 30).Trim(), Environment.MachineName, StringComparison.OrdinalIgnoreCase)) File.Delete(txt);
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            if (Environment.UserInteractive) return Janela.Abrir();
            args = new[] { "/silencioso" };                     // chamado sem ninguem na tela: so le
        }
        bool silencioso = false, simular = false, simVirtual = false, agendar = false, desagendar = false, saida = false;
        string pasta = PastaPadrao(), cada = "hora";
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].ToLowerInvariant();
            if (a == "/silencioso") silencioso = true;
            else if (a == "/ler") { }
            else if (a == "/simular") simular = true;
            else if (a == "/simular-virtual") simular = simVirtual = true;
            else if (a == "/saida" && i + 1 < args.Length) { pasta = args[++i].Split((char)34)[0]; saida = true; }   // barra no fim, "C:\X\", chega com aspas no texto
            else if (a == "/agendar") agendar = true;
            else if (a == "/cada" && i + 1 < args.Length && (args[i + 1] == "hora" || args[i + 1] == "dia" || args[i + 1] == "semana")) cada = args[++i];
            else if (a == "/desagendar") desagendar = true;
            else { Console.WriteLine("Uso: SaudeDisco.exe   (sem nada) abre a janela de configuração\r\n     SaudeDisco.exe /ler [/silencioso] [/saida PASTA] [/simular]\r\n     SaudeDisco.exe /agendar [/cada hora|dia|semana] [/saida PASTA]   leitura automática\r\n     SaudeDisco.exe /desagendar"); return 9; }
        }
        if (agendar || desagendar)
        {
            int r;
            try { r = desagendar ? Agenda.Remover() : Agenda.Criar(pasta, saida, cada); }
            catch (Exception ex) { Console.WriteLine("Erro: " + ex.Message); r = 9; }
            // como administrador abre outra janela, que fecharia sem dar tempo de ler
            if (!silencioso) { Console.WriteLine(); Console.Write("Pressione Enter para fechar."); Console.ReadLine(); }
            return r;
        }
        return Ler(pasta, simular, simVirtual, !silencioso);
    }

    public static int Ler(string pasta, bool simular, bool simVirtual, bool abrir)
    {
        try
        {
            var agora = DateTime.Now; var geral = new List<string>();
            Directory.CreateDirectory(pasta);
            var l = simVirtual ? Simulador.SoVirtual() : simular ? Simulador.Discos() : Leitor.Todos(geral);
            bool soVirtual = l.Count > 0;
            foreach (var d in l) if (d.Sit != Situacao.Virtual) soVirtual = false;
            bool remota = Espaco.PastaRemota(pasta);
            foreach (var d in l)
                foreach (var u in d.Unidades)
                {
                    if (!simular && !remota) Espaco.Carregar(pasta, u, agora);
                    Espaco.Calcular(u, agora);
                }
            int pior = 0; bool naoLido = l.Count == 0;
            foreach (var d in l)
            {
                Avaliador.Avaliar(d, Historico.Base(pasta, d, agora));
                if (!simular) Historico.Gravar(pasta, d, agora);      // disco ficticio nao entra nas estatisticas
                if (d.Sit == Situacao.NaoLido) naoLido = true;
                if (d.Sit == Situacao.Atencao) pior = Math.Max(pior, 1);
                if (d.Sit == Situacao.Ruim) pior = 2;
                Console.WriteLine("[" + Saida.Nome(d.Sit) + "] " + (d.Numero >= 0 ? "Disco " + d.Numero : "RAID") + " " + d.Modelo + " " + d.Letras + (d.Lido ? " - lido por " + d.Caminho : ""));
                foreach (var m in d.Msg) Console.WriteLine("    " + m);
                foreach (var u in d.Unidades)
                {
                    if (u.Critica) pior = 2;
                    Console.WriteLine("    " + u.Letra + (u.Critica ? " CRÍTICO! " : " ") + u.Texto);
                }
            }
            // So disco virtual: nao grava o TXT (para ninguem ler como disco com problema) e nao toca no resultado que vier do servidor fisico.
            string html = Path.Combine(pasta, soVirtual ? "saude-disco-virtual.html" : "saude-disco.html"), txt = Path.Combine(pasta, "saude-disco.txt");
            File.WriteAllText(html, Saida.Html(l, geral, agora, simular), new UTF8Encoding(true));
            if (soVirtual) ApagarTxtDaqui(txt);
            else Gravar(txt, Saida.Txt(l, agora));
            if (!remota || simular) Gravar(Path.Combine(pasta, "espaco-disco.txt"), Saida.TxtEspaco(l, agora));
            Console.WriteLine("Relatório: " + html);
            Console.WriteLine(soVirtual ? "Só há disco virtual: o saude-disco.txt não foi gravado." : "Arquivo de integração: " + txt);
            Console.WriteLine(remota && !simular ? "Pasta de outro computador: o espaço em disco não foi gravado." : "Espaço em disco: " + Path.Combine(pasta, "espaco-disco.txt"));
            if (abrir) Process.Start(new ProcessStartInfo(html) { UseShellExecute = true });
            return pior > 0 ? pior : soVirtual ? 4 : naoLido ? 3 : 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("Erro: " + ex.Message);
            try { File.WriteAllText(Path.Combine(pasta, "saude-disco-erro.txt"), DateTime.Now + "\r\n" + ex); } catch { }
            return 9;
        }
    }
}
