<img src="docs/icon.png" width="96" alt="Ikon Llama Launcher">

# Llama Launcher

Aplikasi Windows untuk memilih dan menjalankan model GGUF lokal dengan [llama.cpp](https://github.com/ggml-org/llama.cpp), lalu menyediakannya lewat API berformat Ollama.

> **English:** A Windows launcher for local GGUF models. It runs llama.cpp and exposes an Ollama-compatible API on `127.0.0.1`, so apps that only support Ollama can use it.

Aplikasi yang hanya mendukung Ollama bisa langsung memakai model di `llama-server` tanpa memasang Ollama.

## Unduh

Ambil installer dari [halaman Releases](https://github.com/agnanzakariya/llama-launcher/releases/latest):

- **SelfContained (47 MB):** pilihan paling aman, .NET sudah termasuk.
- **Versi biasa (2 MB):** kalau PC sudah punya .NET 11.

Installer 1.0.3 ditandatangani dengan sertifikat self-signed, jadi Windows SmartScreen masih bisa menampilkan peringatan. Pendaftaran ke SignPath Foundation sedang disiapkan; lihat [Code signing policy](#code-signing-policy).

Untuk mencopot: Windows Settings > Apps > Llama Launcher > Uninstall.

## Fitur

- Mencari `llama-server.exe`, file `.gguf`, dan folder model Ollama secara otomatis.
- Ganti model, panjang konteks, dan port dari satu jendela.
- Bisa menyala otomatis bersama Windows dengan model terakhir.
- Tetap berjalan di background saat di-minimize, dengan ikon di dekat jam.
- Memberi tahu kalau ada versi baru di GitHub Releases, dan bisa memasangnya langsung dari aplikasi. Pengecekan dilakukan saat aplikasi dibuka dan setiap 6 jam, dan bisa dimatikan.
- Memberi peringatan kalau RAM kosong tidak cukup untuk model yang dipilih.
- Hanya bisa diakses dari komputer sendiri (`127.0.0.1`).

## Kebutuhan

- Windows 64-bit
- `llama-server.exe` dari [rilis llama.cpp](https://github.com/ggml-org/llama.cpp/releases)
- Minimal satu model chat `.gguf`
- .NET 11 (Desktop dan ASP.NET Core), kecuali memakai installer SelfContained

## Port

| Port bawaan | Dipakai untuk |
|---|---|
| 11434 | API format Ollama: `/api/chat`, `/api/generate`, `/api/tags`, `/api/show`, `/api/version`, dan `/v1/*` |
| 8081 | llama.cpp dan halaman chat bawaannya |

Kalau Ollama juga berjalan, ganti port 11434 di salah satunya.

## Build

Butuh .NET SDK 11 dan [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
.\build.ps1                  # installer kecil, butuh .NET 11 di PC tujuan
.\build.ps1 -SelfContained   # .NET ikut di dalam installer
```

Untuk menandatangani hasil build, buat dulu sertifikat self-signed sekali saja. Tanpa sertifikat, build tetap jalan tetapi hasilnya tidak ditandatangani.

```powershell
.\installer\new-signing-cert.ps1 -Publisher "Nama Anda"
```

Sertifikat dari penerbit resmi bisa dipakai lewat `.\build.ps1 -CertThumbprint <thumbprint>`.

`build.ps1` menjalankan uji dulu, lalu menaruh installer di `artifacts\`. Untuk menjalankan ujinya saja:

```powershell
dotnet run --project tests\LlamaLauncher.Tests
```

## Batasan

- Tampilan aplikasi hanya tersedia dalam bahasa Inggris.
- Input gambar belum didukung karena file `mmproj` tidak dimuat.
- Unduh dan hapus model lewat API Ollama (`/api/pull`, `/api/delete`) tidak tersedia.
- Sebagian model dari Ollama mungkin tidak cocok dengan llama.cpp.

## Code signing policy

SignPath Foundation signing is being prepared and is not active yet. Roles, build process and current status are in the [code signing policy](CODE_SIGNING_POLICY.md). See also the [privacy policy](PRIVACY.md).

## Lisensi

[MIT](LICENSE). Runtime .NET di installer SelfContained memakai lisensinya sendiri, yang ikut terpasang bersama aplikasi.
