# RDP Cepat

Login Remote Desktop sekali klik, untuk banyak server dan banyak akun.

## Memasang

1. Salin `konfigurasi.contoh.json` menjadi `konfigurasi.json`, lalu isi server dan akun Anda.
2. Klik dua kali `build.cmd`. Hasilnya `rdp.exe`. Compiler-nya sudah ada di Windows.
3. Jalankan `rdp.exe`. Semua isi `konfigurasi.json` juga bisa diubah dari tombol **Pengaturan**.

Untuk rekan satu kantor, cukup bagikan `rdp.exe` dan `konfigurasi.json`. Jangan ikutkan file password.
Supaya daftar servernya selalu sama untuk semua orang, lihat **Folder bersama** di bawah.

## Memakai

- **Tombol akun** langsung login dengan akun yang terakhir dipakai di server itu.
- **Panah di sebelahnya** berisi akun lain.
- **Bintang** menaruh server di bagian Favorit, paling atas.
- **Warna kuning** menandai akun administrator atau akun yang passwordnya dirotasi.
- **Keyboard:** ketik nama server, lalu Enter. Kalau hasilnya lebih dari satu, pilih dengan panah lalu Enter.
  Ctrl+F kembali ke kotak cari.

## konfigurasi.json

| Kunci | Isi |
|---|---|
| `pusat` | Opsional. Alamat `konfigurasi.json` di folder bersama. Kalau diisi, kunci lain di file ini tidak dipakai |
| `sumber` | `file` atau `api` |
| `file` | File password (txt atau JSON). Path relatif dihitung dari folder `konfigurasi.json`. Tanda `*` memilih file yang namanya paling akhir, misalnya `rotate-vault-*.json` |
| `url_api` | Alamat API, wajib https |
| `batas_jam` | Peringatan muncul kalau password lebih tua dari ini |
| `domain` | `otomatis` memakai nama PC, `""` tanpa domain, atau isi nama tertentu |
| `akun[].password` | `rotasi` diambil dari file/API, `bersama` diisi sekali lalu disimpan terenkripsi |
| `server[].alamat` | Host, IP, atau host:port |

Perubahan file ini langsung terbaca saat jendela aplikasi dibuka lagi.

## Folder bersama

Di **Pengaturan**, tekan **Bagikan...** lalu pilih folder di jaringan. Aplikasi membuat `konfigurasi.json` di sana,
atau memakai yang sudah ada. PC rekan cukup diberi `rdp.exe` dan `konfigurasi.json` berisi satu baris ini:

```json
{ "pusat": "\\\\server\\it\\rdp-cepat\\konfigurasi.json" }
```

- Pakai alamat `\\server\folder`, bukan huruf drive seperti `Z:`, karena huruf drive bisa berbeda di tiap PC.
- Kalau folder tidak terjangkau, aplikasi memakai salinan daftar server terakhir. Password tidak pernah disalin.
- Kalau dua orang menyimpan bersamaan, yang kedua diberi tahu dan tidak menimpa.

Izin foldernya penting:

| File | Boleh membaca | Boleh mengubah |
|---|---|---|
| `konfigurasi.json` | Semua pemakai aplikasi | Hanya admin. Siapa pun yang bisa mengubahnya bisa mengarahkan login ke server palsu |
| File password | Hanya orang yang berhak masuk sebagai administrator | Hanya akun yang menjalankan rotasi |

Simpan `rdp.exe` di PC masing-masing, bukan di folder yang bisa ditulis banyak orang.

## Format password JSON

Dua struktur dikenali otomatis, untuk file maupun jawaban API.

**Laporan script rotasi**, yaitu JSON dengan kunci `servers`. Yang dibaca dari tiap server hanya `cabang`,
`generate_password_administrator`, `last_run_at`, dan `rdp_rotation`. Password dipakai hanya untuk akun di
`rdp_rotation.successUsers`, dan hanya kalau `status` = `SUCCESS` dan `changedReal` = `true`.
Laporan seperti ini biasanya juga memuat password database, jadi jangan ditaruh di folder bersama.
Buatkan file terpisah dengan struktur sederhana di bawah.

**Struktur sederhana.** Contohnya ada di `password-rdp.contoh.json`.

| Kunci | Isi |
|---|---|
| `versi` | Selalu `1` |
| `data[].server` | Sama dengan nama server di `konfigurasi.json` |
| `data[].akun` | Nama akun, misalnya `administrator` |
| `data[].password` | Password |
| `data[].diganti_pada` | Waktu rotasi server itu, ISO 8601 dengan zona waktu |

Buat JSON dengan fungsi bawaan (`ConvertTo-Json`, `JSON.stringify`), jangan menyambung teks.
Karakter `"` dan `\` di password akan merusak formatnya.

## API

```
GET <url_api>?server=Server%20Cabang%20A&akun=administrator
Authorization: Bearer <token>
```

| Jawaban | Yang dilakukan aplikasi |
|---|---|
| 200 dengan JSON di atas | Login |
| 401 atau 403 | Meminta token baru |
| 404 | Memberi tahu server/akun tidak dikenal, atau alamat API salah |
| Lebih dari 5 detik, atau kode lain | Batal login. Password lama tidak dipakai |

Saran di sisi API:

- Token berbeda untuk tiap orang, supaya bisa dicabut satu per satu.
- Catat siapa mengambil password server mana, tanpa mencatat passwordnya.
- Batasi ke jaringan kantor atau VPN.
- Di n8n, matikan penyimpanan riwayat eksekusi untuk workflow ini, karena jawabannya memuat password.

## Yang sensitif

| Data | Tempat | Masuk git |
|---|---|---|
| Password rotasi (mode file) | File txt/JSON, tanpa enkripsi | Tidak |
| Daftar server dan akun | `konfigurasi.json` | Tidak |
| Password bersama dan token API | `%LOCALAPPDATA%\rdp-cepat`, terenkripsi per user Windows | Tidak |
| Favorit, akun terakhir, dan salinan daftar server | `%LOCALAPPDATA%\rdp-cepat`, per user Windows | Tidak |
| Password server yang terakhir dibuka | Windows Credential Manager | Tidak |

`.gitignore` mengabaikan semua file kecuali yang didaftarkan di dalamnya.
