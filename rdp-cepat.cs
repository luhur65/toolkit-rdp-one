// RDP Cepat - login RDP sekali klik, dengan password dari file atau API rotasi.
//
// Daftar server, akun, dan sumber password dibaca dari konfigurasi.json di samping exe.
// Tidak ada nama server atau password di kode ini. Format file dan API: lihat README.md.
//
// Build: klik dua kali build.cmd (memakai compiler bawaan Windows, tidak perlu instal apa pun).
//
// Shortcut langsung login:
//   rdp.exe "Server Cabang A" administrator
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml.Serialization;

[assembly: AssemblyTitle("RDP Cepat")]
[assembly: AssemblyProduct("RDP Cepat")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace RdpCepat
{
    // ---------------------------------------------------------------- Konfigurasi

    public class Server
    {
        public string Nama = "";
        public string Alamat = "";
        public Server() { }
        public Server(string nama, string alamat) { Nama = nama; Alamat = alamat; }
    }

    public class Akun
    {
        public string Nama = "";
        [XmlElement("DariFile")]
        public bool Rotasi;     // true: password dari sumber rotasi, false: password bersama
        public Akun() { }
        public Akun(string nama, bool rotasi) { Nama = nama; Rotasi = rotasi; }
    }

    // Isi konfigurasi.json. Tidak memuat rahasia, jadi aman dibagikan bersama exe ke rekan satu kantor.
    // Atribut Xml hanya untuk mengimpor pengaturan versi lama.
    public class Konfigurasi
    {
        public bool PakaiApi;
        public string FilePassword = "password-rdp.txt";
        public string UrlApi = "";
        public int BatasJam = 24;
        public bool DomainOtomatis = true;
        public string Domain = "";
        public List<Akun> DaftarAkun = new List<Akun>();
        public List<Server> DaftarServer = new List<Server>();

        static readonly string FolderExe = Path.GetDirectoryName(Application.ExecutablePath);
        public static readonly string Lokasi = Path.Combine(FolderExe, "konfigurasi.json");

        public static Konfigurasi Muat()
        {
            ImporVersiLama();
            Konfigurasi k = new Konfigurasi();
            if (!File.Exists(Lokasi))
            {
                k.DaftarAkun.Add(new Akun("administrator", false));
                return k;
            }

            Dictionary<string, object> d = Json.Urai(File.ReadAllText(Lokasi), "konfigurasi.json");
            string sumber = Json.Teks(d, "sumber").Trim().ToLowerInvariant();
            if (sumber != "file" && sumber != "api" && sumber != "")
                throw new Exception("konfigurasi.json: \"sumber\" harus \"file\" atau \"api\".");
            k.PakaiApi = sumber == "api";
            if (Json.Teks(d, "file") != "") k.FilePassword = Json.Teks(d, "file").Trim();
            k.UrlApi = Json.Teks(d, "url_api").Trim();
            int jam;
            if (int.TryParse(Json.Teks(d, "batas_jam"), out jam) && jam > 0) k.BatasJam = jam;
            string domain = d.ContainsKey("domain") ? Json.Teks(d, "domain").Trim() : "otomatis";
            k.DomainOtomatis = domain.Equals("otomatis", StringComparison.OrdinalIgnoreCase);
            if (!k.DomainOtomatis) k.Domain = domain;

            foreach (Dictionary<string, object> a in Json.Daftar(d, "akun"))
                k.DaftarAkun.Add(new Akun(Json.Teks(a, "nama").Trim(),
                    Json.Teks(a, "password").Trim().Equals("rotasi", StringComparison.OrdinalIgnoreCase)));
            foreach (Dictionary<string, object> v in Json.Daftar(d, "server"))
                k.DaftarServer.Add(new Server(Json.Teks(v, "nama").Trim(), Json.Teks(v, "alamat").Trim()));
            k.Periksa();
            return k;
        }

        // Aturan yang sama untuk isi file dan isi form Pengaturan.
        public void Periksa()
        {
            if (PakaiApi) SumberApi.PeriksaUrl(UrlApi);
            HashSet<string> dipakai = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Server v in DaftarServer)
            {
                if (v.Nama == "") throw new Exception("Server dengan alamat \"" + v.Alamat + "\" belum diberi nama.");
                if (Regex.IsMatch(v.Alamat, @"[\s""/]"))
                    throw new Exception("Alamat " + v.Nama + " tidak boleh berisi spasi, kutip, atau garis miring.");
                if (!dipakai.Add(v.Nama)) throw new Exception("Nama server " + v.Nama + " dipakai dua kali.");
            }
            dipakai.Clear();
            foreach (Akun a in DaftarAkun)
            {
                if (a.Nama == "") throw new Exception("Ada akun yang belum diberi nama.");
                if (!dipakai.Add(a.Nama)) throw new Exception("Akun " + a.Nama + " dipakai dua kali.");
            }
            if (DaftarAkun.Count == 0) throw new Exception("Isi minimal satu akun.");
        }

        public void Simpan()
        {
            List<string> akun = new List<string>(), server = new List<string>();
            foreach (Akun a in DaftarAkun)
                akun.Add("    { \"nama\": " + Json.Kutip(a.Nama) + ", \"password\": " + Json.Kutip(a.Rotasi ? "rotasi" : "bersama") + " }");
            foreach (Server v in DaftarServer)
                server.Add("    { \"nama\": " + Json.Kutip(v.Nama) + ", \"alamat\": " + Json.Kutip(v.Alamat) + " }");
            string isi = "{\r\n"
                + "  \"sumber\": " + Json.Kutip(PakaiApi ? "api" : "file") + ",\r\n"
                + "  \"file\": " + Json.Kutip(FilePassword) + ",\r\n"
                + "  \"url_api\": " + Json.Kutip(UrlApi) + ",\r\n"
                + "  \"batas_jam\": " + BatasJam + ",\r\n"
                + "  \"domain\": " + Json.Kutip(DomainOtomatis ? "otomatis" : Domain) + ",\r\n"
                + "  \"akun\": [\r\n" + string.Join(",\r\n", akun.ToArray()) + "\r\n  ],\r\n"
                + "  \"server\": [\r\n" + string.Join(",\r\n", server.ToArray()) + "\r\n  ]\r\n"
                + "}\r\n";
            try { File.WriteAllText(Lokasi, isi); }
            catch (UnauthorizedAccessException)
            {
                throw new Exception("Tidak bisa menulis " + Lokasi
                    + "\n\nFolder ini hanya bisa dibaca. Minta pengelola aplikasi mengubah konfigurasi.json.");
            }
        }

        // Versi 1.0 menyimpan pengaturan per user di config.xml. Diimpor sekali saja.
        static void ImporVersiLama()
        {
            string lama = Path.Combine(Rahasia.Folder, "config.xml");
            if (!File.Exists(lama)) return;
            Konfigurasi k;
            using (StreamReader r = new StreamReader(lama))
                k = (Konfigurasi)new XmlSerializer(typeof(Konfigurasi)).Deserialize(r);
            k.Simpan();
            File.Copy(lama, lama + ".lama", true);
            File.Delete(lama);
        }

        // Nama PC dibaca saat aplikasi berjalan, jadi exe bisa disalin ke PC lain tanpa build ulang.
        public string DomainDipakai
        {
            get { return DomainOtomatis ? Environment.MachineName : Domain; }
        }

        // Path relatif dihitung dari folder tempat exe berada.
        public string PathFilePassword
        {
            get { return Path.Combine(FolderExe, FilePassword); }
        }
    }

    static class Json
    {
        // Pesan asli dari parser tidak ditampilkan, karena bisa memuat isi file termasuk password.
        public static Dictionary<string, object> Urai(string teks, string asal)
        {
            object o = null;
            try { o = new JavaScriptSerializer().DeserializeObject(teks); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d == null) throw new Exception(asal + " bukan JSON yang valid. Periksa koma, kutip, dan tanda \\ (harus ditulis \\\\).");
            return d;
        }

        public static string Teks(Dictionary<string, object> d, string kunci)
        {
            object v;
            return d.TryGetValue(kunci, out v) ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }

        public static List<Dictionary<string, object>> Daftar(Dictionary<string, object> d, string kunci)
        {
            List<Dictionary<string, object>> hasil = new List<Dictionary<string, object>>();
            object v;
            object[] isi = d.TryGetValue(kunci, out v) ? v as object[] : null;
            if (isi == null) return hasil;
            foreach (object o in isi)
            {
                Dictionary<string, object> baris = o as Dictionary<string, object>;
                if (baris != null) hasil.Add(baris);
            }
            return hasil;
        }

        public static string Kutip(string teks) { return new JavaScriptSerializer().Serialize(teks); }
    }

    // ---------------------------------------------------------------- Rahasia

    // Password bersama dan token API. Dienkripsi DPAPI per user: hanya bisa dibuka oleh user Windows
    // ini di PC ini, dan disimpan di luar folder aplikasi supaya tidak ikut tersalin atau masuk git.
    static class Rahasia
    {
        public const string SandiBersama = "sandi-bersama", TokenApi = "token-api";

        public static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "rdp-cepat");

        static string Lokasi(string nama) { return Path.Combine(Folder, nama + ".txt"); }

        public static void Simpan(string nama, string isi)
        {
            byte[] acak = ProtectedData.Protect(Encoding.Unicode.GetBytes(isi), null, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Lokasi(nama), BitConverter.ToString(acak).Replace("-", "").ToLowerInvariant());
        }

        // null kalau belum ada, atau kalau berasal dari PC atau user lain.
        public static string Baca(string nama)
        {
            if (!File.Exists(Lokasi(nama))) return null;
            try
            {
                string hex = File.ReadAllText(Lokasi(nama)).Trim();
                byte[] acak = new byte[hex.Length / 2];
                for (int i = 0; i < acak.Length; i++) acak[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                return Encoding.Unicode.GetString(ProtectedData.Unprotect(acak, null, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException) { return null; }
            catch (FormatException) { return null; }
        }
    }

    // ---------------------------------------------------------------- Sumber password rotasi

    class EntriPassword
    {
        public string Server;
        public string Akun;         // null: berlaku untuk semua akun yang memakai rotasi (format txt)
        public string Password;
        public DateTime? Waktu;
    }

    // Untuk menambah sumber baru (misalnya vault), cukup buat satu class lagi yang memenuhi ini.
    interface ISumberPassword
    {
        // Melempar Exception dengan pesan yang bisa dibaca pengguna kalau password tidak didapat.
        EntriPassword Ambil(string server, string akun);
    }

    class DataRotasi
    {
        public readonly List<EntriPassword> Isi = new List<EntriPassword>();

        static readonly Regex PolaSandi = new Regex(@"^\s*\*(.+?)\*\s*:\s*`(.+)`\s*$");
        static readonly Regex PolaWaktu = new Regex(@"^\s*Waktu\s*:\s*(\d{2}:\d{2}:\d{2} \d{2}-\d{2}-\d{4})");

        // Pesan chat: baris "Waktu : HH:mm:ss dd-MM-yyyy", lalu baris *Nama Server* : `password`
        public static DataRotasi DariTxt(string teks)
        {
            DataRotasi d = new DataRotasi();
            DateTime? waktu = null;
            foreach (string baris in teks.Split('\n'))
            {
                Match m = PolaSandi.Match(baris);
                if (m.Success)
                {
                    EntriPassword e = new EntriPassword();
                    e.Server = m.Groups[1].Value.Trim();
                    e.Password = m.Groups[2].Value;
                    e.Waktu = waktu;
                    d.Isi.Add(e);
                    continue;
                }
                m = PolaWaktu.Match(baris);
                DateTime t;
                if (m.Success && DateTime.TryParseExact(m.Groups[1].Value, "HH:mm:ss dd-MM-yyyy",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out t))
                    waktu = t;
            }
            return d;
        }

        public static DataRotasi DariJson(string teks, string asal)
        {
            Dictionary<string, object> akar = Json.Urai(teks, asal);
            string versi = Json.Teks(akar, "versi");
            if (versi != "1") throw new Exception(asal + ": \"versi\" harus 1, tetapi isinya \"" + versi + "\".");

            DataRotasi d = new DataRotasi();
            foreach (Dictionary<string, object> b in Json.Daftar(akar, "data"))
            {
                EntriPassword e = new EntriPassword();
                e.Server = Json.Teks(b, "server").Trim();
                e.Akun = Json.Teks(b, "akun").Trim();
                e.Password = Json.Teks(b, "password");
                DateTimeOffset t;
                if (DateTimeOffset.TryParse(Json.Teks(b, "diganti_pada"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out t))
                    e.Waktu = t.LocalDateTime;
                if (e.Password != "") d.Isi.Add(e);
            }
            return d;
        }

        // Kalau ada beberapa entri yang cocok, yang paling bawah yang dipakai.
        public EntriPassword Cari(string server, string akun)
        {
            return Isi.FindLast(delegate(EntriPassword e)
            {
                return e.Server.Equals(server, StringComparison.OrdinalIgnoreCase)
                    && (e.Akun == null || e.Akun.Equals(akun, StringComparison.OrdinalIgnoreCase));
            });
        }

        public DateTime? WaktuTerbaru
        {
            get
            {
                DateTime? t = null;
                foreach (EntriPassword e in Isi) if (e.Waktu.HasValue && (t == null || e.Waktu > t)) t = e.Waktu;
                return t;
            }
        }
    }

    // File txt atau JSON. Jenisnya dikenali dari isinya, jadi tidak perlu dipilih.
    class SumberFile : ISumberPassword
    {
        readonly string path;
        public SumberFile(string path) { this.path = path; }

        public DataRotasi Baca()
        {
            if (!File.Exists(path)) throw new Exception("File password tidak ada:\n" + path + "\n\nPilih filenya di Pengaturan.");
            string teks;
            using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (StreamReader r = new StreamReader(f)) teks = r.ReadToEnd();
            return teks.TrimStart().StartsWith("{", StringComparison.Ordinal)
                ? DataRotasi.DariJson(teks, Path.GetFileName(path)) : DataRotasi.DariTxt(teks);
        }

        public EntriPassword Ambil(string server, string akun)
        {
            EntriPassword e = Baca().Cari(server, akun);
            if (e == null)
                throw new Exception("Password " + akun + " untuk \"" + server + "\" tidak ditemukan di:\n" + path
                    + "\n\nNama server di Pengaturan harus sama dengan nama di file.");
            return e;
        }
    }

    class TokenDitolakException : Exception { }

    // GET <url>?server=...&akun=...  dengan header  Authorization: Bearer <token>
    // Hanya satu password yang diminta, dan tidak disimpan ke file.
    class SumberApi : ISumberPassword
    {
        const int BATAS_WAKTU_MS = 5000;
        readonly string url, token;
        public SumberApi(string url, string token) { this.url = url; this.token = token; }

        public static void PeriksaUrl(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) throw new Exception("Alamat API belum diisi dengan benar.");
            if (u.Scheme != "https" && !(u.Scheme == "http" && u.IsLoopback))
                throw new Exception("Alamat API harus memakai https, supaya password tidak terkirim tanpa enkripsi.");
        }

        public EntriPassword Ambil(string server, string akun)
        {
            PeriksaUrl(url);
            string host = new Uri(url).Host;
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url + (url.IndexOf('?') < 0 ? "?" : "&")
                + "server=" + Uri.EscapeDataString(server) + "&akun=" + Uri.EscapeDataString(akun));
            r.Timeout = BATAS_WAKTU_MS;
            r.ReadWriteTimeout = BATAS_WAKTU_MS;
            r.AllowAutoRedirect = false;    // token tidak boleh ikut terkirim ke alamat lain
            r.Accept = "application/json";
            r.Headers["Authorization"] = "Bearer " + token;

            string teks;
            try
            {
                using (HttpWebResponse j = (HttpWebResponse)r.GetResponse())
                {
                    if (j.StatusCode != HttpStatusCode.OK) throw new Exception("API " + host + " menjawab kode " + (int)j.StatusCode + ".");
                    using (StreamReader s = new StreamReader(j.GetResponseStream())) teks = s.ReadToEnd();
                }
            }
            catch (WebException e)
            {
                HttpWebResponse j = e.Response as HttpWebResponse;
                if (j == null) throw new Exception("API " + host + " tidak terjangkau.\n\n" + e.Message);
                int kode = (int)j.StatusCode;
                j.Close();
                if (kode == 401 || kode == 403) throw new TokenDitolakException();
                if (kode == 404) throw new Exception("API tidak mengenal " + akun + " di \"" + server
                    + "\", atau alamat API-nya salah / workflow-nya belum aktif.");
                throw new Exception("API " + host + " menjawab kode " + kode + ".");
            }

            EntriPassword hasil = DataRotasi.DariJson(teks, "Jawaban API").Cari(server, akun);
            if (hasil == null) throw new Exception("Jawaban API tidak memuat password " + akun + " untuk \"" + server + "\".");
            return hasil;
        }
    }

    // ---------------------------------------------------------------- Kredensial Windows

    // Kredensial ditulis lewat API Windows, bukan "cmdkey /pass:...", supaya password
    // tidak muncul di command line dan karakter seperti % & " tidak bermasalah.
    static class KredensialWindows
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            public string TargetName;
            public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        const uint GENERIC = 1, DOMAIN_PASSWORD = 2, PERSIST_LOCAL_MACHINE = 2;

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref CREDENTIAL cred, uint flags);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredDelete(string target, uint type, uint flags);

        public static void Timpa(string target, string user, string sandi)
        {
            CredDelete(target, GENERIC, 0);
            CredDelete(target, DOMAIN_PASSWORD, 0);

            IntPtr blob = Marshal.StringToCoTaskMemUni(sandi);
            try
            {
                CREDENTIAL c = new CREDENTIAL();
                c.Type = GENERIC;
                c.TargetName = target;
                c.CredentialBlob = blob;
                c.CredentialBlobSize = (uint)(sandi.Length * 2);
                c.Persist = PERSIST_LOCAL_MACHINE;
                c.UserName = user;
                if (!CredWrite(ref c, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { Marshal.ZeroFreeCoTaskMemUnicode(blob); }
        }
    }

    // ---------------------------------------------------------------- Login

    static class Rdp
    {
        // Mengembalikan false kalau dibatalkan pengguna.
        public static bool Login(IWin32Window pemilik, Konfigurasi k, Server server, Akun akun)
        {
            string sandi = akun.Rotasi ? SandiRotasi(pemilik, k, server, akun) : SandiBersama(pemilik, k);
            if (string.IsNullOrEmpty(sandi)) return false;

            string user = akun.Nama;
            if (k.DomainDipakai != "" && user.IndexOfAny(new[] { '\\', '@' }) < 0) user = k.DomainDipakai + "\\" + user;

            string host = Regex.Replace(server.Alamat, @":\d+$", "");
            KredensialWindows.Timpa("TERMSRV/" + host, user, sandi);
            Process.Start("mstsc.exe", "/v:" + server.Alamat);
            return true;
        }

        static string SandiRotasi(IWin32Window pemilik, Konfigurasi k, Server server, Akun akun)
        {
            EntriPassword e = k.PakaiApi ? DariApi(pemilik, k, server, akun)
                : new SumberFile(k.PathFilePassword).Ambil(server.Nama, akun.Nama);
            if (e == null) return null;

            if (Lama(e.Waktu, k) && MessageBox.Show(pemilik,
                    "Password ini dibuat " + e.Waktu.Value.ToString("dd-MM-yyyy HH:mm")
                    + ", lebih dari " + k.BatasJam + " jam lalu. Mungkin sudah diganti.\n\nTetap login?",
                    "RDP Cepat", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return null;
            return e.Password;
        }

        // null kalau pengguna batal mengisi token.
        static EntriPassword DariApi(IWin32Window pemilik, Konfigurasi k, Server server, Akun akun)
        {
            string token = Rahasia.Baca(Rahasia.TokenApi);
            while (true)
            {
                if (token == null)
                {
                    if (!TanyaToken(pemilik)) return null;
                    token = Rahasia.Baca(Rahasia.TokenApi);
                }
                try
                {
                    Cursor.Current = Cursors.WaitCursor;
                    return new SumberApi(k.UrlApi, token).Ambil(server.Nama, akun.Nama);
                }
                catch (TokenDitolakException)
                {
                    MessageBox.Show(pemilik, "Token ditolak oleh API. Masukkan token yang baru.", "RDP Cepat",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    token = null;
                }
                finally { Cursor.Current = Cursors.Default; }
            }
        }

        static string SandiBersama(IWin32Window pemilik, Konfigurasi k)
        {
            string sandi = Rahasia.Baca(Rahasia.SandiBersama);
            if (sandi != null) return sandi;
            return TanyaSandiBersama(pemilik, k.DaftarAkun) ? Rahasia.Baca(Rahasia.SandiBersama) : null;
        }

        public static bool Lama(DateTime? waktu, Konfigurasi k)
        {
            return waktu.HasValue && (DateTime.Now - waktu.Value).TotalHours > k.BatasJam;
        }

        public static bool TanyaToken(IWin32Window pemilik)
        {
            return FormRahasia.Tanya(pemilik, "Token API", "Token API milik Anda:", Rahasia.TokenApi);
        }

        public static bool TanyaSandiBersama(IWin32Window pemilik, List<Akun> daftar)
        {
            List<string> nama = new List<string>();
            foreach (Akun a in daftar) if (!a.Rotasi && a.Nama != "") nama.Add(a.Nama);
            return FormRahasia.Tanya(pemilik, "Password bersama", "Password untuk "
                + (nama.Count == 0 ? "akun bersama" : string.Join(", ", nama.ToArray())) + ", berlaku di semua server:", Rahasia.SandiBersama);
        }
    }

    // ---------------------------------------------------------------- Tampilan

    static class Ui
    {
        static float skala = 1;
        public static readonly Font Huruf = new Font("Segoe UI", 9.75f);

        public static void Siapkan()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) skala = g.DpiX / 96f;
        }

        public static int S(int px) { return (int)Math.Round(px * skala); }

        public static void Dasar(Form f, string judul, int lebar, int tinggi)
        {
            f.Text = judul;
            f.Font = Huruf;
            f.AutoScaleMode = AutoScaleMode.None;
            f.ClientSize = new Size(S(lebar), S(tinggi));
            f.Padding = new Padding(S(12));
            try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { }
        }

        public static Button Tombol(string teks, EventHandler klik)
        {
            Button b = new Button();
            b.Text = teks;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.MinimumSize = new Size(S(88), S(30));
            b.Padding = new Padding(S(6), 0, S(6), 0);
            if (klik != null) b.Click += klik;
            return b;
        }

        public static Label Teks(string teks)
        {
            Label l = new Label();
            l.Text = teks;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            return l;
        }

        // Label selebar jendela, untuk teks yang berubah-ubah.
        public static Label Baris(string teks)
        {
            Label l = new Label();
            l.Text = teks;
            l.AutoSize = false;
            l.AutoEllipsis = true;
            l.Height = S(26);
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            return l;
        }

        public static DataGridView Tabel()
        {
            DataGridView g = new DataGridView();
            g.Dock = DockStyle.Fill;
            g.BackgroundColor = SystemColors.Window;
            g.BorderStyle = BorderStyle.FixedSingle;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.GridColor = Color.Gainsboro;
            g.RowHeadersVisible = false;
            g.AllowUserToResizeRows = false;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = S(28);
            g.RowTemplate.Height = S(28);
            return g;
        }

        public static void Galat(IWin32Window pemilik, Exception e)
        {
            MessageBox.Show(pemilik, e.Message, "RDP Cepat", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Jendela utama: satu baris per server, satu tombol per akun.
    class FormUtama : Form
    {
        Konfigurasi k;
        DateTime waktuKonfigurasi = File.GetLastWriteTimeUtc(Konfigurasi.Lokasi);
        readonly DataGridView tabel = Ui.Tabel();
        readonly Label infoFile = Ui.Baris("");
        readonly Label status = Ui.Baris("Klik nama akun untuk login.");

        public FormUtama(Konfigurasi konfigurasi)
        {
            k = konfigurasi;
            Ui.Dasar(this, "RDP Cepat", 680, 590);
            MinimumSize = new Size(Ui.S(520), Ui.S(320));
            StartPosition = FormStartPosition.CenterScreen;

            tabel.ReadOnly = true;
            tabel.AllowUserToAddRows = false;
            tabel.AllowUserToDeleteRows = false;
            tabel.ColumnHeadersVisible = false;
            tabel.MultiSelect = false;
            tabel.RowTemplate.Height = Ui.S(36);
            tabel.DefaultCellStyle.SelectionBackColor = SystemColors.Window;
            tabel.DefaultCellStyle.SelectionForeColor = SystemColors.ControlText;
            tabel.CellContentClick += KlikTabel;

            TableLayoutPanel atas = new TableLayoutPanel();
            atas.Dock = DockStyle.Fill;
            atas.AutoSize = true;
            atas.ColumnCount = 2;
            atas.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            atas.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            atas.Controls.Add(infoFile, 0, 0);
            atas.Controls.Add(Ui.Tombol("Pengaturan", delegate { BukaPengaturan(); }), 1, 0);

            TableLayoutPanel isi = new TableLayoutPanel();
            isi.Dock = DockStyle.Fill;
            isi.ColumnCount = 1;
            isi.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            isi.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            isi.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            isi.Controls.Add(atas, 0, 0);
            isi.Controls.Add(tabel, 0, 1);
            isi.Controls.Add(status, 0, 2);
            Controls.Add(isi);

            // Kedua file bisa diubah di luar aplikasi, jadi dicek setiap jendela aktif lagi.
            Activated += delegate { MuatUlangKalauBerubah(); PerbaruiInfoSumber(); };
            IsiTabel();
        }

        void IsiTabel()
        {
            tabel.Columns.Clear();
            tabel.Columns.Add("nama", "Server");
            tabel.Columns.Add("alamat", "Alamat");
            tabel.Columns[0].FillWeight = 130;
            tabel.Columns[1].FillWeight = 130;
            tabel.Columns[1].DefaultCellStyle.ForeColor = Color.DimGray;
            tabel.Columns[1].DefaultCellStyle.SelectionForeColor = Color.DimGray;
            foreach (Akun a in k.DaftarAkun)
            {
                DataGridViewButtonColumn kolom = new DataGridViewButtonColumn();
                kolom.Text = a.Nama;
                kolom.UseColumnTextForButtonValue = true;
                kolom.Tag = a;
                kolom.DefaultCellStyle.Padding = new Padding(Ui.S(3));
                tabel.Columns.Add(kolom);
            }
            foreach (Server s in k.DaftarServer)
            {
                int i = tabel.Rows.Add(s.Nama, s.Alamat == "" ? "(belum diisi)" : s.Alamat);
                tabel.Rows[i].Tag = s;
            }
            tabel.ClearSelection();
            if (k.DaftarServer.Count == 0) status.Text = "Belum ada server. Klik Pengaturan untuk menambah.";
        }

        void MuatUlangKalauBerubah()
        {
            DateTime waktu = File.GetLastWriteTimeUtc(Konfigurasi.Lokasi);
            if (waktu == waktuKonfigurasi) return;
            waktuKonfigurasi = waktu;
            try
            {
                k = Konfigurasi.Muat();
                status.Text = "konfigurasi.json dimuat ulang.";
                IsiTabel();
            }
            catch (Exception e) { status.Text = e.Message; }
        }

        void PerbaruiInfoSumber()
        {
            infoFile.ForeColor = SystemColors.ControlText;
            if (k.DaftarAkun.TrueForAll(delegate(Akun a) { return !a.Rotasi; })) { infoFile.Text = ""; return; }
            if (k.PakaiApi) { infoFile.Text = "Password rotasi: API " + new Uri(k.UrlApi).Host; return; }

            infoFile.ForeColor = Color.Firebrick;
            if (!File.Exists(k.PathFilePassword))
            {
                infoFile.Text = "File password belum ada: " + Path.GetFileName(k.PathFilePassword);
                return;
            }
            try
            {
                DataRotasi d = new SumberFile(k.PathFilePassword).Baca();
                if (d.Isi.Count == 0) { infoFile.Text = "Tidak ada password yang terbaca di file."; return; }

                DateTime? waktu = d.WaktuTerbaru;
                bool lama = Rdp.Lama(waktu, k);
                infoFile.Text = "File password: " + (waktu.HasValue ? waktu.Value.ToString("dd-MM-yyyy HH:mm") : "tanpa waktu")
                    + (lama ? " (mungkin sudah diganti)" : "");
                if (!lama) infoFile.ForeColor = SystemColors.ControlText;
            }
            catch (Exception e) { infoFile.Text = "File password tidak bisa dibaca: " + e.Message; }
        }

        void KlikTabel(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            Akun akun = tabel.Columns[e.ColumnIndex].Tag as Akun;
            Server server = tabel.Rows[e.RowIndex].Tag as Server;
            if (akun == null || server == null) return;

            if (server.Alamat == "")
            {
                if (MessageBox.Show(this, "Alamat " + server.Nama + " belum diisi. Buka Pengaturan sekarang?", "RDP Cepat",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) BukaPengaturan();
                return;
            }
            try
            {
                status.Text = Rdp.Login(this, k, server, akun)
                    ? DateTime.Now.ToString("HH:mm:ss") + "  Membuka " + server.Nama + " sebagai " + akun.Nama
                    : "Login dibatalkan.";
            }
            catch (Exception ex) { Ui.Galat(this, ex); }
        }

        void BukaPengaturan()
        {
            using (FormPengaturan f = new FormPengaturan(k))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                k = f.Hasil;
                waktuKonfigurasi = File.GetLastWriteTimeUtc(Konfigurasi.Lokasi);
                status.Text = "Pengaturan tersimpan.";
                IsiTabel();
                PerbaruiInfoSumber();
            }
        }
    }

    class FormPengaturan : Form
    {
        const string ROTASI = "Rotasi (file / API)", BERSAMA = "Password bersama";

        public Konfigurasi Hasil;
        readonly ComboBox sumberRotasi = new ComboBox();
        readonly TextBox filePassword = new TextBox();
        readonly TextBox urlApi = new TextBox();
        readonly TextBox domain = new TextBox();
        readonly CheckBox domainOtomatis = new CheckBox();
        readonly NumericUpDown batasJam = new NumericUpDown();
        readonly DataGridView server = Ui.Tabel();
        readonly DataGridView akun = Ui.Tabel();

        public FormPengaturan(Konfigurasi k)
        {
            Hasil = k;
            Ui.Dasar(this, "Pengaturan RDP Cepat", 640, 700);
            MinimumSize = new Size(Ui.S(540), Ui.S(580));
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowInTaskbar = false;

            sumberRotasi.DropDownStyle = ComboBoxStyle.DropDownList;
            sumberRotasi.Items.AddRange(new object[] { "File txt atau JSON", "API" });
            sumberRotasi.SelectedIndex = k.PakaiApi ? 1 : 0;
            sumberRotasi.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            urlApi.Text = k.UrlApi;
            urlApi.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            filePassword.Text = k.FilePassword;
            filePassword.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            domain.Text = k.DomainDipakai;
            domain.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            domain.Enabled = !k.DomainOtomatis;
            domainOtomatis.Text = "Otomatis";
            domainOtomatis.AutoSize = true;
            domainOtomatis.Anchor = AnchorStyles.Left;
            domainOtomatis.Checked = k.DomainOtomatis;
            domainOtomatis.CheckedChanged += delegate
            {
                domain.Enabled = !domainOtomatis.Checked;
                if (domainOtomatis.Checked) domain.Text = Environment.MachineName;
            };
            batasJam.Minimum = 1;
            batasJam.Maximum = 8760;
            batasJam.Value = Math.Min(8760, Math.Max(1, k.BatasJam));
            batasJam.Width = Ui.S(70);

            server.EditMode = DataGridViewEditMode.EditOnEnter;
            server.Columns.Add("nama", "Nama (sama dengan di file)");
            server.Columns.Add("alamat", "Alamat: host, IP, atau host:port");
            foreach (Server s in k.DaftarServer) server.Rows.Add(s.Nama, s.Alamat);

            akun.EditMode = DataGridViewEditMode.EditOnEnter;
            akun.Columns.Add("nama", "Nama akun");
            DataGridViewComboBoxColumn sumber = new DataGridViewComboBoxColumn();
            sumber.Name = "sumber";
            sumber.HeaderText = "Password diambil dari";
            sumber.Items.AddRange(ROTASI, BERSAMA);
            akun.Columns.Add(sumber);
            akun.DefaultValuesNeeded += delegate(object o, DataGridViewRowEventArgs e) { e.Row.Cells["sumber"].Value = BERSAMA; };
            akun.DataError += delegate(object o, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            foreach (Akun a in k.DaftarAkun) akun.Rows.Add(a.Nama, a.Rotasi ? ROTASI : BERSAMA);

            TableLayoutPanel umum = new TableLayoutPanel();
            umum.Dock = DockStyle.Fill;
            umum.AutoSize = true;
            umum.ColumnCount = 3;
            umum.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            umum.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            umum.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Button pilih = Ui.Tombol("Pilih...", PilihFile);
            Button token = Ui.Tombol("Token...", GantiToken);
            umum.Controls.Add(Ui.Teks("Sumber password rotasi"), 0, 0);
            umum.Controls.Add(sumberRotasi, 1, 0);
            umum.Controls.Add(Ui.Teks("File password"), 0, 1);
            umum.Controls.Add(filePassword, 1, 1);
            umum.Controls.Add(pilih, 2, 1);
            umum.Controls.Add(Ui.Teks("Alamat API"), 0, 2);
            umum.Controls.Add(urlApi, 1, 2);
            umum.Controls.Add(token, 2, 2);
            umum.Controls.Add(Ui.Teks("Domain / nama PC"), 0, 3);
            umum.Controls.Add(domain, 1, 3);
            umum.Controls.Add(domainOtomatis, 2, 3);
            umum.Controls.Add(Ui.Teks("Peringatan umur password"), 0, 4);
            EventHandler sesuaikan = delegate
            {
                bool api = sumberRotasi.SelectedIndex == 1;
                filePassword.Enabled = pilih.Enabled = !api;
                urlApi.Enabled = token.Enabled = api;
            };
            sumberRotasi.SelectedIndexChanged += sesuaikan;
            sesuaikan(null, null);
            FlowLayoutPanel umur = new FlowLayoutPanel();
            umur.AutoSize = true;
            umur.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            umur.WrapContents = false;
            umur.Anchor = AnchorStyles.Left;
            umur.Margin = Padding.Empty;
            umur.Controls.Add(batasJam);
            umur.Controls.Add(Ui.Teks("jam"));
            umum.Controls.Add(umur, 1, 4);

            Button simpan = Ui.Tombol("Simpan", Simpan);
            Button batal = Ui.Tombol("Batal", null);
            batal.DialogResult = DialogResult.Cancel;
            CancelButton = batal;
            TableLayoutPanel bawah = new TableLayoutPanel();
            bawah.Dock = DockStyle.Fill;
            bawah.AutoSize = true;
            bawah.ColumnCount = 4;
            bawah.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bawah.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bawah.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bawah.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bawah.Controls.Add(Ui.Tombol("Ganti password bersama...", GantiSandi), 0, 0);
            bawah.Controls.Add(simpan, 2, 0);
            bawah.Controls.Add(batal, 3, 0);

            TableLayoutPanel isi = new TableLayoutPanel();
            isi.Dock = DockStyle.Fill;
            isi.ColumnCount = 1;
            isi.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            isi.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            isi.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
            isi.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            isi.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
            isi.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            isi.Controls.Add(umum, 0, 0);
            isi.Controls.Add(Judul("Server", server), 0, 1);
            isi.Controls.Add(server, 0, 2);
            isi.Controls.Add(Judul("Akun", akun), 0, 3);
            isi.Controls.Add(akun, 0, 4);
            isi.Controls.Add(bawah, 0, 5);
            Controls.Add(isi);
        }

        static Control Judul(string teks, DataGridView g)
        {
            TableLayoutPanel p = new TableLayoutPanel();
            p.Dock = DockStyle.Fill;
            p.AutoSize = true;
            p.ColumnCount = 2;
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Label l = Ui.Teks(teks + " (isi baris kosong paling bawah untuk menambah)");
            p.Controls.Add(l, 0, 0);
            p.Controls.Add(Ui.Tombol("Hapus baris", delegate
            {
                if (g.CurrentRow != null && !g.CurrentRow.IsNewRow) g.Rows.Remove(g.CurrentRow);
            }), 1, 0);
            return p;
        }

        void PilihFile(object sender, EventArgs e)
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Pilih file password rotasi";
                d.Filter = "File password (*.txt;*.json)|*.txt;*.json|Semua file (*.*)|*.*";
                if (d.ShowDialog(this) == DialogResult.OK) filePassword.Text = d.FileName;
            }
        }

        void GantiToken(object sender, EventArgs e)
        {
            if (Rdp.TanyaToken(this)) Tersimpan("Token API tersimpan.");
        }

        void GantiSandi(object sender, EventArgs e)
        {
            akun.EndEdit();
            if (Rdp.TanyaSandiBersama(this, AkunDiTabel())) Tersimpan("Password bersama tersimpan.");
        }

        void Tersimpan(string pesan)
        {
            MessageBox.Show(this, pesan, "RDP Cepat", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        List<Akun> AkunDiTabel()
        {
            List<Akun> hasil = new List<Akun>();
            foreach (DataGridViewRow r in akun.Rows)
                if (Isi(r, "nama") != "") hasil.Add(new Akun(Isi(r, "nama"), Isi(r, "sumber") == ROTASI));
            return hasil;
        }

        static string Isi(DataGridViewRow r, string kolom)
        {
            return Convert.ToString(r.Cells[kolom].Value).Trim();
        }

        void Simpan(object sender, EventArgs e)
        {
            server.EndEdit();
            akun.EndEdit();
            try
            {
                Konfigurasi baru = new Konfigurasi();
                baru.PakaiApi = sumberRotasi.SelectedIndex == 1;
                baru.FilePassword = filePassword.Text.Trim().Trim('"');
                baru.UrlApi = urlApi.Text.Trim();
                baru.DomainOtomatis = domainOtomatis.Checked;
                baru.Domain = domain.Text.Trim().TrimEnd('\\');
                baru.BatasJam = (int)batasJam.Value;
                if (!baru.PakaiApi && baru.FilePassword == "") throw new Exception("File password belum diisi.");
                foreach (DataGridViewRow r in server.Rows)
                    if (Isi(r, "nama") != "" || Isi(r, "alamat") != "")
                        baru.DaftarServer.Add(new Server(Isi(r, "nama"), Isi(r, "alamat")));
                baru.DaftarAkun = AkunDiTabel();
                baru.Periksa();
                baru.Simpan();
                Hasil = baru;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { Ui.Galat(this, ex); }
        }
    }

    // Menanyakan satu password atau token, lalu menyimpannya terenkripsi.
    class FormRahasia : Form
    {
        readonly TextBox sandi = new TextBox();

        FormRahasia(string judul, string keterangan)
        {
            Ui.Dasar(this, judul, 420, 115);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            sandi.UseSystemPasswordChar = true;
            sandi.Dock = DockStyle.Fill;
            Button ok = Ui.Tombol("Simpan", null);
            ok.DialogResult = DialogResult.OK;
            ok.Enabled = false;
            Button batal = Ui.Tombol("Batal", null);
            batal.DialogResult = DialogResult.Cancel;
            sandi.TextChanged += delegate { ok.Enabled = sandi.TextLength > 0; };
            AcceptButton = ok;
            CancelButton = batal;

            FlowLayoutPanel tombol = new FlowLayoutPanel();
            tombol.Dock = DockStyle.Fill;
            tombol.AutoSize = true;
            tombol.FlowDirection = FlowDirection.RightToLeft;
            tombol.Controls.Add(batal);
            tombol.Controls.Add(ok);

            Label label = Ui.Teks(keterangan);
            label.MaximumSize = new Size(Ui.S(390), 0);
            TableLayoutPanel isi = new TableLayoutPanel();
            isi.Dock = DockStyle.Fill;
            isi.ColumnCount = 1;
            isi.Controls.Add(label, 0, 0);
            isi.Controls.Add(sandi, 0, 1);
            isi.Controls.Add(tombol, 0, 2);
            Controls.Add(isi);
        }

        // False kalau dibatalkan.
        public static bool Tanya(IWin32Window pemilik, string judul, string keterangan, string nama)
        {
            using (FormRahasia f = new FormRahasia(judul, keterangan))
            {
                // Tanpa jendela induk (mode shortcut), tampilkan di tengah layar dan di taskbar.
                if (pemilik == null) { f.StartPosition = FormStartPosition.CenterScreen; f.ShowInTaskbar = true; }
                if (f.ShowDialog(pemilik) != DialogResult.OK) return false;
                Rahasia.Simpan(nama, f.sandi.Text);
                return true;
            }
        }
    }

    // ---------------------------------------------------------------- Mulai

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Ui.Siapkan();
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;     // TLS 1.2
            try
            {
                Konfigurasi k = Konfigurasi.Muat();
                if (args.Length < 2) { Application.Run(new FormUtama(k)); return; }

                Server s = k.DaftarServer.Find(delegate(Server x) { return x.Nama.Equals(args[0], StringComparison.OrdinalIgnoreCase); });
                Akun a = k.DaftarAkun.Find(delegate(Akun x) { return x.Nama.Equals(args[1], StringComparison.OrdinalIgnoreCase); });
                if (s == null) throw new Exception("Server \"" + args[0] + "\" tidak ada di Pengaturan.");
                if (a == null) throw new Exception("Akun \"" + args[1] + "\" tidak ada di Pengaturan.");
                if (s.Alamat == "") throw new Exception("Alamat " + s.Nama + " belum diisi di Pengaturan.");
                Rdp.Login(null, k, s, a);
            }
            catch (Exception e) { Ui.Galat(null, e); }
        }
    }
}
