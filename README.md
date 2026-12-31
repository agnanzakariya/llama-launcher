<img src="docs/icon.png" width="96" alt="Ikon Llama Launcher">

# Llama Launcher

Aplikasi Windows untuk memilih dan menjalankan model GGUF lokal dengan [llama.cpp](https://github.com/ggml-org/llama.cpp), lalu menyediakannya lewat API berformat Ollama.

Aplikasi yang hanya mendukung Ollama bisa langsung memakai model di `llama-server` tanpa memasang Ollama.

## Unduh

Ambil installer dari [halaman Releases](https://github.com/agnanzakariya/llama-launcher/releases/latest):

- **SelfContained (47 MB):** pilihan paling aman, .NET sudah termasuk.
- **Versi biasa (2 MB):** kalau PC sudah punya .NET 11.

Installer belum punya tanda tangan digital, jadi Windows SmartScreen bisa menampilkan peringatan.

## Fitur

- Mencari `llama-server.exe`, file `.gguf`, dan folder model Ollama secara otomatis.
- Ganti model, panjang konteks, dan port dari satu jendela.
- Bisa menyala otomatis bersama Windows dengan model terakhir.
- Tetap berjalan di background saat di-minimize, dengan ikon di dekat jam.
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

Skrip ini menjalankan uji dulu, lalu menaruh installer di `artifacts\`. Untuk menjalankan ujinya saja:

```powershell
dotnet run --project tests\LlamaLauncher.Tests
```

## Batasan

- Input gambar belum didukung karena file `mmproj` tidak dimuat.
- Unduh dan hapus model lewat API Ollama (`/api/pull`, `/api/delete`) tidak tersedia.
- Sebagian model dari Ollama mungkin tidak cocok dengan llama.cpp.
