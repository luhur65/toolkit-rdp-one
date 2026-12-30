// RDP Cepat - login RDP sekali klik, dengan password dari file atau API rotasi.
//
// Daftar server, akun, dan sumber password dibaca dari konfigurasi.json di samping exe,
// atau dari folder bersama kalau file itu berisi "pusat".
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
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("RDP Cepat")]
[assembly: AssemblyProduct("RDP Cepat")]
[assembly: AssemblyVersion("1.3.0.0")]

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
        public bool Rotasi;     // true: password dari sumber rotasi, false: password bersama
        public Akun() { }
        public Akun(string nama, bool rotasi) { Nama = nama; Rotasi = rotasi; }

        // Akun berkuasa penuh diberi warna berbeda supaya tidak salah klik.
        public bool Istimewa
        {
            get { return Rotasi || Nama.Equals("administrator", StringComparison.OrdinalIgnoreCase); }
        }
    }

    // Isi konfigurasi.json. Tidak memuat rahasia, jadi aman dibagikan bersama exe ke rekan satu kantor.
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

        public DateTime Waktu;          // waktu ubah file saat dibaca, untuk mendeteksi perubahan oleh orang lain
        public bool DariSalinan;        // folder bersama tidak terjangkau, jadi memakai salinan terakhir

        const string NAMA_FILE = "konfigurasi.json";
        public static readonly string LokasiLokal = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), NAMA_FILE);
        static readonly string Salinan = Path.Combine(Rahasia.Folder, "konfigurasi-salinan.json");

        // File yang sedang dipakai: LokasiLokal, atau file di folder bersama yang ditunjuk "pusat" di dalamnya.
        static string lokasi = LokasiLokal;
        public static string Lokasi { get { return lokasi; } }
        public static bool Bersama { get { return lokasi != LokasiLokal; } }

        public static Konfigurasi Muat()
        {
            DateTime waktu = DateTime.MinValue;
            Konfigurasi k = new Konfigurasi();
            if (!File.Exists(LokasiLokal))
            {
                lokasi = LokasiLokal;
                k.DaftarAkun.Add(new Akun("administrator", false));
                return k;
            }

            Dictionary<string, object> d = Json.Urai(Berkas.Baca(LokasiLokal, out waktu), NAMA_FILE);
            string pusat = Json.Teks(d, "pusat").Trim();
            lokasi = pusat == "" ? LokasiLokal : pusat;
            if (Bersama)
            {
                string teks;
                try
                {
                    teks = Berkas.Baca(lokasi, out waktu);
                    d = Json.Urai(teks, NAMA_FILE + " di folder bersama");
                    TulisSalinan(teks);
                }
                catch (IOException e)
                {
                    if (!File.Exists(Salinan))
                        throw new Exception("Konfigurasi bersama tidak bisa dibaca:\n" + lokasi + "\n\n" + e.Message
                            + "\n\nAlamat itu tertulis sebagai \"pusat\" di:\n" + LokasiLokal);
                    d = Json.Urai(File.ReadAllText(Salinan), "Salinan " + NAMA_FILE);
                    waktu = DateTime.MinValue;
                    k.DariSalinan = true;
                }
            }
            k.Waktu = waktu;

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

        string KeJson(string pusat)
        {
            List<string> akun = new List<string>(), server = new List<string>();
            foreach (Akun a in DaftarAkun)
                akun.Add("    { \"nama\": " + Json.Kutip(a.Nama) + ", \"password\": " + Json.Kutip(a.Rotasi ? "rotasi" : "bersama") + " }");
            foreach (Server v in DaftarServer)
                server.Add("    { \"nama\": " + Json.Kutip(v.Nama) + ", \"alamat\": " + Json.Kutip(v.Alamat) + " }");
            return "{\r\n"
                + (pusat == "" ? "" : "  \"pusat\": " + Json.Kutip(pusat) + ",\r\n")
                + "  \"sumber\": " + Json.Kutip(PakaiApi ? "api" : "file") + ",\r\n"
                + "  \"file\": " + Json.Kutip(FilePassword) + ",\r\n"
                + "  \"url_api\": " + Json.Kutip(UrlApi) + ",\r\n"
                + "  \"batas_jam\": " + BatasJam + ",\r\n"
                + "  \"domain\": " + Json.Kutip(DomainOtomatis ? "otomatis" : Domain) + ",\r\n"
                + "  \"akun\": [\r\n" + string.Join(",\r\n", akun.ToArray()) + "\r\n  ],\r\n"
                + "  \"server\": [\r\n" + string.Join(",\r\n", server.ToArray()) + "\r\n  ]\r\n"
                + "}\r\n";
        }

        public void Simpan()
        {
            string isi = KeJson("");
            Waktu = Berkas.Tulis(Lokasi, isi, Waktu);
            if (Bersama) TulisSalinan(isi);
        }

        // Mulai memakai file di folder bersama. Kalau filenya belum ada, dibuat dari pengaturan ini.
        // Isi file lokal tetap disimpan di samping penunjuknya, supaya bisa kembali kapan saja.
        public Konfigurasi PindahKe(string tujuan)
        {
            DateTime waktu;
            if (Berkas.Ada(tujuan)) Json.Urai(Berkas.Baca(tujuan, out waktu), tujuan);
            else Berkas.Tulis(tujuan, KeJson(""), DateTime.MinValue);
            return TunjukKe(tujuan);
        }

        public Konfigurasi PakaiLokal() { return TunjukKe(""); }

        Konfigurasi TunjukKe(string pusat)
        {
            Berkas.Tulis(LokasiLokal, KeJson(pusat), null);
            return Muat();
        }

        static void TulisSalinan(string isi)
        {
            try
            {
                Directory.CreateDirectory(Rahasia.Folder);
                File.WriteAllText(Salinan, isi);
            }
            catch (IOException) { }     // salinan hanya cadangan
            catch (UnauthorizedAccessException) { }
        }

        // Nama PC dibaca saat aplikasi berjalan, jadi exe bisa disalin ke PC lain tanpa build ulang.
        public string DomainDipakai
        {
            get { return DomainOtomatis ? Environment.MachineName : Domain; }
        }

        // Path relatif dihitung dari folder konfigurasi.json yang sedang dipakai.
        public string PathFilePassword
        {
            get { return Path.Combine(Path.GetDirectoryName(Lokasi), FilePassword); }
        }
    }

    // Baca dan tulis file yang mungkin berada di folder jaringan. Folder jaringan yang mati bisa menahan
    // Windows puluhan detik, jadi setiap operasi dibatasi. Semua kegagalan menjadi IOException berpesan jelas.
    static class Berkas
    {
        const int BATAS_WAKTU_MS = 8000;

        public static bool Ada(string path)
        {
            return Jalankan<bool>(path, () => File.Exists(path));
        }

        public static string Baca(string path, out DateTime waktu)
        {
            DateTime t = DateTime.MinValue;
            string isi = Jalankan<string>(path, () =>
            {
                t = File.GetLastWriteTimeUtc(path);
                using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader r = new StreamReader(f)) return r.ReadToEnd();
            });
            waktu = t;
            return isi;
        }

        // saatDibaca: waktu ubah file ketika isinya dibaca. Kalau sudah berbeda, orang lain menyimpan lebih dulu
        // dan file tidak ditimpa. null: timpa tanpa memeriksa.
        public static DateTime Tulis(string path, string isi, DateTime? saatDibaca)
        {
            return Jalankan<DateTime>(path, () =>
            {
                if (saatDibaca.HasValue && File.Exists(path) && File.GetLastWriteTimeUtc(path) != saatDibaca.Value)
                    throw new IOException("File ini sudah diubah orang lain sejak Anda membukanya, jadi perubahan Anda belum disimpan.\n\n"
                        + "Tutup Pengaturan, tunggu daftar server diperbarui, lalu ulangi.");
                File.WriteAllText(path, isi);
                return File.GetLastWriteTimeUtc(path);
            });
        }

        // "rotate-*.json" menjadi file yang namanya paling akhir, cocok untuk nama bertanggal seperti rotate-2026-12-17.json.
        public static string Terbaru(string path)
        {
            if (path.IndexOfAny(new[] { '*', '?' }) < 0) return path;
            string[] cocok = Jalankan<string[]>(path, () => Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path)));
            if (cocok.Length == 0) throw new FileNotFoundException("File tidak ada:\n" + path);
            Array.Sort(cocok, StringComparer.OrdinalIgnoreCase);
            return cocok[cocok.Length - 1];
        }

        static T Jalankan<T>(string path, Func<T> kerja)
        {
            Task<T> t = Task.Run(kerja);
            try
            {
                if (t.Wait(BATAS_WAKTU_MS)) return t.Result;
            }
            catch (AggregateException e)
            {
                Exception asli = e.InnerException;
                if (asli is UnauthorizedAccessException)
                    throw new IOException("Anda tidak punya izin untuk membuka atau mengubah file ini:\n" + path);
                if (asli is FileNotFoundException) throw new FileNotFoundException("File tidak ada:\n" + path);
                if (asli is DirectoryNotFoundException)
                    throw new IOException("Folder tidak ada atau tidak terjangkau:\n" + Path.GetDirectoryName(path));
                throw asli is IOException ? asli : new IOException(asli.Message);
            }
            throw new IOException("Folder tidak menjawab dalam " + BATAS_WAKTU_MS / 1000 + " detik:\n" + Path.GetDirectoryName(path));
        }
    }

    // Favorit dan akun terakhir per server. Milik tiap user, jadi terpisah dari konfigurasi.json
    // yang dibagikan. Kalau filenya rusak atau hilang, aplikasi mulai lagi dari kosong.
    class Preferensi
    {
        static readonly string Lokasi = Path.Combine(Rahasia.Folder, "preferensi.json");
        readonly HashSet<string> favorit = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> terakhir = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public Preferensi()
        {
            try
            {
                if (!File.Exists(Lokasi)) return;
                foreach (Dictionary<string, object> b in Json.Daftar(Json.Urai(File.ReadAllText(Lokasi), "preferensi.json"), "server"))
                {
                    string nama = Json.Teks(b, "nama"), akun = Json.Teks(b, "akun");
                    if (Json.Teks(b, "favorit") == "True") favorit.Add(nama);
                    if (akun != "") terakhir[nama] = akun;
                }
            }
            catch (Exception) { }
        }

        public bool Favorit(Server s) { return favorit.Contains(s.Nama); }

        public void BalikFavorit(Server s)
        {
            if (!favorit.Remove(s.Nama)) favorit.Add(s.Nama);
            Simpan();
        }

        // Akun terakhir di server itu. Kalau belum pernah, akun biasa didahulukan daripada administrator.
        public Akun AkunUntuk(Server s, List<Akun> daftar)
        {
            string nama;
            Akun a = terakhir.TryGetValue(s.Nama, out nama)
                ? daftar.Find(delegate(Akun x) { return x.Nama.Equals(nama, StringComparison.OrdinalIgnoreCase); }) : null;
            return a ?? daftar.Find(delegate(Akun x) { return !x.Istimewa; }) ?? daftar[0];
        }

        public void CatatLogin(Server s, Akun a)
        {
            terakhir[s.Nama] = a.Nama;
            Simpan();
        }

        void Simpan()
        {
            HashSet<string> nama = new HashSet<string>(favorit, StringComparer.OrdinalIgnoreCase);
            nama.UnionWith(terakhir.Keys);
            List<string> baris = new List<string>();
            foreach (string n in nama)
            {
                string akun;
                terakhir.TryGetValue(n, out akun);
                baris.Add("    { \"nama\": " + Json.Kutip(n) + ", \"favorit\": " + (favorit.Contains(n) ? "true" : "false")
                    + ", \"akun\": " + Json.Kutip(akun ?? "") + " }");
            }
            try
            {
                Directory.CreateDirectory(Rahasia.Folder);
                File.WriteAllText(Lokasi, "{\r\n  \"server\": [\r\n" + string.Join(",\r\n", baris.ToArray()) + "\r\n  ]\r\n}\r\n");
            }
            catch (IOException) { }     // gagal mencatat favorit tidak boleh mengganggu login
            catch (UnauthorizedAccessException) { }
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

        public static List<string> DaftarTeks(Dictionary<string, object> d, string kunci)
        {
            List<string> hasil = new List<string>();
            object v;
            object[] isi = d.TryGetValue(kunci, out v) ? v as object[] : null;
            if (isi != null) foreach (object o in isi) hasil.Add(Convert.ToString(o, CultureInfo.InvariantCulture).Trim());
            return hasil;
        }

        // Objek kosong kalau kuncinya tidak ada.
        public static Dictionary<string, object> Objek(Dictionary<string, object> d, string kunci)
        {
            object v;
            return (d.TryGetValue(kunci, out v) ? v as Dictionary<string, object> : null) ?? new Dictionary<string, object>();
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
        readonly Dictionary<string, string> gagal = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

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
            if (akar.ContainsKey("servers")) return DariHasilRotasi(akar);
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

        // Laporan dari script rotasi (rotate-vault-*.json). Hanya akun di successUsers yang diambil, yaitu yang
        // passwordnya benar-benar sudah diganti. Password lain di laporan itu belum tentu berlaku, dan mencobanya
        // bisa mengunci akun. Password database di file yang sama tidak dibaca.
        static DataRotasi DariHasilRotasi(Dictionary<string, object> akar)
        {
            DataRotasi d = new DataRotasi();
            foreach (Dictionary<string, object> b in Json.Daftar(akar, "servers"))
            {
                string server = Json.Teks(b, "cabang").Trim();
                Dictionary<string, object> rdp = Json.Objek(b, "rdp_rotation");
                if (Json.Teks(rdp, "status") != "SUCCESS" || Json.Teks(rdp, "changedReal") != "True")
                {
                    d.gagal[server] = Json.Teks(rdp, "dryRun") == "True" ? "DRY RUN" : Json.Teks(rdp, "status");
                    continue;
                }
                DateTime t;
                bool adaWaktu = DateTime.TryParseExact(Json.Teks(b, "last_run_at"), "dd-MM-yyyy HH:mm:ss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out t);
                foreach (string akun in Json.DaftarTeks(rdp, "successUsers"))
                {
                    EntriPassword e = new EntriPassword();
                    e.Server = server;
                    e.Akun = akun;
                    e.Password = Json.Teks(b, "generate_password_administrator");
                    if (adaWaktu) e.Waktu = t;
                    if (e.Password != "") d.Isi.Add(e);
                }
            }
            return d;
        }

        public bool Memuat(string akun)
        {
            return Isi.Exists(delegate(EntriPassword e) { return e.Akun == null || e.Akun.Equals(akun, StringComparison.OrdinalIgnoreCase); });
        }

        // Penjelasan kenapa Cari tidak menemukan apa-apa.
        public string Alasan(string server)
        {
            string status;
            if (gagal.TryGetValue(server, out status))
                return "Rotasi RDP di server itu tidak berhasil (status " + status + "), jadi password di file belum tentu berlaku.";
            List<string> akun = new List<string>();
            foreach (EntriPassword e in Isi)
                if (e.Server.Equals(server, StringComparison.OrdinalIgnoreCase)) akun.Add(e.Akun);
            return akun.Count > 0
                ? "Untuk server itu, file hanya memuat password akun: " + string.Join(", ", akun.ToArray()) + "."
                : "Nama server di Pengaturan harus sama dengan nama di file.";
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

    // Pesan txt, JSON sederhana, atau laporan script rotasi. Jenisnya dikenali dari isinya, jadi tidak perlu dipilih.
    class SumberFile : ISumberPassword
    {
        readonly string pola;
        public string Path;     // file yang benar-benar dibaca, setelah tanda * dicocokkan
        public SumberFile(string pola) { this.pola = pola; }

        public DataRotasi Baca()
        {
            DateTime waktu;
            Path = Berkas.Terbaru(pola);
            string teks = Berkas.Baca(Path, out waktu);
            return teks.TrimStart().StartsWith("{", StringComparison.Ordinal)
                ? DataRotasi.DariJson(teks, System.IO.Path.GetFileName(Path)) : DataRotasi.DariTxt(teks);
        }

        public EntriPassword Ambil(string server, string akun)
        {
            DataRotasi d = Baca();
            EntriPassword e = d.Cari(server, akun);
            if (e == null)
                throw new Exception("Password " + akun + " untuk \"" + server + "\" tidak ditemukan di:\n" + Path
                    + "\n\n" + d.Alasan(server));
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
            EntriPassword e;
            if (k.PakaiApi) e = DariApi(pemilik, k, server, akun);
            else
            {
                Cursor.Current = Cursors.WaitCursor;
                try { e = new SumberFile(k.PathFilePassword).Ambil(server.Nama, akun.Nama); }
                finally { Cursor.Current = Cursors.Default; }
            }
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
        public static readonly Font HurufTebal = new Font("Segoe UI Semibold", 9.75f);
        public static readonly Font HurufKecil = new Font("Segoe UI", 8.25f);

        public static readonly Color Redup = Color.FromArgb(95, 95, 95);
        public static readonly Color PeringatanLatar = Color.FromArgb(255, 243, 214);
        public static readonly Color PeringatanTeks = Color.FromArgb(122, 74, 0);
        public static readonly Color PeringatanGaris = Color.FromArgb(222, 184, 110);
        public static readonly Color Biru = Color.FromArgb(24, 86, 140);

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

        // null kalau dibatalkan.
        public static string PilihFilePassword(IWin32Window pemilik)
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Pilih file password rotasi";
                d.Filter = "File password (*.txt;*.json)|*.txt;*.json|Semua file (*.*)|*.*";
                if (d.ShowDialog(pemilik) != DialogResult.OK) return null;

                string nama = Path.GetFileName(d.FileName), pola = Regex.Replace(nama, @"\d{4}-?\d{2}-?\d{2}", "*");
                if (pola == nama || MessageBox.Show(pemilik, "Nama file ini berisi tanggal. Selalu pakai file yang terbaru?\n\n" + pola,
                        "RDP Cepat", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return d.FileName;
                return Path.Combine(Path.GetDirectoryName(d.FileName), pola);
            }
        }

        public static void Galat(IWin32Window pemilik, Exception e)
        {
            MessageBox.Show(pemilik, e.Message, "RDP Cepat", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Jendela utama. Tiap server punya satu tombol berisi akun yang terakhir dipakai, dan menu untuk
    // akun lain, jadi lebarnya tetap berapa pun jumlah akunnya.
    class FormUtama : Form
    {
        const int BINTANG = 0, NAMA = 1, LOGIN = 2, MENU = 3;
        const string PETUNJUK = "Klik tombol akun untuk login.";
        const string PESAN_SALINAN = "Folder bersama tidak terjangkau. Memakai salinan terakhir.";

        Konfigurasi k;
        bool memeriksa;
        string filePassword;                // file yang terakhir terbaca, atau null
        readonly Preferensi preferensi = new Preferensi();
        readonly TextBox cari = new TextBox();
        readonly DataGridView tabel = Ui.Tabel();
        readonly TableLayoutPanel peringatan = new TableLayoutPanel();
        readonly Label teksPeringatan = Ui.Baris("");
        readonly Button tindakan;
        readonly Label status = Ui.Baris(PETUNJUK);
        readonly Label infoSumber = Ui.Teks("");
        readonly ContextMenuStrip menu = new ContextMenuStrip();

        Point sorot = new Point(-1, -1);    // sel di bawah mouse: X kolom, Y baris
        bool lewatKeyboard;                 // kotak fokus hanya ditampilkan untuk pengguna keyboard

        public FormUtama(Konfigurasi konfigurasi)
        {
            k = konfigurasi;
            Ui.Dasar(this, "RDP Cepat", 540, 680);
            MinimumSize = new Size(Ui.S(420), Ui.S(320));
            StartPosition = FormStartPosition.CenterScreen;

            cari.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            cari.AccessibleName = "Cari server atau alamat";
            cari.TextChanged += delegate { status.Text = PETUNJUK; IsiTabel(); };
            cari.KeyDown += TombolDiCari;

            tabel.ReadOnly = true;
            tabel.AllowUserToAddRows = false;
            tabel.AllowUserToDeleteRows = false;
            tabel.ColumnHeadersVisible = false;
            tabel.MultiSelect = false;
            tabel.ShowCellToolTips = true;
            tabel.DefaultCellStyle.SelectionBackColor = SystemColors.Window;
            tabel.DefaultCellStyle.SelectionForeColor = SystemColors.ControlText;
            tabel.CellPainting += LukisSel;
            tabel.CellMouseClick += KlikSel;
            tabel.CellMouseEnter += delegate(object o, DataGridViewCellEventArgs e)
            {
                tabel.Cursor = ServerDi(e.RowIndex) != null && e.ColumnIndex != NAMA ? Cursors.Hand : Cursors.Default;
                Sorot(e.ColumnIndex, e.RowIndex);
            };
            tabel.CellMouseLeave += delegate { Sorot(-1, -1); };
            tabel.KeyDown += TombolDiTabel;
            tabel.MouseDown += delegate { lewatKeyboard = false; };

            tindakan = Ui.Tombol("", BukaFilePassword);
            tindakan.BackColor = SystemColors.Control;
            peringatan.Dock = DockStyle.Fill;
            peringatan.AutoSize = true;
            peringatan.Padding = new Padding(Ui.S(6), Ui.S(2), Ui.S(2), Ui.S(2));
            peringatan.BackColor = Ui.PeringatanLatar;
            peringatan.ForeColor = Ui.PeringatanTeks;
            peringatan.ColumnCount = 2;
            peringatan.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            peringatan.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            peringatan.Controls.Add(teksPeringatan, 0, 0);
            peringatan.Controls.Add(tindakan, 1, 0);

            infoSumber.ForeColor = Ui.Redup;

            TableLayoutPanel isi = new TableLayoutPanel();
            isi.Dock = DockStyle.Fill;
            isi.ColumnCount = 1;
            isi.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            isi.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            isi.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            isi.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            isi.Controls.Add(Baris(1, Ui.Teks("Cari server"), cari, Ui.Tombol("Pengaturan", delegate { BukaPengaturan(); })), 0, 0);
            isi.Controls.Add(peringatan, 0, 1);
            isi.Controls.Add(tabel, 0, 2);
            isi.Controls.Add(Baris(0, status, infoSumber), 0, 3);
            Controls.Add(isi);

            // Kedua file bisa diubah di luar aplikasi, jadi dicek setiap jendela aktif lagi.
            Activated += delegate { PeriksaBerkas(); };
            peringatan.Visible = false;
            if (k.DariSalinan) status.Text = PESAN_SALINAN;
            SiapkanKolom();
            IsiTabel();
        }

        // Beberapa kontrol dalam satu baris; yang ke-"lebar" mengisi sisa ruang.
        static Control Baris(int lebar, params Control[] isi)
        {
            TableLayoutPanel p = new TableLayoutPanel();
            p.Dock = DockStyle.Fill;
            p.AutoSize = true;
            p.Margin = Padding.Empty;
            p.ColumnCount = isi.Length;
            for (int i = 0; i < isi.Length; i++)
            {
                p.ColumnStyles.Add(i == lebar ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
                p.Controls.Add(isi[i], i, 0);
            }
            return p;
        }

        // ---- daftar server

        // Dipanggil lagi hanya kalau daftar akun berubah, karena lebar tombol mengikuti nama terpanjang.
        void SiapkanKolom()
        {
            tabel.Rows.Clear();
            tabel.Columns.Clear();

            DataGridViewTextBoxColumn bintang = new DataGridViewTextBoxColumn(), nama = new DataGridViewTextBoxColumn();
            DataGridViewButtonColumn login = new DataGridViewButtonColumn(), lain = new DataGridViewButtonColumn();
            bool banyakAkun = k.DaftarAkun.Count > 1;
            login.DefaultCellStyle.Padding = new Padding(0, Ui.S(7), banyakAkun ? 0 : Ui.S(8), Ui.S(7));
            lain.DefaultCellStyle.Padding = new Padding(0, Ui.S(7), Ui.S(8), Ui.S(7));
            tabel.Columns.AddRange(bintang, nama, login, lain);

            int lebar = Ui.S(110);
            foreach (Akun a in k.DaftarAkun)
                lebar = Math.Max(lebar, TextRenderer.MeasureText(a.Nama, Ui.Huruf).Width + Ui.S(28));
            Lebar(bintang, Ui.S(40));
            Lebar(login, Math.Min(lebar, Ui.S(210)));
            Lebar(lain, Ui.S(40));
            lain.Visible = banyakAkun;
        }

        static void Lebar(DataGridViewColumn kolom, int lebar)
        {
            kolom.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            kolom.Width = lebar;
        }

        void IsiTabel()
        {
            string kata = cari.Text.Trim();
            List<Server> favorit = new List<Server>(), lain = new List<Server>();
            foreach (Server s in k.DaftarServer)
                if (s.Nama.IndexOf(kata, StringComparison.OrdinalIgnoreCase) >= 0
                    || s.Alamat.IndexOf(kata, StringComparison.OrdinalIgnoreCase) >= 0)
                    (preferensi.Favorit(s) ? favorit : lain).Add(s);

            tabel.Rows.Clear();
            if (favorit.Count > 0)
            {
                TambahJudul("Favorit");
                favorit.ForEach(TambahServer);
                if (lain.Count > 0) TambahJudul("Server lain");
            }
            lain.ForEach(TambahServer);
            // Tombol panah di keyboard mulai dari server pertama, bukan dari baris judul.
            for (int i = 0; i < tabel.Rows.Count; i++)
                if (ServerDi(i) != null) { tabel.CurrentCell = tabel.Rows[i].Cells[NAMA]; break; }

            if (k.DaftarServer.Count == 0) status.Text = "Belum ada server. Klik Pengaturan untuk menambah.";
            else if (tabel.Rows.Count == 0) status.Text = "Tidak ada server yang cocok dengan \"" + kata + "\".";
            else if (kata != "") status.Text = favorit.Count + lain.Count + " server cocok.";
        }

        void TambahJudul(string teks)
        {
            DataGridViewRow b = tabel.Rows[tabel.Rows.Add()];
            b.Height = Ui.S(30);
            b.Cells[LOGIN] = new DataGridViewTextBoxCell();
            b.Cells[MENU] = new DataGridViewTextBoxCell();
            b.Cells[NAMA].Value = teks;
            b.Cells[NAMA].Style.Font = Ui.HurufKecil;
            b.Cells[NAMA].Style.ForeColor = b.Cells[NAMA].Style.SelectionForeColor = Ui.Redup;
            b.Cells[NAMA].Style.Alignment = DataGridViewContentAlignment.BottomLeft;
        }

        void TambahServer(Server s)
        {
            DataGridViewRow b = tabel.Rows[tabel.Rows.Add()];
            b.Tag = s;
            b.Height = Ui.S(46);
            bool favorit = preferensi.Favorit(s);
            b.Cells[BINTANG].Value = favorit ? "Favorit" : "Bukan favorit";     // dibaca oleh screen reader
            b.Cells[BINTANG].ToolTipText = favorit ? "Hapus dari favorit" : "Jadikan favorit";
            b.Cells[NAMA].Value = s.Nama;
            b.Cells[MENU].Value = "Pilih akun lain";
            b.Cells[MENU].ToolTipText = "Pilih akun lain";
            TulisAkun(b, s);
        }

        void TulisAkun(DataGridViewRow b, Server s)
        {
            Akun a = preferensi.AkunUntuk(s, k.DaftarAkun);
            b.Cells[LOGIN].Value = a.Nama;
        }

        Server ServerDi(int baris)
        {
            return baris >= 0 && baris < tabel.Rows.Count ? tabel.Rows[baris].Tag as Server : null;
        }

        void Sorot(int kolom, int baris)
        {
            Point lama = sorot;
            sorot = new Point(kolom, baris);
            if (lama.X >= 0 && lama.Y >= 0 && lama.Y < tabel.Rows.Count) tabel.InvalidateCell(lama.X, lama.Y);
            if (kolom >= 0 && baris >= 0) tabel.InvalidateCell(kolom, baris);
        }

        // Digambar sendiri supaya nama dan alamat bisa dua baris, dan tidak bergantung pada simbol di font.
        void LukisSel(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            Server s = ServerDi(e.RowIndex);
            if (s == null)
            {
                e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.Focus);     // baris judul
                e.Handled = true;
                return;
            }
            e.PaintBackground(e.CellBounds, true);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            bool disorot = sorot.X == e.ColumnIndex && sorot.Y == e.RowIndex;
            Rectangle kotak = e.CellBounds;

            if (e.ColumnIndex == NAMA)
            {
                kotak.Inflate(-Ui.S(3), -Ui.S(5));
                const TextFormatFlags dasar = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(e.Graphics, s.Nama, Ui.HurufTebal, kotak, SystemColors.ControlText, dasar | TextFormatFlags.Top);
                TextRenderer.DrawText(e.Graphics, s.Alamat == "" ? "(alamat belum diisi)" : s.Alamat, Ui.HurufKecil, kotak,
                    Ui.Redup, dasar | TextFormatFlags.Bottom);
            }
            else if (e.ColumnIndex == BINTANG)
            {
                PointF[] titik = new PointF[10];
                for (int i = 0; i < 10; i++)
                {
                    double jari = Ui.S(i % 2 == 0 ? 80 : 34) / 10.0, sudut = Math.PI * (i / 5.0 - 0.5);
                    titik[i] = new PointF(kotak.X + kotak.Width / 2f + (float)(jari * Math.Cos(sudut)),
                        kotak.Y + kotak.Height / 2f + (float)(jari * Math.Sin(sudut)));
                }
                bool favorit = preferensi.Favorit(s);
                if (favorit) using (Brush b = new SolidBrush(Ui.Biru)) e.Graphics.FillPolygon(b, titik);
                using (Pen p = new Pen(favorit || disorot ? Ui.Biru : Color.FromArgb(160, 160, 160), Ui.S(12) / 10f))
                    e.Graphics.DrawPolygon(p, titik);
            }
            else
            {
                bool istimewa = e.ColumnIndex == LOGIN && preferensi.AkunUntuk(s, k.DaftarAkun).Istimewa;
                Color latar = istimewa ? Ui.PeringatanLatar : Color.FromArgb(245, 245, 245);
                Padding jarak = e.CellStyle.Padding;
                kotak = new Rectangle(kotak.X + jarak.Left, kotak.Y + jarak.Top,
                    kotak.Width - jarak.Horizontal - (e.ColumnIndex == LOGIN && tabel.Columns[MENU].Visible ? 0 : 1), kotak.Height - jarak.Vertical - 1);
                e.Graphics.SmoothingMode = SmoothingMode.None;
                using (Brush b = new SolidBrush(disorot ? ControlPaint.Dark(latar, -0.42f) : latar)) e.Graphics.FillRectangle(b, kotak);
                using (Pen p = new Pen(istimewa ? Ui.PeringatanGaris : Color.FromArgb(190, 190, 190))) e.Graphics.DrawRectangle(p, kotak);
                if (e.ColumnIndex == LOGIN)
                    TextRenderer.DrawText(e.Graphics, Convert.ToString(e.Value), Ui.Huruf, Rectangle.Inflate(kotak, -Ui.S(6), 0),
                        istimewa ? Ui.PeringatanTeks : SystemColors.ControlText,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                else
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    float x = kotak.X + kotak.Width / 2f, y = kotak.Y + kotak.Height / 2f, u = Ui.S(4);
                    using (Pen p = new Pen(Ui.Redup, Ui.S(15) / 10f))
                        e.Graphics.DrawLines(p, new[] { new PointF(x - u, y - u / 2), new PointF(x, y + u / 2), new PointF(x + u, y - u / 2) });
                }
            }

            if (lewatKeyboard && tabel.Focused && tabel.CurrentCell != null && tabel.CurrentCell.ColumnIndex == e.ColumnIndex && tabel.CurrentCell.RowIndex == e.RowIndex)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(kotak, -2, -2));
            e.Handled = true;
        }

        // ---- klik dan keyboard

        // Seluruh sel bisa diklik, sama dengan area yang menyala saat disorot mouse.
        void KlikSel(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Jalankan(e.ColumnIndex, e.RowIndex);
        }

        void Jalankan(int kolom, int baris)
        {
            Server s = ServerDi(baris);
            if (s == null) return;
            if (kolom == LOGIN) Login(s, preferensi.AkunUntuk(s, k.DaftarAkun));
            else if (kolom == MENU) BukaMenu(baris, s);
            else if (kolom == BINTANG)
            {
                preferensi.BalikFavorit(s);
                int posisi = tabel.FirstDisplayedScrollingRowIndex;
                IsiTabel();
                if (posisi >= 0 && posisi < tabel.Rows.Count) tabel.FirstDisplayedScrollingRowIndex = posisi;
            }
        }

        void BukaMenu(int baris, Server s)
        {
            Akun dipakai = preferensi.AkunUntuk(s, k.DaftarAkun);
            menu.Items.Clear();
            foreach (Akun a in k.DaftarAkun)
            {
                Akun pilihan = a;
                ToolStripMenuItem m = new ToolStripMenuItem(a.Nama.Replace("&", "&&"));
                m.Font = Ui.Huruf;
                m.Checked = a == dipakai;
                if (a.Istimewa) m.ForeColor = Ui.PeringatanTeks;
                m.Click += delegate { Login(s, pilihan); };
                menu.Items.Add(m);
            }
            Rectangle r = tabel.GetCellDisplayRectangle(MENU, baris, false);
            menu.Show(tabel, new Point(r.Right - Ui.S(8), r.Bottom - Ui.S(6)), ToolStripDropDownDirection.BelowLeft);
        }

        void TombolDiCari(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) cari.Clear();
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down)
            {
                List<int> cocok = new List<int>();
                for (int i = 0; i < tabel.Rows.Count; i++) if (ServerDi(i) != null) cocok.Add(i);
                if (cocok.Count == 0) return;
                lewatKeyboard = true;
                tabel.CurrentCell = tabel.Rows[cocok[0]].Cells[LOGIN];
                tabel.Focus();
                // Enter langsung login hanya kalau hasilnya tinggal satu, supaya tidak masuk ke server yang salah.
                if (e.KeyCode == Keys.Enter && cocok.Count == 1)
                    Login(ServerDi(cocok[0]), preferensi.AkunUntuk(ServerDi(cocok[0]), k.DaftarAkun));
            }
            else return;
            e.Handled = e.SuppressKeyPress = true;
        }

        void TombolDiTabel(object sender, KeyEventArgs e)
        {
            lewatKeyboard = true;
            if ((e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space) || tabel.CurrentCell == null) return;
            e.Handled = true;
            Jalankan(tabel.CurrentCell.ColumnIndex, tabel.CurrentCell.RowIndex);
        }

        protected override bool ProcessCmdKey(ref Message m, Keys tombol)
        {
            if (tombol != (Keys.Control | Keys.F)) return base.ProcessCmdKey(ref m, tombol);
            cari.Focus();
            cari.SelectAll();
            return true;
        }

        void Login(Server server, Akun akun)
        {
            if (server.Alamat == "")
            {
                if (MessageBox.Show(this, "Alamat " + server.Nama + " belum diisi. Buka Pengaturan sekarang?", "RDP Cepat",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) BukaPengaturan();
                return;
            }
            try
            {
                if (!Rdp.Login(this, k, server, akun)) { status.Text = "Login dibatalkan."; return; }
                status.Text = "Membuka " + server.Nama + " sebagai " + akun.Nama;
                preferensi.CatatLogin(server, akun);
                foreach (DataGridViewRow b in tabel.Rows) if (b.Tag == server) TulisAkun(b, server);
            }
            catch (Exception ex) { Ui.Galat(this, ex); }
        }

        // ---- konfigurasi dan file password

        void Pakai(Konfigurasi baru, string pesan)
        {
            k = baru;
            status.Text = k.DariSalinan ? PESAN_SALINAN : pesan;
            SiapkanKolom();
            IsiTabel();
        }

        // Berjalan di latar belakang, supaya folder jaringan yang lambat tidak membekukan jendela.
        async void PeriksaBerkas()
        {
            if (memeriksa) return;
            memeriksa = true;
            try
            {
                DateTime waktu = await Task.Run(() => File.GetLastWriteTimeUtc(Konfigurasi.Lokasi));
                bool ada = waktu.Year > 1601;      // nilai bawaan Windows untuk file yang tidak terjangkau
                if (ada && waktu != k.Waktu)
                    Pakai(await Task.Run(() => Konfigurasi.Muat()), "Daftar server diperbarui dari konfigurasi.json.");
                else if (!ada && Konfigurasi.Bersama) status.Text = PESAN_SALINAN;

                Konfigurasi dipakai;
                KeadaanSumber s;
                do
                {
                    dipakai = k;
                    s = await Task.Run(() => KeadaanSumber.Periksa(dipakai));
                }
                while (dipakai != k);       // pengaturan diganti selagi menunggu
                Tampilkan(s);
            }
            catch (Exception e) { status.Text = e.Message; }
            finally { memeriksa = false; }
        }

        void Tampilkan(KeadaanSumber s)
        {
            filePassword = s.File;
            infoSumber.Text = s.Masalah == null ? s.Info : "";     // peringatannya sudah menyebut umur password
            teksPeringatan.Text = s.Masalah ?? "";
            tindakan.Text = s.File != null ? "Buka file" : "Pilih file";
            peringatan.Visible = s.Masalah != null;
        }

        // Dibuka di Notepad supaya pesan rotasi baru bisa langsung ditempel. Kalau filenya belum ada, pilih dulu.
        void BukaFilePassword(object sender, EventArgs e)
        {
            string lama = k.FilePassword;
            try
            {
                if (filePassword != null)
                {
                    Process.Start("notepad.exe", "\"" + filePassword + "\"");
                    return;
                }
                string path = Ui.PilihFilePassword(this);
                if (path == null) return;
                k.FilePassword = path;
                k.Simpan();
                PeriksaBerkas();
            }
            catch (Exception ex)
            {
                k.FilePassword = lama;
                Ui.Galat(this, ex);
            }
        }

        void BukaPengaturan()
        {
            using (FormPengaturan f = new FormPengaturan(k))
                if (f.ShowDialog(this) == DialogResult.OK) Pakai(f.Hasil, "Pengaturan tersimpan.");
            PeriksaBerkas();
        }
    }

    // Ringkasan sumber password untuk ditampilkan di jendela utama. Masalah = null kalau semuanya baik.
    class KeadaanSumber
    {
        public string Masalah, Info = "";
        public string File;     // null kalau filenya tidak bisa dibuka

        public static KeadaanSumber Periksa(Konfigurasi k)
        {
            KeadaanSumber s = new KeadaanSumber();
            List<string> rotasi = new List<string>();
            foreach (Akun a in k.DaftarAkun) if (a.Rotasi) rotasi.Add(a.Nama);
            if (rotasi.Count == 0) return s;
            if (k.PakaiApi) { s.Info = "Password dari API " + new Uri(k.UrlApi).Host; return s; }

            string akun = string.Join(", ", rotasi.ToArray());
            SumberFile sumber = new SumberFile(k.PathFilePassword);
            try
            {
                DataRotasi d = sumber.Baca();
                s.File = sumber.Path;
                DateTime? waktu = d.WaktuTerbaru;
                if (d.Isi.Count == 0) s.Masalah = "Tidak ada password yang terbaca di file.";
                else if (!rotasi.Exists(d.Memuat)) s.Masalah = "File password tidak memuat akun " + akun + ".";
                else if (!waktu.HasValue) s.Info = "Password rotasi: tanpa waktu";
                else
                {
                    s.Info = "Password rotasi: " + waktu.Value.ToString("dd-MM-yyyy HH:mm");
                    TimeSpan umur = DateTime.Now - waktu.Value;
                    if (Rdp.Lama(waktu, k))
                        s.Masalah = "Password " + akun + " berumur " + (umur.TotalHours < 48 ? (int)umur.TotalHours + " jam" : (int)umur.TotalDays + " hari")
                            + ", mungkin sudah diganti.";
                }
            }
            catch (FileNotFoundException) { s.Masalah = "File password " + akun + " belum ada."; }
            catch (Exception e)
            {
                if (!(e is IOException)) s.File = sumber.Path;      // terbaca, tetapi isinya salah: tawarkan untuk dibuka
                s.Masalah = "File password: " + e.Message.Split('\n')[0].TrimEnd(':', '.') + ".";
            }
            return s;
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
            Ui.Dasar(this, "Pengaturan RDP Cepat", 640, 740);
            MinimumSize = new Size(Ui.S(540), Ui.S(620));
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
            TextBox lokasi = new TextBox();
            lokasi.ReadOnly = true;
            lokasi.Text = Konfigurasi.Lokasi;
            lokasi.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            umum.Controls.Add(Ui.Teks("File konfigurasi"), 0, 0);
            umum.Controls.Add(lokasi, 1, 0);
            umum.Controls.Add(Konfigurasi.Bersama ? Ui.Tombol("Pakai lokal", PakaiLokal) : Ui.Tombol("Bagikan...", Bagikan), 2, 0);
            umum.Controls.Add(Ui.Teks("Sumber password rotasi"), 0, 1);
            umum.Controls.Add(sumberRotasi, 1, 1);
            umum.Controls.Add(Ui.Teks("File password"), 0, 2);
            umum.Controls.Add(filePassword, 1, 2);
            umum.Controls.Add(pilih, 2, 2);
            umum.Controls.Add(Ui.Teks("Alamat API"), 0, 3);
            umum.Controls.Add(urlApi, 1, 3);
            umum.Controls.Add(token, 2, 3);
            umum.Controls.Add(Ui.Teks("Domain / nama PC"), 0, 4);
            umum.Controls.Add(domain, 1, 4);
            umum.Controls.Add(domainOtomatis, 2, 4);
            umum.Controls.Add(Ui.Teks("Peringatan umur password"), 0, 5);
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
            umum.Controls.Add(umur, 1, 5);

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

        // Membuat konfigurasi.json di folder bersama, atau memakai yang sudah ada di sana.
        void Bagikan(object sender, EventArgs e)
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = "Pilih konfigurasi.json di folder bersama, atau folder untuk membuatnya";
                d.FileName = "konfigurasi.json";
                d.Filter = "Konfigurasi (*.json)|*.json";
                d.OverwritePrompt = false;
                if (d.ShowDialog(this) != DialogResult.OK || d.FileName.Equals(Konfigurasi.LokasiLokal, StringComparison.OrdinalIgnoreCase)) return;
                Ganti(delegate
                {
                    string pesan = Berkas.Ada(d.FileName)
                        ? "Pakai konfigurasi yang sudah ada di sini?\n" + d.FileName + "\n\nDaftar server dan akun Anda diganti dengan isi file itu."
                        : "Buat konfigurasi bersama di sini?\n" + d.FileName + "\n\nIsinya disalin dari pengaturan Anda yang tersimpan.";
                    if (!Hasil.PakaiApi && !Path.IsPathRooted(Hasil.FilePassword))
                        pesan += "\n\nFile password dengan nama pendek, seperti " + Hasil.FilePassword + ", juga akan dicari di folder itu. "
                            + "Menaruhnya di sana hanya aman kalau folder itu cuma bisa dibuka oleh orang yang berhak.";
                    return Setuju(pesan) ? Hasil.PindahKe(d.FileName) : null;
                });
            }
        }

        void PakaiLokal(object sender, EventArgs e)
        {
            Ganti(delegate
            {
                return Setuju("Berhenti memakai konfigurasi bersama di PC ini?\n\nIsinya disalin ke:\n" + Konfigurasi.LokasiLokal)
                    ? Hasil.PakaiLokal() : null;
            });
        }

        void Ganti(Func<Konfigurasi> kerja)
        {
            try
            {
                Konfigurasi baru = kerja();
                if (baru == null) return;
                Hasil = baru;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { Ui.Galat(this, ex); }
        }

        bool Setuju(string pesan)
        {
            return MessageBox.Show(this, pesan, "RDP Cepat", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        void PilihFile(object sender, EventArgs e)
        {
            string path = Ui.PilihFilePassword(this);
            if (path != null) filePassword.Text = path;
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
                baru.Waktu = Hasil.Waktu;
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
